using System.Globalization;
using System.Threading.Channels;
using FoulFilterNet.Domain;
using FoulFilterNet.Domain.Abstractions;
using FoulFilterNet.Media;
using FoulFilterNet.Sources;

namespace FoulFilterNet.Web.Flags;

/// <summary>
/// Gives every saved flag its clip, one at a time, oldest first.
/// </summary>
/// <remarks>
/// The queue is the store: a flag is pending on disk until its capture ends one way or
/// the other, so flags left by a restart or a crash are picked up like new ones.
/// Registered after <see cref="StorageHousekeeping"/>, which empties the scratch this
/// writes into.
/// </remarks>
public sealed partial class FlagCapture : BackgroundService
{
    /// <summary>How far past the end of the audio a flag may be: a player's clock and a file's length differ a little.</summary>
    public const double EndToleranceSeconds = 2.0;

    private const int MaxErrorLength = 500;
    private static readonly TimeSpan AfterTrouble = TimeSpan.FromSeconds(5);

    private readonly Channel<bool> _signal = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite }
    );
    private readonly FlagStore _store;
    private readonly FlagAudio _audio;
    private readonly FlagAnalyst _analyst;
    private readonly IMediaProber _prober;
    private readonly IAudioClipper _clipper;
    private readonly WatchVideos _videos;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    public FlagCapture(
        FlagStore store,
        FlagAudio audio,
        FlagAnalyst analyst,
        IMediaProber prober,
        IAudioClipper clipper,
        WatchVideos videos,
        TimeProvider time,
        ILogger<FlagCapture> logger
    )
    {
        _store = store;
        _audio = audio;
        _analyst = analyst;
        _prober = prober;
        _clipper = clipper;
        _videos = videos;
        _time = time;
        _logger = logger;
    }

    /// <summary>Say that a flag has been saved as pending.</summary>
    public void Wake() => _signal.Writer.TryWrite(true);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                _audio.ForgetIdle();
                if (_store.NextPending() is { } flag)
                {
                    await CaptureOrFailAsync(flag, stoppingToken).ConfigureAwait(false);
                }
                else
                {
                    await WaitAsync(stoppingToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // The worker outlives whatever one flag did to it.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                // Not even the failure could be written down, so the flag is still
                // pending: a full disk must not become a busy loop.
                LogTrouble(exception);
                await Task.Delay(AfterTrouble, _time, CancellationToken.None)
                    .WaitAsync(stoppingToken)
                    .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    /// <summary>Until a flag is saved, or kept audio is due to go.</summary>
    private async Task WaitAsync(CancellationToken stoppingToken)
    {
        using var expiry = new CancellationTokenSource(
            _audio.NextExpiry ?? Timeout.InfiniteTimeSpan,
            _time
        );
        using var either = CancellationTokenSource.CreateLinkedTokenSource(
            expiry.Token,
            stoppingToken
        );
        try
        {
            await _signal.Reader.ReadAsync(either.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested) { }
    }

    private async Task CaptureOrFailAsync(FlagRecord flag, CancellationToken cancellationToken)
    {
        string reason;
        try
        {
            await CaptureAsync(flag, cancellationToken).ConfigureAwait(false);
            return;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Still pending, so the next start picks it up.
            throw;
        }
        catch (WebAudioException exception)
        {
            reason = exception.Reason.Length > 0 ? exception.Reason : exception.Message;
            LogFailed(exception, flag.Id);
        }
        catch (FlagRefusedException exception)
        {
            reason = exception.Message;
            LogFailed(exception, flag.Id);
        }
        catch (FFmpegException exception)
        {
            reason = "FFmpeg could not cut the clip. The service's log says why.";
            LogFailed(exception, flag.Id);
        }
#pragma warning disable CA1031 // Whatever it was, the flag says it failed and can be tried again.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            reason = "The audio could not be captured. The service's log says why.";
            LogFailed(exception, flag.Id);
        }

        if (_videos.TryRead(flag.Video.Provider, flag.Video.VideoId, out var video))
        {
            _audio.Forget(video);
        }

        _store.Update(
            flag.Id,
            current =>
                current with
                {
                    Clip = new FlagClip(
                        FlagClipStatus.Failed,
                        FlagText.Cap(reason, MaxErrorLength)
                    ),
                }
        );
    }

    private async Task CaptureAsync(FlagRecord flag, CancellationToken cancellationToken)
    {
        if (!_videos.TryRead(flag.Video.Provider, flag.Video.VideoId, out var video))
        {
            throw new FlagRefusedException("This service can no longer fetch this video.");
        }

        var audio = await _audio.GetAsync(video, cancellationToken).ConfigureAwait(false);
        var length = await LengthAsync(audio.AudioPath, cancellationToken).ConfigureAwait(false);
        ThrowIfPast(flag.Position, length);

        // A sample's from the end of its region: the region may not reach the last 3 s of
        // a clip, which begin exactly where its window's share ends, so a clip planned
        // from a cut that straddles that end could not be marked.
        var plan = FlagClipPlan.For(
            length,
            flag.Sample is { } sample ? Math.Min(sample.To, length) : flag.Position
        );
        Directory.CreateDirectory(_audio.DirectoryPath);
        var cut = Path.Combine(_audio.DirectoryPath, flag.Id + FlagStore.ClipExtension);
        try
        {
            await _clipper
                .CutAsync(
                    audio.AudioPath,
                    plan.Start,
                    plan.ReachesEnd ? null : plan.End,
                    cut,
                    cancellationToken
                )
                .ConfigureAwait(false);

            // The clip's own length is exact; a container's is a claim.
            var end = Times.Round(
                plan.Start + await LengthAsync(cut, cancellationToken).ConfigureAwait(false)
            );
            if (plan.ReachesEnd)
            {
                length = end;
                ThrowIfPast(flag.Position, length);
            }

            var stretch = new FlagSpan(plan.Start, end);
            var analysis = await _analyst
                .RefreshAsync(video, stretch, flag.Analysis, cancellationToken)
                .ConfigureAwait(false);

            if (
                _store.FinishCapture(
                    flag.Id,
                    cut,
                    current => Captured(current, audio, stretch, length, analysis)
                )
            )
            {
                LogCaptured(flag.Id, video.Key, plan.Start, end);
            }
        }
        finally
        {
            // Moved away when it was wanted; the flag was deleted, or the cut failed, when not.
            File.Delete(cut);
        }
    }

    private static FlagRecord Captured(
        FlagRecord flag,
        WebAudio audio,
        FlagSpan stretch,
        double length,
        FlagAnalysis? analysis
    ) =>
        flag with
        {
            Clip = new FlagClip(
                FlagClipStatus.Captured,
                null,
                stretch.From,
                stretch.To,
                audio.Codec,
                audio.FormatId
            ),
            Video = flag.Video with
            {
                Title = flag.Video.Title ?? FlagText.Optional(audio.Title, FlagText.MaxTitleLength),
                Duration = Times.Round(length),
                ClipUrl = flag.Video.WatchUrl is { } url
                    ? string.Create(CultureInfo.InvariantCulture, $"{url}&t={(long)stretch.From}s")
                    : null,
            },
            Analysis = analysis,
        };

    private async Task<double> LengthAsync(string path, CancellationToken cancellationToken)
    {
        var info = await _prober.ProbeAsync(path, cancellationToken).ConfigureAwait(false);
        return info.DurationSeconds is > 0.0 and < double.PositiveInfinity
            ? info.DurationSeconds
            : throw new FlagRefusedException("The audio has no length FFprobe can read.");
    }

    private static void ThrowIfPast(double position, double length)
    {
        if (position > length + EndToleranceSeconds)
        {
            throw new FlagRefusedException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The flag is at {position:0.0} s, but the audio ends at {length:0.0} s."
                )
            );
        }
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Flag {Id}: kept {Key} from {Start} to {End} s"
    )]
    private partial void LogCaptured(string id, string key, double start, double end);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Flag {Id}: the audio was not captured")]
    private partial void LogFailed(Exception exception, string id);

    [LoggerMessage(Level = LogLevel.Error, Message = "Flag captures are in trouble; trying again")]
    private partial void LogTrouble(Exception exception);
}
