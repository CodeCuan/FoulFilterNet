using FoulFilterNet.Domain;
using FoulFilterNet.Domain.Abstractions;
using FoulFilterNet.Transcription;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace FoulFilterNet.Pipeline.Tests;

/// <summary>
/// An engine with no GPU behind it, under the real <see cref="WhisperTranscriber"/>:
/// every window hears one word in the middle of its share, each window takes
/// <see cref="WindowSeconds"/> on the fake clock, and it can be told to cancel
/// the job as a window starts.
/// </summary>
internal sealed class CountingEngine(FakeTimeProvider clock, double durationSeconds)
    : IWhisperEngine,
        IHearingKey
{
    public const double WindowSeconds = 100.0;

    public string HearingKey { get; set; } = "model=large-v3-turbo";

    /// <summary>Every window heard, by pass offset and index, across runs.</summary>
    public List<(double Offset, int Index)> Heard { get; } = [];

    /// <summary>Called as each window starts, before it is heard.</summary>
    public Action<int>? OnWindow { get; set; }

    private readonly Dictionary<string, double> _offsets = [];

    /// <summary>Tells the engine which offset the next opened file was padded by.</summary>
    public void Padded(string path, double offset) => _offsets[path] = offset;

    public Task<IAnalysisAudio> OpenAsync(
        string wavPath,
        InferencePriority priority = InferencePriority.Normal,
        CancellationToken cancellationToken = default
    )
    {
        var offset = _offsets[wavPath];
        return Task.FromResult<IAnalysisAudio>(
            new Audio(this, clock, durationSeconds + offset, offset)
        );
    }

    public Task WarmUpAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public ValueTask ReleaseAsync() => ValueTask.CompletedTask;

    private sealed class Audio(
        CountingEngine engine,
        FakeTimeProvider clock,
        double duration,
        double offset
    ) : IAnalysisAudio
    {
        public double DurationSeconds => duration;

        public IReadOnlyList<TranscriptionWindow> Windows { get; } =
            TranscriptionWindows.Plan(duration);

        public Task<TranscriptionResult> TranscribeWindowAsync(
            int index,
            CancellationToken cancellationToken = default
        )
        {
            engine.OnWindow?.Invoke(index);
            cancellationToken.ThrowIfCancellationRequested();

            engine.Heard.Add((offset, index));
            clock.Advance(TimeSpan.FromSeconds(WindowSeconds));

            // A third of a second in, so the saved times are not round numbers.
            var at = 12.0 + (index / 3.0);
            return Task.FromResult(
                new TranscriptionResult(
                    [new Segment(at, at + 0.4, $"window {index} at {offset}")],
                    [new Word($"w{index}o{offset}", at, at + 0.4)]
                )
            );
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

/// <summary>The pipeline over the counting engine and a real transcriber.</summary>
internal static class ResumeRig
{
    /// <summary>Four windows: 0-28, 22-50, 44-72, 62-90.</summary>
    public const double Duration = 90.0;

    public static CountingEngine Wire(PipelineHarness harness)
    {
        var clock = new FakeTimeProvider();
        var engine = new CountingEngine(clock, Duration);
        var scratch = Path.Combine(harness.ScratchDirectory, "analysis");
        var made = 0;

        harness
            .AudioPreparer.PadStartAsync(
                Arg.Any<string>(),
                Arg.Any<double>(),
                Arg.Any<CancellationToken>()
            )
            .Returns(call =>
            {
                Directory.CreateDirectory(scratch);
                var path = Path.Combine(scratch, $"{++made}.wav");
                File.WriteAllText(path, "riff");
                engine.Padded(path, (double)call[1]);
                return Task.FromResult(path);
            });

        harness.RealTranscriber = new WhisperTranscriber(engine, harness.AudioPreparer);
        harness.TimeProvider = clock;
        harness.Render = false;
        return engine;
    }

    public static string WindowsFolder(PipelineHarness harness) =>
        Path.Combine(harness.TranscriptDirectory, WindowStore.FolderName);

    public static bool AnyWindowsLeft(PipelineHarness harness) =>
        Directory.Exists(WindowsFolder(harness))
        && Directory.EnumerateFiles(WindowsFolder(harness), "*", SearchOption.AllDirectories).Any();
}

/// <summary>
/// L02's acceptance test: a long job cancelled mid-file and run again hears
/// only the windows it had not heard, and saves the transcript an
/// uninterrupted run saves.
/// </summary>
public sealed class WhenATranscriptionCancelledMidFileIsRunAgain : IDisposable
{
    private readonly PipelineHarness _harness = new();
    private readonly PipelineHarness _uninterrupted = new();
    private readonly CountingEngine _engine;
    private readonly Exception _cancelled;
    private readonly bool _windowsSavedWhenCancelled;
    private readonly List<int> _heardBeforeCancel;
    private readonly List<JobProgress> _rerunProgress;
    private readonly JobSummary _rerun;

    public WhenATranscriptionCancelledMidFileIsRunAgain()
    {
        _engine = ResumeRig.Wire(_harness);
        _engine.OnWindow = index =>
        {
            if (index == 2)
            {
                _harness.Cancel();
            }
        };
        _cancelled = _harness.RunExpectingFailure();
        _heardBeforeCancel = [.. _engine.Heard.Select(h => h.Index)];
        _windowsSavedWhenCancelled = ResumeRig.AnyWindowsLeft(_harness);

        _engine.OnWindow = null;
        _engine.Heard.Clear();
        _harness.Rearm();
        _rerun = _harness.Run();
        _rerunProgress = [.. _harness.Checkpoints];

        ResumeRig.Wire(_uninterrupted);
        _uninterrupted.Run();
    }

    public void Dispose()
    {
        _harness.Dispose();
        _uninterrupted.Dispose();
    }

    [Fact]
    public void WasCancelled() => _cancelled.ShouldBeOfType<JobCancelledException>();

    [Fact]
    public void HadHeardTheFirstTwoWindowsWhenCancelled() => _heardBeforeCancel.ShouldBe([0, 1]);

    [Fact]
    public void HadSavedThemWhenCancelled() => _windowsSavedWhenCancelled.ShouldBeTrue();

    [Fact]
    public void HearsOnlyTheMissingWindowsWhenRunAgain() =>
        _engine.Heard.Select(h => h.Index).ShouldBe([2, 3]);

    [Fact]
    public void SavesTheWordsAnUninterruptedRunSaves() =>
        _harness.SavedTranscript()!.Words.ShouldBe(_uninterrupted.SavedTranscript()!.Words);

    [Fact]
    public void SavesTheSegmentsAnUninterruptedRunSaves() =>
        _harness.SavedTranscript()!.Segments.ShouldBe(_uninterrupted.SavedTranscript()!.Segments);

    [Fact]
    public void SavesEveryWindowsWords() => _harness.SavedTranscript()!.Words.Count.ShouldBe(4);

    [Fact]
    public void DeletesTheSavedWindowsOnceTheTranscriptIsSaved() =>
        ResumeRig.AnyWindowsLeft(_harness).ShouldBeFalse();

    [Fact]
    public void SaysWhereItResumed() =>
        _rerunProgress.ShouldContain(p =>
            p.Stage == "transcribing"
            && p.Percent == 22
            && p.Detail == "Resuming: 2 of 4 windows already heard"
        );

    /// <remarks>The estimate comes only from windows heard in this run, not the resumed ones.</remarks>
    [Fact]
    public void EstimatesFromTheWindowsItHeardItself() =>
        _rerunProgress.ShouldContain(p =>
            p.Percent == 31 && p.Detail == "Window 3 of 4 heard, about 2 min left"
        );

    /// <remarks>Resume from saved windows is not Resume from a saved transcript.</remarks>
    [Fact]
    public void DoesNotClaimToHaveUsedACachedTranscript() =>
        _rerun.UsedCachedTranscript.ShouldBeFalse();
}

/// <summary>
/// A window heard under one configuration is not resumed under another: a
/// changed model or Priority Word Pass tuning hears the file from the start.
/// </summary>
public sealed class WhenTheConfigurationChangesBetweenRuns : IDisposable
{
    private readonly PipelineHarness _harness = new();
    private readonly CountingEngine _engine;

    public WhenTheConfigurationChangesBetweenRuns()
    {
        _engine = ResumeRig.Wire(_harness);
        _engine.OnWindow = index =>
        {
            if (index == 2)
            {
                _harness.Cancel();
            }
        };
        _harness.RunExpectingFailure();

        _engine.OnWindow = null;
        _engine.Heard.Clear();
        _engine.HearingKey = "model=large-v3-turbo;priority=on;sub=6/2.5";
        _harness.Rearm();
        _harness.Run();
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void HearsEveryWindowAgain() =>
        _engine.Heard.Select(h => h.Index).ShouldBe([0, 1, 2, 3]);

    [Fact]
    public void SaysNothingAboutResuming() =>
        _harness.Checkpoints.ShouldNotContain(p =>
            p.Detail.StartsWith("Resuming", StringComparison.Ordinal)
        );

    [Fact]
    public void StillCleansUpAfterItself() => ResumeRig.AnyWindowsLeft(_harness).ShouldBeFalse();
}

/// <summary>
/// The transcribing stage reports after every window, between 5% and 40%,
/// with "window i of n" and the time left at the average pace so far.
/// </summary>
public sealed class WhenALongFileIsTranscribedWindowByWindow : IDisposable
{
    private readonly PipelineHarness _harness = new();
    private readonly IReadOnlyList<JobProgress> _transcribing;

    public WhenALongFileIsTranscribedWindowByWindow()
    {
        ResumeRig.Wire(_harness);
        _harness.Run();
        _transcribing = [.. _harness.Checkpoints.Where(p => p.Stage == "transcribing")];
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void WalksTheTranscribingBandWindowByWindow() =>
        _transcribing.Select(p => p.Percent).ShouldBe([5, 5, 13, 22, 31, 40, 40]);

    [Fact]
    public void SaysHowManyWindowsItWillHear() =>
        _transcribing[1].Detail.ShouldBe("Hearing 4 windows");

    [Fact]
    public void SaysWhichWindowItHasHeardAndHowLongIsLeft() =>
        _transcribing[2].Detail.ShouldBe("Window 1 of 4 heard, about 5 min left");

    [Fact]
    public void SaysNothingIsLeftAfterTheLastWindow() =>
        _transcribing[5].Detail.ShouldBe("Window 4 of 4 heard");

    [Fact]
    public void StillReportsTheSegmentCountAtForty() =>
        _transcribing[^1].Detail.ShouldContain("4 segments");
}

/// <summary>
/// With a Rescan the first pass's estimate counts the second pass too, and the
/// second pass reports in its own band, after the 42% checkpoint, and resumes
/// as the first does.
/// </summary>
public sealed class WhenALongFileIsRescanned : IDisposable
{
    private readonly PipelineHarness _harness = new();
    private readonly CountingEngine _engine;
    private readonly IReadOnlyList<JobProgress> _transcribing;

    public WhenALongFileIsRescanned()
    {
        _engine = ResumeRig.Wire(_harness);
        _harness.Rescan = true;
        _engine.OnWindow = index =>
        {
            if (_engine.Heard.Count == 5)
            {
                _harness.Cancel();
            }
        };
        _harness.RunExpectingFailure();

        _engine.OnWindow = null;
        _engine.Heard.Clear();
        _harness.Rearm();
        _harness.Run();
        _transcribing = [.. _harness.Checkpoints.Where(p => p.Stage == "transcribing")];
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void ResumesBothPasses() =>
        _engine.Heard.ShouldBe([
            (RescanPass.DefaultOffsetSeconds, 1),
            (RescanPass.DefaultOffsetSeconds, 2),
            (RescanPass.DefaultOffsetSeconds, 3),
        ]);

    [Fact]
    public void ReportsTheRescanWindowsInTheirOwnBand() =>
        _transcribing
            .Where(p => p.Detail.StartsWith("Rescan window", StringComparison.Ordinal))
            .Select(p => p.Percent)
            .ShouldBe([45, 47, 49]);

    [Fact]
    public void SaysWhereTheRescanResumed() =>
        _transcribing.ShouldContain(p =>
            p.Percent == 43 && p.Detail == "Rescan resuming: 1 of 4 windows already heard"
        );

    [Fact]
    public void DeletesBothPassesWindowsOnceTheTranscriptIsSaved() =>
        ResumeRig.AnyWindowsLeft(_harness).ShouldBeFalse();
}

/// <summary>
/// The first pass's estimate, with a Rescan to follow, is for both passes:
/// the time left until the transcript exists, not until the first pass ends.
/// </summary>
public sealed class WhenTheFirstPassOfARescanReportsTimeLeft : IDisposable
{
    private readonly PipelineHarness _harness = new();

    public WhenTheFirstPassOfARescanReportsTimeLeft()
    {
        ResumeRig.Wire(_harness);
        _harness.Rescan = true;
        _harness.Run();
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void CountsTheSecondPassInTheEstimate() =>
        _harness.Checkpoints.ShouldContain(p =>
            p.Percent == 13 && p.Detail == "Window 1 of 4 heard, about 12 min left"
        );
}
