using FoulFilterNet.Media;

namespace FoulFilterNet.Sources;

/// <summary>
/// The <c>stream</c> provider (S01): "fetches" another player's stream by
/// probing it, and hands every other video to the real source. Nothing is
/// downloaded here. The <see cref="WebAudio.AudioPath"/> is a
/// <see cref="StreamLinks.PathOf"/>, which <see cref="StreamAudioPreparer"/>
/// has FFmpeg read as it converts, so the first windows are heard while the
/// rest of a film is still arriving.
/// </summary>
public sealed class StreamAudioSource(
    IWebAudioSource inner,
    IFFmpegRunner runner,
    StreamLinks links
) : IWebAudioSource
{
    /// <summary>FFprobe's arguments for a link, kept pure so they can be asserted.</summary>
    public static IReadOnlyList<string> BuildProbeArguments(string url) =>
        [
            "-v",
            "error",
            .. StreamAudioPreparer.InputOptions,
            "-print_format",
            "json",
            "-show_format",
            "-show_streams",
            url,
        ];

    /// <inheritdoc />
    public async Task<WebAudio> FetchAudioAsync(
        VideoRef video,
        string directory,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(video);
        if (!video.IsStream)
        {
            return await inner
                .FetchAudioAsync(video, directory, cancellationToken)
                .ConfigureAwait(false);
        }

        var path = StreamLinks.PathOf(video);
        if (!links.TryResolve(path, out var link))
        {
            throw Failure(video, WebAudioFailure.Unavailable, "The stream's link is not known.");
        }

        double duration;
        try
        {
            var probe = await runner
                .RunFFprobeAsync(BuildProbeArguments(link.Url), cancellationToken)
                .ConfigureAwait(false);
            duration = FFprobeReport.Parse(probe.StandardOutput).DurationSeconds;
        }
        catch (FFmpegException exception)
        {
            // Not kept as the inner exception: its message is the whole command.
            throw Failure(
                video,
                WebAudioFailure.Network,
                $"The stream could not be read: {StreamAudioPreparer.Scrub(exception)}"
            );
        }

        if (duration <= 0.0)
        {
            throw Failure(
                video,
                WebAudioFailure.Unsupported,
                "The stream has no known length, so it is live or not a video."
            );
        }

        return new WebAudio(
            video,
            Title: string.Empty,
            DurationSeconds: duration,
            AudioPath: path,
            Extension: string.Empty,
            FormatId: null,
            Codec: null,
            JsRuntimeMissing: false
        );
    }

    /// <summary>The real source's answer: streams need neither yt-dlp nor Deno.</summary>
    public Task<WebVideoAvailability> CheckAvailabilityAsync(
        CancellationToken cancellationToken = default
    ) => inner.CheckAvailabilityAsync(cancellationToken);

    private static WebAudioException Failure(VideoRef video, WebAudioFailure kind, string reason) =>
        new(video, kind, reason, reason);
}
