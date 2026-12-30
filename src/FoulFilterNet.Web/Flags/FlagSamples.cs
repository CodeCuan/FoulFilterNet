namespace FoulFilterNet.Web.Flags;

/// <summary>
/// Picks the first swears of a video that no record holds yet, and divides them into
/// clips to mark (docs/10-real-clips-plan.md, "Samples").
/// </summary>
public static class FlagSamples
{
    /// <summary>The most swears that may be asked for at once.</summary>
    public const int MaxCount = 50;

    /// <summary>What a region holds either side of its cuts: enough to hear where a swear begins and ends.</summary>
    public const double MarginSeconds = 1.0;

    /// <summary>
    /// How far past a cut must have been heard for it to count: its own margin and that
    /// of a swear just after it, which would belong to the same sample.
    /// </summary>
    public const double HeardPastSeconds = 2 * MarginSeconds;

    /// <summary>Cuts share a region up to this length: more is tiresome to mark.</summary>
    public const double MaxRegionSeconds = 10.0;

    /// <summary>How many swears a cut is: a merged one, <c>a+b</c>, is two.</summary>
    public static int Swears(string phrase)
    {
        ArgumentNullException.ThrowIfNull(phrase);
        return Math.Max(1, phrase.Split('+', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    /// <summary>The next <paramref name="count"/> swears, or as many as there are so far.</summary>
    /// <param name="cuts">Every cut heard, in order; those not final yet still bound a region.</param>
    /// <param name="heardTo">
    /// Where the unbroken Coverage from the video's start ends; infinity once all of it
    /// is heard. Coverage after a gap does not count: "the first ten" must not depend on
    /// which window finished first.
    /// </param>
    /// <param name="held">
    /// The regions of the records there already are. A cut in one is passed over, so
    /// that asking again goes on from the last, and no swear is in two fixtures.
    /// </param>
    public static FlagSampling Choose(
        IReadOnlyList<FlagCut> cuts,
        double heardTo,
        IReadOnlyList<FlagSpan> held,
        int count
    )
    {
        ArgumentNullException.ThrowIfNull(cuts);
        ArgumentNullException.ThrowIfNull(held);

        var taken = new List<int>();
        var heard = 0;
        for (var i = 0; i < cuts.Count && heard < count; i++)
        {
            var cut = cuts[i];
            if (cut.End + HeardPastSeconds > heardTo)
            {
                break;
            }

            if (!held.Any(region => region.Overlaps(cut.Start, cut.End)))
            {
                taken.Add(i);
                heard += Swears(cut.Phrase);
            }
        }

        return new FlagSampling(heard, Divide(cuts, taken, held));
    }

    private static List<PlannedSample> Divide(
        IReadOnlyList<FlagCut> cuts,
        List<int> taken,
        IReadOnlyList<FlagSpan> held
    )
    {
        var samples = new List<PlannedSample>();
        for (var at = 0; at < taken.Count; )
        {
            var first = taken[at++];
            var from = From(first);
            var last = first;
            while (
                at < taken.Count
                // Neighbours: a cut passed over between two of them keeps them apart.
                && taken[at] == last + 1
                && cuts[taken[at]].Start - MarginSeconds <= cuts[last].End + MarginSeconds
                && cuts[taken[at]].End + MarginSeconds - from <= MaxRegionSeconds
            )
            {
                last = taken[at++];
            }

            samples.Add(
                new PlannedSample(
                    new FlagSample(Domain.Times.Round(from), Domain.Times.Round(To(last))),
                    [.. cuts.Skip(first).Take(last - first + 1)]
                )
            );
        }

        return samples;

        // A margin stops halfway to the next cut, whoever has that one, and at the edge of
        // a stretch already being judged, which may hold a swear that was never cut.
        double From(int index)
        {
            var start = cuts[index].Start;
            var from = Math.Max(0.0, start - MarginSeconds);
            if (index > 0)
            {
                from = Math.Max(from, (cuts[index - 1].End + start) / 2);
            }

            foreach (var region in held.Where(region => region.To <= start))
            {
                from = Math.Max(from, region.To);
            }

            return Math.Min(from, start);
        }

        double To(int index)
        {
            var end = cuts[index].End;
            var to = end + MarginSeconds;
            if (index < cuts.Count - 1)
            {
                to = Math.Min(to, (end + cuts[index + 1].Start) / 2);
            }

            foreach (var region in held.Where(region => region.From >= end))
            {
                to = Math.Min(to, region.From);
            }

            return Math.Max(to, end);
        }
    }
}

/// <summary>What <see cref="FlagSamples.Choose"/> found.</summary>
/// <param name="Heard">How many swears <paramref name="Samples"/> hold; one more than asked for when the last cut is a merged one.</param>
public sealed record FlagSampling(int Heard, IReadOnlyList<PlannedSample> Samples);

/// <summary>A sample to be made, in seconds of the video.</summary>
public sealed record PlannedSample(FlagSample Region, IReadOnlyList<FlagCut> Cuts);
