using FoulFilterNet.Sources;
using FoulFilterNet.Watch;
using Microsoft.Extensions.Options;

namespace FoulFilterNet.Web.Flags;

/// <summary>
/// The whole audio of recently flagged videos, in <c>scratch/flags/</c>. Watch outruns
/// the viewer and deletes its download when it is done, so most flags need a fetch;
/// keeping it for <see cref="Retention"/> after the video's last flag makes that one
/// fetch per viewing rather than one per flag.
/// </summary>
/// <remarks>
/// Used by <see cref="FlagCapture"/> alone, one capture at a time, so it takes no lock.
/// Nothing here outlives the process: startup empties scratch.
/// </remarks>
public sealed class FlagAudio
{
    /// <summary>How long a video's audio is kept after its last flag.</summary>
    public static readonly TimeSpan Retention = TimeSpan.FromHours(1);

    private readonly Dictionary<string, Kept> _kept = new(StringComparer.Ordinal);
    private readonly WatchSessionManager _sessions;
    private readonly IWebAudioSource _source;
    private readonly TimeProvider _time;

    public FlagAudio(
        WatchSessionManager sessions,
        IWebAudioSource source,
        IOptions<StorageOptions> storage,
        TimeProvider time
    )
    {
        ArgumentNullException.ThrowIfNull(storage);
        _sessions = sessions;
        _source = source;
        _time = time;
        DirectoryPath = Path.Combine(storage.Value.ScratchDirectory, "flags");
    }

    /// <summary>Where the audio is kept, and clips are cut before they are moved in.</summary>
    public string DirectoryPath { get; }

    /// <summary>How long until the next video's audio is due to go; null when none is kept.</summary>
    public TimeSpan? NextExpiry
    {
        get
        {
            if (_kept.Count == 0)
            {
                return null;
            }

            var left = _kept.Values.Min(kept => kept.LastUsed) + Retention - _time.GetUtcNow();
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }
    }

    /// <summary>The audio: kept from an earlier flag, or copied from Watch's, or fetched.</summary>
    /// <exception cref="WebAudioException">It could not be fetched.</exception>
    public async Task<WebAudio> GetAsync(VideoRef video, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(video);

        if (_kept.TryGetValue(video.Key, out var kept) && File.Exists(kept.Audio.AudioPath))
        {
            _kept[video.Key] = kept with { LastUsed = _time.GetUtcNow() };
            return kept.Audio;
        }

        // Hashed, because keys are case-sensitive and folder names are not.
        var directory = Path.Combine(DirectoryPath, WatchSession.SavedWindowsDigest(video));
        TryDelete(directory);

        // Copying can take a second for a film, and it is blocking work.
        var audio =
            await Task.Run(() => _sessions.TryCopyAudioTo(video, directory), cancellationToken)
                .ConfigureAwait(false)
            ?? await _source
                .FetchAudioAsync(video, directory, cancellationToken)
                .ConfigureAwait(false);
        _kept[video.Key] = new Kept(audio, directory, _time.GetUtcNow());
        return audio;
    }

    /// <summary>Drop a video's audio, so that trying again fetches it again.</summary>
    public void Forget(VideoRef video)
    {
        ArgumentNullException.ThrowIfNull(video);
        if (_kept.Remove(video.Key, out var kept))
        {
            TryDelete(kept.Directory);
        }
    }

    /// <summary>Delete the audio of every video not flagged for <see cref="Retention"/>.</summary>
    public void ForgetIdle()
    {
        var cutoff = _time.GetUtcNow() - Retention;
        foreach (var (key, kept) in _kept.Where(entry => entry.Value.LastUsed <= cutoff).ToList())
        {
            _kept.Remove(key);
            TryDelete(kept.Directory);
        }
    }

    private static void TryDelete(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private sealed record Kept(WebAudio Audio, string Directory, DateTimeOffset LastUsed);
}
