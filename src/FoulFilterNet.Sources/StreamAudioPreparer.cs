using System.Globalization;
using System.Text.RegularExpressions;
using FoulFilterNet.Domain.Abstractions;
using FoulFilterNet.Media;

namespace FoulFilterNet.Sources;

/// <summary>
/// Converts a stream's audio (S01) straight from its link, and hands every
/// ordinary path to the real preparer.
/// </summary>
/// <remarks>
/// <para>
/// <b>The timeline is the player's.</b> A film's audio may start after its
/// picture, and a WAV has no timestamps, so without <c>first_pts=0</c> every
/// Hit would be early by the difference. <c>async=1</c> fills later gaps the
/// same way.
/// </para>
/// <para>
/// <b>No error repeats the link.</b> <see cref="FFmpegException"/> quotes the
/// whole command and FFmpeg quotes redirects, and a session's failure is both
/// logged and served, so failures are rethrown scrubbed.
/// </para>
/// </remarks>
public sealed partial class StreamAudioPreparer(
    IAudioPreparer inner,
    IFFmpegRunner runner,
    StreamLinks links
) : IAudioPreparer, IGrowingAudioPreparer
{
    private const string Hidden = "<link>";

    /// <summary>
    /// Before <c>-i</c>. The whitelist keeps a playlist from naming local
    /// files; the rest rides out a dropped connection part way through a film.
    /// </summary>
    public static IReadOnlyList<string> InputOptions { get; } =
    [
        "-protocol_whitelist",
        "http,https,tcp,tls,crypto",
        "-rw_timeout",
        "30000000",
        "-reconnect",
        "1",
        "-reconnect_on_network_error",
        "1",
        "-reconnect_delay_max",
        "10",
    ];

    /// <summary>FFmpeg's arguments for a link, kept pure so they can be asserted.</summary>
    public static IReadOnlyList<string> BuildArguments(StreamLink link, string outputPath)
    {
        ArgumentNullException.ThrowIfNull(link);
        var map = link.AudioStream is { } index
            ? string.Create(CultureInfo.InvariantCulture, $"0:{index}")
            : "0:a:0";
        return
        [
            "-y",
            "-loglevel",
            "error",
            .. InputOptions,
            "-i",
            link.Url,
            "-map",
            map,
            "-af",
            "aresample=async=1:first_pts=0",
            "-ac",
            "1",
            "-ar",
            "16000",
            "-acodec",
            "pcm_s16le",
            outputPath,
        ];
    }

    /// <summary>What FFmpeg said, with every link taken out.</summary>
    public static string Scrub(FFmpegException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var said = Link().Replace(exception.StandardError.Trim(), Hidden);
        return said.Length == 0
            ? string.Create(CultureInfo.InvariantCulture, $"FFmpeg exit code {exception.ExitCode}")
            : said;
    }

    /// <inheritdoc />
    public async Task ConvertToAsync(
        string audioPath,
        string outputPath,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(audioPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        if (!links.TryResolve(audioPath, out var link))
        {
            if (inner is not IGrowingAudioPreparer growing)
            {
                throw new NotSupportedException("The audio preparer cannot write a growing WAV.");
            }

            await growing
                .ConvertToAsync(audioPath, outputPath, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        if (Path.GetDirectoryName(Path.GetFullPath(outputPath)) is { } directory)
        {
            Directory.CreateDirectory(directory);
        }

        try
        {
            await runner
                .RunFFmpegAsync(BuildArguments(link, outputPath), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (FFmpegException exception)
        {
            TryDelete(outputPath);
            throw new FFmpegException($"The stream could not be read: {Scrub(exception)}");
        }
        catch
        {
            TryDelete(outputPath);
            throw;
        }
    }

    /// <inheritdoc />
    /// <remarks>A session pads a stream only when it is too short to hear while it converts, always by nothing.</remarks>
    public async Task<string> PadStartAsync(
        string audioPath,
        double offsetSeconds,
        CancellationToken cancellationToken = default
    )
    {
        if (!links.TryResolve(audioPath, out _))
        {
            return await inner
                .PadStartAsync(audioPath, offsetSeconds, cancellationToken)
                .ConfigureAwait(false);
        }

        ArgumentOutOfRangeException.ThrowIfNotEqual(offsetSeconds, 0.0);
        var output = Path.Combine(Path.GetTempPath(), $"ffn_stream_{Guid.NewGuid():N}.wav");
        await ConvertToAsync(audioPath, output, cancellationToken).ConfigureAwait(false);
        return output;
    }

    /// <inheritdoc />
    public Task ExtractAudioTrackAsync(
        string videoPath,
        string outputPath,
        CancellationToken cancellationToken = default
    ) => inner.ExtractAudioTrackAsync(videoPath, outputPath, cancellationToken);

    /// <inheritdoc />
    public Task<string> CropAsync(
        string audioPath,
        double offsetSeconds,
        double durationSeconds,
        CancellationToken cancellationToken = default
    ) => inner.CropAsync(audioPath, offsetSeconds, durationSeconds, cancellationToken);

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [GeneratedRegex(@"https?:/\S+", RegexOptions.IgnoreCase)]
    private static partial Regex Link();
}
