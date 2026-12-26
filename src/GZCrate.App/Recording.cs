namespace GZCrate.App;

/// <summary>A song's sound in memory: one array of samples (-1 to 1) for each channel, one or two.</summary>
internal sealed record Recording(float[][] Channels, int Rate)
{
    public int Samples => Channels[0].Length;

    public TimeSpan Length => TimeSpan.FromSeconds((double)Samples / Rate);
}

/// <summary>What's worn about a recording, as it was measured while cleaning it.</summary>
/// <param name="ClicksPerSecond">Loud clicks standing alone: a run of them close together is more likely a plucked string or a trumpet.</param>
/// <param name="HissDb">The steady hiss in the highs, against the music's loud moments: about -40 dB is plain to hear, under -60 isn't.</param>
internal sealed record Wear(double ClicksPerSecond, double HissDb);
