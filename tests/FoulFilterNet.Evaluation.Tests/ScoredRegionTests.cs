using System.Text.Json;
using FoulFilterNet.Domain;
using FoulFilterNet.Evaluation;

namespace FoulFilterNet.Evaluation.Tests;

/// <summary>
/// A reviewed flag: one swear marked in 10-17 s of a 50 s clip. The filter also
/// reports a swear well outside, which nobody judged, and a stray one inside.
/// </summary>
public sealed class AFixtureScoredOverARegion
{
    private readonly FixtureScore _score;
    private readonly ScoreCard _card;

    public AFixtureScoredOverARegion()
    {
        _score = BoundaryScorer.Score(
            Regions.Marked(new PlantedSpan("damn", 12.0, 12.5)),
            [new Hit("damn", 11.9, 12.7), new Hit("damn", 15.0, 15.6), new Hit("damn", 30.0, 31.0)],
            ScoringRules.FinalHits
        );
        _card = ScoreCard.From([_score], ScoringRules.FinalHits);
    }

    [Fact]
    public void FindsTheMarkedSwear() => _score.Spans.Single().Found.ShouldBeTrue();

    [Fact]
    public void CountsOnlyTheStrayInsideAsAFalsePositive() =>
        _score.FalsePositives.Single().Start.ShouldBe(15.0);

    [Fact]
    public void LeavesTheOutsideReportOutOfTheReports() => _card.Reported.ShouldBe(2);

    [Fact]
    public void ComputesPrecisionOverTheRegionsReports() => _card.Precision.ShouldBe(0.5);

    [Fact]
    public void KeepsTheOutsideReportAsIgnored() => _score.Ignored!.Single().Start.ShouldBe(30.0);

    [Fact]
    public void CensorsOnlyWhatTheRegionHolds() => _card.CensoredSeconds.ShouldBe(1.4);
}

/// <summary>Unpaired reports either side of the region's edges, 10 and 17 s.</summary>
public sealed class ReportsAtTheEdgesOfARegion
{
    private readonly FixtureScore _score;
    private readonly ScoreCard _card;

    public ReportsAtTheEdgesOfARegion()
    {
        _score = BoundaryScorer.Score(
            Regions.Marked(),
            [
                new Hit("damn", 9.0, 10.5),
                new Hit("damn", 9.5, 10.5),
                new Hit("damn", 16.5, 17.5),
                new Hit("damn", 16.75, 18.0),
            ],
            ScoringRules.FinalHits
        );
        _card = ScoreCard.From([_score], ScoringRules.FinalHits);
    }

    [Fact]
    public void CountsAMidpointExactlyOnAnEdgeAsInside() =>
        _score.FalsePositives.Select(hit => hit.Start).ShouldBe([9.5, 16.5]);

    [Fact]
    public void IgnoresAMidpointJustOutside() =>
        _score.Ignored!.Select(hit => hit.Start).ShouldBe([9.0, 16.75]);

    // 10-10.5 and 16.5-17
    [Fact]
    public void CensorsOnlyThePartsInside() => _card.CensoredSeconds.ShouldBe(1.0);
}

/// <summary>
/// The region says what was censored inside it, whoever is to blame: an ignored
/// report's tail is still silence the viewer sat through.
/// </summary>
public sealed class AnIgnoredReportReachingIntoTheRegion
{
    private readonly FixtureScore _score;
    private readonly ScoreCard _card;

    public AnIgnoredReportReachingIntoTheRegion()
    {
        _score = BoundaryScorer.Score(
            Regions.Marked(),
            [new Hit("damn", 7.0, 11.0)],
            ScoringRules.FinalHits
        );
        _card = ScoreCard.From([_score], ScoringRules.FinalHits);
    }

    [Fact]
    public void IsNotAFalsePositive() => _score.FalsePositives.ShouldBeEmpty();

    [Fact]
    public void StillCountsItsSecondsInside() => _card.CensoredSeconds.ShouldBe(1.0);
}

/// <summary>
/// The marked swear ends near the region's edge and the merger fused its cut with
/// an unjudged swear beyond it, so the window's midpoint lies outside.
/// </summary>
public sealed class AMergedWindowCentredOutsideTheRegionOverAMarkedSwear
{
    private readonly FixtureScore _score;
    private readonly ScoreCard _card;

    public AMergedWindowCentredOutsideTheRegionOverAMarkedSwear()
    {
        _score = BoundaryScorer.Score(
            Regions.Marked(new PlantedSpan("damn", 16.2, 16.6)),
            [new Hit("damn+go to hell", 16.0, 19.0)],
            ScoringRules.FinalHits
        );
        _card = ScoreCard.From([_score], ScoringRules.FinalHits);
    }

    [Fact]
    public void FindsTheSwear() => _score.Spans.Single().Found.ShouldBeTrue();

    [Fact]
    public void CoversTheSwear() => _score.Spans.Single().Covered.ShouldBeTrue();

    [Fact]
    public void IsNotIgnored() => _score.Ignored.ShouldBeEmpty();

    [Fact]
    public void IsNotAFalsePositive() => _score.FalsePositives.ShouldBeEmpty();

    [Fact]
    public void CountsAsAReport() => _card.Reported.ShouldBe(1);

    [Fact]
    public void CensorsOnlyUpToTheEdge() => _card.CensoredSeconds.ShouldBe(1.0);
}

/// <summary>The same window over the marked swear, but carrying other words: it heard something else.</summary>
public sealed class AWindowCentredOutsideTheRegionWithoutTheMarkedPhrase
{
    private readonly FixtureScore _score = BoundaryScorer.Score(
        Regions.Marked(new PlantedSpan("damn", 16.2, 16.6)),
        [new Hit("go to hell", 16.0, 19.0)],
        ScoringRules.FinalHits
    );

    [Fact]
    public void MissesTheSwear() => _score.Spans.Single().Found.ShouldBeFalse();

    [Fact]
    public void IsIgnored() => _score.Ignored!.Count.ShouldBe(1);
}

/// <summary>
/// The marked swear was missed and the same word, unjudged, was reported just
/// beyond the edge. It is within the match window, so without the region it would
/// pair; here that would hide the very miss the flag was raised for.
/// </summary>
public sealed class ANeighbourOutsideTheRegionNearAMissedSwear
{
    private readonly FixtureScore _score = BoundaryScorer.Score(
        Regions.Marked(new PlantedSpan("damn", 16.2, 16.6)),
        [new Hit("damn", 17.2, 17.8)],
        ScoringRules.FinalHits
    );

    [Fact]
    public void DoesNotStandInForTheMissedSwear() => _score.Spans.Single().Found.ShouldBeFalse();

    [Fact]
    public void IsIgnored() => _score.Ignored!.Count.ShouldBe(1);
}

/// <summary>
/// A raw word heard just after the swear it belongs to. Unpadded they do not touch;
/// the cut made of it will, so both levels must call the swear found.
/// </summary>
public sealed class ARawWordOutsideTheRegionWhosePaddingReachesTheSwear
{
    private readonly FixtureTruth _fixture = Regions.Marked(new PlantedSpan("damn", 16.5, 17.0));

    [Fact]
    public void IsPairedAsARawWord() =>
        BoundaryScorer
            .Score(_fixture, [new Hit("damn", 17.1, 17.4)], ScoringRules.RawWords)
            .Spans.Single()
            .Found.ShouldBeTrue();

    [Fact]
    public void IsPairedAsAFinalHit() =>
        BoundaryScorer
            .Score(_fixture, [new Hit("damn", 16.95, 17.65)], ScoringRules.FinalHits)
            .Spans.Single()
            .Found.ShouldBeTrue();
}

/// <summary>A flag whose cut was "not a swear": nothing marked, so any cut inside is wrong.</summary>
public sealed class ARegionWithNothingMarked
{
    private readonly FixtureScore _score = BoundaryScorer.Score(
        Regions.Marked(),
        [new Hit("damn", 12.0, 12.6), new Hit("damn", 40.0, 40.6)],
        ScoringRules.FinalHits
    );

    [Fact]
    public void CountsTheCutInsideAsAFalsePositive() =>
        _score.FalsePositives.Single().Start.ShouldBe(12.0);
}

/// <summary>Raw words are censored with their padding, which is clipped to the region too.</summary>
public sealed class ARawWordWhosePaddingCrossesTheRegionsEdge
{
    // Padded 0.15/0.25 to 9.95-10.65, of which 10-10.65 is inside.
    [Fact]
    public void CensorsOnlyThePaddingInside() =>
        ScoreCard
            .From(
                [
                    BoundaryScorer.Score(
                        Regions.Marked(),
                        [new Hit("damn", 10.1, 10.4)],
                        ScoringRules.RawWords
                    ),
                ],
                ScoringRules.RawWords
            )
            .CensoredSeconds.ShouldBe(0.65);
}

/// <summary>The JSON is diffed between runs, so a region must not touch a report without one.</summary>
public sealed class TheJsonOfAFixtureWithAndWithoutARegion
{
    private readonly JsonElement _without = Json(Fixtures.Single("damn", 1.0, 1.5));
    private readonly JsonElement _with = Json(Regions.Marked());

    [Fact]
    public void HasNoRegionWhenThereIsNone() =>
        _without
            .EnumerateObject()
            .Select(member => member.Name)
            .ShouldBe(["file", "spans", "reported", "falsePositives", "expectedFalsePositives"]);

    [Fact]
    public void WritesTheRegion() =>
        _with.GetProperty("scored").GetProperty("from").GetDouble().ShouldBe(10.0);

    [Fact]
    public void WritesWhatWasIgnored() => _with.GetProperty("ignored").GetArrayLength().ShouldBe(1);

    private static JsonElement Json(FixtureTruth fixture)
    {
        var run = new FixtureRun(
            fixture,
            Words: [],
            RawHits: [],
            FinalHits: [new Hit("damn", 1.0, 1.5)],
            UsedCachedTranscript: true,
            ElapsedSeconds: 0.5
        );
        var report = EvaluationReport.Build([run], new EvaluationRunInfo());

        return JsonDocument
            .Parse(ReportFormatter.ToJson(report))
            .RootElement.GetProperty("finalHits")
            .GetProperty("fixtures")[0];
    }
}

/// <summary>The manifest the Web host writes from reviewed flags, beside a fixture with no region.</summary>
public sealed class ParsingAManifestWithAScoredRegion
{
    private readonly IReadOnlyList<FixtureTruth> _fixtures = GroundTruthManifest.Parse(
        """
        { "fixtures": [
            { "file": "flag.flac", "kind": "audio", "duration": 50, "scored": [23.5, 30.51],
              "hits": [ { "phrase": "damn", "start": 23.5, "end": 30.51 } ] },
            { "file": "whole.mp3", "kind": "audio", "duration": 8, "hits": [ ] }
        ] }
        """,
        innocentFixtures: []
    );

    [Fact]
    public void ReadsTheRegion() => _fixtures[0].Scored.ShouldBe(new ScoredRegion(23.5, 30.51));

    [Fact]
    public void AcceptsASwearFillingTheRegion() => _fixtures[0].Spans.Count.ShouldBe(1);

    [Fact]
    public void LeavesAFixtureWithoutOneScoredWhole() => _fixtures[1].Scored.ShouldBeNull();
}

/// <summary>
/// A region that cannot be read must stop the run: scoring the whole clip instead
/// would report every unjudged swear in it as a false positive.
/// </summary>
public sealed class ParsingAMalformedScoredRegion
{
    [Theory]
    [InlineData("null")]
    [InlineData("12.5")]
    [InlineData("{ \"from\": 1, \"to\": 2 }")]
    [InlineData("[ ]")]
    [InlineData("[ 1 ]")]
    [InlineData("[ 1, 2, 3 ]")]
    [InlineData("[ \"1\", \"2\" ]")]
    [InlineData("[ 1, 1e999 ]")]
    [InlineData("[ 2, 2 ]")]
    [InlineData("[ 3, 2 ]")]
    public void NamesTheFile(string scored) =>
        Should
            .Throw<InvalidDataException>(() => Parse(scored, "[ ]"))
            .Message.ShouldContain("flag.flac");

    [Theory]
    [InlineData(9.9, 10.5)]
    [InlineData(16.5, 17.1)]
    [InlineData(20.0, 21.0)]
    public void RejectsASwearNotInsideIt(double start, double end) =>
        Should
            .Throw<InvalidDataException>(() =>
                Parse(
                    "[ 10, 17 ]",
                    FormattableString.Invariant(
                        $"[ {{ \"phrase\": \"damn\", \"start\": {start}, \"end\": {end} }} ]"
                    )
                )
            )
            .Message.ShouldContain("flag.flac");

    private static IReadOnlyList<FixtureTruth> Parse(string scored, string hits) =>
        GroundTruthManifest.Parse(
            $$"""
            { "fixtures": [ { "file": "flag.flac", "kind": "audio", "duration": 50,
                "scored": {{scored}}, "hits": {{hits}} } ] }
            """,
            innocentFixtures: []
        );
}

internal static class Regions
{
    /// <summary>A 50 s clip judged from 10 to 17 s.</summary>
    public static FixtureTruth Marked(params PlantedSpan[] spans) =>
        new("flag.flac", "audio", 50, spans) { Scored = new ScoredRegion(10, 17) };
}
