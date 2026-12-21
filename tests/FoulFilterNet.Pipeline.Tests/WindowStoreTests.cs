using FoulFilterNet.Domain;
using FoulFilterNet.Transcription;

namespace FoulFilterNet.Pipeline.Tests;

/// <summary>Shared passes and windows for the saved-window specs.</summary>
internal static class WindowFixture
{
    public const string Digest = CacheFixture.Digest;

    public static WindowPass Pass(
        string? hearingKey = "model=large-v3-turbo",
        double offset = 0.0,
        double duration = 90.0
    ) => new(hearingKey, offset, duration, TranscriptionWindows.Plan(duration));

    public static TranscriptionResult Heard(int index) =>
        new(
            [new Segment(12.0 + (index / 3.0), 12.4, $"window {index} heard")],
            [new Word($"w{index}", 12.0 + (index / 3.0), 12.4 + (index / 7.0))]
        );

    public static IReadOnlyDictionary<int, TranscriptionResult> Load(
        string directory,
        WindowPass pass,
        string digest = Digest
    ) => new WindowStore(directory).For(digest, pass)!.LoadAsync().GetAwaiter().GetResult();

    public static void Save(string directory, WindowPass pass, int index, string digest = Digest) =>
        new WindowStore(directory)
            .For(digest, pass)!
            .SaveAsync(index, Heard(index))
            .GetAwaiter()
            .GetResult();
}

/// <summary>
/// L02: each window a long job hears is saved as it finishes, and a later run
/// of the same pass reads back exactly what was heard.
/// </summary>
public sealed class WhenWindowsAreSavedAndReadBack : IDisposable
{
    private readonly TempDirectory _directory = new();
    private readonly IReadOnlyDictionary<int, TranscriptionResult> _loaded;
    private readonly SavedWindows _saved;

    public WhenWindowsAreSavedAndReadBack()
    {
        _saved = new WindowStore(_directory.Path).For(WindowFixture.Digest, WindowFixture.Pass())!;
        _saved.SaveAsync(0, WindowFixture.Heard(0)).GetAwaiter().GetResult();
        _saved.SaveAsync(1, WindowFixture.Heard(1)).GetAwaiter().GetResult();

        _loaded = WindowFixture.Load(_directory.Path, WindowFixture.Pass());
    }

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void ReadsBackEveryWindowSaved() => _loaded.Keys.Order().ShouldBe([0, 1]);

    /// <remarks>Times are doubles with thirds and sevenths in them: they must survive exactly.</remarks>
    [Fact]
    public void ReadsBackTheWordsExactly() =>
        _loaded[1].Words.ShouldBe(WindowFixture.Heard(1).Words);

    [Fact]
    public void ReadsBackTheSegmentsExactly() =>
        _loaded[1].Segments.ShouldBe(WindowFixture.Heard(1).Segments);

    [Fact]
    public void KeepsThemNextToTheTranscriptCache() =>
        Path.GetDirectoryName(Path.GetDirectoryName(_saved.DirectoryPath))
            .ShouldBe(_directory.Path);

    [Fact]
    public void NamesTheirFolderAfterTheFile() =>
        Path.GetFileName(_saved.DirectoryPath).ShouldStartWith(WindowFixture.Digest);

    /// <remarks>Written aside and moved into place, like the transcript itself.</remarks>
    [Fact]
    public void LeavesNoHalfWrittenFileBehind() =>
        Directory
            .EnumerateFiles(_directory.Path, "*", SearchOption.AllDirectories)
            .ShouldAllBe(path => path.EndsWith(".json", StringComparison.Ordinal));

    /// <remarks>The cache lists its entries by digest prefix; a saved window must not be one.</remarks>
    [Fact]
    public async Task IsInvisibleToTheTranscriptCache() =>
        (
            await new TranscriptStore(_directory.Path).FindAsync(
                WindowFixture.Digest,
                TestContext.Current.CancellationToken
            )
        ).ShouldBeNull();

    [Fact]
    public void KeysThemByEverythingTheyDependOn() =>
        _saved.Key.ShouldBe(WindowStore.KeyFor(WindowFixture.Digest, WindowFixture.Pass()));
}

/// <summary>
/// The key: the content hash, the transcript version, the pass's offset,
/// what the engine hears with and the window plan. A change to any of them
/// means nothing saved under the old key is resumed.
/// </summary>
public sealed class WhenTheKeyOfASavedPassChanges : IDisposable
{
    private readonly TempDirectory _directory = new();

    public WhenTheKeyOfASavedPassChanges()
    {
        WindowFixture.Save(_directory.Path, WindowFixture.Pass(), 0);
        WindowFixture.Save(_directory.Path, WindowFixture.Pass(), 1);
    }

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void ResumesNothingForAnotherModel() =>
        WindowFixture.Load(_directory.Path, WindowFixture.Pass("model=base")).ShouldBeEmpty();

    [Fact]
    public void ResumesNothingForOtherPriorityTuning() =>
        WindowFixture
            .Load(_directory.Path, WindowFixture.Pass("model=large-v3-turbo;priority=on;sub=6/2.5"))
            .ShouldBeEmpty();

    [Fact]
    public void ResumesNothingForTheRescanPass() =>
        WindowFixture
            .Load(_directory.Path, WindowFixture.Pass(offset: RescanPass.DefaultOffsetSeconds))
            .ShouldBeEmpty();

    [Fact]
    public void ResumesNothingForAnotherPlan() =>
        WindowFixture.Load(_directory.Path, WindowFixture.Pass(duration: 91.0)).ShouldBeEmpty();

    [Fact]
    public void ResumesNothingForAnotherFile() =>
        WindowFixture
            .Load(_directory.Path, WindowFixture.Pass(), CacheFixture.OtherDigest)
            .ShouldBeEmpty();

    [Fact]
    public void NamesTheTranscriptVersionInTheKey() =>
        WindowStore
            .KeyFor(WindowFixture.Digest, WindowFixture.Pass())
            .ShouldContain($"version={Transcript.CurrentVersion}");

    [Fact]
    public void StillResumesTheSamePass() =>
        WindowFixture.Load(_directory.Path, WindowFixture.Pass()).Count.ShouldBe(2);

    /// <remarks>
    /// Windows heard under a setting since changed can never be resumed for
    /// this pass, so they are not left to pile up.
    /// </remarks>
    [Fact]
    public void ForgetsTheOldKeysWindowsOnceThePassStartsUnderANewOne()
    {
        WindowFixture.Load(_directory.Path, WindowFixture.Pass("model=base"));

        WindowFixture.Load(_directory.Path, WindowFixture.Pass()).ShouldBeEmpty();
    }

    /// <remarks>The Rescan Pass's windows belong to the same unfinished job; they stay.</remarks>
    [Fact]
    public void KeepsTheOtherPassesWindowsWhenOnePassStarts()
    {
        WindowFixture.Load(
            _directory.Path,
            WindowFixture.Pass(offset: RescanPass.DefaultOffsetSeconds)
        );

        WindowFixture.Load(_directory.Path, WindowFixture.Pass()).Count.ShouldBe(2);
    }
}

/// <summary>
/// A saved window that cannot be trusted is a window to hear again, never an
/// error and never a window resumed as current.
/// </summary>
public sealed class WhenASavedWindowCannotBeTrusted : IDisposable
{
    private readonly TempDirectory _directory = new();
    private readonly IReadOnlyDictionary<int, TranscriptionResult> _loaded;

    public WhenASavedWindowCannotBeTrusted()
    {
        var saved = new WindowStore(_directory.Path).For(
            WindowFixture.Digest,
            WindowFixture.Pass()
        )!;
        saved.SaveAsync(0, WindowFixture.Heard(0)).GetAwaiter().GetResult();
        Directory.CreateDirectory(saved.DirectoryPath);

        // Truncated mid-write by something other than this store.
        File.WriteAllText(Path.Combine(saved.DirectoryPath, "1.json"), "{\"key\":");
        // Another key's window, copied in by hand.
        File.WriteAllText(
            Path.Combine(saved.DirectoryPath, "2.json"),
            File.ReadAllText(Path.Combine(saved.DirectoryPath, "0.json"))
                .Replace("model=large-v3-turbo", "model=base", StringComparison.Ordinal)
                .Replace("\"index\":0", "\"index\":2", StringComparison.Ordinal)
        );
        // An index the plan does not have.
        File.WriteAllText(
            Path.Combine(saved.DirectoryPath, "9.json"),
            File.ReadAllText(Path.Combine(saved.DirectoryPath, "0.json"))
                .Replace("\"index\":0", "\"index\":9", StringComparison.Ordinal)
        );
        // A save that never finished.
        File.WriteAllText(Path.Combine(saved.DirectoryPath, "3.json.writing"), "{");

        _loaded = WindowFixture.Load(_directory.Path, WindowFixture.Pass());
    }

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void ResumesOnlyTheGoodWindow() => _loaded.Keys.ShouldBe([0]);
}

/// <summary>
/// Once the whole transcript is saved, the windows it was made from are
/// deleted - every pass's, under every key, for that file only.
/// </summary>
public sealed class WhenTheWholeTranscriptHasBeenSaved : IDisposable
{
    private readonly TempDirectory _directory = new();
    private readonly string _windows;

    public WhenTheWholeTranscriptHasBeenSaved()
    {
        WindowFixture.Save(_directory.Path, WindowFixture.Pass(), 0);
        WindowFixture.Save(
            _directory.Path,
            WindowFixture.Pass(offset: RescanPass.DefaultOffsetSeconds),
            0
        );
        WindowFixture.Save(_directory.Path, WindowFixture.Pass(), 0, CacheFixture.OtherDigest);
        _windows = Path.Combine(_directory.Path, WindowStore.FolderName);

        new WindowStore(_directory.Path).Clear(WindowFixture.Digest);
    }

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void DeletesThatFilesWindows() =>
        Directory.EnumerateDirectories(_windows, WindowFixture.Digest + "*").ShouldBeEmpty();

    [Fact]
    public void LeavesAnotherFilesWindowsAlone() =>
        Directory
            .EnumerateDirectories(_windows, CacheFixture.OtherDigest + "*")
            .ShouldHaveSingleItem();

    [Fact]
    public void RemovesTheFolderOnceNothingIsLeftInIt()
    {
        new WindowStore(_directory.Path).Clear(CacheFixture.OtherDigest);

        Directory.Exists(_windows).ShouldBeFalse();
    }

    [Fact]
    public void IsHappyWithNothingToDelete() =>
        Should.NotThrow(() => new WindowStore(_directory.Path).Clear("0000"));
}

public sealed class WhenAPassCannotBeKeyed : IDisposable
{
    private readonly TempDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    /// <remarks>An engine that cannot say what it hears with gives no key to trust a window by.</remarks>
    [Fact]
    public void SavesNothingWithoutAHearingKey() =>
        new WindowStore(_directory.Path)
            .For(WindowFixture.Digest, WindowFixture.Pass(hearingKey: null))
            .ShouldBeNull();

    /// <remarks>The digest becomes a folder name, so it must be one.</remarks>
    [Fact]
    public void RefusesADigestThatIsNotAName() =>
        Should.Throw<ArgumentException>(() =>
            new WindowStore(_directory.Path).For("..\\x", WindowFixture.Pass())
        );
}
