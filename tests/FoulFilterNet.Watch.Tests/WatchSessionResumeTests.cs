using FoulFilterNet.Domain;
using FoulFilterNet.Pipeline;
using FoulFilterNet.Sources;
using FoulFilterNet.Watch;
using Microsoft.Extensions.DependencyInjection;

namespace FoulFilterNet.Watch.Tests;

/// <summary>
/// W22: a long video's windows used to live only in its session's memory, so
/// a session dropped after its idle timeout - or lost to a server restart -
/// started the video from nothing. Now each window is saved as it is heard,
/// and the next session for the video starts with them already heard.
/// </summary>
public sealed class WhenAVideoIsDroppedPartWayAndWatchedAgain : IDisposable
{
    private readonly Harness _harness = new() { SavesWindows = true };
    private readonly int _savedWhenDropped;
    private readonly int _heardBefore;
    private readonly WatchSnapshot _resumed;
    private readonly WatchSnapshot _complete;
    private readonly List<int> _heardAgain;

    public WhenAVideoIsDroppedPartWayAndWatchedAgain()
    {
        // The first session hears windows 0 and 1 and is dropped hearing 2.
        var held = _harness.Engine.Hold(2);
        var first = _harness.Session();
        first.Start();
        held.WaitUntilEntered();
        _savedWhenDropped = _harness.SavedWindowFiles.Count;
        first.Cancel();
        Waits.On(first.Completion);
        _heardBefore = _harness.Engine.Requested.Count;

        // Window 2 is still held, so the second session stops there with
        // exactly what it resumed.
        var second = _harness.Session();
        second.Start();
        Waits.Until(() => _harness.Engine.Requested.Count == _heardBefore + 1);
        _resumed = second.Snapshot();
        held.Release();
        Waits.On(second.Completion);
        _complete = second.Snapshot();
        _heardAgain = [.. _harness.Engine.Requested.Skip(_heardBefore)];
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void SavesEachWindowAsItIsHeard() => _savedWhenDropped.ShouldBe(2);

    [Fact]
    public void HearsOnlyTheWindowsNotYetHeard() => _heardAgain.ShouldBe([2, 3, 4]);

    [Fact]
    public void ServesTheResumedWindowsBeforeHearingAnother() => _resumed.WindowsDone.ShouldBe(2);

    [Fact]
    public void CoversTheResumedShares() =>
        _resumed.Coverage.Intervals.ShouldBe(HundredSecondVideo.Finish(0, 1).Coverage.Intervals);

    [Fact]
    public void ServesTheResumedWindowsHits() =>
        _resumed.Analysis!.Hits.ShouldBe(HundredSecondVideo.Finish(0, 1).Snapshot.Hits);

    [Fact]
    public void EndsWithTheBatchHits() =>
        _complete.Analysis!.Hits.ShouldBe(
            HundredSecondVideo.Script.BatchHits(HundredSecondVideo.BadWords)
        );

    [Fact]
    public void Completes() => _complete.State.ShouldBe(WatchState.Complete);

    [Fact]
    public void SavesTheTranscript() => _harness.Store.Saves.Count.ShouldBe(1);

    /// <remarks>Without an audio cache (W23) only what was heard is kept between sessions.</remarks>
    [Fact]
    public void FetchesTheAudioAgain() => _harness.Source.Calls.ShouldBe(2);

    [Fact]
    public void ForgetsTheSavedWindowsOnceTheTranscriptIsSaved() =>
        Directory.Exists(_harness.WindowsRoot).ShouldBeFalse();
}

/// <summary>
/// On the growing-WAV path the first windows are heard against a plan from
/// yt-dlp's claimed duration; the next session plans from the claim again,
/// and the windows the claim fixes are resumed before any audio is written.
/// </summary>
public sealed class WhenALongVideoIsDroppedWhileItConvertsAndWatchedAgain : IDisposable
{
    private readonly Harness _harness = GrowingHarness.Create();
    private readonly int _heardBefore;
    private readonly int _heardWhenResumed;
    private readonly WatchSnapshot _resumed;
    private readonly WatchSnapshot _complete;
    private readonly List<int> _heardAgain;

    public WhenALongVideoIsDroppedWhileItConvertsAndWatchedAgain()
    {
        _harness.SavesWindows = true;
        var converting = _harness.Preparer.Hold = new Gate();
        var first = _harness.Session();
        first.Start();
        Waits.Until(() => first.Snapshot().WindowsDone == 4);
        first.Cancel();
        Waits.On(first.Completion);
        _heardBefore = _harness.Engine.Requested.Count;

        // Nothing of the second session's audio is written yet.
        _harness.Engine.WrittenSeconds = 0.0;
        var second = _harness.Session();
        second.Start();
        Waits.Until(() => second.Snapshot().WindowsDone == 4);
        GrowingHarness.LetItPoll();
        _resumed = second.Snapshot();
        _heardWhenResumed = _harness.Engine.Requested.Count;

        _harness.Engine.WrittenSeconds = HeadStartVideo.Duration;
        converting.Release();
        Waits.On(second.Completion);
        _complete = second.Snapshot();
        _heardAgain = [.. _harness.Engine.Requested.Skip(_heardBefore)];
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void ServesTheResumedWindowsBeforeAnyAudioIsWritten() =>
        (_resumed.WindowsDone, _heardWhenResumed).ShouldBe((4, _heardBefore));

    [Fact]
    public void IsTranscribingWhileItWaitsForTheAudio() =>
        _resumed.State.ShouldBe(WatchState.Transcribing);

    [Fact]
    public void ServesTheResumedWindowsHits() =>
        _resumed.Analysis!.Hits.Select(h => h.Phrase).ShouldBe(["damn", "shit", "crap"]);

    [Fact]
    public void HearsOnlyTheRest() => _heardAgain.Order().ShouldBe([4, 5, 6, 7, 8]);

    [Fact]
    public void NeverHearsAWindowTwice() => _heardAgain.ShouldBeUnique();

    [Fact]
    public void EndsWithTheBatchHits() =>
        _complete.Analysis!.Hits.ShouldBe(GrowingHarness.BatchHits);
}

/// <summary>
/// Windows heard against the real plan's last stretch, which the claimed
/// duration plans differently, are not resumed into the provisional plan;
/// they are resumed once the real plan is in.
/// </summary>
public sealed class WhenAVideoIsDroppedNearItsEndAndWatchedAgain : IDisposable
{
    private readonly Harness _harness = GrowingHarness.Create();
    private readonly WatchSnapshot _resumed;
    private readonly WatchSnapshot _complete;
    private readonly List<int> _heardAgain;

    public WhenAVideoIsDroppedNearItsEndAndWatchedAgain()
    {
        _harness.SavesWindows = true;

        // The conversion finishes at once, so every window is heard from the
        // real plan; the first session is dropped hearing the last.
        var last = _harness.Engine.Hold(8);
        var first = _harness.Session();
        first.Start();
        last.WaitUntilEntered();
        first.Cancel();
        Waits.On(first.Completion);
        last.Release();
        var heardBefore = _harness.Engine.Requested.Count;

        var converting = _harness.Preparer.Hold = new Gate();
        _harness.Engine.WrittenSeconds = 0.0;
        var second = _harness.Session();
        second.Start();
        Waits.Until(() => second.Snapshot().WindowsDone > 0);
        GrowingHarness.LetItPoll();
        _resumed = second.Snapshot();

        _harness.Engine.WrittenSeconds = HeadStartVideo.Duration;
        converting.Release();
        Waits.On(second.Completion);
        _complete = second.Snapshot();
        _heardAgain = [.. _harness.Engine.Requested.Skip(heardBefore)];
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void ResumesIntoTheProvisionalPlanOnlyTheWindowsItHolds() =>
        _resumed.WindowsDone.ShouldBe(7);

    [Fact]
    public void ResumesTheRestOnceTheRealPlanIsIn() => _heardAgain.ShouldBe([8]);

    [Fact]
    public void EndsWithTheBatchHits() =>
        _complete.Analysis!.Hits.ShouldBe(GrowingHarness.BatchHits);
}

/// <summary>A window is saved as words, not Hits, so a list edited between sessions still applies.</summary>
public sealed class WhenTheBadWordsListChangesBetweenSessions : IDisposable
{
    private static readonly BadWordsList WithoutDamn = BadWordsList.FromLines([
        "go to hell",
        "shit",
        "crap",
    ]);

    private readonly Harness _harness = new() { SavesWindows = true };
    private readonly WatchSnapshot _complete;

    public WhenTheBadWordsListChangesBetweenSessions()
    {
        DropAfterTwoWindows.Run(_harness);
        _harness.BadWords.List = WithoutDamn;
        _complete = Harness.Run(_harness.Session()).Snapshot();
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void FindsTheResumedWindowsHitsWithTheNewList() =>
        _complete.Analysis!.Hits.ShouldBe(HundredSecondVideo.Script.BatchHits(WithoutDamn));
}

/// <summary>
/// What the engine hears with is in the key: a changed model, language or
/// Priority Word Pass setting never resumes a window heard under the old one.
/// </summary>
public sealed class WhenTheHearingChangesBetweenSessions : IDisposable
{
    private readonly Harness _harness = new() { SavesWindows = true };
    private readonly List<int> _heardAgain;

    public WhenTheHearingChangesBetweenSessions()
    {
        var heardBefore = DropAfterTwoWindows.Run(_harness);
        _harness.Engine.HearingKey = "model=fake;priority=on;sub=6/2.5;words=0123";
        Harness.Run(_harness.Session());
        _heardAgain = [.. _harness.Engine.Requested.Skip(heardBefore)];
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void HearsEveryWindowAgain() => _heardAgain.ShouldBe([0, 1, 2, 3, 4]);
}

/// <summary>Saved windows are only forgotten once the Transcript that replaces them is saved.</summary>
public sealed class WhenTheTranscriptCannotBeSavedAfterResuming : IDisposable
{
    private readonly Harness _harness = new() { SavesWindows = true };
    private readonly WatchSession _session;

    public WhenTheTranscriptCannotBeSavedAfterResuming()
    {
        _harness.Store.SaveFailure = new IOException("The disk is full.");
        _session = Harness.Run(_harness.Session());
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void StillCompletes() => _session.State.ShouldBe(WatchState.Complete);

    [Fact]
    public void KeepsEveryWindowForTheNextSession() =>
        _harness.SavedWindowFiles.Count.ShouldBe(HundredSecondVideo.Script.Plan.Count);
}

public sealed class WhenWindowsCannotBeSaved : IDisposable
{
    private readonly Harness _harness = new();

    public WhenWindowsCannotBeSaved() =>
        _harness.Store.SaveFailure = new IOException("Keep whatever was saved.");

    public void Dispose() => _harness.Dispose();

    /// <remarks>An engine that cannot say what it hears with gives no key to trust a window by.</remarks>
    [Fact]
    public void SavesNothingFromAnEngineWithoutAHearingKey()
    {
        _harness.SavesWindows = true;
        _harness.Keyed = false;

        Harness.Run(_harness.Session());

        _harness.SavedWindowFiles.ShouldBeEmpty();
    }

    [Fact]
    public void SavesNothingWithoutAWindowStore()
    {
        Harness.Run(_harness.Session());

        _harness.SavedWindowFiles.ShouldBeEmpty();
    }
}

/// <summary>
/// The saved windows' name for a video. <see cref="WindowStore"/> takes a
/// letters-and-digits digest, and a video key has a dash in it and is
/// case-sensitive, so the key is hashed; the prefix keeps it from ever being
/// an MD5 content digest, whose windows a file job's Clear would delete.
/// </summary>
public class WhenNamingAVideosSavedWindows
{
    private static readonly string Digest = WatchSession.SavedWindowsDigest(Harness.Video);

    [Fact]
    public void IsLettersAndDigits() => Digest.ShouldAllBe(c => char.IsAsciiLetterOrDigit(c));

    [Fact]
    public void IsNeverAContentDigest() => Digest.ShouldStartWith("watch");

    [Fact]
    public void IsTheSameEveryTime() =>
        WatchSession.SavedWindowsDigest(VideoRef.Create("youtube", "dQw4w9WgXcQ")).ShouldBe(Digest);

    [Fact]
    public void DiffersForAnotherVideo() =>
        WatchSession.SavedWindowsDigest(Harness.OtherVideo).ShouldNotBe(Digest);

    /// <remarks>A YouTube ID is case-sensitive; the store matches folder names ignoring case.</remarks>
    [Fact]
    public void DiffersForAnIdThatDiffersOnlyInCase() =>
        WatchSession
            .SavedWindowsDigest(VideoRef.Create("youtube", "dqw4w9wgxcq"))
            .ToUpperInvariant()
            .ShouldNotBe(Digest.ToUpperInvariant());
}

/// <summary>Through the manager: a session dropped for want of a heartbeat leaves its windows.</summary>
public sealed class WhenAManagerDropsAnIdleSessionAndTheVideoIsWatchedAgain : IDisposable
{
    private readonly Harness _harness = new() { SavesWindows = true };
    private readonly WatchSessionManager _manager;
    private readonly List<int> _heardAgain;

    public WhenAManagerDropsAnIdleSessionAndTheVideoIsWatchedAgain()
    {
        _manager = _harness.Manager();
        var held = _harness.Engine.Hold(2);
        _manager.Heartbeat(Harness.Video, 0.0);
        held.WaitUntilEntered();

        _harness.Time.Advance(_manager.Options.IdleTimeout);
        _manager.SweepExpired();
        Waits.Until(() => _harness.EveryAudioIsDisposed && _harness.ScratchIsEmpty);
        held.Release();
        var heardBefore = _harness.Engine.Requested.Count;

        _manager.Heartbeat(Harness.Video, 0.0);
        Waits.Until(() => _manager.Find(Harness.Video)?.State == WatchState.Complete);
        _heardAgain = [.. _harness.Engine.Requested.Skip(heardBefore)];
    }

    public void Dispose()
    {
        _manager.Dispose();
        _harness.Dispose();
    }

    [Fact]
    public void HearsOnlyTheWindowsTheDroppedSessionDidNot() => _heardAgain.ShouldBe([2, 3, 4]);
}

internal static class DropAfterTwoWindows
{
    /// <summary>
    /// Run a session that hears windows 0 and 1 and is dropped hearing 2, then
    /// let window 2 through for later sessions. Returns how many windows the
    /// engine had been asked for by then.
    /// </summary>
    public static int Run(Harness harness)
    {
        var held = harness.Engine.Hold(2);
        var session = harness.Session();
        session.Start();
        held.WaitUntilEntered();
        session.Cancel();
        Waits.On(session.Completion);
        held.Release();
        return harness.Engine.Requested.Count;
    }
}

/// <summary>A host that adds Watch saves windows beside its transcripts without being asked.</summary>
public sealed class WhenWatchIsAddedToAHost : IDisposable
{
    private readonly Harness _harness = new();
    private readonly ServiceProvider _provider;
    private readonly int _savedWhenDropped;

    public WhenWatchIsAddedToAHost()
    {
        var services = WatchHost.Services(_harness);
        services.AddSingleton<IBadWordsSource>(_harness.BadWords);
        services.AddWatch(WatchHost.Configuration(_harness));
        _provider = services.BuildServiceProvider();
        var manager = _provider.GetRequiredService<WatchSessionManager>();

        var held = _harness.Engine.Hold(2);
        manager.Heartbeat(Harness.Video, 0.0);
        held.WaitUntilEntered();
        _savedWhenDropped = _harness.SavedWindowFiles.Count;
        manager.Cancel(Harness.Video);
        held.Release();
    }

    public void Dispose()
    {
        _provider.Dispose();
        _harness.Dispose();
    }

    [Fact]
    public void SavesEachWindowItHears() => _savedWhenDropped.ShouldBe(2);
}
