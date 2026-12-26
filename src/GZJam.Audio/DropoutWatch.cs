namespace GZJam.Audio;

/// <summary>
/// Notices the speakers' sound stopping for a moment (#345), whichever way they're set up: shared
/// or GZJam's alone. Each tick it compares how far the speakers' mix has played with how much
/// time has passed. Normally the two stay within a millisecond of each other. When the sound
/// stops because the buffer ran dry, the play position stands still while the clock goes on, and
/// the difference grows by the length of the gap and stays there. Measured on Windows: a 400 ms
/// stall of the audio thread against a 200 ms buffer left the position 222 ms behind.
/// It works however late the ticks come: if the whole app was held up, the gap is still counted
/// on the next tick, so a dropout can't slip by unseen as the old exclusive-only check could.
/// <para>
/// A gap is what's still missing once it has settled, not the most that seemed to be (#381): a
/// look held up between reading the clock and the position (by a .NET pause another thread
/// started, or a busy computer giving the core away) makes the position seem behind for one tick,
/// then it catches up. Those looks are left out where they're taken, too (MixEngine).
/// </para>
/// <para>
/// Nor is a sound card starting a gap (#521): just opened, its position stands still until it
/// plays (17 to 79 ms as measured), and on a cold start it jumped ahead 80 ms, then stood still
/// for 140 more. The watch counts from when the position keeps pace with the clock.
/// </para>
/// </summary>
internal sealed class DropoutWatch
{
    /// <summary>A step this big is a dropout: well over the play position's jitter (under 1 ms shared).</summary>
    internal static readonly TimeSpan Threshold = TimeSpan.FromMilliseconds(30);

    /// <summary>How far back the steady difference is taken from, so slow drift never adds up to a dropout.</summary>
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(2);

    /// <summary>
    /// A dropout is reported once its gap has stopped growing for this long: the whole of it at once,
    /// and not before a card being unplugged (which stops the sound too) has had time to be noticed.
    /// </summary>
    internal static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(500);

    /// <summary>Longer than this between ticks (the computer slept, say): start again rather than guess.</summary>
    private static readonly TimeSpan TooLong = TimeSpan.FromSeconds(10);

    /// <summary>A sound card has started once its position has kept pace with the clock for this long…</summary>
    internal static readonly TimeSpan Started = TimeSpan.FromMilliseconds(100);

    /// <summary>…to within this from one look to the next…</summary>
    private static readonly TimeSpan Pace = TimeSpan.FromMilliseconds(5);

    /// <summary>…or this long after it first moved, steady or not: one that stutters from the start has dropouts.</summary>
    internal static readonly TimeSpan StartsWithin = TimeSpan.FromSeconds(1);

    private readonly Queue<(TimeSpan At, double Lag)> _recent = new();
    private TimeSpan? _lastReal;
    private double _lastPlayed;
    private bool _started;          // the sound card has: until then nothing is a dropout
    private TimeSpan? _firstMoved;
    private TimeSpan _kept;         // how long its position has kept pace with the clock
    private double _lag;   // seconds the clock has gone on beyond what was played
    private double? _gapFrom;
    private double _gapPeak;
    private TimeSpan _lastRise;

    /// <summary>
    /// How long the sound has been gone so far, while it still is (0 when it's playing): a gap
    /// that keeps growing is reported by <see cref="Observe"/> only once it's over, and one that
    /// never ends (the speakers' card gone, #353) would never be.
    /// </summary>
    public TimeSpan Silent => _gapFrom is { } from ? TimeSpan.FromSeconds(Math.Max(0, _lag - from)) : TimeSpan.Zero;

    /// <summary>Forgets what it saw: new outputs, say.</summary>
    public void Reset()
    {
        _recent.Clear();
        _lastReal = null;
        _started = false;
        _firstMoved = null;
        _kept = TimeSpan.Zero;
        _lag = 0;
        _gapFrom = null;
    }

    /// <summary>
    /// The clock (<paramref name="real"/>) and how much the speakers have played, in seconds
    /// (negative if unknown). Returns a dropout's length once it's over, else null.
    /// </summary>
    public TimeSpan? Observe(TimeSpan real, double played)
    {
        if (_lastReal is not { } last || played < 0 || played < _lastPlayed || real - last > TooLong)
        {
            Reset();
            if (played >= 0)
            {
                _lastReal = real;
                _lastPlayed = played;
            }
            return null;
        }
        double behind = (real - last).TotalSeconds - (played - _lastPlayed);
        if (!_started)
        {
            if (played > _lastPlayed)
                _firstMoved ??= real;
            // Standing still is never keeping pace, however short the look.
            _kept = played > _lastPlayed && Math.Abs(behind) <= Pace.TotalSeconds ? _kept + (real - last) : TimeSpan.Zero;
            if (_kept >= Started || real - _firstMoved >= StartsWithin)
            {
                // What starting took isn't sound gone missing. A card that never starts never gets
                // here: its silence grows until the speakers count as lost.
                Reset();
                _started = true;
                _lastReal = real;
                _lastPlayed = played;
                return null;
            }
        }
        _lag += behind;
        _lastReal = real;
        _lastPlayed = played;

        if (_gapFrom is { } from)
        {
            if (_lag > _gapPeak + 0.002)
            {
                _gapPeak = _lag;
                _lastRise = real;
            }
            if (real - _lastRise < Settle)
                return null;
            // What's still missing once it's settled: a real gap leaves the position behind for
            // good, by its length. A look held up between the clock and the position (#381) seemed
            // behind for a tick and then caught up: nothing missing, no dropout.
            double missing = _lag - from;
            _gapFrom = null;
            _recent.Clear();
            _recent.Enqueue((real, _lag));
            return _started && missing >= Threshold.TotalSeconds ? TimeSpan.FromSeconds(missing) : null;
        }

        while (_recent.Count > 0 && real - _recent.Peek().At > Window)
            _recent.Dequeue();
        double baseline = _lag;
        foreach (var (_, lag) in _recent)
            baseline = Math.Min(baseline, lag);
        _recent.Enqueue((real, _lag));
        if (_lag - baseline >= Threshold.TotalSeconds)
        {
            _gapFrom = baseline;
            _gapPeak = _lag;
            _lastRise = real;
        }
        return null;
    }
}
