using System.Security.Cryptography;
using System.Text;
using FoulFilterNet.Domain;
using FoulFilterNet.Domain.Abstractions;
using FoulFilterNet.Pipeline;
using FoulFilterNet.Sources;
using FoulFilterNet.Transcription;
using Microsoft.Extensions.Logging;

namespace FoulFilterNet.Watch;

/// <summary>
/// What every <see cref="WatchSession"/> needs from outside: the adapters it
/// drives and where it may write. One instance is shared by all the sessions a
/// <see cref="WatchSessionManager"/> makes.
/// </summary>
/// <param name="Source">Fetches the audio (yt-dlp).</param>
/// <param name="Audio">Converts it to the 16 kHz analysis WAV.</param>
/// <param name="Engine">Transcribes it, window by window; shared with Jobs.</param>
/// <param name="Transcripts">The Transcript cache, looked up and saved under the video's key.</param>
/// <param name="BadWords">The Bad Words List, asked again for every snapshot.</param>
/// <param name="ScratchDirectory">Under which each session makes, and deletes, its own directory.</param>
/// <param name="Time">The clock for heartbeats, expiry and throughput.</param>
/// <param name="Logger">Where sessions log.</param>
/// <param name="Padding">
/// How Hits are padded - priority words wider, as a job pads them; null is
/// <see cref="CutPadding.Default"/>.
/// </param>
/// <param name="Windows">
/// Where each window heard is saved until the Transcript is (W22), so a
/// session dropped or lost to a restart is resumed by the next; null saves
/// nothing.
/// </param>
/// <param name="AudioCache">
/// Where each video's download is kept until its Transcript is saved (W23),
/// so a resumed session converts it without fetching; null fetches into the
/// session's scratch directory every time.
/// </param>
public sealed record WatchSessionServices(
    IWebAudioSource Source,
    IAudioPreparer Audio,
    IWhisperEngine Engine,
    ITranscriptStore Transcripts,
    IBadWordsSource BadWords,
    string ScratchDirectory,
    TimeProvider Time,
    ILogger Logger,
    CutPadding? Padding = null,
    WindowStore? Windows = null,
    WatchAudioCache? AudioCache = null
);

/// <summary>
/// A Watch Session: the server's work to make one Web Video safe to watch.
/// It looks the video up in the Transcript cache, and on a miss fetches its
/// audio, converts it, and transcribes it a window at a time in the order the
/// viewer's playhead asks for, serving a new <see cref="WatchSnapshot"/> after
/// every window. The complete Transcript is saved under the video's key.
/// </summary>
/// <remarks>
/// <para>
/// <b>One run, one thread of work.</b> <see cref="Start"/> runs the whole
/// session in the background; everything else - heartbeats, snapshots,
/// <see cref="Cancel"/> - may be called from any thread at any time. The run
/// transcribes one window at a time, so no window is ever in flight when the
/// next is chosen: <see cref="WindowScheduler.Next"/> is asked with the
/// finished windows and the latest playhead after each one, and a seek takes
/// effect after the window in flight. A finished window is never asked for
/// again.
/// </para>
/// <para>
/// <b>Sharing the GPU.</b> The audio is opened at
/// <see cref="InferencePriority.High"/>, so each window queues ahead of any
/// batch Job's. Sessions for different videos run concurrently with each other,
/// but the engine's lane still hears one window at a time, so two videos
/// watched at once share the GPU window by window - each at half speed. That is
/// fine for V1's one viewer; <see cref="WatchSnapshot.IsKeepingUp"/> says when
/// it is not.
/// </para>
/// <para>
/// <b>Time to first play (W17, L01).</b> On a cache miss the model loads in
/// the background while the audio is fetched. Once it is fetched, the whole
/// file starts converting into the session's scratch directory
/// (<see cref="IGrowingAudioPreparer"/>), and the session reads it as FFmpeg
/// writes it (<see cref="IGrowingAudioEngine"/>), planned provisionally for
/// yt-dlp's duration. Every window that is fully written and fixed
/// (<see cref="TranscriptionWindows.HearableWhileWriting"/>) can be heard,
/// chosen against the playhead as usual; they are the very windows, with the
/// very samples, the whole file would give. A viewer who starts at 27:38 of a
/// seven-hour video waits for the conversion to pass 27:38 - about 4 s - not
/// for all of it (68 s). When the whole WAV is ready its real plan is swapped
/// in (<see cref="WatchProgress.WithPlan"/>, one revision) and the rest is
/// heard from it. Without a duration from yt-dlp, or with a preparer or engine
/// that cannot do this, the session waits for the whole file first. (This
/// replaced W17's separate two-minute head conversion: the growing file holds
/// the head's four windows by the time that conversion would have finished.)
/// </para>
/// <para>
/// <b>Cleanup.</b> Whatever the outcome - complete, failed, cancelled - a
/// conversion still running is cancelled and waited for, the analysis audio is
/// disposed (which closes the WAV), then the WAV and the session's scratch
/// directory are deleted, all before <see cref="Completion"/> finishes.
/// </para>
/// <para>
/// <b>The Bad Words List is read on every snapshot</b>, not once: a change is
/// applied with <see cref="WatchProgress.WithBadWords"/>, which bumps the
/// revision and re-runs the rules over what has been heard without
/// transcribing again. That holds for a complete session too.
/// </para>
/// <para>
/// <b>Saved windows (W22).</b> Each window heard is saved, as words, with
/// <see cref="WindowStore.ForAnyPlan"/> under <see cref="SavedWindowsDigest"/>
/// and the engine's <see cref="IHearingKey"/>, and they are deleted once the
/// Transcript is saved. A session that finds some - its predecessor was
/// dropped after <see cref="WatchOptions.IdleTimeout"/>, or the server
/// restarted - finishes them as soon as it has a plan, so they are Coverage
/// before anything is heard and the scheduler never asks for them. Into the
/// provisional plan go only the windows the claimed duration fixes and the
/// plan holds exactly; the rest are resumed when the real plan is swapped in.
/// </para>
/// <para>
/// <b>Kept audio (W23).</b> With a <see cref="WatchAudioCache"/>, the download
/// is kept per video instead of in scratch, the session holds the video for
/// its whole run so a sweep cannot take it, and a later session opens it
/// instead of fetching - then carries on exactly as if it had fetched: same
/// title, same claimed duration and so the same provisional plan, the same
/// growing WAV in its own scratch directory. It is deleted once the Transcript
/// is saved, and when it will not convert: a session never fetches twice, and
/// the next one (after <see cref="WatchOptions.FailedRetention"/>) fetches
/// afresh.
/// </para>
/// </remarks>
[System.Diagnostics.CodeAnalysis.SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "The cancellation source has no timer and its WaitHandle is never read, so "
        + "it holds nothing to release; disposing it would race Cancel(), which may come from "
        + "any thread after the run has ended. JobManager keeps its per-job sources the same way."
)]
public sealed partial class WatchSession
{
    /// <summary>How many recent windows <see cref="WatchSnapshot.RealtimeFactor"/> is measured over.</summary>
    public const int ThroughputWindowCount = 3;

    /// <summary>A reason longer than this would flood the extension's overlay.</summary>
    private const int MaxReasonLength = 500;

    /// <summary>
    /// A window measured as taking no time at all (a fake clock, a coarse
    /// timer) is counted as this long, so the factor stays finite and
    /// serialisable.
    /// </summary>
    private static readonly TimeSpan MinimumWindowTime = TimeSpan.FromMilliseconds(1);

    private readonly Lock _gate = new();
    private readonly WatchSessionServices _services;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly TaskCompletionSource _completion = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );
    private readonly TaskCompletionSource _leftQueue = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );
    private readonly Queue<(double Seconds, TimeSpan Elapsed)> _recentWindows = new();

    private int _started;

    private WatchState _state = WatchState.Queued;
    private string? _reason;
    private WebAudioFailure? _failureKind;
    private string? _title;
    private double? _durationSeconds;
    private WatchProgress? _progress;
    private bool _fromCache;
    private double? _realtimeFactor;

    /// <summary>Where this session saves its windows; null when it cannot.</summary>
    private SavedWindows? _saved;

    /// <summary>How many windows were resumed rather than heard.</summary>
    private int _resumedCount;

    private double _playheadSeconds;
    private DateTimeOffset _lastHeartbeatAt;
    private DateTimeOffset? _endedAt;

    /// <summary>A session for <paramref name="video"/>, not started; it counts as heard from now.</summary>
    public WatchSession(VideoRef video, WatchSessionServices services)
    {
        ArgumentNullException.ThrowIfNull(video);
        ArgumentNullException.ThrowIfNull(services);

        Video = video;
        _services = services;
        _logger = services.Logger;
        CreatedAt = services.Time.GetUtcNow();
        _lastHeartbeatAt = CreatedAt;
    }

    /// <summary>The Web Video this session is for.</summary>
    public VideoRef Video { get; }

    /// <summary>
    /// Unique to this session, and carried by every snapshot as
    /// <see cref="WatchSnapshot.SessionId"/>: a replacement session for the same
    /// video has a different one, which is how a client learns that the
    /// revisions it holds belong to a session that is gone.
    /// </summary>
    public string Id { get; } = Guid.NewGuid().ToString("N");

    /// <summary>When the session was made.</summary>
    public DateTimeOffset CreatedAt { get; }

    /// <summary>Finishes, never faulted, once the run has ended and cleaned up (or was cancelled before it started).</summary>
    public Task Completion => _completion.Task;

    /// <summary>
    /// Finishes, never faulted, once the session is no longer
    /// <see cref="WatchState.Queued"/>: the Transcript cache has been looked up
    /// (a hit is Complete by then, a miss is Fetching) or the session ended.
    /// A manager waits on it briefly so a cached video's first answer is
    /// already complete (W17).
    /// </summary>
    public Task LeftQueue => _leftQueue.Task;

    /// <summary>Where the session is now.</summary>
    public WatchState State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    /// <summary>The playhead from the latest heartbeat, in seconds; 0 until one arrives.</summary>
    public double PlayheadSeconds
    {
        get
        {
            lock (_gate)
            {
                return _playheadSeconds;
            }
        }
    }

    /// <summary>When the latest heartbeat arrived (at first, when the session was made).</summary>
    public DateTimeOffset LastHeartbeatAt
    {
        get
        {
            lock (_gate)
            {
                return _lastHeartbeatAt;
            }
        }
    }

    /// <summary>When the session reached a terminal state; null while it is working.</summary>
    public DateTimeOffset? EndedAt
    {
        get
        {
            lock (_gate)
            {
                return _endedAt;
            }
        }
    }

    /// <summary>
    /// Record that the video is being watched, with its playhead at
    /// <paramref name="positionSeconds"/>. The next window chosen starts from
    /// there.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The position is negative, NaN or infinite.</exception>
    public void RecordHeartbeat(double positionSeconds)
    {
        ThrowIfNotAPosition(positionSeconds);

        lock (_gate)
        {
            _playheadSeconds = positionSeconds;
            _lastHeartbeatAt = _services.Time.GetUtcNow();
        }
    }

    /// <summary>
    /// Start the run in the background. Only the first call does anything, and
    /// none after <see cref="Cancel"/>.
    /// </summary>
    public void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            return;
        }

        _ = Task.Run(() => RunAsync(_cancellation.Token));
    }

    /// <summary>
    /// Stop the work: a download is killed, a window in flight abandoned, and
    /// the session ends <see cref="WatchState.Cancelled"/> after cleaning up.
    /// A session that has already ended keeps its state. Safe to call more
    /// than once, and from any thread.
    /// </summary>
    public void Cancel()
    {
        if (Interlocked.Exchange(ref _started, 1) == 0)
        {
            // Never started: there is nothing to clean up.
            End(WatchState.Cancelled, CancelledReason);
            _completion.TrySetResult();
        }

        _cancellation.Cancel();
    }

    /// <summary>
    /// The session as it stands, with the Bad Words List as it stands: a
    /// changed list is applied first (a new revision), an unchanged one costs
    /// nothing.
    /// </summary>
    public WatchSnapshot Snapshot()
    {
        bool analysed;
        lock (_gate)
        {
            analysed = _progress is not null;
        }

        var badWords = analysed ? TryGetBadWords() : null;

        WatchProgress? progress;
        WatchSnapshot snapshot;
        lock (_gate)
        {
            if (_progress is not null && badWords is not null)
            {
                _progress = _progress.WithBadWords(badWords);
            }

            progress = _progress;
            snapshot = new WatchSnapshot(
                Video,
                _state,
                _reason,
                _failureKind,
                _title,
                _durationSeconds,
                Analysis: null,
                progress?.FinishedWindows.Count ?? 0,
                progress?.Plan.Count ?? 0,
                _realtimeFactor,
                _fromCache
            )
            {
                SessionId = Id,
            };
        }

        // Built outside the lock: the first read of a revision runs the rules,
        // which is milliseconds, and the result is kept by the progress.
        return progress is null ? snapshot : snapshot with { Analysis = progress.Snapshot };
    }

    /// <summary>
    /// Whether a manager should drop this session at <paramref name="now"/>:
    /// working with no heartbeat for <see cref="WatchOptions.IdleTimeout"/>;
    /// complete for <see cref="WatchOptions.CompletedRetention"/> since its last
    /// heartbeat or completion, whichever is later; failed or unsupported for
    /// <see cref="WatchOptions.FailedRetention"/> since it ended, however often
    /// it is polled; cancelled at once.
    /// </summary>
    public bool IsExpired(DateTimeOffset now, WatchOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        lock (_gate)
        {
            return _state switch
            {
                WatchState.Complete => now - Later(_endedAt, _lastHeartbeatAt)
                    >= options.CompletedRetention,
                WatchState.Failed or WatchState.Unsupported => now - (_endedAt ?? now)
                    >= options.FailedRetention,
                WatchState.Cancelled => true,
                _ => now - _lastHeartbeatAt >= options.IdleTimeout,
            };
        }
    }

    internal static void ThrowIfNotAPosition(double positionSeconds)
    {
        if (!double.IsFinite(positionSeconds) || positionSeconds < 0.0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(positionSeconds),
                positionSeconds,
                "The playhead must be a finite, non-negative number of seconds."
            );
        }
    }

    private const string CancelledReason = "Cancelled.";

    /// <summary>What the analysis WAV is called in the session's scratch directory.</summary>
    public const string AnalysisWavName = "analysis.wav";

    /// <summary>
    /// How often a growing WAV is looked at again while nothing the viewer
    /// needs is on disk yet. FFmpeg writes about 400 s of analysis audio a
    /// second from Opus, so this is about one window's step of audio.
    /// </summary>
    public static readonly TimeSpan GrowthPollInterval = TimeSpan.FromMilliseconds(50);

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        string? scratch = null;
        string? wav = null;
        Task<string>? converting = null;
        var warming = Task.CompletedTask;
        using var conversion = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        // A stream (S01) is never downloaded: FFmpeg reads its link as it
        // converts, so there is no file to keep.
        var cache = Video.IsStream ? null : _services.AudioCache;

        // Before anything else, so no sweep can take the audio between the
        // Transcript lookup and the open; released before Completion.
        var hold = cache?.Hold(Video);

        try
        {
            var badWords = _services.BadWords.GetCurrent();

            if (await TryResumeAsync(badWords, cancellationToken).ConfigureAwait(false))
            {
                return;
            }

            _saved = _services.Windows?.ForAnyPlan(
                SavedWindowsDigest(Video),
                (_services.Engine as IHearingKey)?.HearingKey
            );

            // A miss: the model is needed, and loading it takes as long again
            // as a short video's fetch, so it loads while the audio is fetched.
            warming = WarmUpAsync(cancellationToken);

            scratch = Path.Combine(_services.ScratchDirectory, $"{Video.Key}-{Guid.NewGuid():N}");

            MoveTo(WatchState.Fetching);
            var audio = await FetchAsync(cache, scratch, cancellationToken).ConfigureAwait(false);

            lock (_gate)
            {
                _title = string.IsNullOrWhiteSpace(audio.Title) ? null : audio.Title;
                _durationSeconds = audio.DurationSeconds;
            }

            MoveTo(WatchState.Preparing);
            var source = audio.AudioPath;
            if (
                _services.Audio is IGrowingAudioPreparer preparer
                && _services.Engine is IGrowingAudioEngine engine
                && audio.DurationSeconds is { } claimed
                && TranscriptionWindows.FixedPrefixCount(claimed) > 0
            )
            {
                // Named before it exists, so the finally deletes it whatever
                // becomes of the conversion.
                var growing = Path.Combine(scratch, AnalysisWavName);
                wav = growing;
                converting = Task.Run(
                    async () =>
                    {
                        await preparer
                            .ConvertToAsync(source, growing, conversion.Token)
                            .ConfigureAwait(false);
                        return growing;
                    },
                    CancellationToken.None
                );

                await HearWhileConvertingAsync(
                        engine,
                        growing,
                        claimed,
                        converting,
                        warming,
                        badWords,
                        cancellationToken
                    )
                    .ConfigureAwait(false);
            }
            else
            {
                converting = Task.Run(
                    () => _services.Audio.PadStartAsync(source, 0.0, conversion.Token),
                    CancellationToken.None
                );
            }

            try
            {
                wav = await converting.ConfigureAwait(false);
            }
            catch (Exception) when (cache is not null && !cancellationToken.IsCancellationRequested)
            {
                // FFmpeg could not read it: whatever is wrong with it, a later
                // session must not trip over the same file.
                cache.Delete(Video);
                throw;
            }

            await warming.ConfigureAwait(false);
            var analysis = await _services
                .Engine.OpenAsync(wav, InferencePriority.High, cancellationToken)
                .ConfigureAwait(false);
            await using (analysis.ConfigureAwait(false))
            {
                var saved = await LoadSavedAsync(analysis.Windows, cancellationToken)
                    .ConfigureAwait(false);
                lock (_gate)
                {
                    // After hearing the WAV as it grew, the real plan replaces
                    // the provisional one; the windows heard are in it unchanged.
                    _progress =
                        ReplanOrForget(_progress, analysis.Windows, analysis.DurationSeconds)
                        ?? WatchProgress.Start(
                            analysis.Windows,
                            analysis.DurationSeconds,
                            badWords,
                            _services.Padding
                        );
                    _progress = Resume(_progress, saved, analysis.Windows.Count);
                    _durationSeconds = analysis.DurationSeconds;
                    _state = WatchState.Transcribing;
                }

                await TranscribeAsync(
                        analysis,
                        analysis.Windows.Count,
                        static () => true,
                        cancellationToken
                    )
                    .ConfigureAwait(false);
            }

            if (await SaveAsync(cancellationToken).ConfigureAwait(false))
            {
                // Only once the Transcript is saved: until then they are all
                // the next session would have.
                _services.Windows?.Clear(SavedWindowsDigest(Video));
                cache?.Delete(Video);
            }

            End(WatchState.Complete, reason: null);
            LogComplete(Video.Key);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            End(WatchState.Cancelled, CancelledReason);
            LogCancelled(Video.Key);
        }
        catch (WebAudioException exception)
        {
            var reason = string.IsNullOrWhiteSpace(exception.Reason)
                ? exception.Message
                : exception.Reason;

            End(
                exception.IsUnsupported ? WatchState.Unsupported : WatchState.Failed,
                reason,
                exception.Kind
            );
            LogFetchFailed(Video.Key, exception.Kind, reason);
        }
        catch (Exception exception)
        {
            End(WatchState.Failed, exception.Message);
            LogFailed(exception, Video.Key);
        }
        finally
        {
            if (converting is not null)
            {
                // A conversion the session no longer needs is stopped, and one
                // that finished is deleted whether or not it was used.
                await conversion.CancelAsync().ConfigureAwait(false);
                try
                {
                    // The growing path named the WAV already; this is the same path.
                    wav = await converting.ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // Its failure, if it mattered, has been reported already;
                    // the preparer deletes a render that failed.
                }
            }

            // The audio was disposed on the way out of its using block, so the
            // WAV is no longer held open.
            TryDeleteFile(wav);
            TryDeleteDirectory(scratch);

            // Never faults. Waited for so that a session that has finished has
            // nothing of its own still running on the engine.
            await warming.ConfigureAwait(false);
            hold?.Dispose();
            _completion.TrySetResult();
        }
    }

    /// <summary>
    /// The video's audio: the kept download when there is a trustworthy one,
    /// else fetched - into the cache when there is one, into
    /// <paramref name="scratch"/> otherwise.
    /// </summary>
    private async Task<WebAudio> FetchAsync(
        WatchAudioCache? cache,
        string scratch,
        CancellationToken cancellationToken
    )
    {
        if (cache is null)
        {
            return await _services
                .Source.FetchAudioAsync(Video, scratch, cancellationToken)
                .ConfigureAwait(false);
        }

        if (cache.TryOpen(Video) is { } kept)
        {
            LogKeptAudio(Video.Key);
            return kept;
        }

        return await cache
            .FetchAsync(_services.Source, Video, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Load the model in the background, on a thread of its own because
    /// whisper.cpp loads synchronously. Never faults: a model that cannot load
    /// fails the open that follows with the same error, which is where the
    /// session reports it.
    /// </summary>
    private Task WarmUpAsync(CancellationToken cancellationToken) =>
        Task.Run(
            async () =>
            {
                try
                {
                    await _services.Engine.WarmUpAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    // The session is ending anyway.
                }
                catch (Exception exception)
                {
                    LogWarmUpFailed(exception, Video.Key);
                }
            },
            CancellationToken.None
        );

    /// <summary>
    /// Complete straight from the Transcript cache, if it holds this video.
    /// </summary>
    /// <remarks>
    /// The store matches digests ignoring case (they were MD5 hex), but a
    /// YouTube ID is case-sensitive, so a Transcript saved under a key that
    /// differs only in case is a different video's and is treated as a miss.
    /// </remarks>
    private async Task<bool> TryResumeAsync(
        BadWordsList badWords,
        CancellationToken cancellationToken
    )
    {
        var cached = await _services
            .Transcripts.FindAsync(Video.Key, cancellationToken)
            .ConfigureAwait(false);

        if (cached is null || !string.Equals(cached.FileHash, Video.Key, StringComparison.Ordinal))
        {
            return false;
        }

        var progress = WatchProgress.FromTranscript(
            new TranscriptionResult(cached.Segments, cached.Words),
            badWords,
            _services.Padding
        );

        lock (_gate)
        {
            _progress = progress;
            _durationSeconds = progress.DurationSeconds;
            _fromCache = true;
        }

        End(WatchState.Complete, reason: null);
        LogResumed(Video.Key);

        // Only left over if a delete failed once the Transcript was saved.
        _services.AudioCache?.Delete(Video);
        return true;
    }

    /// <summary>
    /// Hear the analysis WAV while <paramref name="converting"/> is still
    /// writing it: each time round, the windows that are fully written and
    /// fixed are the ones the scheduler may choose from, and when none of them
    /// is wanted the file is looked at again shortly. Stops as soon as the
    /// conversion has ended, however it ended. Leaves <see cref="_progress"/>
    /// on a provisional plan of <paramref name="claimed"/> seconds whose heard
    /// windows are exactly the real plan's, or null when nothing was heard.
    /// </summary>
    private async Task HearWhileConvertingAsync(
        IGrowingAudioEngine engine,
        string wav,
        double claimed,
        Task converting,
        Task warming,
        BadWordsList badWords,
        CancellationToken cancellationToken
    )
    {
        await warming.ConfigureAwait(false);

        IGrowingAnalysisAudio? analysis;
        while (
            (
                analysis = await engine
                    .OpenGrowingAsync(wav, claimed, InferencePriority.High, cancellationToken)
                    .ConfigureAwait(false)
            )
                is null
        )
        {
            if (!await WaitForMoreAsync(converting, cancellationToken).ConfigureAwait(false))
            {
                return;
            }
        }

        CrashTrace.Write("session.growing.open", $"{Video.Key} claimed={claimed:F0}");
        await using (analysis.ConfigureAwait(false))
        {
            var plan = analysis.Windows;

            // Only the windows the claim fixes: the real plan is certain to
            // hold those unchanged, which WithPlan insists on. The others wait
            // for the real plan.
            var saved = await LoadSavedAsync(plan, cancellationToken).ConfigureAwait(false);
            var resumable = TranscriptionWindows.FixedPrefixCount(claimed);
            if (saved.Keys.Any(index => index < resumable))
            {
                lock (_gate)
                {
                    _progress = Resume(
                        WatchProgress.Start(plan, claimed, badWords, _services.Padding),
                        saved,
                        resumable
                    );
                    _durationSeconds = claimed;
                    _state = WatchState.Transcribing;
                }
            }
            while (!converting.IsCompleted)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var usable = TranscriptionWindows.HearableWhileWriting(
                    analysis.WrittenSeconds,
                    claimed
                );
                int? next = null;
                var started = false;
                double playhead;
                lock (_gate)
                {
                    playhead = _playheadSeconds;
                    if (
                        _progress is null
                        && usable > 0
                        && _playheadSeconds < plan[usable - 1].KeepTo
                    )
                    {
                        // The first window the viewer needs is on disk.
                        _progress = WatchProgress.Start(plan, claimed, badWords, _services.Padding);
                        _durationSeconds = claimed;
                        _state = WatchState.Transcribing;
                        started = true;
                    }

                    if (_progress is not null)
                    {
                        next = NextWindow(_progress, usable, _playheadSeconds);
                    }
                }

                if (started)
                {
                    LogHearingWhileConverting(Video.Key, playhead, analysis.WrittenSeconds);
                }

                if (next is { } index)
                {
                    await HearAsync(analysis, index, cancellationToken).ConfigureAwait(false);
                }
                else if (
                    !await WaitForMoreAsync(converting, cancellationToken).ConfigureAwait(false)
                )
                {
                    return;
                }
            }
        }
    }

    /// <summary>
    /// Wait a moment for more of the WAV to be written; false once the
    /// conversion has ended. Real time, not the session's clock: what is
    /// awaited is FFmpeg, and tests fake the clock to measure throughput.
    /// </summary>
    private static async Task<bool> WaitForMoreAsync(
        Task converting,
        CancellationToken cancellationToken
    )
    {
        await Task.WhenAny(converting, Task.Delay(GrowthPollInterval, cancellationToken))
            .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return !converting.IsCompleted;
    }

    /// <summary>
    /// Windows one at a time, each chosen from the latest playhead and the
    /// windows finished so far, among the first <paramref name="usable"/> of
    /// the plan (all of them once the whole WAV is open), for as long as
    /// <paramref name="carryOn"/> says.
    /// </summary>
    private async Task TranscribeAsync(
        IAnalysisAudio analysis,
        int usable,
        Func<bool> carryOn,
        CancellationToken cancellationToken
    )
    {
        while (carryOn())
        {
            cancellationToken.ThrowIfCancellationRequested();

            int? next;
            lock (_gate)
            {
                next = NextWindow(_progress!, usable, _playheadSeconds);
            }

            if (next is not { } index)
            {
                return;
            }

            await HearAsync(analysis, index, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Hear window <paramref name="index"/> and add it to the progress.</summary>
    private async Task HearAsync(
        IAnalysisAudio analysis,
        int index,
        CancellationToken cancellationToken
    )
    {
        var started = _services.Time.GetTimestamp();
        var heard = await analysis
            .TranscribeWindowAsync(index, cancellationToken)
            .ConfigureAwait(false);
        var elapsed = _services.Time.GetElapsedTime(started);

        TranscriptionWindow window;
        lock (_gate)
        {
            // Swapped under the lock so a Bad Words List change applied by a
            // snapshot in the meantime is kept.
            var progress = _progress!;
            _progress = progress.With(index, heard);
            window = progress.Plan[index];
            RecordThroughput(ShareSeconds(window, progress.DurationSeconds), elapsed);
        }

        if (_saved is { } saved)
        {
            try
            {
                // Not cancelled: the window has cost the GPU its time, and a
                // session cancelled because it was dropped is exactly the one
                // whose windows the next session wants.
                await saved
                    .SaveAsync(index, window, heard, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                // Costs a later session this window, not this one its Hits.
                LogWindowSaveFailed(exception, Video.Key, index);
            }
        }
    }

    /// <summary>
    /// The name a video's saved windows go under: <see cref="WindowStore"/>
    /// wants letters and digits, and a <see cref="VideoRef.Key"/> has a dash
    /// and is case-sensitive while folder names are not, so it is hashed.
    /// "watch" in front is not hexadecimal, so it can never be a file's MD5
    /// content digest - whose job would otherwise clear this video's windows -
    /// and 128 bits of SHA-256 will not collide between two videos.
    /// </summary>
    public static string SavedWindowsDigest(VideoRef video)
    {
        ArgumentNullException.ThrowIfNull(video);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(video.Key));
        return "watch" + Convert.ToHexStringLower(hash.AsSpan(0, 16));
    }

    /// <summary>
    /// The saved windows <paramref name="plan"/> holds exactly, by index;
    /// none when nothing is saved for this session. A store that cannot be
    /// read costs the windows, never the session.
    /// </summary>
    private async Task<IReadOnlyDictionary<int, TranscriptionResult>> LoadSavedAsync(
        IReadOnlyList<TranscriptionWindow> plan,
        CancellationToken cancellationToken
    )
    {
        if (_saved is null)
        {
            return new Dictionary<int, TranscriptionResult>();
        }

        try
        {
            return await _saved.LoadAsync(plan, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogWindowsUnreadable(exception, Video.Key);
            return new Dictionary<int, TranscriptionResult>();
        }
    }

    /// <summary>
    /// <paramref name="progress"/> with every saved window below
    /// <paramref name="limit"/> that it has not finished finished, in index
    /// order. Called under the lock.
    /// </summary>
    private WatchProgress Resume(
        WatchProgress progress,
        IReadOnlyDictionary<int, TranscriptionResult> saved,
        int limit
    )
    {
        var resumed = 0;
        foreach (var (index, heard) in saved.OrderBy(pair => pair.Key))
        {
            if (index < limit && !progress.IsFinished(index))
            {
                progress = progress.With(index, heard);
                resumed++;
            }
        }

        if (resumed > 0)
        {
            _resumedCount += resumed;
            LogResumedWindows(Video.Key, resumed, progress.Plan.Count);
        }

        return progress;
    }

    /// <summary>
    /// <see cref="WatchProgress.WithPlan"/>, or null with no progress yet. If
    /// a resumed window is not in the real plan - only possible if the video's
    /// audio changed under the same key since it was saved - the saved windows
    /// are deleted before the failure is thrown, so the next session starts
    /// afresh instead of failing the same way. Called under the lock.
    /// </summary>
    private WatchProgress? ReplanOrForget(
        WatchProgress? progress,
        IReadOnlyList<TranscriptionWindow> plan,
        double durationSeconds
    )
    {
        try
        {
            return progress?.WithPlan(plan, durationSeconds);
        }
        catch (ArgumentException) when (_resumedCount > 0)
        {
            _services.Windows?.Clear(SavedWindowsDigest(Video));
            _services.AudioCache?.Delete(Video);
            throw;
        }
    }

    /// <summary>
    /// The window to hear next. With only the first <paramref name="usable"/>
    /// windows available (the WAV is still being written), none once the
    /// viewer is past them - more of the file is what they are waiting for -
    /// and otherwise the scheduler's choice with the rest counted as not to be
    /// asked for.
    /// </summary>
    private static int? NextWindow(WatchProgress progress, int usable, double playheadSeconds)
    {
        var plan = progress.Plan;
        if (usable >= plan.Count)
        {
            return WindowScheduler.Next(plan, progress.FinishedWindows, playheadSeconds);
        }

        if (usable == 0 || playheadSeconds >= plan[usable - 1].KeepTo)
        {
            return null;
        }

        return WindowScheduler.Next(
            plan,
            progress.FinishedWindows.Concat(Enumerable.Range(usable, plan.Count - usable)),
            playheadSeconds
        );
    }

    /// <summary>
    /// Save the stitched Transcript under the video's key; whether it was. A
    /// cache that cannot be written costs the next viewing a transcription; it
    /// does not take the finished Hits away from this one, so a failure is
    /// logged, not thrown.
    /// </summary>
    private async Task<bool> SaveAsync(CancellationToken cancellationToken)
    {
        WatchProgress progress;
        string baseName;
        lock (_gate)
        {
            progress = _progress!;
            baseName = _title ?? Video.Key;
        }

        var heard = progress.Snapshot.Transcript;
        var transcript = new Transcript(
            Transcript.CurrentVersion,
            Video.Key,
            heard.Segments,
            heard.Words
        );

        try
        {
            await _services
                .Transcripts.SaveAsync(transcript, baseName, cancellationToken)
                .ConfigureAwait(false);
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogSaveFailed(exception, Video.Key);
            return false;
        }
    }

    /// <summary>
    /// Seconds of the timeline a window makes final: its share, clamped to the
    /// file (the first share starts at minus infinity, the last ends at plus).
    /// </summary>
    private static double ShareSeconds(TranscriptionWindow window, double durationSeconds) =>
        Math.Max(0.0, Math.Min(window.KeepTo, durationSeconds) - Math.Max(window.KeepFrom, 0.0));

    /// <summary>Called under the lock.</summary>
    private void RecordThroughput(double seconds, TimeSpan elapsed)
    {
        _recentWindows.Enqueue(
            (seconds, elapsed < MinimumWindowTime ? MinimumWindowTime : elapsed)
        );
        while (_recentWindows.Count > ThroughputWindowCount)
        {
            _recentWindows.Dequeue();
        }

        var heard = _recentWindows.Sum(w => w.Seconds);
        var took = _recentWindows.Sum(w => w.Elapsed.TotalSeconds);
        _realtimeFactor = heard / took;
    }

    private BadWordsList? TryGetBadWords()
    {
        try
        {
            return _services.BadWords.GetCurrent();
        }
        catch (Exception exception)
        {
            // The list in use stays in force: a bad edit must not stop the
            // censoring of a video already being watched.
            LogBadWordsUnreadable(exception, Video.Key);
            return null;
        }
    }

    private void MoveTo(WatchState state)
    {
        lock (_gate)
        {
            _state = state;
        }

        CrashTrace.Write("session.state", $"{Video.Key} {state}");

        _leftQueue.TrySetResult();
    }

    private void End(WatchState state, string? reason, WebAudioFailure? failureKind = null)
    {
        lock (_gate)
        {
            if (_state.IsTerminal())
            {
                return;
            }

            _state = state;
            _reason = reason is { Length: > MaxReasonLength } ? reason[..MaxReasonLength] : reason;
            _failureKind = failureKind;
            _endedAt = _services.Time.GetUtcNow();
        }

        CrashTrace.Write("session.end", $"{Video.Key} {state} {reason}");

        _leftQueue.TrySetResult();
    }

    private static DateTimeOffset Later(DateTimeOffset? first, DateTimeOffset second) =>
        first is { } value && value > second ? value : second;

    private static void TryDeleteFile(string? path)
    {
        if (path is null)
        {
            return;
        }

        try
        {
            File.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void TryDeleteDirectory(string? path)
    {
        if (path is null || !Directory.Exists(path))
        {
            return;
        }

        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Watch Session {Key}: served from the Transcript cache"
    )]
    private partial void LogResumed(string key);

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Watch Session {Key}: every window heard, Transcript saved"
    )]
    private partial void LogComplete(string key);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Watch Session {Key}: the model could not be loaded ahead of the audio; opening it will try again"
    )]
    private partial void LogWarmUpFailed(Exception exception, string key);

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Watch Session {Key}: hearing from the playhead at {Playhead} s with {Written} s of the analysis audio written; the rest is still converting"
    )]
    private partial void LogHearingWhileConverting(string key, double playhead, double written);

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Watch Session {Key}: converting the audio kept from an earlier session; nothing to fetch"
    )]
    private partial void LogKeptAudio(string key);

    [LoggerMessage(Level = LogLevel.Information, Message = "Watch Session {Key}: cancelled")]
    private partial void LogCancelled(string key);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Watch Session {Key}: audio could not be fetched ({Kind}): {Reason}"
    )]
    private partial void LogFetchFailed(string key, WebAudioFailure kind, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Watch Session {Key}: failed")]
    private partial void LogFailed(Exception exception, string key);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Watch Session {Key}: the Transcript could not be saved to the cache"
    )]
    private partial void LogSaveFailed(Exception exception, string key);

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Watch Session {Key}: resumed {Count} of {Total} windows an earlier session heard"
    )]
    private partial void LogResumedWindows(string key, int count, int total);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Watch Session {Key}: window {Index} could not be saved for a later session"
    )]
    private partial void LogWindowSaveFailed(Exception exception, string key, int index);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Watch Session {Key}: the windows an earlier session saved could not be read; hearing them again"
    )]
    private partial void LogWindowsUnreadable(Exception exception, string key);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Watch Session {Key}: the Bad Words List could not be reread; keeping the one in use"
    )]
    private partial void LogBadWordsUnreadable(Exception exception, string key);
}
