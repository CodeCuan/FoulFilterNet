namespace FoulFilterNet.Sources;

/// <summary>
/// Where the web video tools live, bound from the <c>Sources</c> section of
/// appsettings (wired into Web by W10). Both are user-installed prerequisites,
/// like FFmpeg, and default to a <c>PATH</c> lookup.
/// </summary>
public sealed class SourcesOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "Sources";

    /// <summary>Path to the yt-dlp executable. Resolved from <c>PATH</c> by default.</summary>
    public string YtDlpPath { get; set; } = "yt-dlp";

    /// <summary>
    /// Path to Deno, the JavaScript runtime yt-dlp needs for YouTube. Null (the
    /// default) leaves it to yt-dlp's own search, which is <c>PATH</c>. When set,
    /// it is handed to yt-dlp with <c>--js-runtimes deno:&lt;path&gt;</c> and the
    /// availability probe runs it from there.
    /// </summary>
    public string? DenoPath { get; set; }

    /// <summary>
    /// Where yt-dlp reads a signed-in YouTube session from, in yt-dlp's own
    /// <c>BROWSER[+KEYRING][:PROFILE][::CONTAINER]</c> form, handed over
    /// unchanged as <c>--cookies-from-browser &lt;value&gt;</c>. Blank (the
    /// default) fetches signed out, with exactly the command line used before
    /// W21.
    /// </summary>
    /// <remarks>
    /// YouTube bot-checks every signed-out request from some networks, and a
    /// newer yt-dlp or a PO token did not lift it (W20, W21). The intended value
    /// is a dedicated Firefox profile signed in to a throwaway Google account,
    /// e.g. <c>firefox:/data/firefox-profile</c>: Firefox keeps its cookies in
    /// plain SQLite on every platform, where Chrome on Windows encrypts them
    /// beyond yt-dlp's reach. The profile is read afresh on every fetch and
    /// never written to; <c>--cookies FILE</c> is never used, because yt-dlp
    /// saves its jar back to that file.
    /// </remarks>
    public string? CookiesFromBrowser { get; set; }
}
