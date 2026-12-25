using System.Text.Json;

namespace FoulFilterNet.Web.Flags;

/// <summary>
/// The reviewed flags as an evaluator manifest: the format of
/// <c>tests/fixtures/media/manifest.json</c>, and <c>scored</c>, the stretch each
/// review speaks for.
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
                    ]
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
        IReadOnlyList<Truth> Hits
    );

    private sealed record Truth(string Phrase, double Start, double End);
}
