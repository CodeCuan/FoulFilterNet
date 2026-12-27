using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace FoulFilterNet.Sources;

/// <summary>A stream's link and which of its audio streams is being heard.</summary>
/// <param name="Url">An absolute http(s) link. <b>Secret:</b> a debrid addon's carries the account's key.</param>
/// <param name="AudioStream">FFmpeg's index of the audio stream, or null for the first.</param>
public sealed record StreamLink(string Url, int? AudioStream)
{
    /// <summary>Never the link.</summary>
    public override string ToString() => $"stream link, audio {AudioStream}";
}

/// <summary>
/// The links of the streams being watched (S01), by the digest that names each
/// one's <see cref="VideoRef"/>. In memory only: everything else sees the
/// digest, so a link's credentials reach nothing but FFmpeg's command line.
/// </summary>
public sealed class StreamLinks
{
    /// <summary>Longer than any addon's link, short enough for a command line.</summary>
    public const int MaxUrlLength = 8192;

    private const string PathPrefix = "stream:";

    private readonly ConcurrentDictionary<string, StreamLink> _links = new(StringComparer.Ordinal);

    /// <summary>
    /// Name an untrusted link. The audio stream is part of the name: another
    /// language is another Transcript. Never throws.
    /// </summary>
    public bool TryRegister(string? url, int? audioStream, [NotNullWhen(true)] out VideoRef? video)
    {
        video = null;
        if (
            url is null
            || url.Length > MaxUrlLength
            || audioStream is < 0
            || url.Any(char.IsControl)
            || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        )
        {
            return false;
        }

        var name = string.Create(CultureInfo.InvariantCulture, $"{audioStream}\n{url}");
        var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(name)));
        _links[digest] = new StreamLink(url, audioStream);
        video = VideoRef.ForStream(digest);
        return true;
    }

    /// <summary>What stands in for the audio's path, for the preparer to look up.</summary>
    public static string PathOf(VideoRef video)
    {
        ArgumentNullException.ThrowIfNull(video);
        return PathPrefix + video.Id;
    }

    /// <summary>The link behind a <see cref="PathOf"/>; false for an ordinary path.</summary>
    public bool TryResolve(string path, [NotNullWhen(true)] out StreamLink? link)
    {
        ArgumentNullException.ThrowIfNull(path);
        link = null;
        return path.StartsWith(PathPrefix, StringComparison.Ordinal)
            && _links.TryGetValue(path[PathPrefix.Length..], out link);
    }
}
