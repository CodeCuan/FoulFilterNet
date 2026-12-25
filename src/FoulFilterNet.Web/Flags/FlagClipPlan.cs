using FoulFilterNet.Transcription;

namespace FoulFilterNet.Web.Flags;

/// <summary>Where a flag's clip is cut.</summary>
/// <param name="Start">Seconds into the video.</param>
/// <param name="End">Seconds into the video.</param>
/// <param name="ReachesEnd">
/// The clip holds the video's last window, so it is cut to the end of the audio
/// rather than to <paramref name="End"/>, which is only what the container claims.
/// </param>
public readonly record struct FlagClipPlan(double Start, double End, bool ReachesEnd)
{
    /// <summary>
    /// The window whose share holds <paramref name="position"/>, and the one before it
    /// (the first two at the start of a video). Whole windows, so that a clip
    /// transcribed on its own is cut into the very windows Watch heard:
    /// <see cref="TranscriptionWindows.Plan"/> lays them on a grid from the start of
    /// whatever file it is given.
    /// </summary>
    public static FlagClipPlan For(double durationSeconds, double position)
    {
        var plan = TranscriptionWindows.Plan(durationSeconds);
        var holding = 0;
        while (holding < plan.Count - 1 && position >= plan[holding].KeepTo)
        {
            holding++;
        }

        var last = Math.Min(Math.Max(holding, 1), plan.Count - 1);
        var first = Math.Max(0, last - 1);
        return new FlagClipPlan(plan[first].Start, plan[last].End, last == plan.Count - 1);
    }
}
