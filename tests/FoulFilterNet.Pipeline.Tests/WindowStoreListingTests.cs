using FoulFilterNet.Transcription;

namespace FoulFilterNet.Pipeline.Tests;

/// <summary>
/// W23: a Watch Session's saved windows are pruned once the video has gone
/// unwatched for weeks, so the sweep has to find them by digest and say when
/// each was last written.
/// </summary>
public sealed class WhenSavedWindowsAreListed : IDisposable
{
    private const string Key = "model=large-v3-turbo";
    private const string Watched = "watch0123456789abcdef0123456789abcdef";
    private const string Other = "watchfedcba9876543210fedcba9876543210";

    private static readonly DateTimeOffset Older = new(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Newer = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly TempDirectory _directory = new();
    private readonly WindowStore _store;

    public WhenSavedWindowsAreListed()
    {
        _store = new WindowStore(_directory.Path);
        var plan = TranscriptionWindows.Plan(90.0);
        Save(Watched, plan, 0, Older);
        Save(Watched, plan, 1, Newer);
        Save(Other, plan, 0, Older);
        WindowFixture.Save(_directory.Path, WindowFixture.Pass(), 0);
    }

    public void Dispose() => _directory.Dispose();

    private void Save(
        string digest,
        IReadOnlyList<TranscriptionWindow> plan,
        int index,
        DateTimeOffset at
    )
    {
        var saved = _store.ForAnyPlan(digest, Key)!;
        saved.SaveAsync(index, plan[index], WindowFixture.Heard(index)).GetAwaiter().GetResult();
        foreach (var file in Directory.EnumerateFiles(saved.DirectoryPath, $"{index}.json"))
        {
            File.SetLastWriteTimeUtc(file, at.UtcDateTime);
        }
    }

    [Fact]
    public void FindsEveryDigestWithThePrefix() =>
        _store.DigestsStartingWith("watch").Order().ShouldBe([Watched, Other]);

    [Fact]
    public void LeavesOutDigestsWithoutThePrefix() =>
        _store.DigestsStartingWith("watch").ShouldNotContain(WindowFixture.Digest);

    [Fact]
    public void SaysWhenTheLatestWindowWasSaved() => _store.LastSaved(Watched).ShouldBe(Newer);

    [Fact]
    public void SaysNothingForADigestWithNoWindows() =>
        _store.LastSaved("watch00000000000000000000000000000000").ShouldBeNull();

    [Fact]
    public void FindsNothingBeforeAnythingIsSaved() =>
        new WindowStore(Path.Combine(_directory.Path, "empty"))
            .DigestsStartingWith("watch")
            .ShouldBeEmpty();
}
