using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;

namespace FoulFilterNet.Web.Tests;

/// <summary>
/// <c>GET /activity</c>, which Doorman polls to stop the container after an hour
/// idle (docs/06-doorman-plan.md). The clock is fake so "when" is exact.
/// </summary>
public abstract class ActivityScenario : IDisposable
{
    internal static readonly DateTimeOffset Started = new(2026, 12, 16, 9, 0, 0, TimeSpan.Zero);

    private protected ActivityScenario()
    {
        App = new FoulFilterApplication(time: Time);
        Client = App.CreateClient();
    }

    private protected FakeTimeProvider Time { get; } = new(Started);

    private protected FoulFilterApplication App { get; }

    private protected HttpClient Client { get; }

    private protected JsonElement Activity() =>
        Api.GetAsync(Client, "/activity").GetAwaiter().GetResult();

    private protected static DateTimeOffset LastRequest(JsonElement activity) =>
        activity.GetProperty("lastRequestUtc").GetDateTimeOffset();

    private protected static bool Busy(JsonElement activity) =>
        activity.GetProperty("busy").GetBoolean();

    public void Dispose()
    {
        Client.Dispose();
        App.Dispose();
        GC.SuppressFinalize(this);
    }
}

public sealed class WhenNothingHasBeenAskedSinceStartup : ActivityScenario
{
    private readonly HttpResponseMessage _response;
    private readonly JsonElement _activity;
    private readonly string _rawTime;

    public WhenNothingHasBeenAskedSinceStartup()
    {
        Time.Advance(TimeSpan.FromMinutes(5));
        _response = Client
            .GetAsync(new Uri("/activity", UriKind.Relative), Api.Token)
            .GetAwaiter()
            .GetResult();
        _activity = Api.ReadAsync(_response).GetAwaiter().GetResult();
        _rawTime = _activity.GetProperty("lastRequestUtc").GetString()!;
    }

    [Fact]
    public void Answers() => _response.StatusCode.ShouldBe(HttpStatusCode.OK);

    [Fact]
    public void AnswersWithJson() =>
        _response.Content.Headers.ContentType!.MediaType.ShouldBe("application/json");

    /// <summary>
    /// The plan's contract, spelt as written there - camelCase, unlike the rest
    /// of this API - because Doorman is written against it.
    /// </summary>
    [Fact]
    public void HasExactlyTheContractsFields() =>
        WatchApi.PropertyNames(_activity).ShouldBe(["lastRequestUtc", "busy"]);

    [Fact]
    public void ReportsStartupAsTheLastRequest() => LastRequest(_activity).ShouldBe(Started);

    [Fact]
    public void WritesTheTimeInUtc() => _rawTime.ShouldEndWith("Z");

    [Fact]
    public void IsNotBusy() => Busy(_activity).ShouldBeFalse();
}

public sealed class WhenOnlyHealthAndActivityAreAsked : ActivityScenario
{
    private readonly JsonElement _activity;

    public WhenOnlyHealthAndActivityAreAsked()
    {
        Time.Advance(TimeSpan.FromMinutes(1));
        Api.GetAsync(Client, "/health").GetAwaiter().GetResult();
        Time.Advance(TimeSpan.FromMinutes(1));
        Activity();
        Time.Advance(TimeSpan.FromMinutes(1));
        Api.GetAsync(Client, "/HEALTH").GetAwaiter().GetResult();
        Time.Advance(TimeSpan.FromMinutes(1));

        _activity = Activity();
    }

    /// <summary>Doorman's own polling must not keep the container alive.</summary>
    [Fact]
    public void StillReportsStartup() => LastRequest(_activity).ShouldBe(Started);
}

public sealed class WhenAnyOtherRequestArrives : ActivityScenario
{
    private readonly JsonElement _afterConfig;
    private readonly JsonElement _afterMissing;

    public WhenAnyOtherRequestArrives()
    {
        Time.Advance(TimeSpan.FromMinutes(10));
        Api.GetAsync(Client, "/config").GetAwaiter().GetResult();
        Time.Advance(TimeSpan.FromMinutes(1));
        _afterConfig = Activity();

        Time.Advance(TimeSpan.FromMinutes(10));
        using var missing = Client
            .GetAsync(new Uri("/no-such-page", UriKind.Relative), Api.Token)
            .GetAwaiter()
            .GetResult();
        missing.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        Time.Advance(TimeSpan.FromMinutes(1));
        _afterMissing = Activity();
    }

    [Fact]
    public void ReportsWhenItArrived() =>
        LastRequest(_afterConfig).ShouldBe(Started + TimeSpan.FromMinutes(10));

    /// <summary>Someone is there, whatever they asked for.</summary>
    [Fact]
    public void CountsARequestThatFoundNothing() =>
        LastRequest(_afterMissing).ShouldBe(Started + TimeSpan.FromMinutes(21));

    [Fact]
    public void IsNotBusyForARequestThatStartedNoWork() => Busy(_afterConfig).ShouldBeFalse();
}

public sealed class WhenAJobIsRunning : ActivityScenario
{
    private readonly JsonElement _whileRunning;
    private readonly JsonElement _afterwards;

    public WhenAJobIsRunning()
    {
        var hold = new Gate();
        App.Pipeline.Behaviour = async (request, _, token) =>
        {
            await hold.PassAsync(token);
            Directory.CreateDirectory(Path.GetDirectoryName(request.OutputPath)!);
            await File.WriteAllTextAsync(request.OutputPath, "censored audio", token);
            return new Domain.JobSummary([], 12, false, false);
        };

        var jobId = Api.UploadOneAsync(Client).GetAwaiter().GetResult();
        hold.WaitUntilEntered();
        _whileRunning = Activity();

        hold.Release();
        Api.WaitForStatusAsync(Client, jobId, "completed").GetAwaiter().GetResult();
        _afterwards = Activity();
    }

    [Fact]
    public void IsBusyWhileItRuns() => Busy(_whileRunning).ShouldBeTrue();

    [Fact]
    public void IsNotBusyOnceItHasFinished() => Busy(_afterwards).ShouldBeFalse();
}

public sealed class WhenAJobIsWaitingBehindAnother : ActivityScenario
{
    private readonly JsonElement _whileQueued;

    public WhenAJobIsWaitingBehindAnother()
    {
        var hold = new Gate();
        App.Pipeline.Behaviour = async (_, _, token) =>
        {
            await hold.PassAsync(token);
            return new Domain.JobSummary([], 12, false, false);
        };

        var first = Api.UploadOneAsync(Client, "one.mp3").GetAwaiter().GetResult();
        hold.WaitUntilEntered();
        var second = Api.UploadOneAsync(Client, "two.mp3").GetAwaiter().GetResult();

        // Only the queued one is left: the running one is cancelled.
        using var cancelled = Client
            .DeleteAsync(new Uri($"/jobs/{first}", UriKind.Relative), Api.Token)
            .GetAwaiter()
            .GetResult();
        Api.WaitForStatusAsync(Client, first, "cancelled").GetAwaiter().GetResult();
        Api.GetAsync(Client, $"/status/{second}")
            .GetAwaiter()
            .GetResult()
            .GetProperty("status")
            .GetString()
            .ShouldBeOneOf("queued", "processing");

        _whileQueued = Activity();
        hold.Release();
    }

    [Fact]
    public void IsBusy() => Busy(_whileQueued).ShouldBeTrue();
}

public sealed class WhenAWatchSessionIsWorking : ActivityScenario
{
    private readonly JsonElement _whileFetching;
    private readonly JsonElement _onceComplete;

    public WhenAWatchSessionIsWorking()
    {
        var fetch = App.WebAudio.Hold = new Gate();
        using var started = WatchApi.PostAsync(Client).GetAwaiter().GetResult();
        fetch.WaitUntilEntered();
        _whileFetching = Activity();

        fetch.Release();
        WatchApi.WaitForStateAsync(Client, "complete").GetAwaiter().GetResult();
        _onceComplete = Activity();
    }

    [Fact]
    public void IsBusyWhileTheVideoIsBeingMadeSafe() => Busy(_whileFetching).ShouldBeTrue();

    /// <summary>
    /// Retained for 30 minutes so switching back is instant, but it holds no
    /// work; the viewer's heartbeats are requests, which keep it from idling.
    /// </summary>
    [Fact]
    public void IsNotBusyOnceTheSessionIsComplete() => Busy(_onceComplete).ShouldBeFalse();
}
