using System.Diagnostics;
using FoulFilterNet.Domain;
using FoulFilterNet.Domain.Abstractions;

namespace FoulFilterNet.Media.Tests;

/// <summary>
/// L01: the whole analysis conversion written to a path the caller chose, so
/// a Watch Session can read the file while FFmpeg is still writing it. It is
/// exactly <see cref="FFmpegAudioPreparer.PadStartAsync"/> with no offset;
/// only who names the output differs.
/// </summary>
public sealed class WhenConvertingTheAnalysisAudioToAChosenPath : IDisposable
{
    private readonly ScratchDirectory _scratch = new();
    private readonly RecordingFFmpegRunner _runner = new();
    private readonly FFmpegAudioPreparer _preparer;
    private readonly string _output;
    private readonly IReadOnlyList<string> _arguments;

    public WhenConvertingTheAnalysisAudioToAChosenPath()
    {
        _preparer = new FFmpegAudioPreparer(_runner, _scratch.File("unused"));
        _output = Path.Combine(_scratch.Path, "session", "analysis.wav");
        _preparer
            .ConvertToAsync("audio.webm", _output, TestContext.Current.CancellationToken)
            .GetAwaiter()
            .GetResult();

        _arguments = _runner.LastFFmpegCall;
        _runner.FFmpegCalls.ShouldHaveSingleItem();
    }

    public void Dispose() => _scratch.Dispose();

    [Fact]
    public void IsAGrowingAudioPreparer() =>
        _preparer.ShouldBeAssignableTo<IGrowingAudioPreparer>();

    [Fact]
    public void RunsTheUnpaddedConversionsCommand() =>
        _arguments.ShouldBe(FFmpegAudioPreparer.BuildPadArguments("audio.webm", 0.0, _output));

    [Fact]
    public void WritesWhereItWasTold() => _arguments[^1].ShouldBe(_output);

    [Fact]
    public void NeverSeeksOrLimits() =>
        (_arguments.Contains("-ss"), _arguments.Contains("-t")).ShouldBe((false, false));

    [Fact]
    public void MakesTheDirectoryItWritesInto() =>
        Directory.Exists(Path.GetDirectoryName(_output)).ShouldBeTrue();

    [Theory]
    [InlineData("", "analysis.wav")]
    [InlineData("  ", "analysis.wav")]
    [InlineData("audio.webm", "")]
    [InlineData("audio.webm", "  ")]
    public async Task RefusesABlankPath(string input, string output) =>
        await Should.ThrowAsync<ArgumentException>(() =>
            _preparer.ConvertToAsync(input, output, TestContext.Current.CancellationToken)
        );
}

public sealed class WhenFFmpegFailsWhileConvertingToAChosenPath : IDisposable
{
    private readonly ScratchDirectory _scratch = new();
    private readonly RecordingFFmpegRunner _runner = new();
    private readonly FFmpegAudioPreparer _preparer;
    private readonly string _output;

    public WhenFFmpegFailsWhileConvertingToAChosenPath()
    {
        _runner.OnFFmpeg = arguments =>
        {
            File.WriteAllText(arguments[^1], "a truncated render");
            throw new FFmpegException("could not decode", 1, "Invalid data found");
        };
        _preparer = new FFmpegAudioPreparer(_runner, _scratch.Path);
        _output = _scratch.File("analysis.wav");
    }

    public void Dispose() => _scratch.Dispose();

    private Task Convert() =>
        _preparer.ConvertToAsync("audio.webm", _output, TestContext.Current.CancellationToken);

    [Fact]
    public async Task SurfacesTheFailure() => await Should.ThrowAsync<FFmpegException>(Convert);

    [Fact]
    public async Task LeavesNoHalfWrittenFileBehind()
    {
        await Should.ThrowAsync<FFmpegException>(Convert);

        File.Exists(_output).ShouldBeFalse();
    }
}

/// <summary>
/// The real FFmpeg, on the kinds of audio yt-dlp hands back and two more: the
/// file written to a chosen path is byte for byte the one
/// <see cref="FFmpegAudioPreparer.PadStartAsync"/> writes, and it can be read
/// while FFmpeg is still writing it, which is what L01 rests on.
/// </summary>
public sealed class WhenTheRealFFmpegConvertsToAChosenPath : IDisposable
{
    private const double SourceSeconds = 150.0;

    private readonly ScratchDirectory _scratch = new();
    private readonly FFmpegRunner _runner = new();
    private readonly FFmpegAudioPreparer _preparer;

    public WhenTheRealFFmpegConvertsToAChosenPath() =>
        _preparer = new FFmpegAudioPreparer(_runner, _scratch.Path);

    public void Dispose() => _scratch.Dispose();

    public static TheoryData<string, string, string> Sources =>
        new()
        {
            { "webm", "libopus", "48000" },
            { "m4a", "aac", "44100" },
            { "mp3", "libmp3lame", "44100" },
            { "wav", "pcm_s16le", "22050" },
        };

    [Theory]
    [MemberData(nameof(Sources))]
    public async Task WritesExactlyWhatPadStartWrites(string extension, string codec, string rate)
    {
        var source = await LongSourceAsync(extension, codec, rate);
        var chosen = _scratch.File($"chosen-{extension}.wav");

        var padded = await _preparer.PadStartAsync(
            source,
            0.0,
            TestContext.Current.CancellationToken
        );
        await _preparer.ConvertToAsync(source, chosen, TestContext.Current.CancellationToken);

        (await File.ReadAllBytesAsync(chosen, TestContext.Current.CancellationToken)).ShouldBe(
            await File.ReadAllBytesAsync(padded, TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public async Task CanBeReadWhileFFmpegIsStillWritingIt()
    {
        var source = await LongSourceAsync("webm", "libopus", "48000", seconds: 300.0);
        var chosen = _scratch.File("growing.wav");

        var converting = _preparer.ConvertToAsync(
            source,
            chosen,
            TestContext.Current.CancellationToken
        );
        var readWhileWriting = false;
        var clock = Stopwatch.StartNew();
        while (!converting.IsCompleted && clock.Elapsed < TimeSpan.FromSeconds(30))
        {
            try
            {
                using var reader = new FileStream(
                    chosen,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite
                );
                if (reader.Length > 1_000_000 && !converting.IsCompleted)
                {
                    readWhileWriting = reader.ReadByte() == 'R';
                    break;
                }
            }
            catch (FileNotFoundException)
            {
                // FFmpeg has not created it yet.
            }

            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        await converting;
        readWhileWriting.ShouldBeTrue();
    }

    /// <summary>A long source made by looping a fixture, encoded as asked.</summary>
    private async Task<string> LongSourceAsync(
        string extension,
        string codec,
        string rate,
        double seconds = SourceSeconds
    )
    {
        var path = _scratch.File($"long-{seconds:F0}.{extension}");
        await _runner.RunFFmpegAsync(
            FFmpegArguments.Quiet(
                "-stream_loop",
                "-1",
                "-i",
                MediaFixtures.Path("audiobook.m4b"),
                "-t",
                Times.ToFixed(seconds),
                "-vn",
                "-ac",
                "2",
                "-ar",
                rate,
                "-acodec",
                codec,
                path
            ),
            TestContext.Current.CancellationToken
        );
        return path;
    }
}
