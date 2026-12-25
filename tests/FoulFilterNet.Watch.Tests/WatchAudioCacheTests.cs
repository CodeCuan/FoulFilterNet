using FoulFilterNet.Domain;
using FoulFilterNet.Pipeline;
using FoulFilterNet.Sources;
using FoulFilterNet.Transcription;
using FoulFilterNet.Watch;

namespace FoulFilterNet.Watch.Tests;

/// <summary>Helpers for poking at a <see cref="WatchAudioCache"/>'s files.</summary>
internal static class AudioCacheFiles
{
    public static string EntryDirectory(Harness harness, VideoRef video) =>
        Path.Combine(harness.AudioRoot, WatchSession.SavedWindowsDigest(video));

    public static string EntryFile(Harness harness, VideoRef video) =>
        Path.Combine(EntryDirectory(harness, video), WatchAudioCache.EntryFileName);

    public static string AudioFile(Harness harness, VideoRef video) =>
        Path.Combine(EntryDirectory(harness, video), "audio.webm");

    public static IReadOnlyList<string> Folders(Harness harness) =>
        Directory.Exists(harness.AudioRoot)
            ? [.. Directory.EnumerateDirectories(harness.AudioRoot).Select(Path.GetFileName)!]
            : [];

    public static WebAudio Fetch(Harness harness, VideoRef? video = null) =>
        harness
            .AudioCache!.FetchAsync(harness.Source, video ?? Harness.Video)
            .GetAwaiter()
            .GetResult();

    /// <summary>Save a window for <paramref name="video"/> as a session would, written at <paramref name="at"/>.</summary>
    public static void SaveWindow(Harness harness, VideoRef video, DateTimeOffset at) =>
        SaveWindow(harness, WatchSession.SavedWindowsDigest(video), at);

    public static void SaveWindow(Harness harness, string digest, DateTimeOffset at)
    {
        var saved = new WindowStore(harness.TranscriptRoot).ForAnyPlan(digest, "model=fake")!;
        var plan = TranscriptionWindows.Plan(90.0);
        saved.SaveAsync(0, plan[0], new TranscriptionResult([], [])).GetAwaiter().GetResult();
        foreach (var file in Directory.EnumerateFiles(saved.DirectoryPath))
        {
            File.SetLastWriteTimeUtc(file, at.UtcDateTime);
        }
    }
}

public sealed class WhenAudioIsFetchedIntoTheCache : IDisposable
{
    private readonly Harness _harness = new() { CachesAudio = true };
    private readonly WebAudio _audio;

    public WhenAudioIsFetchedIntoTheCache() => _audio = AudioCacheFiles.Fetch(_harness);

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void KeepsTheAudioInTheVideosEntry() =>
        _audio.AudioPath.ShouldBe(AudioCacheFiles.AudioFile(_harness, Harness.Video));

    [Fact]
    public void KeepsTheFileItFetched() =>
        File.ReadAllText(_audio.AudioPath).ShouldBe("not really audio");

    /// <summary>Aside, so a half-written download never sits where a whole one is looked for.</summary>
    [Fact]
    public void FetchesIntoAFolderAside() =>
        Path.GetFileName(_harness.Source.Directories.Single())
            .ShouldStartWith(WatchSession.SavedWindowsDigest(Harness.Video) + ".partial-");

    [Fact]
    public void LeavesOnlyTheEntry() =>
        AudioCacheFiles
            .Folders(_harness)
            .ShouldBe([WatchSession.SavedWindowsDigest(Harness.Video)]);

    [Fact]
    public void ReportsWhatTheSourceReported() =>
        (
            _audio.Title,
            _audio.DurationSeconds,
            _audio.Extension,
            _audio.FormatId,
            _audio.Codec
        ).ShouldBe(("Me at the zoo", 101.0, "webm", "251", "opus"));

    [Fact]
    public void CountsAsUsedNow() =>
        _harness.AudioCache!.LastUsed(Harness.Video).ShouldBe(Harness.Epoch);
}

public sealed class WhenCachedAudioIsOpenedLater : IDisposable
{
    private static readonly DateTimeOffset Later = Harness.Epoch.AddDays(5);

    private readonly Harness _harness = new() { CachesAudio = true };
    private readonly WebAudio _fetched;
    private readonly WebAudio? _opened;

    public WhenCachedAudioIsOpenedLater()
    {
        _harness.Source.DurationSeconds = 25_200.0;
        _fetched = AudioCacheFiles.Fetch(_harness);
        _harness.Time.SetUtcNow(Later);
        _opened = _harness.AudioCache!.TryOpen(Harness.Video);
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void OpensWhatWasFetched() => _opened.ShouldBe(_fetched);

    [Fact]
    public void KeepsTheClaimedDuration() => _opened!.DurationSeconds.ShouldBe(25_200.0);

    [Fact]
    public void RunsNoDownload() => _harness.Source.Calls.ShouldBe(1);

    [Fact]
    public void CountsAsUsedWhenOpened() =>
        _harness.AudioCache!.LastUsed(Harness.Video).ShouldBe(Later);
}

public sealed class WhenNothingIsCached : IDisposable
{
    private readonly Harness _harness = new() { CachesAudio = true };

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void OpensNothing() => _harness.AudioCache!.TryOpen(Harness.Video).ShouldBeNull();

    [Fact]
    public void HasNoLastUse() => _harness.AudioCache!.LastUsed(Harness.Video).ShouldBeNull();

    [Fact]
    public void MakesNoFolder()
    {
        _harness.AudioCache!.TryOpen(Harness.Video);
        Directory.Exists(_harness.AudioRoot).ShouldBeFalse();
    }
}

public sealed class WhenACachedEntryCannotBeTrusted : IDisposable
{
    private readonly Harness _harness = new() { CachesAudio = true };

    public WhenACachedEntryCannotBeTrusted() => AudioCacheFiles.Fetch(_harness);

    public void Dispose() => _harness.Dispose();

    public static TheoryData<string> Damage => ["entry", "truncated", "missing", "empty", "key"];

    private void Spoil(string damage)
    {
        var entry = AudioCacheFiles.EntryFile(_harness, Harness.Video);
        var audio = AudioCacheFiles.AudioFile(_harness, Harness.Video);
        switch (damage)
        {
            case "entry":
                File.WriteAllText(entry, "{ not json");
                break;
            case "truncated":
                File.WriteAllText(audio, "not real");
                break;
            case "missing":
                File.Delete(audio);
                break;
            case "empty":
                File.WriteAllText(entry, "");
                break;
            case "key":
                File.WriteAllText(
                    entry,
                    File.ReadAllText(entry)
                        .Replace(Harness.Video.Key, "youtube-DQW4W9WGXCQ", StringComparison.Ordinal)
                );
                break;
        }
    }

    [Theory]
    [MemberData(nameof(Damage))]
    public void OpensNothing(string damage)
    {
        Spoil(damage);
        _harness.AudioCache!.TryOpen(Harness.Video).ShouldBeNull();
    }

    [Theory]
    [MemberData(nameof(Damage))]
    public void DeletesTheEntry(string damage)
    {
        Spoil(damage);
        _harness.AudioCache!.TryOpen(Harness.Video);
        Directory.Exists(AudioCacheFiles.EntryDirectory(_harness, Harness.Video)).ShouldBeFalse();
    }

    [Fact]
    public void IsReplacedByTheNextFetch()
    {
        Spoil("truncated");
        var audio = AudioCacheFiles.Fetch(_harness);
        _harness.AudioCache!.TryOpen(Harness.Video).ShouldBe(audio);
    }
}

public sealed class WhenAFetchIntoTheCacheFails : IDisposable
{
    private readonly Harness _harness = new() { CachesAudio = true };
    private readonly Exception _thrown;

    public WhenAFetchIntoTheCacheFails()
    {
        _harness.Source.Failure = FakeAudioSource.Failing(WebAudioFailure.Network, "offline");
        _thrown = Should.Throw<WebAudioException>(() => AudioCacheFiles.Fetch(_harness));
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void PassesTheFailureOn() =>
        _thrown.ShouldBeOfType<WebAudioException>().Kind.ShouldBe(WebAudioFailure.Network);

    [Fact]
    public void LeavesNothingBehind() => AudioCacheFiles.Folders(_harness).ShouldBeEmpty();

    [Fact]
    public void LeavesNothingToOpen() => _harness.AudioCache!.TryOpen(Harness.Video).ShouldBeNull();
}

public sealed class WhenAFetchIntoTheCacheIsCancelled : IDisposable
{
    private readonly Harness _harness = new() { CachesAudio = true };

    public WhenAFetchIntoTheCacheIsCancelled()
    {
        var held = _harness.Source.Hold = new Gate();
        using var cancellation = new CancellationTokenSource();
        var fetching = _harness.AudioCache!.FetchAsync(
            _harness.Source,
            Harness.Video,
            cancellation.Token
        );
        held.WaitUntilEntered();
        cancellation.Cancel();
        Should.Throw<OperationCanceledException>(() => fetching.GetAwaiter().GetResult());
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void LeavesNothingBehind() => AudioCacheFiles.Folders(_harness).ShouldBeEmpty();

    [Fact]
    public void LeavesNothingToOpen() => _harness.AudioCache!.TryOpen(Harness.Video).ShouldBeNull();
}

public sealed class WhenCachedAudioIsDeleted : IDisposable
{
    private readonly Harness _harness = new() { CachesAudio = true };

    public WhenCachedAudioIsDeleted()
    {
        AudioCacheFiles.Fetch(_harness);
        AudioCacheFiles.Fetch(_harness, Harness.OtherVideo);
        _harness.AudioCache!.Delete(Harness.Video);
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void DeletesTheEntry() =>
        Directory.Exists(AudioCacheFiles.EntryDirectory(_harness, Harness.Video)).ShouldBeFalse();

    [Fact]
    public void KeepsOtherVideos() =>
        _harness.AudioCache!.TryOpen(Harness.OtherVideo).ShouldNotBeNull();

    [Fact]
    public void DoesNotMindDeletingTwice() =>
        Should.NotThrow(() => _harness.AudioCache!.Delete(Harness.Video));
}

/// <summary>
/// W23: a video nobody has come back to for <see cref="WatchOptions.AudioRetention"/>
/// leaves nothing behind - neither its audio nor the windows W22 saved for it.
/// </summary>
public sealed class WhenTheCacheIsSweptAfterTheRetention : IDisposable
{
    private static readonly TimeSpan Retention = TimeSpan.FromDays(21);
    private static readonly VideoRef Recent = VideoRef.Create("youtube", "recent00000");
    private static readonly VideoRef Watching = VideoRef.Create("youtube", "watching000");
    private static readonly VideoRef WindowsOnly = VideoRef.Create("youtube", "windowsonly");
    private static readonly VideoRef FreshWindows = VideoRef.Create("youtube", "freshwindow");

    private readonly Harness _harness = new() { CachesAudio = true, SavesWindows = true };
    private readonly DateTimeOffset _now = Harness.Epoch.AddDays(22);
    private readonly string _partial;
    private readonly string _unrelated;
    private readonly int _swept;

    public WhenTheCacheIsSweptAfterTheRetention()
    {
        // Used at the epoch: 22 days ago by the time of the sweep.
        AudioCacheFiles.Fetch(_harness);
        AudioCacheFiles.SaveWindow(_harness, Harness.Video, Harness.Epoch);
        AudioCacheFiles.Fetch(_harness, Watching);
        AudioCacheFiles.SaveWindow(_harness, WindowsOnly, Harness.Epoch);
        AudioCacheFiles.SaveWindow(_harness, FreshWindows, _now.AddDays(-1));

        // A file job's windows, however old, are not this sweep's to prune.
        AudioCacheFiles.SaveWindow(_harness, "0123456789abcdef0123456789abcdef", Harness.Epoch);

        _partial = Path.Combine(
            _harness.AudioRoot,
            WatchSession.SavedWindowsDigest(Recent) + ".partial-0123"
        );
        Directory.CreateDirectory(_partial);
        _unrelated = Path.Combine(_harness.AudioRoot, "notes");
        Directory.CreateDirectory(_unrelated);

        _harness.Time.SetUtcNow(_now.AddDays(-1));
        AudioCacheFiles.Fetch(_harness, Recent);
        _harness.Time.SetUtcNow(_now);

        using (_harness.AudioCache!.Hold(Watching))
        {
            _swept = _harness.AudioCache.SweepIdle(Retention);
        }
    }

    public void Dispose() => _harness.Dispose();

    private IReadOnlyList<string> WindowDigests =>
        new WindowStore(_harness.TranscriptRoot).DigestsStartingWith("watch");

    [Fact]
    public void DeletesTheIdleVideosAudio() =>
        _harness.AudioCache!.TryOpen(Harness.Video).ShouldBeNull();

    [Fact]
    public void DeletesTheIdleVideosWindows() =>
        WindowDigests.ShouldNotContain(WatchSession.SavedWindowsDigest(Harness.Video));

    [Fact]
    public void DeletesIdleWindowsWithNoAudio() =>
        WindowDigests.ShouldNotContain(WatchSession.SavedWindowsDigest(WindowsOnly));

    [Fact]
    public void KeepsRecentWindowsWithNoAudio() =>
        WindowDigests.ShouldContain(WatchSession.SavedWindowsDigest(FreshWindows));

    [Fact]
    public void KeepsAFileJobsWindows() =>
        new WindowStore(_harness.TranscriptRoot)
            .LastSaved("0123456789abcdef0123456789abcdef")
            .ShouldNotBeNull();

    [Fact]
    public void KeepsAVideoUsedWithinTheRetention() =>
        _harness.AudioCache!.TryOpen(Recent).ShouldNotBeNull();

    /// <summary>A live session holds its video, however long ago it was last used.</summary>
    [Fact]
    public void KeepsAVideoThatIsHeld() => _harness.AudioCache!.TryOpen(Watching).ShouldNotBeNull();

    /// <summary>No fetch holds it, so it is what a crash left half-written.</summary>
    [Fact]
    public void DeletesAnAbandonedPartialFetch() => Directory.Exists(_partial).ShouldBeFalse();

    [Fact]
    public void LeavesFoldersItDidNotMake() => Directory.Exists(_unrelated).ShouldBeTrue();

    [Fact]
    public void CountsTheVideosItPruned() => _swept.ShouldBe(2);
}

public sealed class WhenAHeldVideosPartialFetchIsSwept : IDisposable
{
    private readonly Harness _harness = new() { CachesAudio = true };
    private readonly string _partial;

    public WhenAHeldVideosPartialFetchIsSwept()
    {
        _partial = Path.Combine(
            _harness.AudioRoot,
            WatchSession.SavedWindowsDigest(Harness.Video) + ".partial-0123"
        );
        Directory.CreateDirectory(_partial);
        using (_harness.AudioCache!.Hold(Harness.Video))
        {
            _harness.AudioCache.SweepIdle(TimeSpan.FromDays(21));
        }
    }

    public void Dispose() => _harness.Dispose();

    /// <summary>It is a download in progress.</summary>
    [Fact]
    public void KeepsIt() => Directory.Exists(_partial).ShouldBeTrue();
}

public sealed class WhenTheCacheIsSweptWithNothingInIt : IDisposable
{
    private readonly Harness _harness = new() { CachesAudio = true, SavesWindows = true };

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void PrunesNothing() =>
        _harness.AudioCache!.SweepIdle(TimeSpan.FromDays(21)).ShouldBe(0);

    [Fact]
    public void MakesNoFolder()
    {
        _harness.AudioCache!.SweepIdle(TimeSpan.FromDays(21));
        Directory.Exists(_harness.AudioRoot).ShouldBeFalse();
    }
}

public sealed class WhenAHeldVideoIsReleased : IDisposable
{
    private readonly Harness _harness = new() { CachesAudio = true };

    public WhenAHeldVideoIsReleased()
    {
        AudioCacheFiles.Fetch(_harness);
        var first = _harness.AudioCache!.Hold(Harness.Video);
        var second = _harness.AudioCache.Hold(Harness.Video);
        first.Dispose();
        first.Dispose();
        _harness.Time.Advance(TimeSpan.FromDays(30));
        _harness.AudioCache.SweepIdle(TimeSpan.FromDays(21));
        second.Dispose();
    }

    public void Dispose() => _harness.Dispose();

    /// <summary>Two sessions may overlap while one cleans up; the second still holds it.</summary>
    [Fact]
    public void StaysHeldWhileAnyHoldRemains() =>
        _harness.AudioCache!.TryOpen(Harness.Video).ShouldNotBeNull();

    [Fact]
    public void IsSweptOnceAllAreReleased()
    {
        _harness.AudioCache!.SweepIdle(TimeSpan.FromDays(21));
        _harness.AudioCache.TryOpen(Harness.Video).ShouldBeNull();
    }
}

/// <summary>
/// The real dev file source (W16) writes where yt-dlp would, so a dev file
/// video is kept like a YouTube one: proof the cache fits a real source's
/// layout, not just the fake's.
/// </summary>
public sealed class WhenADevFileIsFetchedIntoTheCache : IDisposable
{
    private readonly Harness _harness = new() { CachesAudio = true };
    private readonly VideoRef _video;
    private readonly WebAudio _fetched;
    private readonly WebAudio? _opened;

    public WhenADevFileIsFetchedIntoTheCache()
    {
        var files = Path.Combine(_harness.Root, "dev-files");
        Directory.CreateDirectory(files);
        File.WriteAllText(Path.Combine(files, "clip.m4a"), "an m4a, near enough");
        VideoRef.TryCreateFile("clip.m4a", out var video).ShouldBeTrue();
        _video = video!;

        var source = new DevFileAudioSource(_harness.Source, new DevFileDirectory(files));
        _fetched = _harness.AudioCache!.FetchAsync(source, _video).GetAwaiter().GetResult();
        _opened = _harness.AudioCache.TryOpen(_video);
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void KeepsTheCopy() =>
        File.ReadAllText(_fetched.AudioPath).ShouldBe("an m4a, near enough");

    [Fact]
    public void OpensItAgain() => _opened.ShouldBe(_fetched);

    [Fact]
    public void KeepsItsContainer() => _opened!.Extension.ShouldBe("m4a");

    [Fact]
    public void NeverAsksTheRealSource() => _harness.Source.Calls.ShouldBe(0);
}

/// <summary>A flag's clip is cut from the kept download while the session may still be using it (F01).</summary>
public sealed class WhenKeptAudioIsCopiedOut : IDisposable
{
    private readonly Harness _harness = new() { CachesAudio = true };
    private readonly WebAudio _fetched;
    private readonly WebAudio? _copy;
    private readonly string _directory;
    private readonly string _entryBefore;

    public WhenKeptAudioIsCopiedOut()
    {
        _fetched = AudioCacheFiles.Fetch(_harness);
        _entryBefore = File.ReadAllText(AudioCacheFiles.EntryFile(_harness, Harness.Video));
        _directory = Path.Combine(_harness.AudioRoot, "..", "copied");
        _harness.Time.SetUtcNow(Harness.Epoch.AddDays(5));
        _copy = _harness.AudioCache!.TryCopyTo(Harness.Video, _directory);
    }

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void WritesTheCopyWhereItWasAsked() =>
        _copy!.AudioPath.ShouldBe(Path.Combine(_directory, "audio.webm"));

    [Fact]
    public void CopiesTheAudio() => File.ReadAllText(_copy!.AudioPath).ShouldBe("not really audio");

    [Fact]
    public void ReportsWhatTheFetchReported() =>
        (_copy! with { AudioPath = _fetched.AudioPath }).ShouldBe(_fetched);

    [Fact]
    public void LeavesTheKeptAudioThere() => File.Exists(_fetched.AudioPath).ShouldBeTrue();

    [Fact]
    public void DoesNotCountAsAUse() =>
        File.ReadAllText(AudioCacheFiles.EntryFile(_harness, Harness.Video)).ShouldBe(_entryBefore);
}

public sealed class WhenThereIsNoTrustworthyAudioToCopy : IDisposable
{
    private readonly Harness _harness = new() { CachesAudio = true };
    private readonly string _directory;

    public WhenThereIsNoTrustworthyAudioToCopy() =>
        _directory = Path.Combine(_harness.AudioRoot, "..", "copied");

    public void Dispose() => _harness.Dispose();

    [Fact]
    public void CopiesNothingWhenNothingIsKept() =>
        _harness.AudioCache!.TryCopyTo(Harness.Video, _directory).ShouldBeNull();

    [Fact]
    public void RefusesAFileOfTheWrongSize()
    {
        File.AppendAllText(AudioCacheFiles.Fetch(_harness).AudioPath, "more");
        _harness.AudioCache!.TryCopyTo(Harness.Video, _directory).ShouldBeNull();
    }

    /// <summary>Deleting is the session's decision: it may be the one writing it.</summary>
    [Fact]
    public void LeavesWhatItDoesNotTrustAlone()
    {
        var audio = AudioCacheFiles.Fetch(_harness).AudioPath;
        File.AppendAllText(audio, "more");
        _harness.AudioCache!.TryCopyTo(Harness.Video, _directory);
        File.Exists(audio).ShouldBeTrue();
    }

    [Fact]
    public void AFileHeldOpenIsNotCopied()
    {
        using var held = new FileStream(
            AudioCacheFiles.Fetch(_harness).AudioPath,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.None
        );
        _harness.AudioCache!.TryCopyTo(Harness.Video, _directory).ShouldBeNull();
    }

    [Fact]
    public void AFileHeldOpenIsNotDeletedEither()
    {
        var audio = AudioCacheFiles.Fetch(_harness).AudioPath;
        using (new FileStream(audio, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            _harness.AudioCache!.TryCopyTo(Harness.Video, _directory);
        }

        File.Exists(audio).ShouldBeTrue();
    }
}
