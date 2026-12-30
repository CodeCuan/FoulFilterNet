using System.Text.Json;
using System.Text.Json.Serialization;

namespace FoulFilterNet.Web.Flags;

/// <summary>
/// The clips as evaluator manifests, in the format of
/// <c>tests/fixtures/media/manifest.json</c>: the reviewed ones with their swears and
/// <c>scored</c>, the stretch each review speaks for, and all of them with neither.
/// </summary>
/// <remarks>
/// Only a flag marked <see cref="FlagOutcomes.Marked"/> that has its clip is ground
/// truth. A swear on no list is left out: nothing could ever report it, so it would
/// score as a miss for ever.
/// </remarks>
public static class FlagManifest
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    public static string Build(IEnumerable<FlagRecord> withClips)
    {
        ArgumentNullException.ThrowIfNull(withClips);

        var fixtures = new List<Fixture>();
        foreach (var flag in withClips.OrderBy(flag => flag.Id, StringComparer.Ordinal))
        {
            if (
                flag.Review is not { Outcome: FlagOutcomes.Marked, Region: { } region } review
                || FlagJudgement.For(flag) is not { } judgement
            )
            {
                continue;
            }

            fixtures.Add(
                new Fixture(
                    flag.Id + FlagStore.ClipExtension,
                    "audio",
                    judgement.Duration,
                    region,
                    [
                        .. review
                            .Swears.Where(swear => swear.OnList && swear.ListPhrase is not null)
                            .OrderBy(swear => swear.Start)
                            .Select(swear => new Truth(swear.ListPhrase!, swear.Start, swear.End)),
                    ],
                    flag.Category,
                    FlagCategories.IsSetAside(flag.Category) ? true : null,
                    flag.Note.Length > 0 ? flag.Note : null
                )
            );
        }

        return JsonSerializer.Serialize(
            new Manifest(
                "FoulFilterNet.Web, from reviewed flags",
                "Marked by hand on real audio. Only 'scored' was judged: nothing is claimed about the rest of a clip.",
                fixtures
            ),
            Options
        );
    }

    /// <summary>
    /// Every clip there is, for the evaluator to say how it would cut them
    /// (<see cref="FlagVariants"/>). No ground truth and no <c>scored</c>, so nothing it
    /// reports is set aside, and its scores mean nothing.
    /// </summary>
    public static string BuildClips(IEnumerable<FlagRecord> withClips)
    {
        ArgumentNullException.ThrowIfNull(withClips);

        return JsonSerializer.Serialize(
            new ClipList(
                "FoulFilterNet.Web, from every captured clip",
                "Nothing is marked here: for making variants with, not for scoring.",
                [
                    .. withClips
                        .OrderBy(flag => flag.Id, StringComparer.Ordinal)
                        .Select(flag => (flag.Id, Judgement: FlagJudgement.For(flag)))
                        .Where(clip => clip.Judgement is not null)
                        .Select(clip => new Clip(
                            clip.Id + FlagStore.ClipExtension,
                            "audio",
                            clip.Judgement!.Duration,
                            []
                        )),
                ]
            ),
            Options
        );
    }

    private sealed record ClipList(string GeneratedBy, string Note, IReadOnlyList<Clip> Fixtures);

    private sealed record Clip(
        string File,
        string Kind,
        double Duration,
        IReadOnlyList<Truth> Hits
    );

    private sealed record Manifest(
        string GeneratedBy,
        string Note,
        IReadOnlyList<Fixture> Fixtures
    );

    private sealed record Fixture(
        string File,
        string Kind,
        double Duration,
        FlagSpan Scored,
        IReadOnlyList<Truth> Hits,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Category,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? SetAside,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Note
    );

    private sealed record Truth(string Phrase, double Start, double End);
}
