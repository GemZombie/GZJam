namespace GZJam.Library;

/// <summary>
/// A tempo range the DJ has chosen for a track, when automatic BPM detection got it wrong.
/// Detection then picks the strongest tempo inside it. Ranges narrower than double (say
/// 140-220) leave exactly one choice between half and double time.
/// </summary>
public readonly record struct BpmRange(int Min, int Max)
{
    /// <summary>
    /// The ranges offered when a tempo was detected wrongly, and to filter songs by. Each is under double,
    /// so there's only one choice between half and double time; neighbors overlap.
    /// </summary>
    public static IReadOnlyList<(BpmRange Range, string Name)> Named { get; } =
    [
        (new BpmRange(60, 110), "Slow (60–110)"),
        (new BpmRange(100, 160), "Medium (100–160)"),
        (new BpmRange(140, 220), "Up-tempo (140–220)"),
        (new BpmRange(200, 320), "Fast (200–320)"),
    ];

    public bool Contains(double bpm) => bpm >= Min && bpm <= Max;

    public override string ToString() => $"{Min}-{Max}";
}
