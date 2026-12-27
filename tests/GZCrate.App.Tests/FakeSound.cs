namespace GZCrate.App.Tests;

/// <summary>Things to record from that give the sound a test hands them, and a player that makes none.</summary>
internal sealed class FakeSources : ISoundSources
{
    public static readonly SoundSource Turntable = new("usb", "Line In (USB Audio CODEC)", false), Computer = new("speakers", "Speakers", true);

    public List<SoundSource> There { get; } = [Computer, Turntable];

    /// <summary>Why a source can't be opened, by its key.</summary>
    public Dictionary<string, string> Broken { get; } = [];

    public int Rate { get; set; } = 48000;

    /// <summary>The source open now; null: none is.</summary>
    public Input? Open { get; private set; }

    public List<string> Opened { get; } = [];

    public IReadOnlyList<SoundSource> Find() => [.. There];

    ISoundInput ISoundSources.Open(SoundSource source, SoundTaken taken)
    {
        if (Broken.TryGetValue(source.Key, out string? why))
            throw new SoundSourceException(why);
        if (Open is not null)
            throw new InvalidOperationException("the one before is still open");
        Opened.Add(source.Key);
        return Open = new Input(this, taken) { Rate = Rate };
    }

    internal sealed class Input(FakeSources sources, SoundTaken taken) : ISoundInput
    {
        public int Rate { get; init; }
        public bool Ended { get; set; }

        /// <summary>Gives sound, in pieces as a sound card does.</summary>
        public void Play(ReadOnlySpan<short> stereo)
        {
            for (int piece = Rate / 20 * 2; stereo.Length > 0; stereo = stereo[Math.Min(piece, stereo.Length)..])
                taken(stereo[..Math.Min(piece, stereo.Length)]);
        }

        public void Dispose() => sources.Open = null;
    }
}

internal sealed class FakePlayer : ISoundPlayer
{
    public bool Playing { get; private set; }
    public TimeSpan Position { get; set; }

    public string? Play(string path, TimeSpan from)
    {
        // As BASS reads it: while GZCrate still has the file open to write.
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        (Playing, Position, Part) = (true, from, null);
        return null;
    }

    /// <summary>The seconds of sound it was last given to play; null when it was a file.</summary>
    public short[]? Part { get; private set; }

    public string? Play(short[] sound, int rate, TimeSpan at)
    {
        (Playing, Position, Part) = (true, at, sound);
        return null;
    }

    public void Stop() => Playing = false;
    public void Dispose() => Stop();
}

/// <summary>Sound as a turntable gives it, without a record's worth of arithmetic: music, and the groove's noise.</summary>
internal static class Side
{
    /// <summary>Notes over a groove's hiss, or the hiss alone where <paramref name="music"/> says none; seconds of each, one after another.</summary>
    public static short[] Of(int rate, params (double Seconds, bool Music)[] parts) => Of(rate, 0.0015, parts);

    public static short[] Of(int rate, double hiss, params (double Seconds, bool Music)[] parts)
    {
        var random = new Random(4);
        var sound = new List<short>();
        foreach (var (seconds, music) in parts)
        {
            int samples = (int)(seconds * rate);
            for (int i = 0; i < samples; i++)
            {
                double t = (double)i / rate, beat = t % 0.4;
                double value = music ? 0.35 * (0.4 + 0.6 * Math.Exp(-beat * 6)) * Math.Sin(2 * Math.PI * 220 * (1 + (int)(t / 0.4) % 5 / 4.0) * t) : 0;
                double noise = hiss * (random.NextDouble() + random.NextDouble() + random.NextDouble() - 1.5) * 2;
                sound.Add((short)Math.Round((value + noise) * 32767));
                sound.Add((short)Math.Round((value * 0.8 + noise) * 32767));
            }
        }
        return [.. sound];
    }
}
