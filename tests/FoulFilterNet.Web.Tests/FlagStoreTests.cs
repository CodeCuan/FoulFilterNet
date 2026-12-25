using System.Text.Json;
using FoulFilterNet.Web.Flags;
using Microsoft.Extensions.Logging.Abstractions;

namespace FoulFilterNet.Web.Tests;

/// <summary>A store over a throwaway folder, with a flag to put in it.</summary>
public abstract class FlagStoreScenario : IDisposable
{
    private readonly TempDirectory _directory = new();

    private protected static readonly DateTimeOffset Now = new(
        2026,
        12,
        25,
        9,
        8,
        7,
        TimeSpan.Zero
    );

    private protected FlagStoreScenario() => Store = Open();

    private protected FlagStore Store { get; }

    private protected string Folder => _directory.Path;

    private protected FlagStore Open() => new(Folder, NullLogger<FlagStore>.Instance);

    private protected static FlagRecord Make(string id, string requestId = "r") =>
        new()
        {
            SchemaVersion = 1,
            Id = id,
            RequestId = requestId,
            CreatedAt = Now,
            Kind = "missed",
            Position = 100.0,
            Video = new("youtube", "jNQXAC9IVRw", null, null, null, null, null),
            Clip = new("pending"),
            Configuration = new("m", true, 0, 0, 0, 0, 0, 0, 0, "v"),
        };

    private protected FlagRecord Add(string requestId = "r", DateTimeOffset? at = null) =>
        Store
            .Create(requestId, at ?? Now, id => Make(id, requestId) with { CreatedAt = at ?? Now })
            .Flag;

    private protected string InFolder(string name) => Path.Combine(Folder, name);

    public void Dispose()
    {
        _directory.Dispose();
        GC.SuppressFinalize(this);
    }
}

public sealed class WhenAFlagIsStored : FlagStoreScenario
{
    private readonly FlagRecord _flag;

    public WhenAFlagIsStored() => _flag = Add();

    [Fact]
    public void IsOnDisk() => File.Exists(InFolder(_flag.Id + ".json")).ShouldBeTrue();

    [Fact]
    public void LeavesNothingHalfWritten() =>
        Directory.GetFiles(Folder, "*.writing").ShouldBeEmpty();

    [Fact]
    public void ReadsBackTheSameAfterARestart() =>
        JsonSerializer.Serialize(Open().Find(_flag.Id)).ShouldBe(JsonSerializer.Serialize(_flag));

    [Fact]
    public void TheSameRequestIsTheSameFlagAfterARestart() =>
        Open().Create("r", Now, id => Make(id)).Flag.Id.ShouldBe(_flag.Id);

    [Fact]
    public void IsStillPendingAfterARestart() => Open().HasPending.ShouldBeTrue();

    [Fact]
    public void TheListIsNewestFirst()
    {
        var later = Add("later", Now.AddMinutes(1));
        Store.List().Select(flag => flag.Id).ShouldBe([later.Id, _flag.Id]);
    }

    [Fact]
    public void TheOldestPendingFlagIsNext()
    {
        Add("later", Now.AddMinutes(1));
        Store.NextPending()!.Id.ShouldBe(_flag.Id);
    }

    [Fact]
    public void AChangeThatThrowsChangesNothing()
    {
        Should.Throw<FlagRefusedException>(() =>
            Store.Update(_flag.Id, _ => throw new FlagRefusedException("no"))
        );
        Store.Find(_flag.Id).ShouldBe(_flag);
    }

    /// <summary>Someone reading the old file blocks the move on Windows, and does not for long.</summary>
    [Fact]
    public void AWriteOutlastsABriefReader()
    {
        var reader = new FileStream(
            InFolder(_flag.Id + ".json"),
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read
        );

        // A thread of its own: the pool may be busy with every other test's host.
        var closing = new Thread(() =>
        {
            Thread.Sleep(40);
            reader.Dispose();
        });
        closing.Start();
        Store.Update(_flag.Id, flag => flag with { Note = "saved" });
        closing.Join();
        Open().Find(_flag.Id)!.Note.ShouldBe("saved");
    }
}

/// <summary>A note, a review and a finishing capture change different parts of one record.</summary>
public sealed class WhenOneFlagIsChangedFromEverywhereAtOnce : FlagStoreScenario
{
    private readonly FlagRecord _after;
    private readonly FlagRecord _onDisk;

    public WhenOneFlagIsChangedFromEverywhereAtOnce()
    {
        var id = Add().Id;
        var clip = InFolder("cut.tmp");
        File.WriteAllText(clip, "audio");
        Action[] changes =
        [
            () => Store.Update(id, flag => flag with { Note = "a note" }),
            () =>
                Store.Update(
                    id,
                    flag => flag with { Review = new("silent_no_cut", Now, null, [], []) }
                ),
            () =>
                Store.FinishCapture(
                    id,
                    clip,
                    flag => flag with { Clip = new("captured", null, 66, 116) }
                ),
            .. Enumerable
                .Range(0, 20)
                .Select(_ =>
                    (Action)(
                        () => Store.Update(id, flag => flag with { Position = flag.Position + 1 })
                    )
                ),
        ];
        Parallel.ForEach(changes, change => change());
        _after = Store.Find(id)!;
        _onDisk = Open().Find(id)!;
    }

    [Fact]
    public void KeepsTheNote() => _after.Note.ShouldBe("a note");

    [Fact]
    public void KeepsTheReview() => _after.Review.ShouldNotBeNull();

    [Fact]
    public void KeepsTheClip() => _after.Clip.Status.ShouldBe("captured");

    [Fact]
    public void LosesNoChange() => _after.Position.ShouldBe(120.0);

    [Fact]
    public void WritesDownWhatItHolds() =>
        (_onDisk.Note, _onDisk.Clip.Status, _onDisk.Position, _onDisk.Review?.Outcome).ShouldBe(
            ("a note", "captured", 120.0, "silent_no_cut")
        );
}

public sealed class WhenOneRequestArrivesManyTimesAtOnce : FlagStoreScenario
{
    private readonly (FlagRecord Flag, bool Created)[] _results;

    public WhenOneRequestArrivesManyTimesAtOnce() =>
        _results = [
            .. Enumerable
                .Range(0, 16)
                .AsParallel()
                .WithDegreeOfParallelism(16)
                .Select(_ => Store.Create("same", Now, id => Make(id, "same"))),
        ];

    [Fact]
    public void MakesOneFlag() => _results.Count(result => result.Created).ShouldBe(1);

    [Fact]
    public void AnswersEveryoneWithIt() =>
        _results.Select(result => result.Flag.Id).Distinct().Count().ShouldBe(1);

    [Fact]
    public void WritesOneRecord() => Directory.GetFiles(Folder, "2*.json").Length.ShouldBe(1);
}

/// <summary>Deleting wins: a capture that ends later has nothing to write to.</summary>
public sealed class WhenAFlagIsDeletedBeforeItsCaptureEnds : FlagStoreScenario
{
    private readonly bool _finished;
    private readonly string _id;

    public WhenAFlagIsDeletedBeforeItsCaptureEnds()
    {
        _id = Add().Id;
        var clip = InFolder("cut.tmp");
        File.WriteAllText(clip, "audio");
        Store.Delete(_id);
        _finished = Store.FinishCapture(_id, clip, flag => flag);
    }

    [Fact]
    public void TheCaptureIsToldSo() => _finished.ShouldBeFalse();

    [Fact]
    public void NoRecordComesBack() => File.Exists(InFolder(_id + ".json")).ShouldBeFalse();

    [Fact]
    public void NoClipIsLeft() => File.Exists(InFolder(_id + ".flac")).ShouldBeFalse();

    [Fact]
    public void AFailureCannotBringItBackEither() =>
        Store.Update(_id, flag => flag with { Note = "failed" }).ShouldBeNull();
}

/// <summary>Whatever is in the folder, the service starts and lists what it can.</summary>
public sealed class WhenTheFolderHoldsRubbish : FlagStoreScenario
{
    private const string Corrupt = "20261225-000000-00000001";
    private const string Orphan = "20261225-000000-00000009";

    private readonly FlagStore _store;
    private readonly string _good;
    private readonly IReadOnlyList<FlagRecord> _listed;

    public WhenTheFolderHoldsRubbish()
    {
        _good = Add().Id;
        var sound = File.ReadAllText(InFolder(_good + ".json"));

        Write(Corrupt + ".json", "{ not json");
        Write(Corrupt + ".flac", "its audio");
        Write("20261225-000000-00000002.json", "");
        Write("20261225-000000-00000003.json", "null");
        Write("20261225-000000-00000004.json", "[]");
        Write("20261225-000000-00000005.json", "{}");
        Write("20261225-000000-00000006.json", sound);
        Write(
            "20261225-000000-00000007.json",
            Altered(7, "\"schema_version\": 1", "\"schema_version\": 99")
        );
        Write(
            "20261225-000000-00000008.json",
            Altered(
                8,
                "\"player_cuts\": null",
                "\"player_cuts\": {\"session\":null,\"revision\":null,\"cuts\":[{\"start\":1,\"end\":2}]}"
            )
        );
        Write(Orphan + ".flac", "audio with no record");
        Write("half.json.writing", "{");
        Write("notes.txt", "the user's own");
        _store = Open();
        _listed = _store.List();

        string Altered(int number, string from, string to)
        {
            sound.ShouldContain(from);
            return sound
                .Replace(_good, $"20261225-000000-0000000{number}", StringComparison.Ordinal)
                .Replace(from, to, StringComparison.Ordinal);
        }
    }

    private void Write(string name, string content) => File.WriteAllText(InFolder(name), content);

    [Fact]
    public void ListsOnlyWhatItCanRead() => _listed.Select(f => f.Id).ShouldBe([_good]);

    [Fact]
    public void LeavesADamagedRecordForItsOwner() =>
        File.Exists(InFolder(Corrupt + ".json")).ShouldBeTrue();

    [Fact]
    public void LeavesADamagedRecordsAudioToo() =>
        File.Exists(InFolder(Corrupt + ".flac")).ShouldBeTrue();

    [Fact]
    public void DeletesAudioThatNoRecordNames() =>
        File.Exists(InFolder(Orphan + ".flac")).ShouldBeFalse();

    [Fact]
    public void LeavesFilesItDoesNotKnow() => File.Exists(InFolder("notes.txt")).ShouldBeTrue();

    [Fact]
    public void StillTakesNewFlags() =>
        _store.Create("new", Now, id => Make(id, "new")).Created.ShouldBeTrue();
}

public sealed class WhenAClipIsBeingPlayedWhileItsFlagIsDeleted : FlagStoreScenario
{
    private readonly bool _deleted;
    private readonly string _id;

    public WhenAClipIsBeingPlayedWhileItsFlagIsDeleted()
    {
        _id = Add().Id;
        var clip = InFolder("cut.tmp");
        File.WriteAllText(clip, "audio");
        Store.FinishCapture(_id, clip, flag => flag with { Clip = new("captured", null, 0, 5) });
        using var playing = Store.OpenClip(_id)!;
        _deleted = Store.Delete(_id);
    }

    [Fact]
    public void IsDeleted() => _deleted.ShouldBeTrue();

    [Fact]
    public void LeavesNoAudio() => File.Exists(InFolder(_id + ".flac")).ShouldBeFalse();
}
