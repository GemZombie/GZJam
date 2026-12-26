using System.Numerics;

namespace GZCrate.App;

/// <summary>
/// Takes clicks and crackle out of a worn record (#275). Music can be foretold from the moments just
/// before it (linear prediction); a click can't. So where the sound strays far from what was
/// foretold, those few samples are damage, and they're filled in with what fits best between the
/// sound on either side (least squares: Godsill and Rayner, <i>Digital Audio Restoration</i>).
/// Everything else stays exactly as it was.
/// </summary>
internal static class ClickRemover
{
    /// <summary>How many samples back a sample is foretold from, at 44.1 kHz.</summary>
    private const int Order = 40;

    /// <summary>How far off, against the usual miss, is a click.</summary>
    private const double Stray = 4.5;

    /// <summary>A click seen this strong, standing alone, is counted as one a DJ would hear.</summary>
    private const double Loud = 14;

    /// <summary>The longest gap filled in; a longer stray is the music (a drum), or damage nothing here can mend.</summary>
    private const double LongestSeconds = 0.003;

    /// <summary>How much of the sound before and after a stray tells whether it's a drum.</summary>
    private const double NearSeconds = 0.003;

    /// <summary>One turn of the lowest note whose pulses are taken for clicks otherwise: a trombone's.</summary>
    private const double LongestTurnSeconds = 0.013;

    /// <summary>How alike two pulses of a note are, and the sound around them: 1 is the same. Tried on clean brass and worn records.</summary>
    private const double PulsesAlike = 0.6, AroundAlike = 0.1;

    /// <summary>Samples between strays this close are damaged too.</summary>
    private const int Join = 4;

    /// <summary>The channel without its clicks, and how many loud ones a second it had.</summary>
    public static (float[] Sound, double ClicksPerSecond) Clean(float[] sound, int rate, CancellationToken stop = default)
    {
        // Twice: a loud click spoils the foretelling around it, and hides smaller ones near it.
        var (once, heard) = Pass(sound, rate, stop);
        var (twice, _) = Pass(once, rate, stop);
        return (twice, heard);
    }

    private static (float[] Sound, double ClicksPerSecond) Pass(float[] sound, int rate, CancellationToken stop)
    {
        int window = (int)(0.055 * rate), hop = window / 2, blocks = sound.Length / hop;
        var fixedSound = (float[])sound.Clone();
        if (blocks < 3)
            return (fixedSound, 0);
        int longest = (int)(LongestSeconds * rate);
        var taper = new float[window];
        for (int i = 0; i < window; i++)
            taper[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * (i + 0.5) / window));

        var models = new float[blocks][];
        var stray = new float[sound.Length];   // how far off each sample is, against the usual miss
        Parallel.For(0, blocks, new ParallelOptions { CancellationToken = stop }, () => new float[window], (b, _, work) =>
        {
            int middle = b * hop + hop / 2, from = Math.Clamp(middle - window / 2, 0, sound.Length - window);
            for (int i = 0; i < window; i++)
                work[i] = sound[from + i] * taper[i];
            if (Predictor(work) is not { } model)
                return work;   // silence
            models[b] = model;
            // The miss over the whole window (for what's usual), kept for this block's own part.
            var miss = work;
            int first = Math.Max(from, Order);
            for (int i = first; i < from + window; i++)
                miss[i - from] = Dot(model, sound.AsSpan(i - Order, Order + 1));
            var sizes = new float[from + window - first];
            for (int i = 0; i < sizes.Length; i++)
                sizes[i] = Math.Abs(miss[first - from + i]);
            Array.Sort(sizes);
            double usual = 1.4826 * sizes[sizes.Length / 2] + 1e-7;
            int end = b == blocks - 1 ? from + window : Math.Min(sound.Length, (b + 1) * hop);
            for (int i = Math.Max(first, b * hop); i < Math.Min(end, from + window); i++)
                stray[i] = (float)(miss[i - from] / usual);
            return work;
        }, _ => { });

        // The damaged stretches, and the loud clicks among them. A drum strays too, but goes on doing
        // it: what's around a click is as usual, before and after.
        int near = (int)(NearSeconds * rate);
        var around = new float[near];
        var gaps = new List<(int From, int To)>();
        var loud = new List<int>();
        for (int i = Order; i < stray.Length - Order; i++)
        {
            if (Math.Abs(stray[i]) <= Stray)
                continue;
            int last = i;
            float most = Math.Abs(stray[i]);
            for (int j = i + 1; j < stray.Length - Order && j <= last + Join; j++)
            {
                if (Math.Abs(stray[j]) <= Stray)
                    continue;
                last = j;
                most = Math.Max(most, Math.Abs(stray[j]));
            }
            if (last - i < longest)
            {
                double usual = Math.Max(1, Math.Max(Usual(i - Join - near), Usual(last + 1 + Join)));
                if (most > Stray * usual && !ComesAgain(stray, i, last + 1, rate))
                {
                    gaps.Add((i, last + 1));
                    if (most > Loud * usual)
                        loud.Add(i);
                }
            }
            i = last;

            // How far off it is around here, against the whole window.
            double Usual(int from)
            {
                from = Math.Clamp(from, 0, stray.Length - near);
                for (int j = 0; j < near; j++)
                    around[j] = Math.Abs(stray[from + j]);
                Array.Sort(around);
                return 1.4826 * around[near / 2];
            }
        }

        // Gaps nearer each other than the prediction reaches are filled together.
        var groups = new List<(int From, int To)>();
        for (int g = 0; g < gaps.Count;)
        {
            int to = g + 1;
            while (to < gaps.Count && gaps[to].From - gaps[to - 1].To < Order && gaps[to].To - gaps[g].From < longest * 2)
                to++;
            groups.Add((g, to));
            g = to;
        }
        Parallel.ForEach(groups, new ParallelOptions { CancellationToken = stop }, group =>
        {
            int first = gaps[group.From].From, last = gaps[group.To - 1].To;
            if (models[Math.Min(blocks - 1, (first + last) / 2 / hop)] is not { } model || first < Order || last + Order > sound.Length)
                return;
            var damaged = new List<int>();
            for (int g = group.From; g < group.To; g++)
                for (int i = gaps[g].From; i < gaps[g].To; i++)
                    damaged.Add(i);
            Fill(sound, fixedSound, damaged, model);
        });

        double alone = 0.015 * rate;
        int heard = 0;
        for (int i = 0; i < loud.Count; i++)
        {
            if ((i == 0 || loud[i] - loud[i - 1] > alone) && (i == loud.Count - 1 || loud[i + 1] - loud[i] > alone))
                heard++;
        }
        return (fixedSound, heard / ((double)sound.Length / rate));
    }

    /// <summary>
    /// Whether a stray is one pulse of a note: a trumpet's or a voice's come as sharp as clicks,
    /// but the next has the same shape, one turn of the pitch away.
    /// </summary>
    private static bool ComesAgain(float[] stray, int from, int to, int rate)
    {
        int margin = rate / 4000, nearest = rate / 1200, farthest = (int)(LongestTurnSeconds * rate);
        from = Math.Max(0, from - margin);
        to = Math.Min(stray.Length, to + margin);
        var pulse = stray.AsSpan(from, to - from);
        float strength = Dot(pulse, pulse);
        for (int lag = Math.Max(nearest, pulse.Length); lag <= farthest; lag++)
        {
            if (from >= lag && Alike(pulse, stray.AsSpan(from - lag, pulse.Length)) && AroundToo(-lag))
                return true;
            if (to + lag <= stray.Length && Alike(pulse, stray.AsSpan(from + lag, pulse.Length)) && AroundToo(lag))
                return true;
        }
        return false;

        // Two clicks can be alike by chance; in a note, everything around them is too.
        bool AroundToo(int lag)
        {
            int start = Math.Max(0, Math.Max(-lag, from - farthest)), end = Math.Min(stray.Length - Math.Max(0, lag), to + farthest);
            if (start >= from || end <= to)
                return false;
            float shared = Of(start, from, lag) + Of(to, end, lag);
            float here = Of(start, from, 0) + Of(to, end, 0);
            float there = Dot(stray.AsSpan(start + lag, from - start), stray.AsSpan(start + lag, from - start)) + Dot(stray.AsSpan(to + lag, end - to), stray.AsSpan(to + lag, end - to));
            return shared > AroundAlike * Math.Sqrt((double)here * there);
        }

        float Of(int start, int end, int lag) => Dot(stray.AsSpan(start, end - start), stray.AsSpan(start + lag, end - start));

        bool Alike(ReadOnlySpan<float> one, ReadOnlySpan<float> other)
        {
            float shared = Dot(one, other);
            float its = Dot(other, other);
            return its > strength / 10 && its < strength * 10 && shared > PulsesAlike * Math.Sqrt((double)strength * its);
        }
    }

    /// <summary>
    /// The prediction error filter of a tapered window (Levinson and Durbin), the newest sample's
    /// weight last. Null for silence.
    /// </summary>
    private static float[]? Predictor(float[] window)
    {
        var like = new double[Order + 1];
        for (int lag = 0; lag <= Order; lag++)
            like[lag] = Dot(window.AsSpan(lag), window.AsSpan(0, window.Length - lag));
        if (like[0] < 1e-7 * window.Length)
            return null;
        like[0] *= 1 + 1e-6;   // a floor 60 dB down: a steady tone alone would make it unstable
        var a = new double[Order + 1];
        var was = new double[Order + 1];
        a[0] = 1;
        double left = like[0];
        for (int m = 1; m <= Order; m++)
        {
            double sum = like[m];
            for (int k = 1; k < m; k++)
                sum += a[k] * like[m - k];
            double turn = -sum / left;
            Array.Copy(a, was, m);
            for (int k = 1; k < m; k++)
                a[k] = was[k] + turn * was[m - k];
            a[m] = turn;
            left *= 1 - turn * turn;
            if (left <= 0)
                return null;
        }
        var filter = new float[Order + 1];
        for (int k = 0; k <= Order; k++)
            filter[Order - k] = (float)a[k];
        return filter;
    }

    /// <summary>Fills in the damaged samples with those the filter misses least, given the good ones around them.</summary>
    private static void Fill(float[] sound, float[] to, List<int> damaged, float[] filter)
    {
        int n = damaged.Count;
        var own = new double[Order + 1];
        for (int lag = 0; lag <= Order; lag++)
            for (int k = lag; k <= Order; k++)
                own[lag] += (double)filter[k] * filter[k - lag];
        var unknown = damaged.ToHashSet();
        var matrix = new double[n, n];
        var x = new double[n];
        for (int i = 0; i < n; i++)
        {
            for (int j = 0; j <= i; j++)
            {
                int apart = damaged[i] - damaged[j];
                matrix[i, j] = apart <= Order ? own[apart] : 0;
            }
            for (int lag = -Order; lag <= Order; lag++)
            {
                int at = damaged[i] + lag;
                if (at >= 0 && at < sound.Length && !unknown.Contains(at))
                    x[i] -= own[Math.Abs(lag)] * sound[at];
            }
        }
        // Cholesky: the matrix is symmetric and positive.
        for (int i = 0; i < n; i++)
        {
            for (int j = 0; j <= i; j++)
            {
                double sum = matrix[i, j];
                for (int k = 0; k < j; k++)
                    sum -= matrix[i, k] * matrix[j, k];
                if (i != j)
                    matrix[i, j] = sum / matrix[j, j];
                else if (sum <= 1e-12)
                    return;   // nothing to go on: left as it was
                else
                    matrix[i, i] = Math.Sqrt(sum);
            }
        }
        for (int i = 0; i < n; i++)
        {
            for (int k = 0; k < i; k++)
                x[i] -= matrix[i, k] * x[k];
            x[i] /= matrix[i, i];
        }
        for (int i = n - 1; i >= 0; i--)
        {
            for (int k = i + 1; k < n; k++)
                x[i] -= matrix[k, i] * x[k];
            x[i] /= matrix[i, i];
        }
        for (int i = 0; i < n; i++)
            to[damaged[i]] = (float)Math.Clamp(x[i], -1, 1);
    }

    private static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var sum = Vector<float>.Zero;
        int i = 0;
        for (; i <= a.Length - Vector<float>.Count; i += Vector<float>.Count)
            sum += new Vector<float>(a[i..]) * new Vector<float>(b[i..]);
        float total = Vector.Sum(sum);
        for (; i < a.Length; i++)
            total += a[i] * b[i];
        return total;
    }
}
