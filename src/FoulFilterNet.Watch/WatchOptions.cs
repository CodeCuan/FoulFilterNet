using FoulFilterNet.Pipeline;

namespace FoulFilterNet.Watch;

/// <summary>
/// How long Watch Sessions live and where they work. Bound from the <c>Watch</c>
/// section of configuration by <see cref="WatchServiceCollectionExtensions.AddWatch(Microsoft.Extensions.DependencyInjection.IServiceCollection, Microsoft.Extensions.Configuration.IConfiguration)"/>;
/// the host is expected to point the four paths at its own storage (W10:
/// <c>StorageOptions</c>), and the defaults are the ones it would pick.
/// </summary>
public sealed class WatchOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "Watch";

    /// <summary>
    /// A session with no heartbeat for this long is cancelled and dropped. The
    /// extension beats about once a second while a watch page is open, so two
    /// minutes of silence means the tab is gone; the Transcript, if it got that
    /// far, is not saved (V1 saves only complete ones).
    /// </summary>
    public TimeSpan IdleTimeout { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// A complete session is kept in memory this long after its last heartbeat
    /// (or its completion, if later), so a viewer who comes back is served the
    /// same snapshot and revision. After that the Transcript cache answers.
    /// </summary>
    public TimeSpan CompletedRetention { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>
    /// A Failed or Unsupported session is kept this long after it ended - not
    /// extended by heartbeats - so the extension can read the reason. The first
    /// heartbeat after that starts a new session, which is the retry: long
    /// enough that a tab polling once a second does not hammer yt-dlp, short
    /// enough that a fixed problem (Deno installed, network back) is picked up
    /// without a restart.
    /// </summary>
    public TimeSpan FailedRetention { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// How long the heartbeat that starts a session may wait for its
    /// Transcript cache lookup before answering (W17). A cached video is then
    /// answered complete in the very first reply instead of queued, so the
    /// extension does not hold it for a second poll; a miss is answered as
    /// soon as it is known to be one. Later heartbeats never wait. Zero
    /// answers at once, as before.
    /// </summary>
    public TimeSpan FirstAnswerWait { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>How often the sweeper looks for sessions to drop.</summary>
    public TimeSpan SweepInterval { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Where each session gets its own working directory for the analysis WAV
    /// (and for the download too when sessions keep no audio, W23). Deleted
    /// when the session ends, whatever the outcome.
    /// </summary>
    public string ScratchDirectory { get; set; } =
        Path.Combine(DataLocations.DataDirectory(null), "scratch", "watch");

    /// <summary>
    /// Where each unfinished video's download is kept between sessions (W23),
    /// so a session dropped after <see cref="IdleTimeout"/>, or lost to a
    /// restart, resumes without running yt-dlp again. Not under
    /// <see cref="ScratchDirectory"/>: the Web host empties scratch at startup,
    /// which is exactly when a download is wanted. A video's entry is deleted
    /// once its Transcript is saved, or after <see cref="AudioRetention"/>
    /// unused.
    /// </summary>
    public string AudioCacheDirectory { get; set; } =
        Path.Combine(DataLocations.DataDirectory(null), "watch-audio");

    /// <summary>
    /// A kept download no session has used for this long is deleted, and the
    /// windows W22 saved for the video with it, so a video abandoned part way
    /// leaves nothing behind. "A few weeks" was the ask; three is the default.
    /// </summary>
    public TimeSpan AudioRetention { get; set; } = TimeSpan.FromDays(21);

    /// <summary>
    /// How often the sweeper looks on disk for downloads past
    /// <see cref="AudioRetention"/>: once at startup, then this often. Daily,
    /// not every <see cref="SweepInterval"/>: nothing goes stale faster than
    /// the retention, and listing the folder every 15 s would be waste.
    /// </summary>
    public TimeSpan AudioSweepInterval { get; set; } = TimeSpan.FromDays(1);

    /// <summary>The Transcript cache, shared with Jobs; a complete session saves under the video's key.</summary>
    public string TranscriptDirectory { get; set; } = DataLocations.TranscriptDirectory(null, null);

    /// <summary>The Bad Words List file, shared with Jobs.</summary>
    public string BadWordsPath { get; set; } = DataLocations.BadWordsPath(null, null);

    /// <summary>Throws when a value could not work.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A time span is zero or negative.</exception>
    /// <exception cref="ArgumentException">A path is blank.</exception>
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(IdleTimeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(CompletedRetention, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(FailedRetention, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(SweepInterval, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(FirstAnswerWait, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(AudioRetention, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(AudioSweepInterval, TimeSpan.Zero);
        ArgumentException.ThrowIfNullOrWhiteSpace(ScratchDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(TranscriptDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(BadWordsPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(AudioCacheDirectory);
    }
}
