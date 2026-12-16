namespace FoulFilterNet.Web;

/// <summary>
/// When someone last asked this host for anything. Doorman (task D03) polls
/// <c>/activity</c> and stops the container after an hour with no request and
/// no work, so the probes it and the container health check make must not
/// count as someone being there - otherwise the service could never go idle.
/// </summary>
public sealed class ActivityClock
{
    private readonly TimeProvider _time;
    private long _lastRequestTicks;

    /// <summary>Starts at construction, which is resolved when the host is built.</summary>
    public ActivityClock(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);

        _time = time;
        _lastRequestTicks = time.GetUtcNow().UtcTicks;
    }

    /// <summary>The last request that counted, or startup until there is one.</summary>
    public DateTimeOffset LastRequestUtc =>
        new(Interlocked.Read(ref _lastRequestTicks), TimeSpan.Zero);

    /// <summary>
    /// The probes: the container's health check and Doorman's own polling.
    /// Exact paths only, compared as routing compares them (case-insensitively).
    /// </summary>
    public static bool IsProbe(PathString path) =>
        path.Equals("/health", StringComparison.OrdinalIgnoreCase)
        || path.Equals("/activity", StringComparison.OrdinalIgnoreCase);

    /// <summary>Records a request now.</summary>
    public void Touch() => Interlocked.Exchange(ref _lastRequestTicks, _time.GetUtcNow().UtcTicks);
}
