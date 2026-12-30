using System.Text.Json;
using FoulFilterNet.Domain;
using FoulFilterNet.Evaluation;

namespace FoulFilterNet.Evaluation.Tests;

/// <summary>
/// Three marked clips: an ordinary one found, a misheard one that is a false positive,
/// and a noisy one, set aside as a special case, that is missed.
/// </summary>
public sealed class ClipsOfSeveralCategories
{
    private const string Manifest = """
        {"fixtures": [
          {"file": "plain.flac", "kind": "audio", "duration": 50, "scored": [10, 20],
           "hits": [{"phrase": "damn", "start": 12, "end": 12.5}]},
          {"file": "misheard.flac", "kind": "audio", "duration": 50, "scored": [10, 20], "hits": [],
           "category": "misheard", "note": "the word was\ndam"},
          {"file": "noisy.flac", "kind": "audio", "duration": 50, "scored": [10, 20],
           "hits": [{"phrase": "damn", "start": 12, "end": 12.5}],
           "category": "noisy", "setAside": true}
        ]}
        """;

    private readonly EvaluationReport _report;
    private readonly string _table;

    public ClipsOfSeveralCategories()
    {
        var fixtures = GroundTruthManifest.Parse(Manifest, []);
        _report = EvaluationReport.Build(
            [
                Run(fixtures[0], new Hit("damn", 11.9, 12.7)),
                Run(fixtures[1], new Hit("damn", 14.0, 15.0)),
                Run(fixtures[2]),
            ],
            new EvaluationRunInfo()
        );
        _table = ReportFormatter.ToTable(_report);

        fixtures.Count.ShouldBe(3);
    }

    private static FixtureRun Run(FixtureTruth fixture, params Hit[] hits) =>
        new(fixture, [], hits, hits, UsedCachedTranscript: true, ElapsedSeconds: 0);

    private CategoryScore Category(string name) =>
        _report.FinalHits.Categories!.Single(category => category.Name == name);

    [Fact]
    public void KeepsASpecialCaseOutOfTheMainScore() => _report.FinalHits.Summary.Spans.ShouldBe(1);

    [Fact]
    public void CountsAnyOtherCategoryInTheMainScore() =>
        _report.FinalHits.Summary.FalsePositives.ShouldBe(1);

    [Fact]
    public void ScoresTheSpecialCaseByItself() => Category("noisy").Summary.Detection.ShouldBe(0);

    [Fact]
    public void SaysWhichIsSetAside() =>
        _report
            .FinalHits.Categories!.Select(c => (c.Name, c.SetAside))
            .ShouldBe([("ordinary", false), ("misheard", false), ("noisy", true)]);

    [Fact]
    public void StillListsEveryFixture() => _report.FinalHits.Fixtures.Count.ShouldBe(3);

    [Fact]
    public void TabulatesEachCategory() =>
        _table.ShouldContain("noisy (special case, not in the score above)");

    [Fact]
    public void TabulatesTheNoteOnOneLine() => _table.ShouldContain("the word was dam");

    [Fact]
    public void WritesTheCategoryAsJson() =>
        JsonDocument
            .Parse(ReportFormatter.ToJson(_report))
            .RootElement.GetProperty("finalHits")
            .GetProperty("fixtures")[2]
            .GetProperty("category")
            .GetString()
            .ShouldBe("noisy");
}

/// <summary>The generated fixtures have no categories, and their report is as it was.</summary>
public sealed class ClipsOfNoCategory
{
    private readonly EvaluationReport _report = EvaluationReport.Build(
        [
            new FixtureRun(
                new FixtureTruth("a.mp3", "audio", 5, []),
                [],
                [],
                [],
                UsedCachedTranscript: true,
                ElapsedSeconds: 0
            ),
        ],
        new EvaluationRunInfo()
    );

    [Fact]
    public void AreNotBrokenDown() => _report.FinalHits.Categories.ShouldBeNull();

    [Fact]
    public void SayNothingOfThemInTheJson() =>
        ReportFormatter.ToJson(_report).ShouldNotContain("categor");
}
