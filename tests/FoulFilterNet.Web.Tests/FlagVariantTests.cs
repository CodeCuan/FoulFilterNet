using System.Text.Json;
using FoulFilterNet.Domain;
using FoulFilterNet.Evaluation;
using FoulFilterNet.Web.Flags;
using Microsoft.Extensions.Logging.Abstractions;

namespace FoulFilterNet.Web.Tests;

/// <summary>Reports written by the evaluator's own code, beside two flags.</summary>
public sealed class WhenReadingVariants : FlagStoreScenario
{
    private readonly FlagVariants _variants;
    private readonly FlagRecord _flag;
    private readonly FlagRecord _other;

    public WhenReadingVariants()
    {
        _flag = Add();
        _other = Add("other");
        Directory.CreateDirectory(InFolder("variants"));
        _variants = new FlagVariants(InFolder("variants"), NullLogger<FlagVariants>.Instance);
    }

    private void Write(string name, string content) =>
        File.WriteAllText(Path.Combine(InFolder("variants"), name + ".json"), content);

    private string Report(ScoredRegion? scored, params Hit[] hits) =>
        ReportFormatter.ToJson(
            EvaluationReport.Build(
                [
                    new FixtureRun(
                        new FixtureTruth(_flag.Id + ".flac", "audio", 50, []) { Scored = scored },
                        [],
                        [],
                        hits,
                        false,
                        1
                    ),
                ],
                new EvaluationRunInfo
                {
                    Model = "large-v3-turbo",
                    PriorityPadding = "off",
                    StartedAt = "2026-12-30T10:00:00+00:00",
                }
            )
        );

    private string[] Names() => [.. _variants.For(_flag).Select(variant => variant.Name)];

    [Fact]
    public void ThereAreNoneWithoutTheFolder()
    {
        Directory.Delete(InFolder("variants"));
        _variants.For(_flag).ShouldBeEmpty();
    }

    [Fact]
    public void AReportsCutsAreRead()
    {
        Write("baseline", Report(null, new Hit("damn", 1.5, 2.25)));
        _variants.For(_flag).ShouldHaveSingleItem().Cuts.ShouldBe([new FlagCut(1.5, 2.25, "damn")]);
    }

    /// <summary>A report made with <c>scored</c> sets aside what lies outside it, cut all the same.</summary>
    [Fact]
    public void WhatItSetAsideIsCutToo()
    {
        Write(
            "baseline",
            Report(new(10, 20), new Hit("c", 30, 31), new Hit("b", 12, 13), new Hit("a", 1, 2))
        );
        _variants.For(_flag)[0].Cuts.Select(cut => cut.Phrase).ShouldBe(["a", "b", "c"]);
    }

    [Fact]
    public void ItSaysWhatItWasMadeWith()
    {
        Write("baseline", Report(null));
        _variants
            .For(_flag)[0]
            .Run.ShouldBe(new FlagVariantRun("large-v3-turbo", "off", "2026-12-30T10:00:00+00:00"));
    }

    [Fact]
    public void AClipListedWithNoCutsIsCutNowhere()
    {
        Write("baseline", Report(null));
        _variants.For(_flag).ShouldHaveSingleItem().Cuts.ShouldBeEmpty();
    }

    [Fact]
    public void AClipNotListedHasNoSuchVariant()
    {
        Write("baseline", Report(null));
        _variants.For(_other).ShouldBeEmpty();
    }

    [Fact]
    public void TheyAreInOrderOfName()
    {
        Write("profiles", Report(null));
        Write("baseline", Report(null));
        Names().ShouldBe(["baseline", "profiles"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{")]
    [InlineData("{}")]
    [InlineData("{\"run\":{},\"finalHits\":null}")]
    [InlineData("{\"run\":{},\"finalHits\":{\"fixtures\":[null]}}")]
    [InlineData("{\"run\":{},\"finalHits\":{\"fixtures\":[{\"file\":\"x\"}]}}")]
    [InlineData(
        "{\"run\":{},\"finalHits\":{\"fixtures\":[{\"file\":\"x\",\"reported\":[{\"start\":1}]}]}}"
    )]
    [InlineData(
        "{\"run\":{},\"finalHits\":{\"fixtures\":[{\"file\":\"x\",\"reported\":[{\"start\":1,\"end\":1e999,\"phrase\":\"a\"}]}]}}"
    )]
    public void OneThatCannotBeReadIsSkippedAndTheRestAreNot(string content)
    {
        Write("broken", content);
        Write("profiles", Report(null));
        Names().ShouldBe(["profiles"]);
    }

    [Theory]
    [InlineData("Baseline")]
    [InlineData("my report")]
    [InlineData("a_b")]
    [InlineData("a.b")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void OneWithAnotherKindOfNameIsSkipped(string name)
    {
        Write(name, Report(null));
        _variants.For(_flag).ShouldBeEmpty();
    }

    [Fact]
    public void OneBeingWrittenIsReadLater()
    {
        Write("baseline", Report(null));
        using (
            new FileStream(
                Path.Combine(InFolder("variants"), "baseline.json"),
                FileMode.Open,
                FileAccess.ReadWrite,
                FileShare.None
            )
        )
        {
            _variants.For(_flag).ShouldBeEmpty();
        }

        Names().ShouldBe(["baseline"]);
    }

    [Fact]
    public void OneMadeAgainIsReadAgain()
    {
        Write("baseline", Report(null));
        _variants.For(_flag);
        Write("baseline", Report(null, new Hit("damn", 1, 2)));
        _variants.For(_flag)[0].Cuts.Count.ShouldBe(1);
    }
}

public sealed class WhenAFlagHasVariants : FlagScenario
{
    private readonly string _id;

    public WhenAFlagHasVariants()
    {
        _id = FlagApi.CreateCaptured(Client);
        var folder = Directory.CreateDirectory(Path.Combine(App.FlagDirectory, "variants"));
        File.WriteAllText(
            Path.Combine(folder.FullName, "baseline.json"),
            $$$"""
            {"run":{"model":"m","priorityPadding":"p","startedAt":"t"},
             "finalHits":{"fixtures":[{"file":"{{{_id}}}.flac","reported":[{"phrase":"damn","start":1,"end":2,"wordIndex":null}]}]}}
            """
        );
    }

    private const string Expected =
        """[{"name":"baseline","run":{"model":"m","padding":"p","started_at":"t"},"cuts":[{"start":1,"end":2,"phrase":"damn"}]}]""";

    [Fact]
    public void ThePageGetsExactlyTheContract() =>
        JsonSerializer
            .Serialize(FlagApi.Get(Client, _id).GetProperty("variants"))
            .ShouldBe(Expected);

    /// <summary>The page draws them from this answer, as soon as the review is saved.</summary>
    [Fact]
    public void SavingAReviewAnswersWithThemToo()
    {
        using var saved = FlagApi.PutReview(Client, _id, FlagApi.Review());
        JsonSerializer.Serialize(FlagApi.Read(saved).GetProperty("variants")).ShouldBe(Expected);
    }
}

/// <summary><c>flags/clips.json</c>, read by the evaluator's own reader.</summary>
public sealed class WhenClipsAreListedForTheEvaluator : FlagScenario
{
    private readonly string _id;

    public WhenClipsAreListedForTheEvaluator() => _id = FlagApi.CreateCaptured(Client);

    private string Path => System.IO.Path.Combine(App.FlagDirectory, "clips.json");

    private IReadOnlyList<FixtureTruth> Listed() => GroundTruthManifest.Load(Path, ["none"]);

    [Fact]
    public void AClipIsListedBeforeItsReview() =>
        Listed().ShouldHaveSingleItem().File.ShouldBe(_id + ".flac");

    [Fact]
    public void ItHasItsLength() => Listed()[0].Duration.ShouldBe(50.0);

    [Fact]
    public void ReviewedItStillClaimsNothing()
    {
        FlagApi.PutReview(Client, _id, FlagApi.Review([FlagApi.Swear(32, 33)]));
        (Listed()[0].Spans.Count, Listed()[0].Scored).ShouldBe((0, null));
    }

    [Fact]
    public void AFlagWithoutItsAudioIsNotListed()
    {
        App.AudioFiles.CutFailure = new InvalidOperationException("no");
        FlagApi.WaitFor(
            Client,
            FlagApi.Create(Client, FlagApi.Request(requestId: "click-2")),
            "failed"
        );
        Listed().Count.ShouldBe(1);
    }

    [Fact]
    public void DeletedItIsGone()
    {
        FlagApi.Send(Client, HttpMethod.Delete, $"/flags/{_id}");
        Listed().ShouldBeEmpty();
    }

    /// <summary>The other list is read by the same reader, so its marks and region are too.</summary>
    [Fact]
    public void TheReviewedOnesAreReadByItAsWell()
    {
        FlagApi.PutReview(Client, _id, FlagApi.Review([FlagApi.Swear(32, 33)]));
        var fixture = GroundTruthManifest
            .Load(System.IO.Path.Combine(App.FlagDirectory, "manifest.json"), ["none"])
            .ShouldHaveSingleItem();
        (fixture.Spans.Count, fixture.Scored).ShouldBe((1, new ScoredRegion(19, 36)));
    }
}
