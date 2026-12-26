namespace GZCrate.App;

/// <summary>
/// What's heard while comparing a song with its cleaned copy (#275): one or the other, always at
/// the same moment of the song, with a short fade from one to the other so the change itself
/// isn't a click. A copy cleaned anew at another strength is faded to as well.
/// </summary>
internal sealed class CompareMix(int rate)
{
    private readonly int _fade = rate / 50;   // 20 ms
    private Recording? _heard, _next;
    private int _faded;
    private volatile Recording? _wanted;

    /// <summary>What's to be heard from now on.</summary>
    public Recording? Wanted
    {
        get => _wanted;
        set => _wanted = value;
    }

    /// <summary>The next sample of the song to hear.</summary>
    public int At { get; set; }

    /// <summary>The next moments of the song, left and right in turn. How many samples (of both sides) there were left.</summary>
    public int Fill(Span<float> stereo)
    {
        int count = 0;
        for (; count < stereo.Length / 2; count++, At++)
        {
            if (_next is null && !ReferenceEquals(_wanted, _heard))
                (_next, _faded) = (_wanted, 0);
            if (_next is null ? _heard is null || At >= _heard.Samples : At >= _next.Samples)
                break;
            float left = Of(_heard, 0), right = Of(_heard, 1);
            if (_next is not null)
            {
                float part = ++_faded / (float)_fade;
                left += (Of(_next, 0) - left) * part;
                right += (Of(_next, 1) - right) * part;
                if (_faded >= _fade)
                    (_heard, _next) = (_next, null);
            }
            stereo[count * 2] = left;
            stereo[count * 2 + 1] = right;
        }
        return count;
    }

    private float Of(Recording? sound, int side) =>
        sound is null || At >= sound.Samples ? 0 : sound.Channels[Math.Min(side, sound.Channels.Length - 1)][At];
}
