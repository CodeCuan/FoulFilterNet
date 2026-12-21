using FoulFilterNet.Sources;
using FoulFilterNet.Watch;

namespace FoulFilterNet.Watch.Tests;

/// <summary>
/// W23: W22 resumed a dropped video's windows but fetched its audio again,
/// which for a seven-hour video is half a minute of yt-dlp before anything is
/// resumed. The download is now kept until the video is finished, and the next
/// session converts it without fetching.
/// </summary>
public sealed class WhenAVideoIsDroppedAndWatchedAgainWithItsAudioKept : IDisposable
{
    private static readonly DateTimeOffset Resumed = Harness.Epoch.AddDays(3);

    private readonly Harness _harness = new() { SavesWindows = true, CachesAudio = true };
    private readonly bool _keptWhenDropped;
    private readonly DateTimeOffset? _usedWhenResumed;
    private readonly WatchSnapshot _complete;
    private readonly List<string> _converted;

    public WhenAVideoIsDroppedAndWatchedAgainWithItsAudioKept()
    {
        var held = _harness.Engine.Hold(2);
        var first = _harness.Session();
        first.Start();
        held.WaitUntilEntered();
        first.Cancel();
        Waits.On(first.Completion);
        _keptWhenDropped = File.Exists(AudioCacheFiles.AudioFile(_harness, Harness.Video));

        _harness.Time.SetUtcNow(Resumed);
        var second = _harness.Session();
        second.Start();
        Waits.Until(() => second.State == WatchState.Transcribing);
        _usedWhenResumed = _harness.AudioCache!.LastUsed(Harness.Video);
        held.Release();
        Waits.On(second.Completion);
        _complete = second.Snapshot();
        _converted = [.. _harness.Preparer.Requests.Select(r => r.Input)];
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void KeepsTheAudioWhenTheSessionIsDropped() => _keptWhenDropped.ShouldBeTrue();

    [Fact]
    public void FetchesTheAudioOnce() => _harness.Source.Calls.ShouldBe(1);

    [Fact]
    public void ConvertsTheKeptAudioBothTimes() =>
        _converted.ShouldBe([
            AudioCacheFiles.AudioFile(_harness, Harness.Video),
            AudioCacheFiles.AudioFile(_harness, Harness.Video),
        ]);

    [Fact]
    public void CountsTheResumeAsAUse() => _usedWhenResumed.ShouldBe(Resumed);

    [Fact]
    public void KeepsTheTitleItFetched() => _complete.Title.ShouldBe("Me at the zoo");

    [Fact]
    public void Completes() => _complete.State.ShouldBe(WatchState.Complete);

    [Fact]
    public void HearsOnlyTheWindowsNotYetHeard() => _harness.Engine.Requested.Count.ShouldBe(6);

    /// <summary>Finished: the Transcript answers from now on, so the audio is no use.</summary>
    [Fact]
    public void DeletesTheAudioOnceTheTranscriptIsSaved() =>
        AudioCacheFiles.Folders(_harness).ShouldBeEmpty();

    [Fact]
    public void LeavesScratchEmpty() => _harness.ScratchIsEmpty.ShouldBeTrue();
}

public sealed class WhenAVideoWithItsAudioKeptIsWatchedOnTheGrowingPath : IDisposable
{
    private readonly Harness _harness = GrowingHarness.Create(written: HeadStartVideo.Duration);
    private readonly WatchSnapshot _complete;

    public WhenAVideoWithItsAudioKeptIsWatchedOnTheGrowingPath()
    {
        _harness.CachesAudio = true;
        AudioCacheFiles.Fetch(_harness);
        _complete = Harness.Run(_harness.Session()).Snapshot();
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void FetchesNothingMore() => _harness.Source.Calls.ShouldBe(1);

    /// <summary>The kept duration is what lets it hear while the WAV grows.</summary>
    [Fact]
    public void PlansFromTheKeptDuration() =>
        _harness.Engine.GrowingPlanned.ShouldAllBe(planned => planned == GrowingHarness.Claimed);

    [Fact]
    public void ConvertsTheKeptAudioIntoScratch() =>
        _harness
            .Preparer.GrowingRequests.Single()
            .ShouldSatisfyAllConditions(
                r => r.Input.ShouldBe(AudioCacheFiles.AudioFile(_harness, Harness.Video)),
                r => r.Output.ShouldStartWith(_harness.ScratchRoot)
            );

    [Fact]
    public void Completes() => _complete.State.ShouldBe(WatchState.Complete);
}

public sealed class WhenKeptAudioCannotBeTrusted : IDisposable
{
    private readonly Harness _harness = new() { CachesAudio = true };
    private readonly WatchSnapshot _complete;

    public WhenKeptAudioCannotBeTrusted()
    {
        AudioCacheFiles.Fetch(_harness);
        File.WriteAllText(AudioCacheFiles.AudioFile(_harness, Harness.Video), "cut short");
        _complete = Harness.Run(_harness.Session()).Snapshot();
    }

    public void Dispose() => _harness.Dispose();

    /// <summary>A bad entry costs a fetch, never the session.</summary>
    [Fact]
    public void FetchesAgain() => _harness.Source.Calls.ShouldBe(2);

    [Fact]
    public void Completes() => _complete.State.ShouldBe(WatchState.Complete);
}

/// <summary>
/// Kept audio that passes its checks and still will not convert is deleted and
/// the session fails, rather than fetching again inside it: the next session
/// (after <see cref="WatchOptions.FailedRetention"/>) fetches afresh, and a
/// conversion failure that is not the file's fault is not paid for twice.
/// </summary>
public sealed class WhenKeptAudioWillNotConvert : IDisposable
{
    private readonly Harness _harness = new() { CachesAudio = true };
    private readonly WatchSnapshot _failed;

    public WhenKeptAudioWillNotConvert()
    {
        AudioCacheFiles.Fetch(_harness);
        _harness.Preparer.Failure = new InvalidDataException("Invalid data found");
        _failed = Harness.Run(_harness.Session()).Snapshot();
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void Fails() => _failed.State.ShouldBe(WatchState.Failed);

    [Fact]
    public void DoesNotFetchInsideTheSession() => _harness.Source.Calls.ShouldBe(1);

    [Fact]
    public void DeletesTheKeptAudio() => AudioCacheFiles.Folders(_harness).ShouldBeEmpty();
}

public sealed class WhenFreshlyFetchedAudioWillNotConvert : IDisposable
{
    private readonly Harness _harness = new() { CachesAudio = true };

    public WhenFreshlyFetchedAudioWillNotConvert()
    {
        _harness.Preparer.Failure = new InvalidDataException("Invalid data found");
        Harness.Run(_harness.Session());
    }

    public void Dispose() => _harness.Dispose();

    /// <summary>Nothing about it can be trusted for a later session either.</summary>
    [Fact]
    public void DeletesIt() => AudioCacheFiles.Folders(_harness).ShouldBeEmpty();
}

public sealed class WhenTheFetchIntoTheCacheFailsForASession : IDisposable
{
    private readonly Harness _harness = new() { CachesAudio = true };
    private readonly WatchSnapshot _failed;

    public WhenTheFetchIntoTheCacheFailsForASession()
    {
        _harness.Source.Failure = FakeAudioSource.Failing(WebAudioFailure.Network, "offline");
        _failed = Harness.Run(_harness.Session()).Snapshot();
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void Fails() => _failed.FailureKind.ShouldBe(WebAudioFailure.Network);

    [Fact]
    public void KeepsNothing() => AudioCacheFiles.Folders(_harness).ShouldBeEmpty();
}

public sealed class WhenASessionIsCancelledWhileFetchingIntoTheCache : IDisposable
{
    private readonly Harness _harness = new() { CachesAudio = true };

    public WhenASessionIsCancelledWhileFetchingIntoTheCache()
    {
        var fetch = _harness.Source.Hold = new Gate();
        var session = _harness.Session();
        session.Start();
        fetch.WaitUntilEntered();
        session.Cancel();
        Waits.On(session.Completion);
    }

    public void Dispose() => _harness.Dispose();

    /// <summary>A half download must never look like a whole one.</summary>
    [Fact]
    public void KeepsNothing() => AudioCacheFiles.Folders(_harness).ShouldBeEmpty();
}

public sealed class WhenAVideoWithKeptAudioIsInTheTranscriptCache : IDisposable
{
    private readonly Harness _harness = new() { CachesAudio = true };

    public WhenAVideoWithKeptAudioIsInTheTranscriptCache()
    {
        AudioCacheFiles.Fetch(_harness);
        _harness.Store.Cached = Harness.CachedTranscript(Harness.Video.Key);
        Harness.Run(_harness.Session());
    }

    public void Dispose() => _harness.Dispose();

    /// <summary>Left over from a delete that failed; the Transcript is all that is needed.</summary>
    [Fact]
    public void DeletesTheLeftoverAudio() => AudioCacheFiles.Folders(_harness).ShouldBeEmpty();
}

/// <summary>A sweep that comes while a session works on the video leaves its audio alone.</summary>
public sealed class WhenTheCacheIsSweptWhileASessionWorks : IDisposable
{
    private readonly Harness _harness = new() { CachesAudio = true };
    private readonly WatchSessionManager _manager;
    private readonly bool _keptWhileWorking;

    public WhenTheCacheIsSweptWhileASessionWorks()
    {
        var options = _harness.Options();
        options.IdleTimeout = TimeSpan.FromDays(365);
        _manager = _harness.Manager(options);
        var held = _harness.Engine.Hold(1);
        _manager.Heartbeat(Harness.Video, 0.0);
        held.WaitUntilEntered();

        _harness.Time.Advance(options.AudioRetention * 2);
        _manager.SweepIdleAudio();
        _keptWhileWorking = File.Exists(AudioCacheFiles.AudioFile(_harness, Harness.Video));
        held.Release();
    }

    public void Dispose()
    {
        _manager.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _harness.Dispose();
    }

    [Fact]
    public void KeepsTheAudio() => _keptWhileWorking.ShouldBeTrue();
}

public sealed class WhenTheManagerSweepsIdleAudio : IDisposable
{
    private readonly Harness _harness = new() { CachesAudio = true };
    private readonly WatchSessionManager _manager;
    private readonly int _swept;

    public WhenTheManagerSweepsIdleAudio()
    {
        AudioCacheFiles.Fetch(_harness);
        var options = _harness.Options();
        options.AudioRetention = TimeSpan.FromDays(2);
        _manager = _harness.Manager(options);
        _harness.Time.Advance(TimeSpan.FromDays(3));
        _swept = _manager.SweepIdleAudio();
    }

    public void Dispose()
    {
        _manager.Dispose();
        _harness.Dispose();
    }

    [Fact]
    public void UsesTheConfiguredRetention() => _swept.ShouldBe(1);

    [Fact]
    public void DeletesTheAudio() => AudioCacheFiles.Folders(_harness).ShouldBeEmpty();
}

public sealed class WhenAManagerKeepsNoAudio : IDisposable
{
    private readonly Harness _harness = new();
    private readonly WatchSessionManager _manager;

    public WhenAManagerKeepsNoAudio() => _manager = _harness.Manager();

    public void Dispose()
    {
        _manager.Dispose();
        _harness.Dispose();
    }

    [Fact]
    public void SweepsNothing() => _manager.SweepIdleAudio().ShouldBe(0);
}
