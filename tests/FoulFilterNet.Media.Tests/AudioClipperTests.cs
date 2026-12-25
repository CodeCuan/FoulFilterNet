namespace FoulFilterNet.Media.Tests;

public class WhenBuildingAClipCommand
{
    private readonly IReadOnlyList<string> _arguments = FFmpegAudioClipper.BuildArguments(
        "in.webm",
        22,
        72,
        "out.flac"
    );

    private string Filter => _arguments[_arguments.ToList().IndexOf("-af") + 1];

    /// <summary>An input seek is 8 ms late on opus.</summary>
    [Fact]
    public void NeverSeeksTheInput() => _arguments.ShouldNotContain("-ss");

    [Fact]
    public void TrimsTheDecodedAudio() => Filter.ShouldContain("atrim=start=22.000:end=72.000");

    [Fact]
    public void CountsTimeInSamplesAsTheAnalysisWavDoes() =>
        Filter.ShouldStartWith("asetpts=N/SR/TB,");

    [Fact]
    public void WritesFlac() =>
        _arguments[_arguments.ToList().IndexOf("-c:a") + 1].ShouldBe("flac");

    [Fact]
    public void KeepsTheSourcesSampleRate() => _arguments.ShouldNotContain("-ar");

    [Fact]
    public void KeepsTheSourcesChannels() => _arguments.ShouldNotContain("-ac");

    [Fact]
    public void WithoutAnEndRunsToTheEndOfTheAudio() =>
        FFmpegAudioClipper
            .BuildArguments("in.webm", 22, null, "out.flac")
            .ShouldNotContain(argument => argument.Contains(":end=", StringComparison.Ordinal));
}

public sealed class WhenACutFails : IDisposable
{
    private readonly ScratchDirectory _scratch = new();
    private readonly string _output;

    public WhenACutFails()
    {
        _output = _scratch.File("clip.flac");
        var runner = new RecordingFFmpegRunner
        {
            OnFFmpeg = _ =>
            {
                File.WriteAllText(_output, "half a clip");
                throw new FFmpegException("no");
            },
        };
        Should.Throw<FFmpegException>(() =>
            new FFmpegAudioClipper(runner)
                .CutAsync("in.webm", 0, 5, _output, TestContext.Current.CancellationToken)
                .GetAwaiter()
                .GetResult()
        );
    }

    [Fact]
    public void LeavesNoHalfClip() => File.Exists(_output).ShouldBeFalse();

    public void Dispose() => _scratch.Dispose();
}

/// <summary>
/// The real FFmpeg on a stereo opus file: silence but for a tone from 30.0 to
/// 30.5 s. Opus because that is what YouTube serves and what an input seek gets wrong.
/// </summary>
public sealed class WhenTheRealFFmpegCutsAClip : IDisposable
{
    private const int SampleRate = 48000;
    private const double ToneStart = 30.0;
    private const double ToneEnd = 30.5;
    private const double ClipStart = 22.0;
    private const double ClipEnd = 45.0;

    private readonly ScratchDirectory _scratch = new();
    private readonly FFmpegRunner _runner = new();
    private readonly string _clip;
    private readonly short[] _source;
    private readonly short[] _samples;
    private readonly string _format;
    private readonly double _toTheEnd;

    public WhenTheRealFFmpegCutsAClip()
    {
        var source = _scratch.File("source.webm");
        _clip = _scratch.File("clip.flac");
        var tail = _scratch.File("tail.flac");
        Run(
            "-f",
            "lavfi",
            "-i",
            "aevalsrc='0.8*sin(2*PI*1000*t)*between(t,30,30.5)|0.8*sin(2*PI*1000*t)*between(t,30,30.5)':s=48000:d=60",
            "-c:a",
            "libopus",
            "-b:a",
            "128k",
            source
        );

        var clipper = new FFmpegAudioClipper(_runner);
        clipper.CutAsync(source, ClipStart, ClipEnd, _clip).GetAwaiter().GetResult();
        clipper.CutAsync(source, 44.0, null, tail).GetAwaiter().GetResult();

        _source = Pcm(source, "source.wav");
        _samples = Pcm(_clip, "clip.wav");
        _toTheEnd = Pcm(tail, "tail.wav").Length / (2.0 * SampleRate);
        _format = _runner
            .RunFFprobeAsync([
                "-v",
                "error",
                "-show_entries",
                "stream=codec_name,sample_rate,channels",
                "-of",
                "csv=p=0",
                _clip,
            ])
            .GetAwaiter()
            .GetResult()
            .StandardOutput.Trim();
    }

    public void Dispose() => _scratch.Dispose();

    [Fact]
    public void IsFlacAtTheSourcesRateAndChannels() => _format.ShouldBe("flac,48000,2");

    [Fact]
    public void IsExactlyAsLongAsAsked() =>
        (_samples.Length / 2).ShouldBe((int)((ClipEnd - ClipStart) * SampleRate));

    [Fact]
    public void ItsContentStartsWhereItShould() =>
        FirstLoud(_samples).ShouldBe(ToneStart - ClipStart, 0.003);

    [Fact]
    public void ItsContentEndsWhereItShould() =>
        LastLoud(_samples).ShouldBe(ToneEnd - ClipStart, 0.003);

    /// <summary>The analysis WAV is this same whole-file decode, so the clip sits on its timeline.</summary>
    [Fact]
    public void SitsToTheSampleWhereAWholeFileDecodePutsIt()
    {
        var offset = (int)(ClipStart * SampleRate) * 2;
        Enumerable
            .Range(0, _samples.Length)
            .Count(i => Math.Abs(_samples[i] - _source[offset + i]) > 1)
            .ShouldBe(0);
    }

    [Fact]
    public void WithoutAnEndRunsToTheLastSample() =>
        _toTheEnd.ShouldBe((_source.Length / (2.0 * SampleRate)) - 44.0, 0.0001);

    private short[] Pcm(string input, string name)
    {
        var wav = _scratch.File(name);
        Run("-i", input, "-c:a", "pcm_s16le", wav);
        return PcmWav.Samples(wav);
    }

    private static double FirstLoud(short[] samples) =>
        Array.FindIndex(samples, s => Math.Abs((int)s) > 8000) / (2.0 * SampleRate);

    private static double LastLoud(short[] samples) =>
        Array.FindLastIndex(samples, s => Math.Abs((int)s) > 8000) / (2.0 * SampleRate);

    private void Run(params string[] arguments) =>
        _runner.RunFFmpegAsync(FFmpegArguments.Quiet(arguments)).GetAwaiter().GetResult();
}
