using System.Reflection;
using FoulFilterNet.Domain;
using FoulFilterNet.Domain.Abstractions;
using FoulFilterNet.Pipeline;
using FoulFilterNet.Sources;
using FoulFilterNet.Transcription;
using FoulFilterNet.Watch;
using FoulFilterNet.Web.Contracts;
using Microsoft.Extensions.Options;

namespace FoulFilterNet.Web.Flags;

/// <summary>
/// Reads what the service knows about a stretch of a video: from its Watch Session,
/// which it neither starts nor keeps alive, or from the saved Transcript.
/// </summary>
public sealed class FlagAnalyst
{
    private readonly WatchSessionManager _sessions;
    private readonly IBadWordsSource _badWords;
    private readonly ITranscriptStore _transcripts;

    public FlagAnalyst(
        WatchSessionManager sessions,
        IBadWordsSource badWords,
        TranscriptStoreFactory transcripts,
        IOptions<StorageOptions> storage,
        IOptions<TranscriptionOptions> transcription,
        PriorityTuning tuning
    )
    {
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(badWords);
        ArgumentNullException.ThrowIfNull(transcripts);
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(transcription);
        ArgumentNullException.ThrowIfNull(tuning);

        _sessions = sessions;
        _badWords = badWords;
        _transcripts = transcripts(storage.Value.ResolvedTranscriptDirectory);

        var options = transcription.Value;
        Configuration = new FlagConfiguration(
            options.Model,
            options.PriorityPass,
            tuning.Padding.Pre,
            tuning.Padding.Post,
            tuning.MinimumCutSeconds,
            tuning.SubWindows.LengthSeconds,
            tuning.SubWindows.StepSeconds,
            sessions.CutPadding.Ordinary.Pre,
            sessions.CutPadding.Ordinary.Post,
            typeof(FlagAnalyst)
                .Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion
                ?? "unknown"
        );
    }

    /// <summary>The settings in force, which do not change while the service runs.</summary>
    public FlagConfiguration Configuration { get; }

    /// <summary>The session's own answer for <paramref name="stretch"/>; null when it has none.</summary>
    public static FlagAnalysis? FromSession(WatchSnapshot? snapshot, FlagSpan stretch) =>
        snapshot?.Analysis is { } analysis
            ? Build(
                "session",
                snapshot.SessionId,
                WireNames.Of(snapshot.State),
                snapshot.FromCache,
                analysis,
                stretch
            )
            : null;

    /// <summary>
    /// The best account of <paramref name="stretch"/> there is by now: whichever of the
    /// session, the saved Transcript and <paramref name="earlier"/> had heard most of
    /// it. A session started afresh since the flag may have heard less than the one
    /// flagged, so the newest is not always the best.
    /// </summary>
    public async Task<FlagAnalysis?> RefreshAsync(
        VideoRef video,
        FlagSpan stretch,
        FlagAnalysis? earlier,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(video);

        var candidates = new[]
        {
            FromSession(_sessions.Find(video), stretch),
            await FromTranscriptAsync(video, stretch, cancellationToken).ConfigureAwait(false),
            earlier is null ? null : Trim(earlier, stretch),
        };

        // MaxBy keeps the first of equals, so the newest wins a tie.
        return candidates
            .OfType<FlagAnalysis>()
            .MaxBy(analysis => analysis.Coverage.Sum(covered => covered.To - covered.From));
    }

    /// <summary>
    /// All that has been heard of <paramref name="video"/>: by its Watch Session, or by
    /// the one that saved its Transcript. Null when there is neither.
    /// </summary>
    /// <exception cref="InvalidOperationException">The Bad Words List cannot be read.</exception>
    public async Task<FlagHearing?> HearAsync(VideoRef video, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(video);

        // Cancelled is as good as gone: nothing more will come of it.
        if (_sessions.Find(video) is { State: not WatchState.Cancelled } session)
        {
            return new FlagHearing(
                session.State.IsFailure()
                    ? session.Reason ?? "The audio of this video could not be heard."
                    : null,
                session.Title,
                session.Analysis,
                stretch => FromSession(session, stretch)
            );
        }

        return await SavedAsync(video, cancellationToken).ConfigureAwait(false) is { } saved
            ? new FlagHearing(null, null, saved, stretch => FromSaved(saved, stretch))
            : null;
    }

    private async Task<FlagAnalysis?> FromTranscriptAsync(
        VideoRef video,
        FlagSpan stretch,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await SavedAsync(video, cancellationToken).ConfigureAwait(false) is { } saved
                ? FromSaved(saved, stretch)
                : null;
        }
        catch (InvalidOperationException)
        {
            // No Bad Words List to read it with.
            return null;
        }
    }

    private static FlagAnalysis FromSaved(HitSnapshot saved, FlagSpan stretch) =>
        Build("transcript", null, WireNames.Of(WatchState.Complete), true, saved, stretch);

    private async Task<HitSnapshot?> SavedAsync(VideoRef video, CancellationToken cancellationToken)
    {
        // The store matches digests in any case, and a video's key is case-sensitive.
        var saved = await _transcripts
            .FindAsync(video.Key, cancellationToken)
            .ConfigureAwait(false);
        if (saved is null || !string.Equals(saved.FileHash, video.Key, StringComparison.Ordinal))
        {
            return null;
        }

        return WatchProgress
            .FromTranscript(
                new TranscriptionResult(saved.Segments, saved.Words),
                _badWords.GetCurrent(),
                _sessions.CutPadding
            )
            .Snapshot;
    }

    private static FlagAnalysis Build(
        string source,
        string? session,
        string state,
        bool fromCache,
        HitSnapshot heard,
        FlagSpan stretch
    ) =>
        Trim(
            new FlagAnalysis(
                source,
                session,
                session is null ? null : heard.Revision,
                state,
                fromCache,
                // A saved Transcript knows no length, so its Coverage stops at its last
                // word; complete means the whole video (WatchProgress.FromTranscript).
                heard.IsComplete
                    ? [stretch]
                    : [.. heard.Coverage.Intervals.Select(i => new FlagSpan(i.From, i.To))],
                [.. heard.Hits.Select(hit => new FlagCut(hit.Start, hit.End, hit.Phrase))],
                heard.Transcript.Words,
                heard.Transcript.Segments
            ),
            stretch
        );

    /// <summary>Only what falls in <paramref name="stretch"/>. Hits and words across its edge stay whole.</summary>
    private static FlagAnalysis Trim(FlagAnalysis analysis, FlagSpan stretch) =>
        analysis with
        {
            Coverage =
            [
                .. analysis
                    .Coverage.Where(covered => stretch.Overlaps(covered.From, covered.To))
                    .Select(covered => new FlagSpan(
                        Math.Max(covered.From, stretch.From),
                        Math.Min(covered.To, stretch.To)
                    )),
            ],
            Hits = [.. analysis.Hits.Where(hit => stretch.Overlaps(hit.Start, hit.End))],
            Words = [.. analysis.Words.Where(word => stretch.Overlaps(word.Start, word.End))],
            Segments =
            [
                .. analysis.Segments.Where(segment => stretch.Overlaps(segment.Start, segment.End)),
            ],
        };
}

/// <summary>What has been heard of a whole video by now.</summary>
/// <param name="Failure">Why nothing more will be heard, fit to show; null unless the session failed.</param>
/// <param name="Title">The video's title, when the session knows it.</param>
/// <param name="Heard">Null until the session has planned its windows.</param>
/// <param name="Analyse">What a record of a stretch of it is to keep.</param>
public sealed record FlagHearing(
    string? Failure,
    string? Title,
    HitSnapshot? Heard,
    Func<FlagSpan, FlagAnalysis?> Analyse
)
{
    public bool IsComplete => Heard is { IsComplete: true };

    public IReadOnlyList<FlagCut> Cuts =>
        [
            .. (Heard?.Hits ?? [])
                .OrderBy(hit => hit.Start)
                .Select(hit => new FlagCut(hit.Start, hit.End, hit.Phrase)),
        ];

    /// <summary>
    /// Where the Coverage that begins at 0 ends; infinity once everything is heard, as a
    /// saved Transcript's Coverage stops at its last word.
    /// </summary>
    public double HeardTo =>
        IsComplete
            ? double.PositiveInfinity
            : Heard
                ?.Coverage.Intervals.Where(covered => covered.From <= 0.0)
                .Select(covered => covered.To)
                .FirstOrDefault()
                ?? 0.0;
}
