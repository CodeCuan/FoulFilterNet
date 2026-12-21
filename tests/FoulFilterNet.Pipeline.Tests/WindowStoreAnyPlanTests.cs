using FoulFilterNet.Domain;
using FoulFilterNet.Transcription;

namespace FoulFilterNet.Pipeline.Tests;

/// <summary>
/// W22: a Watch Session hears against a provisional plan and then the real
/// one, so its saved windows are keyed without the plan and each carries its
/// own bounds instead. A window is resumed into a plan only where that plan
/// holds it exactly.
/// </summary>
public sealed class WhenWindowsAreSavedForAnyPlan : IDisposable
{
    private const string Key = "model=large-v3-turbo";

    /// <remarks>Claimed 200 s, really 200.4 s: the first seven windows agree, the last two do not.</remarks>
    private static readonly IReadOnlyList<TranscriptionWindow> Provisional =
        TranscriptionWindows.Plan(200.0);

    private static readonly IReadOnlyList<TranscriptionWindow> Real = TranscriptionWindows.Plan(
        200.4
    );

    private readonly TempDirectory _directory = new();
    private readonly SavedWindows _saved;

    public WhenWindowsAreSavedForAnyPlan()
    {
        _saved = Store().ForAnyPlan(WindowFixture.Digest, Key)!;
        Save(_saved, Provisional, 0);
        Save(_saved, Provisional, 1);
        Save(_saved, Real, 8);
    }

    public void Dispose() => _directory.Dispose();

    private WindowStore Store() => new(_directory.Path);

    private static void Save(SavedWindows saved, IReadOnlyList<TranscriptionWindow> plan, int i) =>
        saved.SaveAsync(i, plan[i], WindowFixture.Heard(i)).GetAwaiter().GetResult();

    private IReadOnlyDictionary<int, TranscriptionResult> Load(
        IReadOnlyList<TranscriptionWindow> plan,
        string key = Key,
        string digest = WindowFixture.Digest
    ) => Store().ForAnyPlan(digest, key)!.LoadAsync(plan).GetAwaiter().GetResult();

    [Fact]
    public void ChecksThePlanHasDifferentLastWindows() => Provisional[8].ShouldNotBe(Real[8]);

    [Fact]
    public void ResumesWindowsSavedUnderTheProvisionalPlanIntoTheRealOne() =>
        Load(Real).Keys.Order().ShouldBe([0, 1, 8]);

    [Fact]
    public void ResumesNoWindowWhoseBoundsThePlanDoesNotHold() =>
        Load(Provisional).Keys.Order().ShouldBe([0, 1]);

    [Fact]
    public void ReadsBackTheWordsExactly() =>
        Load(Real)[1].Words.ShouldBe(WindowFixture.Heard(1).Words);

    /// <remarks>The last window's share runs to plus infinity, which JSON has no number for.</remarks>
    [Fact]
    public void KeepsAnUnboundedShare() =>
        Load(Real)[8].Words.ShouldBe(WindowFixture.Heard(8).Words);

    [Fact]
    public void ResumesNothingForAnotherHearingKey() =>
        Load(Real, key: "model=base").ShouldBeEmpty();

    [Fact]
    public void ResumesNothingForAnotherVideo() =>
        Load(Real, digest: CacheFixture.OtherDigest).ShouldBeEmpty();

    [Fact]
    public void ResumesNothingBeyondThePlan() => Load(Real.Take(1).ToList()).Keys.ShouldBe([0]);

    [Fact]
    public void NamesTheTranscriptVersionInTheKey() =>
        _saved.Key.ShouldContain($"version={Transcript.CurrentVersion}");

    [Fact]
    public void KeysThemByTheHearing() => _saved.Key.ShouldContain(Key);

    [Fact]
    public void LeavesThePlanOutOfTheKey() =>
        _saved.Key.ShouldNotContain(WindowStore.KeyFor(WindowFixture.Digest, WindowFixture.Pass()));

    /// <remarks>Without its bounds a window cannot be matched to another plan.</remarks>
    [Fact]
    public void RefusesAWindowWithoutItsBounds() =>
        Should.Throw<InvalidOperationException>(() =>
            _saved.SaveAsync(2, WindowFixture.Heard(2)).GetAwaiter().GetResult()
        );

    /// <remarks>Only a plan says which saved window still fits.</remarks>
    [Fact]
    public void RefusesToLoadWithoutAPlan() =>
        Should.Throw<InvalidOperationException>(() => _saved.LoadAsync().GetAwaiter().GetResult());

    [Fact]
    public void SavesNothingWithoutAHearingKey() =>
        Store().ForAnyPlan(WindowFixture.Digest, hearingKey: null).ShouldBeNull();

    [Fact]
    public void IsClearedWithTheFile()
    {
        Store().Clear(WindowFixture.Digest);

        Load(Real).ShouldBeEmpty();
    }

    /// <remarks>Saved windows are still found by the file job's per-plan pass of the same digest.</remarks>
    [Fact]
    public void IsNotResumedByAFileJobsPass() =>
        WindowFixture.Load(_directory.Path, WindowFixture.Pass()).ShouldBeEmpty();
}

/// <summary>A file job's window file is unchanged by W22: no bounds are written into it.</summary>
public sealed class WhenAFileJobSavesAWindow : IDisposable
{
    private readonly TempDirectory _directory = new();
    private readonly string _json;

    public WhenAFileJobSavesAWindow()
    {
        WindowFixture.Save(_directory.Path, WindowFixture.Pass(), 0);
        var saved = new WindowStore(_directory.Path).For(
            WindowFixture.Digest,
            WindowFixture.Pass()
        )!;
        _json = File.ReadAllText(Path.Combine(saved.DirectoryPath, "0.json"));
    }

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void WritesNoBounds() => _json.ShouldNotContain("\"window\":");

    [Fact]
    public async Task LoadsAgainstItsOwnPlanToo() =>
        (
            await new WindowStore(_directory.Path)
                .For(WindowFixture.Digest, WindowFixture.Pass())!
                .LoadAsync(WindowFixture.Pass().Windows, TestContext.Current.CancellationToken)
        ).Keys.ShouldBe([0]);
}
