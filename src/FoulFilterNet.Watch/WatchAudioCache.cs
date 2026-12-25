using System.Text.Json;
using System.Text.RegularExpressions;
using FoulFilterNet.Pipeline;
using FoulFilterNet.Sources;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FoulFilterNet.Watch;

/// <summary>
/// Each unfinished Web Video's download, kept between Watch Sessions (W23) so
/// that a resumed session converts it straight away instead of running yt-dlp
/// again - about 29 s for a seven-hour video, 6-8 s for an hour.
/// </summary>
/// <remarks>
/// <para>
/// <b>Layout.</b> One folder per video, named
/// <see cref="WatchSession.SavedWindowsDigest"/> - the name W22's saved windows
/// go under, so the sweep can prune both by one name - holding yt-dlp's file as
/// it came (<c>audio.webm</c>, not the analysis WAV, which is ten times larger)
/// and <see cref="EntryFileName"/>: the video key, what yt-dlp reported (title,
/// claimed duration, container, format, codec), the file's size, and when it
/// was fetched and last used.
/// </para>
/// <para>
/// <b>Never half a download.</b> A fetch writes into a sibling folder
/// <c>{digest}.partial-{guid}</c> and only a finished one, with its entry, is
/// moved into place; a failed or cancelled fetch deletes its folder. An entry
/// is trusted only when its key is the video's exactly (keys are
/// case-sensitive, the file system is not) and its file is there at the size
/// written down. Anything else is deleted and costs a fetch, never a session.
/// </para>
/// <para>
/// <b>Holds.</b> A session holds its video (<see cref="Hold"/>) for the whole
/// of its run. The sweep skips a held video - its audio, its windows and any
/// partial fetch - and holding and deleting take the same lock, so a sweep
/// can never delete an entry between a session's hold and its open. Holds are
/// counted: a replaced session may still be cleaning up when the next starts.
/// </para>
/// </remarks>
public sealed partial class WatchAudioCache
{
    /// <summary>The file in each entry that says what the audio is.</summary>
    public const string EntryFileName = "entry.json";

    private const int EntryVersion = 1;
    private const string PartialMarker = ".partial-";
    private const string WatchDigestPrefix = "watch";
    private const string WritingExtension = ".writing";

    private static readonly JsonSerializerOptions SerializerOptions = new(
        JsonSerializerDefaults.Web
    )
    {
        WriteIndented = true,
    };

    private readonly Lock _gate = new();
    private readonly Dictionary<string, int> _holds = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _root;
    private readonly TimeProvider _time;
    private readonly WindowStore? _windows;
    private readonly ILogger _logger;

    /// <param name="directory">Where the entries live; made when the first is.</param>
    /// <param name="time">The clock for last use and retention.</param>
    /// <param name="windows">Where W22 saves windows, pruned with the audio; null prunes none.</param>
    /// <param name="logger">Where deletions are logged.</param>
    public WatchAudioCache(
        string directory,
        TimeProvider? time = null,
        WindowStore? windows = null,
        ILogger? logger = null
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _root = directory;
        _time = time ?? TimeProvider.System;
        _windows = windows;
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>Where the entries live.</summary>
    public string DirectoryPath => _root;

    /// <summary>
    /// Keep <paramref name="video"/> from being swept until the hold is
    /// disposed. Disposing twice releases once.
    /// </summary>
    public IDisposable Hold(VideoRef video)
    {
        ArgumentNullException.ThrowIfNull(video);
        var digest = WatchSession.SavedWindowsDigest(video);
        lock (_gate)
        {
            _holds[digest] = _holds.GetValueOrDefault(digest) + 1;
        }

        return new Release(this, digest);
    }

    /// <summary>
    /// The kept audio of <paramref name="video"/>, reported as its fetch
    /// reported it, with the use recorded; null when nothing trustworthy is
    /// kept (an untrustworthy entry is deleted).
    /// </summary>
    public WebAudio? TryOpen(VideoRef video)
    {
        ArgumentNullException.ThrowIfNull(video);
        var folder = EntryFolder(video);
        if (!Directory.Exists(folder))
        {
            return null;
        }

        var entry = ReadValid(folder, video);
        if (entry is null)
        {
            LogUntrusted(video.Key);
            TryDeleteFolder(folder);
            return null;
        }

        try
        {
            WriteEntry(folder, entry with { LastUsedAt = _time.GetUtcNow() });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Costs the entry some of its retention, not this session its audio.
            LogTouchFailed(exception, video.Key);
        }

        return entry.ToWebAudio(video, Path.Combine(folder, entry.FileName));
    }

    /// <summary>
    /// Copy <paramref name="video"/>'s kept audio into <paramref name="directory"/>,
    /// for a use that is not a Watch Session (a flag's clip, F01). Null when nothing
    /// trustworthy is kept or it cannot be copied. The entry is only read: unlike
    /// <see cref="TryOpen"/> this neither marks it used nor deletes one that
    /// looks wrong, so it can run beside the session that owns it. Copied under
    /// the lock deletes take, so the file cannot go halfway through.
    /// </summary>
    public WebAudio? TryCopyTo(VideoRef video, string directory)
    {
        ArgumentNullException.ThrowIfNull(video);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        var folder = EntryFolder(video);
        lock (_gate)
        {
            if (ReadValid(folder, video) is not { } entry)
            {
                return null;
            }

            var copy = Path.Combine(directory, entry.FileName);
            try
            {
                Directory.CreateDirectory(directory);
                File.Copy(Path.Combine(folder, entry.FileName), copy, overwrite: true);
                return entry.ToWebAudio(video, copy);
            }
            catch (Exception exception)
                when (exception is IOException or UnauthorizedAccessException)
            {
                LogCopyFailed(exception, video.Key);
                return null;
            }
        }
    }

    /// <summary>When <paramref name="video"/>'s kept audio was last used; null when none is kept.</summary>
    public DateTimeOffset? LastUsed(VideoRef video)
    {
        ArgumentNullException.ThrowIfNull(video);
        return ReadEntry(EntryFolder(video))?.LastUsedAt;
    }

    /// <summary>
    /// Fetch <paramref name="video"/>'s audio with <paramref name="source"/>
    /// into a folder aside, and move it into place once it is whole, replacing
    /// whatever entry was there. A failed or cancelled fetch leaves nothing.
    /// The caller should <see cref="Hold"/> the video meanwhile.
    /// </summary>
    /// <exception cref="WebAudioException">The source could not fetch it.</exception>
    /// <exception cref="OperationCanceledException">Cancelled.</exception>
    public async Task<WebAudio> FetchAsync(
        IWebAudioSource source,
        VideoRef video,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(video);

        var digest = WatchSession.SavedWindowsDigest(video);
        var partial = Path.Combine(_root, $"{digest}{PartialMarker}{Guid.NewGuid():N}");
        var folder = Path.Combine(_root, digest);
        try
        {
            var audio = await source
                .FetchAudioAsync(video, partial, cancellationToken)
                .ConfigureAwait(false);

            var fileName = Path.GetFileName(audio.AudioPath);
            if (
                !string.Equals(
                    Path.GetFullPath(Path.Combine(partial, fileName)),
                    Path.GetFullPath(audio.AudioPath),
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                throw new InvalidOperationException(
                    $"The audio source wrote '{audio.AudioPath}', outside the folder it was given."
                );
            }

            var now = _time.GetUtcNow();
            WriteEntry(
                partial,
                new Entry(
                    EntryVersion,
                    video.Key,
                    audio.Title,
                    audio.DurationSeconds,
                    fileName,
                    audio.Extension,
                    audio.FormatId,
                    audio.Codec,
                    new FileInfo(audio.AudioPath).Length,
                    now,
                    now
                )
            );

            lock (_gate)
            {
                if (Directory.Exists(folder))
                {
                    Directory.Delete(folder, recursive: true);
                }

                Directory.Move(partial, folder);
            }

            return audio with
            {
                AudioPath = Path.Combine(folder, fileName),
            };
        }
        catch
        {
            TryDeleteFolder(partial);
            throw;
        }
    }

    /// <summary>
    /// Delete <paramref name="video"/>'s kept audio, held or not: its
    /// Transcript is saved, or the audio is known to be bad. Failures are
    /// logged; the sweep gets it later.
    /// </summary>
    public void Delete(VideoRef video)
    {
        ArgumentNullException.ThrowIfNull(video);
        var folder = EntryFolder(video);
        lock (_gate)
        {
            TryDeleteFolder(folder);
        }
    }

    /// <summary>
    /// Delete every video nobody has used for <paramref name="retention"/> -
    /// its kept audio and its saved windows, judged by the later of the
    /// entry's last use and the newest window - and every partial fetch no
    /// session holds (what a crash left). Held videos, file jobs' windows and
    /// folders this cache did not make are left alone. Returns how many videos
    /// were pruned.
    /// </summary>
    public int SweepIdle(TimeSpan retention)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(retention, TimeSpan.Zero);
        var cutoff = _time.GetUtcNow() - retention;

        var entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var partials = new List<(string Digest, string Path)>();
        foreach (var path in ListFolders(_root))
        {
            var name = Path.GetFileName(path);
            var match = FolderPattern().Match(name);
            if (!match.Success)
            {
                continue;
            }

            var digest = match.Groups["digest"].Value;
            if (match.Groups["partial"].Success)
            {
                partials.Add((digest, path));
            }
            else
            {
                entries[digest] = path;
            }
        }

        var windowed =
            _windows
                ?.DigestsStartingWith(WatchDigestPrefix)
                .Where(digest =>
                    FolderPattern().Match(digest) is { Success: true } m
                    && !m.Groups["partial"].Success
                )
            ?? [];

        var pruned = 0;
        lock (_gate)
        {
            foreach (var (digest, path) in partials)
            {
                if (!_holds.ContainsKey(digest))
                {
                    TryDeleteFolder(path);
                }
            }

            foreach (var digest in entries.Keys.Union(windowed, StringComparer.OrdinalIgnoreCase))
            {
                if (_holds.ContainsKey(digest))
                {
                    continue;
                }

                var folder = entries.GetValueOrDefault(digest);
                var lastUsed = Later(
                    folder is null ? null : LastUsedOrWritten(folder),
                    _windows?.LastSaved(digest)
                );
                if (lastUsed is not { } used || used > cutoff)
                {
                    continue;
                }

                if (folder is not null)
                {
                    TryDeleteFolder(folder);
                }

                _windows?.Clear(digest);
                pruned++;
                LogPruned(digest, used);
            }
        }

        return pruned;
    }

    private string EntryFolder(VideoRef video) =>
        Path.Combine(_root, WatchSession.SavedWindowsDigest(video));

    /// <summary>The entry's last use, or the folder's write time when the entry cannot be read.</summary>
    private static DateTimeOffset? LastUsedOrWritten(string folder)
    {
        if (ReadEntry(folder) is { } entry)
        {
            return entry.LastUsedAt;
        }

        try
        {
            return new DateTimeOffset(Directory.GetLastWriteTimeUtc(folder), TimeSpan.Zero);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static Entry? ReadValid(string folder, VideoRef video)
    {
        var entry = ReadEntry(folder);
        if (
            entry is null
            || entry.Version != EntryVersion
            || !string.Equals(entry.Key, video.Key, StringComparison.Ordinal)
            || string.IsNullOrEmpty(entry.FileName)
            || !string.Equals(
                Path.GetFileName(entry.FileName),
                entry.FileName,
                StringComparison.Ordinal
            )
            || string.Equals(entry.FileName, EntryFileName, StringComparison.OrdinalIgnoreCase)
            || entry.Bytes <= 0
        )
        {
            return null;
        }

        try
        {
            var file = new FileInfo(Path.Combine(folder, entry.FileName));
            return file.Exists && file.Length == entry.Bytes ? entry : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static Entry? ReadEntry(string folder)
    {
        try
        {
            var json = File.ReadAllText(Path.Combine(folder, EntryFileName));
            return JsonSerializer.Deserialize<Entry>(json, SerializerOptions);
        }
        catch (Exception exception)
            when (exception
                    is IOException
                        or UnauthorizedAccessException
                        or JsonException
                        or NotSupportedException
            )
        {
            return null;
        }
    }

    private static void WriteEntry(string folder, Entry entry)
    {
        var path = Path.Combine(folder, EntryFileName);
        var writing = path + WritingExtension;
        File.WriteAllText(writing, JsonSerializer.Serialize(entry, SerializerOptions));
        File.Move(writing, path, overwrite: true);
    }

    private static IReadOnlyList<string> ListFolders(string root)
    {
        try
        {
            return [.. Directory.EnumerateDirectories(root)];
        }
        catch (Exception exception)
            when (exception
                    is DirectoryNotFoundException
                        or IOException
                        or UnauthorizedAccessException
            )
        {
            return [];
        }
    }

    private static DateTimeOffset? Later(DateTimeOffset? first, DateTimeOffset? second) =>
        (first, second) switch
        {
            ({ } a, { } b) => a > b ? a : b,
            ({ } a, null) => a,
            (null, var b) => b,
        };

    private void TryDeleteFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogDeleteFailed(exception, folder);
        }
    }

    private void Unhold(string digest)
    {
        lock (_gate)
        {
            if (_holds.TryGetValue(digest, out var count))
            {
                if (count <= 1)
                {
                    _holds.Remove(digest);
                }
                else
                {
                    _holds[digest] = count - 1;
                }
            }
        }
    }

    /// <summary>A watch digest, as an entry's folder or a partial fetch's.</summary>
    [GeneratedRegex(
        @"^(?<digest>watch[0-9a-f]{32})(?<partial>\.partial-[0-9a-z]+)?$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase
    )]
    private static partial Regex FolderPattern();

    private sealed class Release(WatchAudioCache cache, string digest) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                cache.Unhold(digest);
            }
        }
    }

    /// <summary>What <see cref="EntryFileName"/> holds.</summary>
    private sealed record Entry(
        int Version,
        string Key,
        string Title,
        double? DurationSeconds,
        string FileName,
        string Extension,
        string? FormatId,
        string? Codec,
        long Bytes,
        DateTimeOffset FetchedAt,
        DateTimeOffset LastUsedAt
    )
    {
        // A kept entry never ran yt-dlp this time, so it has no warning to pass on.
        public WebAudio ToWebAudio(VideoRef video, string path) =>
            new(video, Title, DurationSeconds, path, Extension, FormatId, Codec, false);
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Kept audio for {Key} could not be trusted; deleted it, fetching again"
    )]
    private partial void LogUntrusted(string key);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Kept audio for {Key} could not be marked as used"
    )]
    private partial void LogTouchFailed(Exception exception, string key);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Kept audio for {Key} could not be copied")]
    private partial void LogCopyFailed(Exception exception, string key);

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Deleted the kept audio and saved windows of {Digest}, unused since {LastUsed}"
    )]
    private partial void LogPruned(string digest, DateTimeOffset lastUsed);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not delete {Folder}")]
    private partial void LogDeleteFailed(Exception exception, string folder);
}
