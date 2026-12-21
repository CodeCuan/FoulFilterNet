using FoulFilterNet.Domain;
using FoulFilterNet.Domain.Abstractions;
using NSubstitute;

namespace FoulFilterNet.Transcription.Tests;

/// <summary>
/// What a journal records, kept in memory: the pass it was told about, the
/// windows it handed back as already heard, and every window recorded after.
/// </summary>
internal sealed class MemoryJournal(IReadOnlyDictionary<int, TranscriptionResult>? saved = null)
    : IWindowJournal
{
    public List<WindowPass> Passes { get; } = [];

    public List<(int Index, TranscriptionResult Heard)> Recorded { get; } = [];

    public Task<IReadOnlyDictionary<int, TranscriptionResult>> BeginAsync(
        WindowPass pass,
        CancellationToken cancellationToken = default
    )
    {
        Passes.Add(pass);
        return Task.FromResult(saved ?? new Dictionary<int, TranscriptionResult>());
    }

    public Task RecordAsync(
        int index,
        TranscriptionResult heard,
        CancellationToken cancellationToken = default
    )
    {
        Recorded.Add((index, heard));
        return Task.CompletedTask;
    }
}

/// <summary>An engine that says what it hears with, as the real one does.</summary>
public interface IKeyedEngine : IWhisperEngine, IHearingKey;

/// <summary>
/// L02: a batch transcription tells a journal what it is about to hear, takes
/// back the windows an interrupted run already heard, and hears only the rest,
/// recording each one as it finishes.
/// </summary>
public sealed class WhenTranscribingWithAJournalThatHoldsTheFirstWindows : IDisposable
{
    private readonly TempDirectory _directory = new();
    private readonly IAudioPreparer _audio = Substitute.For<IAudioPreparer>();
    private readonly IKeyedEngine _engine = Substitute.For<IKeyedEngine>();
    private readonly ScriptedAudio _opened;
    private readonly MemoryJournal _journal;
    private readonly TranscriptionResult _returned;
    private readonly TranscriptionResult _uninterrupted;

    public WhenTranscribingWithAJournalThatHoldsTheFirstWindows()
    {
        var converted = Path.Combine(_directory.Path, "analysis.wav");
        File.WriteAllText(converted, "riff");

        // 90 s is four windows; each hears one word in the middle of its share.
        static TranscriptionResult Hear(int index) => ScriptedAudio.Said($"w{index}", 12.0, 12.4);

        _opened = new ScriptedAudio(90.0, Hear);
        _journal = new MemoryJournal(
            new Dictionary<int, TranscriptionResult> { [0] = Hear(0), [1] = Hear(1) }
        );
        _uninterrupted = TranscriptionWindows.Stitch([
            .. _opened.Windows.Select((window, index) => (window, Hear(index))),
        ]);

        _engine.HearingKey.Returns("model=tiny");
        _audio
            .PadStartAsync("book.m4b", 0.0, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(converted));
        _engine
            .OpenAsync(converted, Arg.Any<InferencePriority>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IAnalysisAudio>(_opened));

        _returned = new WhisperTranscriber(_engine, _audio)
            .TranscribeAsync("book.m4b", 0.0, _journal, TestContext.Current.CancellationToken)
            .GetAwaiter()
            .GetResult();

        _opened.Windows.Count.ShouldBe(4);
    }

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void TellsTheJournalAboutOnePass() => _journal.Passes.ShouldHaveSingleItem();

    [Fact]
    public void NamesWhatTheEngineHearsWith() =>
        _journal.Passes[0].HearingKey.ShouldBe("model=tiny");

    [Fact]
    public void NamesThePassesOffset() => _journal.Passes[0].OffsetSeconds.ShouldBe(0.0);

    [Fact]
    public void NamesTheAudiosLength() => _journal.Passes[0].DurationSeconds.ShouldBe(90.0);

    [Fact]
    public void NamesTheWindowPlan() => _journal.Passes[0].Windows.ShouldBe(_opened.Windows);

    [Fact]
    public void HearsOnlyTheWindowsTheJournalDidNotHold() => _opened.Asked.ShouldBe([2, 3]);

    [Fact]
    public void RecordsEachWindowItHeardInOrder() =>
        _journal.Recorded.Select(r => r.Index).ShouldBe([2, 3]);

    [Fact]
    public void RecordsWhatTheWindowHeard() =>
        _journal.Recorded[0].Heard.Words.ShouldHaveSingleItem().Text.ShouldBe("w2");

    [Fact]
    public void GivesTheSameWordsAsAnUninterruptedRun() =>
        _returned.Words.ShouldBe(_uninterrupted.Words);

    [Fact]
    public void GivesTheSameSegmentsAsAnUninterruptedRun() =>
        _returned.Segments.ShouldBe(_uninterrupted.Segments);

    [Fact]
    public void StillClosesTheAudio() => _opened.Disposals.ShouldBe(1);
}

/// <summary>
/// An engine that cannot say what it hears with gives the journal nothing to
/// key saved windows by, so the journal is told so (it may still count
/// windows for progress).
/// </summary>
public sealed class WhenTheEngineCannotNameWhatItHearsWith : IDisposable
{
    private readonly TempDirectory _directory = new();
    private readonly MemoryJournal _journal = new();

    public WhenTheEngineCannotNameWhatItHearsWith()
    {
        var audio = Substitute.For<IAudioPreparer>();
        var engine = Substitute.For<IWhisperEngine>();
        var converted = Path.Combine(_directory.Path, "analysis.wav");
        File.WriteAllText(converted, "riff");

        audio
            .PadStartAsync(Arg.Any<string>(), Arg.Any<double>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(converted));
        engine
            .OpenAsync(converted, Arg.Any<InferencePriority>(), Arg.Any<CancellationToken>())
            .Returns(
                Task.FromResult<IAnalysisAudio>(
                    new ScriptedAudio(8.0, _ => ScriptedAudio.Said("x", 1.0, 1.5))
                )
            );

        new WhisperTranscriber(engine, audio)
            .TranscribeAsync("book.m4b", 0.0, _journal, TestContext.Current.CancellationToken)
            .GetAwaiter()
            .GetResult();
    }

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void GivesTheJournalNoKey() =>
        _journal.Passes.ShouldHaveSingleItem().HearingKey.ShouldBeNull();

    [Fact]
    public void StillRecordsTheWindow() => _journal.Recorded.ShouldHaveSingleItem();
}

/// <summary>
/// The Rescan Pass through a journal: the windows it saves are on the padded
/// timeline the engine heard, and only the stitched result is rebased.
/// </summary>
public sealed class WhenRescanningWithAJournal : IDisposable
{
    private readonly TempDirectory _directory = new();
    private readonly MemoryJournal _journal = new();
    private readonly IAudioPreparer _audio = Substitute.For<IAudioPreparer>();
    private readonly TranscriptionResult _returned;

    public WhenRescanningWithAJournal()
    {
        var engine = Substitute.For<IKeyedEngine>();
        var padded = Path.Combine(_directory.Path, "rescan.wav");
        File.WriteAllText(padded, "riff");

        engine.HearingKey.Returns("model=tiny");
        _audio
            .PadStartAsync(
                "book.m4b",
                RescanPass.DefaultOffsetSeconds,
                Arg.Any<CancellationToken>()
            )
            .Returns(Task.FromResult(padded));
        engine
            .OpenAsync(padded, Arg.Any<InferencePriority>(), Arg.Any<CancellationToken>())
            .Returns(
                Task.FromResult<IAnalysisAudio>(
                    new ScriptedAudio(12.0, _ => ScriptedAudio.Said("damn", 7.41, 7.897))
                )
            );

        _returned = new WhisperTranscriber(engine, _audio)
            .TranscribeAsync(
                "book.m4b",
                RescanPass.DefaultOffsetSeconds,
                _journal,
                TestContext.Current.CancellationToken
            )
            .GetAwaiter()
            .GetResult();
    }

    public void Dispose() => _directory.Dispose();

    [Fact]
    public async Task PadsTheAudioByTheOffset() =>
        await _audio
            .Received(1)
            .PadStartAsync(
                "book.m4b",
                RescanPass.DefaultOffsetSeconds,
                Arg.Any<CancellationToken>()
            );

    [Fact]
    public void NamesTheOffsetInThePass() =>
        _journal
            .Passes.ShouldHaveSingleItem()
            .OffsetSeconds.ShouldBe(RescanPass.DefaultOffsetSeconds);

    [Fact]
    public void RecordsTheWindowOnThePaddedTimeline() =>
        _journal.Recorded.ShouldHaveSingleItem().Heard.Words[0].Start.ShouldBe(7.41);

    [Fact]
    public void RebasesTheResult() =>
        _returned.Words.ShouldHaveSingleItem().Start.ShouldBe(3.41, 0.001);
}

/// <summary>
/// A cancellation mid-file leaves every window already heard recorded, and
/// the window in progress not.
/// </summary>
public sealed class WhenAJournaledTranscriptionIsCancelledMidFile : IDisposable
{
    private readonly TempDirectory _directory = new();
    private readonly MemoryJournal _journal = new();
    private readonly CancellationTokenSource _cancellation = new();

    public WhenAJournaledTranscriptionIsCancelledMidFile()
    {
        var audio = Substitute.For<IAudioPreparer>();
        var engine = Substitute.For<IKeyedEngine>();
        var converted = Path.Combine(_directory.Path, "analysis.wav");
        File.WriteAllText(converted, "riff");

        engine.HearingKey.Returns("model=tiny");
        audio
            .PadStartAsync(Arg.Any<string>(), Arg.Any<double>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(converted));
        engine
            .OpenAsync(converted, Arg.Any<InferencePriority>(), Arg.Any<CancellationToken>())
            .Returns(
                Task.FromResult<IAnalysisAudio>(
                    new ScriptedAudio(
                        90.0,
                        (index, token) =>
                        {
                            if (index == 2)
                            {
                                _cancellation.Cancel();
                                token.ThrowIfCancellationRequested();
                            }

                            return ScriptedAudio.Said($"w{index}", 12.0, 12.4);
                        }
                    )
                )
            );

        Should
            .ThrowAsync<OperationCanceledException>(() =>
                new WhisperTranscriber(engine, audio).TranscribeAsync(
                    "book.m4b",
                    0.0,
                    _journal,
                    _cancellation.Token
                )
            )
            .GetAwaiter()
            .GetResult();
    }

    public void Dispose()
    {
        _cancellation.Dispose();
        _directory.Dispose();
    }

    [Fact]
    public void RecordedTheWindowsHeardBeforeIt() =>
        _journal.Recorded.Select(r => r.Index).ShouldBe([0, 1]);
}

/// <summary>
/// The release policy sits between the pipeline and the transcriber, so it
/// passes the journaled call through untouched.
/// </summary>
public sealed class WhenAJournaledTranscriptionGoesThroughTheReleasePolicy
{
    private readonly JournaledFake _inner = new();
    private readonly MemoryJournal _journal = new();
    private readonly TranscriptionResult _returned;

    public WhenAJournaledTranscriptionGoesThroughTheReleasePolicy()
    {
        _returned = new ReleasePolicyTranscriber(_inner, new TranscriptionOptions())
            .TranscribeAsync("book.m4b", 4.0, _journal, TestContext.Current.CancellationToken)
            .GetAwaiter()
            .GetResult();
    }

    [Fact]
    public void ForwardsTheCall() => _inner.Calls.ShouldBe([("book.m4b", 4.0)]);

    [Fact]
    public void ForwardsTheJournal() => _inner.Journals.ShouldBe([_journal]);

    [Fact]
    public void ReturnsWhatTheInnerTranscriberHeard() => _returned.ShouldBeSameAs(_inner.Heard);

    internal sealed class JournaledFake : ITranscriber, IJournaledTranscriber
    {
        public TranscriptionResult Heard { get; } = ScriptedAudio.Said("x", 1, 2);

        public List<(string, double)> Calls { get; } = [];

        public List<IWindowJournal> Journals { get; } = [];

        public Task<TranscriptionResult> TranscribeAsync(
            string audioPath,
            double offsetSeconds,
            IWindowJournal journal,
            CancellationToken cancellationToken = default
        )
        {
            Calls.Add((audioPath, offsetSeconds));
            Journals.Add(journal);
            return Task.FromResult(Heard);
        }

        public Task<TranscriptionResult> TranscribeAsync(
            string audioPath,
            CancellationToken cancellationToken = default
        ) => throw new InvalidOperationException("plain call");

        public Task<TranscriptionResult> TranscribeShiftedAsync(
            string audioPath,
            double offsetSeconds,
            CancellationToken cancellationToken = default
        ) => throw new InvalidOperationException("plain call");

        public ValueTask ReleaseAsync() => ValueTask.CompletedTask;
    }
}

/// <summary>
/// A transcriber that knows nothing of journals behind the release policy
/// still works: the policy falls back to the plain calls.
/// </summary>
public sealed class WhenTheTranscriberBehindTheReleasePolicyKeepsNoJournal
{
    private readonly ITranscriber _inner = Substitute.For<ITranscriber>();
    private readonly TranscriptionResult _heard = ScriptedAudio.Said("x", 1, 2);
    private readonly ReleasePolicyTranscriber _sut;

    public WhenTheTranscriberBehindTheReleasePolicyKeepsNoJournal()
    {
        _inner
            .TranscribeAsync("book.m4b", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(_heard));
        _inner
            .TranscribeShiftedAsync("book.m4b", 4.0, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(_heard));
        _sut = new ReleasePolicyTranscriber(_inner, new TranscriptionOptions());
    }

    [Fact]
    public async Task UsesThePlainCallForTheFirstPass() =>
        (
            await _sut.TranscribeAsync(
                "book.m4b",
                0.0,
                new MemoryJournal(),
                TestContext.Current.CancellationToken
            )
        ).ShouldBeSameAs(_heard);

    [Fact]
    public async Task UsesTheShiftedCallForARescan() =>
        (
            await _sut.TranscribeAsync(
                "book.m4b",
                4.0,
                new MemoryJournal(),
                TestContext.Current.CancellationToken
            )
        ).ShouldBeSameAs(_heard);
}
