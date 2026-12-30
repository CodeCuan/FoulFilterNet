using FoulFilterNet.Domain;

namespace FoulFilterNet.Web.Flags;

/// <summary>The body of <c>POST /flags</c>. Nullable throughout, so that what is missing can be named.</summary>
public sealed record FlagRequest(
    string? RequestId,
    string? Provider,
    string? VideoId,
    double? Position,
    string? Kind,
    string? Title,
    string? Channel,
    IReadOnlyList<CutRequest?>? Cuts,
    string? Session,
    long? Revision,
    FlagPlayer? Player
);

/// <summary>The body of <c>POST /flags/samples</c>.</summary>
public sealed record FlagSamplesRequest(
    string? RequestId,
    string? Provider,
    string? VideoId,
    int? Count
);

/// <summary>A cut in a request; <paramref name="Verdict"/> only in a review.</summary>
public sealed record CutRequest(double? Start, double? End, string? Phrase, string? Verdict);

/// <summary>The body of <c>PATCH /flags/{id}</c>.</summary>
/// <remarks>What is left out stays as it is; one of the two has to be there.</remarks>
public sealed record FlagNoteRequest(string? Note, string? Category);

/// <summary>The body of <c>PUT /flags/{id}/review</c>, in seconds from the clip's start.</summary>
public sealed record FlagReviewRequest(
    string? Outcome,
    FlagSpan? Region,
    IReadOnlyList<CutRequest?>? Cuts,
    IReadOnlyList<SwearRequest?>? Swears
);

/// <summary>A marked swear in a review.</summary>
public sealed record SwearRequest(string? Phrase, double? Start, double? End);

/// <summary>Turns untrusted requests into the parts of a flag, or refuses with a sentence.</summary>
public static class FlagRequests
{
    /// <summary>
    /// How far around the flag the player's cuts and the first analysis are kept: a clip
    /// is at most 50 s and holds the flag, so this always holds the clip.
    /// </summary>
    public const double KeptAroundSeconds = 60.0;

    /// <summary>Two times this close are the same: the page rounds, and so does JSON.</summary>
    public const double SameSeconds = 0.002;

    private const int MaxRequestIdLength = 64;

    /// <summary>Thirty days. No video is this long, and arithmetic on it is still exact.</summary>
    private const double MaxSeconds = 30 * 86400.0;

    /// <summary>The request id: 1 to 64 letters, digits, dashes and underscores.</summary>
    public static string RequestId(string? id) =>
        id is { Length: > 0 and <= MaxRequestIdLength }
        && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
            ? id
            : throw new FlagRefusedException(
                "request_id is required: 1 to 64 letters, digits, '-' or '_', new for each flag."
            );

    public static string Kind(string? kind) =>
        FlagKinds.IsRequestable(kind)
            ? kind!
            : throw new FlagRefusedException(
                $"kind must be '{FlagKinds.Missed}' or '{FlagKinds.BadCut}'."
            );

    /// <summary>How many swears are wanted.</summary>
    public static int Count(int? count) =>
        count is >= 1 and <= FlagSamples.MaxCount
            ? count.Value
            : throw new FlagRefusedException(
                $"count is required: a whole number from 1 to {FlagSamples.MaxCount}."
            );

    public static double Position(double? position) => Seconds(position, "position");

    /// <summary>The stretch kept around <paramref name="position"/> until the clip is known.</summary>
    public static FlagSpan Around(double position) =>
        new(Math.Max(0.0, position - KeptAroundSeconds), position + KeptAroundSeconds);

    /// <summary>
    /// The player's cuts around the flag. Null when it sent none at all, which is not
    /// the same as an empty list: that says it was cutting nothing.
    /// </summary>
    public static FlagPlayerCuts? PlayerCuts(FlagRequest request, double position)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Revision < 0)
        {
            throw new FlagRefusedException("revision must be a whole number, 0 or more.");
        }

        if (request.Cuts is null)
        {
            return null;
        }

        var around = Around(position);
        var cuts = new List<FlagCut>();
        foreach (var cut in request.Cuts)
        {
            var (start, end) = Stretch(cut?.Start, cut?.End, "Each cut");
            if (around.Overlaps(start, end))
            {
                cuts.Add(
                    new FlagCut(
                        start,
                        end,
                        FlagText.Cap(cut!.Phrase ?? string.Empty, FlagText.MaxLabelLength)
                    )
                );
            }
        }

        return new FlagPlayerCuts(
            FlagText.Optional(request.Session, FlagText.MaxLabelLength),
            request.Revision,
            [.. cuts.OrderBy(cut => cut.Start).ThenBy(cut => cut.End)]
        );
    }

    public static FlagPlayer? Player(FlagPlayer? player)
    {
        if (player is null)
        {
            return null;
        }

        if (
            player.OffsetMs is { } offset && !double.IsFinite(offset)
            || player.PlaybackRate is { } rate && !double.IsFinite(rate)
        )
        {
            throw new FlagRefusedException(
                "player.offset_ms and player.playback_rate must be finite numbers."
            );
        }

        return player with
        {
            Method = Label(player.Method),
            Mode = Label(player.Mode),
            GateAction = Label(player.GateAction),
            GateReason = Label(player.GateReason),
            Status = Label(player.Status),
            ExtensionVersion = Label(player.ExtensionVersion),
        };

        static string? Label(string? text) => FlagText.Optional(text, FlagText.MaxLabelLength);
    }

    /// <summary>What <paramref name="request"/> makes of a flag.</summary>
    public static Func<FlagRecord, FlagRecord> Change(FlagNoteRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var note = request is { Note: null, Category: not null } ? null : Note(request.Note);
        if (request.Category is { Length: > 0 } named && !FlagCategories.IsKnown(named))
        {
            throw new FlagRefusedException(
                "category must be noisy, hard_to_hear, misheard or close_together; \"\" clears it."
            );
        }

        return flag =>
            flag with
            {
                Note = note ?? flag.Note,
                Category = request.Category switch
                {
                    null => flag.Category,
                    "" => null,
                    var category => category,
                },
            };
    }

    /// <summary>A note is refused rather than cut short: someone wrote all of it.</summary>
    public static string Note(string? note) =>
        note switch
        {
            null => throw new FlagRefusedException("note is required; \"\" clears it."),
            { Length: > FlagText.MaxNoteLength } => throw new FlagRefusedException(
                $"A note can be at most {FlagText.MaxNoteLength} characters."
            ),
            _ => note,
        };

    /// <summary>
    /// <paramref name="request"/> as a review of <paramref name="flag"/> as it stands:
    /// every cut touching the region judged, every swear a word inside it.
    /// </summary>
    public static FlagReview Review(
        FlagReviewRequest request,
        FlagRecord flag,
        BadWordsList list,
        DateTimeOffset now
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(flag);

        if (request.Outcome == FlagOutcomes.SilentNoCut)
        {
            // About the player, not the audio: nothing is claimed about any stretch.
            return new FlagReview(FlagOutcomes.SilentNoCut, now, null, [], []);
        }

        if (request.Outcome != FlagOutcomes.Marked)
        {
            throw new FlagRefusedException(
                $"outcome must be '{FlagOutcomes.Marked}' or '{FlagOutcomes.SilentNoCut}'."
            );
        }

        var judgement =
            FlagJudgement.For(flag)
            ?? throw new FlagRefusedException(
                StatusCodes.Status409Conflict,
                "This flag has no audio yet, so there is nothing to mark."
            );

        var region = Region(request.Region, judgement);
        return new FlagReview(
            FlagOutcomes.Marked,
            now,
            region,
            Verdicts(request.Cuts ?? [], region, judgement),
            Swears(request.Swears ?? [], region, list)
        );
    }

    private static FlagSpan Region(FlagSpan? requested, FlagJudgement judgement)
    {
        if (requested is not { } region)
        {
            throw new FlagRefusedException("region is required: [from, to], in seconds.");
        }

        var (from, to) = Stretch(region.From, region.To, "region");
        var limits = judgement.Limits;
        if (from < limits.From - SameSeconds || to > limits.To + SameSeconds)
        {
            throw new FlagRefusedException(
                FormattableString.Invariant(
                    $"region must lie within {limits.From} to {limits.To} s of the clip."
                )
            );
        }

        return new FlagSpan(Math.Max(from, limits.From), Math.Min(to, limits.To));
    }

    private static List<JudgedCut> Verdicts(
        IReadOnlyList<CutRequest?> requested,
        FlagSpan region,
        FlagJudgement judgement
    )
    {
        var judged = new SortedDictionary<int, JudgedCut>();
        foreach (var cut in requested)
        {
            var (start, end) = Stretch(cut?.Start, cut?.End, "Each cut");
            if (!FlagVerdicts.IsKnown(cut!.Verdict))
            {
                throw new FlagRefusedException(
                    $"A cut's verdict must be '{FlagVerdicts.Good}', '{FlagVerdicts.Timing}' or '{FlagVerdicts.NotASwear}'."
                );
            }

            var index = -1;
            for (var i = 0; i < judgement.Cuts.Count && index < 0; i++)
            {
                var known = judgement.Cuts[i];
                if (Same(known.Start, start) && Same(known.End, end) && !judged.ContainsKey(i))
                {
                    index = i;
                }
            }

            if (index < 0)
            {
                throw new FlagRefusedException(
                    FormattableString.Invariant(
                        $"There is no unjudged cut at {start} to {end} s of this clip."
                    )
                );
            }

            var match = judgement.Cuts[index];
            judged[index] = new JudgedCut(match.Start, match.End, match.Phrase, cut.Verdict!);
        }

        for (var i = 0; i < judgement.Cuts.Count; i++)
        {
            var cut = judgement.Cuts[i];
            if (region.Overlaps(cut.Start, cut.End) && !judged.ContainsKey(i))
            {
                throw new FlagRefusedException(
                    FormattableString.Invariant(
                        $"The cut at {cut.Start} to {cut.End} s is in the region and has no verdict."
                    )
                );
            }
        }

        return [.. judged.Values];
    }

    private static List<MarkedSwear> Swears(
        IReadOnlyList<SwearRequest?> requested,
        FlagSpan region,
        BadWordsList list
    )
    {
        var swears = new List<MarkedSwear>();
        foreach (var swear in requested)
        {
            var (start, end) = Stretch(swear?.Start, swear?.End, "Each swear");
            var phrase = swear!.Phrase?.Trim() ?? string.Empty;
            if (Tokenizer.Tokenize(phrase).Count == 0)
            {
                throw new FlagRefusedException("Each swear needs its word.");
            }

            if (phrase.Length > FlagText.MaxPhraseLength)
            {
                throw new FlagRefusedException(
                    $"A swear can be at most {FlagText.MaxPhraseLength} characters."
                );
            }

            if (start < region.From - SameSeconds || end > region.To + SameSeconds)
            {
                throw new FlagRefusedException(
                    FormattableString.Invariant(
                        $"The swear at {start} to {end} s is not inside the region."
                    )
                );
            }

            var entry = FlagPhrases.Resolve(phrase, list);
            swears.Add(
                new MarkedSwear(
                    phrase,
                    entry,
                    entry is not null,
                    Math.Max(start, region.From),
                    Math.Min(end, region.To)
                )
            );
        }

        return [.. swears.OrderBy(swear => swear.Start).ThenBy(swear => swear.End)];
    }

    private static bool Same(double a, double b) => Math.Abs(a - b) <= SameSeconds;

    private static (double Start, double End) Stretch(double? start, double? end, string what)
    {
        var from = Seconds(start, $"{what}: start");
        var to = Seconds(end, $"{what}: end");
        return to > from
            ? (from, to)
            : throw new FlagRefusedException($"{what} must end after it starts.");
    }

    private static double Seconds(double? seconds, string what) =>
        seconds is { } value && double.IsFinite(value) && value is >= 0.0 and <= MaxSeconds
            ? value
            : throw new FlagRefusedException(
                $"{what} is required: seconds, a finite number not below 0."
            );
}
