namespace GZCrate.App;

/// <summary>
/// Where a recording's songs are (#523): its start, the splits between songs, and its end, found
/// from its sound and the DJ's to move. Each song is what's between two marks, without the silence
/// at its ends.
/// </summary>
internal sealed class SongSplits
{
    private const int Second = RecordedSound.FramesPerSecond;

    /// <summary>Marks stay this far apart.</summary>
    public const int Least = Second;

    private float[] _levels;   // smoothed
    private readonly List<int> _marks;
    private bool _trims = true;

    public SongSplits(float[] levels, IReadOnlyList<int>? joins = null)
    {
        _levels = Smooth(levels);
        _marks = [0, .. Find(_levels, (joins ?? []).Where(j => j >= Least && j <= levels.Length - Least).ToList()), levels.Length];
        Trim();
    }

    /// <summary>
    /// The recording went on, from <paramref name="join"/> (the record was turned over): the splits
    /// there are stay as the DJ has them, and the new part's are found.
    /// </summary>
    public void GoOn(float[] levels, int join)
    {
        _levels = Smooth(levels);
        _marks.RemoveAt(_marks.Count - 1);   // where it ended before
        while (_marks.Count > 1 && join - _marks[^1] < Least)
            _marks.RemoveAt(_marks.Count - 1);
        if (join - _marks[^1] >= Least && levels.Length - join >= Least)
            _marks.Add(join);
        _marks.AddRange(Find(_levels[join..], []).Select(m => join + m));
        _marks.Add(levels.Length);
        Trim();
    }

    /// <summary>The start, each split, and the end, in frames.</summary>
    public IReadOnlyList<int> Marks => _marks;

    /// <summary>Each song: from where to where.</summary>
    public IReadOnlyList<(int Start, int End)> Songs { get; private set; } = [];

    /// <summary>Leave out the silence before and after each song.</summary>
    public bool Trims
    {
        get => _trims;
        set
        {
            _trims = value;
            Trim();
        }
    }

    /// <summary>Moves a mark, as far as the marks beside it let it.</summary>
    public void Move(int mark, int to)
    {
        int first = mark == 0 ? 0 : _marks[mark - 1] + Least, last = mark == _marks.Count - 1 ? _levels.Length : _marks[mark + 1] - Least;
        _marks[mark] = Math.Clamp(to, first, Math.Max(first, last));
        Trim();
    }

    /// <summary>Whether a song can be split here: not within a second of a mark.</summary>
    public bool CanSplit(int at) => at > _marks[0] && at < _marks[^1] && _marks.All(m => Math.Abs(m - at) >= Least);

    /// <summary>Splits a song in two. Which mark the split is.</summary>
    public int Split(int at)
    {
        int mark = _marks.FindIndex(m => m > at);
        _marks.Insert(mark, at);
        Trim();
        return mark;
    }

    /// <summary>Whether a mark is a split, to take away, rather than the recording's start or end.</summary>
    public bool IsSplit(int mark) => mark > 0 && mark < _marks.Count - 1;

    /// <summary>Takes a split away: the songs on both sides are one.</summary>
    public void Join(int split)
    {
        _marks.RemoveAt(split);
        Trim();
    }

    private void Trim() => Songs = _marks.Zip(_marks.Skip(1), (start, end) => _trims ? TrimOf(_levels, start, end) : (start, end)).ToList();

    // ───────────── What the sound says ─────────────

    /// <summary>A gap between songs is at least this long.</summary>
    private const int Gap = Second * 6 / 5;

    /// <summary>A song between two gaps found is at least this long: a pause in the music is no gap.</summary>
    private const int ShortestSong = 30 * Second;

    /// <summary>How far under the music around it a gap is: steady (a record's groove, a tape's hiss), or not.</summary>
    private const float SteadyUnder = 18, Under = 26;

    /// <summary>How much a steady noise's level moves, in dB.</summary>
    private const float Steady = 3;

    /// <summary>The level without what lasts under a tenth of a second: a click in the gap doesn't fill it.</summary>
    private static float[] Smooth(float[] levels)
    {
        const int Side = 9;
        var smooth = new float[levels.Length];
        var near = new List<float>(2 * Side + 1);
        for (int i = 0; i < Math.Min(Side, levels.Length); i++)
            Add(levels[i]);
        for (int i = 0; i < levels.Length; i++)
        {
            if (i + Side < levels.Length)
                Add(levels[i + Side]);
            if (i - Side - 1 >= 0)
                near.RemoveAt(near.BinarySearch(levels[i - Side - 1]));
            smooth[i] = near[near.Count / 2];
        }
        return smooth;

        void Add(float level)
        {
            int at = near.BinarySearch(level);
            near.Insert(at < 0 ? ~at : at, level);
        }
    }

    /// <summary>How loud the music is from one frame to another: the level it's over a fifth of the time.</summary>
    private static float Loud(float[] levels, int from, int to)
    {
        (from, to) = (Math.Max(0, from), Math.Min(levels.Length, to));
        if (to <= from)
            return RecordedSound.Silence;
        int step = Math.Max(1, (to - from) / 300);
        var some = new List<float>();
        for (int i = from; i < to; i += step)
            some.Add(levels[i]);
        some.Sort();
        return some[some.Count * 4 / 5];
    }

    private static (float Low, float High) Range(float[] levels, int from, int length)
    {
        float low = float.MaxValue, high = float.MinValue;
        for (int i = from; i < from + length; i++)
        {
            low = Math.Min(low, levels[i]);
            high = Math.Max(high, levels[i]);
        }
        return (low, high);
    }

    /// <summary>Whether these frames are a gap between songs, for music this loud.</summary>
    private static bool IsQuiet(float[] levels, int from, int length, float loud)
    {
        var (low, high) = Range(levels, from, length);
        return high < loud - Under || high < loud - SteadyUnder && high - low < Steady;
    }

    /// <summary>The splits: in the middle of each gap between songs, and wherever the recording was stopped and gone on with.</summary>
    private static List<int> Find(float[] levels, IReadOnlyList<int> joins)
    {
        const int Step = Second / 5, Around = 20 * Second;
        var gaps = new List<(int From, int To)>();
        for (int at = 0; at + Gap <= levels.Length; at += Step)
        {
            // The quieter of the songs on both sides, so the silence before the first and after the last is no gap.
            float loud = Math.Min(Loud(levels, at - Around, at), Loud(levels, at + Gap, at + Gap + Around));
            if (!IsQuiet(levels, at, Gap, loud))
                continue;
            if (gaps.Count > 0 && at <= gaps[^1].To)
                gaps[^1] = (gaps[^1].From, at + Gap);
            else
                gaps.Add((at, at + Gap));
        }
        // Too close to where it was gone on with, a gap is the same one.
        gaps.RemoveAll(g => joins.Any(j => j > g.From - ShortestSong && j < g.To + ShortestSong));
        var marks = gaps.Select(g => (At: (g.From + g.To) / 2, Length: g.To - g.From)).Concat(joins.Select(j => (At: j, Length: int.MaxValue))).OrderBy(m => m.At).ToList();
        // A song too short to be one: the shorter of the gaps beside it was a pause.
        for (int i = 0; i <= marks.Count && marks.Count > 0; i++)
        {
            int start = i == 0 ? 0 : marks[i - 1].At, end = i == marks.Count ? levels.Length : marks[i].At;
            if (end - start >= ShortestSong)
                continue;
            int drop = i == marks.Count || i > 0 && marks[i - 1].Length < marks[i].Length ? i - 1 : i;
            if (marks[drop].Length == int.MaxValue)
                continue;
            marks.RemoveAt(drop);
            i = -1;   // from the first again: two are one now
        }
        return marks.Select(m => m.At).ToList();
    }

    /// <summary>
    /// The song between two marks, without what's before and after it: silence, the needle going
    /// down, a record's groove. A fade is kept until it's lost in the noise under it.
    /// </summary>
    private static (int Start, int End) TrimOf(float[] levels, int from, int to)
    {
        const int Hush = Second * 4 / 5, Sure = Second * 3 / 10, Look = Second * 3 / 2;
        const int Before = Second / 5, After = Second / 2;
        float loud = Loud(levels, from, to);
        if (loud < -65)
            return (from, to);   // nothing but silence

        // Surely the song: near as loud as it gets, for more than a thump.
        int first = -1, last = -1;
        for (int i = from, run = 0; i < to; i++)
        {
            run = levels[i] > loud - 12 ? run + 1 : 0;
            if (run < Sure)
                continue;
            if (first < 0)
                first = i - Sure + 1;
            last = i;
        }
        if (first < 0)
            return (from, to);

        int start = from, end = to;
        for (int at = first - Hush; at >= from; at--)
        {
            if (!IsQuiet(levels, at, Hush, loud))
                continue;
            float noise = Range(levels, Math.Max(from, at + Hush - Look), at + Hush - Math.Max(from, at + Hush - Look)).Low;
            start = at + Hush;
            while (start > at && levels[start - 1] > noise + Steady / 2)
                start--;
            start = Math.Max(from, start - Before);
            break;
        }
        for (int at = last + 1; at + Hush <= to; at++)
        {
            if (!IsQuiet(levels, at, Hush, loud))
                continue;
            // Still fading: on to where it's as quiet as what comes after.
            for (int until = Math.Min(to, at + Look); ; until = Math.Min(to, at + Look))
            {
                float noise = Range(levels, at, until - at).Low;
                int now = at;
                while (now < until - 1 && levels[now] > noise + Steady / 2)
                    now++;
                if (now == at)
                    break;
                at = now;
            }
            end = Math.Min(to, at + After);
            break;
        }
        return end - start < Second ? (from, to) : (start, end);
    }
}
