using FoulFilterNet.Watch;

namespace FoulFilterNet.Watch.Tests;

/// <summary>
/// <see cref="WatchSessionManager.IsWorking"/>: what <c>/activity</c> reports as
/// a busy Watch, so Doorman never stops the container under a viewer whose video
/// is still being made safe - and does stop it once every session has finished.
/// </summary>
public sealed class WhenAskingWhetherAnyWatchSessionIsWorking : IDisposable
{
    private readonly Harness _harness = new();
    private readonly WatchSessionManager _manager;
    private readonly bool _beforeAny;
    private readonly bool _whileFetching;
    private readonly bool _onceComplete;

    public WhenAskingWhetherAnyWatchSessionIsWorking()
    {
        _manager = _harness.Manager();
        _beforeAny = _manager.IsWorking;

        var fetch = _harness.Source.Hold = new Gate();
        _manager.Heartbeat(Harness.Video, 0.0);
        fetch.WaitUntilEntered();
        _whileFetching = _manager.IsWorking;
        fetch.Release();

        Waits.Until(() => _manager.Find(Harness.Video)!.State == WatchState.Complete);
        _onceComplete = _manager.IsWorking;
    }

    public void Dispose()
    {
        _manager.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _harness.Dispose();
    }

    [Fact]
    public void IsNotWorkingWithNoSessions() => _beforeAny.ShouldBeFalse();

    [Fact]
    public void IsWorkingWhileASessionFetches() => _whileFetching.ShouldBeTrue();

    /// <summary>A complete session is retained for 30 minutes but uses no GPU.</summary>
    [Fact]
    public void IsNotWorkingOnceTheSessionIsComplete() => _onceComplete.ShouldBeFalse();

    [Fact]
    public void StillHoldsTheCompleteSession() => _manager.Count.ShouldBe(1);
}

/// <summary>
/// A working session nobody has heartbeated for the idle timeout is as good as
/// gone - the next sweep or heartbeat cancels it - so it does not count, even
/// before the sweeper reaches it.
/// </summary>
public sealed class WhenAWorkingSessionHasGoneIdle : IDisposable
{
    private readonly Harness _harness = new();
    private readonly WatchSessionManager _manager;
    private readonly bool _justShort;
    private readonly bool _atTimeout;

    public WhenAWorkingSessionHasGoneIdle()
    {
        var second = _harness.Engine.Hold(1);
        _manager = _harness.Manager();
        _manager.Heartbeat(Harness.Video, 0.0);
        second.WaitUntilEntered();

        _harness.Time.SetUtcNow(Harness.Epoch + TimeSpan.FromMinutes(2) - TimeSpan.FromSeconds(1));
        _justShort = _manager.IsWorking;

        _harness.Time.SetUtcNow(Harness.Epoch + TimeSpan.FromMinutes(2));
        _atTimeout = _manager.IsWorking;
        second.Release();
    }

    public void Dispose()
    {
        _manager.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _harness.Dispose();
    }

    [Fact]
    public void IsWorkingJustShortOfTheTimeout() => _justShort.ShouldBeTrue();

    [Fact]
    public void IsNotWorkingAtTheTimeout() => _atTimeout.ShouldBeFalse();
}
