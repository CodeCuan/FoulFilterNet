using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FoulFilterNet.Domain;
using FoulFilterNet.Transcription;

namespace FoulFilterNet.Pipeline;

/// <summary>
/// The windows an unfinished transcription has heard, saved one file each
/// beside the transcript cache, so a long job that is cancelled, crashes or
/// loses its machine resumes from the first missing window (L02).
/// </summary>
/// <remarks>
/// <para>
/// They live in a <see cref="FolderName"/> folder inside the cache directory,
/// one folder per file and pass, named
/// <c>{digest}_o{offset in ms}_{hash of the key}</c>. A folder rather than files
/// beside the transcripts because a seven-hour file is about 1,200 windows, and
/// because <see cref="TranscriptStore"/> lists its entries as the top-level
/// <c>*.json</c> files whose names start with the digest: a window there would
/// be read as a transcript.
/// </para>
/// <para>
/// Every file carries the whole key and is used only when that key is exactly
/// the pass's; the hash in the folder's name only finds it. Anything that
/// cannot be read, or says another key or an index the plan does not have, is
/// heard again - like the transcript cache, a bad file costs time, never a job.
/// </para>
/// </remarks>
public sealed class WindowStore
{
    /// <summary>The folder inside the cache directory that holds saved windows.</summary>
    public const string FolderName = "windows";

    private readonly string _root;

    /// <param name="directory">The transcript cache's directory.</param>
    public WindowStore(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _root = Path.Combine(directory, FolderName);
    }

    /// <summary>
    /// The saved windows for one pass over the file with <paramref name="digest"/>,
    /// or null when the pass has no <see cref="WindowPass.HearingKey"/> and so
    /// nothing heard in it could be trusted by a later run.
    /// </summary>
    /// <exception cref="ArgumentException">The digest is not letters and digits.</exception>
    public SavedWindows? For(string digest, WindowPass pass)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(digest);
        ArgumentNullException.ThrowIfNull(pass);
        if (!digest.All(char.IsAsciiLetterOrDigit))
        {
            throw new ArgumentException("A content digest is letters and digits.", nameof(digest));
        }

        if (pass.HearingKey is null)
        {
            return null;
        }

        var key = KeyFor(digest, pass);
        var prefix = $"{digest}_{OffsetTag(pass.OffsetSeconds)}_";
        return new SavedWindows(_root, prefix, prefix + Hash(key)[..16], key, pass.Windows.Count);
    }

    /// <summary>
    /// The saved windows of the unshifted pass over <paramref name="digest"/>
    /// whatever its plan turns out to be, or null without a
    /// <paramref name="hearingKey"/>. Each window is saved with its bounds and
    /// resumed into a plan only where that plan holds it exactly
    /// (<see cref="SavedWindows.LoadAsync(IReadOnlyList{TranscriptionWindow}, CancellationToken)"/>).
    /// </summary>
    /// <remarks>
    /// A Watch Session (W22) hears the first windows against a provisional plan
    /// from yt-dlp's claimed duration, then swaps in the real plan once the
    /// whole WAV exists; a later session plans provisionally again. The windows
    /// the plans share are the same audio heard the same way, so keying them by
    /// the plan, as <see cref="For"/> does, would throw away the very windows a
    /// resumed session wants. What a window hears depends only on the file,
    /// the hearing and its own bounds, which is what this key and the bounds
    /// check cover between them.
    /// </remarks>
    /// <exception cref="ArgumentException">The digest is not letters and digits.</exception>
    public SavedWindows? ForAnyPlan(string digest, string? hearingKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(digest);
        if (!digest.All(char.IsAsciiLetterOrDigit))
        {
            throw new ArgumentException("A content digest is letters and digits.", nameof(digest));
        }

        if (hearingKey is null)
        {
            return null;
        }

        var key = string.Create(
            CultureInfo.InvariantCulture,
            $"version={Transcript.CurrentVersion};file={digest};offset=0;{hearingKey};plan=per-window"
        );
        var prefix = $"{digest}_{OffsetTag(0.0)}_";
        return new SavedWindows(_root, prefix, prefix + Hash(key)[..16], key, windowCount: null);
    }

    /// <summary>
    /// Everything a saved window's worth depends on, as one string: the
    /// transcript version, the file's content, the pass's offset, what the
    /// engine hears with, and the window plan (its length, count and a hash of
    /// every window's bounds and share).
    /// </summary>
    public static string KeyFor(string digest, WindowPass pass)
    {
        ArgumentNullException.ThrowIfNull(pass);

        var plan = new StringBuilder();
        foreach (var window in pass.Windows)
        {
            plan.Append(
                CultureInfo.InvariantCulture,
                $"{window.Start:R},{window.End:R},{window.KeepFrom:R},{window.KeepTo:R};"
            );
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"version={Transcript.CurrentVersion};file={digest};offset={pass.OffsetSeconds:R};{pass.HearingKey};plan={pass.DurationSeconds:R}/{pass.Windows.Count}/{Hash(plan.ToString())}"
        );
    }

    /// <summary>
    /// Delete every saved window for the file with <paramref name="digest"/>,
    /// every pass and every key: its transcript is saved, so none of them will
    /// be wanted again. The folder goes too once it is empty. Failures are
    /// ignored - a leftover window is untidy, not a reason to fail a job.
    /// </summary>
    public void Clear(string digest)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(digest);

        foreach (var folder in Folders(_root, digest + "_"))
        {
            TryDeleteFolder(folder);
        }

        try
        {
            if (Directory.Exists(_root) && !Directory.EnumerateFileSystemEntries(_root).Any())
            {
                Directory.Delete(_root);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>
    /// The digest of every file with saved windows whose digest starts with
    /// <paramref name="prefix"/>, each once (W23: Watch Sessions' are
    /// <c>watch…</c>, so their sweep can find them without touching a file
    /// job's). Nothing when the folder cannot be read.
    /// </summary>
    public IReadOnlyList<string> DigestsStartingWith(string prefix)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);

        return
        [
            .. Folders(_root, prefix)
                .Select(path => Path.GetFileName(path))
                .Where(name => name.Contains('_', StringComparison.Ordinal))
                .Select(name => name[..name.IndexOf('_', StringComparison.Ordinal)])
                .Where(digest => digest.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase),
        ];
    }

    /// <summary>
    /// When a window of the file with <paramref name="digest"/> was last saved,
    /// any pass or key: the newest file's write time, or the folder's when it
    /// is empty. Null when nothing is saved for it.
    /// </summary>
    public DateTimeOffset? LastSaved(string digest)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(digest);

        DateTimeOffset? latest = null;
        foreach (var folder in Folders(_root, digest + "_"))
        {
            try
            {
                var times = Directory
                    .EnumerateFiles(folder)
                    .Select(File.GetLastWriteTimeUtc)
                    .DefaultIfEmpty(Directory.GetLastWriteTimeUtc(folder));
                var newest = new DateTimeOffset(times.Max(), TimeSpan.Zero);
                latest = latest is { } known && known > newest ? known : newest;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        return latest;
    }

    /// <summary>The offset in whole milliseconds: the passes are 0 and 4,000.</summary>
    private static string OffsetTag(double offsetSeconds) =>
        string.Create(CultureInfo.InvariantCulture, $"o{(long)Math.Round(offsetSeconds * 1000.0)}");

    private static string Hash(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    internal static IReadOnlyList<string> Folders(string root, string prefix)
    {
        try
        {
            return
            [
                .. Directory
                    .EnumerateDirectories(root)
                    .Where(path =>
                        Path.GetFileName(path)
                            .StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    ),
            ];
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
        catch (IOException)
        {
            return [];
        }
        catch (UnauthorizedAccessException)
        {
            return [];
        }
    }

    internal static void TryDeleteFolder(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

/// <summary>The saved windows of one pass under one key.</summary>
public sealed class SavedWindows
{
    private const string JsonExtension = ".json";

    /// <summary>Suffix of a window still being written, deliberately not <c>.json</c>.</summary>
    private const string PartialExtension = ".writing";

    /// <summary>As the transcript cache writes its files.</summary>
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _root;
    private readonly string _passPrefix;

    /// <summary>The plan's length when the key names the plan; null when each window carries its bounds.</summary>
    private readonly int? _windowCount;

    internal SavedWindows(
        string root,
        string passPrefix,
        string folderName,
        string key,
        int? windowCount
    )
    {
        _root = root;
        _passPrefix = passPrefix;
        _windowCount = windowCount;
        Key = key;
        DirectoryPath = Path.Combine(root, folderName);
    }

    /// <summary>What every window file of this pass must say it was heard under.</summary>
    public string Key { get; }

    /// <summary>The folder this pass's windows are saved in.</summary>
    public string DirectoryPath { get; }

    /// <summary>
    /// Every window saved under exactly this key, by index. Windows the same
    /// pass saved under another key are deleted first: the setting they were
    /// heard under has changed, so they can never be resumed for it. Another
    /// pass's windows (the Rescan's) are left alone - they belong to the same
    /// unfinished job.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The windows were saved for any plan, so only a plan can say which fit.
    /// </exception>
    public Task<IReadOnlyDictionary<int, TranscriptionResult>> LoadAsync(
        CancellationToken cancellationToken = default
    )
    {
        if (_windowCount is not { } count)
        {
            throw new InvalidOperationException(
                "Windows saved for any plan are loaded against a plan."
            );
        }

        return LoadCoreAsync(count, plan: null, cancellationToken);
    }

    /// <summary>
    /// Every window saved under exactly this key that <paramref name="plan"/>
    /// holds at the same index with the same bounds and share, by index. A
    /// window saved without bounds (a file job's, whose key names its plan) is
    /// matched by index alone. Windows the same pass saved under another key
    /// are deleted first, as <see cref="LoadAsync(CancellationToken)"/> does.
    /// </summary>
    public Task<IReadOnlyDictionary<int, TranscriptionResult>> LoadAsync(
        IReadOnlyList<TranscriptionWindow> plan,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(plan);
        return LoadCoreAsync(
            Math.Min(plan.Count, _windowCount ?? plan.Count),
            plan,
            cancellationToken
        );
    }

    private async Task<IReadOnlyDictionary<int, TranscriptionResult>> LoadCoreAsync(
        int windowCount,
        IReadOnlyList<TranscriptionWindow>? plan,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        foreach (var folder in WindowStore.Folders(_root, _passPrefix))
        {
            if (!string.Equals(folder, DirectoryPath, StringComparison.OrdinalIgnoreCase))
            {
                WindowStore.TryDeleteFolder(folder);
            }
        }

        var loaded = new Dictionary<int, TranscriptionResult>();
        if (!Directory.Exists(DirectoryPath))
        {
            return loaded;
        }

        foreach (var path in Directory.EnumerateFiles(DirectoryPath))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!string.Equals(Path.GetExtension(path), JsonExtension, StringComparison.Ordinal))
            {
                continue;
            }

            var saved = await TryReadAsync(path, cancellationToken).ConfigureAwait(false);
            if (
                saved is { Segments: not null, Words: not null }
                && string.Equals(saved.Key, Key, StringComparison.Ordinal)
                && saved.Index >= 0
                && saved.Index < windowCount
                && Fits(saved, plan)
            )
            {
                loaded[saved.Index] = new TranscriptionResult(saved.Segments, saved.Words);
            }
        }

        return loaded;
    }

    /// <summary>
    /// Whether a window read back belongs at its index of <paramref name="plan"/>:
    /// any window when there is no plan to check against or it was saved
    /// without bounds (its key names the plan), otherwise only one whose bounds
    /// and share are the plan's there exactly. Saved and read back as
    /// round-trip doubles, so exact comparison is the right one.
    /// </summary>
    private bool Fits(SavedWindow saved, IReadOnlyList<TranscriptionWindow>? plan)
    {
        if (saved.Window is not { } bounds)
        {
            return _windowCount is not null;
        }

        return plan is null || plan[saved.Index] == bounds.ToWindow();
    }

    /// <summary>
    /// Save what window <paramref name="index"/> heard: written aside, then moved
    /// into place, so a crash mid-write leaves no window rather than half of one.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The windows are saved for any plan, so each must say its bounds.
    /// </exception>
    public Task SaveAsync(
        int index,
        TranscriptionResult heard,
        CancellationToken cancellationToken = default
    )
    {
        if (_windowCount is null)
        {
            throw new InvalidOperationException(
                "A window saved for any plan must be saved with its bounds."
            );
        }

        return SaveCoreAsync(index, window: null, heard, cancellationToken);
    }

    /// <summary>
    /// Save what window <paramref name="index"/>, planned as
    /// <paramref name="window"/>, heard, with its bounds, so it is resumed
    /// only into a plan that holds it exactly.
    /// </summary>
    public Task SaveAsync(
        int index,
        TranscriptionWindow window,
        TranscriptionResult heard,
        CancellationToken cancellationToken = default
    ) => SaveCoreAsync(index, SavedBounds.Of(window), heard, cancellationToken);

    private async Task SaveCoreAsync(
        int index,
        SavedBounds? window,
        TranscriptionResult heard,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentNullException.ThrowIfNull(heard);

        Directory.CreateDirectory(DirectoryPath);
        var path = Path.Combine(
            DirectoryPath,
            index.ToString(CultureInfo.InvariantCulture) + JsonExtension
        );
        var partial = path + PartialExtension;

        try
        {
            await using (
                var stream = new FileStream(
                    partial,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    4096,
                    useAsync: true
                )
            )
            {
                await JsonSerializer
                    .SerializeAsync(
                        stream,
                        new SavedWindow(Key, index, heard.Segments, heard.Words, window),
                        SerializerOptions,
                        cancellationToken
                    )
                    .ConfigureAwait(false);
            }

            File.Move(partial, path, overwrite: true);
        }
        catch
        {
            try
            {
                File.Delete(partial);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }

            throw;
        }
    }

    private static async Task<SavedWindow?> TryReadAsync(
        string path,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                4096,
                useAsync: true
            );
            return await JsonSerializer
                .DeserializeAsync<SavedWindow>(stream, SerializerOptions, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>One window's file; a file job's has no <paramref name="Window"/>.</summary>
    private sealed record SavedWindow(
        string Key,
        int Index,
        IReadOnlyList<Segment>? Segments,
        IReadOnlyList<Word>? Words,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            SavedBounds? Window = null
    );

    /// <summary>
    /// A window's bounds and share as saved. The first share starts at minus
    /// infinity and the last ends at plus, which JSON numbers cannot say.
    /// </summary>
    [JsonNumberHandling(JsonNumberHandling.AllowNamedFloatingPointLiterals)]
    private sealed record SavedBounds(double Start, double End, double KeepFrom, double KeepTo)
    {
        public static SavedBounds Of(TranscriptionWindow window) =>
            new(window.Start, window.End, window.KeepFrom, window.KeepTo);

        public TranscriptionWindow ToWindow() => new(Start, End, KeepFrom, KeepTo);
    }
}
