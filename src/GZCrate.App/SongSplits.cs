namespace GZCrate.App;

/// <summary>
/// Where a recording's songs are (#523): its start, the splits between songs, and its end, found
/// from its sound and the DJ's to move. Each song is what's between two marks, without the silence
/// at its ends, or from where to where the DJ set it (#526).
/// </summary>
internal sealed class SongSplits
{
    private const int Second = RecordedSound.FramesPerSecond;

    /// <summary>Marks stay this far apart.</summary>
    public const int Least = Second;

    private float[] _levels;   // smoothed
    private readonly List<int> _marks;
    private readonly List<Crop> _crops;   // one for each song
    private bool _trims = true;

    /// <summary>What the DJ set of a song: its start and end (null: as found), and how long it fades.</summary>
    private sealed record Crop(int? Start = null, int? End = null, int FadeIn = 0, int FadeOut = 0)
    {
        public static readonly Crop None = new();
    }

    public SongSplits(float[] levels, IReadOnlyList<int>? joins = null)
    {
        _levels = Smooth(levels);
        _marks = [0, .. Find(_levels, (joins ?? []).Where(j => j >= Least && j <= levels.Length - Least).ToList()), levels.Length];
        _crops = [.. Enumerable.Repeat(Crop.None, _marks.Count - 1)];
        Trim();
    }

    private SongSplits(float[] levels, bool trims)
    {
        _levels = Smooth(levels);
        _marks = [0, levels.Length];
        _crops = [Crop.None];
        _trims = trims;
        Trim();
    }

    /// <summary>One song, whatever pauses are in it: to trim one the DJ already has.</summary>
    public static SongSplits One(float[] levels, bool trims) => new(levels, trims);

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
        _crops.RemoveRange(_marks.Count, _crops.Count - _marks.Count);
        if (join - _marks[^1] >= Least && levels.Length - join >= Least)
            _marks.Add(join);
        _marks.AddRange(Find(_levels[join..], []).Select(m => join + m));
        _marks.Add(levels.Length);
        _crops.AddRange(Enumerable.Repeat(Crop.None, _marks.Count - 1 - _crops.Count));
        Trim();
    }

    /// <summary>Finds the splits again, but for those of the songs the DJ cropped: they stay as they are.</summary>
    public void FindAgain(IReadOnlyList<int> joins)
    {
        var kept = _marks.Zip(_marks.Skip(1), _crops).Where(s => s.Third != Crop.None).ToList();
        var stay = kept.SelectMany(s => (int[])[s.First, s.Second]).Where(m => m > 0 && m < _levels.Length).Distinct().ToList();
        // The gap beside a song kept is the one it already ends in, wherever the DJ put its split.
        var sure = joins.Where(j => j >= Least && j <= _levels.Length - Least && !stay.Any(m => Math.Abs(m - j) < ShortestSong)).Concat(stay).Order().ToList();
        var found = Find(_levels, sure).Where(m => !kept.Any(s => m > s.First && m < s.Second)).ToList();
        int first = _marks[0] > 0 && kept.Any(s => s.First == _marks[0]) ? _marks[0] : 0;
        int last = kept.Any(s => s.Second == _marks[^1]) ? _marks[^1] : _levels.Length;
        _marks.Clear();
        _marks.AddRange(found.Where(m => m > first && m < last).Prepend(first).Append(last));
        _crops.Clear();
        _crops.AddRange(_marks.SkipLast(1).Select(m => kept.FirstOrDefault(s => s.First == m).Third ?? Crop.None));
        Trim();
    }

    /// <summary>The start, each split, and the end, in frames.</summary>
    public IReadOnlyList<int> Marks => _marks;

    /// <summary>Each song: from where to where.</summary>
    public IReadOnlyList<(int Start, int End)> Songs { get; private set; } = [];

    /// <summary>How long each song fades in and out, in frames: 0 where it doesn't.</summary>
    public IReadOnlyList<(int In, int Out)> Fades { get; private set; } = [];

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
        var crop = _crops[mark - 1];
        _crops[mark - 1] = crop with { End = null, FadeOut = 0, Start = crop.Start < at ? crop.Start : null };
        _crops.Insert(mark, crop with { Start = null, FadeIn = 0, End = crop.End > at ? crop.End : null });
        _marks.Insert(mark, at);
        Trim();
        return mark;
    }

    /// <summary>Whether a mark is a split, to take away, rather than the recording's start or end.</summary>
    public bool IsSplit(int mark) => mark > 0 && mark < _marks.Count - 1;

    /// <summary>Takes a split away: the songs on both sides are one.</summary>
    public void Join(int split)
    {
        var after = _crops[split];
        _crops[split - 1] = _crops[split - 1] with { End = after.End, FadeOut = after.FadeOut };
        _crops.RemoveAt(split);
        _marks.RemoveAt(split);
        Trim();
    }

    // ───────────── A song's own start and end (#526) ─────────────

    /// <summary>Whether the DJ set a song's start, end or fades.</summary>
    public bool IsCropped(int song) => _crops[song] != Crop.None;

    /// <summary>Moves a song's start, or its end, as far as the splits around it and its other end let it.</summary>
    public void MoveEdge(SongEdge edge, int to)
    {
        var (start, end) = Songs[edge.Song];
        _crops[edge.Song] = edge.IsEnd
            ? _crops[edge.Song] with { End = Math.Clamp(to, Math.Min(start + Least, _marks[edge.Song + 1]), _marks[edge.Song + 1]) }
            : _crops[edge.Song] with { Start = Math.Clamp(to, _marks[edge.Song], Math.Max(_marks[edge.Song], end - Least)) };
        Trim();
    }

    /// <summary>How long a song fades in, or out; 0 for not at all.</summary>
    public void Fade(SongEdge edge, int frames)
    {
        _crops[edge.Song] = edge.IsEnd ? _crops[edge.Song] with { FadeOut = frames } : _crops[edge.Song] with { FadeIn = frames };
        Trim();
    }

    /// <summary>The fade the DJ chose, though a short song may have room for less of it.</summary>
    public int FadeOf(SongEdge edge) => edge.IsEnd ? _crops[edge.Song].FadeOut : _crops[edge.Song].FadeIn;

    /// <summary>A song's start and end as they were found, without fades.</summary>
    public void Uncrop(int song)
    {
        _crops[song] = Crop.None;
        Trim();
    }

    /// <summary>Where a song's start, or its end, is.</summary>
    public int PlaceOf(SongEdge edge) => edge.IsEnd ? Songs[edge.Song].End : Songs[edge.Song].Start;

    private void Trim()
    {
        Songs = _marks.Zip(_marks.Skip(1), _crops).Select(s => Cropped(s.First, s.Second, s.Third)).ToList();
        Fades = Songs.Zip(_crops, (song, crop) => (Math.Min(crop.FadeIn, (song.End - song.Start) / 2), Math.Min(crop.FadeOut, (song.End - song.Start) / 2))).ToList();
    }

    /// <summary>The song between two marks: what the DJ set, as far as the marks still let it, over what's found.</summary>
    private (int Start, int End) Cropped(int from, int to, Crop crop)
    {
        var (start, end) = _trims ? TrimOf(_levels, from, to) : (from, to);
        if (crop.Start is { } first)
            start = Math.Clamp(first, from, Math.Max(from, to - Least));
        if (crop.End is { } last)
            end = Math.Clamp(last, Math.Min(from + Least, to), to);
        if (end - start < Least)
        {
            if (crop.End is null)
                end = Math.Min(to, start + Least);
            else
                start = Math.Max(from, end - Least);
        }
        return (start, end);
    }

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

/// <summary>A song's start, or its end, to take hold of.</summary>
internal readonly record struct SongEdge(int Song, bool IsEnd);

/// <summary>How a song fades at its ends: slowly at first and at last, so neither is heard as a step.</summary>
internal static class SongFade
{
    /// <summary>How much of the sound is left at a place in a song (0 to 1). Places and lengths in the same unit, whatever it is.</summary>
    public static double At(double place, double length, double fadeIn, double fadeOut)
    {
        double part = Math.Min(fadeIn > 0 ? place / fadeIn : 1, fadeOut > 0 ? (length - place) / fadeOut : 1);
        return part >= 1 ? 1 : part <= 0 ? 0 : part * part * (3 - 2 * part);
    }
}
