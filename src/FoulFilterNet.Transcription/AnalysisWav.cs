using Microsoft.Win32.SafeHandles;
using Whisper.net.Wave;

namespace FoulFilterNet.Transcription;

/// <summary>
/// A 16-bit PCM analysis WAV opened once, planned into
/// <see cref="TranscriptionWindows"/>, and read one window at a time as mono
/// samples - the I/O half of transcribing a window, with no model involved.
/// </summary>
/// <remarks>
/// <para>
/// This is what <see cref="WhisperNetEngine"/> did inline before a Watch
/// Session needed windows in its own order, moved out unchanged: the header is
/// parsed by Whisper.net's own <see cref="WaveParser"/> (so a <c>LIST</c>
/// chunk from FFmpeg is skipped the same way), the duration is the header's
/// frame count over the sample rate, a window's frames are its start and end
/// rounded to the nearest frame, and channels are averaged into samples in
/// [-1, 1) the way Whisper.net's parser does. A file cut short reads what is
/// there rather than failing.
/// </para>
/// <para>
/// Reads go through a positionless file handle, so windows can be read
/// concurrently and in any order without sharing a stream position. The file
/// stays open (shared for reading) until this is disposed, which a caller
/// that deletes the WAV afterwards has to do first on Windows.
/// </para>
/// <para>
/// <b>A file still being written</b> (<see cref="OpenGrowingAsync"/>, L01).
/// FFmpeg writes the header first with placeholder sizes (<c>0xFFFFFFFF</c>),
/// appends samples front to back, and fills the sizes in only when it closes
/// the file; the samples themselves are never rewritten. So what is on disk is
/// judged by the file's length past the data chunk's start, never by the
/// header, and is measured afresh on every read. Such a file is planned for
/// the length the caller expects, and a window is read only once every one of
/// its frames is on disk - then it is byte for byte what the finished file
/// holds there. It is opened sharing write access, because FFmpeg still has
/// it open for writing; Windows refuses a reader that does not.
/// </para>
/// </remarks>
public sealed class AnalysisWav : IDisposable
{
    private readonly SafeFileHandle _file;
    private readonly long _dataPosition;
    private readonly int _channels;
    private readonly long _frameCount;
    private readonly int _sampleRate;
    private readonly bool _growing;

    /// <summary>
    /// How far into a growing file the header is looked for. FFmpeg's is 78
    /// bytes; anything that has not reached its data chunk by here is not an
    /// analysis WAV.
    /// </summary>
    private const int MaxHeaderBytes = 64 * 1024;

    private AnalysisWav(
        string path,
        SafeFileHandle file,
        long dataPosition,
        int channels,
        int sampleRate,
        long frameCount,
        double? plannedSeconds = null
    )
    {
        Path = path;
        _file = file;
        _dataPosition = dataPosition;
        _channels = channels;
        _sampleRate = sampleRate;
        _frameCount = frameCount;
        _growing = plannedSeconds is not null;
        DurationSeconds = plannedSeconds ?? (double)frameCount / sampleRate;
        Windows = TranscriptionWindows.Plan(DurationSeconds);
    }

    /// <summary>The file this reads.</summary>
    public string Path { get; }

    /// <summary>
    /// The audio's length, from the header's frame count - or, for a file
    /// still being written, the length it was planned for.
    /// </summary>
    public double DurationSeconds { get; }

    /// <summary>
    /// Seconds of whole frames on disk now: for a finished file all of
    /// <see cref="DurationSeconds"/>, for a growing one measured from the
    /// file's length each time it is asked.
    /// </summary>
    public double WrittenSeconds =>
        _growing ? (double)WrittenFrames() / _sampleRate : DurationSeconds;

    /// <summary>
    /// <see cref="TranscriptionWindows.Plan"/> of <see cref="DurationSeconds"/>:
    /// the same windows the batch path has always used.
    /// </summary>
    public IReadOnlyList<TranscriptionWindow> Windows { get; }

    /// <summary>Open and parse the header. The file is only read, never written.</summary>
    /// <exception cref="NotSupportedException">The WAV is not 16-bit PCM.</exception>
    public static async Task<AnalysisWav> OpenAsync(
        string path,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();

        // The parser wants a stream; it reads the header and is closed. The
        // audio is then read through a handle of its own, which has no
        // position to share between concurrent reads.
        WaveParser wave;
        await using (var header = File.OpenRead(path))
        {
            wave = new WaveParser(header);
            await wave.InitializeAsync(cancellationToken).ConfigureAwait(false);
        }

        if (wave.BitsPerSample != 16)
        {
            throw new NotSupportedException(
                $"Expected 16-bit PCM in '{path}', found {wave.BitsPerSample}-bit."
            );
        }

        var file = File.OpenHandle(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            FileOptions.Asynchronous | FileOptions.RandomAccess
        );

        return new AnalysisWav(
            path,
            file,
            (long)wave.DataChunkPosition,
            wave.Channels,
            (int)wave.SampleRate,
            (long)wave.DataChunkSize / (wave.Channels * sizeof(short))
        );
    }

    /// <summary>
    /// Open a WAV that is still being written, planned for
    /// <paramref name="plannedSeconds"/>; null while there is no file yet, or
    /// its header is not all on disk - ask again shortly.
    /// </summary>
    /// <exception cref="InvalidDataException">The file is not a WAV.</exception>
    /// <exception cref="NotSupportedException">The WAV is not 16-bit PCM.</exception>
    public static async Task<AnalysisWav?> OpenGrowingAsync(
        string path,
        double plannedSeconds,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!double.IsFinite(plannedSeconds) || plannedSeconds < 0.0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(plannedSeconds),
                plannedSeconds,
                "Must be a finite, non-negative number of seconds."
            );
        }

        cancellationToken.ThrowIfCancellationRequested();

        SafeFileHandle file;
        try
        {
            file = File.OpenHandle(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                FileOptions.Asynchronous | FileOptions.RandomAccess
            );
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }

        try
        {
            var header = new byte[(int)Math.Min(RandomAccess.GetLength(file), MaxHeaderBytes)];
            var read = 0;
            while (read < header.Length)
            {
                var got = await RandomAccess
                    .ReadAsync(file, header.AsMemory(read), read, cancellationToken)
                    .ConfigureAwait(false);
                if (got == 0)
                {
                    break;
                }

                read += got;
            }

            if (!HeaderIsWhole(header.AsSpan(0, read), read == MaxHeaderBytes))
            {
                file.Dispose();
                return null;
            }

            // Whisper.net's parser reads the header exactly as it does for a
            // finished file; the placeholder sizes it reads are not used.
            WaveParser wave;
            using (var stream = new MemoryStream(header, 0, read, writable: false))
            {
                wave = new WaveParser(stream);
                await wave.InitializeAsync(cancellationToken).ConfigureAwait(false);
            }

            if (wave.BitsPerSample != 16)
            {
                throw new NotSupportedException(
                    $"Expected 16-bit PCM in '{path}', found {wave.BitsPerSample}-bit."
                );
            }

            return new AnalysisWav(
                path,
                file,
                (long)wave.DataChunkPosition,
                wave.Channels,
                (int)wave.SampleRate,
                frameCount: 0,
                plannedSeconds
            );
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Whether <paramref name="header"/> runs from <c>RIFF</c> to the start of
    /// the data chunk: every chunk before it whole, and the data chunk's own
    /// id and size. <paramref name="isAll"/> says no more of the file will be
    /// looked at, so a header still incomplete is not a WAV.
    /// </summary>
    private static bool HeaderIsWhole(ReadOnlySpan<byte> header, bool isAll)
    {
        if (header.Length < 12)
        {
            return false;
        }

        if (!header[..4].SequenceEqual("RIFF"u8) || !header[8..12].SequenceEqual("WAVE"u8))
        {
            throw new InvalidDataException("Not a RIFF WAVE file.");
        }

        long position = 12;
        while (position + 8 <= header.Length)
        {
            var chunk = header.Slice((int)position, 8);
            if (chunk[..4].SequenceEqual("data"u8))
            {
                return true;
            }

            var size = BitConverter.ToUInt32(chunk[4..]);
            position += 8 + size + (size & 1);
        }

        return isAll
            ? throw new InvalidDataException(
                $"No data chunk in the first {MaxHeaderBytes} bytes of the file."
            )
            : false;
    }

    /// <summary>
    /// Window <paramref name="index"/> of <see cref="Windows"/> as mono samples.
    /// Safe to call concurrently.
    /// </summary>
    public async Task<float[]> ReadWindowAsync(
        int index,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Windows.Count);
        ObjectDisposedException.ThrowIf(_file.IsClosed, this);
        cancellationToken.ThrowIfCancellationRequested();

        var window = Windows[index];
        var frameBytes = _channels * sizeof(short);
        var firstFrame = (long)Math.Round(window.Start * _sampleRate);
        var endFrame = (long)Math.Round(window.End * _sampleRate);
        if (_growing)
        {
            // Never a part of a window: the rest of it would be the next
            // read's, and a partial window is not what the finished file says.
            var written = WrittenFrames();
            if (written < endFrame)
            {
                throw new InvalidOperationException(
                    $"Window {index} ends at frame {endFrame}, but only {written} are written yet."
                );
            }
        }
        else
        {
            endFrame = Math.Min(_frameCount, endFrame);
        }

        var frames = (int)(endFrame - firstFrame);

        var bytes = new byte[frames * frameBytes];
        var position = _dataPosition + firstFrame * frameBytes;
        var read = 0;
        while (read < bytes.Length)
        {
            var got = await RandomAccess
                .ReadAsync(_file, bytes.AsMemory(read), position + read, cancellationToken)
                .ConfigureAwait(false);
            if (got == 0)
            {
                break;
            }

            read += got;
        }

        var samples = new float[read / frameBytes];
        for (var frame = 0; frame < samples.Length; frame++)
        {
            var sum = 0;
            for (var channel = 0; channel < _channels; channel++)
            {
                sum += BitConverter.ToInt16(bytes, (frame * _channels + channel) * sizeof(short));
            }

            samples[frame] = sum / (_channels * 32768f);
        }

        return samples;
    }

    /// <summary>Whole frames past the data chunk's start, by the file's length now.</summary>
    private long WrittenFrames() =>
        Math.Max(0L, (RandomAccess.GetLength(_file) - _dataPosition) / (_channels * sizeof(short)));

    /// <summary>Close the file. Idempotent.</summary>
    public void Dispose() => _file.Dispose();
}
