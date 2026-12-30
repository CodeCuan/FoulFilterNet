namespace FoulFilterNet.Domain;

/// <summary>
/// How each Hit's cut window is widened: <see cref="HitPadding.Default"/> for
/// ordinary phrases, and a wider padding plus a minimum length for a Hit on a
/// Priority Word List word (docs/05-crosstalk-plan.md, "Priority padding").
/// </summary>
/// <remarks>
/// <para>
/// <b>Why priority words are cut wider.</b> The F-word family is what the
/// Priority Word Pass hunts for under crosstalk, where DTW word timings are
/// loose: measured on <c>tests/fixtures/crosstalk</c> (large-v3-turbo), a
/// priority word that kept a real length ended up to 0.44 s early, and one
/// masked by the other speaker collapsed to a 10 ms point sitting at or up to
/// 0.47 s <em>after</em> the word's true end. So a priority Hit shorter than
/// <see cref="PriorityMinimumSeconds"/> is first grown <em>backward</em> from
/// its reported end to that length, then padded with <see cref="Priority"/>.
/// The primary pass's F-words get the same treatment: they are just as loose
/// under crosstalk, and a Word carries no record of which pass heard it.
/// </para>
/// <para>
/// <b>Which Hits.</b> One whose phrase has a word on the Priority Word List, alone
/// or among others: the swear in "fuck off" is timed no better than a bare one, so a
/// phrase must not be cut tighter than its swear. A window the merger fused carries its phrases joined
/// with <c>+</c>; it counts when any of them does (Smart Cut re-pads such
/// windows).
/// </para>
/// <para>
/// <b>When it is not needed.</b> Those loose timings give themselves away: the word is
/// timed too short to have been spoken. Marked by hand on real videos, a priority word
/// timed at a believable length started at most 0.14 s late and ended at most 0.11 s
/// early, so one <see cref="Believes"/> accepts gets <see cref="Believed"/> and no
/// minimum. How noisy the audio is was tried as the test and does not work: two voices
/// at once are as loud and as clean as one, and it covered 10 of the 33 crosstalk
/// swears where this covers the same 26 as the wide padding (docs/STATUS.md, X09).
/// </para>
/// <para>
/// <see cref="Widen(string, double, double)"/> does not clamp at zero: the merger clamps, and the
/// evaluator wants the unclamped margin. The ordinary padding is unchanged, so
/// every filtergraph built from ordinary Hits is byte-for-byte what it was.
/// </para>
/// </remarks>
public sealed class CutPadding
{
    /// <summary>
    /// Padding for a priority Hit: 0.25 s before, 0.5 s after. The post-roll is
    /// twice the ordinary one because priority words under crosstalk were
    /// measured ending up to 0.44 s early; the pre-roll is the ordinary
    /// post-roll, the minimum length doing the heavy lifting at the start.
    /// </summary>
    public static HitPadding DefaultPriorityPadding { get; } = new(0.25, 0.5);

    /// <summary>
    /// The shortest a priority Hit is taken to be before padding: 0.64 s, about
    /// a spoken F-word (0.5-0.66 s in the fixtures). X03 measured 0.8 s as the
    /// smallest that covers the worst collapsed DTW timing (a "fuck" that ended
    /// 0.47 s before its reported point); that cut was judged too wide to listen
    /// to, so it was tightened by a fifth, accepting that such a worst case can
    /// now leak its first syllable. With the 0.25 s pre-roll it reaches 0.89 s
    /// back from a 10 ms Hit's end.
    /// </summary>
    public const double DefaultPriorityMinimumSeconds = 0.64;

    /// <summary>
    /// Padding for a priority Hit whose timing is believed: 0.2 s before, 0.45 s after.
    /// At 0.35 s after, six more crosstalk fixtures leak the end of the word.
    /// </summary>
    public static HitPadding DefaultBelievedPadding { get; } = new(0.2, 0.45);

    /// <summary>
    /// The shortest a priority word can be timed at and still be believed: 0.25 s. The
    /// collapsed ones were timed at 0.01 to 0.2 s.
    /// </summary>
    public const double ShortestBelievedSeconds = 0.25;

    /// <summary>
    /// The longest a single word is taken to be: 1 s. The aligner can stretch a word
    /// over the silence before it - a "fuck" marked at 0.56 s was timed at 3.5 s - and
    /// it is the end that holds, so only the last second counts.
    /// </summary>
    public const double LongestWordSeconds = 1.0;

    private readonly bool _hasPriority;

    /// <summary>
    /// Pad ordinary Hits with <paramref name="ordinary"/>; Hits on
    /// <paramref name="priorityWords"/> are first grown backward to
    /// <paramref name="priorityMinimumSeconds"/>, then padded with
    /// <paramref name="priority"/> (or <paramref name="ordinary"/>). One whose timing
    /// is believed only gets <paramref name="believed"/>; without it none is.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The minimum is negative or not finite.</exception>
    public CutPadding(
        HitPadding ordinary,
        PriorityWordList? priorityWords = null,
        HitPadding? priority = null,
        double priorityMinimumSeconds = 0.0,
        HitPadding? believed = null
    )
    {
        ArgumentNullException.ThrowIfNull(ordinary);
        if (!double.IsFinite(priorityMinimumSeconds) || priorityMinimumSeconds < 0.0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(priorityMinimumSeconds),
                priorityMinimumSeconds,
                "Must be a finite, non-negative number of seconds."
            );
        }

        Ordinary = ordinary;
        PriorityWords = priorityWords ?? PriorityWordList.FromLines([]);
        Priority = priority ?? ordinary;
        PriorityMinimumSeconds = priorityMinimumSeconds;
        Believed = believed;
        _hasPriority = !PriorityWords.IsEmpty;
    }

    /// <summary><see cref="HitPadding.Default"/> for every Hit: no priority words.</summary>
    public static CutPadding Default { get; } = new(HitPadding.Default);

    /// <summary>No widening at all: for windows that have already been padded.</summary>
    public static CutPadding None { get; } = new(new HitPadding(0.0, 0.0));

    /// <summary>
    /// The padding a job uses with <paramref name="priorityWords"/>: the
    /// defaults above for its words, <see cref="HitPadding.Default"/> for
    /// everything else. An empty list is <see cref="Default"/>.
    /// </summary>
    public static CutPadding ForPriorityWords(PriorityWordList priorityWords)
    {
        ArgumentNullException.ThrowIfNull(priorityWords);

        return priorityWords.IsEmpty
            ? Default
            : new CutPadding(
                HitPadding.Default,
                priorityWords,
                DefaultPriorityPadding,
                DefaultPriorityMinimumSeconds,
                DefaultBelievedPadding
            );
    }

    /// <summary>The padding for every Hit not on the Priority Word List.</summary>
    public HitPadding Ordinary { get; }

    /// <summary>The padding for a Hit on the Priority Word List.</summary>
    public HitPadding Priority { get; }

    /// <summary>The shortest a priority Hit is taken to be, before padding.</summary>
    public double PriorityMinimumSeconds { get; }

    /// <summary>
    /// The padding for a priority Hit whose timing is believed; null when none is, and
    /// all of them get <see cref="Priority"/>.
    /// </summary>
    public HitPadding? Believed { get; }

    /// <summary>The words whose Hits get <see cref="Priority"/>; empty for none.</summary>
    public PriorityWordList PriorityWords { get; }

    /// <summary>
    /// How far before a Hit's reported end its cut window can begin when the
    /// Hit is (nearly) instantaneous: the minimum length plus the pre-roll for
    /// a priority Hit, the ordinary pre-roll otherwise. Watch's Coverage guard
    /// must be at least this wide.
    /// </summary>
    public double ShortHitReachSeconds =>
        _hasPriority ? Math.Max(Ordinary.Pre, PriorityMinimumSeconds + Priority.Pre) : Ordinary.Pre;

    /// <summary>
    /// True when <paramref name="phrase"/> (or, for a merged window, any of
    /// its <c>+</c>-joined phrases) has a word on the list.
    /// </summary>
    public bool IsPriority(string phrase)
    {
        ArgumentNullException.ThrowIfNull(phrase);

        if (!_hasPriority)
        {
            return false;
        }

        foreach (var part in phrase.Split('+'))
        {
            var tokens = Tokenizer.Tokenize(part);
            if (tokens.Any(PriorityWords.Contains))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// True when <paramref name="word"/> is a priority word timed at a length it could
    /// have been spoken in. Never for a compound such as "motherfucker": 0.3 s is a
    /// believable "fucker", and one marked by hand was timed from there, 0.56 s in.
    /// </summary>
    public bool Believes(Word word)
    {
        if (Believed is null || Times.Round(word.End - word.Start) < ShortestBelievedSeconds)
        {
            return false;
        }

        var token = Tokenizer.Normalize(word.Text);
        return PriorityWords.Contains(token)
            && !PriorityWords.Words.Any(listed =>
                token.LastIndexOf(listed, StringComparison.Ordinal) > 0
            );
    }

    /// <summary>The padding a Hit of <paramref name="phrase"/> gets, its timing not believed.</summary>
    public HitPadding For(string phrase) => IsPriority(phrase) ? Priority : Ordinary;

    /// <summary>
    /// How far a Candidate's estimate may sit from an aligned Hit of
    /// <paramref name="phrase"/> and still be the same occurrence: its
    /// padding's pre plus post, the gap at which the merger fuses two windows.
    /// </summary>
    public double ToleranceFor(string phrase)
    {
        var padding = For(phrase);
        return Times.Round(padding.Pre + padding.Post);
    }

    /// <summary>
    /// The cut window for <paramref name="hit"/>: <see cref="Believed"/> either side of
    /// a priority Hit whose timing is believed, and otherwise as
    /// <see cref="Widen(string, double, double)"/> has it.
    /// </summary>
    public (double Start, double End) Widen(Hit hit)
    {
        ArgumentNullException.ThrowIfNull(hit);

        return hit.TimingBelieved && Believed is { } believed && IsPriority(hit.Phrase)
            ? (hit.Start - believed.Pre, hit.End + believed.Post)
            : Widen(hit.Phrase, hit.Start, hit.End);
    }

    /// <summary>
    /// The cut window for a Hit of <paramref name="phrase"/> reported at
    /// <paramref name="start"/>-<paramref name="end"/>: a priority Hit shorter
    /// than <see cref="PriorityMinimumSeconds"/> is grown backward from its
    /// end to that length, then the padding is applied. Not clamped or rounded.
    /// </summary>
    public (double Start, double End) Widen(string phrase, double start, double end)
    {
        var priority = IsPriority(phrase);
        var padding = priority ? Priority : Ordinary;

        if (priority && end - start < PriorityMinimumSeconds)
        {
            start = end - PriorityMinimumSeconds;
        }

        return (start - padding.Pre, end + padding.Post);
    }
}
