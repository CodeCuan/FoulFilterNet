using FoulFilterNet.Domain;
using FoulFilterNet.Domain.Abstractions;

namespace FoulFilterNet.Transcription;

/// <summary>
/// One pass of a batch transcription, as it is about to be heard: the audio
/// is converted and opened, so its window plan is known (L02).
/// </summary>
/// <param name="HearingKey">
/// Everything about the engine that changes what a window hears
/// (<see cref="IHearingKey.HearingKey"/>), or null when the engine cannot say,
/// in which case nothing it hears may be saved for a later run.
/// </param>
/// <param name="OffsetSeconds">The silence in front of the audio: 0, or the Rescan Pass's offset.</param>
/// <param name="DurationSeconds">The opened audio's length, padding included.</param>
/// <param name="Windows">The plan, on the padded timeline.</param>
public sealed record WindowPass(
    string? HearingKey,
    double OffsetSeconds,
    double DurationSeconds,
    IReadOnlyList<TranscriptionWindow> Windows
);

/// <summary>
/// Where a batch transcription keeps the windows it has heard, so a cancelled,
/// crashed or rebooted job resumes from the first missing window rather than
/// from the start (L02), and where it says how far it has got.
/// </summary>
public interface IWindowJournal
{
    /// <summary>
    /// A pass is starting. Returns the windows already heard for exactly this
    /// pass, by index, on the window's own timeline - empty when there are
    /// none, or none this pass can trust.
    /// </summary>
    Task<IReadOnlyDictionary<int, TranscriptionResult>> BeginAsync(
        WindowPass pass,
        CancellationToken cancellationToken = default
    );

    /// <summary>Window <paramref name="index"/> of the pass has just been heard.</summary>
    Task RecordAsync(
        int index,
        TranscriptionResult heard,
        CancellationToken cancellationToken = default
    );
}

/// <summary>
/// A transcriber that can keep a journal of the windows it hears. Additive,
/// beside the frozen <see cref="ITranscriber"/>: the pipeline uses it when the
/// transcriber offers it and the plain calls when it does not.
/// </summary>
public interface IJournaledTranscriber
{
    /// <summary>
    /// <see cref="ITranscriber.TranscribeAsync(string, CancellationToken)"/> when
    /// <paramref name="offsetSeconds"/> is zero, otherwise
    /// <see cref="ITranscriber.TranscribeShiftedAsync"/>, hearing only the
    /// windows <paramref name="journal"/> does not already hold and recording
    /// each one as it is heard.
    /// </summary>
    Task<TranscriptionResult> TranscribeAsync(
        string audioPath,
        double offsetSeconds,
        IWindowJournal journal,
        CancellationToken cancellationToken = default
    );
}

/// <summary>
/// An engine that can name everything that changes what one of its windows
/// hears: the model, the language, and the Priority Word Pass's words and
/// sub-windows. Two runs under the same key hear a window the same way.
/// </summary>
public interface IHearingKey
{
    /// <summary>A stable, human-readable description; compared exactly.</summary>
    string HearingKey { get; }
}
