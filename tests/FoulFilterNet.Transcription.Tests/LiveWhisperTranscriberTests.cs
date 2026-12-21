using FoulFilterNet.Domain;
using FoulFilterNet.Media;
using Microsoft.Extensions.Logging.Abstractions;

namespace FoulFilterNet.Transcription.Tests;

/// <summary>
/// The measurement that answers the project's last open technical question: is
/// whisper.cpp's word-timestamp heuristic precise enough to replace the wav2vec2
/// forced aligner ADR-0001 introduced? The fixtures' spans are exact by
/// construction (<c>tests/fixtures/media/manifest.json</c>), so the difference
/// between what the GPU reports and what the manifest says is real boundary
/// error, not annotation noise. The measured numbers are recorded in
/// <c>docs/adr/0006-whisper-net-collapses-transcription-and-alignment.md</c>.
/// </summary>
/// <remarks>
/// <para>
/// Opt-in, exactly as <c>LiveLlmSmartCutTests</c> is: this needs a CUDA card,
/// FFmpeg, and roughly 1.6 GB of GGML weights that are gitignored and never
/// committed. CI has none of those and must stay green, so
/// <c>RUN_GPU_TESTS=1 dotnet test</c> is what runs it.
/// </para>
/// <para>
/// <c>FOULFILTER_MODEL_DIR</c> overrides where the weights live (default: the
/// repository's <c>models</c> directory) and <c>FOULFILTER_TEST_MODEL</c> which
/// model is used (default <c>large-v3-turbo</c>). Nothing here may download:
/// the engine is built without an acquisition delegate, so a missing weights
/// file fails loudly instead of quietly fetching 1.6 GB.
/// </para>
/// <para>
/// The work sits in the facts rather than in the constructor, the one place this
/// project's test style bends: a constructor runs per fact, and transcription is
/// memoized per fixture so the model loads once for the whole class instead of
/// once per assertion.
/// </para>
/// </remarks>
public sealed class LiveWhisperTranscriberTests
{
    private const string OptIn =
        "opt-in: set RUN_GPU_TESTS=1 with CUDA, FFmpeg and GGML weights installed";

    /// <summary>
    /// The tolerance <em>is</em> the answer to the open question. It is set to
    /// the padding <c>HitMerger</c> already applies - 0.15 s before a hit and
    /// 0.25 s after it - because an error the padding absorbs cannot change
    /// which audio gets censored, and one it does not absorb can.
    /// </summary>
    private const double StartTolerance = 0.15;
    private const double EndTolerance = 0.25;

    /// <summary>Gate, read the same way the live-LLM tests read theirs.</summary>
    public static bool GpuTestsEnabled =>
        (Environment.GetEnvironmentVariable("RUN_GPU_TESTS") ?? string.Empty).ToLowerInvariant()
            is "1"
                or "true"
                or "yes";

    /// <remarks>
    /// The word arrives as "damn," - whisper.cpp attaches the following comma to
    /// it, and the engine deliberately leaves it there because
    /// <c>PhraseMatcher.FindHits</c> normalizes before matching. Asserting the
    /// bare spelling here would be asserting something the pipeline does not
    /// require.
    /// </remarks>
    [Fact(Skip = OptIn, SkipUnless = nameof(GpuTestsEnabled))]
    public async Task HearsTheProfanityInTheSingleHitFixture() =>
        (await LiveWhisper.WordsAsync("single_hit.mp3")).ShouldContain(w =>
            Tokenizer.Normalize(w.Text) == "damn"
        );

    [Fact(Skip = OptIn, SkipUnless = nameof(GpuTestsEnabled))]
    public async Task ProducesWordTimestampsWithoutAForcedAligner() =>
        (await LiveWhisper.TranscribeAsync("single_hit.mp3")).HasWordTimestamps.ShouldBeTrue();

    [Fact(Skip = OptIn, SkipUnless = nameof(GpuTestsEnabled))]
    public async Task PlacesTheStartOfDamnWithinThePrePadding() =>
        (await Damn()).Start.ShouldBe(3.410, StartTolerance);

    [Fact(Skip = OptIn, SkipUnless = nameof(GpuTestsEnabled))]
    public async Task PlacesTheEndOfDamnWithinThePostPadding() =>
        (await Damn()).End.ShouldBe(3.897, EndTolerance);

    [Fact(Skip = OptIn, SkipUnless = nameof(GpuTestsEnabled))]
    public async Task HearsEveryWordOfThePhraseFixture()
    {
        var words = await LiveWhisper.WordsAsync("phrase_hit.mp3");

        words.Select(w => w.Text).ShouldContain("hell");
    }

    [Fact(Skip = OptIn, SkipUnless = nameof(GpuTestsEnabled))]
    public async Task PlacesTheEndOfThePhraseWithinThePostPadding()
    {
        var hell = (await LiveWhisper.WordsAsync("phrase_hit.mp3")).Last(w =>
            w.Text.StartsWith("hell", StringComparison.Ordinal)
        );

        hell.End.ShouldBe(4.227, EndTolerance);
    }

    [Fact(Skip = OptIn, SkipUnless = nameof(GpuTestsEnabled))]
    public async Task FindsEveryRepetitionInTheRepeatedHitsFixture() =>
        (await LiveWhisper.WordsAsync("repeated_hits.mp3"))
            .Count(w => w.Text.StartsWith("damn", StringComparison.Ordinal))
            .ShouldBe(5);

    /// <remarks>
    /// The Rescan Pass is a <em>detection</em> pass, and the pipeline unions its
    /// segments only - a word the second pass heard has no counterpart in the
    /// first pass's timeline. So what matters here is that the second pass still
    /// finds the profanity and that its timestamps come back on the original
    /// timeline rather than four seconds late; the boundary tolerances above are
    /// deliberately not applied to it. Measured, this rescan reports "damn," at
    /// 2.720-3.940 against a truth of 3.410-3.897: an early start, because the
    /// second pass did not hear the "Well," in front of it and the word inherits
    /// the preceding token's instant. Early is the safe direction - it
    /// over-censors rather than leaving speech audible.
    /// </remarks>
    [Fact(Skip = OptIn, SkipUnless = nameof(GpuTestsEnabled))]
    public async Task StillHearsTheProfanityWhenEveryChunkBoundaryMoves() =>
        (await LiveWhisper.RescanAsync("single_hit.mp3")).Words.ShouldContain(w =>
            Tokenizer.Normalize(w.Text) == "damn"
        );

    [Fact(Skip = OptIn, SkipUnless = nameof(GpuTestsEnabled))]
    public async Task RebasesTheRescansSegmentsOntoTheOriginalTimeline()
    {
        var shifted = await LiveWhisper.RescanAsync("single_hit.mp3");

        // Four seconds of silence went in front of the audio; a segment still
        // reporting the padded timeline would sit at about 7 s, not 3 s.
        shifted
            .Segments.First(s => s.Text.Contains("damn", StringComparison.OrdinalIgnoreCase))
            .Start.ShouldBe(3.0, 1.0);
    }

    /// <remarks>
    /// With DTW on, Whisper.net returns only the first 30 seconds of whatever it
    /// is given, and every fixture is shorter than that. This builds a file with
    /// the single-hit fixture at the start and again 75 s in, well past the
    /// first window and across a window share boundary, and expects the second
    /// "damn" at its true place within the padding tolerances.
    /// </remarks>
    [Fact(Skip = OptIn, SkipUnless = nameof(GpuTestsEnabled))]
    public async Task HearsTheProfanityPastTheFirstThirtySeconds()
    {
        using var directory = new TempDirectory();
        var longFile = await LiveWhisper.LongFileAsync(directory.Path);

        var late = (await LiveWhisper.TranscribeFileAsync(longFile)).Words.Single(w =>
            w.Text.StartsWith("damn", StringComparison.Ordinal) && w.Start > 60
        );

        late.Start.ShouldBe(75 + 3.410, StartTolerance);
        late.End.ShouldBe(75 + 3.897, EndTolerance);
    }

    private static async Task<Word> Damn() =>
        (await LiveWhisper.WordsAsync("single_hit.mp3")).First(w =>
            w.Text.StartsWith("damn", StringComparison.Ordinal)
        );
}

/// <summary>
/// The windowed contract on the real GPU: windows heard out of order, from audio
/// opened at either priority, stitch to exactly what the batch path produces,
/// and a release asked for while audio is open waits for it to close.
/// </summary>
/// <remarks>Opt-in, for the same reasons as <see cref="LiveWhisperTranscriberTests"/>.</remarks>
public sealed class LiveWindowedEngineTests
{
    private const string OptIn =
        "opt-in: set RUN_GPU_TESTS=1 with CUDA, FFmpeg and GGML weights installed";

    public static bool GpuTestsEnabled => LiveWhisperTranscriberTests.GpuTestsEnabled;

    [Fact(Skip = OptIn, SkipUnless = nameof(GpuTestsEnabled))]
    public async Task WindowsHeardBackwardsStitchToTheBatchResult()
    {
        using var directory = new TempDirectory();
        var wav = await LiveWhisper.LongAnalysisWavAsync(directory.Path);
        var batch = await LiveWhisper.Engine.TranscribeWavAsync(
            wav,
            TestContext.Current.CancellationToken
        );

        var heard = new List<(TranscriptionWindow, TranscriptionResult)>();
        await using (
            var audio = await LiveWhisper.Engine.OpenAsync(
                wav,
                InferencePriority.High,
                TestContext.Current.CancellationToken
            )
        )
        {
            audio.Windows.Count.ShouldBe(4);
            for (var i = audio.Windows.Count - 1; i >= 0; i--)
            {
                heard.Add(
                    (
                        audio.Windows[i],
                        await audio.TranscribeWindowAsync(i, TestContext.Current.CancellationToken)
                    )
                );
            }
        }

        heard.Reverse();
        TranscriptionWindows.Stitch(heard).Words.ShouldBe(batch.Words);
    }

    [Fact(Skip = OptIn, SkipUnless = nameof(GpuTestsEnabled))]
    public async Task AWatchAndAJobShareTheGpuAndBothFinish()
    {
        using var directory = new TempDirectory();
        var wav = await LiveWhisper.LongAnalysisWavAsync(directory.Path);

        var job = LiveWhisper.Engine.TranscribeWavAsync(wav, TestContext.Current.CancellationToken);
        var watch = Task.Run(async () =>
        {
            await using var audio = await LiveWhisper.Engine.OpenAsync(
                wav,
                InferencePriority.High,
                TestContext.Current.CancellationToken
            );
            var heard = new List<(TranscriptionWindow, TranscriptionResult)>();
            for (var i = 0; i < audio.Windows.Count; i++)
            {
                heard.Add(
                    (
                        audio.Windows[i],
                        await audio.TranscribeWindowAsync(i, TestContext.Current.CancellationToken)
                    )
                );
            }

            return TranscriptionWindows.Stitch(heard);
        });

        await Task.WhenAll(job, watch);

        (await watch).Words.ShouldBe((await job).Words);
    }

    [Fact(Skip = OptIn, SkipUnless = nameof(GpuTestsEnabled))]
    public async Task AReleaseWhileAudioIsOpenWaitsForItToClose()
    {
        using var directory = new TempDirectory();
        var wav = await LiveWhisper.LongAnalysisWavAsync(directory.Path);
        // Its own engine: the shared one may have other tests' audio open,
        // which would rightly defer this release past the last assertion.
        using var engine = LiveWhisper.NewEngine();

        var audio = await engine.OpenAsync(
            wav,
            InferencePriority.Normal,
            TestContext.Current.CancellationToken
        );
        await engine.ReleaseAsync();
        engine.IsModelLoaded.ShouldBeTrue();

        (
            await audio.TranscribeWindowAsync(3, TestContext.Current.CancellationToken)
        ).Words.ShouldContain(w => w.Text.StartsWith("damn", StringComparison.Ordinal));

        await audio.DisposeAsync();
        engine.IsModelLoaded.ShouldBeFalse();
    }

    [Fact(Skip = OptIn, SkipUnless = nameof(GpuTestsEnabled))]
    public async Task TheWindowsAGrowingWavFixesHearWhatTheWholeFileDoes()
    {
        using var directory = new TempDirectory();
        var wholeWav = await LiveWhisper.LongAnalysisWavAsync(directory.Path);

        // What is on disk while FFmpeg has written 80 s of it: those bytes,
        // under the placeholder sizes FFmpeg fills in only on close.
        var bytes = await File.ReadAllBytesAsync(wholeWav, TestContext.Current.CancellationToken);
        var data = bytes.AsSpan().IndexOf("data"u8) + 8;
        var growingWav = Path.Combine(directory.Path, "growing.wav");
        var written = bytes[..(data + 80 * 16000 * sizeof(short))];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(
            written.AsSpan(4),
            uint.MaxValue
        );
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(
            written.AsSpan(data - 4),
            uint.MaxValue
        );
        await File.WriteAllBytesAsync(growingWav, written, TestContext.Current.CancellationToken);

        await using var whole = await LiveWhisper.Engine.OpenAsync(
            wholeWav,
            InferencePriority.High,
            TestContext.Current.CancellationToken
        );
        await using var growing = (
            await LiveWhisper.Engine.OpenGrowingAsync(
                growingWav,
                whole.DurationSeconds,
                InferencePriority.High,
                TestContext.Current.CancellationToken
            )
        )!;
        var hearable = TranscriptionWindows.HearableWhileWriting(
            growing.WrittenSeconds,
            whole.DurationSeconds
        );
        hearable.ShouldBe(2);

        for (var i = 0; i < hearable; i++)
        {
            var fromGrowing = await growing.TranscribeWindowAsync(
                i,
                TestContext.Current.CancellationToken
            );
            var fromWhole = await whole.TranscribeWindowAsync(
                i,
                TestContext.Current.CancellationToken
            );
            fromGrowing.Words.ShouldBe(fromWhole.Words, $"window {i}");
            fromGrowing.Segments.ShouldBe(fromWhole.Segments, $"window {i}");
        }
    }

    [Fact(Skip = OptIn, SkipUnless = nameof(GpuTestsEnabled))]
    public async Task AWarmUpLoadsTheModelWithoutHoldingItOpen()
    {
        using var engine = LiveWhisper.NewEngine();

        await engine.WarmUpAsync(TestContext.Current.CancellationToken);
        engine.IsModelLoaded.ShouldBeTrue();

        await engine.ReleaseAsync();
        engine.IsModelLoaded.ShouldBeFalse();
    }

    [Fact(Skip = OptIn, SkipUnless = nameof(GpuTestsEnabled))]
    public async Task AWarmedUpEngineHearsTheSameWords()
    {
        using var directory = new TempDirectory();
        var wav = await LiveWhisper.LongAnalysisWavAsync(directory.Path);
        using var engine = LiveWhisper.NewEngine();

        await engine.WarmUpAsync(TestContext.Current.CancellationToken);
        await engine.WarmUpAsync(TestContext.Current.CancellationToken);
        var warmed = await engine.TranscribeWavAsync(wav, TestContext.Current.CancellationToken);

        warmed.Words.ShouldBe(
            (
                await LiveWhisper.Engine.TranscribeWavAsync(
                    wav,
                    TestContext.Current.CancellationToken
                )
            ).Words
        );
    }
}

/// <summary>
/// The Priority Word Pass on the real GPU, over a crosstalk fixture whose swear
/// is spoken wholly under another voice: the primary pass alone does not hear
/// it (docs/05-crosstalk-plan.md), the prompted sub-windows do, and the pass
/// only ever adds words.
/// </summary>
/// <remarks>Opt-in, for the same reasons as <see cref="LiveWhisperTranscriberTests"/>.</remarks>
public sealed class LivePriorityWordPassTests
{
    private const string OptIn =
        "opt-in: set RUN_GPU_TESTS=1 with CUDA, FFmpeg and GGML weights installed";

    /// <summary>"fuck" at 3.627-4.151 s, under the other speaker at equal level.</summary>
    private const string Fixture = "ct_sweep_2_0db.mp3";

    public static bool GpuTestsEnabled => LiveWhisperTranscriberTests.GpuTestsEnabled;

    [Fact(Skip = OptIn, SkipUnless = nameof(GpuTestsEnabled))]
    public async Task HearsTheSwearUnderTheOtherVoice()
    {
        var heard = await HearAsync(
            new PriorityWordSource(PriorityWordList.Default, PriorityWordSource.BuiltInOrigin)
        );

        heard.Words.ShouldContain(word =>
            PriorityWordList.Default.Matches(word.Text) && word.Start < 4.4 && word.End > 3.4
        );
    }

    [Fact(Skip = OptIn, SkipUnless = nameof(GpuTestsEnabled))]
    public async Task KeepsEveryWordThePrimaryPassHeard()
    {
        var without = await HearAsync(null);
        var with = await HearAsync(
            new PriorityWordSource(PriorityWordList.Default, PriorityWordSource.BuiltInOrigin)
        );

        with.Words.Except(without.Words)
            .ShouldAllBe(word => PriorityWordList.Default.Matches(word.Text));
    }

    private static async Task<TranscriptionResult> HearAsync(PriorityWordSource? priorityWords)
    {
        using var engine = LiveWhisper.NewEngine(priorityWords);
        try
        {
            return await new WhisperTranscriber(
                engine,
                new FFmpegAudioPreparer(new FFmpegRunner())
            ).TranscribeAsync(
                MediaFixtures.CrosstalkPath(Fixture),
                TestContext.Current.CancellationToken
            );
        }
        finally
        {
            await engine.ReleaseAsync();
        }
    }
}

/// <summary>
/// The real engine over the real fixtures, built once per process. Only the
/// opt-in facts above touch it, so nothing here runs in CI.
/// </summary>
internal static class LiveWhisper
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly Dictionary<string, TranscriptionResult> Heard = [];
    private static readonly Lazy<WhisperNetEngine> SharedEngine = new(NewEngine);
    private static readonly Lazy<WhisperTranscriber> Transcriber = new(() =>
        new WhisperTranscriber(SharedEngine.Value, new FFmpegAudioPreparer(new FFmpegRunner()))
    );

    /// <summary>The engine behind <see cref="Transcriber"/>, for the windowed contract.</summary>
    public static WhisperNetEngine Engine => SharedEngine.Value;

    public static async Task<TranscriptionResult> TranscribeAsync(string fixtureFileName)
    {
        await Gate.WaitAsync(TestContext.Current.CancellationToken);
        try
        {
            if (!Heard.TryGetValue(fixtureFileName, out var result))
            {
                result = await Transcriber.Value.TranscribeAsync(
                    MediaFixtures.Path(fixtureFileName),
                    TestContext.Current.CancellationToken
                );
                Heard[fixtureFileName] = result;
            }

            return result;
        }
        finally
        {
            Gate.Release();
        }
    }

    public static Task<TranscriptionResult> TranscribeFileAsync(string path) =>
        Transcriber.Value.TranscribeAsync(path, TestContext.Current.CancellationToken);

    public static async Task<IReadOnlyList<Word>> WordsAsync(string fixtureFileName) =>
        (await TranscribeAsync(fixtureFileName)).Words;

    public static Task<TranscriptionResult> RescanAsync(string fixtureFileName) =>
        Transcriber.Value.TranscribeShiftedAsync(
            MediaFixtures.Path(fixtureFileName),
            RescanPass.DefaultOffsetSeconds,
            TestContext.Current.CancellationToken
        );

    /// <summary>
    /// The single-hit fixture at the start and again 75 s in, as an 83 s file:
    /// four windows, and a "damn" in the first and the fourth.
    /// </summary>
    public static async Task<string> LongFileAsync(string directory)
    {
        var fixture = MediaFixtures.Path("single_hit.mp3");
        var longFile = System.IO.Path.Combine(directory, "long.wav");
        await new FFmpegRunner().RunFFmpegAsync(
            [
                "-y",
                "-loglevel",
                "error",
                "-i",
                fixture,
                "-i",
                fixture,
                "-filter_complex",
                "[1]adelay=75000|75000[late];[0][late]amix=inputs=2:normalize=0",
                longFile,
            ],
            TestContext.Current.CancellationToken
        );
        return longFile;
    }

    /// <summary><see cref="LongFileAsync"/> converted to the 16 kHz mono analysis WAV.</summary>
    public static async Task<string> LongAnalysisWavAsync(string directory) =>
        await new FFmpegAudioPreparer(new FFmpegRunner()).PadStartAsync(
            await LongFileAsync(directory),
            0.0,
            TestContext.Current.CancellationToken
        );

    public static WhisperNetEngine NewEngine() => NewEngine(null);

    /// <summary>An engine of its own, running the Priority Word Pass on <paramref name="priorityWords"/>.</summary>
    public static WhisperNetEngine NewEngine(PriorityWordSource? priorityWords)
    {
        var options = new TranscriptionOptions
        {
            Model = Environment.GetEnvironmentVariable("FOULFILTER_TEST_MODEL") ?? "large-v3-turbo",
            Language = "en",
            Device = TranscriptionDevice.Auto,
        };

        // No acquisition delegate: this must resolve installed weights or fail.
        var models = new WhisperModelSource(MediaFixtures.ModelDirectory);

        return new WhisperNetEngine(
            options,
            models,
            NullLogger<WhisperNetEngine>.Instance,
            priorityWords
        );
    }
}

/// <summary>
/// Locates the generated media fixtures and the installed weights, both of which
/// live relative to the repository root rather than to the test assembly.
/// </summary>
internal static class MediaFixtures
{
    private static readonly Lazy<string> Media = new(() =>
        Locate(System.IO.Path.Combine("tests", "fixtures", "media"))
    );

    private static readonly Lazy<string> Crosstalk = new(() =>
        Locate(System.IO.Path.Combine("tests", "fixtures", "crosstalk"))
    );

    public static string Path(string fileName) => System.IO.Path.Combine(Media.Value, fileName);

    public static string CrosstalkPath(string fileName) =>
        System.IO.Path.Combine(Crosstalk.Value, fileName);

    public static string ModelDirectory =>
        Environment.GetEnvironmentVariable("FOULFILTER_MODEL_DIR") is { Length: > 0 } configured
            ? configured
            : Locate("models");

    private static string Locate(string relative)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = System.IO.Path.Combine(directory.FullName, relative);
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException(
            $"Could not find {relative} above {AppContext.BaseDirectory}."
        );
    }
}
