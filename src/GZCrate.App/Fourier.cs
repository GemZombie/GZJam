namespace GZCrate.App;

/// <summary>
/// The Fourier transform of a power of two of complex numbers, in place. Thread-safe: its tables
/// are only read.
/// </summary>
internal sealed class Fourier
{
    private readonly int[] _swap;
    private readonly float[] _cos, _sin;

    public Fourier(int size)
    {
        if (size < 2 || (size & (size - 1)) != 0)
            throw new ArgumentOutOfRangeException(nameof(size), "a power of two");
        Size = size;
        _swap = new int[size];
        int bits = System.Numerics.BitOperations.Log2((uint)size);
        for (int i = 0; i < size; i++)
            _swap[i] = (_swap[i >> 1] >> 1) | ((i & 1) << (bits - 1));
        // Each step's own turns, one after another, so the inner loop reads them in order.
        _cos = new float[size];
        _sin = new float[size];
        for (int half = 1; half < size; half <<= 1)
        {
            for (int k = 0; k < half; k++)
            {
                double angle = -Math.PI * k / half;
                _cos[half + k] = (float)Math.Cos(angle);
                _sin[half + k] = (float)Math.Sin(angle);
            }
        }
    }

    public int Size { get; }

    public void Forward(float[] re, float[] im)
    {
        for (int i = 0; i < Size; i++)
        {
            int j = _swap[i];
            if (j > i)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }
        for (int half = 1; half < Size; half <<= 1)
        {
            for (int start = 0; start < Size; start += half * 2)
            {
                var aRe = re.AsSpan(start, half);
                var aIm = im.AsSpan(start, half);
                var bRe = re.AsSpan(start + half, half);
                var bIm = im.AsSpan(start + half, half);
                var cos = _cos.AsSpan(half, half);
                var sin = _sin.AsSpan(half, half);
                for (int k = 0; k < aRe.Length; k++)
                {
                    float tRe = bRe[k] * cos[k] - bIm[k] * sin[k], tIm = bRe[k] * sin[k] + bIm[k] * cos[k];
                    bRe[k] = aRe[k] - tRe;
                    bIm[k] = aIm[k] - tIm;
                    aRe[k] += tRe;
                    aIm[k] += tIm;
                }
            }
        }
    }

    /// <summary>Back again, already divided by <see cref="Size"/>.</summary>
    public void Inverse(float[] re, float[] im)
    {
        Forward(im, re);   // swapping the two parts turns it the other way
        float scale = 1f / Size;
        for (int i = 0; i < Size; i++)
        {
            re[i] *= scale;
            im[i] *= scale;
        }
    }
}
