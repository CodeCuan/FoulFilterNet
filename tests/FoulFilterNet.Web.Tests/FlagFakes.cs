using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using FoulFilterNet.Domain;
using FoulFilterNet.Domain.Abstractions;
using FoulFilterNet.Media;

namespace FoulFilterNet.Web.Tests;

/// <summary>
/// FFprobe and the clip cutter, faked together so that a "clip" is as long as what was
/// cut: its content is its length, which is what the prober reads back.
/// </summary>
internal sealed class StubAudioFiles : IMediaProber, IAudioClipper
{
    private readonly List<(double Start, double? End)> _cuts = [];

    /// <summary>The length of whatever was downloaded.</summary>
    public double DurationSeconds { get; set; } = 200.0;

    public Exception? CutFailure { get; set; }

    public Gate? Hold { get; set; }

    public IReadOnlyList<(double Start, double? End)> Cuts
    {
        get
        {
            lock (_cuts)
            {
                return [.. _cuts];
            }
        }
    }

    public Task<MediaInfo> ProbeAsync(string path, CancellationToken cancellationToken = default) =>
        Task.FromResult(
            new MediaInfo(
                MediaKind.Audio,
                path.EndsWith(".flac", StringComparison.Ordinal)
                    ? JsonSerializer.Deserialize<double>(File.ReadAllText(path))
                    : DurationSeconds,
                48000
            )
        );

    public async Task CutAsync(
        string inputPath,
        double startSeconds,
        double? endSeconds,
        string outputPath,
        CancellationToken cancellationToken = default
    )
    {
        lock (_cuts)
        {
            _cuts.Add((startSeconds, endSeconds));
        }

        if (Hold is { } gate)
        {
            await gate.PassAsync(cancellationToken);
        }

        if (CutFailure is { } failure)
        {
            throw failure;
        }

        await File.WriteAllTextAsync(
            outputPath,
            JsonSerializer.Serialize((endSeconds ?? DurationSeconds) - startSeconds),
            CancellationToken.None
        );
    }
}

/// <summary>Talking to the flag endpoints.</summary>
internal static class FlagApi
{
    public static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>A flag at 100 s, whose clip is 66 to 116 s of the stub's 200 s.</summary>
    public static Dictionary<string, object?> Request(
        double position = 100.0,
        string requestId = "click-1",
        object? cuts = null
    ) =>
        new()
        {
            ["request_id"] = requestId,
            ["provider"] = "youtube",
            ["video_id"] = WatchApi.Video,
            ["position"] = position,
            ["kind"] = "missed",
            ["title"] = "Me at the zoo",
            ["channel"] = "jawed",
            ["cuts"] = cuts,
        };

    public static object Cut(double start, double end, string phrase = "damn") =>
        new
        {
            start,
            end,
            phrase,
        };

    public static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        object? body = null,
        string? contentType = "application/json"
    )
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        request.Content = new StringContent(
            body switch
            {
                null => string.Empty,
                string raw => raw,
                _ => JsonSerializer.Serialize(body),
            },
            Encoding.UTF8
        );
        request.Content.Headers.ContentType = contentType is null
            ? null
            : MediaTypeHeaderValue.Parse(contentType);
        return await client.SendAsync(request, Token);
    }

    public static HttpResponseMessage Send(
        HttpClient client,
        HttpMethod method,
        string path,
        object? body = null,
        string? contentType = "application/json"
    ) => SendAsync(client, method, path, body, contentType).GetAwaiter().GetResult();

    public static JsonElement Read(HttpResponseMessage response) =>
        Api.ReadAsync(response).GetAwaiter().GetResult();

    public static string Create(HttpClient client, object? request = null)
    {
        using var response = Send(client, HttpMethod.Post, "/flags", request ?? Request());
        ((int)response.StatusCode).ShouldBe(201);
        return Read(response).GetProperty("id").GetString()!;
    }

    public static JsonElement Get(HttpClient client, string id) =>
        Api.GetAsync(client, $"/flags/{id}").GetAwaiter().GetResult();

    /// <summary>Polls until the flag's clip is <paramref name="status"/>.</summary>
    public static JsonElement WaitFor(HttpClient client, string id, string status = "captured")
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            var flag = Get(client, id);
            if (flag.GetProperty("clip").GetProperty("status").GetString() == status)
            {
                return flag;
            }

            Thread.Sleep(10);
        }

        throw new TimeoutException(
            $"Flag {id} never became '{status}': {Get(client, id).GetProperty("clip")}"
        );
    }

    /// <summary>A flag with its clip.</summary>
    public static string CreateCaptured(HttpClient client, object? request = null)
    {
        var id = Create(client, request);
        WaitFor(client, id);
        return id;
    }

    public static object Review(
        object[]? swears = null,
        object[]? cuts = null,
        double from = 19.0,
        double to = 36.0,
        string outcome = "marked"
    ) =>
        new
        {
            outcome,
            region = new[] { from, to },
            cuts = cuts ?? [],
            swears = swears ?? [],
        };

    public static object Swear(double start, double end, string phrase = "damn") =>
        Cut(start, end, phrase);

    public static HttpResponseMessage PutReview(HttpClient client, string id, object review) =>
        Send(client, HttpMethod.Put, $"/flags/{id}/review", review);

    public static double[] Pair(JsonElement pair) =>
        [.. pair.EnumerateArray().Select(number => number.GetDouble())];
}

/// <summary>A host with stubbed engines, and a client for it.</summary>
public abstract class FlagScenario : IDisposable
{
    private protected FlagScenario()
    {
        App = new FoulFilterApplication();
        Client = App.CreateClient();
    }

    private protected FoulFilterApplication App { get; }

    private protected HttpClient Client { get; }

    private protected bool Busy() =>
        Api.GetAsync(Client, "/activity").GetAwaiter().GetResult().GetProperty("busy").GetBoolean();

    private protected string Manifest() =>
        File.ReadAllText(Path.Combine(App.FlagDirectory, "manifest.json"));

    private protected JsonElement Fixtures() =>
        JsonDocument.Parse(Manifest()).RootElement.GetProperty("fixtures").Clone();

    public virtual void Dispose()
    {
        Client.Dispose();
        App.Dispose();
        GC.SuppressFinalize(this);
    }
}
