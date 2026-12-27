using FoulFilterNet.Domain.Abstractions;
using FoulFilterNet.Media;

namespace FoulFilterNet.Sources.Tests;

// S01: a stream another player (Stremio) is playing. A debrid addon's link
// holds the account's key, so nothing outside FFmpeg's command may carry it.

internal static class Streams
{
    public const string Url = "https://addon.example/resolve/SECRETKEY/film.mkv";

    public static VideoRef Register(StreamLinks links, int? audioStream = 2)
    {
        links.TryRegister(Url, audioStream, out var video).ShouldBeTrue();
        return video!;
    }
}

/// <summary>FFmpeg, faked: answers with <see cref="Output"/> or throws <see cref="Failure"/>.</summary>
internal sealed class FakeFFmpeg : IFFmpegRunner
{
    public List<IReadOnlyList<string>> Commands { get; } = [];

    public string Output { get; set; } =
        """{"streams":[{"codec_type":"audio"}],"format":{"duration":"5400.5"}}""";

    public FFmpegException? Failure { get; set; }

    public static FFmpegException Refused { get; } =
        new(
            $"ffmpeg -i {Streams.Url} exited with code 1",
            1,
            $"{Streams.Url}: Server returned 403 (via HTTPS://cdn.example/d/SECRETKEY/x)"
        );

    public Task<FFmpegResult> RunFFmpegAsync(
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken = default
    )
    {
        Commands.Add(arguments);
        return Failure is null
            ? Task.FromResult(new FFmpegResult(0, Output, string.Empty))
            : Task.FromException<FFmpegResult>(Failure);
    }

    public Task<FFmpegResult> RunFFprobeAsync(
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken = default
    ) => RunFFmpegAsync(arguments, cancellationToken);
}

public class WhenAStreamLinkIsRegistered
{
    private readonly StreamLinks _links = new();
    private readonly VideoRef _video;

    public WhenAStreamLinkIsRegistered() => _video = Streams.Register(_links);

    [Fact]
    public void IsAStream() => _video.IsStream.ShouldBeTrue();

    [Fact]
    public void KeepsTheLinkOutOfItsKey() => _video.Key.ShouldMatch("^stream-[0-9a-f]{64}$");

    [Fact]
    public void IsTheSameVideoNextTime() => Streams.Register(new StreamLinks()).ShouldBe(_video);

    [Fact]
    public void IsAnotherVideoInAnotherLanguage() =>
        Streams.Register(_links, audioStream: 3).ShouldNotBe(_video);

    [Fact]
    public void ResolvesItsStandInPath()
    {
        _links.TryResolve(StreamLinks.PathOf(_video), out var link).ShouldBeTrue();
        link!.Url.ShouldBe(Streams.Url);
    }

    [Fact]
    public void DoesNotPrintTheLink()
    {
        _links.TryResolve(StreamLinks.PathOf(_video), out var link).ShouldBeTrue();
        link!.ToString().ShouldNotContain("SECRETKEY");
    }

    [Fact]
    public void ResolvesNoOrdinaryPath() => _links.TryResolve(@"C:\a.mkv", out _).ShouldBeFalse();

    [Fact]
    public void IsNeverAcceptedByTheNetworkFactory() =>
        VideoRef.TryCreate("stream", _video.Id, out _).ShouldBeFalse();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("film.mkv")]
    [InlineData(@"C:\film.mkv")]
    [InlineData("file:///etc/passwd")]
    [InlineData("concat:a|b")]
    [InlineData("ftp://host/film.mkv")]
    [InlineData("-i")]
    [InlineData("http://host/a\nb")]
    public void RefusesAnythingButAnHttpLink(string? url) =>
        _links.TryRegister(url, null, out _).ShouldBeFalse();

    [Fact]
    public void RefusesANegativeAudioStream() =>
        _links.TryRegister(Streams.Url, -1, out _).ShouldBeFalse();
}

public class WhenAStreamIsFetched
{
    private readonly FakeFFmpeg _ffmpeg = new();
    private readonly StreamLinks _links = new();
    private readonly StreamAudioSource _source;
    private readonly VideoRef _video;

    public WhenAStreamIsFetched()
    {
        _source = new StreamAudioSource(
            new YtDlpAudioSource(new FakeProcessRunner(), new SourcesOptions()),
            _ffmpeg,
            _links
        );
        _video = Streams.Register(_links);
    }

    private Task<WebAudio> Fetch() =>
        _source.FetchAudioAsync(_video, "unused", TestContext.Current.CancellationToken);

    [Fact]
    public async Task ReportsItsLength() => (await Fetch()).DurationSeconds.ShouldBe(5400.5);

    [Fact]
    public async Task StandsInForTheFile() =>
        (await Fetch()).AudioPath.ShouldBe(StreamLinks.PathOf(_video));

    [Fact]
    public async Task ProbesTheLink()
    {
        await Fetch();
        _ffmpeg.Commands.Single()[^1].ShouldBe(Streams.Url);
    }

    [Fact]
    public async Task RefusesALiveStream()
    {
        _ffmpeg.Output = """{"streams":[{"codec_type":"audio"}],"format":{}}""";
        (await Should.ThrowAsync<WebAudioException>(Fetch)).IsUnsupported.ShouldBeTrue();
    }

    [Fact]
    public async Task SaysWhyItFailed()
    {
        _ffmpeg.Failure = FakeFFmpeg.Refused;
        (await Should.ThrowAsync<WebAudioException>(Fetch)).Reason.ShouldContain("403");
    }

    [Fact]
    public async Task NeverRepeatsTheLinkInAFailure()
    {
        _ffmpeg.Failure = FakeFFmpeg.Refused;
        (await Should.ThrowAsync<WebAudioException>(Fetch))
            .ToString()
            .ShouldNotContain("SECRETKEY");
    }
}

public class WhenAStreamIsConverted
{
    private readonly FakeFFmpeg _ffmpeg = new();
    private readonly StreamLinks _links = new();
    private readonly StreamAudioPreparer _preparer;
    private readonly string _path;
    private readonly string _wav = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.wav");

    public WhenAStreamIsConverted()
    {
        _preparer = new StreamAudioPreparer(new FFmpegAudioPreparer(_ffmpeg), _ffmpeg, _links);
        _path = StreamLinks.PathOf(Streams.Register(_links));
    }

    private Task Convert(string path) =>
        _preparer.ConvertToAsync(path, _wav, TestContext.Current.CancellationToken);

    [Fact]
    public async Task RunsExactlyThisCommand()
    {
        await Convert(_path);
        _ffmpeg
            .Commands.Single()
            .ShouldBe([
                "-y",
                "-loglevel",
                "error",
                .. StreamAudioPreparer.InputOptions,
                "-i",
                Streams.Url,
                "-map",
                "0:2",
                "-af",
                "aresample=async=1:first_pts=0",
                "-ac",
                "1",
                "-ar",
                "16000",
                "-acodec",
                "pcm_s16le",
                _wav,
            ]);
    }

    [Fact]
    public void TakesTheFirstAudioWhenNoneIsNamed() =>
        StreamAudioPreparer
            .BuildArguments(new StreamLink(Streams.Url, null), _wav)
            .ShouldContain("0:a:0");

    [Fact]
    public async Task LeavesAnOrdinaryFileToTheRealPreparer()
    {
        await Convert("audio.webm");
        _ffmpeg
            .Commands.Single()
            .ShouldBe(FFmpegAudioPreparer.BuildPadArguments("audio.webm", 0.0, _wav));
    }

    [Fact]
    public async Task NeverRepeatsTheLinkInAFailure()
    {
        _ffmpeg.Failure = FakeFFmpeg.Refused;
        (await Should.ThrowAsync<FFmpegException>(() => Convert(_path)))
            .ToString()
            .ShouldNotContain("SECRETKEY");
    }
}
