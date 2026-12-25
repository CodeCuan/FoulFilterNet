using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace FoulFilterNet.Web.Flags;

/// <summary>
/// A flag's id, <c>yyyyMMdd-HHmmss-</c> and 8 hex digits. It names files, so nothing
/// builds a path from one that has not passed <see cref="IsValid"/>.
/// </summary>
public static partial class FlagId
{
    public static string New(DateTimeOffset now) =>
        now.UtcDateTime.ToString("yyyyMMdd-HHmmss-", CultureInfo.InvariantCulture)
        + RandomNumberGenerator.GetHexString(8, lowercase: true);

    public static bool IsValid([NotNullWhen(true)] string? id) =>
        id is not null && Pattern().IsMatch(id);

    // [0-9] and \z rather than \d and $: those also take other scripts' digits and
    // a trailing newline.
    [GeneratedRegex(@"\A[0-9]{8}-[0-9]{6}-[0-9a-f]{8}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
