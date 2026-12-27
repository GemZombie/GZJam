using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace GZCrate.App;

/// <summary>
/// A recording (#523), as a WAV file beside GZJam's library until its songs are saved: 16-bit
/// stereo, counted in frames of 1/75 of a second, as a CD is. It's kept if GZCrate closes, or
/// crashes, before that. How loud each frame is stays in memory, to draw it and to find its songs.
/// </summary>
internal sealed class RecordedSound : IDisposable
{
    public const int FramesPerSecond = CdTrack.FramesPerSecond;

    /// <summary>The quietest there is: 16-bit silence.</summary>
    public const float Silence = -90;

    private const int Header = 44, Second = FramesPerSecond;

    private readonly Lock _lock = new();
    private readonly FileStream _file, _claim;
    private readonly List<float> _peaks = [], _levels = [], _seconds = [];   // of each frame: its loudest sample (0 to 1), its level in dB; and the loudest of each second
    private readonly short[] _frame;
    private int _filled;
    private bool _delete;

    private RecordedSound(FileStream file, FileStream claim, int rate)
    {
        (_file, _claim) = (file, claim);
        Rate = rate;
        _frame = new short[rate / FramesPerSecond * 2];
    }

    public static string DefaultFile => System.IO.Path.Combine(GZJam.Library.GZJamPaths.DataDirectory, "gzcrate-recording.wav");

    public string Path => _file.Name;

    public int Rate { get; }

    public int BytesPerFrame => _frame.Length * sizeof(short);

    /// <summary>The most a WAV file holds (4 GB): about six hours.</summary>
    public int MostFrames => (int)((uint.MaxValue - 1000L) / BytesPerFrame);

    /// <summary>How long it is.</summary>
    public int Frames { get { lock (_lock) return _peaks.Count; } }

    public TimeSpan Length => TimeSpan.FromSeconds((double)Frames / FramesPerSecond);

    /// <summary>Where it was stopped and gone on with: the record was turned over, so songs never run across.</summary>
    public List<int> Joins { get; } = [];

    /// <summary>Its songs are saved: it isn't needed after this.</summary>
    public bool IsSaved { get; set; }

    /// <summary>What it was recorded from, as the songs' comment says it; null for one found again.</summary>
    public string? From { get; set; }

    /// <summary>When it was started.</summary>
    public DateTime Made { get; private init; } = DateTime.Now;

    /// <summary>Starts a new one, over any that was there. Throws <see cref="IOException"/> when it can't be written, or another GZCrate has it.</summary>
    public static RecordedSound Create(string path, int rate)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!);
        var claim = Claim(path);
        try
        {
            var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 1 << 16);
            file.SetLength(0);
            var sound = new RecordedSound(file, claim, rate);
            sound.WriteHeader();
            return sound;
        }
        catch
        {
            claim.Dispose();
            throw;
        }
    }

    /// <summary>
    /// A file beside it that only one GZCrate can have open, so two never record over each other.
    /// (On Linux and macOS, opening the recording itself wouldn't keep another one out.)
    /// </summary>
    private static FileStream Claim(string path) =>
        new(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);

    /// <summary>The one left from last time; null if there's none, or it's in use, or nothing's in it.</summary>
    public static RecordedSound? Open(string path)
    {
        FileStream? file = null, claim = null;
        RecordedSound? found = null;
        try
        {
            if (!File.Exists(path))
                return null;
            claim = Claim(path);
            file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read, 1 << 16);
            var header = new byte[Header];
            if (file.ReadAtLeast(header, Header, throwOnEndOfStream: false) < Header || !header.AsSpan(0, 4).SequenceEqual("RIFF"u8)
                || BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(24)) is not ((44100 or 48000) and var rate))
                return null;
            var sound = new RecordedSound(file, claim, rate) { Made = File.GetLastWriteTime(path) };
            var buffer = new byte[sound.BytesPerFrame * 64];
            int read;
            while ((read = file.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false)) > 0)
            {
                for (int at = 0; at + sound.BytesPerFrame <= read; at += sound.BytesPerFrame)
                    sound.Measure(MemoryMarshal.Cast<byte, short>(buffer.AsSpan(at, sound.BytesPerFrame)));
            }
            sound.Finish();   // cut off as the computer went down, the header doesn't know its length
            return sound.Frames > 0 ? found = sound : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            if (found is null)
            {
                file?.Dispose();
                claim?.Dispose();
            }
        }
    }

    /// <summary>Whether one was left from last time, and how long it is, without reading it.</summary>
    public static TimeSpan? Left(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var header = new byte[Header];
            if (file.ReadAtLeast(header, Header, throwOnEndOfStream: false) < Header)
                return null;
            int rate = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(24));
            return rate is not (44100 or 48000) || file.Length < Header + rate ? null : TimeSpan.FromSeconds((file.Length - Header) / 4.0 / rate);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Adds sound at its end. Throws <see cref="IOException"/> when the drive is full.</summary>
    public void Append(ReadOnlySpan<short> stereo)
    {
        while (stereo.Length > 0)
        {
            int take = Math.Min(stereo.Length, _frame.Length - _filled);
            stereo[..take].CopyTo(_frame.AsSpan(_filled));
            stereo = stereo[take..];
            _filled += take;
            if (_filled < _frame.Length)
                return;
            _filled = 0;
            _file.Write(MemoryMarshal.AsBytes(_frame.AsSpan()));
            Measure(_frame);
        }
    }

    private void Measure(ReadOnlySpan<short> frame)
    {
        int loudest = 0;
        double sum = 0;
        foreach (short s in frame)
        {
            loudest = Math.Max(loudest, Math.Abs((int)s));
            sum += (double)s * s;
        }
        float peak = loudest / 32768f;
        float level = Math.Max(Silence, (float)(10 * Math.Log10(sum / frame.Length / (32768.0 * 32768) + 1e-20)));
        lock (_lock)
        {
            if (_peaks.Count % Second == 0)
                _seconds.Add(0);
            _seconds[^1] = Math.Max(_seconds[^1], peak);
            _peaks.Add(peak);
            _levels.Add(level);
        }
    }

    /// <summary>Stopped: a whole file from here on, to play and read, until it's gone on with.</summary>
    public void Finish()
    {
        _filled = 0;
        long end = Header + (long)Frames * BytesPerFrame;
        _file.Flush();
        if (_file.Length != end)
            _file.SetLength(end);
        WriteHeader();
        _file.Position = end;
    }

    private void WriteHeader()
    {
        var header = new byte[Header];
        uint bytes = (uint)((long)Frames * BytesPerFrame);
        "RIFF"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), bytes + Header - 8);
        "WAVEfmt "u8.CopyTo(header.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(header.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(header.AsSpan(22), 2);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(24), Rate);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(28), Rate * 4);
        BinaryPrimitives.WriteInt16LittleEndian(header.AsSpan(32), 4);
        BinaryPrimitives.WriteInt16LittleEndian(header.AsSpan(34), 16);
        "data"u8.CopyTo(header.AsSpan(36));
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(40), bytes);
        _file.Position = 0;
        _file.Write(header);
        _file.Flush();
    }

    /// <summary>The level of every frame, in dB.</summary>
    public float[] Levels()
    {
        lock (_lock)
            return [.. _levels];
    }

    /// <summary>The loudest sample in each of <paramref name="into"/>'s parts of the sound from one frame to another, to draw it.</summary>
    public void Peaks(double from, double to, Span<float> into)
    {
        lock (_lock)
        {
            double each = (to - from) / into.Length;
            var (sound, scale) = each > 2 * Second ? (_seconds, Second) : (_peaks, 1);   // hours of it: by the second
            for (int i = 0; i < into.Length; i++)
            {
                int first = (int)Math.Floor((from + i * each) / scale), last = Math.Max(first + 1, (int)Math.Floor((from + (i + 1) * each) / scale));
                float peak = 0;
                for (int at = Math.Max(0, first); at < Math.Min(last, sound.Count); at++)
                    peak = Math.Max(peak, sound[at]);
                into[i] = peak;
            }
        }
    }

    /// <summary>The loudest sample in all of it.</summary>
    public float Peak { get { lock (_lock) return _seconds.Count == 0 ? 0 : _seconds.Max(); } }

    /// <summary>Its sound from a frame on, <paramref name="frames"/> of it, as a song is saved, with the fades it has.</summary>
    public ICdTrackReader Read(int start, int frames, int fadeIn = 0, int fadeOut = 0) => new Reader(this, start, Math.Min(frames, Frames - start), fadeIn, fadeOut);

    /// <summary>The first <paramref name="most"/> frames of a song, or its last, just as they're saved: to hear them.</summary>
    public short[] Part(CdTrack song, bool last, int most)
    {
        int skip = last ? Math.Max(0, song.Frames - most) : 0;
        using var reader = new Reader(this, song.Start, Math.Min(song.Frames, Frames - song.Start), song.FadeIn, song.FadeOut, skip);
        var sound = new byte[Math.Max(0, Math.Min(song.Frames - skip, most)) * BytesPerFrame];
        int read = reader.Read(sound, CancellationToken.None);
        return MemoryMarshal.Cast<byte, short>(sound.AsSpan(0, read)).ToArray();
    }

    /// <summary>It goes when it's closed: its songs are saved, or the DJ doesn't want it.</summary>
    public void Delete() => _delete = true;

    public void Dispose()
    {
        string path = Path;
        _file.Dispose();
        try
        {
            if (_delete || IsSaved)
                File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The next recording goes over it.
        }
        finally
        {
            _claim.Dispose();
        }
    }

    /// <summary>
    /// A song's sound. Its first and last frame always fade, so one cut in the hiss between songs, or in
    /// the middle of the music, doesn't start or end with a click; longer where the DJ says so.
    /// </summary>
    private sealed class Reader : ICdTrackReader
    {
        private readonly FileStream _from;
        private readonly int _bytes, _frames, _fadeIn, _fadeOut;
        private int _read;

        public Reader(RecordedSound sound, int start, int frames, int fadeIn, int fadeOut, int skip = 0)
        {
            (_bytes, _frames, _read) = (sound.BytesPerFrame, frames, skip);
            (_fadeIn, _fadeOut) = (Math.Max(1, fadeIn), Math.Max(1, fadeOut));
            _from = new FileStream(sound.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16) { Position = Header + (long)(start + skip) * _bytes };
        }

        public int Unreadable => 0;
        public int Doubtful => 0;

        public int Read(byte[] buffer, CancellationToken stop)
        {
            stop.ThrowIfCancellationRequested();
            int frames = Math.Min(_frames - _read, buffer.Length / _bytes);
            _from.ReadExactly(buffer, 0, frames * _bytes);
            for (int i = 0; i < frames; i++, _read++)
            {
                if (_read < _fadeIn || _read >= _frames - _fadeOut)
                    Fade(MemoryMarshal.Cast<byte, short>(buffer.AsSpan(i * _bytes, _bytes)), _read);
            }
            return frames * _bytes;
        }

        private void Fade(Span<short> frame, int at)
        {
            double samples = frame.Length / 2;
            for (int i = 0; i < frame.Length; i++)
                frame[i] = (short)Math.Round(frame[i] * SongFade.At(at + (i / 2 + 0.5) / samples, _frames, _fadeIn, _fadeOut));
        }

        public void Dispose() => _from.Dispose();
    }
}

/// <summary>A recording in the place of a CD in its drive, so its songs are named, tagged and saved the same way.</summary>
internal sealed class RecordingDrive(RecordedSound sound) : ICdDrive
{
    public RecordedSound Sound { get; } = sound;

    /// <summary>Its songs as they're split now.</summary>
    public CdContents Contents { get; set; } = new([]) { Rate = sound.Rate };

    public string Name => "Recording";
    public CdContents? Read() => Contents;
    public ICdTrackReader Open(CdTrack track) => Sound.Read(track.Start, track.Frames, track.FadeIn, track.FadeOut);
    public void Release() { }
    public void Eject() { }
}
