using System.Net;
using System.Text;
using System.Text.Json;
using FoulFilterNet.Domain.Abstractions;
using FoulFilterNet.Media;
using FoulFilterNet.Transcription;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace FoulFilterNet.Web.Tests;

/// <summary>FFmpeg, faked: every link lasts 20 s, or is refused the way FFmpeg refuses one.</summary>
internal sealed class StubFFmpeg : IFFmpegRunner
{
    public bool Refuses { get; set; }

    public Task<FFmpegResult> RunFFmpegAsync(
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken = default
    ) => Answer(arguments);

    public Task<FFmpegResult> RunFFprobeAsync(
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken = default
    ) => Answer(arguments);

    private Task<FFmpegResult> Answer(IReadOnlyList<string> arguments)
    {
        var command = string.Join(' ', arguments);
        return Refuses
            ? Task.FromException<FFmpegResult>(new FFmpegException(command, 1, command))
            : Task.FromResult(
                new FFmpegResult(
                    0,
                    """{"streams":[{"codec_type":"audio"}],"format":{"duration":"20"}}""",
                    string.Empty
                )
            );
    }
}

/// <summary>The real host with streams switched on, and FFmpeg and the GPU stubbed.</summary>
internal sealed class StreamApplication : WebApplicationFactory<Program>
{
    private readonly TempDirectory _data = new();

    public StubFFmpeg FFmpeg { get; } = new();

    public CapturingLoggerProvider Logs { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var badWords = Path.Combine(_data.Path, "bad_words.txt");
        File.WriteAllText(badWords, "damn" + Environment.NewLine);
        builder.UseSetting("Storage:DataDirectory", _data.Path);
        builder.UseSetting("Storage:BadWordsPath", badWords);
        builder.UseSetting("Watch:Streams:Enabled", "true");
        builder.ConfigureLogging(logging => logging.AddProvider(Logs));
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IFFmpegRunner>();
            services.AddSingleton<IFFmpegRunner>(FFmpeg);
            services.RemoveAll<IWhisperEngine>();
            services.AddSingleton<IWhisperEngine>(new StubWhisperEngine());
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _data.Dispose();
        }
    }
}

/// <summary>S01: what the mpv script in <c>stremio/</c> talks to.</summary>
public sealed class WhenAStreamIsWatched : IDisposable
{
    private const string Good =
        """{"url":"https://addon.example/SECRETKEY/film.mkv","audio_stream":1,"position":3.5}""";

    private readonly StreamApplication _app = new();
    private readonly HttpClient _client;

    public WhenAStreamIsWatched() => _client = _app.CreateClient();

    public void Dispose()
    {
        _client.Dispose();
        _app.Dispose();
    }

    private async Task<HttpResponseMessage> Post(string json, string type = "application/json")
    {
        using var content = new StringContent(json, Encoding.UTF8, type);
        return await _client.PostAsync(
            new Uri("/watch/stream", UriKind.Relative),
            content,
            WatchApi.Token
        );
    }

    private async Task<JsonElement> WaitFor(string state)
    {
        for (var tries = 0; tries < 500; tries++)
        {
            var view = await Api.ReadAsync(await Post(Good));
            if (view.GetProperty("state").GetString() == state)
            {
                return view;
            }

            await Task.Delay(10, WatchApi.Token);
        }

        throw new TimeoutException($"The stream never reached '{state}'.");
    }

    [Fact]
    public async Task CompletesWithItsHits() =>
        (await WaitFor("complete")).GetProperty("hits").GetArrayLength().ShouldBe(1);

    [Fact]
    public async Task NeverAnswersWithTheLink() =>
        (await WaitFor("complete")).GetRawText().ShouldNotContain("SECRETKEY");

    [Fact]
    public async Task NeverShowsTheLinkWhenItCannotBeRead()
    {
        _app.FFmpeg.Refuses = true;
        (await WaitFor("failed")).GetRawText().ShouldNotContain("SECRETKEY");
    }

    [Fact]
    public async Task NeverLogsTheLink()
    {
        _app.FFmpeg.Refuses = true;
        await WaitFor("failed");
        _app.Logs.Entries.ShouldAllBe(entry => !entry.Message.Contains("SECRETKEY"));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("""{"url":"file:///etc/passwd","position":0}""")]
    [InlineData("""{"url":"https://a.example/f.mkv"}""")]
    [InlineData("""{"url":"https://a.example/f.mkv","position":-1}""")]
    [InlineData("""{"url":"https://a.example/f.mkv","position":0,"audio_stream":-1}""")]
    public async Task RefusesABadHeartbeat(string json) =>
        (await Post(json)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

    /// <summary>What a web page can send without a preflight is refused.</summary>
    [Fact]
    public async Task RefusesAnythingButJson() =>
        (await Post(Good, "text/plain")).StatusCode.ShouldBe(HttpStatusCode.UnsupportedMediaType);
}

public sealed class WhenStreamsAreOff : WatchScenario
{
    [Fact]
    public async Task HasNoStreamEndpoint()
    {
        using var content = new StringContent("{}", Encoding.UTF8, "application/json");
        (
            await Client.PostAsync(
                new Uri("/watch/stream", UriKind.Relative),
                content,
                WatchApi.Token
            )
        ).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
