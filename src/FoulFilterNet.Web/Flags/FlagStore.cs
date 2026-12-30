using System.Text.Json;

namespace FoulFilterNet.Web.Flags;

/// <summary>
/// The flags on disk, in <c>flags/</c> under the data root: a JSON record and a FLAC
/// clip each, and the manifests of the reviewed ones and of them all.
/// </summary>
/// <remarks>
/// <para>
/// <b>One lock.</b> Records are read once and kept in memory, and every change goes
/// through <see cref="Update"/>, <see cref="FinishCapture"/> or <see cref="Delete"/>,
/// which change the record as it stands under the lock. So a note, a review and a
/// finishing capture that land together all survive, and a capture that finishes
/// after its flag was deleted finds nothing to write to.
/// </para>
/// <para>
/// <b>Disk first.</b> A change is written aside, flushed and moved into place before
/// memory moves on, so what a client was told is saved is saved. Writes throw
/// <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> when they
/// cannot be made, leaving the flag as it was.
/// </para>
/// <para>
/// <b>Never in the way of starting.</b> A record that cannot be read is logged, left
/// on disk and otherwise ignored.
/// </para>
/// </remarks>
public sealed partial class FlagStore
{
    /// <summary>The manifest's name. It is not a flag id, so no listing takes it for one.</summary>
    public const string ManifestFileName = "manifest.json";

    /// <summary>The name of the list of every clip, reviewed or not. Not a flag id either.</summary>
    public const string ClipListFileName = "clips.json";

    /// <summary>What a clip is.</summary>
    public const string ClipExtension = ".flac";

    private const string RecordExtension = ".json";
    private const string WritingExtension = ".writing";
    private const int WriteAttempts = 12;
    private static readonly TimeSpan WriteRetryDelay = TimeSpan.FromMilliseconds(30);

    private readonly Lock _gate = new();
    private readonly string _directory;
    private readonly ILogger _logger;
    private Dictionary<string, FlagRecord>? _flags;

    public FlagStore(string directory, ILogger<FlagStore> logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(logger);
        _directory = directory;
        _logger = logger;
    }

    /// <summary>Where the manifest is written.</summary>
    public string ManifestPath => Path.Combine(_directory, ManifestFileName);

    /// <summary>Whether any flag still waits for its audio. False when the folder cannot be read.</summary>
    public bool HasPending
    {
        get
        {
            try
            {
                return NextPending() is not null;
            }
            catch (Exception exception)
                when (exception is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Every flag, newest first; samples made together in the order they are in the video.
    /// </summary>
    public IReadOnlyList<FlagRecord> List()
    {
        lock (_gate)
        {
            return
            [
                .. Flags()
                    .Values.OrderByDescending(flag => flag.CreatedAt)
                    .ThenBy(flag => flag.Sample is null ? 0.0 : flag.Position)
                    .ThenByDescending(flag => flag.Id, StringComparer.Ordinal),
            ];
        }
    }

    /// <summary>The flag, or null when there is none or <paramref name="id"/> is not an id.</summary>
    public FlagRecord? Find(string id)
    {
        lock (_gate)
        {
            return FlagId.IsValid(id) ? Flags().GetValueOrDefault(id) : null;
        }
    }

    /// <summary>The flag still waiting for its audio that has waited longest.</summary>
    public FlagRecord? NextPending()
    {
        lock (_gate)
        {
            return Flags()
                .Values.Where(flag => flag.Clip.Status == FlagClipStatus.Pending)
                .OrderBy(flag => flag.CreatedAt)
                .ThenBy(flag => flag.Id, StringComparer.Ordinal)
                .FirstOrDefault();
        }
    }

    /// <summary>
    /// Save the flag <paramref name="make"/> builds for a new id, or return the one
    /// already saved under <paramref name="requestId"/>, whichever run saved it.
    /// </summary>
    public (FlagRecord Flag, bool Created) Create(
        string requestId,
        DateTimeOffset now,
        Func<string, FlagRecord> make
    )
    {
        ArgumentNullException.ThrowIfNull(make);
        lock (_gate)
        {
            var existing = Flags()
                .Values.FirstOrDefault(flag =>
                    string.Equals(flag.RequestId, requestId, StringComparison.Ordinal)
                );
            if (existing is not null)
            {
                return (existing, false);
            }

            var flag = make(NewId(now));
            Save(flag);
            return (flag, true);
        }
    }

    /// <summary>The samples saved for <paramref name="requestId"/>, in the video's order; empty when none are.</summary>
    public IReadOnlyList<FlagRecord> SamplesOf(string requestId)
    {
        lock (_gate)
        {
            return
            [
                .. Flags()
                    .Values.Where(flag =>
                        flag.Kind == FlagKinds.Sample
                        && flag.RequestId.StartsWith(requestId + ":", StringComparison.Ordinal)
                    )
                    .OrderBy(flag => flag.Position),
            ];
        }
    }

    /// <summary>
    /// Save the samples <paramref name="make"/> builds, or return those already saved
    /// for <paramref name="requestId"/>. It is given every record there is and answers
    /// with one function to an id each, all under the lock, so that two requests at once
    /// cannot take the same swear. When one cannot be written those before it are taken
    /// back, as a few would look like the whole answer to whoever asked again. A process
    /// killed half way does leave a few: this request is then answered with those, and
    /// another one gets the rest.
    /// </summary>
    public (IReadOnlyList<FlagRecord> Flags, bool Created) CreateSamples(
        string requestId,
        DateTimeOffset now,
        Func<IReadOnlyCollection<FlagRecord>, IReadOnlyList<Func<string, FlagRecord>>> make
    )
    {
        ArgumentNullException.ThrowIfNull(make);
        lock (_gate)
        {
            if (SamplesOf(requestId) is { Count: > 0 } existing)
            {
                return (existing, false);
            }

            var saved = new List<FlagRecord>();
            try
            {
                foreach (var one in make(Flags().Values))
                {
                    var flag = one(NewId(now));
                    Save(flag);
                    saved.Add(flag);
                }
            }
            catch
            {
                foreach (var flag in saved)
                {
                    TryDelete(RecordPath(flag.Id));
                    Flags().Remove(flag.Id);
                }

                throw;
            }

            return (saved, saved.Count > 0);
        }
    }

    /// <summary>
    /// Change a flag. <paramref name="change"/> is given it as it stands and may throw
    /// to refuse; returning the same instance writes nothing. Null when there is no
    /// such flag.
    /// </summary>
    public FlagRecord? Update(string id, Func<FlagRecord, FlagRecord> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (_gate)
        {
            if (Find(id) is not { } flag)
            {
                return null;
            }

            var changed = change(flag);
            if (!ReferenceEquals(changed, flag))
            {
                Save(changed);
                // Everything else the manifest says of a flag comes with its clip.
                if (
                    !ReferenceEquals(changed.Review, flag.Review)
                    || changed.Category != flag.Category
                    || changed.Note != flag.Note
                )
                {
                    WriteManifest();
                }
            }

            return changed;
        }
    }

    /// <summary>
    /// Move <paramref name="clipFile"/> in as the flag's clip and record it. False,
    /// with the file left where it is, when the flag has been deleted meanwhile.
    /// </summary>
    public bool FinishCapture(string id, string clipFile, Func<FlagRecord, FlagRecord> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (_gate)
        {
            if (Find(id) is not { } flag)
            {
                return false;
            }

            File.Move(clipFile, ClipPath(id), overwrite: true);
            Save(change(flag));
            WriteManifest();
            return true;
        }
    }

    /// <summary>
    /// Delete the clip and then the record, so that a clip which cannot be deleted
    /// still has a flag to try again from. False when there is no such flag.
    /// </summary>
    public bool Delete(string id)
    {
        lock (_gate)
        {
            if (Find(id) is null)
            {
                return false;
            }

            File.Delete(ClipPath(id));
            File.Delete(RecordPath(id));
            Flags().Remove(id);
            WriteManifest();
            return true;
        }
    }

    /// <summary>Whether the flag's clip is there to be played.</summary>
    public bool HasClip(FlagRecord flag)
    {
        ArgumentNullException.ThrowIfNull(flag);
        return flag.Clip.Status == FlagClipStatus.Captured && File.Exists(ClipPath(flag.Id));
    }

    /// <summary>
    /// The clip, or null when there is none. Opened so that the flag can still be
    /// deleted while a page is playing it.
    /// </summary>
    public FileStream? OpenClip(string id)
    {
        lock (_gate)
        {
            return Find(id) is { } flag && HasClip(flag)
                ? new FileStream(
                    ClipPath(id),
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read | FileShare.Delete,
                    bufferSize: 64 * 1024,
                    useAsync: true
                )
                : null;
        }
    }

    private string NewId(DateTimeOffset now)
    {
        string id;
        do
        {
            id = FlagId.New(now);
        } while (Flags().ContainsKey(id) || File.Exists(RecordPath(id)));

        return id;
    }

    private string RecordPath(string id) => Checked(id, RecordExtension);

    private string ClipPath(string id) => Checked(id, ClipExtension);

    private string Checked(string id, string extension) =>
        FlagId.IsValid(id)
            ? Path.Combine(_directory, id + extension)
            : throw new ArgumentException("Not a flag id.", nameof(id));

    private void Save(FlagRecord flag)
    {
        WriteAtomically(
            RecordPath(flag.Id),
            JsonSerializer.SerializeToUtf8Bytes(flag, FlagJson.Stored)
        );
        Flags()[flag.Id] = flag;
    }

    /// <summary>
    /// Both lists are derived from the records and rebuilt at the next start too, so
    /// failing to write them fails nothing else.
    /// </summary>
    private void WriteManifest()
    {
        var withClips = Flags().Values.Where(HasClip).ToList();
        TryWrite(ManifestPath, FlagManifest.Build(withClips));
        TryWrite(Path.Combine(_directory, ClipListFileName), FlagManifest.BuildClips(withClips));
    }

    private void TryWrite(string path, string content)
    {
        try
        {
            WriteAtomically(path, System.Text.Encoding.UTF8.GetBytes(content));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogManifestFailed(exception, path);
        }
    }

    private static void WriteAtomically(string path, byte[] content)
    {
        var writing = path + WritingExtension;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using (
                    var stream = new FileStream(
                        writing,
                        FileMode.Create,
                        FileAccess.Write,
                        FileShare.None
                    )
                )
                {
                    stream.Write(content);
                    stream.Flush(flushToDisk: true);
                }

                File.Move(writing, path, overwrite: true);
                return;
            }
            catch (Exception exception)
                when (exception is IOException or UnauthorizedAccessException
                    && attempt < WriteAttempts
                )
            {
                // On Windows a scanner or a reader of the old file blocks the move briefly.
                Thread.Sleep(WriteRetryDelay);
            }
        }
    }

    /// <summary>The flags, read from disk the first time. Call under the lock.</summary>
    private Dictionary<string, FlagRecord> Flags()
    {
        if (_flags is not null)
        {
            return _flags;
        }

        Directory.CreateDirectory(_directory);
        var flags = new Dictionary<string, FlagRecord>(StringComparer.Ordinal);
        foreach (var path in Directory.GetFiles(_directory))
        {
            var id = Path.GetFileNameWithoutExtension(path);
            if (path.EndsWith(WritingExtension, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(path);
            }
            else if (!FlagId.IsValid(id))
            {
                continue;
            }
            else if (path.EndsWith(RecordExtension, StringComparison.OrdinalIgnoreCase))
            {
                if (TryRead(path, id) is { } flag)
                {
                    flags[id] = flag;
                }
            }
            else if (
                path.EndsWith(ClipExtension, StringComparison.OrdinalIgnoreCase)
                && !File.Exists(RecordPath(id))
            )
            {
                // Someone's viewing with no record left to delete it by.
                TryDelete(path);
            }
        }

        _flags = flags;
        WriteManifest();
        return flags;
    }

    private FlagRecord? TryRead(string path, string id)
    {
        try
        {
            var flag = JsonSerializer.Deserialize<FlagRecord>(
                File.ReadAllBytes(path),
                FlagJson.Stored
            );
            if (flag is not null && IsSound(flag, id))
            {
                return flag;
            }

            LogUnreadable(null, path);
        }
        catch (Exception exception)
            when (exception
                    is IOException
                        or UnauthorizedAccessException
                        or JsonException
                        or InvalidOperationException
                        or NotSupportedException
            )
        {
            LogUnreadable(exception, path);
        }

        return null;
    }

    private static bool IsSound(FlagRecord flag, string id) =>
        flag.SchemaVersion == FlagRecord.CurrentVersion
        && string.Equals(flag.Id, id, StringComparison.Ordinal)
        && FlagKinds.IsKnown(flag.Kind)
        && FlagClipStatus.IsKnown(flag.Clip.Status)
        && double.IsFinite(flag.Position)
        && flag.Position >= 0.0
        && (flag.Kind == FlagKinds.Sample) == (flag.Sample is not null)
        && flag.Sample
            is null
                or { From: >= 0.0 and < double.PositiveInfinity, To: < double.PositiveInfinity }
        && (flag.Sample is null || flag.Sample.To > flag.Sample.From)
        && (flag.Review is null || FlagOutcomes.IsKnown(flag.Review.Outcome));

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Skipped {Path}: not a flag this build can read"
    )]
    private partial void LogUnreadable(Exception? exception, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not write {Path}")]
    private partial void LogManifestFailed(Exception exception, string path);
}
