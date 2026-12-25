using FoulFilterNet.Domain;

namespace FoulFilterNet.Media;

/// <summary>Cuts a stretch out of a media file's audio, to listen to and to score.</summary>
public interface IAudioClipper
{
    /// <summary>
    /// Write <paramref name="startSeconds"/> to <paramref name="endSeconds"/> of
    /// <paramref name="inputPath"/>'s audio to <paramref name="outputPath"/> as FLAC,
    /// at the source's own sample rate and channels. A null end runs to the end of
    /// the audio, wherever the container claims that is. A failed or cancelled cut
    /// leaves no file.
    /// </summary>
    Task CutAsync(
        string inputPath,
        double startSeconds,
        double? endSeconds,
        string outputPath,
        CancellationToken cancellationToken = default
    );
}

/// <summary><see cref="IAudioClipper"/> over FFmpeg.</summary>
/// <remarks>
/// <para>
/// <b>Output-side <c>atrim</c>, never an input <c>-ss</c>.</b> An input seek lands
/// 8 ms late on opus (docs/08-long-media-plan.md), and a clip is kept precisely to
/// measure edges. The price is decoding everything before the clip.
/// </para>
/// <para>
/// <b>Time is counted in samples.</b> <c>asetpts=N/SR/TB</c> renumbers the audio from
/// its first decoded sample, which is how the analysis WAV's timeline works: a WAV
/// carries no timestamps. So second 22 of the clip's source is second 22 of what
/// Whisper heard, even in a container whose audio starts late or has gaps.
/// </para>
/// </remarks>
public sealed class FFmpegAudioClipper : IAudioClipper
{
    private readonly IFFmpegRunner _runner;

    public FFmpegAudioClipper(IFFmpegRunner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        _runner = runner;
    }

    /// <summary>The argument list, kept pure so it can be asserted on its own.</summary>
    public static IReadOnlyList<string> BuildArguments(
        string inputPath,
        double startSeconds,
        double? endSeconds,
        string outputPath
    )
    {
        var end = endSeconds is { } to ? $":end={Times.ToFixed(to)}" : string.Empty;
        return FFmpegArguments.Quiet(
            "-i",
            inputPath,
            "-vn",
            "-af",
            $"asetpts=N/SR/TB,atrim=start={Times.ToFixed(startSeconds)}{end},asetpts=PTS-STARTPTS",
            "-c:a",
            "flac",
            // A lossy source decodes to float, which FLAC would keep as 24-bit:
            // twice the size for bits the source never had.
            "-sample_fmt",
            "s16",
            outputPath
        );
    }

    /// <inheritdoc />
    public async Task CutAsync(
        string inputPath,
        double startSeconds,
        double? endSeconds,
        string outputPath,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ArgumentOutOfRangeException.ThrowIfNegative(startSeconds);
        if (endSeconds is { } end)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(end, startSeconds);
        }

        try
        {
            await _runner
                .RunFFmpegAsync(
                    BuildArguments(inputPath, startSeconds, endSeconds, outputPath),
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        catch
        {
            TryDelete(outputPath);
            throw;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
