using FoulFilterNet.Media;

namespace FoulFilterNet.Transcription.Tests;

/// <summary>
/// L01: an analysis WAV opened while FFmpeg is still writing it. The header's
/// sizes are FFmpeg's placeholders, a writer holds the file open, and 100 s
/// of the 400 s yt-dlp claimed are on disk.
/// </summary>
public sealed class WhenOpeningAnAnalysisWavStillBeingWritten : IDisposable
{
    private const int Rate = 16000;
    private const double Planned = 400.0;

    private readonly TempDirectory _directory = new();
    private readonly FileStream _writer;
    private readonly AnalysisWav _sut;
    private readonly AnalysisWav _finished;

    public WhenOpeningAnAnalysisWavStillBeingWritten()
    {
        var growing = Path.Combine(_directory.Path, "growing.wav");
        var finished = Path.Combine(_directory.Path, "finished.wav");
        TestWav.WriteGrowing(growing, 100L * Rate, Sample);
        TestWav.Write(finished, 400L * Rate, Sample, withListChunk: true);

        // Held open for writing the whole time, as FFmpeg holds its output.
        _writer = new FileStream(growing, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);

        _sut = AnalysisWav
            .OpenGrowingAsync(growing, Planned, TestContext.Current.CancellationToken)
            .Result!;
        _finished = AnalysisWav.OpenAsync(finished, TestContext.Current.CancellationToken).Result;
    }

    public void Dispose()
    {
        _sut.Dispose();
        _finished.Dispose();
        _writer.Dispose();
        _directory.Dispose();
    }

    /// <summary>Noise, so a window read from the wrong place cannot match by chance.</summary>
    private static short Sample(long frame, int channel) =>
        (short)((frame * 7919 + channel * 104729) % 65536 - 32768);

    private void Append(long fromFrame, long toFrame)
    {
        _writer.Write(TestWav.Frames(fromFrame, toFrame, Sample));
        _writer.Flush();
    }

    [Fact]
    public void Opens() => _sut.ShouldNotBeNull();

    [Fact]
    public void PlansTheClaimedLength() =>
        _sut.Windows.ShouldBe(TranscriptionWindows.Plan(Planned));

    [Fact]
    public void GivesTheClaimedLengthAsItsDuration() => _sut.DurationSeconds.ShouldBe(Planned);

    [Fact]
    public void MeasuresWhatIsWrittenFromTheFileNotTheHeader() =>
        _sut.WrittenSeconds.ShouldBe(100.0);

    [Fact]
    public void MeasuresAgainAsTheFileGrows()
    {
        Append(100L * Rate, 150L * Rate);

        _sut.WrittenSeconds.ShouldBe(150.0);
    }

    [Fact]
    public void CountsOnlyWholeFrames()
    {
        _writer.Write([0x12]);
        _writer.Flush();

        _sut.WrittenSeconds.ShouldBe(100.0);
    }

    [Fact]
    public async Task ReadsAWrittenWindowAsTheFinishedFileDoes() =>
        (await _sut.ReadWindowAsync(2, TestContext.Current.CancellationToken)).ShouldBe(
            await _finished.ReadWindowAsync(2, TestContext.Current.CancellationToken)
        );

    [Fact]
    public async Task ReadsAWindowEndingOnTheLastWrittenFrame()
    {
        // Window 3 is [66, 94): a file of exactly 94 s holds all of it.
        using var exact = await OpenExactlyAsync(94L * Rate);

        (await exact.ReadWindowAsync(3, TestContext.Current.CancellationToken)).ShouldBe(
            await _finished.ReadWindowAsync(3, TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public async Task RefusesAWindowThatIsNotWrittenYet() =>
        await Should.ThrowAsync<InvalidOperationException>(() =>
            _sut.ReadWindowAsync(4, TestContext.Current.CancellationToken)
        );

    [Fact]
    public async Task RefusesAWindowOneFrameShortOfWritten()
    {
        using var short1 = await OpenExactlyAsync(94L * Rate - 1);

        await Should.ThrowAsync<InvalidOperationException>(() =>
            short1.ReadWindowAsync(3, TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public async Task ReadsThatWindowOnceItIsWritten()
    {
        Append(100L * Rate, 120L * Rate);

        (await _sut.ReadWindowAsync(4, TestContext.Current.CancellationToken)).ShouldBe(
            await _finished.ReadWindowAsync(4, TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public void LeavesTheWriterWriting()
    {
        Append(100L * Rate, 101L * Rate);

        _writer.Length.ShouldBeGreaterThan(101L * Rate * sizeof(short));
    }

    /// <summary>A second growing file holding exactly <paramref name="frames"/> frames.</summary>
    private async Task<AnalysisWav> OpenExactlyAsync(long frames)
    {
        var path = Path.Combine(_directory.Path, $"exact-{frames}.wav");
        TestWav.WriteGrowing(path, frames, Sample);
        return (
            await AnalysisWav.OpenGrowingAsync(path, Planned, TestContext.Current.CancellationToken)
        )!;
    }
}

/// <summary>
/// FFmpeg creates its output before it writes the header, and writes in
/// buffered blocks, so for a moment there is a file with no usable header.
/// Opening it then answers "not yet" rather than failing.
/// </summary>
public sealed class WhenAGrowingAnalysisWavHasNoHeaderYet : IDisposable
{
    private readonly TempDirectory _directory = new();
    private readonly byte[] _header;

    public WhenAGrowingAnalysisWavHasNoHeaderYet()
    {
        var complete = Path.Combine(_directory.Path, "complete.wav");
        TestWav.WriteGrowing(complete, 0, (_, _) => 0);
        _header = File.ReadAllBytes(complete);
    }

    public void Dispose() => _directory.Dispose();

    private static Task<AnalysisWav?> OpenAsync(string path) =>
        AnalysisWav.OpenGrowingAsync(path, 400.0, TestContext.Current.CancellationToken);

    private string Holding(int bytes)
    {
        var path = Path.Combine(_directory.Path, $"partial-{bytes}.wav");
        File.WriteAllBytes(path, _header[..bytes]);
        return path;
    }

    [Fact]
    public async Task SaysNotYetBeforeTheFileExists() =>
        (await OpenAsync(Path.Combine(_directory.Path, "missing.wav"))).ShouldBeNull();

    [Fact]
    public async Task SaysNotYetForAnEmptyFile() => (await OpenAsync(Holding(0))).ShouldBeNull();

    [Theory]
    [InlineData(11)]
    [InlineData(20)]
    [InlineData(36)]
    [InlineData(50)]
    public async Task SaysNotYetForHalfAHeader(int bytes) =>
        (await OpenAsync(Holding(bytes))).ShouldBeNull();

    [Fact]
    public async Task SaysNotYetUntilTheDataChunksHeaderIsWhole() =>
        (await OpenAsync(Holding(_header.Length - 1))).ShouldBeNull();

    [Fact]
    public async Task OpensOnceTheHeaderIsWhole()
    {
        using var wav = await OpenAsync(Holding(_header.Length));

        wav!.WrittenSeconds.ShouldBe(0.0);
    }

    [Fact]
    public async Task RefusesAFileThatIsNotAWav()
    {
        var path = Path.Combine(_directory.Path, "not.wav");
        await File.WriteAllTextAsync(
            path,
            new string('x', 4096),
            TestContext.Current.CancellationToken
        );

        await Should.ThrowAsync<InvalidDataException>(() => OpenAsync(path));
    }
}

public sealed class WhenAGrowingAnalysisWavIsNotSixteenBit : IDisposable
{
    private readonly TempDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    [Fact]
    public async Task RefusesIt()
    {
        var path = Path.Combine(_directory.Path, "float.wav");
        TestWav.WriteRaw(path, new byte[16000 * 4], 16000, 1, bitsPerSample: 32);

        await Should.ThrowAsync<NotSupportedException>(() =>
            AnalysisWav.OpenGrowingAsync(path, 400.0, TestContext.Current.CancellationToken)
        );
    }
}

/// <summary>A finished file is all written.</summary>
public sealed class WhenAskingAFinishedAnalysisWavWhatIsWritten : IDisposable
{
    private readonly TempDirectory _directory = new();
    private readonly AnalysisWav _sut;

    public WhenAskingAFinishedAnalysisWavWhatIsWritten()
    {
        var path = Path.Combine(_directory.Path, "finished.wav");
        TestWav.Write(path, 60L * 16000, (_, _) => 1, withListChunk: true);
        _sut = AnalysisWav.OpenAsync(path, TestContext.Current.CancellationToken).Result;
    }

    public void Dispose()
    {
        _sut.Dispose();
        _directory.Dispose();
    }

    [Fact]
    public void SaysAllOfIt() => _sut.WrittenSeconds.ShouldBe(_sut.DurationSeconds);
}

/// <summary>
/// The promise L01 rests on, with the real FFmpeg: windows read from the
/// analysis WAV while FFmpeg is still writing it are byte for byte the
/// windows the finished file gives. Five minutes of Opus in WebM, as yt-dlp
/// hands back, take FFmpeg most of a second to convert; the first three
/// windows are on disk within a third of it.
/// </summary>
public sealed class WhenReadingAWavTheRealFFmpegIsStillWriting : IDisposable
{
    private const double SourceSeconds = 300.0;
    private const int Windows = 3;

    private readonly TempDirectory _directory = new();
    private readonly List<float[]> _whileWriting = [];
    private readonly List<float[]> _finished = [];
    private readonly bool _stillWritingAfterTheReads;
    private readonly double _writtenWhenRead;
    private readonly double _finishedDuration;
    private readonly IReadOnlyList<TranscriptionWindow> _growingPlan;
    private readonly IReadOnlyList<TranscriptionWindow> _finishedPlan;

    public WhenReadingAWavTheRealFFmpegIsStillWriting()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var runner = new FFmpegRunner();
        var source = Path.Combine(_directory.Path, "audio.webm");
        runner
            .RunFFmpegAsync(
                FFmpegArguments.Quiet(
                    "-stream_loop",
                    "-1",
                    "-i",
                    MediaFixtures.Path("audiobook.m4b"),
                    "-t",
                    "300",
                    "-vn",
                    "-ac",
                    "2",
                    "-ar",
                    "48000",
                    "-acodec",
                    "libopus",
                    source
                ),
                cancellation
            )
            .GetAwaiter()
            .GetResult();

        var wav = Path.Combine(_directory.Path, "analysis.wav");
        var converting = new FFmpegAudioPreparer(runner, _directory.Path).ConvertToAsync(
            source,
            wav,
            cancellation
        );

        using (var growing = OpenWhenThereAsync(wav, converting).GetAwaiter().GetResult())
        {
            while (
                TranscriptionWindows.HearableWhileWriting(growing.WrittenSeconds, SourceSeconds)
                < Windows
            )
            {
                Thread.Sleep(2);
            }

            for (var i = 0; i < Windows; i++)
            {
                _whileWriting.Add(
                    growing.ReadWindowAsync(i, cancellation).GetAwaiter().GetResult()
                );
            }

            _writtenWhenRead = growing.WrittenSeconds;
            _stillWritingAfterTheReads = !converting.IsCompleted;
            _growingPlan = growing.Windows;
        }

        converting.GetAwaiter().GetResult();
        using var finished = AnalysisWav.OpenAsync(wav, cancellation).GetAwaiter().GetResult();
        for (var i = 0; i < Windows; i++)
        {
            _finished.Add(finished.ReadWindowAsync(i, cancellation).GetAwaiter().GetResult());
        }

        _finishedDuration = finished.DurationSeconds;
        _finishedPlan = finished.Windows;
    }

    public void Dispose() => _directory.Dispose();

    private static async Task<AnalysisWav> OpenWhenThereAsync(string wav, Task converting)
    {
        while (true)
        {
            if (
                await AnalysisWav.OpenGrowingAsync(
                    wav,
                    SourceSeconds,
                    TestContext.Current.CancellationToken
                ) is
                { } opened
            )
            {
                return opened;
            }

            converting.IsCompleted.ShouldBeFalse("FFmpeg finished before its header was seen.");
            await Task.Delay(2, TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public void ReadTheWindowsWhileFFmpegWasStillWriting() =>
        _stillWritingAfterTheReads.ShouldBeTrue();

    [Fact]
    public void ReadThemBeforeTheWholeFileWasOnDisk() =>
        _writtenWhenRead.ShouldBeLessThan(_finishedDuration);

    [Fact]
    public void PlansThemAsTheFinishedFileDoes() =>
        _growingPlan.Take(Windows).ShouldBe(_finishedPlan.Take(Windows));

    [Fact]
    public void ReadsEachExactlyAsTheFinishedFileDoes()
    {
        for (var i = 0; i < Windows; i++)
        {
            _whileWriting[i].ShouldBe(_finished[i], $"window {i}");
        }
    }

    [Fact]
    public void ReadsWholeWindows() =>
        _whileWriting.ShouldAllBe(w =>
            w.Length == (int)(TranscriptionWindows.LengthSeconds * 16000)
        );
}
