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

    private async Task<FlagAnalysis?> FromTranscriptAsync(
        VideoRef video,
        FlagSpan stretch,
        CancellationToken cancellationToken
    )
    {
        // The store matches digests in any case, and a video's key is case-sensitive.
        var saved = await _transcripts
            .FindAsync(video.Key, cancellationToken)
            .ConfigureAwait(false);
        if (saved is null || !string.Equals(saved.FileHash, video.Key, StringComparison.Ordinal))
        {
            return null;
        }

        BadWordsList list;
        try
        {
            list = _badWords.GetCurrent();
        }
        catch (InvalidOperationException)
        {
            return null;
        }

        var progress = WatchProgress.FromTranscript(
            new TranscriptionResult(saved.Segments, saved.Words),
            list,
            _sessions.CutPadding
        );
        return Build(
            "transcript",
            null,
            WireNames.Of(WatchState.Complete),
            true,
            progress.Snapshot,
            stretch
        );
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
