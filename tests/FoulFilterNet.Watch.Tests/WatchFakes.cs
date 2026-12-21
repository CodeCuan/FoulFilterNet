using System.Collections.Concurrent;
using FoulFilterNet.Domain;
using FoulFilterNet.Domain.Abstractions;
using FoulFilterNet.Pipeline;
using FoulFilterNet.Sources;
using FoulFilterNet.Transcription;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace FoulFilterNet.Watch.Tests;

/// <summary>
/// A point a fake stops at until the test lets it through: the test waits for
/// <see cref="Entered"/>, looks at the session, then calls <see cref="Release"/>.
/// Cancelling the fake's token while it waits throws, as real work would.
/// </summary>
internal sealed class Gate
{
    private readonly TaskCompletionSource _entered = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );
    private readonly TaskCompletionSource _released = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    public Task Entered => _entered.Task;

    public void Release() => _released.TrySetResult();

    public void WaitUntilEntered() => Waits.On(Entered);

    public async Task PassAsync(CancellationToken cancellationToken)
    {
        _entered.TrySetResult();
        await _released.Task.WaitAsync(cancellationToken);
    }
}

/// <summary>Bounded waits, so a broken session fails a test instead of hanging it.</summary>
internal static class Waits
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    public static void On(Task task) => task.WaitAsync(Timeout).GetAwaiter().GetResult();

    /// <summary>Poll until <paramref name="condition"/> holds; true, or a timeout.</summary>
    public static bool Until(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("The condition never became true.");
            }

            Thread.Sleep(5);
        }

        return true;
    }
}

internal sealed class FakeAudioSource : IWebAudioSource
{
    private int _calls;

    public string Title { get; set; } = "Me at the zoo";

    public double? DurationSeconds { get; set; } = 101.0;

    public WebAudioException? Failure { get; set; }

    public Gate? Hold { get; set; }

    public int Calls => Volatile.Read(ref _calls);

    public ConcurrentQueue<string> Directories { get; } = new();

    public ConcurrentQueue<string> AudioPaths { get; } = new();

    public async Task<WebAudio> FetchAudioAsync(
        VideoRef video,
        string directory,
        CancellationToken cancellationToken = default
    )
    {
        Interlocked.Increment(ref _calls);
        Directories.Enqueue(directory);

        // Written before any failure: the session, not the source, is what
        // this suite holds responsible for the scratch directory.
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "audio.webm");
        await File.WriteAllTextAsync(path, "not really audio", CancellationToken.None);
        AudioPaths.Enqueue(path);

        if (Hold is { } gate)
        {
            await gate.PassAsync(cancellationToken);
        }

        if (Failure is { } failure)
        {
            throw failure;
        }

        return new WebAudio(video, Title, DurationSeconds, path, "webm", "251", "opus", false);
    }

    public Task<WebVideoAvailability> CheckAvailabilityAsync(
        CancellationToken cancellationToken = default
    ) => Task.FromResult(new WebVideoAvailability("2026.09.01", "2.5.0"));

    public static WebAudioException Failing(WebAudioFailure kind, string reason) =>
        new(Harness.Video, kind, reason, $"yt-dlp failed: {reason}", exitCode: 1);
}

internal sealed class FakePreparer(string directory) : IAudioPreparer, IGrowingAudioPreparer
{
    private int _calls;
    private int _growingCalls;

    /// <summary>How many conversions were written to a path the session chose.</summary>
    public int GrowingCalls => Volatile.Read(ref _growingCalls);

    public ConcurrentQueue<(string Input, string Output)> GrowingRequests { get; } = new();

    /// <summary>The token the whole conversion was given.</summary>
    public CancellationToken WholeToken { get; private set; }

    /// <summary>
    /// The file exists from the start, as FFmpeg's output does, and is left
    /// behind on a failure or a cancellation: deleting it is the session's job
    /// as far as this suite is concerned.
    /// </summary>
    public async Task ConvertToAsync(
        string audioPath,
        string outputPath,
        CancellationToken cancellationToken = default
    )
    {
        Interlocked.Increment(ref _growingCalls);
        GrowingRequests.Enqueue((audioPath, outputPath));
        WholeToken = cancellationToken;

        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        await File.WriteAllTextAsync(outputPath, "not really a wav", CancellationToken.None);
        Prepared.Enqueue(outputPath);

        if (Hold is { } gate)
        {
            await gate.PassAsync(cancellationToken);
        }

        if (Failure is { } failure)
        {
            throw failure;
        }
    }

    public Exception? Failure { get; set; }

    public Gate? Hold { get; set; }

    public int Calls => Volatile.Read(ref _calls);

    public ConcurrentQueue<(string Input, double Offset)> Requests { get; } = new();

    public ConcurrentQueue<string> Prepared { get; } = new();

    public async Task<string> PadStartAsync(
        string audioPath,
        double offsetSeconds,
        CancellationToken cancellationToken = default
    )
    {
        Interlocked.Increment(ref _calls);
        Requests.Enqueue((audioPath, offsetSeconds));
        WholeToken = cancellationToken;

        if (Hold is { } gate)
        {
            await gate.PassAsync(cancellationToken);
        }

        if (Failure is { } failure)
        {
            throw failure;
        }

        Directory.CreateDirectory(directory);
        var wav = Path.Combine(directory, $"ffn_pad_{Guid.NewGuid():N}.wav");
        await File.WriteAllTextAsync(wav, "not really a wav", CancellationToken.None);
        Prepared.Enqueue(wav);
        return wav;
    }

    public Task ExtractAudioTrackAsync(
        string videoPath,
        string outputPath,
        CancellationToken cancellationToken = default
    ) => throw new NotSupportedException("A Watch Session never extracts a video's track.");

    public Task<string> CropAsync(
        string audioPath,
        double offsetSeconds,
        double durationSeconds,
        CancellationToken cancellationToken = default
    ) => throw new NotSupportedException("A Watch Session never crops.");
}

/// <summary>A preparer that cannot write a growing WAV: the session converts the whole file first.</summary>
internal sealed class WholeFileOnlyPreparer(FakePreparer inner) : IAudioPreparer
{
    public Task<string> PadStartAsync(
        string audioPath,
        double offsetSeconds,
        CancellationToken cancellationToken = default
    ) => inner.PadStartAsync(audioPath, offsetSeconds, cancellationToken);

    public Task ExtractAudioTrackAsync(
        string videoPath,
        string outputPath,
        CancellationToken cancellationToken = default
    ) => inner.ExtractAudioTrackAsync(videoPath, outputPath, cancellationToken);

    public Task<string> CropAsync(
        string audioPath,
        double offsetSeconds,
        double durationSeconds,
        CancellationToken cancellationToken = default
    ) => inner.CropAsync(audioPath, offsetSeconds, durationSeconds, cancellationToken);
}

/// <summary>
/// An engine whose audio is a <see cref="Script"/>: each window returns what
/// the script says it hears, after any <see cref="Gate"/> set for it, moving
/// the fake clock on by <see cref="WindowTime"/>.
/// </summary>
internal sealed class FakeEngine(Script script, FakeTimeProvider time) : IWhisperEngine, IHearingKey
{
    /// <summary>What it says it hears with; a test changes it to change the setting.</summary>
    public string HearingKey { get; set; } = "model=fake;priority=off";

    private readonly ConcurrentDictionary<int, Gate> _holds = new();
    private int _warmUps;
    private int _warm;
    private double _written;
    private int _notYet;
    private int _growingOpens;

    /// <summary>How much of a growing WAV is on disk; a test moves it on.</summary>
    public double WrittenSeconds
    {
        get => Volatile.Read(ref _written);
        set => Volatile.Write(ref _written, value);
    }

    /// <summary>How many growing opens answer "not yet" before one succeeds.</summary>
    public int NotYetOpens
    {
        get => Volatile.Read(ref _notYet);
        set => Volatile.Write(ref _notYet, value);
    }

    /// <summary>How many times a growing open was asked for, "not yet" included.</summary>
    public int GrowingOpens => Volatile.Read(ref _growingOpens);

    /// <summary>The length each growing open was planned for.</summary>
    public ConcurrentQueue<double> GrowingPlanned { get; } = new();

    public Script Script => script;

    public Exception? OpenFailure { get; set; }

    public int? FailOnWindow { get; set; }

    public Func<int, TimeSpan> WindowTime { get; set; } = _ => TimeSpan.FromSeconds(1);

    public ConcurrentQueue<(string Wav, InferencePriority Priority)> Opened { get; } = new();

    public ConcurrentQueue<FakeAnalysisAudio> Audios { get; } = new();

    public ConcurrentQueue<int> Requested { get; } = new();

    /// <summary>Every window asked for, with whether it was from the growing WAV or the finished one.</summary>
    public ConcurrentQueue<(bool WhileConverting, int Index)> RequestedFrom { get; } = new();

    public IEnumerable<int> HeardWhileConverting =>
        RequestedFrom.Where(r => r.WhileConverting).Select(r => r.Index);

    public IEnumerable<int> HeardFromWhole =>
        RequestedFrom.Where(r => !r.WhileConverting).Select(r => r.Index);

    public ConcurrentQueue<int> Abandoned { get; } = new();

    public Gate Hold(int window) => _holds.GetOrAdd(window, _ => new Gate());

    public Task<IAnalysisAudio> OpenAsync(
        string wavPath,
        InferencePriority priority = InferencePriority.Normal,
        CancellationToken cancellationToken = default
    )
    {
        WarmWhenOpened.Enqueue(IsWarm);
        Opened.Enqueue((wavPath, priority));
        if (OpenFailure is { } failure)
        {
            throw failure;
        }

        var audio = new FakeAnalysisAudio(this, time, script);
        Audios.Enqueue(audio);
        return Task.FromResult<IAnalysisAudio>(audio);
    }

    /// <summary>
    /// <see cref="IGrowingAudioEngine.OpenGrowingAsync"/>, offered only through
    /// <see cref="GrowingFakeEngine"/> so the rest of the suite keeps the
    /// whole-file path. The audio hears what the whole video says, planned for
    /// <paramref name="plannedSeconds"/>, with <see cref="WrittenSeconds"/> on disk.
    /// </summary>
    public Task<IGrowingAnalysisAudio?> OpenGrowingAsync(
        string wavPath,
        double plannedSeconds,
        InferencePriority priority,
        CancellationToken cancellationToken
    )
    {
        Interlocked.Increment(ref _growingOpens);
        cancellationToken.ThrowIfCancellationRequested();
        if (Interlocked.Decrement(ref _notYet) >= 0)
        {
            return Task.FromResult<IGrowingAnalysisAudio?>(null);
        }

        Interlocked.Exchange(ref _notYet, 0);
        WarmWhenOpened.Enqueue(IsWarm);
        Opened.Enqueue((wavPath, priority));
        GrowingPlanned.Enqueue(plannedSeconds);
        if (OpenFailure is { } failure)
        {
            throw failure;
        }

        var audio = new FakeAnalysisAudio(this, time, script, plannedSeconds);
        Audios.Enqueue(audio);
        return Task.FromResult<IGrowingAnalysisAudio?>(audio);
    }

    /// <summary>How many warm-ups were asked for.</summary>
    public int WarmUps => Volatile.Read(ref _warmUps);

    /// <summary>What each warm-up was told to stop on.</summary>
    public ConcurrentQueue<CancellationToken> WarmUpTokens { get; } = new();

    /// <summary>When set, a warm-up waits here before finishing.</summary>
    public Gate? WarmUpHold { get; set; }

    public Exception? WarmUpFailure { get; set; }

    /// <summary>Whether a warm-up had finished when each audio was opened.</summary>
    public ConcurrentQueue<bool> WarmWhenOpened { get; } = new();

    public bool IsWarm => Volatile.Read(ref _warm) == 1;

    public async Task WarmUpAsync(CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _warmUps);
        WarmUpTokens.Enqueue(cancellationToken);

        if (WarmUpHold is { } gate)
        {
            await gate.PassAsync(cancellationToken);
        }

        if (WarmUpFailure is { } failure)
        {
            throw failure;
        }

        Interlocked.Exchange(ref _warm, 1);
    }

    public ValueTask ReleaseAsync() => ValueTask.CompletedTask;

    internal bool TryGetHold(int window, out Gate gate) => _holds.TryGetValue(window, out gate!);
}

/// <summary>The fake engine, offering the growing open as well.</summary>
internal sealed class GrowingFakeEngine(FakeEngine inner)
    : IWhisperEngine,
        IGrowingAudioEngine,
        IHearingKey
{
    public string HearingKey => inner.HearingKey;

    public Task<IAnalysisAudio> OpenAsync(
        string wavPath,
        InferencePriority priority = InferencePriority.Normal,
        CancellationToken cancellationToken = default
    ) => inner.OpenAsync(wavPath, priority, cancellationToken);

    public Task<IGrowingAnalysisAudio?> OpenGrowingAsync(
        string wavPath,
        double plannedSeconds,
        InferencePriority priority = InferencePriority.Normal,
        CancellationToken cancellationToken = default
    ) => inner.OpenGrowingAsync(wavPath, plannedSeconds, priority, cancellationToken);

    public Task WarmUpAsync(CancellationToken cancellationToken = default) =>
        inner.WarmUpAsync(cancellationToken);

    public ValueTask ReleaseAsync() => inner.ReleaseAsync();
}

/// <summary>
/// Audio over <paramref name="script"/>: the whole file, or - given
/// <paramref name="plannedSeconds"/> - a WAV still being written, planned for
/// that length, which refuses any window not yet both written and fixed, so a
/// session that asks too early fails its test.
/// </summary>
internal sealed class FakeAnalysisAudio(
    FakeEngine engine,
    FakeTimeProvider time,
    Script script,
    double? plannedSeconds = null
) : IGrowingAnalysisAudio
{
    private int _disposed;

    public bool IsDisposed => Volatile.Read(ref _disposed) == 1;

    public bool IsGrowing => plannedSeconds is not null;

    public double DurationSeconds => plannedSeconds ?? script.Duration;

    public IReadOnlyList<TranscriptionWindow> Windows { get; } =
        plannedSeconds is { } planned ? TranscriptionWindows.Plan(planned) : script.Plan;

    public double WrittenSeconds => IsGrowing ? engine.WrittenSeconds : script.Duration;

    public async Task<TranscriptionResult> TranscribeWindowAsync(
        int index,
        CancellationToken cancellationToken = default
    )
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Windows.Count);
        if (
            plannedSeconds is { } planned
            && index >= TranscriptionWindows.HearableWhileWriting(engine.WrittenSeconds, planned)
        )
        {
            throw new InvalidOperationException(
                $"Window {index} was asked for with only {engine.WrittenSeconds} s written."
            );
        }

        engine.Requested.Enqueue(index);
        engine.RequestedFrom.Enqueue((IsGrowing, index));

        try
        {
            if (engine.TryGetHold(index, out var gate))
            {
                await gate.PassAsync(cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException)
        {
            engine.Abandoned.Enqueue(index);
            throw;
        }

        if (engine.FailOnWindow == index)
        {
            throw new InvalidOperationException("The GPU fell over.");
        }

        time.Advance(engine.WindowTime(index));
        return script.Heard(index);
    }

    public ValueTask DisposeAsync()
    {
        Interlocked.Exchange(ref _disposed, 1);
        return ValueTask.CompletedTask;
    }
}

/// <summary>An engine that cannot say what it hears with, so nothing it hears may be saved.</summary>
internal sealed class UnkeyedEngine(IWhisperEngine inner) : IWhisperEngine
{
    public Task<IAnalysisAudio> OpenAsync(
        string wavPath,
        InferencePriority priority = InferencePriority.Normal,
        CancellationToken cancellationToken = default
    ) => inner.OpenAsync(wavPath, priority, cancellationToken);

    public Task WarmUpAsync(CancellationToken cancellationToken = default) =>
        inner.WarmUpAsync(cancellationToken);

    public ValueTask ReleaseAsync() => inner.ReleaseAsync();
}

/// <summary>
/// An in-memory Transcript cache: finds what was saved (or <see cref="Cached"/>),
/// matching digests ignoring case as <c>TranscriptStore</c> does.
/// </summary>
internal sealed class RecordingStore : ITranscriptStore
{
    private int _finds;

    public Transcript? Cached { get; set; }

    public Exception? SaveFailure { get; set; }

    public int Finds => Volatile.Read(ref _finds);

    public ConcurrentQueue<(Transcript Transcript, string BaseName)> Saves { get; } = new();

    public Task<string> ComputeHashAsync(
        string filePath,
        CancellationToken cancellationToken = default
    ) => throw new NotSupportedException("A Web Video is keyed by its VideoRef, not hashed.");

    /// <summary>When set, a lookup waits here first.</summary>
    public Gate? FindHold { get; set; }

    public async Task<Transcript?> FindAsync(
        string digest,
        CancellationToken cancellationToken = default
    )
    {
        Interlocked.Increment(ref _finds);
        if (FindHold is { } gate)
        {
            await gate.PassAsync(cancellationToken);
        }

        var saved = Saves
            .Select(s => s.Transcript)
            .LastOrDefault(t => string.Equals(t.FileHash, digest, StringComparison.Ordinal));
        var cached =
            Cached is { } c && string.Equals(c.FileHash, digest, StringComparison.OrdinalIgnoreCase)
                ? c
                : null;
        return saved ?? cached;
    }

    public Task SaveAsync(
        Transcript transcript,
        string baseName,
        CancellationToken cancellationToken = default
    )
    {
        if (SaveFailure is { } failure)
        {
            throw failure;
        }

        Saves.Enqueue((transcript, baseName));
        return Task.CompletedTask;
    }
}

internal sealed class FakeBadWords(BadWordsList list) : IBadWordsSource
{
    private int _calls;

    public BadWordsList List { get; set; } = list;

    public Exception? Failure { get; set; }

    public int Calls => Volatile.Read(ref _calls);

    public BadWordsList GetCurrent()
    {
        Interlocked.Increment(ref _calls);
        return Failure is { } failure ? throw failure : List;
    }
}

/// <summary>
/// Everything a Watch Session or its manager is built from, faked, over the
/// hundred-second video of <see cref="HundredSecondVideo"/>, with a temporary
/// directory for scratch, prepared WAVs and transcripts.
/// </summary>
internal sealed class Harness : IDisposable
{
    public static readonly VideoRef Video = VideoRef.Create("youtube", "dQw4w9WgXcQ");

    public static readonly VideoRef OtherVideo = VideoRef.Create("youtube", "jNQXAC9IVRw");

    public static readonly DateTimeOffset Epoch = new(2026, 9, 18, 12, 0, 0, TimeSpan.Zero);

    public Harness()
        : this(HundredSecondVideo.Script) { }

    /// <param name="script">The video every whole WAV holds.</param>
    public Harness(Script script)
    {
        VideoScript = script;
        Root = Path.Combine(Path.GetTempPath(), "ffn-watch-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);

        Time = new FakeTimeProvider(Epoch);
        Source = new FakeAudioSource();
        Preparer = new FakePreparer(Path.Combine(Root, "prepared"));
        Engine = new FakeEngine(script, Time);
        Store = new RecordingStore();
        BadWords = new FakeBadWords(HundredSecondVideo.BadWords);
    }

    public string Root { get; }

    /// <summary>The video this harness's whole WAVs hold.</summary>
    public Script VideoScript { get; }

    /// <summary>
    /// Whether the sessions' engine can open a WAV still being written
    /// (<see cref="GrowingFakeEngine"/>); off, they wait for the whole file.
    /// </summary>
    public bool Growing { get; set; }

    /// <summary>Whether the engine says what it hears with, so its windows may be saved.</summary>
    public bool Keyed { get; set; } = true;

    /// <summary>The engine the sessions are given.</summary>
    public IWhisperEngine SessionEngine =>
        (Growing, Keyed) switch
        {
            (true, _) => new GrowingFakeEngine(Engine),
            (false, true) => Engine,
            (false, false) => new UnkeyedEngine(Engine),
        };

    /// <summary>
    /// Whether sessions save each window they hear beside the transcripts and
    /// resume them (W22); off, as before it, unless a test turns it on.
    /// </summary>
    public bool SavesWindows { get; set; }

    public string TranscriptRoot => Path.Combine(Root, "transcripts");

    /// <summary>Where saved windows live, under <see cref="TranscriptRoot"/>.</summary>
    public string WindowsRoot => Path.Combine(TranscriptRoot, WindowStore.FolderName);

    public WindowStore? Windows => SavesWindows ? new WindowStore(TranscriptRoot) : null;

    /// <summary>Every saved window file, any video.</summary>
    public IReadOnlyList<string> SavedWindowFiles =>
        Directory.Exists(WindowsRoot)
            ? [.. Directory.EnumerateFiles(WindowsRoot, "*.json", SearchOption.AllDirectories)]
            : [];

    /// <summary>
    /// Whether sessions keep each video's download in <see cref="AudioRoot"/>
    /// until it is finished (W23); off, they fetch into scratch as before.
    /// </summary>
    public bool CachesAudio { get; set; }

    /// <summary>Where kept downloads live.</summary>
    public string AudioRoot => Path.Combine(Root, "watch-audio");

    private WatchAudioCache? _audioCache;

    /// <summary>One cache for every session, so their holds see each other.</summary>
    public WatchAudioCache? AudioCache =>
        CachesAudio ? _audioCache ??= new WatchAudioCache(AudioRoot, Time, Windows) : null;

    /// <summary>How sessions pad their Hits; null leaves Watch's default.</summary>
    public CutPadding? CutPadding { get; set; }

    /// <summary>What the sessions convert with; the fake preparer unless replaced.</summary>
    public IAudioPreparer? AudioPreparer { get; set; }

    public string ScratchRoot => Path.Combine(Root, "scratch");

    public FakeTimeProvider Time { get; }

    public FakeAudioSource Source { get; }

    public FakePreparer Preparer { get; }

    public FakeEngine Engine { get; }

    public RecordingStore Store { get; }

    public FakeBadWords BadWords { get; }

    public static Script Script => HundredSecondVideo.Script;

    public WatchOptions Options() =>
        new()
        {
            ScratchDirectory = ScratchRoot,
            TranscriptDirectory = TranscriptRoot,
            BadWordsPath = Path.Combine(Root, "bad_words.txt"),
            AudioCacheDirectory = AudioRoot,
        };

    public WatchSessionServices Services(ITranscriptStore? store = null) =>
        new(
            Source,
            AudioPreparer ?? Preparer,
            SessionEngine,
            store ?? Store,
            BadWords,
            ScratchRoot,
            Time,
            NullLogger.Instance,
            CutPadding,
            Windows,
            AudioCache
        );

    public WatchSession Session(ITranscriptStore? store = null) => new(Video, Services(store));

    public WatchSessionManager Manager(WatchOptions? options = null) =>
        new(
            Source,
            Preparer,
            SessionEngine,
            Store,
            BadWords,
            options ?? Options(),
            Time,
            cutPadding: CutPadding,
            windows: Windows,
            audioCache: AudioCache
        );

    /// <summary>Start <paramref name="session"/> and wait for it to end.</summary>
    public static WatchSession Run(WatchSession session)
    {
        session.Start();
        Waits.On(session.Completion);
        return session;
    }

    /// <summary>The Transcript the whole video stitches to, as a Job would cache it.</summary>
    public static Transcript CachedTranscript(string key) =>
        new(Transcript.CurrentVersion, key, Script.Batch().Segments, Script.Batch().Words);

    public bool ScratchIsEmpty =>
        !Directory.Exists(ScratchRoot) || !Directory.EnumerateFileSystemEntries(ScratchRoot).Any();

    public bool EveryPreparedWavIsDeleted => Preparer.Prepared.All(p => !File.Exists(p));

    public bool EveryAudioIsDisposed => Engine.Audios.All(a => a.IsDisposed);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
