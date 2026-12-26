namespace GZCrate.App;

/// <summary>
/// Turns down the steady hiss of a worn record (#275). It learns the hiss from the song's quietest
/// moments, follows it as it rises and falls (slowly, so held notes aren't taken for hiss), and
/// turns down each part of the sound by how much of it is hiss (Ephraim and Malah's log-spectral
/// estimate). What's left of the hiss stays even: turned down too far, it would come and go with
/// the music, which is worse to hear than hiss (the listening test in #275).
/// </summary>
internal sealed class HissReducer
{
    /// <summary>How much louder than in the quietest moments the hiss is followed to, in dB.</summary>
    private const double FollowDb = 5;

    private const int Step = 8;   // frames between two looks at how loud the hiss is

    private readonly Recording _sound;
    private readonly int _size, _hop, _bins, _frames;
    private readonly float[] _window;
    private readonly Fourier _fourier;
    private readonly float[][] _power;      // by bin, then frame: the channels' mean
    private readonly float[] _hiss;         // by bin: in the quietest moments
    private readonly float[][] _louder;     // by band, then frame: how much louder it is just now
    private readonly double[] _bandMiddles;

    private HissReducer(Recording sound)
    {
        _sound = sound;
        _size = sound.Rate switch { > 50_000 => 4096, > 30_000 => 2048, > 15_000 => 1024, _ => 512 };   // about 45 ms
        _hop = _size / 4;
        _bins = _size / 2 + 1;
        _frames = (sound.Samples + _size) / _hop + 1;
        _window = new float[_size];
        for (int i = 0; i < _size; i++)
            _window[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / _size));
        _fourier = new Fourier(_size);
        _power = new float[_bins][];
        for (int b = 0; b < _bins; b++)
            _power[b] = new float[_frames];
        _hiss = new float[_bins];
        var edges = Enumerable.Range(0, 13).Select(i => Bin(517) * Math.Pow((double)_bins / Bin(517), i / 12.0)).Select(e => (int)(e + 1e-6)).Distinct().ToArray();
        _louder = new float[edges.Length - 1][];
        _bandMiddles = new double[edges.Length - 1];
        Edges = edges;
    }

    private int[] Edges { get; }

    /// <summary>The hiss in the highs against the music's loud moments, in dB; null: too short or quiet to tell.</summary>
    public double? HissDb { get; private set; }

    private int Bin(double hz) => (int)Math.Round(hz * _size / _sound.Rate);

    /// <summary>Listens to the whole song: what's hiss, and how it changes. Null if it's too short or silent.</summary>
    public static HissReducer? Learn(Recording sound, CancellationToken stop = default)
    {
        if (sound.Length < TimeSpan.FromSeconds(3))
            return null;
        var reducer = new HissReducer(sound);
        reducer.MeasurePower(stop);
        return reducer.LearnHiss(stop) ? reducer : null;
    }

    // ───────────── Learning ─────────────

    private void MeasurePower(CancellationToken stop)
    {
        float scale = 4f / _size / _size / _sound.Channels.Length;   // a full-scale tone is about 0.25
        foreach (var channel in _sound.Channels)
        {
            // Two frames in one transform, as its two parts.
            Parallel.For(0, (_frames + 1) / 2, new ParallelOptions { CancellationToken = stop },
                () => (Re: new float[_size], Im: new float[_size]), (pair, _, work) =>
                {
                    int f = pair * 2;
                    Take(channel, f, work.Re);
                    Take(channel, f + 1, work.Im);
                    _fourier.Forward(work.Re, work.Im);
                    for (int b = 0; b < _bins; b++)
                    {
                        int m = (_size - b) & (_size - 1);
                        float aRe = (work.Re[b] + work.Re[m]) / 2, aIm = (work.Im[b] - work.Im[m]) / 2;
                        float bRe = (work.Im[b] + work.Im[m]) / 2, bIm = (work.Re[m] - work.Re[b]) / 2;
                        _power[b][f] += (aRe * aRe + aIm * aIm) * scale;
                        if (f + 1 < _frames)
                            _power[b][f + 1] += (bRe * bRe + bIm * bIm) * scale;
                    }
                    return work;
                }, _ => { });
        }
    }

    /// <summary>A frame of the song under the window; silence past either end.</summary>
    private void Take(float[] channel, int frame, float[] to)
    {
        int from = frame * _hop - _size / 2;
        for (int i = 0; i < _size; i++)
            to[i] = (uint)(from + i) < (uint)channel.Length ? channel[from + i] * _window[i] : 0;
    }

    private bool LearnHiss(CancellationToken stop)
    {
        var middle = new double[_frames];
        for (int b = Bin(300); b < Bin(4000); b++)
            for (int f = 0; f < _frames; f++)
                middle[f] += _power[b][f];
        var sounding = Enumerable.Range(0, _frames).Where(f => middle[f] > 1e-10).ToArray();   // not digital silence
        if (sounding.Length < 100)
            return false;
        var levels = sounding.Select(f => middle[f]).Order().ToArray();
        double quietest = levels[(int)(0.05 * (levels.Length - 1))], loud = levels[(int)(0.9 * (levels.Length - 1))];
        var quiet = sounding.Where(f => middle[f] <= quietest).ToArray();

        Parallel.For(0, _bins, new ParallelOptions { CancellationToken = stop }, b =>
        {
            var power = _power[b];
            double inQuiet = 0;
            foreach (int f in quiet)
                inQuiet += power[f];
            // Never more than what's there nearly all the time: a note held in a quiet moment isn't hiss.
            var smooth = Smooth(sounding.Select(f => power[f]).ToArray(), 9);
            Array.Sort(smooth);
            _hiss[b] = (float)Math.Max(1e-15, Math.Min(inQuiet / quiet.Length, smooth[(int)(0.05 * (smooth.Length - 1))] * 1.6));
        });
        double highs = 0;
        for (int b = Bin(7000); b < Math.Min(_bins, Bin(10_000)); b++)
            highs += _hiss[b];
        HissDb = 10 * Math.Log10(highs / loud + 1e-12);

        // How much louder the hiss is just now: one figure for each broad band, from between the
        // notes. Hiss is broad and notes aren't.
        double most = Math.Pow(10, FollowDb / 10);
        Parallel.For(0, _louder.Length, new ParallelOptions { CancellationToken = stop }, band =>
        {
            int from = Edges[band], to = Edges[band + 1], looks = (_frames + Step - 1) / Step;
            _bandMiddles[band] = (from + to) / 2.0;
            var between = new float[looks];
            var ratios = new float[to - from];
            for (int l = 0; l < looks; l++)
            {
                for (int b = from; b < to; b++)
                {
                    double sum = 0;
                    for (int f = l * Step - 4; f <= l * Step + 4; f++)
                        sum += _power[b][Mirror(f, _frames)];
                    ratios[b - from] = (float)(sum / 9 / _hiss[b]);
                }
                Array.Sort(ratios);
                between[l] = Percentile(ratios, 0.1);
            }
            var around = new float[25];   // the least in about two seconds
            var least = new float[looks];
            for (int l = 0; l < looks; l++)
            {
                for (int i = 0; i < around.Length; i++)
                    around[i] = between[Mirror(l + i - around.Length / 2, looks)];
                Array.Sort(around);
                least[l] = around[2] * 1.6f;
            }
            least = Smooth(least, 7);
            var louder = _louder[band] = new float[_frames];
            for (int f = 0; f < _frames; f++)
            {
                int l = Math.Min(f / Step, looks - 1), next = Math.Min(l + 1, looks - 1);
                double part = f / (double)Step - l;
                louder[f] = (float)Math.Clamp(least[l] + (least[next] - least[l]) * Math.Min(1, part), 1, most);
            }
        });
        return true;
    }

    private static float Percentile(float[] sorted, double part)
    {
        double at = part * (sorted.Length - 1);
        int i = (int)at;
        return i + 1 < sorted.Length ? (float)(sorted[i] + (sorted[i + 1] - sorted[i]) * (at - i)) : sorted[i];
    }

    /// <summary>The mean of each value and those around it.</summary>
    private static float[] Smooth(float[] values, int width)
    {
        var smooth = new float[values.Length];
        double sum = 0;
        int half = width / 2;
        for (int i = -half; i <= half; i++)
            sum += values[Mirror(i, values.Length)];
        for (int i = 0; i < values.Length; i++)
        {
            smooth[i] = (float)Math.Max(0, sum / width);
            sum += values[Mirror(i + half + 1, values.Length)] - values[Mirror(i - half, values.Length)];
        }
        return smooth;
    }

    private static int Mirror(int i, int length)
    {
        if (i < 0)
            i = -i - 1;
        if (i >= length)
            i = 2 * length - 1 - i;
        return Math.Clamp(i, 0, length - 1);
    }

    // ───────────── Cleaning ─────────────

    /// <summary>
    /// The song with its hiss turned down: by up to <paramref name="depthDb"/>, taking sound under
    /// <paramref name="reach"/> times the hiss for hiss.
    /// </summary>
    public Recording Reduce(double depthDb, double reach, CancellationToken stop = default)
    {
        var options = new ParallelOptions { CancellationToken = stop };
        float least = (float)Math.Pow(10, -depthDb / 20);
        var gains = new float[_bins][];
        Parallel.For(0, _bins, options, b =>
        {
            // The band this bin's in, and the next, by how near it is to each one's middle.
            int band = Math.Clamp(Array.FindLastIndex(_bandMiddles, m => m <= b), 0, _bandMiddles.Length - 2);
            float part = (float)Math.Clamp((b - _bandMiddles[band]) / (_bandMiddles[band + 1] - _bandMiddles[band]), 0, 1);
            float[] below = _louder[band], above = _louder[band + 1], power = _power[b], gain = gains[b] = new float[_frames];
            double was = 1, hiss = _hiss[b] * reach;
            for (int f = 0; f < _frames; f++)
            {
                double over = Math.Min(power[f] / (hiss * (below[f] * (1 - part) + above[f] * part)), 1000);
                double music = Math.Max(0.96 * was + 0.04 * Math.Max(over - 1, 0), 0.001);
                double share = music / (1 + music);
                double g = Math.Min(1, share * Math.Exp(0.5 * ExpIntegral(Math.Max(share * over, 1e-8))));
                was = g * g * over;
                gain[f] = Math.Max((float)g, least);
            }
        });

        var clean = _sound.Channels.Select(_ => new float[_sound.Samples]).ToArray();
        // Each frame is windowed again on its way back, and added to its neighbors.
        for (int c = 0; c < clean.Length; c++)
        {
            float[] from = _sound.Channels[c], to = clean[c];
            const int Together = 64;   // frames, an even number; each batch adds its own part under the lock
            Parallel.For(0, (_frames + Together - 1) / Together, options,
                () => (Re: new float[_size], Im: new float[_size], Part: new float[(Together - 1) * _hop + _size]), (batch, _, work) =>
                {
                    Array.Clear(work.Part);
                    int first = batch * Together, end = Math.Min(_frames, first + Together);
                    for (int f = first; f < end; f += 2)
                    {
                        Take(from, f, work.Re);
                        Take(from, f + 1, work.Im);
                        _fourier.Forward(work.Re, work.Im);
                        for (int b = 0; b < _bins; b++)
                        {
                            int m = (_size - b) & (_size - 1);
                            float g1 = gains[b][f], g2 = f + 1 < _frames ? gains[b][f + 1] : 0;
                            float aRe = (work.Re[b] + work.Re[m]) / 2 * g1, aIm = (work.Im[b] - work.Im[m]) / 2 * g1;
                            float bRe = (work.Im[b] + work.Im[m]) / 2 * g2, bIm = (work.Re[m] - work.Re[b]) / 2 * g2;
                            work.Re[b] = aRe - bIm;
                            work.Im[b] = aIm + bRe;
                            work.Re[m] = aRe + bIm;
                            work.Im[m] = bRe - aIm;
                        }
                        _fourier.Inverse(work.Re, work.Im);
                        int at = (f - first) * _hop;
                        for (int i = 0; i < _size; i++)
                            work.Part[at + i] += work.Re[i] * _window[i];
                        if (f + 1 < end)
                        {
                            for (int i = 0; i < _size; i++)
                                work.Part[at + _hop + i] += work.Im[i] * _window[i];
                        }
                    }
                    int start = first * _hop - _size / 2;
                    lock (to)
                    {
                        for (int i = Math.Max(0, -start); i < work.Part.Length && start + i < to.Length; i++)
                            to[start + i] += work.Part[i] / 1.5f;   // the window squared, a quarter apart, adds up to 1.5
                    }
                    return work;
                }, _ => { });
        }
        return new Recording(clean, _sound.Rate);
    }

    /// <summary>The exponential integral E1 (Abramowitz and Stegun 5.1.53 and 5.1.56).</summary>
    internal static double ExpIntegral(double x) => x <= 1
        ? -Math.Log(x) - 0.57721566 + x * (0.99999193 + x * (-0.24991055 + x * (0.05519968 + x * (-0.00976004 + x * 0.00107857))))
        : Math.Exp(-x) / x * (0.2677737343 + x * (8.6347608925 + x * (18.0590169730 + x * (8.5733287401 + x))))
            / (3.9584969228 + x * (21.0996530827 + x * (25.6329561486 + x * (9.5733223454 + x))));
}
