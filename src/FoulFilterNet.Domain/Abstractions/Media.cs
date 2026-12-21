namespace FoulFilterNet.Domain.Abstractions;

/// <summary>
/// Inspects a media file. Backed by FFprobe rather than libmagic: FFmpeg is
/// already a hard dependency and can answer "does this have a video stream?"
/// authoritatively.
/// </summary>
public interface IMediaProber
{
    Task<MediaInfo> ProbeAsync(string path, CancellationToken cancellationToken = default);
}

/// <summary>Produces the derived audio the analysis stages work from.</summary>
public interface IAudioPreparer
{
    /// <summary>Extract a video's audio track so it can be transcribed.</summary>
    Task ExtractAudioTrackAsync(
        string videoPath,
        string outputPath,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Prepend silence, shifting every chunk boundary for the Rescan Pass.
    /// Returns the path of a temporary file the caller owns and must delete.
    /// </summary>
    Task<string> PadStartAsync(
        string audioPath,
        double offsetSeconds,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Extract a mono 16 kHz span. Returns the path of a temporary file the
    /// caller owns and must delete.
    /// </summary>
    Task<string> CropAsync(
        string audioPath,
        double offsetSeconds,
        double durationSeconds,
        CancellationToken cancellationToken = default
    );
}

/// <summary>Renders the Censor Method onto a media file.</summary>
public interface IMediaEditor
{
    Task CensorAudioAsync(
        string inputPath,
        IReadOnlyList<Hit> hits,
        CensorMethod method,
        string outputPath,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// Censor a video's audio while stream-copying its frames. Implementations
    /// fall back to <see cref="CensorMethod.Silence"/> when asked for
    /// <see cref="CensorMethod.Remove"/>, since cutting would desynchronise the
    /// picture.
    /// </summary>
    Task CensorVideoAsync(
        string inputPath,
        IReadOnlyList<Hit> hits,
        CensorMethod method,
        string outputPath,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    /// <see cref="CensorAudioAsync(string, IReadOnlyList{Hit}, CensorMethod, string, CancellationToken)"/>,
    /// writing whatever the render needs on the way (the filtergraph script) into
    /// <paramref name="scratchDirectory"/>, the job's own, so nothing is left in
    /// a shared folder. An editor with nothing to write ignores it.
    /// </summary>
    Task CensorAudioAsync(
        string inputPath,
        IReadOnlyList<Hit> hits,
        CensorMethod method,
        string outputPath,
        string scratchDirectory,
        CancellationToken cancellationToken = default
    ) => CensorAudioAsync(inputPath, hits, method, outputPath, cancellationToken);

    /// <summary>
    /// <see cref="CensorVideoAsync(string, IReadOnlyList{Hit}, CensorMethod, string, CancellationToken)"/>,
    /// with the job's scratch directory for the render's temporary files.
    /// </summary>
    Task CensorVideoAsync(
        string inputPath,
        IReadOnlyList<Hit> hits,
        CensorMethod method,
        string outputPath,
        string scratchDirectory,
        CancellationToken cancellationToken = default
    ) => CensorVideoAsync(inputPath, hits, method, outputPath, cancellationToken);
}

/// <summary>
/// An <see cref="IAudioPreparer"/> that can write the analysis WAV to a path
/// the caller chooses, so the caller can read it while it is being written.
/// </summary>
/// <remarks>
/// A Watch Session uses it to hear the windows at the viewer's playhead as
/// soon as they are on disk, instead of waiting for the whole conversion (L01;
/// it replaced W17's separate head conversion). It is a separate interface so
/// a preparer that cannot promise the file below simply does not offer it, and
/// the session waits for <see cref="IAudioPreparer.PadStartAsync"/> as before.
/// </remarks>
public interface IGrowingAudioPreparer
{
    /// <summary>
    /// Write exactly the analysis WAV <see cref="IAudioPreparer.PadStartAsync"/>
    /// would write for <paramref name="audioPath"/> with no offset, to
    /// <paramref name="outputPath"/>, front to back: every sample, once on
    /// disk, is final, and the file can be opened for reading (sharing write
    /// access) while it grows. Only the header's sizes are filled in at the
    /// end. A render that fails or is cancelled is deleted, if nobody holds it
    /// open; the caller owns the file either way.
    /// </summary>
    Task ConvertToAsync(
        string audioPath,
        string outputPath,
        CancellationToken cancellationToken = default
    );
}
