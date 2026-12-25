using System.Text.Json;
using System.Text.Json.Nodes;
using FoulFilterNet.Watch;
using FoulFilterNet.Web.Contracts;
using FoulFilterNet.Web.Flags;

namespace FoulFilterNet.Web.Endpoints;

/// <summary>
/// Flags: what the player saves when the viewer says a cut was missed or wrong, and
/// what the review page reads and writes (docs/09-flag-review-plan.md; the wire
/// contract is spelt out under F01 in docs/STATUS.md).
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
        if (!videos.TryRead(request.Provider, request.VideoId, out var video))
        {
            throw new FlagRefusedException(
                "Not a video this service can watch: provider must be 'youtube', and video_id its 11 characters."
            );
        }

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
                Video = new FlagVideo(
                    video.Provider,
                    video.Id,
                    video.IsYouTube ? video.WatchUrl : null,
                    null,
                    FlagText.Optional(request.Title ?? session?.Title, FlagText.MaxTitleLength),
                    FlagText.Optional(request.Channel, FlagText.MaxTitleLength),
                    null
                ),
                Clip = new FlagClip(FlagClipStatus.Pending),
                PlayerCuts = cuts,
                Analysis = FlagAnalyst.FromSession(session, FlagRequests.Around(position)),
                Configuration = analyst.Configuration,
                Player = player,
            }
        );

        if (!created)
        {
            return View(flag);
        }

        capture.Wake();
        http.HttpContext.Response.Headers.Location = $"/flags/{flag.Id}";
        return View(flag, StatusCodes.Status201Created);
    }

    private static IResult List(FlagStore store) =>
        Results.Ok(new FlagListView([.. store.List().Select(FlagSummaryView.From)]));

    private static IResult Get(string id, FlagStore store) =>
        View(store.Find(id) ?? throw NoFlag());

    private static async Task<IResult> ChangeNoteAsync(
        string id,
        HttpRequest http,
        FlagStore store,
        CancellationToken cancellationToken
    )
    {
        var note = FlagRequests.Note(
            (await ReadAsync<FlagNoteRequest>(http, cancellationToken)).Note
        );
        return View(store.Update(id, flag => flag with { Note = note }) ?? throw NoFlag());
    }

    private static async Task<IResult> ReviewAsync(
        string id,
        HttpRequest http,
        FlagStore store,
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
            ) ?? throw NoFlag()
        );
    }

    private static IResult CaptureAgain(string id, FlagStore store, FlagCapture capture)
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
        return View(flag, StatusCodes.Status202Accepted);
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

    /// <summary>The record as it is stored, and <c>judge</c>: what the page works on, null until there is a clip.</summary>
    private static IResult View(FlagRecord flag, int statusCode = StatusCodes.Status200OK)
    {
        var view = JsonSerializer.SerializeToNode(flag, FlagJson.Stored)!.AsObject();
        view["judge"] = JsonSerializer.SerializeToNode(FlagJudgement.For(flag), FlagJson.Stored);
        return Results.Json<JsonObject>(view, statusCode: statusCode);
    }

    private static FlagRefusedException NoFlag() =>
        new(StatusCodes.Status404NotFound, "There is no such flag.");

    private static IResult Problem(int statusCode, string detail) =>
        Results.Json(new ErrorResponse(detail), statusCode: statusCode);
}
