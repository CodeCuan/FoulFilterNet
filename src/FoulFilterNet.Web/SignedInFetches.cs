using FoulFilterNet.Sources;

namespace FoulFilterNet.Web;

/// <summary>
/// W21: whether yt-dlp fetches web video signed in. Said once at startup so a
/// log shows how a bot check is to be read; <c>GET /config</c> does not carry
/// it. The spec is a profile path, never a cookie, so it is safe to log.
/// </summary>
public static partial class SignedInFetches
{
    /// <summary>Log where yt-dlp reads its cookies from, or nothing when it does not.</summary>
    public static void LogAtStartup(SourcesOptions options, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        if (!string.IsNullOrWhiteSpace(options.CookiesFromBrowser))
        {
            LogOn(logger, options.CookiesFromBrowser);
        }
    }

    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Information,
        Message = "Signed-in fetches are on (Sources:CookiesFromBrowser): yt-dlp reads cookies from {Spec}"
    )]
    private static partial void LogOn(ILogger logger, string spec);
}
