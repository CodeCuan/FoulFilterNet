using FoulFilterNet.Domain;
using FoulFilterNet.Transcription;

namespace FoulFilterNet.Web.Flags;

/// <summary>
/// What the review page works on, ready made and in seconds from the clip's start:
/// worked out here once, and again when a review comes back, so the page and the
/// server cannot disagree about which cuts need a verdict.
/// </summary>
/// <param name="Duration">The clip's length.</param>
/// <param name="Position">The flag; a sample's first cut.</param>
/// <param name="Cuts">Every cut in the clip, in order, held to it.</param>
/// <param name="Region">The default Scored Region.</param>
/// <param name="Limits">How far the region may be dragged.</param>
/// <param name="Words">What Whisper heard, unpadded.</param>
/// <param name="Coverage">What had been heard at all; the rest is to be shaded.</param>
public sealed record FlagJudgement(
    double Duration,
    double Position,
    IReadOnlyList<CutToJudge> Cuts,
    FlagSpan Region,
    FlagSpan Limits,
    IReadOnlyList<Word> Words,
    IReadOnlyList<FlagSpan> Coverage
)
{
    /// <summary>
    /// The default region's reach before the flag: nobody clicks at once. The user chose
    /// 5 s (2026-12-25) over the 15 s first planned, which was more than they want to judge.
    /// </summary>
    public const double SecondsBefore = 5.0;

    /// <summary>And after it.</summary>
    public const double SecondsAfter = 2.0;

    /// <summary>
    /// The clip's outer seconds, whose words another window kept: half an overlap.
    /// </summary>
    public const double EdgeSeconds = TranscriptionWindows.OverlapSeconds / 2;

    /// <summary>What there is to judge in <paramref name="flag"/>; null until it has its clip.</summary>
    public static FlagJudgement? For(FlagRecord flag)
    {
        ArgumentNullException.ThrowIfNull(flag);
        if (
            flag.Clip is not { Status: FlagClipStatus.Captured, Start: { } start, End: { } end }
            || end <= start
        )
        {
            return null;
        }

        var duration = Times.Round(end - start);
        var position = Within(flag.Position, start, duration);
        var cuts = CutsToJudge(flag, start, duration);
        var limits = new FlagSpan(
            start <= 0.0 ? 0.0 : EdgeSeconds,
            flag.Video.Duration is { } whole && end >= whole - 0.001
                ? duration
                : Times.Round(duration - EdgeSeconds)
        );

        return new FlagJudgement(
            duration,
            position,
            cuts,
            DefaultRegion(flag, start, position, cuts, limits),
            limits,
            [
                .. (flag.Analysis?.Words ?? [])
                    .Where(word => word.End > start && word.Start < end)
                    .Select(word => new Word(
                        word.Text,
                        Within(word.Start, start, duration),
                        Within(word.End, start, duration)
                    )),
            ],
            [
                .. (flag.Analysis?.Coverage ?? [])
                    .Where(covered => covered.Overlaps(start, end))
                    .Select(covered => new FlagSpan(
                        Within(covered.From, start, duration),
                        Within(covered.To, start, duration)
                    )),
            ]
        );
    }

    /// <summary>
    /// The stretch <paramref name="flag"/> speaks for, in seconds of the video: as it was
    /// reviewed, or else as the page will first offer it. What lies in it is this
    /// record's to judge, and no sample may take it too.
    /// </summary>
    public static FlagSpan RegionOf(FlagRecord flag)
    {
        ArgumentNullException.ThrowIfNull(flag);
        if (For(flag) is { } judgement)
        {
            var region = flag.Review?.Region ?? judgement.Region;
            var start = flag.Clip.Start ?? 0.0;
            return new FlagSpan(Times.Round(region.From + start), Times.Round(region.To + start));
        }

        // No clip to hold it to yet, so all of the video's clock.
        return Grow(Unheld(flag, 0.0, flag.Position), CutsToJudge(flag, 0.0, double.MaxValue));
    }

    /// <summary>
    /// The player's cuts up to the flag, because those are what was heard, even if the
    /// session is long gone; the server's after it, because the player may not have
    /// had them yet. Either stands in where the other said nothing at all.
    /// </summary>
    private static List<CutToJudge> CutsToJudge(FlagRecord flag, double start, double duration)
    {
        var server = flag.Analysis?.Hits;
        var player = flag.PlayerCuts?.Cuts;

        var heard = (player ?? [])
            .Where(cut => server is null || cut.Start <= flag.Position)
            .ToList();
        var after = (server ?? []).Where(hit =>
            player is null
            || (
                hit.Start > flag.Position
                // A cut under way at the flag can have grown on the server since.
                && !heard.Exists(cut => cut.Start < hit.End && cut.End > hit.Start)
            )
        );

        return
        [
            .. heard
                .Select(cut => Relative(cut, CutToJudge.Player))
                .Concat(after.Select(hit => Relative(hit, CutToJudge.Server)))
                .Where(cut => cut.End > cut.Start)
                .DistinctBy(cut => (cut.Start, cut.End))
                .OrderBy(cut => cut.Start)
                .ThenBy(cut => cut.End),
        ];

        CutToJudge Relative(FlagCut cut, string source) =>
            new(
                Within(cut.Start, start, duration),
                Within(cut.End, start, duration),
                cut.Phrase,
                [.. cut.Phrase.Split('+').Where(phrase => phrase.Length > 0)],
                source
            );
    }

    /// <summary>
    /// <see cref="Unheld"/>, grown until it splits no cut, then held to <paramref name="limits"/>.
    /// </summary>
    private static FlagSpan DefaultRegion(
        FlagRecord flag,
        double start,
        double position,
        List<CutToJudge> cuts,
        FlagSpan limits
    )
    {
        var region = Grow(Unheld(flag, start, position), cuts);
        return new FlagSpan(
            Times.Round(Math.Clamp(region.From, limits.From, limits.To)),
            Times.Round(Math.Clamp(region.To, limits.From, limits.To))
        );
    }

    /// <summary>
    /// The sample's own stretch, counted from <paramref name="start"/>, or
    /// <see cref="SecondsBefore"/> to <see cref="SecondsAfter"/> around the flag.
    /// </summary>
    private static FlagSpan Unheld(FlagRecord flag, double start, double position) =>
        flag.Sample is { } sample
            ? new FlagSpan(sample.From - start, sample.To - start)
            : new FlagSpan(position - SecondsBefore, position + SecondsAfter);

    private static FlagSpan Grow(FlagSpan region, List<CutToJudge> cuts)
    {
        for (var grown = true; grown; )
        {
            grown = false;
            foreach (var cut in cuts.Where(cut => region.Overlaps(cut.Start, cut.End)))
            {
                var wider = new FlagSpan(
                    Math.Min(region.From, cut.Start),
                    Math.Max(region.To, cut.End)
                );
                grown |= wider != region;
                region = wider;
            }
        }

        return region;
    }

    private static double Within(double seconds, double start, double duration) =>
        Math.Clamp(Times.Round(seconds - start), 0.0, duration);
}

/// <summary>One cut the page may ask about.</summary>
/// <param name="Phrases">The phrases a merged cut joins, one mark each.</param>
/// <param name="Source"><see cref="Player"/> or <see cref="Server"/>.</param>
public sealed record CutToJudge(
    double Start,
    double End,
    string Phrase,
    IReadOnlyList<string> Phrases,
    string Source
)
{
    /// <summary>The player was applying it.</summary>
    public const string Player = "player";

    /// <summary>The server found it.</summary>
    public const string Server = "server";
}
