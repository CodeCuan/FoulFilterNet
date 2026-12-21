using System.Globalization;
using FoulFilterNet.Domain;
using FoulFilterNet.Transcription;

namespace FoulFilterNet.Pipeline;

/// <summary>
/// The words and numbers a long job's transcribing stage reports after every
/// window (L02), so a seven-hour file does not sit at 5% for hours looking hung.
/// </summary>
public static class TranscriptionProgress
{
    /// <summary>
    /// Where <paramref name="done"/> of <paramref name="count"/> windows puts a
    /// pass inside its band, rounded down so 100% of a band is only ever
    /// reported once every window is in.
    /// </summary>
    public static int Percent(int from, int to, int done, int count) =>
        count <= 0 ? to : from + ((to - from) * Math.Clamp(done, 0, count) / count);

    /// <summary>
    /// The time left as a person would say it, to the nearest minute: less
    /// than a minute, minutes, or hours and minutes.
    /// </summary>
    public static string TimeLeft(TimeSpan left)
    {
        var minutes = (long)Math.Round(left.TotalMinutes, MidpointRounding.AwayFromZero);
        if (left < TimeSpan.FromMinutes(1))
        {
            return "less than a minute left";
        }

        return minutes < 60
            ? string.Create(CultureInfo.InvariantCulture, $"about {minutes} min left")
            : string.Create(
                CultureInfo.InvariantCulture,
                $"about {minutes / 60} h {minutes % 60} min left"
            );
    }
}

/// <summary>
/// The journal the pipeline hands a transcription pass: saves each window as
/// it is heard, resumes the ones an earlier run saved, and reports progress
/// after every window within the pass's band of the stage table.
/// </summary>
/// <param name="store">Where windows are saved.</param>
/// <param name="digest">The file's content hash.</param>
/// <param name="from">The band's first percentage.</param>
/// <param name="to">The band's last percentage.</param>
/// <param name="label">What the pass is called in its details: blank, or "Rescan".</param>
/// <param name="passesAfter">
/// How many passes of about this many windows follow it, so the estimate is
/// for the transcript and not just this pass: 1 for the first pass of a Rescan.
/// </param>
/// <param name="report">Reports one checkpoint, having observed cancellation.</param>
/// <param name="clock">Times the windows the estimate comes from.</param>
internal sealed class PipelineJournal(
    WindowStore store,
    string digest,
    int from,
    int to,
    string label,
    int passesAfter,
    Action<int, string> report,
    TimeProvider clock
) : IWindowJournal
{
    private SavedWindows? _saved;
    private int _count;
    private int _done;
    private int _heard;
    private long _started;

    public async Task<IReadOnlyDictionary<int, TranscriptionResult>> BeginAsync(
        WindowPass pass,
        CancellationToken cancellationToken = default
    )
    {
        _saved = store.For(digest, pass);
        var resumed = _saved is null
            ? new Dictionary<int, TranscriptionResult>()
            : await _saved.LoadAsync(cancellationToken).ConfigureAwait(false);

        _count = pass.Windows.Count;
        _done = resumed.Count;
        _started = clock.GetTimestamp();

        report(
            TranscriptionProgress.Percent(from, to, _done, _count),
            _done > 0
                ? string.Create(
                    CultureInfo.InvariantCulture,
                    $"{Prefixed("Resuming", "resuming")}: {_done} of {_count} windows already heard"
                )
                : string.Create(
                    CultureInfo.InvariantCulture,
                    $"{Prefixed("Hearing", "hearing")} {_count} windows"
                )
        );

        return resumed;
    }

    public async Task RecordAsync(
        int index,
        TranscriptionResult heard,
        CancellationToken cancellationToken = default
    )
    {
        // Saved before the checkpoint, so a cancel observed there keeps it.
        if (_saved is not null)
        {
            await _saved.SaveAsync(index, heard, cancellationToken).ConfigureAwait(false);
        }

        _done++;
        _heard++;

        var detail = string.Create(
            CultureInfo.InvariantCulture,
            $"{Prefixed("Window", "window")} {_done} of {_count} heard"
        );
        var remaining = (_count - _done) + (passesAfter * _count);
        if (remaining > 0)
        {
            var perWindow = clock.GetElapsedTime(_started) / _heard;
            detail += ", " + TranscriptionProgress.TimeLeft(perWindow * remaining);
        }

        report(TranscriptionProgress.Percent(from, to, _done, _count), detail);
    }

    private string Prefixed(string alone, string afterLabel) =>
        label.Length == 0 ? alone : $"{label} {afterLabel}";
}
