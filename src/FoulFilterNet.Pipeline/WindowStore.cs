using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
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
    private readonly int _windowCount;

    internal SavedWindows(
        string root,
        string passPrefix,
        string folderName,
        string key,
        int windowCount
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
    public async Task<IReadOnlyDictionary<int, TranscriptionResult>> LoadAsync(
        CancellationToken cancellationToken = default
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
                && saved.Index < _windowCount
            )
            {
                loaded[saved.Index] = new TranscriptionResult(saved.Segments, saved.Words);
            }
        }

        return loaded;
    }

    /// <summary>
    /// Save what window <paramref name="index"/> heard: written aside, then moved
    /// into place, so a crash mid-write leaves no window rather than half of one.
    /// </summary>
    public async Task SaveAsync(
        int index,
        TranscriptionResult heard,
        CancellationToken cancellationToken = default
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
                        new SavedWindow(Key, index, heard.Segments, heard.Words),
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

    /// <summary>One window's file.</summary>
    private sealed record SavedWindow(
        string Key,
        int Index,
        IReadOnlyList<Segment>? Segments,
        IReadOnlyList<Word>? Words
    );
}
