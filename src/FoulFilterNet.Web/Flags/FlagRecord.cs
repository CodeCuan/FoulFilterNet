using System.Text.Json.Serialization;
using FoulFilterNet.Domain;

namespace FoulFilterNet.Web.Flags;

/// <summary>Why there is a record: what the user said was wrong, or that it was taken as a sample.</summary>
public static class FlagKinds
{
    /// <summary>A swear was heard.</summary>
    public const string Missed = "missed";

    /// <summary>Something was cut that should not have been, or for too long.</summary>
    public const string BadCut = "bad_cut";

    /// <summary>Nobody clicked: one of a video's first swears (docs/10-real-clips-plan.md).</summary>
    public const string Sample = "sample";

    /// <summary>Whether a stored record may have it.</summary>
    public static bool IsKnown(string? kind) => kind is Sample || IsRequestable(kind);

    /// <summary>Whether <c>POST /flags</c> may ask for it: samples are made only by the server.</summary>
    public static bool IsRequestable(string? kind) => kind is Missed or BadCut;
}

/// <summary>Where a flag's audio is.</summary>
public static class FlagClipStatus
{
    public const string Pending = "pending";
    public const string Captured = "captured";
    public const string Failed = "failed";

    public static bool IsKnown(string? status) => status is Pending or Captured or Failed;
}

/// <summary>What a review concluded about the flag as a whole.</summary>
public static class FlagOutcomes
{
    /// <summary>Every swear in the Scored Region is marked: ground truth.</summary>
    public const string Marked = "marked";

    /// <summary>The player stayed silent with no cut there: not a detection fault, so no ground truth.</summary>
    public const string SilentNoCut = "silent_no_cut";

    public static bool IsKnown(string? outcome) => outcome is Marked or SilentNoCut;
}

/// <summary>What a review said of one cut.</summary>
public static class FlagVerdicts
{
    public const string Good = "good";
    public const string Timing = "timing";
    public const string NotASwear = "not_a_swear";

    public static bool IsKnown(string? verdict) => verdict is Good or Timing or NotASwear;
}

/// <summary>What kind of clip it is, by the user's word, so that like is scored with like.</summary>
public static class FlagCategories
{
    /// <summary>Music, effects or several voices over it.</summary>
    public const string Noisy = "noisy";

    /// <summary>A swear that is hard to make out even by ear.</summary>
    public const string HardToHear = "hard_to_hear";

    /// <summary>No swear at all: another word was heard as one.</summary>
    public const string Misheard = "misheard";

    /// <summary>Several swears close enough for one cut to run over the gap between them.</summary>
    public const string CloseTogether = "close_together";

    public static bool IsKnown(string? category) =>
        category is Noisy or HardToHear or Misheard or CloseTogether;

    /// <summary>
    /// Whether it is a special case, scored by itself: a change is not to be judged by
    /// audio nobody could cut well. The page's <c>SET_ASIDE</c> says the same.
    /// </summary>
    public static bool IsSetAside(string? category) => category is Noisy or HardToHear;
}

/// <summary>
/// One flag, as <c>flags/&lt;id&gt;.json</c> holds it (docs/09-flag-review-plan.md).
/// Immutable: <see cref="FlagStore"/> swaps in a new one for every change. Times are
/// seconds on the video's timeline, except in <see cref="Review"/>, where they are
/// the clip's.
/// </summary>
public sealed record FlagRecord
{
    /// <summary>The schema this build writes and reads.</summary>
    public const int CurrentVersion = 1;

    public required int SchemaVersion { get; init; }

    public required string Id { get; init; }

    /// <summary>The client's own name for the click, which makes a repeated save harmless.</summary>
    public required string RequestId { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>One of <see cref="FlagKinds"/>.</summary>
    public required string Kind { get; init; }

    /// <summary>The playhead at the click; for a sample, where its first cut starts.</summary>
    public required double Position { get; init; }

    /// <summary>
    /// The stretch to judge of a <see cref="FlagKinds.Sample"/>; null for any other. Left
    /// out of the file then, so a flag is written as it was before there were samples.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FlagSample? Sample { get; init; }

    public string Note { get; init; } = string.Empty;

    /// <summary>One of <see cref="FlagCategories"/>; null, and not in the file, for an ordinary clip.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Category { get; init; }

    public required FlagVideo Video { get; init; }

    public required FlagClip Clip { get; init; }

    /// <summary>The cuts the player was applying; null when it sent none.</summary>
    public FlagPlayerCuts? PlayerCuts { get; init; }

    /// <summary>What the server had heard; null until it had heard anything.</summary>
    public FlagAnalysis? Analysis { get; init; }

    public required FlagConfiguration Configuration { get; init; }

    public FlagPlayer? Player { get; init; }

    public FlagReview? Review { get; init; }
}

/// <summary>A sample's stretch, in seconds of the video: its cuts and a margin either side.</summary>
public sealed record FlagSample(double From, double To);

/// <summary>Which video, and how to get back to it.</summary>
/// <param name="WatchUrl">Null for a dev file.</param>
/// <param name="ClipUrl">The watch page at the clip's start; null until captured, and for a dev file.</param>
/// <param name="Duration">The audio's length, once a capture has measured it.</param>
public sealed record FlagVideo(
    string Provider,
    string VideoId,
    string? WatchUrl,
    string? ClipUrl,
    string? Title,
    string? Channel,
    double? Duration
);

/// <summary>The clip: the two transcription windows around the flag, or that end with the sample.</summary>
/// <param name="Status">One of <see cref="FlagClipStatus"/>.</param>
/// <param name="Error">Why it failed, fit to show; null otherwise.</param>
/// <param name="Codec">The codec the audio was served in, before it became FLAC.</param>
public sealed record FlagClip(
    string Status,
    string? Error = null,
    double? Start = null,
    double? End = null,
    string? Codec = null,
    string? FormatId = null
);

/// <summary>A cut: a padded, merged Hit. A merged one joins its phrases with <c>+</c>.</summary>
[method: JsonConstructor]
public readonly record struct FlagCut(double Start, double End, string Phrase);

/// <summary>The cuts the player held around the flag, and which snapshot they came from.</summary>
public sealed record FlagPlayerCuts(string? Session, long? Revision, IReadOnlyList<FlagCut> Cuts);

/// <summary>What the server had heard around the flag.</summary>
/// <param name="Source"><c>session</c>, or <c>transcript</c> for the saved one.</param>
/// <param name="State">The Watch Session's state, or <c>complete</c> for a saved Transcript.</param>
/// <param name="Coverage">The stretches whose Hits were final.</param>
/// <param name="Hits">Padded and merged, as they are cut.</param>
/// <param name="Words">As heard, unpadded.</param>
public sealed record FlagAnalysis(
    string Source,
    string? Session,
    long? Revision,
    string State,
    bool FromCache,
    IReadOnlyList<FlagSpan> Coverage,
    IReadOnlyList<FlagCut> Hits,
    IReadOnlyList<Word> Words,
    IReadOnlyList<Segment> Segments
);

/// <summary>The settings that decide what is heard and how wide it is cut.</summary>
public sealed record FlagConfiguration(
    string Model,
    bool PriorityPass,
    double PriorityPaddingPre,
    double PriorityPaddingPost,
    double PriorityMinimumCutSeconds,
    double PrioritySubWindowSeconds,
    double PrioritySubWindowStepSeconds,
    double PaddingPre,
    double PaddingPost,
    string ServiceVersion
);

/// <summary>What the player was doing. Everything here is the extension's word for it.</summary>
public sealed record FlagPlayer(
    string? Method = null,
    double? OffsetMs = null,
    double? PlaybackRate = null,
    string? Mode = null,
    string? GateAction = null,
    string? GateReason = null,
    string? Status = null,
    string? ExtensionVersion = null
);

/// <summary>The user's judgement, in seconds from the clip's start.</summary>
/// <param name="Outcome">One of <see cref="FlagOutcomes"/>.</param>
/// <param name="Region">The Scored Region; null for <see cref="FlagOutcomes.SilentNoCut"/>.</param>
public sealed record FlagReview(
    string Outcome,
    DateTimeOffset ReviewedAt,
    FlagSpan? Region,
    IReadOnlyList<JudgedCut> Cuts,
    IReadOnlyList<MarkedSwear> Swears
);

/// <summary>One cut and its verdict, one of <see cref="FlagVerdicts"/>.</summary>
[method: JsonConstructor]
public readonly record struct JudgedCut(double Start, double End, string Phrase, string Verdict);

/// <summary>A real swear and exactly where it is.</summary>
/// <param name="Phrase">The word as the user typed it.</param>
/// <param name="ListPhrase">The Bad Words List entry it is, which is what a Hit on it is called; null when it is on no list.</param>
[method: JsonConstructor]
public readonly record struct MarkedSwear(
    string Phrase,
    string? ListPhrase,
    bool OnList,
    double Start,
    double End
);
