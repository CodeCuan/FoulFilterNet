using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using FoulFilterNet.Sources;
using FoulFilterNet.Web.Flags;
using Microsoft.Extensions.Time.Testing;

namespace FoulFilterNet.Web.Tests;

/// <summary>Saved first, captured second: the answer never waits for the audio.</summary>
public sealed class WhenAFlagIsPosted : FlagScenario
{
    private readonly HttpResponseMessage _response;
    private readonly JsonElement _flag;
    private readonly string _id;
    private readonly bool _wasOnDisk;

    public WhenAFlagIsPosted()
    {
        App.AudioFiles.Hold = new Gate();
        var request = FlagApi.Request(cuts: new[] { FlagApi.Cut(98, 99), FlagApi.Cut(500, 501) });
        request["session"] = "abc";
        request["revision"] = 7;
        request["player"] = new
        {
            method = "silence",
            offset_ms = -40,
            playback_rate = 1.5,
            mode = "filter",
            gate_action = "none",
            gate_reason = "covered",
            status = "filtering",
            extension_version = "1.2.3",
        };
        _response = FlagApi.Send(Client, HttpMethod.Post, "/flags", request);
        _flag = FlagApi.Read(_response);
        _id = _flag.GetProperty("id").GetString()!;
        _wasOnDisk = File.Exists(Path.Combine(App.FlagDirectory, _id + ".json"));
    }

    [Fact]
    public void IsCreated() => _response.StatusCode.ShouldBe(HttpStatusCode.Created);

    [Fact]
    public void SaysWhereItIs() =>
        _response.Headers.Location!.OriginalString.ShouldBe($"/flags/{_id}");

    [Fact]
    public void IsOnDiskBeforeTheAnswer() => _wasOnDisk.ShouldBeTrue();

    [Fact]
    public void HasAValidId() => FlagId.IsValid(_id).ShouldBeTrue();

    /// <summary>F03 and F04 are built against exactly these names.</summary>
    [Fact]
    public void HasExactlyTheContractsFields() =>
        WatchApi
            .PropertyNames(_flag)
            .ShouldBe([
                "schema_version",
                "id",
                "request_id",
                "created_at",
                "kind",
                "position",
                "note",
                "video",
                "clip",
                "player_cuts",
                "analysis",
                "configuration",
                "player",
                "review",
                "judge",
                "variants",
            ]);

    [Fact]
    public void WaitsForItsAudio() =>
        _flag.GetProperty("clip").GetProperty("status").GetString().ShouldBe("pending");

    [Fact]
    public void HasNothingToJudgeYet() =>
        _flag.GetProperty("judge").ValueKind.ShouldBe(JsonValueKind.Null);

    [Fact]
    public void LinksToTheVideo() =>
        _flag
            .GetProperty("video")
            .GetProperty("watch_url")
            .GetString()
            .ShouldBe("https://www.youtube.com/watch?v=" + WatchApi.Video);

    [Fact]
    public void KeepsThePlayersSessionAndRevision() =>
        (
            _flag.GetProperty("player_cuts").GetProperty("session").GetString(),
            _flag.GetProperty("player_cuts").GetProperty("revision").GetInt64()
        ).ShouldBe(("abc", 7));

    [Fact]
    public void KeepsOnlyTheCutsNearTheFlag() =>
        _flag.GetProperty("player_cuts").GetProperty("cuts").GetArrayLength().ShouldBe(1);

    [Fact]
    public void KeepsWhatThePlayerWasDoing() =>
        _flag.GetProperty("player").GetProperty("offset_ms").GetDouble().ShouldBe(-40.0);

    [Fact]
    public void RecordsTheModel() =>
        _flag
            .GetProperty("configuration")
            .GetProperty("model")
            .GetString()
            .ShouldNotBeNullOrWhiteSpace();

    /// <summary>Doorman must not stop the container with audio still to fetch.</summary>
    [Fact]
    public void TheServiceIsBusy() => Busy().ShouldBeTrue();

    [Fact]
    public void TheServiceIsIdleOnceItIsCaptured()
    {
        App.AudioFiles.Hold!.Release();
        FlagApi.WaitFor(Client, _id);
        Busy().ShouldBeFalse();
    }

    [Fact]
    public void AskingForItsAudioAgainChangesNothing() =>
        FlagApi
            .Send(Client, HttpMethod.Post, $"/flags/{_id}/capture")
            .StatusCode.ShouldBe(HttpStatusCode.Accepted);

    [Fact]
    public void HasNoClipToPlay() =>
        FlagApi
            .Send(Client, HttpMethod.Get, $"/flags/{_id}/clip")
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);

    [Fact]
    public void CannotBeMarkedYet() =>
        FlagApi
            .PutReview(Client, _id, FlagApi.Review())
            .StatusCode.ShouldBe(HttpStatusCode.Conflict);

    [Fact]
    public void CanBeCalledSilentWithoutACutWithoutItsAudio() =>
        FlagApi
            .PutReview(Client, _id, new { outcome = "silent_no_cut" })
            .StatusCode.ShouldBe(HttpStatusCode.OK);

    /// <summary>Retry sends the same click again; a save that did arrive must not become two.</summary>
    [Fact]
    public void TheSameRequestAgainIsTheSameFlag()
    {
        using var again = FlagApi.Send(Client, HttpMethod.Post, "/flags", FlagApi.Request());
        (again.StatusCode, FlagApi.Read(again).GetProperty("id").GetString()).ShouldBe(
            (HttpStatusCode.OK, _id)
        );
    }

    /// <summary>The capture ends after the flag is gone, and must not bring it back.</summary>
    [Fact]
    public void DeletedMidCaptureItStaysDeleted()
    {
        App.AudioFiles.Hold!.WaitUntilEntered();
        FlagApi
            .Send(Client, HttpMethod.Delete, $"/flags/{_id}")
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);

        // A second flag is captured only once the first capture is over.
        App.AudioFiles.Hold.Release();
        FlagApi.CreateCaptured(Client, FlagApi.Request(requestId: "click-2"));
        Directory.GetFiles(App.FlagDirectory, _id + "*").ShouldBeEmpty();
    }
}

public sealed class WhenAFlagIsCaptured : FlagScenario
{
    private readonly JsonElement _flag;
    private readonly string _id;

    public WhenAFlagIsCaptured()
    {
        _id = FlagApi.Create(Client, FlagApi.Request(cuts: new[] { FlagApi.Cut(98, 99) }));
        _flag = FlagApi.WaitFor(Client, _id);
    }

    private JsonElement Judge => _flag.GetProperty("judge");

    [Fact]
    public void TheClipIsTheTwoWindowsAroundIt() => App.AudioFiles.Cuts.ShouldBe([(66.0, 116.0)]);

    [Fact]
    public void TheRecordSaysWhereTheClipIs() =>
        (
            _flag.GetProperty("clip").GetProperty("start").GetDouble(),
            _flag.GetProperty("clip").GetProperty("end").GetDouble()
        ).ShouldBe((66.0, 116.0));

    [Fact]
    public void TheRecordSaysWhatTheAudioWas() =>
        (
            _flag.GetProperty("clip").GetProperty("codec").GetString(),
            _flag.GetProperty("clip").GetProperty("format_id").GetString()
        ).ShouldBe(("opus", "251"));

    [Fact]
    public void TheRecordHasTheVideosLength() =>
        _flag.GetProperty("video").GetProperty("duration").GetDouble().ShouldBe(200.0);

    [Fact]
    public void LinksToTheClipsStart() =>
        _flag.GetProperty("video").GetProperty("clip_url").GetString()!.ShouldEndWith("&t=66s");

    [Fact]
    public void ThePageGetsExactlyTheContractsFields() =>
        WatchApi
            .PropertyNames(Judge)
            .ShouldBe(["duration", "position", "cuts", "region", "limits", "words", "coverage"]);

    [Fact]
    public void ThePageGetsTheCutsOnTheClipsClock() =>
        Judge
            .GetProperty("cuts")[0]
            .ToString()
            .ShouldBe(
                """{"start":32,"end":33,"phrase":"damn","phrases":["damn"],"source":"player"}"""
            );

    [Fact]
    public void ThePageGetsTheDefaultRegion() =>
        FlagApi.Pair(Judge.GetProperty("region")).ShouldBe([29.0, 36.0]);

    [Fact]
    public void ThePageGetsTheRegionsLimits() =>
        FlagApi.Pair(Judge.GetProperty("limits")).ShouldBe([3.0, 47.0]);

    [Fact]
    public void AskingForItsAudioAgainIsRefused() =>
        FlagApi
            .Send(Client, HttpMethod.Post, $"/flags/{_id}/capture")
            .StatusCode.ShouldBe(HttpStatusCode.Conflict);

    [Fact]
    public void TheClipIsFlac() =>
        FlagApi
            .Send(Client, HttpMethod.Get, $"/flags/{_id}/clip")
            .Content.Headers.ContentType!.MediaType.ShouldBe("audio/flac");

    [Fact]
    public async Task TheClipCanBeReadInRanges()
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            new Uri($"/flags/{_id}/clip", UriKind.Relative)
        );
        request.Headers.Range = new RangeHeaderValue(0, 0);
        using var response = await Client.SendAsync(request, FlagApi.Token);
        response.StatusCode.ShouldBe(HttpStatusCode.PartialContent);
    }

    [Fact]
    public void ANoteIsKept()
    {
        FlagApi.Send(Client, HttpMethod.Patch, $"/flags/{_id}", new { note = "too long" });
        FlagApi.Get(Client, _id).GetProperty("note").GetString().ShouldBe("too long");
    }

    [Fact]
    public void ItIsInTheList() =>
        WatchApi
            .PropertyNames(FlagApi.Get(Client, "").GetProperty("flags")[0])
            .ShouldBe([
                "id",
                "created_at",
                "kind",
                "position",
                "note",
                "category",
                "provider",
                "video_id",
                "title",
                "channel",
                "clip_status",
                "clip_error",
                "reviewed",
                "outcome",
                "reviewed_at",
            ]);

    [Fact]
    public void DeletingItLeavesNeitherRecordNorClip()
    {
        FlagApi.Send(Client, HttpMethod.Delete, $"/flags/{_id}");
        Directory.GetFiles(App.FlagDirectory, _id + "*").ShouldBeEmpty();
    }

    [Fact]
    public void DeletedItIsNotFound()
    {
        FlagApi.Send(Client, HttpMethod.Delete, $"/flags/{_id}");
        FlagApi
            .Send(Client, HttpMethod.Get, $"/flags/{_id}")
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    /// <summary>Several flags in one viewing cost one download.</summary>
    [Fact]
    public void AnotherFlagOnTheVideoFetchesNothing()
    {
        FlagApi.CreateCaptured(Client, FlagApi.Request(20, "click-2"));
        App.WebAudio.Fetches.ShouldBe(1);
    }

    [Fact]
    public void AFlagAtTheEndRunsToTheEndOfTheAudio()
    {
        FlagApi.CreateCaptured(Client, FlagApi.Request(199, "click-2"));
        App.AudioFiles.Cuts[^1].End.ShouldBeNull();
    }

    [Fact]
    public void AFlagPastTheEndFails()
    {
        var id = FlagApi.Create(Client, FlagApi.Request(300, "click-2"));
        FlagApi
            .WaitFor(Client, id, "failed")
            .GetProperty("clip")
            .GetProperty("error")
            .GetString()!
            .ShouldContain("the audio ends at 200.0 s");
    }
}

public sealed class WhenAFlagsAudioCannotBeFetched : FlagScenario
{
    private readonly string _id;
    private readonly JsonElement _failed;

    public WhenAFlagsAudioCannotBeFetched()
    {
        VideoRef.TryCreate("youtube", WatchApi.Video, out var video);
        App.WebAudio.Failure = StubWebAudioSource.Failing(
            video!,
            WebAudioFailure.Unavailable,
            "This video is private."
        );
        _id = FlagApi.Create(Client);
        _failed = FlagApi.WaitFor(Client, _id, "failed");
    }

    [Fact]
    public void TheFlagSaysWhy() =>
        _failed
            .GetProperty("clip")
            .GetProperty("error")
            .GetString()
            .ShouldBe("This video is private.");

    [Fact]
    public void TheServiceIsNotBusy() => Busy().ShouldBeFalse();

    [Fact]
    public void ItCanBeTriedAgain()
    {
        App.WebAudio.Failure = null;
        using var again = FlagApi.Send(Client, HttpMethod.Post, $"/flags/{_id}/capture");
        again.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        FlagApi
            .WaitFor(Client, _id)
            .GetProperty("clip")
            .GetProperty("error")
            .ValueKind.ShouldBe(JsonValueKind.Null);
    }
}

public sealed class WhenAClipCannotBeCut : FlagScenario
{
    private readonly string _id;

    public WhenAClipCannotBeCut()
    {
        App.AudioFiles.CutFailure = new InvalidOperationException(@"secret C:\path");
        _id = FlagApi.Create(Client);
        FlagApi.WaitFor(Client, _id, "failed");
    }

    [Fact]
    public void TheReasonLeaksNoInternals() =>
        FlagApi
            .Get(Client, _id)
            .GetProperty("clip")
            .GetProperty("error")
            .GetString()!
            .ShouldNotContain("secret");

    /// <summary>The audio itself may be what is broken.</summary>
    [Fact]
    public void TryingAgainFetchesAgain()
    {
        App.AudioFiles.CutFailure = null;
        FlagApi.Send(Client, HttpMethod.Post, $"/flags/{_id}/capture");
        FlagApi.WaitFor(Client, _id);
        App.WebAudio.Fetches.ShouldBe(2);
    }
}

/// <summary>What the server had heard, from the session and from the saved Transcript.</summary>
public sealed class WhenTheVideoIsBeingWatched : FlagScenario
{
    private readonly Gate _second;

    public WhenTheVideoIsBeingWatched()
    {
        // Three windows, at 0, 22 and 42 s, each hearing "damn" 5 s in; the second waits.
        App.Engine.DurationSeconds = 70.0;
        App.AudioFiles.DurationSeconds = 70.0;
        _second = App.Engine.Hold(1);
        App.AudioFiles.Hold = new Gate();
        WatchApi.StartAsync(Client).GetAwaiter().GetResult();
        _second.WaitUntilEntered();
    }

    private void FinishWatching() =>
        WatchApi.WaitForStateAsync(Client, "complete").GetAwaiter().GetResult();

    private void DropTheSession() => WatchApi.DeleteAsync(Client).GetAwaiter().GetResult();

    private static int Hits(JsonElement flag) =>
        flag.GetProperty("analysis").GetProperty("hits").GetArrayLength();

    [Fact]
    public void TheFlagKeepsWhatWasHeardSoFar()
    {
        var id = FlagApi.Create(Client, FlagApi.Request(6));
        Hits(FlagApi.Get(Client, id)).ShouldBe(1);
    }

    [Fact]
    public void TheKeptDownloadIsUsedWhileTheSessionIsUnfinished()
    {
        App.AudioFiles.Hold!.Release();
        FlagApi.CreateCaptured(Client, FlagApi.Request(6));
        App.WebAudio.Fetches.ShouldBe(1);
    }

    [Fact]
    public void TheCaptureFillsInWhatWasHeardSince()
    {
        var id = FlagApi.Create(Client, FlagApi.Request(6));
        _second.Release();
        FinishWatching();
        App.AudioFiles.Hold!.Release();
        Hits(FlagApi.WaitFor(Client, id)).ShouldBe(3);
    }

    [Fact]
    public void WithoutTheSessionTheSavedTranscriptFillsItIn()
    {
        _second.Release();
        FinishWatching();
        DropTheSession();
        App.AudioFiles.Hold!.Release();
        var flag = FlagApi.WaitFor(Client, FlagApi.Create(Client, FlagApi.Request(6)));
        flag.GetProperty("analysis").GetProperty("source").GetString().ShouldBe("transcript");
    }

    /// <summary>A Transcript records no length, so its own Coverage stops at its last word.</summary>
    [Fact]
    public void ASavedTranscriptCoversTheWholeClip()
    {
        _second.Release();
        FinishWatching();
        DropTheSession();
        App.AudioFiles.Hold!.Release();
        var flag = FlagApi.WaitFor(Client, FlagApi.Create(Client, FlagApi.Request(69)));
        FlagApi
            .Pair(flag.GetProperty("judge").GetProperty("coverage")[0])
            .ShouldBe([0.0, flag.GetProperty("judge").GetProperty("duration").GetDouble()]);
    }

    /// <summary>Only a finished, freshly heard session has measured the video's length.</summary>
    [Fact]
    public void AFlagPastTheMeasuredEndIsRefused()
    {
        _second.Release();
        FinishWatching();
        FlagApi
            .Send(Client, HttpMethod.Post, "/flags", FlagApi.Request(90))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }
}

/// <summary>Everything that arrives is untrusted, and each refusal says what is wrong.</summary>
public sealed class WhenAFlagRequestIsWrong : FlagScenario
{
    private void ShouldRefuse(HttpResponseMessage response, int status = 400)
    {
        ((int)response.StatusCode).ShouldBe(status);
        FlagApi.Read(response).GetProperty("detail").GetString().ShouldNotBeNullOrWhiteSpace();
        Directory.GetFiles(App.FlagDirectory, "2*").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("7")]
    [InlineData("{")]
    [InlineData("{\"position\":\"soon\"}")]
    [InlineData("{\"title\":\"\\ud800\"}")]
    [InlineData("{\"nonsense\":1}")]
    [InlineData("{\"player\":{\"nonsense\":1}}")]
    [InlineData("{\"cuts\":{}}")]
    public void ABodyThatIsNotTheContractIsRefused(string body) =>
        ShouldRefuse(FlagApi.Send(Client, HttpMethod.Post, "/flags", body));

    [Theory]
    [InlineData("request_id", null)]
    [InlineData("request_id", "")]
    [InlineData("request_id", "../x")]
    [InlineData("provider", "vimeo")]
    [InlineData("provider", "file")]
    [InlineData("video_id", "short")]
    [InlineData("position", null)]
    [InlineData("position", -1.0)]
    [InlineData("position", 1e12)]
    [InlineData("kind", "loud")]
    [InlineData("kind", "sample")]
    [InlineData("kind", null)]
    [InlineData("revision", -1)]
    public void AFieldThatIsWrongIsRefused(string field, object? value)
    {
        var request = FlagApi.Request();
        request[field] = value;
        ShouldRefuse(FlagApi.Send(Client, HttpMethod.Post, "/flags", request));
    }

    /// <summary>1e400 is valid JSON and reads as infinity.</summary>
    [Theory]
    [InlineData("\"position\":100", "\"position\":1e400")]
    [InlineData("\"cuts\":null", "\"cuts\":[null]")]
    [InlineData("\"cuts\":null", "\"cuts\":[{\"start\":5,\"end\":5}]")]
    [InlineData("\"cuts\":null", "\"cuts\":[{\"start\":1,\"end\":1e400}]")]
    [InlineData("\"cuts\":null", "\"cuts\":[{\"start\":-1,\"end\":2}]")]
    [InlineData("\"cuts\":null", "\"player\":{\"offset_ms\":1e400}")]
    public void NumbersThatMakeNoSenseAreRefused(string from, string to)
    {
        var body = JsonSerializer.Serialize(FlagApi.Request());
        body.ShouldContain(from);
        ShouldRefuse(
            FlagApi.Send(
                Client,
                HttpMethod.Post,
                "/flags",
                body.Replace(from, to, StringComparison.Ordinal)
            )
        );
    }

    [Fact]
    public void ABodyOverTheCapIsRefused() =>
        ShouldRefuse(
            FlagApi.Send(
                Client,
                HttpMethod.Post,
                "/flags",
                "{\"title\":\"" + new string('x', 65 * 1024) + "\"}"
            ),
            413
        );

    [Fact]
    public void ALongTitleIsCutShortRatherThanLosingTheFlag()
    {
        var request = FlagApi.Request();
        request["title"] = new string('x', 5000);
        var id = FlagApi.Create(Client, request);
        FlagApi
            .Get(Client, id)
            .GetProperty("video")
            .GetProperty("title")
            .GetString()!
            .Length.ShouldBe(300);
    }

    /// <summary>A form or a plain-text post is all another page could send without asking.</summary>
    [Theory]
    [InlineData("POST", "/flags")]
    [InlineData("PATCH", "/flags/20261225-000000-00000001")]
    [InlineData("PUT", "/flags/20261225-000000-00000001/review")]
    [InlineData("POST", "/flags/20261225-000000-00000001/capture")]
    [InlineData("DELETE", "/flags/20261225-000000-00000001")]
    public void EveryWriteDemandsJson(string method, string path)
    {
        ShouldRefuse(FlagApi.Send(Client, new HttpMethod(method), path, "{}", "text/plain"), 415);
        ShouldRefuse(FlagApi.Send(Client, new HttpMethod(method), path, null, null), 415);
    }

    [Theory]
    [InlineData("GET", "")]
    [InlineData("GET", "/clip")]
    [InlineData("DELETE", "")]
    [InlineData("POST", "/capture")]
    public void AnIdThatIsNotOneIsNotFound(string method, string suffix)
    {
        foreach (var id in new[] { "manifest", "..%2Fbad_words", "20261225-000000-00000001" })
        {
            ShouldRefuse(FlagApi.Send(Client, new HttpMethod(method), $"/flags/{id}{suffix}"), 404);
        }
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"note\":null}")]
    [InlineData("{\"note\":5}")]
    [InlineData("{\"category\":null}")]
    [InlineData("{\"category\":\"loud\"}")]
    public void ANoteThatIsNotTextIsRefused(string body) =>
        ShouldRefuse(
            FlagApi.Send(Client, HttpMethod.Patch, "/flags/20261225-000000-00000001", body)
        );

    [Fact]
    public void ANoteOverTheCapIsRefused() =>
        ShouldRefuse(
            FlagApi.Send(
                Client,
                HttpMethod.Patch,
                "/flags/20261225-000000-00000001",
                new { note = new string('x', 2001) }
            )
        );
}

/// <summary>One flag at 100 s with a cut each side of it: 32-33 and 39-40 s of its clip.</summary>
public abstract class FlagReviewScenario : FlagScenario
{
    private protected static readonly object[] BothCuts =
    [
        Judged(32, 33, "timing"),
        Judged(39, 40, "not_a_swear"),
    ];

    private protected FlagReviewScenario() =>
        Id = FlagApi.CreateCaptured(
            Client,
            FlagApi.Request(cuts: new[] { FlagApi.Cut(98, 99), FlagApi.Cut(105, 106) })
        );

    private protected string Id { get; }

    private protected static object Judged(double start, double end, string verdict) =>
        new
        {
            start,
            end,
            verdict,
        };

    private protected HttpResponseMessage Put(object review) =>
        FlagApi.PutReview(Client, Id, review);
}

public sealed class WhenAFlagIsReviewed : FlagReviewScenario
{
    private readonly HttpResponseMessage _response;
    private readonly JsonElement _review;

    public WhenAFlagIsReviewed()
    {
        _response = Put(
            FlagApi.Review(
                [FlagApi.Swear(32.6, 32.9, "heck"), FlagApi.Swear(32.2, 32.5, "Damn!")],
                BothCuts,
                to: 41
            )
        );
        _review = FlagApi.Read(_response).GetProperty("review");
    }

    [Fact]
    public void IsSaved() => _response.StatusCode.ShouldBe(HttpStatusCode.OK);

    [Fact]
    public void KeepsTheRegion() =>
        FlagApi.Pair(_review.GetProperty("region")).ShouldBe([19.0, 41.0]);

    [Fact]
    public void KeepsEachVerdictWithItsPhrase() =>
        _review
            .GetProperty("cuts")[0]
            .ToString()
            .ShouldBe("""{"start":32,"end":33,"phrase":"damn","verdict":"timing"}""");

    [Fact]
    public void SaysWhichListEntryAWordIs() =>
        _review
            .GetProperty("swears")[0]
            .ToString()
            .ShouldBe(
                """{"phrase":"Damn!","list_phrase":"damn","on_list":true,"start":32.2,"end":32.5}"""
            );

    [Fact]
    public void SaysWhenAWordIsOnNoList() =>
        _review.GetProperty("swears")[1].GetProperty("on_list").GetBoolean().ShouldBeFalse();

    [Fact]
    public void TheListSaysItIsReviewed() =>
        FlagApi
            .Get(Client, "")
            .GetProperty("flags")[0]
            .GetProperty("outcome")
            .GetString()
            .ShouldBe("marked");

    /// <summary>
    /// Read as <c>GroundTruthManifest.Parse</c> reads it: these names, a string file and
    /// phrase, and numbers. <c>scored</c> is F02's.
    /// </summary>
    [Fact]
    public void TheManifestHoldsIt() =>
        JsonSerializer
            .Serialize(Fixtures()[0])
            .ShouldBe(
                $$"""{"file":"{{Id}}.flac","kind":"audio","duration":50,"scored":[19,41],"hits":[{"phrase":"damn","start":32.2,"end":32.5}]}"""
            );

    [Fact]
    public void TheManifestsFileIsBesideIt() =>
        File.Exists(Path.Combine(App.FlagDirectory, Fixtures()[0].GetProperty("file").GetString()!))
            .ShouldBeTrue();

    [Fact]
    public void ReviewedAgainTheManifestFollows()
    {
        Put(FlagApi.Review([], BothCuts, to: 41));
        Fixtures()[0].GetProperty("hits").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public void CalledSilentWithoutACutItLeavesTheManifest()
    {
        Put(new { outcome = "silent_no_cut" });
        Fixtures().GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public void DeletedItLeavesTheManifest()
    {
        FlagApi.Send(Client, HttpMethod.Delete, $"/flags/{Id}");
        Fixtures().GetArrayLength().ShouldBe(0);
    }
}

/// <summary>The user says what kind of clip it is, for the evaluator to score it with its like.</summary>
public sealed class WhenAReviewedClipIsCategorized : FlagReviewScenario
{
    public WhenAReviewedClipIsCategorized()
    {
        Put(FlagApi.Review([FlagApi.Swear(32.2, 32.5, "Damn!")], BothCuts, to: 41));
        Patch(new { note = "music over it" });
        Patch(new { category = "noisy" });
    }

    private void Patch(object body) =>
        FlagApi
            .Send(Client, HttpMethod.Patch, $"/flags/{Id}", body)
            .StatusCode.ShouldBe(HttpStatusCode.OK);

    [Fact]
    public void ItIsKept() =>
        FlagApi.Get(Client, Id).GetProperty("category").GetString().ShouldBe("noisy");

    [Fact]
    public void ItLeavesTheNoteAlone() =>
        FlagApi.Get(Client, Id).GetProperty("note").GetString().ShouldBe("music over it");

    [Fact]
    public void ANoteLeavesItAlone()
    {
        Patch(new { note = "still" });
        FlagApi.Get(Client, Id).GetProperty("category").GetString().ShouldBe("noisy");
    }

    [Fact]
    public void TheListSaysIt() =>
        FlagApi
            .Get(Client, "")
            .GetProperty("flags")[0]
            .GetProperty("category")
            .GetString()
            .ShouldBe("noisy");

    [Fact]
    public void TheManifestSaysItAndTheNote() =>
        JsonSerializer
            .Serialize(Fixtures()[0])
            .ShouldEndWith(""","category":"noisy","setAside":true,"note":"music over it"}""");

    [Fact]
    public void AKindThatIsNoSpecialCaseIsNotSetAside()
    {
        Patch(new { category = "misheard" });
        Fixtures()[0].TryGetProperty("setAside", out _).ShouldBeFalse();
    }

    [Fact]
    public void AnEmptyOneClearsIt()
    {
        Patch(new { category = "" });
        Fixtures()[0].TryGetProperty("category", out _).ShouldBeFalse();
    }
}

public sealed class WhenAReviewIsWrong : FlagReviewScenario
{
    private void ShouldRefuse(object review, string because)
    {
        using var response = Put(review);
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        FlagApi.Read(response).GetProperty("detail").GetString()!.ShouldContain(because);
        FlagApi.Get(Client, Id).GetProperty("review").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public void ACutInTheRegionNeedsAVerdict() => ShouldRefuse(FlagApi.Review(), "has no verdict");

    [Fact]
    public void ACutOutsideItNeedsNone() =>
        Put(FlagApi.Review(cuts: [Judged(32, 33, "good")])).StatusCode.ShouldBe(HttpStatusCode.OK);

    [Fact]
    public void ACutThatIsNotThereCannotBeJudged() =>
        ShouldRefuse(FlagApi.Review(cuts: [Judged(20, 21, "good")]), "no unjudged cut");

    [Fact]
    public void ACutCannotBeJudgedTwice() =>
        ShouldRefuse(
            FlagApi.Review(cuts: [Judged(32, 33, "good"), Judged(32, 33, "timing")]),
            "no unjudged cut"
        );

    [Fact]
    public void AVerdictMustBeOneOfThree() =>
        ShouldRefuse(FlagApi.Review(cuts: [Judged(32, 33, "meh")]), "verdict must be");

    [Theory]
    [InlineData(2.9, 36.0)]
    [InlineData(19.0, 47.1)]
    public void TheRegionStaysInsideItsLimits(double from, double to) =>
        ShouldRefuse(FlagApi.Review(from: from, to: to), "must lie within");

    [Fact]
    public void TheRegionMustRunForwards() =>
        ShouldRefuse(FlagApi.Review(from: 36, to: 19), "end after it starts");

    [Fact]
    public void ASwearLiesInsideTheRegion() =>
        ShouldRefuse(
            FlagApi.Review([FlagApi.Swear(35.9, 36.1)], [Judged(32, 33, "good")]),
            "not inside the region"
        );

    [Fact]
    public void ASwearRunsForwards() =>
        ShouldRefuse(
            FlagApi.Review([FlagApi.Swear(33, 33)], [Judged(32, 33, "good")]),
            "end after it starts"
        );

    [Fact]
    public void ASwearNeedsAWord() =>
        ShouldRefuse(
            FlagApi.Review([FlagApi.Swear(32, 33, " *** ")], [Judged(32, 33, "good")]),
            "needs its word"
        );

    [Fact]
    public void TheOutcomeMustBeKnown() =>
        ShouldRefuse(FlagApi.Review(outcome: "fine"), "outcome must be");

    [Theory]
    [InlineData("{\"outcome\":\"marked\"}")]
    [InlineData("{\"outcome\":\"marked\",\"region\":[1]}")]
    [InlineData("{\"outcome\":\"marked\",\"region\":[1,2,3]}")]
    [InlineData("{\"outcome\":\"marked\",\"region\":[\"a\",\"b\"]}")]
    [InlineData("{\"outcome\":\"marked\",\"region\":[19,1e400]}")]
    [InlineData("{\"outcome\":\"marked\",\"region\":[19,30],\"cuts\":[null]}")]
    [InlineData("{\"outcome\":\"marked\",\"region\":[19,30],\"swears\":[null]}")]
    [InlineData(
        "{\"outcome\":\"marked\",\"region\":[19,30],\"swears\":[{\"start\":20,\"end\":21}]}"
    )]
    public void AMalformedReviewIsRefused(string body) => ShouldRefuse(body, "");
}

/// <summary>A flag saved just before the service stopped still gets its audio.</summary>
public sealed class WhenTheServiceRestartsWithAFlagPending : IDisposable
{
    private readonly TempDirectory _data = new();
    private readonly FoulFilterApplication _restarted;
    private readonly HttpClient _client;
    private readonly string _id;

    public WhenTheServiceRestartsWithAFlagPending()
    {
        using (var first = new FoulFilterApplication(data: _data))
        {
            first.AudioFiles.Hold = new Gate();
            using var client = first.CreateClient();
            _id = FlagApi.Create(client);
            first.AudioFiles.Hold.WaitUntilEntered();
        }

        _restarted = new FoulFilterApplication(data: _data);
        _client = _restarted.CreateClient();
    }

    [Fact]
    public void TheFlagIsCaptured() =>
        FlagApi
            .WaitFor(_client, _id)
            .GetProperty("clip")
            .GetProperty("start")
            .GetDouble()
            .ShouldBe(66.0);

    [Fact]
    public void TheSameRequestIsStillTheSameFlag()
    {
        using var again = FlagApi.Send(_client, HttpMethod.Post, "/flags", FlagApi.Request());
        (again.StatusCode, FlagApi.Read(again).GetProperty("id").GetString()).ShouldBe(
            (HttpStatusCode.OK, _id)
        );
    }

    public void Dispose()
    {
        _client.Dispose();
        _restarted.Dispose();
        _data.Dispose();
    }
}

/// <summary>The audio of a whole video is large, and is only wanted while its viewer keeps flagging.</summary>
public sealed class WhenAVideoHasNotBeenFlaggedForAnHour : IDisposable
{
    private readonly FakeTimeProvider _time = new(new(2026, 12, 25, 9, 0, 0, TimeSpan.Zero));
    private readonly FoulFilterApplication _app;
    private readonly HttpClient _client;
    private readonly string _scratch;

    public WhenAVideoHasNotBeenFlaggedForAnHour()
    {
        _app = new FoulFilterApplication(time: _time);
        _client = _app.CreateClient();
        _scratch = Path.Combine(_app.DataDirectory, "scratch", "flags");
        FlagApi.CreateCaptured(_client);
    }

    [Fact]
    public void ItsAudioIsStillThereBeforeThat() =>
        Directory.GetDirectories(_scratch).Length.ShouldBe(1);

    [Fact]
    public void ItsAudioIsDeleted()
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (Directory.GetDirectories(_scratch).Length > 0 && DateTime.UtcNow < deadline)
        {
            // Again each time: the worker may only now have begun to wait.
            _time.Advance(TimeSpan.FromMinutes(61));
            Thread.Sleep(20);
        }

        Directory.GetDirectories(_scratch).ShouldBeEmpty();
    }

    public void Dispose()
    {
        _client.Dispose();
        _app.Dispose();
    }
}

public sealed class WhenTheReviewPageIsOpened : FlagScenario
{
    [Fact]
    public void ServesHtml() =>
        FlagApi
            .Send(Client, HttpMethod.Get, "/review")
            .Content.Headers.ContentType!.MediaType.ShouldBe("text/html");
}
