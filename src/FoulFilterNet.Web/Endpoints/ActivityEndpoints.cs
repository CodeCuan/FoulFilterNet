using FoulFilterNet.Jobs;
using FoulFilterNet.Watch;
using FoulFilterNet.Web.Contracts;
using FoulFilterNet.Web.Flags;

namespace FoulFilterNet.Web.Endpoints;

/// <summary>
/// <c>GET /activity</c>: what Doorman reads to decide the service is idle
/// (docs/06-doorman-plan.md).
/// </summary>
public static class ActivityEndpoints
{
    /// <summary>
    /// Records every request but the probes, then maps the endpoint. Call before
    /// the other endpoints are mapped so the middleware sees every request,
    /// including ones that match nothing.
    /// </summary>
    public static void MapActivity(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var clock = app.Services.GetRequiredService<ActivityClock>();

        app.Use(
            async (context, next) =>
            {
                if (ActivityClock.IsProbe(context.Request.Path))
                {
                    await next(context);
                    return;
                }

                // Touched at both ends: a long upload or download is someone
                // there for as long as it lasts, not just when it began.
                clock.Touch();
                try
                {
                    await next(context);
                }
                finally
                {
                    clock.Touch();
                }
            }
        );

        app.MapGet(
            "/activity",
            (JobManager jobs, WatchSessionManager watch, FlagStore flags) =>
                Results.Ok(
                    new ActivityView(
                        clock.LastRequestUtc.UtcDateTime,
                        IsBusy(jobs) || watch.IsWorking || flags.HasPending
                    )
                )
        );
    }

    /// <summary>A job queued or running holds (or is about to hold) the GPU.</summary>
    private static bool IsBusy(JobManager jobs) =>
        jobs.Snapshot().Any(job => job.Status is JobStatus.Queued or JobStatus.Processing);
}
