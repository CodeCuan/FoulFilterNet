using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FoulFilterNet.Watch;

/// <summary>
/// Drops expired Watch Sessions every <see cref="WatchOptions.SweepInterval"/>,
/// which is what cancels the work of a video nobody is watching any more; and
/// at startup and every <see cref="WatchOptions.AudioSweepInterval"/> after,
/// deletes the kept downloads and saved windows of videos unused for
/// <see cref="WatchOptions.AudioRetention"/> (W23).
/// </summary>
/// <remarks>
/// A sweep is only housekeeping: heartbeats and lookups apply the same expiry
/// rule to the session they touch, so a late sweep never serves a stale
/// session. What it adds is that a tab closed mid-transcription stops using the
/// GPU within <see cref="WatchOptions.IdleTimeout"/> plus one interval, and
/// that retained snapshots are let go. On shutdown the sessions are cancelled
/// by the manager's disposal, not here.
/// </remarks>
public sealed partial class WatchSessionSweeper(
    WatchSessionManager sessions,
    IOptions<WatchOptions> options,
    TimeProvider time,
    ILogger<WatchSessionSweeper> logger
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        using var timer = new PeriodicTimer(settings.SweepInterval, time);

        // At startup: a server that was off for weeks has the most to prune.
        SweepDisk();
        var nextDiskSweep = time.GetUtcNow() + settings.AudioSweepInterval;

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                var dropped = sessions.SweepExpired();
                if (dropped > 0)
                {
                    LogDropped(dropped);
                }

                var now = time.GetUtcNow();
                if (now >= nextDiskSweep)
                {
                    SweepDisk();
                    nextDiskSweep = now + settings.AudioSweepInterval;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The host is shutting down.
        }
    }

    /// <summary>Housekeeping: a disk that cannot be swept now is swept next time.</summary>
    private void SweepDisk()
    {
        try
        {
            var pruned = sessions.SweepIdleAudio();
            if (pruned > 0)
            {
                LogPruned(pruned);
            }
        }
        catch (Exception exception)
        {
            LogDiskSweepFailed(exception);
        }
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Deleted the kept audio and saved windows of {Count} video(s) nobody came back to"
    )]
    private partial void LogPruned(int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not sweep the kept Watch audio")]
    private partial void LogDiskSweepFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Dropped {Count} expired Watch Session(s)")]
    private partial void LogDropped(int count);
}
