namespace GZCrate.App;

/// <summary>
/// Cleans a recording made from a worn record (#275): clicks and crackle out, then the hiss turned
/// down by as much as the DJ chooses. The slow parts are done once, so another strength is quick to
/// hear. Nothing is added that wasn't recorded, and the level stays as it was.
/// </summary>
internal sealed class SongCleaner
{
    /// <summary>The strength that won the listening test (#275), where the slider starts.</summary>
    public const double Usual = 0.5;

    /// <summary>Longer than this and it isn't one song from a record: it would take a lot of memory.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromMinutes(10);

    /// <summary>Quieter than this against the middle, what differs between the sides is the record's wear, not stereo.</summary>
    private const double MonoDb = -20;

    private readonly Recording _declicked;
    private readonly HissReducer? _hiss;

    private SongCleaner(Recording declicked, HissReducer? hiss, Wear wear)
    {
        _declicked = declicked;
        _hiss = hiss;
        Wear = wear;
    }

    /// <summary>What was worn about it.</summary>
    public Wear Wear { get; }

    /// <summary>Takes out the clicks and learns the hiss: about a second for a song. Keeps the sound.</summary>
    public static SongCleaner Listen(Recording song, CancellationToken stop = default)
    {
        song = OneSideIfMono(song);
        var channels = song.Channels.Select(c => ClickRemover.Clean(c, song.Rate, stop)).ToList();
        var declicked = new Recording(channels.Select(c => c.Sound).ToArray(), song.Rate);
        var hiss = HissReducer.Learn(declicked, stop);
        return new SongCleaner(declicked, hiss, new Wear(channels.Max(c => c.ClicksPerSecond), hiss?.HissDb ?? -120));
    }

    /// <summary>
    /// The clean song. <paramref name="strength"/>: 0 takes out only the clicks, 1 as much hiss as
    /// it can before the music suffers plainly.
    /// </summary>
    public Recording Clean(double strength, CancellationToken stop = default)
    {
        strength = Math.Clamp(strength, 0, 1);
        if (_hiss is null || strength == 0)
            return _declicked;
        return _hiss.Reduce(DepthDb(strength), 1 + strength, stop);
    }

    /// <summary>How far the hiss is turned down at most, in dB: 12 at the usual strength, 20 at the strongest.</summary>
    public static double DepthDb(double strength) => strength <= Usual ? strength * 24 : 12 + (strength - Usual) * 16;

    /// <summary>
    /// A record cut in mono, in a stereo file: the two sides are the same music with different
    /// wear, so their mean has less of it. A song in real stereo stays as it is.
    /// </summary>
    internal static Recording OneSideIfMono(Recording song)
    {
        if (song.Channels.Length != 2)
            return song;
        float[] left = song.Channels[0], right = song.Channels[1];
        double middle = 0, apart = 0;
        for (int i = 0; i < left.Length; i++)
        {
            double m = left[i] + right[i], s = left[i] - right[i];
            middle += m * m;
            apart += s * s;
        }
        if (apart > middle * Math.Pow(10, MonoDb / 10))
            return song;
        var one = new float[left.Length];
        for (int i = 0; i < one.Length; i++)
            one[i] = (left[i] + right[i]) / 2;
        return new Recording([one], song.Rate);
    }
}
