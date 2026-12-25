using FoulFilterNet.Domain;
using FoulFilterNet.Transcription;
using FoulFilterNet.Web.Flags;

namespace FoulFilterNet.Web.Tests;

/// <summary>
/// The clip is the two windows around the flag, so that hearing the clip alone is hearing
/// what Watch heard. Checked over lengths either side of every place the plan changes
/// shape, and playheads across all of each.
/// </summary>
public class WhenPlanningAClip
{
    public static TheoryData<double> Durations =>
        [
            0.5,
            19.0,
            27.999,
            28.0,
            28.001,
            30.0,
            49.9,
            50.0,
            50.001,
            71.37,
            72.0,
            72.013,
            93.9,
            600.0,
            3601.234,
            25513.417,
        ];

    private static IEnumerable<double> Playheads(double duration)
    {
        var step = Math.Max(duration / 997, 0.05);
        for (var at = 0.0; at < duration; at += step)
        {
            yield return at;
        }

        yield return duration;
    }

    private static int Holding(IReadOnlyList<TranscriptionWindow> plan, double at) =>
        Enumerable.Range(0, plan.Count).Single(i => at >= plan[i].KeepFrom && at < plan[i].KeepTo);

    [Theory]
    [MemberData(nameof(Durations))]
    public void PlansTheClipIntoTheVideosOwnWindows(double duration)
    {
        var plan = TranscriptionWindows.Plan(duration);
        foreach (var at in Playheads(duration))
        {
            var clip = FlagClipPlan.For(duration, at);
            var expected = plan.Where(w => w.Start >= clip.Start && w.End <= clip.End).ToList();
            var actual = TranscriptionWindows.Plan(clip.End - clip.Start);

            actual.Count.ShouldBe(Math.Min(2, plan.Count));
            actual.Count.ShouldBe(expected.Count);
            for (var i = 0; i < actual.Count; i++)
            {
                (actual[i].Start + clip.Start).ShouldBe(expected[i].Start, 1e-6);
                (actual[i].End + clip.Start).ShouldBe(expected[i].End, 1e-6);
            }
        }
    }

    /// <summary>The words between the two are divided as they were.</summary>
    [Theory]
    [MemberData(nameof(Durations))]
    public void SharesTheOverlapWhereTheVideoDid(double duration)
    {
        var plan = TranscriptionWindows.Plan(duration);
        foreach (var at in Playheads(duration).Where(_ => plan.Count > 1))
        {
            var clip = FlagClipPlan.For(duration, at);
            var first = plan.Single(w => w.Start == clip.Start);
            (TranscriptionWindows.Plan(clip.End - clip.Start)[0].KeepTo + clip.Start).ShouldBe(
                first.KeepTo,
                1e-6
            );
        }
    }

    [Theory]
    [MemberData(nameof(Durations))]
    public void HoldsTheWindowThatHeardTheFlag(double duration)
    {
        var plan = TranscriptionWindows.Plan(duration);
        foreach (var at in Playheads(duration))
        {
            var clip = FlagClipPlan.For(duration, at);
            var window = plan[Holding(plan, at)];
            (clip.Start <= window.Start && window.End <= clip.End).ShouldBeTrue();
        }
    }

    [Theory]
    [MemberData(nameof(Durations))]
    public void SaysWhenItHoldsTheVideosLastWindow(double duration)
    {
        foreach (var at in Playheads(duration))
        {
            var clip = FlagClipPlan.For(duration, at);
            clip.ReachesEnd.ShouldBe(clip.End >= duration);
        }
    }

    [Fact]
    public void IsFiftySecondsInTheMiddle() =>
        FlagClipPlan.For(600.0, 100.0).ShouldBe(new FlagClipPlan(66.0, 116.0, false));

    [Fact]
    public void IsTheFirstTwoWindowsAtTheStart() =>
        FlagClipPlan.For(600.0, 0.0).ShouldBe(new FlagClipPlan(0.0, 50.0, false));

    [Fact]
    public void IsAllOfAShortVideo() =>
        FlagClipPlan.For(20.0, 5.0).ShouldBe(new FlagClipPlan(0.0, 20.0, true));

    [Fact]
    public void AFlagJustPastTheEndTakesTheLastWindows() =>
        FlagClipPlan.For(200.0, 201.0).ReachesEnd.ShouldBeTrue();
}

public class WhenResolvingATypedWord
{
    private static readonly BadWordsList List = BadWordsList.FromLines([
        "hell",
        "go to hell",
        "damn",
        "damn it",
    ]);

    [Theory]
    [InlineData("damn", "damn")]
    [InlineData("DAMN!", "damn")]
    [InlineData("oh damn", "damn")]
    [InlineData("damn it", "damn it")]
    [InlineData("just go to hell then", "go to hell")]
    [InlineData("hell damn it", "damn it")]
    [InlineData("hell or damn", "hell")]
    public void FindsTheListsOwnLongestEntry(string typed, string entry) =>
        FlagPhrases.Resolve(typed, List).ShouldBe(entry);

    [Theory]
    [InlineData("heck")]
    [InlineData("damnation")]
    [InlineData("***")]
    [InlineData("")]
    [InlineData(null)]
    public void FindsNothingThatIsNotOnTheList(string? typed) =>
        FlagPhrases.Resolve(typed, List).ShouldBeNull();

    /// <summary>The evaluator pairs a mark with the Hit the matcher makes, by phrase.</summary>
    [Theory]
    [InlineData("damn it")]
    [InlineData("go to hell")]
    [InlineData("damn")]
    public void AgreesWithWhatAHitWouldBeCalled(string spoken) =>
        FlagPhrases
            .Resolve(spoken, List)
            .ShouldBe(
                PhraseMatcher
                    .FindHits(
                        [.. spoken.Split(' ').Select((word, i) => new Word(word, i, i + 0.5))],
                        List
                    )
                    .ShouldHaveSingleItem()
                    .Phrase
            );
}

public class WhenCheckingAFlagId
{
    [Fact]
    public void AcceptsWhatItMakes() =>
        FlagId
            .IsValid(FlagId.New(new DateTimeOffset(2026, 12, 25, 9, 8, 7, TimeSpan.Zero)))
            .ShouldBeTrue();

    [Fact]
    public void StartsWithTheUtcTime() =>
        FlagId
            .New(new DateTimeOffset(2026, 12, 25, 9, 8, 7, TimeSpan.FromHours(2)))
            .ShouldStartWith("20261225-070807-");

    [Theory]
    [InlineData("manifest")]
    [InlineData("20261225-090807-0123456")]
    [InlineData("20261225-090807-0123456G")]
    [InlineData("20261225-090807-ABCDEF01")]
    [InlineData("20261225-090807-01234567\n")]
    [InlineData("../20261225-090807-01234567")]
    [InlineData("\u06620261225-090807-01234567")]
    [InlineData("")]
    [InlineData(null)]
    public void RefusesAnythingElse(string? id) => FlagId.IsValid(id).ShouldBeFalse();
}

public class WhenCappingText
{
    [Fact]
    public void LeavesShortTextAlone() => FlagText.Cap("abc", 3).ShouldBe("abc");

    [Fact]
    public void CutsLongText() => FlagText.Cap("abcd", 3).ShouldBe("abc");

    [Fact]
    public void NeverSplitsASurrogatePair() => FlagText.Cap("ab\U0001F600", 3).ShouldBe("ab");
}

/// <summary>What the page is given to judge, worked out once, on the server.</summary>
public class WhenWorkingOutWhatToJudge
{
    /// <summary>At 100 s, with the clip 66 to 116 s of 200.</summary>
    private static readonly FlagRecord Flag = new()
    {
        SchemaVersion = 1,
        Id = "20261225-090807-01234567",
        RequestId = "r",
        CreatedAt = DateTimeOffset.UnixEpoch,
        Kind = "bad_cut",
        Position = 100.0,
        Video = new("youtube", "jNQXAC9IVRw", null, null, null, null, 200.0),
        Clip = new("captured", null, 66.0, 116.0),
        Configuration = new("m", true, 0, 0, 0, 0, 0, 0, 0, "v"),
    };

    private static FlagRecord With(FlagCut[]? player, FlagCut[]? server) =>
        Flag with
        {
            PlayerCuts = player is null ? null : new("s", 1, player),
            Analysis = server is null
                ? null
                : new(
                    "session",
                    "s",
                    2,
                    "transcribing",
                    false,
                    [new(60.0, 90.0), new(110.0, 130.0)],
                    server,
                    [new("before", 60.0, 61.0), new("oh", 70.0, 70.5), new("edge", 115.9, 116.4)],
                    []
                ),
        };

    private static (double, double, string)[] Cuts(FlagCut[]? player, FlagCut[]? server) =>
        [.. FlagJudgement.For(With(player, server))!.Cuts.Select(c => (c.Start, c.End, c.Source))];

    [Fact]
    public void ThereIsNothingWithoutAClip() =>
        FlagJudgement.For(Flag with { Clip = new("pending") }).ShouldBeNull();

    [Fact]
    public void TheClipHasItsOwnLength() => FlagJudgement.For(Flag)!.Duration.ShouldBe(50.0);

    [Fact]
    public void TheFlagIsOnTheClipsClock() => FlagJudgement.For(Flag)!.Position.ShouldBe(34.0);

    [Fact]
    public void WordsAreOnTheClipsClockAndHeldToIt() =>
        FlagJudgement
            .For(With(null, []))!
            .Words.ShouldBe([new Word("oh", 4.0, 4.5), new Word("edge", 49.9, 50.0)]);

    [Fact]
    public void CoverageIsOnTheClipsClockAndHeldToIt() =>
        FlagJudgement.For(With(null, []))!.Coverage.ShouldBe([new(0.0, 24.0), new(44.0, 50.0)]);

    /// <summary>What was heard is what the player cut, whatever the server thinks now.</summary>
    [Fact]
    public void ThePlayersCutsCountUpToTheFlag() =>
        Cuts([new(90, 91, "damn")], [new(90, 92, "damn")]).ShouldBe([(24, 25, "player")]);

    [Fact]
    public void TheServersCutsCountAfterIt() =>
        Cuts([new(105, 106, "damn")], [new(105, 107, "damn")]).ShouldBe([(39, 41, "server")]);

    [Fact]
    public void ACutUnderWayAtTheFlagIsCountedOnce() =>
        Cuts([new(99, 102, "damn")], [new(101, 103, "damn")]).ShouldBe([(33, 36, "player")]);

    [Fact]
    public void WithoutThePlayersCutsTheServersStandIn() =>
        Cuts(null, [new(90, 91, "damn"), new(105, 106, "damn")])
            .ShouldBe([(24, 25, "server"), (39, 40, "server")]);

    [Fact]
    public void WithoutTheServersThePlayersStandIn() =>
        Cuts([new(105, 106, "damn")], null).ShouldBe([(39, 40, "player")]);

    [Fact]
    public void APlayerCuttingNothingIsBelieved() =>
        Cuts([], [new(90, 91, "damn")]).ShouldBeEmpty();

    [Fact]
    public void CutsOutsideTheClipAreLeftOut() =>
        Cuts([new(50, 66, "damn")], [new(116, 117, "damn")]).ShouldBeEmpty();

    [Fact]
    public void ACutAcrossTheClipsEdgeIsHeldToIt() =>
        Cuts([new(65, 67, "damn")], null).ShouldBe([(0, 1, "player")]);

    [Fact]
    public void AMergedCutNamesEachPhrase() =>
        FlagJudgement
            .For(With([new(90, 91, "damn+go to hell")], null))!
            .Cuts.ShouldHaveSingleItem()
            .Phrases.ShouldBe(["damn", "go to hell"]);

    /// <summary>The user's choice, 2026-12-25: 15 s was too much to judge.</summary>
    [Fact]
    public void TheRegionIsFiveSecondsBeforeToTwoAfter() =>
        FlagJudgement.For(Flag)!.Region.ShouldBe(new FlagSpan(29.0, 36.0));

    [Fact]
    public void TheRegionGrowsToHoldACutItTouches() =>
        FlagJudgement
            .For(With([new(94, 96, "damn")], [new(101, 104, "damn")]))!
            .Region.ShouldBe(new FlagSpan(28.0, 38.0));

    [Fact]
    public void AGrownRegionHoldsWhatItGrewInto() =>
        FlagJudgement
            .For(With([new(93, 94.5, "damn"), new(94, 96, "damn")], null))!
            .Region.From.ShouldBe(27.0);

    /// <summary>The outer 3 s were another window's to hear.</summary>
    [Fact]
    public void TheRegionStaysOutOfTheOuterSeconds() =>
        FlagJudgement.For(Flag)!.Limits.ShouldBe(new FlagSpan(3.0, 47.0));

    [Fact]
    public void TheRegionIsHeldToItsLimits() =>
        FlagJudgement.For(Flag with { Position = 112.9 })!.Region.To.ShouldBe(47.0);

    [Fact]
    public void AtTheVideosStartTheRegionMayStartWithIt() =>
        FlagJudgement
            .For(Flag with { Position = 3.0, Clip = new("captured", null, 0.0, 50.0) })!
            .Region.ShouldBe(new FlagSpan(0.0, 5.0));

    [Fact]
    public void AtTheVideosEndTheRegionMayEndWithIt() =>
        FlagJudgement
            .For(Flag with { Position = 199.5, Clip = new("captured", null, 154.0, 200.0) })!
            .Region.ShouldBe(new FlagSpan(40.5, 46.0));
}
