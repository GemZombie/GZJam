using System.Numerics;
using GZJam.Audio;
using ManagedBass;
using Sound = ManagedBass.Bass;

namespace GZCrate.App;

/// <summary>How two songs' sound compares.</summary>
/// <param name="Differs">The share of the print that differs, in the few seconds that differ most: about 0 for the same recording, 0.5 for two songs.</param>
/// <param name="Level">The most any part of the sound is louder in one than in the other, in dB, over the whole song.</param>
internal readonly record struct SoundMatch(double Differs, double Level)
{
    /// <summary>
    /// The same recording, saved twice. Another take, or the same music without its singer, differs
    /// somewhere; a remaster is the same music, louder or brighter.
    /// </summary>
    public bool IsSame => Differs < 0.3 && Level < 1.5;
}

/// <summary>
/// What a song sounds like, small enough to compare (#490): how loud each of 17 bands from 300 to
/// 2,000 Hz is, twenty times a second. After Haitsma and Kalker: whether each band grew against
/// its neighbor since the moment before survives any encoder, and is a coin toss between two songs.
/// </summary>
internal sealed class SoundPrint
{
    private const int Bands = 17, Size = 2048, PerSecond = 20, Worst = 5 * PerSecond, Apart = 3 * PerSecond;
    private const float Quiet = -60;   // this far under the song's loudest moment, there's nothing to compare
    private static readonly Fourier s_fourier = new(Size);
    private static readonly float[] s_window = Enumerable.Range(0, Size).Select(i => (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / Size))).ToArray();

    private readonly float[] _db;     // each moment's bands
    private readonly ushort[] _bits;  // and which grew
    private readonly bool[] _heard;

    private SoundPrint(List<float> db)
    {
        _db = [.. db];
        int moments = _db.Length / Bands;
        _bits = new ushort[moments];
        _heard = new bool[moments];
        float top = _db.Length == 0 ? 0 : _db.Max();
        for (int m = 0; m < moments; m++)
        {
            var now = _db.AsSpan(m * Bands, Bands);
            foreach (float band in now)
                _heard[m] |= band > top + Quiet;
            if (m == 0)
                continue;
            var before = _db.AsSpan((m - 1) * Bands, Bands);
            for (int b = 0; b < Bands - 1; b++)
                if (now[b] - now[b + 1] - (before[b] - before[b + 1]) > 0)
                    _bits[m] |= (ushort)(1 << b);
        }
    }

    /// <summary>Reads a whole song. Throws <see cref="SongReadException"/>, saying why it can't.</summary>
    public static SoundPrint Of(string path, CancellationToken stop = default)
    {
        SongReader.Engine.UseNoSoundDevice();
        int stream;
        try
        {
            stream = SongFile.Open(path);
        }
        catch (AudioException e)
        {
            throw new SongReadException(e.Message.TrimEnd('.'));
        }
        try
        {
            var info = Sound.ChannelGetInfo(stream);
            int channels = info.Channels;
            var buffer = new float[16_384 * channels];
            var print = new Maker(info.Frequency);
            for (int got; (got = Sound.ChannelGetData(stream, buffer, buffer.Length * sizeof(float))) > 0;)
            {
                stop.ThrowIfCancellationRequested();
                print.Add(buffer.AsSpan(0, got / sizeof(float)), channels);
            }
            return print.Done();
        }
        finally
        {
            Sound.StreamFree(stream);
        }
    }

    /// <summary>The same for sound in memory.</summary>
    public static SoundPrint Of(float[] mono, int rate)
    {
        var print = new Maker(rate);
        print.Add(mono, 1);
        return print.Done();
    }

    /// <summary>Compares two, wherever each starts: a few seconds of silence more or less don't count.</summary>
    public SoundMatch Compare(SoundPrint other)
    {
        int best = 0;
        double least = double.MaxValue;
        for (int shift = -Apart; shift <= Apart; shift++)
        {
            var (differ, of) = Count(other, shift);
            if (of > 0 && (double)differ / of < least)
                (best, least) = (shift, (double)differ / of);
        }
        if (least == double.MaxValue)
            return new SoundMatch(1, 0);

        // Where they differ most: a singer comes in after a minute, say.
        int from = Math.Max(1, 1 - best), to = Math.Min(_bits.Length, other._bits.Length - best);
        double worst = least;
        var recent = new Queue<int>();
        int sum = 0;
        var level = new double[Bands];
        int heard = 0;
        for (int m = from; m < to; m++)
        {
            if (!_heard[m] || !other._heard[m + best])
                continue;
            heard++;
            int differ = BitOperations.PopCount((uint)(_bits[m] ^ other._bits[m + best]));
            recent.Enqueue(differ);
            sum += differ;
            if (recent.Count > Worst)
                sum -= recent.Dequeue();
            if (recent.Count == Worst)
                worst = Math.Max(worst, sum / (double)(Worst * (Bands - 1)));
            for (int b = 0; b < Bands; b++)
                level[b] += _db[m * Bands + b] - other._db[(m + best) * Bands + b];
        }
        return new SoundMatch(worst, heard == 0 ? 0 : level.Max(l => Math.Abs(l / heard)));
    }

    private (int Differ, int Of) Count(SoundPrint other, int shift)
    {
        int from = Math.Max(1, 1 - shift), to = Math.Min(_bits.Length, other._bits.Length - shift), differ = 0, moments = 0;
        for (int m = from; m < to; m++)
        {
            if (!_heard[m] || !other._heard[m + shift])
                continue;
            differ += BitOperations.PopCount((uint)(_bits[m] ^ other._bits[m + shift]));
            moments++;
        }
        return (differ, moments * (Bands - 1));
    }

    /// <summary>Makes a print as the sound comes: down to about 5.5 kHz, then the bands' levels.</summary>
    private sealed class Maker
    {
        private readonly int _each, _taps;
        private readonly double _rate;
        private readonly float[] _filter, _past, _re = new float[Size], _im = new float[Size];
        private readonly List<float> _low = [], _db = [];
        private readonly int[] _edges = new int[Bands + 1];
        private int _at, _until, _dropped;
        private long _moment;

        public Maker(int rate)
        {
            _each = Math.Max(1, (int)Math.Round(rate / 5512.5));
            _rate = (double)rate / _each;
            _taps = 12 * _each;
            _filter = new float[_taps];
            double middle = (_taps - 1) / 2.0, cut = 2300.0 / rate, all = 0;
            for (int i = 0; i < _taps; i++)
            {
                double t = i - middle;
                double sinc = t == 0 ? 2 * cut : Math.Sin(2 * Math.PI * cut * t) / (Math.PI * t);
                _filter[i] = (float)(sinc * (0.5 - 0.5 * Math.Cos(2 * Math.PI * (i + 0.5) / _taps)));
                all += _filter[i];
            }
            for (int i = 0; i < _taps; i++)
                _filter[i] /= (float)all;
            _past = new float[_taps * 2];   // twice over, so the last ones are always in one piece
            _until = _each;
            for (int b = 0; b <= Bands; b++)
                _edges[b] = (int)Math.Round(300 * Math.Pow(2000.0 / 300, b / (double)Bands) * Size / _rate);
        }

        public void Add(ReadOnlySpan<float> sound, int channels)
        {
            for (int i = 0; i + channels <= sound.Length; i += channels)
            {
                float mono = 0;
                for (int c = 0; c < channels; c++)
                    mono += sound[i + c];
                _past[_at] = _past[_at + _taps] = mono / channels;
                _at = (_at + 1) % _taps;
                if (--_until > 0)
                    continue;
                _until = _each;
                _low.Add(Dot(_filter, _past.AsSpan(_at, _taps)));
            }
            Moments();
        }

        private static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
        {
            int width = Vector<float>.Count, i = 0;
            float sum = 0;
            for (; i + width <= a.Length; i += width)
                sum += Vector.Dot(new Vector<float>(a[i..]), new Vector<float>(b[i..]));
            for (; i < a.Length; i++)
                sum += a[i] * b[i];
            return sum;
        }

        private void Moments()
        {
            for (; ; _moment++)
            {
                int start = (int)Math.Round(_moment * _rate / PerSecond) - _dropped;
                if (start + Size > _low.Count)
                {
                    if (start > 0)
                    {
                        _low.RemoveRange(0, start);
                        _dropped += start;
                    }
                    return;
                }
                for (int i = 0; i < Size; i++)
                    _re[i] = _low[start + i] * s_window[i];
                Array.Clear(_im);
                s_fourier.Forward(_re, _im);
                for (int b = 0; b < Bands; b++)
                {
                    float sum = 0;
                    for (int k = _edges[b]; k < _edges[b + 1]; k++)
                        sum += _re[k] * _re[k] + _im[k] * _im[k];
                    _db.Add(10 * MathF.Log10(sum / (_edges[b + 1] - _edges[b]) + 1e-9f));
                }
            }
        }

        public SoundPrint Done() => new(_db);
    }
}
