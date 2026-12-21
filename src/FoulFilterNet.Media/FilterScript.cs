using System.Globalization;
using System.Text.RegularExpressions;

namespace FoulFilterNet.Media;

/// <summary>
/// How a filtergraph reaches FFmpeg as a file rather than as an argument.
/// Windows refuses a command line over 32,767 characters, which the per-Hit
/// graphs passed at about 590 mute Hits or 240 bleep Hits (L03).
/// </summary>
/// <remarks>
/// The option's spelling depends on the FFmpeg: 7.0 added <c>-/option file</c>
/// (any option's value read from a file) and deprecated
/// <c>-filter_complex_script</c> for it. This machine has 7.1.1, which warns
/// about the old spelling; the container has Ubuntu's 6.1.1, which refuses the
/// new one ("Unrecognized option '/filter_complex'"). Both were run on
/// 2026-12-21.
/// </remarks>
public static partial class FilterScript
{
    /// <summary>The spelling FFmpeg 7 and later accept without a deprecation warning.</summary>
    public const string Option = "-/filter_complex";

    /// <summary>The only spelling FFmpeg 6 and earlier know.</summary>
    public const string LegacyOption = "-filter_complex_script";

    /// <summary>The first major version that reads <see cref="Option"/>.</summary>
    private const int FirstMajorWithFileOptions = 7;

    /// <summary>
    /// The option to use, from the banner <c>ffmpeg -version</c> prints. A
    /// release reads as <c>7.1.1-…</c> or <c>n6.0</c>; a build from the
    /// development tree reads <c>N-118000-g…</c> or a date, and is newer than
    /// any release, so anything without a release number is taken as modern.
    /// </summary>
    public static string OptionFor(string versionOutput)
    {
        ArgumentNullException.ThrowIfNull(versionOutput);

        var release = ReleaseVersion().Match(versionOutput);
        return
            release.Success
            && int.Parse(release.Groups["major"].Value, CultureInfo.InvariantCulture)
                < FirstMajorWithFileOptions
            ? LegacyOption
            : Option;
    }

    [GeneratedRegex(@"ffmpeg version n?(?<major>\d{1,3})\.")]
    private static partial Regex ReleaseVersion();
}
