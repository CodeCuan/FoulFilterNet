using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using FoulFilterNet.Sources;
using FoulFilterNet.Watch;
using FoulFilterNet.Web.Contracts;
using FoulFilterNet.Web.Flags;

namespace FoulFilterNet.Web.Endpoints;

/// <summary>
/// Flags: what the player saves when the viewer says a cut was missed or wrong, and
/// what the review page reads and writes (docs/09-flag-review-plan.md; the wire
/// contract is spelt out under F01 in docs/STATUS.md), and samples of a video's
/// ordinary swears (docs/10-real-clips-plan.md).
/// </summary>
/// <remarks>
/// <b>Exposure.</b> As for <see cref="WatchEndpoints"/>: no CORS policy, and a JSON
/// content type demanded of every write - those without a body too - so another web
/// page can neither read a flag nor make, change or delete one.
/// </remarks>
public static class FlagEndpoints
{
    /// <summary>The largest body accepted.</summary>
    public const int MaxBodyBytes = 64 * 1024;

    public static void MapFlagEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var flags = app.MapGroup("/flags").AddEndpointFilter(AnswerRefusalsAsync);
        flags.MapPost("", CreateAsync);
        flags.MapPost("/samples", CreateSamplesAsync);
        flags.MapGet("", List);
        flags.MapGet("/{id}", Get);
        flags.MapPatch("/{id}", ChangeNoteAsync);
        flags.MapPut("/{id}/review", ReviewAsync);
        flags.MapPost("/{id}/capture", CaptureAgain);
        flags.MapGet("/{id}/clip", Clip);
        flags.MapDelete("/{id}", Delete);
    }

    private static async ValueTask<object?> AnswerRefusalsAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next
    )
    {
        var request = context.HttpContext.Request;
        if (!HttpMethods.IsGet(request.Method) && !request.HasJsonContentType())
        {
            return Problem(
                StatusCodes.Status415UnsupportedMediaType,
                "Send flag requests as application/json, those without a body too."
            );
        }

        try
        {
            return await next(context);
        }
        catch (FlagRefusedException refused)
        {
            return Problem(refused.StatusCode, refused.Message);
        }
        catch (Exception exception)
            when (exception is IOException and not BadHttpRequestException
                || exception is UnauthorizedAccessException
            )
        {
            context
                .HttpContext.RequestServices.GetRequiredService<ILogger<FlagStore>>()
                .LogError(exception, "The flags folder could not be used");
            return Problem(
                StatusCodes.Status503ServiceUnavailable,
                "The flags folder could not be read or written just now. Nothing was changed; try again."
            );
        }
    }

    private static async Task<IResult> CreateAsync(
        HttpRequest http,
        FlagStore store,
        FlagVariants variants,
        FlagCapture capture,
        FlagAnalyst analyst,
        WatchSessionManager sessions,
        WatchVideos videos,
        TimeProvider time,
        CancellationToken cancellationToken
    )
    {
        var request = await ReadAsync<FlagRequest>(http, cancellationToken);
        var requestId = FlagRequests.RequestId(request.RequestId);
        var video = Video(videos, request.Provider, request.VideoId);
        var position = FlagRequests.Position(request.Position);
        var kind = FlagRequests.Kind(request.Kind);
        var cuts = FlagRequests.PlayerCuts(request, position);
        var player = FlagRequests.Player(request.Player);

        var session = sessions.Find(video);
        if (
            // Only then is the length measured: yt-dlp's is a claim that can be short,
            // and a saved Transcript's is where the last word ends.
            session
                is { State: WatchState.Complete, FromCache: false, DurationSeconds: { } length }
            && position > length + FlagCapture.EndToleranceSeconds
        )
        {
            throw new FlagRefusedException("position is after the end of the video.");
        }

        var now = time.GetUtcNow();
        var (flag, created) = store.Create(
            requestId,
            now,
            id => new FlagRecord
            {
                SchemaVersion = FlagRecord.CurrentVersion,
                Id = id,
                RequestId = requestId,
                CreatedAt = now,
                Kind = kind,
                Position = position,
                Video = Video(video, request.Title ?? session?.Title, request.Channel),
                Clip = new FlagClip(FlagClipStatus.Pending),
                PlayerCuts = cuts,
                Analysis = FlagAnalyst.FromSession(session, FlagRequests.Around(position)),
                Configuration = analyst.Configuration,
                Player = player,
            }
        );

        if (!created)
        {
            return View(flag, variants);
        }

        capture.Wake();
        http.HttpContext.Response.Headers.Location = $"/flags/{flag.Id}";
        return View(flag, variants, StatusCodes.Status201Created);
    }

    /// <summary>
    /// Make samples of the video's next swears, once enough are known. Starts nothing: the
    /// page keeps the Watch Session going and asks again until this is not a 202.
    /// </summary>
    private static async Task<IResult> CreateSamplesAsync(
        HttpRequest http,
        FlagStore store,
        FlagCapture capture,
        FlagAnalyst analyst,
        WatchVideos videos,
        TimeProvider time,
        CancellationToken cancellationToken
    )
    {
        var request = await ReadAsync<FlagSamplesRequest>(http, cancellationToken);
        var requestId = FlagRequests.RequestId(request.RequestId);
        var video = Video(videos, request.Provider, request.VideoId);
        var wanted = FlagRequests.Count(request.Count);

        // Before asking what is heard: the session may be gone since the first answer.
        if (store.SamplesOf(requestId) is { Count: > 0 } before)
        {
            return MadeBefore(before);
        }

        FlagHearing? hearing;
        try
        {
            hearing = await analyst.HearAsync(video, cancellationToken);
        }
        catch (InvalidOperationException exception)
        {
            throw new FlagRefusedException(
                StatusCodes.Status503ServiceUnavailable,
                exception.Message
            );
        }

        if (hearing is null)
        {
            throw new FlagRefusedException(
                StatusCodes.Status409Conflict,
                "Nothing has been heard of this video. Start it first: play it on YouTube, or add it on the review page."
            );
        }

        if (hearing.Failure is { } reason)
        {
            throw new FlagRefusedException(StatusCodes.Status409Conflict, reason);
        }

        var now = time.GetUtcNow();
        var cuts = hearing.Cuts;
        var sampling = new FlagSampling(0, []);
        var (samples, created) = store.CreateSamples(requestId, now, records =>
        {
            sampling = FlagSamples.Choose(
                cuts,
                hearing.HeardTo,
                [
                    .. records
                        .Where(flag =>
                            flag.Video.Provider == video.Provider && flag.Video.VideoId == video.Id
                        )
                        .Select(FlagJudgement.RegionOf),
                ],
                wanted
            );
            return sampling.Heard >= wanted || hearing.IsComplete
                ? [.. sampling.Samples.Select(Record)]
                : [];
        });

        if (created)
        {
            capture.Wake();
        }
        else if (samples.Count > 0)
        {
            // The same request, twice at once.
            return MadeBefore(samples);
        }

        return sampling.Heard >= wanted || hearing.IsComplete
            ? Made(samples, sampling.Heard)
            : Results.Json(
                new FlagSamplesView(sampling.Heard, wanted, []),
                statusCode: StatusCodes.Status202Accepted
            );

        IResult MadeBefore(IReadOnlyList<FlagRecord> made) =>
            made.All(flag =>
                flag.Video.Provider == video.Provider && flag.Video.VideoId == video.Id
            )
                ? Made(made, SwearsIn(made))
                : throw new FlagRefusedException(
                    StatusCodes.Status409Conflict,
                    "This request_id was used for another video."
                );

        IResult Made(IReadOnlyList<FlagRecord> made, int heard) =>
            Results.Json(
                new FlagSamplesView(heard, wanted, [.. made.Select(flag => flag.Id)]),
                statusCode: StatusCodes.Status201Created
            );

        Func<string, FlagRecord> Record(PlannedSample sample)
        {
            var position = sample.Cuts[0].Start;
            return id => new FlagRecord
            {
                SchemaVersion = FlagRecord.CurrentVersion,
                Id = id,
                // Not one a client can send, so it can never be taken for a flag's.
                RequestId = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{requestId}:{Math.Round(position * 1000):0}"
                ),
                CreatedAt = now,
                Kind = FlagKinds.Sample,
                Position = position,
                Sample = sample.Region,
                Video = Video(video, hearing.Title, null),
                Clip = new FlagClip(FlagClipStatus.Pending),
                Analysis = hearing.Analyse(FlagRequests.Around(position)),
                Configuration = analyst.Configuration,
            };
        }
    }

    /// <summary>How many swears the samples were made for, from what each kept.</summary>
    private static int SwearsIn(IEnumerable<FlagRecord> samples) =>
        samples.Sum(flag =>
            (flag.Analysis?.Hits ?? [])
                .Where(hit =>
                    flag.Sample is { } sample
                    && new FlagSpan(sample.From, sample.To).Overlaps(hit.Start, hit.End)
                )
                .Sum(hit => FlagSamples.Swears(hit.Phrase))
        );

    private static VideoRef Video(WatchVideos videos, string? provider, string? id) =>
        videos.TryRead(provider, id, out var video)
            ? video
            : throw new FlagRefusedException(
                "Not a video this service can watch: provider must be 'youtube', and video_id its 11 characters."
            );

    private static FlagVideo Video(VideoRef video, string? title, string? channel) =>
        new(
            video.Provider,
            video.Id,
            video.IsYouTube ? video.WatchUrl : null,
            null,
            FlagText.Optional(title, FlagText.MaxTitleLength),
            FlagText.Optional(channel, FlagText.MaxTitleLength),
            null
        );

    private static IResult List(FlagStore store) =>
        Results.Ok(new FlagListView([.. store.List().Select(FlagSummaryView.From)]));

    private static IResult Get(string id, FlagStore store, FlagVariants variants) =>
        View(store.Find(id) ?? throw NoFlag(), variants);

    private static async Task<IResult> ChangeNoteAsync(
        string id,
        HttpRequest http,
        FlagStore store,
        FlagVariants variants,
        CancellationToken cancellationToken
    )
    {
        var note = FlagRequests.Note(
            (await ReadAsync<FlagNoteRequest>(http, cancellationToken)).Note
        );
        return View(
            store.Update(id, flag => flag with { Note = note }) ?? throw NoFlag(),
            variants
        );
    }

    private static async Task<IResult> ReviewAsync(
        string id,
        HttpRequest http,
        FlagStore store,
        FlagVariants variants,
        IBadWordsSource badWords,
        TimeProvider time,
        CancellationToken cancellationToken
    )
    {
        var request = await ReadAsync<FlagReviewRequest>(http, cancellationToken);

        Domain.BadWordsList list;
        try
        {
            list = badWords.GetCurrent();
        }
        catch (InvalidOperationException exception)
        {
            // Without it no word could be matched to its entry, and the marks would be lost to the manifest.
            throw new FlagRefusedException(
                StatusCodes.Status503ServiceUnavailable,
                exception.Message
            );
        }

        var now = time.GetUtcNow();
        return View(
            store.Update(
                id,
                flag => flag with { Review = FlagRequests.Review(request, flag, list, now) }
            ) ?? throw NoFlag(),
            variants
        );
    }

    private static IResult CaptureAgain(
        string id,
        FlagStore store,
        FlagVariants variants,
        FlagCapture capture
    )
    {
        var flag =
            store.Update(
                id,
                flag =>
                    flag.Clip.Status == FlagClipStatus.Pending ? flag
                    : store.HasClip(flag)
                        ? throw new FlagRefusedException(
                            StatusCodes.Status409Conflict,
                            "This flag already has its audio."
                        )
                    : flag with { Clip = new FlagClip(FlagClipStatus.Pending) }
            ) ?? throw NoFlag();
        capture.Wake();
        return View(flag, variants, StatusCodes.Status202Accepted);
    }

    private static IResult Clip(string id, FlagStore store) =>
        store.OpenClip(id) is { } clip
            ? Results.File(clip, "audio/flac", enableRangeProcessing: true)
            : throw new FlagRefusedException(
                StatusCodes.Status404NotFound,
                "There is no audio for this flag."
            );

    private static IResult Delete(string id, FlagStore store) =>
        store.Delete(id) ? Results.NoContent() : throw NoFlag();

    /// <summary>
    /// The body, read by hand so that each way of getting it wrong gets a sentence.
    /// </summary>
    private static async Task<T> ReadAsync<T>(HttpRequest http, CancellationToken cancellationToken)
        where T : class
    {
        var body = new byte[MaxBodyBytes + 1];
        var length = await http.Body.ReadAtLeastAsync(
            body,
            body.Length,
            throwOnEndOfStream: false,
            cancellationToken
        );
        if (length > MaxBodyBytes)
        {
            throw new FlagRefusedException(
                StatusCodes.Status413PayloadTooLarge,
                $"The body is over {MaxBodyBytes / 1024} KB. Send only the cuts around the flag."
            );
        }

        try
        {
            return JsonSerializer.Deserialize<T>(body.AsSpan(0, length), FlagJson.Request)
                ?? throw new FlagRefusedException("The body must be a JSON object.");
        }
        catch (Exception exception)
            when (exception is JsonException or InvalidOperationException or NotSupportedException)
        {
            throw new FlagRefusedException(
                $"The body is not the JSON this expects: {exception.Message}",
                exception
            );
        }
    }

    /// <summary>
    /// The record as it is stored; <c>judge</c>, what the page works on, null until there
    /// is a clip; and <c>variants</c>, how the evaluator's reports cut it.
    /// </summary>
    private static IResult View(
        FlagRecord flag,
        FlagVariants variants,
        int statusCode = StatusCodes.Status200OK
    )
    {
        var view = JsonSerializer.SerializeToNode(flag, FlagJson.Stored)!.AsObject();
        view["judge"] = JsonSerializer.SerializeToNode(FlagJudgement.For(flag), FlagJson.Stored);
        view["variants"] = JsonSerializer.SerializeToNode(variants.For(flag), FlagJson.Stored);
        return Results.Json<JsonObject>(view, statusCode: statusCode);
    }

    private static FlagRefusedException NoFlag() =>
        new(StatusCodes.Status404NotFound, "There is no such flag.");

    private static IResult Problem(int statusCode, string detail) =>
        Results.Json(new ErrorResponse(detail), statusCode: statusCode);
}
