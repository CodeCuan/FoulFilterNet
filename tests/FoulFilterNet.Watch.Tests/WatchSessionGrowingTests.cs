using FoulFilterNet.Domain;
using FoulFilterNet.Transcription;
using FoulFilterNet.Watch;

namespace FoulFilterNet.Watch.Tests;

/// <summary>
/// A harness over <see cref="HeadStartVideo"/> whose engine can read the
/// analysis WAV while it is written (L01): yt-dlp claims 200 s, the finished
/// WAV holds 200.4 s, and the test says how much is on disk.
/// </summary>
internal static class GrowingHarness
{
    public const double Claimed = 200.0;

    public static Harness Create(double written = 120.0)
    {
        var harness = new Harness(HeadStartVideo.Script) { Growing = true };
        harness.Source.DurationSeconds = Claimed;
        harness.BadWords.List = HeadStartVideo.BadWords;
        harness.Engine.WrittenSeconds = written;
        return harness;
    }

    public static IReadOnlyList<Hit> BatchHits =>
        HeadStartVideo.Script.BatchHits(HeadStartVideo.BadWords);

    /// <summary>The analysis WAV the session asked for, in its scratch directory.</summary>
    public static string Wav(Harness harness) =>
        Path.Combine(harness.Source.Directories.Single(), WatchSession.AnalysisWavName);

    /// <summary>Long enough for a session that polls the WAV to have looked several times.</summary>
    public static void LetItPoll() => Thread.Sleep(WatchSession.GrowthPollInterval * 4);
}

public class WhenCheckingTheGrowingHarness
{
    [Fact]
    public void PlansNineWindowsForTheClaimedDuration() =>
        TranscriptionWindows.Plan(GrowingHarness.Claimed).Count.ShouldBe(9);

    [Fact]
    public void PlansTheClaimedDurationsLastWindowsDifferently() =>
        TranscriptionWindows
            .Plan(GrowingHarness.Claimed)[8]
            .ShouldNotBe(HeadStartVideo.Script.Plan[8]);

    [Fact]
    public void LetsTwoMinutesWrittenFixFourWindows() =>
        TranscriptionWindows.HearableWhileWriting(120.0, GrowingHarness.Claimed).ShouldBe(4);

    [Fact]
    public void LetsTheClaimFixNoMoreThanSeven() =>
        TranscriptionWindows.HearableWhileWriting(200.0, GrowingHarness.Claimed).ShouldBe(7);

    [Fact]
    public void HoldsHundredAndFiftySecondsInWindowSix() =>
        TranscriptionWindows
            .Plan(GrowingHarness.Claimed)[6]
            .ShouldSatisfyAllConditions(
                w => w.KeepFrom.ShouldBeLessThanOrEqualTo(150.0),
                w => w.KeepTo.ShouldBeGreaterThan(150.0)
            );
}

public sealed class WhenALongVideoIsHeardWhileItConverts : IDisposable
{
    private readonly Harness _harness = GrowingHarness.Create();
    private readonly WatchSession _session;
    private readonly WatchSnapshot _whileConverting;
    private readonly WatchSnapshot _complete;

    public WhenALongVideoIsHeardWhileItConverts()
    {
        var whole = _harness.Preparer.Hold = new Gate();
        _session = _harness.Session();
        _session.Start();

        whole.WaitUntilEntered();
        Waits.Until(() => _session.Snapshot().WindowsDone == 4);
        GrowingHarness.LetItPoll();
        _whileConverting = _session.Snapshot();
        whole.Release();

        Waits.On(_session.Completion);
        _complete = _session.Snapshot();
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void ConvertsTheFetchedAudioIntoTheSessionsScratch() =>
        _harness.Preparer.GrowingRequests.ShouldBe([
            (_harness.Source.AudioPaths.Single(), GrowingHarness.Wav(_harness)),
        ]);

    [Fact]
    public void ConvertsOnlyOnce() =>
        (_harness.Preparer.GrowingCalls, _harness.Preparer.Calls).ShouldBe((1, 0));

    [Fact]
    public void PlansTheGrowingWavForTheClaimedDuration() =>
        _harness.Engine.GrowingPlanned.ShouldBe([GrowingHarness.Claimed]);

    [Fact]
    public void IsTranscribingWhileTheFileConverts() =>
        _whileConverting.State.ShouldBe(WatchState.Transcribing);

    [Fact]
    public void HearsTheWrittenFixedWindowsInOrder() =>
        _harness.Engine.HeardWhileConverting.ShouldBe([0, 1, 2, 3]);

    [Fact]
    public void HearsNothingNotYetWritten() => _whileConverting.WindowsDone.ShouldBe(4);

    [Fact]
    public void HearsTheRestFromTheFinishedFile() =>
        _harness.Engine.HeardFromWhole.ShouldBe([4, 5, 6, 7, 8]);

    [Fact]
    public void NeverHearsAWindowTwice() => _harness.Engine.Requested.ShouldBeUnique();

    [Fact]
    public void CoversTheFixedSharesBeforeTheFileIsFinished() =>
        _whileConverting.Coverage.Intervals.ShouldBe([new CoverageInterval(0.0, 90.0)]);

    [Fact]
    public void ServesTheirHitsBeforeTheFileIsFinished() =>
        _whileConverting.Analysis!.Hits.Select(h => h.Phrase).ShouldBe(["damn", "shit", "crap"]);

    [Fact]
    public void ShowsTheClaimedDurationUntilTheFileIsFinished() =>
        _whileConverting.DurationSeconds.ShouldBe(GrowingHarness.Claimed);

    [Fact]
    public void PlansTheClaimedDurationUntilTheFileIsFinished() =>
        _whileConverting.WindowsTotal.ShouldBe(9);

    [Fact]
    public void OpensTheGrowingWavThenTheFinishedOne() =>
        _harness
            .Engine.Opened.Select(o => o.Wav)
            .ShouldBe([GrowingHarness.Wav(_harness), GrowingHarness.Wav(_harness)]);

    [Fact]
    public void OpensTheGrowingWavFirst() =>
        _harness.Engine.Audios.First().IsGrowing.ShouldBeTrue();

    [Fact]
    public void OpensBothAtHighPriority() =>
        _harness.Engine.Opened.ShouldAllBe(o => o.Priority == InferencePriority.High);

    [Fact]
    public void OpensTheGrowingWavOnlyOnceTheModelIsWarm() =>
        _harness.Engine.WarmWhenOpened.ShouldAllBe(warm => warm);

    [Fact]
    public void Completes() => _complete.State.ShouldBe(WatchState.Complete);

    [Fact]
    public void FindsTheBatchPipelinesHits() =>
        _complete.Analysis!.Hits.ShouldBe(GrowingHarness.BatchHits);

    [Fact]
    public void SavesExactlyTheBatchTranscript()
    {
        var saved = _harness.Store.Saves.Single().Transcript;
        saved.Words.ShouldBe(HeadStartVideo.Script.Batch().Words);
        saved.Segments.ShouldBe(HeadStartVideo.Script.Batch().Segments);
    }

    [Fact]
    public void EndsWithTheFinishedFilesDuration() =>
        _complete.DurationSeconds.ShouldBe(HeadStartVideo.Duration);

    [Fact]
    public void EndsWithTheFinishedFilesPlan() =>
        (_complete.WindowsDone, _complete.WindowsTotal).ShouldBe((9, 9));

    [Fact]
    public void CountsTheReplanAsOneRevision() => _complete.Revision.ShouldBe(4 + 1 + 5);

    [Fact]
    public void CoversTheWholeFile() => _complete.Coverage.IsComplete.ShouldBeTrue();

    [Fact]
    public void DeletesTheWav() => _harness.EveryPreparedWavIsDeleted.ShouldBeTrue();

    [Fact]
    public void ClosesBothAudios() =>
        (_harness.Engine.Audios.Count, _harness.EveryAudioIsDisposed).ShouldBe((2, true));

    [Fact]
    public void LeavesNoScratchBehind() => _harness.ScratchIsEmpty.ShouldBeTrue();

    [Fact]
    public void WarmsTheModelOnce() => _harness.Engine.WarmUps.ShouldBe(1);
}

/// <summary>
/// The case L01 is for: a viewer who starts well past the start. Nothing is
/// heard while their window is unwritten; once it is written and fixed, it is
/// heard first, while the file is still converting.
/// </summary>
public sealed class WhenTheViewerStartsPastWhatIsWritten : IDisposable
{
    private readonly Harness _harness = GrowingHarness.Create(written: 120.0);
    private readonly WatchSession _session;
    private readonly WatchSnapshot _beforeItIsWritten;
    private readonly WatchSnapshot _whileConverting;

    public WhenTheViewerStartsPastWhatIsWritten()
    {
        var whole = _harness.Preparer.Hold = new Gate();
        _session = _harness.Session();
        _session.RecordHeartbeat(150.0);
        _session.Start();

        whole.WaitUntilEntered();
        Waits.Until(() => _harness.Engine.Audios.Count == 1);
        GrowingHarness.LetItPoll();
        _beforeItIsWritten = _session.Snapshot();

        _harness.Engine.WrittenSeconds = 190.0;
        Waits.Until(() => _session.Snapshot().WindowsDone == 7);
        GrowingHarness.LetItPoll();
        _whileConverting = _session.Snapshot();
        whole.Release();

        Waits.On(_session.Completion);
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void HearsNothingWhileTheViewersWindowIsUnwritten() =>
        _beforeItIsWritten.WindowsDone.ShouldBe(0);

    [Fact]
    public void KeepsPreparingUntilThen() =>
        _beforeItIsWritten.State.ShouldBe(WatchState.Preparing);

    [Fact]
    public void ServesNoAnalysisUntilThen() => _beforeItIsWritten.Analysis.ShouldBeNull();

    [Fact]
    public void StartsAtThePlayheadOnceItIsWritten() =>
        _harness.Engine.HeardWhileConverting.First().ShouldBe(6);

    [Fact]
    public void ThenWrapsBackThroughWhatIsWritten() =>
        _harness.Engine.HeardWhileConverting.ShouldBe([6, 5, 4, 3, 2, 1, 0]);

    [Fact]
    public void IsTranscribingWhileTheFileConverts() =>
        _whileConverting.State.ShouldBe(WatchState.Transcribing);

    [Fact]
    public void CoversThePlayheadBeforeTheFileIsFinished() =>
        _whileConverting.Coverage.Contains(150.0, 150.0).ShouldBeTrue();

    [Fact]
    public void HearsOnlyTheLastTwoFromTheFinishedFile() =>
        _harness.Engine.HeardFromWhole.ShouldBe([7, 8]);

    [Fact]
    public void FindsTheBatchPipelinesHits() =>
        _session.Snapshot().Analysis!.Hits.ShouldBe(GrowingHarness.BatchHits);

    [Fact]
    public void CountsTheReplanAsOneRevision() => _session.Snapshot().Revision.ShouldBe(7 + 1 + 2);
}

public sealed class WhenTheViewerSeeksPastWhatIsWritten : IDisposable
{
    private readonly Harness _harness = GrowingHarness.Create(written: 120.0);
    private readonly WatchSession _session;
    private readonly WatchSnapshot _afterTheSeek;

    public WhenTheViewerSeeksPastWhatIsWritten()
    {
        var whole = _harness.Preparer.Hold = new Gate();
        var secondWindow = _harness.Engine.Hold(1);
        _session = _harness.Session();
        _session.Start();

        secondWindow.WaitUntilEntered();
        _session.RecordHeartbeat(150.0);
        secondWindow.Release();
        Waits.Until(() => _session.Snapshot().WindowsDone == 2);
        GrowingHarness.LetItPoll();
        _afterTheSeek = _session.Snapshot();

        _harness.Engine.WrittenSeconds = 190.0;
        Waits.Until(() => _session.Snapshot().WindowsDone == 7);
        whole.Release();

        Waits.On(_session.Completion);
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void FinishesTheWindowInFlightThenWaits() => _afterTheSeek.WindowsDone.ShouldBe(2);

    [Fact]
    public void StaysTranscribingWhileItWaits() =>
        _afterTheSeek.State.ShouldBe(WatchState.Transcribing);

    [Fact]
    public void HearsThePlayheadsWindowFirstOnceItIsWritten() =>
        _harness.Engine.HeardWhileConverting.Skip(2).First().ShouldBe(6);

    [Fact]
    public void StillFindsTheBatchPipelinesHits() =>
        _session.Snapshot().Analysis!.Hits.ShouldBe(GrowingHarness.BatchHits);
}

public sealed class WhenTheFileIsFinishedMidwayThroughAWindow : IDisposable
{
    private readonly Harness _harness = GrowingHarness.Create();
    private readonly WatchSession _session;

    public WhenTheFileIsFinishedMidwayThroughAWindow()
    {
        var whole = _harness.Preparer.Hold = new Gate();
        var secondWindow = _harness.Engine.Hold(1);
        _session = _harness.Session();
        _session.Start();

        secondWindow.WaitUntilEntered();
        whole.Release();
        GrowingHarness.LetItPoll();
        secondWindow.Release();

        Waits.On(_session.Completion);
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void StopsHearingTheGrowingWavAfterTheWindowInFlight() =>
        _harness.Engine.HeardWhileConverting.ShouldBe([0, 1]);

    [Fact]
    public void HearsTheRestFromTheFinishedFile() =>
        _harness.Engine.HeardFromWhole.ShouldBe([2, 3, 4, 5, 6, 7, 8]);

    [Fact]
    public void FindsTheBatchPipelinesHits() =>
        _session.Snapshot().Analysis!.Hits.ShouldBe(GrowingHarness.BatchHits);

    [Fact]
    public void DeletesEverything() =>
        (_harness.EveryPreparedWavIsDeleted, _harness.ScratchIsEmpty).ShouldBe((true, true));
}

public sealed class WhenTheWavsHeaderIsNotOnDiskAtFirst : IDisposable
{
    private readonly Harness _harness = GrowingHarness.Create();
    private readonly WatchSession _session;

    public WhenTheWavsHeaderIsNotOnDiskAtFirst()
    {
        _harness.Engine.NotYetOpens = 3;
        var whole = _harness.Preparer.Hold = new Gate();
        _session = _harness.Session();
        _session.Start();

        Waits.Until(() => _session.Snapshot().WindowsDone == 4);
        whole.Release();
        Waits.On(_session.Completion);
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void AsksAgainUntilItIsThere() => _harness.Engine.GrowingOpens.ShouldBe(4);

    [Fact]
    public void ThenHearsWhatIsWritten() =>
        _harness.Engine.HeardWhileConverting.ShouldBe([0, 1, 2, 3]);

    [Fact]
    public void Completes() => _session.State.ShouldBe(WatchState.Complete);
}

public sealed class WhenTheConversionEndsBeforeTheHeaderIsSeen : IDisposable
{
    private readonly Harness _harness = GrowingHarness.Create();
    private readonly WatchSession _session;

    public WhenTheConversionEndsBeforeTheHeaderIsSeen()
    {
        _harness.Engine.NotYetOpens = int.MaxValue;
        _session = Harness.Run(_harness.Session());
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void Completes() => _session.State.ShouldBe(WatchState.Complete);

    [Fact]
    public void OpensOnlyTheFinishedFile() => _harness.Engine.Opened.Count.ShouldBe(1);

    [Fact]
    public void HearsEverythingFromIt() =>
        _harness.Engine.HeardFromWhole.ShouldBe([0, 1, 2, 3, 4, 5, 6, 7, 8]);

    [Fact]
    public void FindsTheBatchPipelinesHits() =>
        _session.Snapshot().Analysis!.Hits.ShouldBe(GrowingHarness.BatchHits);
}

public sealed class WhenYtDlpGivesNoDuration : IDisposable
{
    private readonly Harness _harness = GrowingHarness.Create();
    private readonly WatchSession _session;

    public WhenYtDlpGivesNoDuration()
    {
        _harness.Source.DurationSeconds = null;
        _session = Harness.Run(_harness.Session());
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void ConvertsTheWholeFileFirst() =>
        (_harness.Preparer.Calls, _harness.Preparer.GrowingCalls).ShouldBe((1, 0));

    [Fact]
    public void OpensOnlyTheFinishedFile() => _harness.Engine.Opened.Count.ShouldBe(1);

    [Fact]
    public void FindsTheBatchPipelinesHits() =>
        _session.Snapshot().Analysis!.Hits.ShouldBe(GrowingHarness.BatchHits);
}

public sealed class WhenTheClaimedDurationFixesNoWindow : IDisposable
{
    private readonly Harness _harness = GrowingHarness.Create();

    public WhenTheClaimedDurationFixesNoWindow()
    {
        _harness.Source.DurationSeconds = 50.0;
        Harness.Run(_harness.Session()).State.ShouldBe(WatchState.Complete);
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void ConvertsTheWholeFileFirst() => _harness.Preparer.GrowingCalls.ShouldBe(0);

    [Fact]
    public void OpensOnlyTheFinishedFile() => _harness.Engine.Opened.Count.ShouldBe(1);
}

public sealed class WhenThePreparerCannotWriteAGrowingWav : IDisposable
{
    private readonly Harness _harness = GrowingHarness.Create();
    private readonly WatchSession _session;

    public WhenThePreparerCannotWriteAGrowingWav()
    {
        _harness.AudioPreparer = new WholeFileOnlyPreparer(_harness.Preparer);
        _session = Harness.Run(_harness.Session());
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void ConvertsTheWholeFileFirst() => _harness.Preparer.GrowingCalls.ShouldBe(0);

    [Fact]
    public void HearsEverythingFromTheFinishedFile() =>
        _harness.Engine.HeardFromWhole.ShouldBe([0, 1, 2, 3, 4, 5, 6, 7, 8]);

    [Fact]
    public void Completes() => _session.State.ShouldBe(WatchState.Complete);
}

public sealed class WhenTheEngineCannotOpenAGrowingWav : IDisposable
{
    private readonly Harness _harness = GrowingHarness.Create();
    private readonly WatchSession _session;

    public WhenTheEngineCannotOpenAGrowingWav()
    {
        _harness.Growing = false;
        _session = Harness.Run(_harness.Session());
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void ConvertsTheWholeFileFirst() =>
        (_harness.Preparer.Calls, _harness.Preparer.GrowingCalls).ShouldBe((1, 0));

    [Fact]
    public void HearsEverythingFromTheFinishedFile() =>
        _harness.Engine.HeardFromWhole.ShouldBe([0, 1, 2, 3, 4, 5, 6, 7, 8]);
}

public sealed class WhenCancelledWhileHearingTheGrowingWav : IDisposable
{
    private readonly Harness _harness = GrowingHarness.Create();
    private readonly WatchSession _session;

    public WhenCancelledWhileHearingTheGrowingWav()
    {
        var whole = _harness.Preparer.Hold = new Gate();
        var thirdWindow = _harness.Engine.Hold(2);
        _session = _harness.Session();
        _session.Start();

        whole.WaitUntilEntered();
        thirdWindow.WaitUntilEntered();
        _session.Cancel();

        Waits.On(_session.Completion);
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void EndsCancelled() => _session.State.ShouldBe(WatchState.Cancelled);

    [Fact]
    public void AbandonsTheWindowInFlight() => _harness.Engine.Abandoned.ShouldBe([2]);

    [Fact]
    public void StopsTheConversion() =>
        _harness.Preparer.WholeToken.IsCancellationRequested.ShouldBeTrue();

    [Fact]
    public void NeverOpensTheFinishedFile() => _harness.Engine.Opened.Count.ShouldBe(1);

    [Fact]
    public void ClosesTheGrowingWav() => _harness.EveryAudioIsDisposed.ShouldBeTrue();

    [Fact]
    public void DeletesTheWav() => _harness.EveryPreparedWavIsDeleted.ShouldBeTrue();

    [Fact]
    public void LeavesNoScratchBehind() => _harness.ScratchIsEmpty.ShouldBeTrue();
}

public sealed class WhenCancelledWhileWaitingForThePlayheadToBeWritten : IDisposable
{
    private readonly Harness _harness = GrowingHarness.Create(written: 0.0);
    private readonly WatchSession _session;

    public WhenCancelledWhileWaitingForThePlayheadToBeWritten()
    {
        _harness.Preparer.Hold = new Gate();
        _session = _harness.Session();
        _session.Start();

        Waits.Until(() => _harness.Engine.Audios.Count == 1);
        GrowingHarness.LetItPoll();
        _session.Cancel();

        Waits.On(_session.Completion);
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void EndsCancelled() => _session.State.ShouldBe(WatchState.Cancelled);

    [Fact]
    public void HeardNothing() => _harness.Engine.Requested.ShouldBeEmpty();

    [Fact]
    public void StopsTheConversion() =>
        _harness.Preparer.WholeToken.IsCancellationRequested.ShouldBeTrue();

    [Fact]
    public void ClosesTheGrowingWav() => _harness.EveryAudioIsDisposed.ShouldBeTrue();

    [Fact]
    public void DeletesTheWav() => _harness.EveryPreparedWavIsDeleted.ShouldBeTrue();

    [Fact]
    public void LeavesNoScratchBehind() => _harness.ScratchIsEmpty.ShouldBeTrue();
}

public sealed class WhenTheConversionFailsWhileItIsHeard : IDisposable
{
    private readonly Harness _harness = GrowingHarness.Create();
    private readonly WatchSnapshot _snapshot;

    public WhenTheConversionFailsWhileItIsHeard()
    {
        var whole = _harness.Preparer.Hold = new Gate();
        _harness.Preparer.Failure = new InvalidOperationException("Disk full.");
        var session = _harness.Session();
        session.Start();

        whole.WaitUntilEntered();
        Waits.Until(() => session.Snapshot().WindowsDone == 4);
        whole.Release();

        Waits.On(session.Completion);
        _snapshot = session.Snapshot();
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void Fails() => _snapshot.State.ShouldBe(WatchState.Failed);

    [Fact]
    public void GivesTheConversionsReason() => _snapshot.Reason.ShouldBe("Disk full.");

    [Fact]
    public void KeepsWhatItHeard() => _snapshot.WindowsDone.ShouldBe(4);

    [Fact]
    public void ClosesTheGrowingWav() => _harness.EveryAudioIsDisposed.ShouldBeTrue();

    [Fact]
    public void DeletesTheWav() => _harness.EveryPreparedWavIsDeleted.ShouldBeTrue();

    [Fact]
    public void LeavesNoScratchBehind() => _harness.ScratchIsEmpty.ShouldBeTrue();

    [Fact]
    public void SavesNothing() => _harness.Store.Saves.ShouldBeEmpty();
}

public sealed class WhenTheEngineFailsWhileTheFileConverts : IDisposable
{
    private readonly Harness _harness = GrowingHarness.Create();
    private readonly WatchSnapshot _snapshot;

    public WhenTheEngineFailsWhileTheFileConverts()
    {
        _harness.Engine.FailOnWindow = 1;
        _harness.Preparer.Hold = new Gate();
        _snapshot = Harness.Run(_harness.Session()).Snapshot();
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void FailsOnTheGrowingWavsWindow() =>
        _harness.Engine.HeardWhileConverting.ShouldBe([0, 1]);

    [Fact]
    public void GivesTheEnginesReason() => _snapshot.Reason.ShouldBe("The GPU fell over.");

    [Fact]
    public void Fails() => _snapshot.State.ShouldBe(WatchState.Failed);

    [Fact]
    public void StopsTheConversion() =>
        _harness.Preparer.WholeToken.IsCancellationRequested.ShouldBeTrue();

    [Fact]
    public void DeletesEverything() =>
        (
            _harness.EveryPreparedWavIsDeleted,
            _harness.ScratchIsEmpty,
            _harness.EveryAudioIsDisposed
        ).ShouldBe((true, true, true));
}
