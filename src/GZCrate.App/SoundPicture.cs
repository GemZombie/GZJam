namespace GZCrate.App;

/// <summary>
/// How loud each frame (1/75 of a second) of a sound is: what's needed to draw it, and to find
/// where its songs start and end. A recording's (#523), which grows while it's made, or a song's
/// to trim (#526).
/// </summary>
internal sealed class SoundPicture
{
    /// <summary>The quietest there is: 16-bit silence.</summary>
    public const float Silence = -90;

    private const int Second = CdTrack.FramesPerSecond;

    private readonly Lock _lock = new();
    private readonly List<float> _peaks = [], _levels = [], _seconds = [];   // of each frame: its loudest sample (0 to 1), its level in dB; and the loudest of each second

    /// <summary>A song's, all of it. Its last frame may be a part of one.</summary>
    public static SoundPicture Of(Recording song, CancellationToken stop = default)
    {
        var picture = new SoundPicture();
        int frames = FramesOf(song);
        for (int i = 0; i < frames; i++)
        {
            stop.ThrowIfCancellationRequested();
            int from = SampleAt(i, song), to = SampleAt(i + 1, song);
            float peak = 0;
            double sum = 0;
            foreach (var channel in song.Channels)
            {
                foreach (float s in channel.AsSpan(from, to - from))
                {
                    peak = Math.Max(peak, Math.Abs(s));
                    sum += (double)s * s;
                }
            }
            picture.Add(peak, sum / Math.Max(1, (to - from) * song.Channels.Length));
        }
        return picture;
    }

    /// <summary>How many frames a song has.</summary>
    public static int FramesOf(Recording song) => (int)(((long)song.Samples * Second + song.Rate - 1) / song.Rate);

    /// <summary>The first sample of a song's frame; past its last, the song's end.</summary>
    public static int SampleAt(int frame, Recording song) => (int)Math.Min(song.Samples, (long)frame * song.Rate / Second);

    /// <summary>How long it is.</summary>
    public int Frames { get { lock (_lock) return _peaks.Count; } }

    /// <summary>Adds a frame: its loudest sample (0 to 1), and its power (the mean of its samples squared).</summary>
    public void Add(float peak, double power)
    {
        float level = Math.Max(Silence, (float)(10 * Math.Log10(power + 1e-20)));
        lock (_lock)
        {
            if (_peaks.Count % Second == 0)
                _seconds.Add(0);
            _seconds[^1] = Math.Max(_seconds[^1], peak);
            _peaks.Add(peak);
            _levels.Add(level);
        }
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
}
