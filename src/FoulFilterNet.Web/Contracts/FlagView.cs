using FoulFilterNet.Web.Flags;

namespace FoulFilterNet.Web.Contracts;

/// <summary>The answer to <c>GET /flags</c>, newest first.</summary>
public sealed record FlagListView(IReadOnlyList<FlagSummaryView> Flags);

/// <summary>The answer to <c>POST /flags/samples</c>.</summary>
/// <param name="Heard">New swears found so far; one over <paramref name="Wanted"/> when the last cut holds two.</param>
/// <param name="Ids">The samples made, in the video's order; empty until there are enough or all is heard.</param>
public sealed record FlagSamplesView(int Heard, int Wanted, IReadOnlyList<string> Ids);

/// <summary>One flag in the list: enough to draw its row and to know when to ask again.</summary>
/// <param name="ClipStatus">One of <see cref="FlagClipStatus"/>.</param>
/// <param name="Outcome">The review's, one of <see cref="FlagOutcomes"/>; null while there is none.</param>
public sealed record FlagSummaryView(
    string Id,
    DateTimeOffset CreatedAt,
    string Kind,
    double Position,
    string Note,
    string? Category,
    string Provider,
    string VideoId,
    string? Title,
    string? Channel,
    string ClipStatus,
    string? ClipError,
    bool Reviewed,
    string? Outcome,
    DateTimeOffset? ReviewedAt
)
{
    public static FlagSummaryView From(FlagRecord flag)
    {
        ArgumentNullException.ThrowIfNull(flag);
        return new FlagSummaryView(
            flag.Id,
            flag.CreatedAt,
            flag.Kind,
            flag.Position,
            flag.Note,
            flag.Category,
            flag.Video.Provider,
            flag.Video.VideoId,
            flag.Video.Title,
            flag.Video.Channel,
            flag.Clip.Status,
            flag.Clip.Error,
            flag.Review is not null,
            flag.Review?.Outcome,
            flag.Review?.ReviewedAt
        );
    }
}
