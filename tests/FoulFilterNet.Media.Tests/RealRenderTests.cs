using System.Buffers.Binary;
using System.Globalization;
using FoulFilterNet.Domain;

namespace FoulFilterNet.Media.Tests;

/// <summary>Reads the 16-bit samples out of a PCM WAV, whatever chunks precede them.</summary>
internal static class PcmWav
{
    public static short[] Samples(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var offset = 12;
        while (offset + 8 <= bytes.Length)
        {
            var id = System.Text.Encoding.ASCII.GetString(bytes, offset, 4);
            var size = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset + 4));
            if (id == "data")
            {
                var data = bytes.AsSpan(offset + 8, Math.Min(size, bytes.Length - offset - 8));
                var samples = new short[data.Length / 2];
                for (var i = 0; i < samples.Length; i++)
                {
                    samples[i] = BinaryPrimitives.ReadInt16LittleEndian(data[(2 * i)..]);
                }

                return samples;
            }

            offset += 8 + size + (size & 1);
        }

        throw new InvalidDataException($"No data chunk in {path}.");
    }
}

/// <summary>
/// The one-filter mute graph on the real FFmpeg, sample for sample. FFmpeg
/// evaluates <c>eval=frame</c> once per decoded frame, at the frame's start, as
/// the per-Hit chain's <c>enable</c> was: a frame is muted whole when it starts
/// inside a Hit and left whole otherwise. So "exactly the Hit spans" means
/// exactly the frames that start inside them, which this pins to the sample,
/// and the legacy chain is rendered beside it to show nothing moved.
/// </summary>
public sealed class WhenTheRealFFmpegMutesHits : IDisposable
{
    private const int SampleRate = 16000;

    private static readonly Hit[] Hits = [new("damn", 1.0, 1.5), new("hell", 2.5, 2.9)];

    private readonly ScratchDirectory _scratch = new();
    private readonly FFmpegRunner _runner = new();
    private readonly short[] _source;
    private readonly short[] _muted;
    private readonly bool[] _inMutedFrame;
    private readonly int _frameSamples;

    public WhenTheRealFFmpegMutesHits()
    {
        var source = _scratch.File("tone.wav");
        var output = _scratch.File("muted.wav");

        // Offset so no sample is zero: a muted sample is then always a changed one.
        Run(
            "-f",
            "lavfi",
            "-i",
            $"aevalsrc='0.25+0.5*sin(2*PI*440*t)':s={SampleRate.ToString(CultureInfo.InvariantCulture)}:d=4",
            "-c:a",
            "pcm_s16le",
            source
        );

        new MediaEditor(_runner, new FFprobeMediaProber(_runner))
            .CensorAudioAsync(source, Hits, CensorMethod.Silence, output, _scratch.File("job"))
            .GetAwaiter()
            .GetResult();

        _frameSamples = int.Parse(
            _runner
                .RunFFprobeAsync([
                    "-v",
                    "error",
                    "-select_streams",
                    "a",
                    "-show_entries",
                    "packet=duration",
                    "-read_intervals",
                    "%+#1",
                    "-of",
                    "csv=p=0",
                    source,
                ])
                .GetAwaiter()
                .GetResult()
                .StandardOutput.Trim(),
            CultureInfo.InvariantCulture
        );
        _source = PcmWav.Samples(source);
        _muted = PcmWav.Samples(output);
        _inMutedFrame = [.. Enumerable.Range(0, _source.Length).Select(InMutedFrame)];

        _source.ShouldNotContain((short)0);
        _frameSamples.ShouldBeGreaterThan(1);
    }

    public void Dispose() => _scratch.Dispose();

    private bool InMutedFrame(int sample)
    {
        var frameStart = sample / _frameSamples * _frameSamples / (double)SampleRate;
        return Hits.Any(hit => hit.Start <= frameStart && frameStart <= hit.End);
    }

    private void Run(params string[] arguments) =>
        _runner.RunFFmpegAsync(FFmpegArguments.Quiet(arguments)).GetAwaiter().GetResult();

    [Fact]
    public void KeepsEverySample() => _muted.Length.ShouldBe(_source.Length);

    [Fact]
    public void MutesExactlyTheFramesThatStartInsideAHit() =>
        Enumerable
            .Range(0, _source.Length)
            .Where(i => (_muted[i] == 0) != _inMutedFrame[i])
            .ShouldBeEmpty();

    [Fact]
    public void LeavesEverySampleOutsideThoseFramesAsItWas() =>
        Enumerable
            .Range(0, _source.Length)
            .Where(i => !_inMutedFrame[i] && _muted[i] != _source[i])
            .ShouldBeEmpty();

    [Fact]
    public void SilencesEverySampleFromAHitsFirstFrameBoundaryToTheEndOfTheFrameItEndsIn()
    {
        var first = (int)Math.Ceiling(Hits[0].Start * SampleRate / _frameSamples) * _frameSamples;
        var last = ((int)(Hits[0].End * SampleRate) / _frameSamples + 1) * _frameSamples;

        _muted[first..last].ShouldAllBe(sample => sample == 0);
    }

    [Fact]
    public void LeavesTheStartOfAHitAudibleUpToItsFirstFrameBoundary() =>
        _muted[(int)(Hits[1].Start * SampleRate)]
            .ShouldBe(_source[(int)(Hits[1].Start * SampleRate)]);

    [Fact]
    public void MutesTheSameSamplesTheLegacyPerHitChainMuted()
    {
        var legacy = _scratch.File("legacy.wav");
        Run(
            "-i",
            _scratch.File("tone.wav"),
            "-filter_complex",
            "[0:a]volume=enable='between(t,1.0,1.5)':volume=0,"
                + "volume=enable='between(t,2.5,2.9)':volume=0[aout]",
            "-map",
            "[aout]",
            legacy
        );

        PcmWav.Samples(legacy).ShouldBe(_muted);
    }
}

/// <summary>
/// L03's regression: 2,000 Hits is a graph no command line can carry (Windows
/// stops at 32,767 characters, about 590 mute Hits). As a script every method
/// renders. The file is short and the Hits dense because bleep's cost is Hits
/// times length: 2,000 tones mixed over 30 s took 74 s; over 4.5 s, a few.
/// </summary>
public sealed class WhenTheRealFFmpegRendersTwoThousandHits : IDisposable
{
    private readonly ScratchDirectory _scratch = new();
    private readonly FFmpegRunner _runner = new();
    private readonly MediaEditor _editor;
    private readonly string _source;
    private readonly IReadOnlyList<Hit> _hits;

    public WhenTheRealFFmpegRendersTwoThousandHits()
    {
        _source = _scratch.File("tone.wav");
        _runner
            .RunFFmpegAsync(
                FFmpegArguments.Quiet(
                    "-f",
                    "lavfi",
                    "-i",
                    "sine=frequency=440:sample_rate=16000:duration=4.5",
                    "-c:a",
                    "pcm_s16le",
                    _source
                )
            )
            .GetAwaiter()
            .GetResult();
        _editor = new MediaEditor(_runner, new FFprobeMediaProber(_runner));
        _hits =
        [
            .. Enumerable.Range(0, 2000).Select(i => new Hit("x", i * 0.002, i * 0.002 + 0.001)),
        ];

        _hits.Count.ShouldBe(2000);
    }

    public void Dispose() => _scratch.Dispose();

    public static TheoryData<CensorMethod> Methods =>
        new() { CensorMethod.Silence, CensorMethod.Bleep, CensorMethod.Remove };

    [Theory]
    [MemberData(nameof(Methods))]
    public async Task Renders(CensorMethod method)
    {
        var output = _scratch.File($"{method}.wav");

        await _editor.CensorAudioAsync(
            _source,
            _hits,
            method,
            output,
            _scratch.File("job"),
            TestContext.Current.CancellationToken
        );

        new FileInfo(output).Length.ShouldBeGreaterThan(44);
    }
}
