using System.Text.Json;
using FoulFilterNet.Domain;
using FoulFilterNet.Transcription;

namespace FoulFilterNet.Pipeline.Tests;

/// <summary>Cuts made as a job makes them: reconciled, then padded and merged.</summary>
internal static class Cuts
{
    public static readonly CutPadding Shipped = PriorityTuning.Default.PaddingFor(
        PriorityWordList.Default
    );

    public static IReadOnlyList<Hit> Of(
        CutPadding padding,
        IReadOnlyList<Candidate> candidates,
        string[] listed,
        params Word[] words
    ) =>
        new HitMerger(padding).Merge(
            new HitReconciler(padding).Reconcile(candidates, words, BadWordsList.FromLines(listed))
        );

    public static Hit Of(string listed, params Word[] words) =>
        Of(Shipped, [], [listed], words).ShouldHaveSingleItem();
}

/// <summary>
/// A priority word timed at a length someone could say it in is timed well enough to
/// be cut closely. Crosstalk shows itself as a word too short to have been spoken.
/// </summary>
public class WhenAPriorityWordIsTimedAtABelievableLength
{
    private readonly Hit _cut;

    public WhenAPriorityWordIsTimedAtABelievableLength()
    {
        _cut = Cuts.Of("fucking", new Word("fucking", 10.0, 10.3));

        _cut.Phrase.ShouldBe("fucking");
    }

    [Fact]
    public void StartsAFifthOfASecondBeforeIt() => _cut.Start.ShouldBe(9.8, 0.0001);

    [Fact]
    public void EndsLessThanHalfASecondAfterIt() => _cut.End.ShouldBe(10.75, 0.0001);

    [Fact]
    public void BelievesAQuarterOfASecond() =>
        Cuts.Of("fuck", new Word("fuck", 10.0, 10.25)).Start.ShouldBe(9.8, 0.0001);

    [Fact]
    public void GoesByTheSwearInAPhraseAndNotThePhrase() =>
        Cuts.Of(
                "the fuck up",
                new("the", 9.9, 10.0),
                new("fuck", 10.0, 10.3),
                new("up", 10.3, 10.4)
            )
            .ShouldSatisfyAllConditions(
                cut => cut.Start.ShouldBe(9.7, 0.0001),
                cut => cut.End.ShouldBe(10.85, 0.0001)
            );

    [Fact]
    public void LeavesAnOrdinaryWordAsItWas() =>
        Cuts.Of("shit", new Word("shit", 10.0, 10.3))
            .ShouldSatisfyAllConditions(
                cut => cut.Start.ShouldBe(9.85, 0.0001),
                cut => cut.End.ShouldBe(10.55, 0.0001)
            );

    // The judgement is spent once the window is padded; saved cuts read as they did.
    [Fact]
    public void SaysNothingOfItInTheFinishedCut() =>
        JsonSerializer
            .Serialize(_cut)
            .ShouldBe(JsonSerializer.Serialize(new Hit("fucking", _cut.Start, _cut.End, 0)));
}

public class WhenAPriorityWordsTimingIsNotToBeBelieved
{
    [Fact]
    public void CutsAWordTooShortToHaveBeenSaidAsWidelyAsEver() =>
        Cuts.Of("fuck", new Word("fuck", 10.0, 10.2))
            .ShouldSatisfyAllConditions(
                cut => cut.Start.ShouldBe(9.31, 0.0001),
                cut => cut.End.ShouldBe(10.7, 0.0001)
            );

    // Marked by hand: "motherfucker" timed at 0.30 s, from 0.56 s in.
    [Fact]
    public void DoesNotBelieveACompoundWhoseSecondHalfMayBeAllThatWasTimed() =>
        Cuts.Of("motherfucker", new Word("motherfucker", 10.0, 10.3)).Start.ShouldBe(9.41, 0.0001);

    [Fact]
    public void DoesNotBelieveAPhraseWhoseSwearCollapsed() =>
        Cuts.Of("fuck that", new Word("fuck", 10.0, 10.01), new Word("that", 10.01, 10.6))
            .Start.ShouldBe(9.12, 0.0001);

    // A Segment estimate is interpolated: however long it is, nobody timed it.
    [Fact]
    public void DoesNotBelieveAnEstimate() =>
        Cuts.Of(Cuts.Shipped, [new Candidate("fuck", 0, 10.0, 10.3)], ["fuck"])
            .ShouldHaveSingleItem()
            .Start.ShouldBe(9.41, 0.0001);

    // Whoever set wider cuts by hand asked for them everywhere.
    [Fact]
    public void KeepsToATuningSetByHand() =>
        Cuts.Of(
                PriorityTuning
                    .ForOptions(new TranscriptionOptions { PriorityPaddingPost = 0.9 })
                    .PaddingFor(PriorityWordList.Default),
                [],
                ["fucking"],
                new Word("fucking", 10.0, 10.3)
            )
            .ShouldHaveSingleItem()
            .End.ShouldBe(11.2, 0.0001);
}

/// <summary>
/// The aligner can stretch one word over the silence before it: a "fuck" marked at
/// 0.56 s was timed at 3.5 s. Its end is the part that holds.
/// </summary>
public class WhenOneWordIsTimedLongerThanAnyoneWouldSayIt
{
    private static readonly Word Stretched = new("fuck", 10.0, 13.5);

    [Fact]
    public void CutsOnlyItsLastSecond() =>
        Cuts.Of("fuck", Stretched)
            .ShouldSatisfyAllConditions(
                cut => cut.Start.ShouldBe(12.3, 0.0001),
                cut => cut.End.ShouldBe(13.95, 0.0001)
            );

    [Fact]
    public void DoesSoForAnOrdinaryWordToo() =>
        Cuts.Of("shit", new Word("shit", 10.0, 13.5)).Start.ShouldBe(12.35, 0.0001);

    [Fact]
    public void LeavesAWordOfASecondAlone() =>
        Cuts.Of("shit", new Word("shit", 10.0, 11.0)).Start.ShouldBe(9.85, 0.0001);

    [Fact]
    public void LeavesALongPhraseAlone() =>
        Cuts.Of("go to hell", new("go", 10.0, 10.5), new("to", 10.5, 11.0), new("hell", 11.0, 11.5))
            .Start.ShouldBe(9.85, 0.0001);

    // The estimate of the same swear lands early in the stretch that was dropped.
    [Fact]
    public void DoesNotCutTheSameSwearAgainFromItsEstimate() =>
        Cuts.Of(Cuts.Shipped, [new Candidate("fuck", 0, 10.1, 10.4)], ["fuck"], Stretched)
            .Count.ShouldBe(1);
}
