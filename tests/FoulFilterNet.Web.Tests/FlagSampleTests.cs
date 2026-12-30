using System.Collections;
using System.Net;
using System.Reflection;
using System.Text.Json;
using FoulFilterNet.Domain;
using FoulFilterNet.Sources;
using FoulFilterNet.Transcription;
using FoulFilterNet.Watch;
using FoulFilterNet.Web.Flags;
using Microsoft.Extensions.DependencyInjection;

namespace FoulFilterNet.Web.Tests;

/// <summary>Which swears are taken, and how they are divided into clips to mark.</summary>
public class WhenChoosingSamples
{
    private const double All = double.PositiveInfinity;

    private static FlagCut Cut(double start, double end, string phrase = "damn") =>
        new(start, end, phrase);

    private static FlagSampling Choose(
        FlagCut[] cuts,
        int count = 10,
        double heardTo = All,
        params FlagSpan[] held
    ) => FlagSamples.Choose(cuts, heardTo, held, count);

    private static (double, double)[] Regions(FlagSampling sampling) =>
        [.. sampling.Samples.Select(sample => (sample.Region.From, sample.Region.To))];

    [Fact]
    public void ARegionIsTheCutAndASecondEitherSide() =>
        Regions(Choose([Cut(20, 21)])).ShouldBe([(19, 22)]);

    [Fact]
    public void ARegionDoesNotStartBeforeTheVideo() =>
        Regions(Choose([Cut(0.4, 1)])).ShouldBe([(0, 2)]);

    [Fact]
    public void CutsWhoseRegionsTouchShareASample() =>
        Regions(Choose([Cut(20, 21), Cut(23, 24)])).ShouldBe([(19, 25)]);

    [Fact]
    public void CutsFurtherApartDoNot() =>
        Regions(Choose([Cut(20, 21), Cut(23.001, 24)])).ShouldBe([(19, 22), (22.001, 25)]);

    [Fact]
    public void ARegionOfTenSecondsIsAllowed() =>
        Regions(Choose([Cut(20, 23), Cut(24, 28)])).ShouldBe([(19, 29)]);

    [Fact]
    public void PastTenSecondsItSplitsHalfwayBetweenTwoCuts() =>
        Regions(Choose([Cut(20, 23), Cut(24, 26), Cut(27, 28.5)]))
            .ShouldBe([(19, 26.5), (26.5, 29.5)]);

    [Fact]
    public void ASingleLongerCutStandsAlone() =>
        Regions(Choose([Cut(20, 32), Cut(33, 34)])).ShouldBe([(19, 32.5), (32.5, 35)]);

    [Fact]
    public void AMergedCutIsTwoSwears() => Choose([Cut(20, 21, "damn+hell")]).Heard.ShouldBe(2);

    /// <summary>Nine and then two: half a cut cannot be marked.</summary>
    [Fact]
    public void TheCutThatReachesTheCountIsTakenWhole() =>
        Choose([Cut(20, 21), Cut(40, 41, "damn+hell"), Cut(60, 61)], count: 2).Heard.ShouldBe(3);

    [Fact]
    public void NothingIsTakenPastTheCount() =>
        Choose([Cut(20, 21), Cut(40, 41, "damn+hell"), Cut(60, 61)], count: 2)
            .Samples.Count.ShouldBe(2);

    /// <summary>The next request will take it, and no swear may be in two clips.</summary>
    [Fact]
    public void TheNextSwearIsLeftOutOfTheLastRegion() =>
        Regions(Choose([Cut(20, 21), Cut(21.5, 22)], count: 1)).ShouldBe([(19, 21.25)]);

    [Fact]
    public void ACutCountsOnceTwoSecondsPastItAreHeard() =>
        Choose([Cut(20, 21)], heardTo: 23).Heard.ShouldBe(1);

    [Fact]
    public void ACutNearerTheFrontierDoesNot() =>
        Choose([Cut(20, 21)], heardTo: 22.999).Heard.ShouldBe(0);

    [Fact]
    public void ACutInARecordIsPassedOver() =>
        Regions(Choose([Cut(20, 21), Cut(40, 41)], 1, All, new FlagSpan(19, 22)))
            .ShouldBe([(39, 42)]);

    [Fact]
    public void ACutPartlyInARecordIsPassedOverToo() =>
        Choose([Cut(20, 21)], 1, All, new FlagSpan(20.9, 30)).Heard.ShouldBe(0);

    [Fact]
    public void ACutThatOnlyMeetsARecordIsNot() =>
        Choose([Cut(20, 21)], 1, All, new FlagSpan(21, 30)).Heard.ShouldBe(1);

    /// <summary>A flag's stretch may hold a missed swear, marked there and nowhere else.</summary>
    [Fact]
    public void ARegionStaysOutOfARecordsStretch() =>
        Regions(Choose([Cut(20, 21)], 1, All, new(10, 19.5), new(21.2, 30)))
            .ShouldBe([(19.5, 21.2)]);

    [Fact]
    public void ACutPassedOverKeepsItsNeighboursApart() =>
        Regions(
                Choose(
                    [Cut(20, 21), Cut(21.4, 21.6), Cut(22, 23)],
                    10,
                    All,
                    new FlagSpan(21.3, 21.7)
                )
            )
            .ShouldBe([(19, 21.2), (21.8, 24)]);
}

/// <summary>
/// A region may not pass the last 3 s of its clip, which is where the window's share
/// ends, so each sample's clip is planned from its region's end.
/// </summary>
public class WhenPlanningASamplesClip
{
    [Theory]
    [MemberData(nameof(WhenPlanningAClip.Durations), MemberType = typeof(WhenPlanningAClip))]
    public void EveryRegionUpToTenSecondsCanBeMarked(double duration)
    {
        var step = Math.Max(duration / 997, 0.05);
        foreach (var length in new[] { 0.3, 0.8, 4.0, 8.0 })
        {
            for (var start = 0.0; start + length <= duration; start += step)
            {
                var sample = new FlagSample(Math.Max(0.0, start - 1), start + length + 1);
                var plan = FlagClipPlan.For(duration, Math.Min(sample.To, duration));
                var end = plan.ReachesEnd ? duration : plan.End;
                var judgement = FlagJudgement.For(
                    new FlagRecord
                    {
                        SchemaVersion = 1,
                        Id = "20261225-090807-01234567",
                        RequestId = "r:1",
                        CreatedAt = DateTimeOffset.UnixEpoch,
                        Kind = "sample",
                        Position = start,
                        Sample = sample,
                        Video = new("youtube", "jNQXAC9IVRw", null, null, null, null, duration),
                        Clip = new("captured", null, plan.Start, end),
                        Configuration = new("m", true, 0, 0, 0, 0, 0, 0, 0, "v"),
                    }
                )!;

                (judgement.Region.From + plan.Start).ShouldBe(sample.From, 0.002);
                (judgement.Region.To + plan.Start).ShouldBe(Math.Min(sample.To, duration), 0.002);
            }
        }
    }
}

/// <summary>Only what is heard without a break from the start may count.</summary>
public class WhenAskingHowMuchIsHeard
{
    private static double HeardTo(params int[] windows)
    {
        var progress = WatchProgress.Start(70.0, BadWordsList.FromLines(["damn"]));
        foreach (var window in windows)
        {
            progress = progress.With(window, StubWhisperEngine.Nothing);
        }

        return new FlagHearing(null, null, progress.Snapshot, _ => null).HeardTo;
    }

    [Fact]
    public void ItIsNothingAtFirst() => HeardTo().ShouldBe(0.0);

    [Fact]
    public void ItEndsWithTheFirstRun() => HeardTo(0).ShouldBe(24.0);

    [Fact]
    public void WhatLiesPastAGapIsLeftOut() => HeardTo(0, 2).ShouldBe(24.0);

    [Fact]
    public void WithoutTheStartItIsNothing() => HeardTo(1, 2).ShouldBe(0.0);

    [Fact]
    public void ItHasNoEndOnceAllIsHeard() => HeardTo(0, 1, 2).ShouldBe(double.PositiveInfinity);
}

/// <summary>A video heard by the stub engine, saying "damn" for 0.4 s at the times given.</summary>
public abstract class FlagSampleScenario : FlagScenario
{
    private protected void Say(double duration, params double[] swears)
    {
        App.Engine.DurationSeconds = App.AudioFiles.DurationSeconds = duration;
        var plan = TranscriptionWindows.Plan(duration);
        App.Engine.Heard = window => new TranscriptionResult(
            [],
            [
                .. swears
                    .Where(at => at >= plan[window].Start && at + 0.4 <= plan[window].End)
                    .Select(at => new Word(
                        "damn",
                        at - plan[window].Start,
                        at + 0.4 - plan[window].Start
                    )),
            ]
        );
    }

    private protected void Hear()
    {
        Start();
        WaitUntil("complete");
    }

    private protected void Start() => WatchApi.StartAsync(Client).GetAwaiter().GetResult();

    private protected void WatchFrom(double position) =>
        WatchApi.PostAsync(Client, position: position).GetAwaiter().GetResult().Dispose();

    private protected void WaitUntil(string state) =>
        WatchApi.WaitForStateAsync(Client, state).GetAwaiter().GetResult();

    private protected void DropTheSession() =>
        WatchApi.DeleteAsync(Client).GetAwaiter().GetResult();

    private protected static Dictionary<string, object?> Request(int count, string id = "ask-1") =>
        new()
        {
            ["request_id"] = id,
            ["provider"] = "youtube",
            ["video_id"] = WatchApi.Video,
            ["count"] = count,
        };

    private protected HttpResponseMessage Ask(int count, string id = "ask-1") =>
        FlagApi.Send(Client, HttpMethod.Post, "/flags/samples", Request(count, id));

    private protected static string[] Ids(HttpResponseMessage response) =>
        [
            .. FlagApi
                .Read(response)
                .GetProperty("ids")
                .EnumerateArray()
                .Select(id => id.GetString()!),
        ];

    private protected static int Heard(HttpResponseMessage response) =>
        FlagApi.Read(response).GetProperty("heard").GetInt32();

    private protected static string Detail(HttpResponseMessage response) =>
        FlagApi.Read(response).GetProperty("detail").GetString()!;

    private protected string[] Records() => Directory.GetFiles(App.FlagDirectory, "2*.json");
}

public sealed class WhenSamplesAreMade : FlagSampleScenario
{
    private readonly HttpResponseMessage _response;
    private readonly string[] _ids;
    private readonly JsonElement _first;

    /// <summary>Cut at 4.85-5.65 and 6.35-7.15, which share a clip, then 14.85-15.65 and 54.85-55.65.</summary>
    public WhenSamplesAreMade()
    {
        Say(70, 5, 6.5, 15, 55);
        Hear();
        _response = Ask(3);
        _ids = Ids(_response);
        _first = FlagApi.WaitFor(Client, _ids[0]);
    }

    [Fact]
    public void AreCreated() => _response.StatusCode.ShouldBe(HttpStatusCode.Created);

    [Fact]
    public void TheAnswerIsExactlyTheContract() =>
        FlagApi
            .Read(_response)
            .ToString()
            .ShouldBe($$"""{"heard":3,"wanted":3,"ids":["{{_ids[0]}}","{{_ids[1]}}"]}""");

    [Fact]
    public void EachIsASample() => _first.GetProperty("kind").GetString().ShouldBe("sample");

    [Fact]
    public void EachIsWhereItsFirstCutStarts() =>
        _first.GetProperty("position").GetDouble().ShouldBe(4.85);

    [Fact]
    public void EachKeepsItsStretchOfTheVideo() =>
        _first.GetProperty("sample").ToString().ShouldBe("""{"from":3.85,"to":8.15}""");

    [Fact]
    public void EachIsNamedAfterTheRequestAndItsFirstCut() =>
        _first.GetProperty("request_id").GetString().ShouldBe("ask-1:4850");

    [Fact]
    public void EachIsToBeJudgedOverThatStretch() =>
        FlagApi.Pair(_first.GetProperty("judge").GetProperty("region")).ShouldBe([3.85, 8.15]);

    [Fact]
    public void EachHasTheServersCuts() =>
        _first.GetProperty("judge").GetProperty("cuts").GetArrayLength().ShouldBe(3);

    [Fact]
    public void TheyAreListedInTheVideosOrder() =>
        FlagApi
            .Get(Client, "")
            .GetProperty("flags")
            .EnumerateArray()
            .Select(flag => flag.GetProperty("id").GetString())
            .ShouldBe(_ids);

    [Fact]
    public void AskingAgainWithTheSameIdAnswersTheSame()
    {
        using var again = Ask(3);
        (again.StatusCode, Heard(again), Ids(again).SequenceEqual(_ids)).ShouldBe(
            (HttpStatusCode.Created, 3, true)
        );
    }

    [Fact]
    public void AskingAgainWithTheSameIdChangesNothing()
    {
        Ask(3).Dispose();
        Records().Length.ShouldBe(2);
    }

    /// <summary>Its clips would be passed off as the other video's.</summary>
    [Fact]
    public void TheSameIdForAnotherVideoIsRefused()
    {
        var other = Request(3);
        other["video_id"] = "abcdefghijk";
        using var response = FlagApi.Send(Client, HttpMethod.Post, "/flags/samples", other);
        (response.StatusCode, Detail(response)).ShouldBe(
            (HttpStatusCode.Conflict, "This request_id was used for another video.")
        );
    }

    /// <summary>The answer may have been lost on the way, and the session with it.</summary>
    [Fact]
    public void AskingAgainNeedsNoSession()
    {
        DropTheSession();
        Directory.Delete(App.TranscriptDirectory, recursive: true);
        using var again = Ask(3);
        Ids(again).ShouldBe(_ids);
    }

    [Fact]
    public void AskingForMoreGoesOnFromThere()
    {
        using var more = Ask(1, "ask-2");
        FlagApi
            .Get(Client, Ids(more).ShouldHaveSingleItem())
            .GetProperty("position")
            .GetDouble()
            .ShouldBe(54.85);
    }

    [Fact]
    public void OnceAllAreTakenThereIsNothingToMake()
    {
        Ask(10, "ask-2").Dispose();
        using var none = Ask(10, "ask-3");
        (none.StatusCode, Heard(none), Ids(none).Length).ShouldBe((HttpStatusCode.Created, 0, 0));
    }

    [Fact]
    public void DeletedASwearCanBeTakenAgain()
    {
        FlagApi.Send(Client, HttpMethod.Delete, $"/flags/{_ids[0]}");
        using var more = Ask(2, "ask-2");
        FlagApi
            .Get(Client, Ids(more).ShouldHaveSingleItem())
            .GetProperty("position")
            .GetDouble()
            .ShouldBe(4.85);
    }

    [Fact]
    public void ReviewedOneIsGroundTruthLikeAnyOther()
    {
        FlagApi
            .PutReview(
                Client,
                _ids[0],
                FlagApi.Review(
                    [FlagApi.Swear(5, 5.4)],
                    [
                        new
                        {
                            start = 4.85,
                            end = 5.65,
                            verdict = "timing",
                        },
                        new
                        {
                            start = 6.35,
                            end = 7.15,
                            verdict = "good",
                        },
                    ],
                    3.85,
                    8.15
                )
            )
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        Fixtures()[0].GetProperty("file").GetString().ShouldBe(_ids[0] + ".flac");
    }
}

public sealed class WhenTheVideoIsStillBeingHeard : FlagSampleScenario
{
    private readonly Gate _second;

    /// <summary>The first window is final to 24 s, so the cut at 22.35-23.15 may yet have a neighbour.</summary>
    public WhenTheVideoIsStillBeingHeard()
    {
        Say(70, 5, 22.5, 55);
        _second = App.Engine.Hold(1);
        Start();
        _second.WaitUntilEntered();
    }

    [Fact]
    public void TooFewIsNotAnAnswerYet()
    {
        using var response = Ask(2);
        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
    }

    [Fact]
    public void ItSaysHowManyThereAre()
    {
        using var response = Ask(2);
        FlagApi.Read(response).ToString().ShouldBe("""{"heard":1,"wanted":2,"ids":[]}""");
    }

    [Fact]
    public void NothingIsSavedMeanwhile()
    {
        Ask(2).Dispose();
        Records().ShouldBeEmpty();
    }

    [Fact]
    public void EnoughIsAnswerEnough()
    {
        using var response = Ask(1);
        (response.StatusCode, Ids(response).Length).ShouldBe((HttpStatusCode.Created, 1));
    }

    [Fact]
    public void AskingDoesNotKeepTheSessionGoingOrMoveIt()
    {
        WatchFrom(12.5);
        var session = Session();
        var before = (session.LastHeartbeatAt, session.PlayheadSeconds);
        before.PlayheadSeconds.ShouldBe(12.5);
        Ask(2).Dispose();
        (session.LastHeartbeatAt, session.PlayheadSeconds).ShouldBe(before);
    }

    /// <summary>By reflection: no snapshot tells either, and the page has no use for them.</summary>
    private WatchSession Session()
    {
        var sessions = typeof(WatchSessionManager)
            .GetField("_sessions", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(App.Services.GetRequiredService<WatchSessionManager>());
        return ((IDictionary)sessions!).Values.Cast<WatchSession>().ShouldHaveSingleItem();
    }

    /// <summary>All of it is heard, so three is what there is.</summary>
    [Fact]
    public void AtTheEndItSettlesForFewer()
    {
        _second.Release();
        WaitUntil("complete");
        using var response = Ask(10);
        (response.StatusCode, Heard(response)).ShouldBe((HttpStatusCode.Created, 3));
    }
}

public sealed class WhenThereIsNothingToSampleFrom : FlagSampleScenario
{
    [Fact]
    public void WithoutASessionItSaysToStartOne()
    {
        using var response = Ask(1);
        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        Detail(response).ShouldContain("Start it first");
    }

    [Fact]
    public void ItStartsNothingItself()
    {
        Ask(1).Dispose();
        App.WebAudio.Fetches.ShouldBe(0);
    }

    [Fact]
    public void AFailedSessionsReasonIsPassedOn()
    {
        VideoRef.TryCreate("youtube", WatchApi.Video, out var video);
        App.WebAudio.Failure = StubWebAudioSource.Failing(
            video!,
            WebAudioFailure.Unavailable,
            "Sign in to confirm you're not a bot."
        );
        Start();
        WaitUntil("failed");
        using var response = Ask(1);
        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        Detail(response).ShouldBe("Sign in to confirm you're not a bot.");
    }

    [Fact]
    public void ASavedTranscriptWillDo()
    {
        Say(70, 5);
        Hear();
        DropTheSession();
        using var response = Ask(1);
        FlagApi
            .Get(Client, Ids(response).ShouldHaveSingleItem())
            .GetProperty("analysis")
            .GetProperty("source")
            .GetString()
            .ShouldBe("transcript");
    }
}

/// <summary>No swear is in two fixtures, whoever saved the first.</summary>
public sealed class WhenASwearIsAlreadyFlagged : FlagSampleScenario
{
    /// <summary>Cut at 4.85-5.65, 14.85-15.65 and 24.85-25.65; the flag speaks for 9.5-16.5 s.</summary>
    public WhenASwearIsAlreadyFlagged()
    {
        Say(70, 5, 15, 25);
        Hear();
    }

    private double[] Positions(int count)
    {
        using var response = Ask(count);
        return
        [
            .. Ids(response)
                .Select(id => FlagApi.Get(Client, id).GetProperty("position").GetDouble()),
        ];
    }

    [Fact]
    public void ItIsPassedOver()
    {
        FlagApi.CreateCaptured(Client, FlagApi.Request(14.5));
        Positions(2).ShouldBe([4.85, 24.85]);
    }

    [Fact]
    public void ItIsPassedOverBeforeTheFlagHasItsAudio()
    {
        App.AudioFiles.Hold = new Gate();
        FlagApi.Create(Client, FlagApi.Request(14.5));
        Positions(2).ShouldBe([4.85, 24.85]);
    }

    /// <summary>What was reviewed counts, not what was first offered.</summary>
    [Fact]
    public void AReviewThatLeftItOutLeavesItToBeTaken()
    {
        var id = FlagApi.CreateCaptured(Client, FlagApi.Request(14.5));
        FlagApi
            .PutReview(Client, id, FlagApi.Review(from: 10, to: 14))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        Positions(2).ShouldBe([4.85, 14.85]);
    }
}

/// <summary>
/// 200 s of video: the shares end at 25, 47, 69 s and so on. Planned from the cut's start,
/// the clip of the one at 68.75-69.55 s would end its judging at 69.
/// </summary>
public sealed class WhenACutLiesAcrossTheEndOfAWindowsShare : FlagSampleScenario
{
    private readonly JsonElement _across;
    private readonly JsonElement _last;

    public WhenACutLiesAcrossTheEndOfAWindowsShare()
    {
        Say(200, 68.9, 199.5);
        Hear();
        var ids = Ids(Ask(2));
        _across = FlagApi.WaitFor(Client, ids[0]);
        _last = FlagApi.WaitFor(Client, ids[1]);
    }

    private static void ShouldBeMarkable(JsonElement flag, double length)
    {
        var region = FlagApi.Pair(flag.GetProperty("judge").GetProperty("region"));
        (region[1] - region[0]).ShouldBe(length, 0.0015);
    }

    [Fact]
    public void ItsClipIsTheNextOne() =>
        _across.GetProperty("clip").GetProperty("start").GetDouble().ShouldBe(44.0);

    [Fact]
    public void AllOfItCanBeMarked() => ShouldBeMarkable(_across, 2.8);

    [Fact]
    public void AReviewOfAllOfItIsTaken()
    {
        var judge = _across.GetProperty("judge");
        var region = FlagApi.Pair(judge.GetProperty("region"));
        var cut = judge.GetProperty("cuts")[0];
        FlagApi
            .PutReview(
                Client,
                _across.GetProperty("id").GetString()!,
                FlagApi.Review(
                    [FlagApi.Swear(24.9, 25.3)],
                    [
                        new
                        {
                            start = cut.GetProperty("start").GetDouble(),
                            end = cut.GetProperty("end").GetDouble(),
                            verdict = "good",
                        },
                    ],
                    region[0],
                    region[1]
                )
            )
            .StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public void OneAtTheEndOfTheAudioIsMarkableToTheEnd() =>
        FlagApi
            .Pair(_last.GetProperty("judge").GetProperty("region"))[1]
            .ShouldBe(_last.GetProperty("judge").GetProperty("duration").GetDouble());
}

public sealed class WhenASampleRequestIsWrong : FlagSampleScenario
{
    [Theory]
    [InlineData("request_id", null)]
    [InlineData("request_id", "ask:1")]
    [InlineData("provider", "vimeo")]
    [InlineData("video_id", "short")]
    [InlineData("count", null)]
    [InlineData("count", 0)]
    [InlineData("count", 51)]
    [InlineData("count", 1.5)]
    [InlineData("count", "10")]
    [InlineData("kind", "missed")]
    public void ItIsRefused(string field, object? value)
    {
        var request = Request(1);
        request[field] = value;
        FlagApi
            .Send(Client, HttpMethod.Post, "/flags/samples", request)
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public void ItMustBeJson() =>
        FlagApi
            .Send(Client, HttpMethod.Post, "/flags/samples", Request(1), "text/plain")
            .StatusCode.ShouldBe(HttpStatusCode.UnsupportedMediaType);
}

public sealed class WhenSamplesAreStored : FlagStoreScenario
{
    private static Func<string, FlagRecord> Sample(double at, string request = "ask") =>
        id =>
            Make(id, $"{request}:{at}") with
            {
                Kind = "sample",
                Position = at,
                Sample = new(at - 1, at + 2),
            };

    private IReadOnlyList<FlagRecord> Save(params double[] positions) =>
        Store.CreateSamples("ask", Now, _ => [.. positions.Select(at => Sample(at))]).Flags;

    [Fact]
    public void TheyReadBackTheSameAfterARestart()
    {
        var saved = Save(30)[0];
        JsonSerializer.Serialize(Open().Find(saved.Id)).ShouldBe(JsonSerializer.Serialize(saved));
    }

    [Fact]
    public void TheyStayInTheVideosOrderAfterARestart()
    {
        Save(50, 10, 40, 20, 30);
        Open().List().Select(flag => flag.Position).ShouldBe([10, 20, 30, 40, 50]);
    }

    [Fact]
    public void ALaterFlagComesBeforeThem()
    {
        Save(10, 20);
        var later = Add("later", Now.AddMinutes(1));
        Store.List()[0].Id.ShouldBe(later.Id);
    }

    [Fact]
    public void AnotherRequestWhoseNameBeginsTheSameIsAnother()
    {
        Save(10);
        Store.SamplesOf("as").ShouldBeEmpty();
    }

    /// <summary>A part of them, kept, would be taken for the whole answer from then on.</summary>
    [Fact]
    public void AllAreSavedOrNone()
    {
        Should.Throw<IOException>(() =>
            Store.CreateSamples("ask", Now, _ => [Sample(10), _ => throw new IOException("full")])
        );
        (Store.List().Count, Directory.GetFiles(Folder, "2*.json").Length).ShouldBe((0, 0));
    }

    [Fact]
    public void AskedForManyTimesAtOnceTheyAreMadeOnce()
    {
        Parallel.For(0, 16, _ => Save(10, 20));
        Store.List().Count.ShouldBe(2);
    }

    [Fact]
    public void OneWithoutItsStretchIsNotRead()
    {
        var id = Save(10)[0].Id;
        var path = InFolder(id + ".json");
        var record = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        record.Remove("sample").ShouldBeTrue();
        File.WriteAllText(path, record.ToJsonString());
        Open().List().ShouldBeEmpty();
    }
}

/// <summary>As the build before samples wrote it, member for member.</summary>
public sealed class WhenAFlagWasSavedBeforeThereWereSamples : FlagStoreScenario
{
    private const string Id = "20261225-115713-85cc3011";

    private const string Record = """
        {
          "schema_version": 1, "id": "20261225-115713-85cc3011", "request_id": "4f0c",
          "created_at": "2026-12-25T11:57:13.0704107+00:00", "kind": "bad_cut", "position": 50.5, "note": "",
          "video": {"provider": "youtube", "video_id": "jNQXAC9IVRw", "watch_url": null, "clip_url": null,
                    "title": null, "channel": null, "duration": 90.822},
          "clip": {"status": "captured", "error": null, "start": 22, "end": 72, "codec": "opus", "format_id": "251"},
          "player_cuts": {"session": "s", "revision": 4, "cuts": [{"start": 49.4, "end": 50.4, "phrase": "damn"}]},
          "analysis": null,
          "configuration": {"model": "m", "priority_pass": true, "priority_padding_pre": 0.25,
                            "priority_padding_post": 0.5, "priority_minimum_cut_seconds": 0.64,
                            "priority_sub_window_seconds": 5, "priority_sub_window_step_seconds": 2.5,
                            "padding_pre": 0.15, "padding_post": 0.25, "service_version": "1.0.0"},
          "player": null, "review": null
        }
        """;

    private readonly FlagRecord? _flag;

    public WhenAFlagWasSavedBeforeThereWereSamples()
    {
        File.WriteAllText(InFolder(Id + ".json"), Record);
        _flag = Open().Find(Id);
    }

    [Fact]
    public void ItIsRead() => _flag.ShouldNotBeNull();

    [Fact]
    public void ItIsNoSample() => _flag!.Sample.ShouldBeNull();

    [Fact]
    public void ItsStretchIsWhatItWas() =>
        FlagJudgement.For(_flag!)!.Region.ShouldBe(new FlagSpan(23.5, 30.5));

    /// <summary>An older build can still read it, too.</summary>
    [Fact]
    public void ItIsWrittenAsItWas()
    {
        var store = Open();
        store.Update(Id, flag => flag with { Note = "x" });
        File.ReadAllText(InFolder(Id + ".json")).ShouldNotContain("sample");
    }
}
