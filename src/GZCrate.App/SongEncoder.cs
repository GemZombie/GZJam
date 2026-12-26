using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace GZCrate.App;

/// <summary>What a CD's songs are saved as.</summary>
internal enum RipFormat
{
    /// <summary>Exactly what's on the CD, about half its size.</summary>
    Flac,

    /// <summary>The best MP3 there is, a quarter of the CD's size.</summary>
    Mp3320,

    /// <summary>MP3 that uses as much as each moment needs (LAME's V0), a little smaller.</summary>
    Mp3V0,
}

internal static class RipFormats
{
    public static string Extension(this RipFormat format) => format == RipFormat.Flac ? ".flac" : ".mp3";

    /// <summary>The kind of file, as TagLib# is told it (the file is still named .partial).</summary>
    public static string MimeType(this RipFormat format) => format == RipFormat.Flac ? "taglib/flac" : "taglib/mp3";

    /// <summary>The most a second of sound takes, in bytes: to see there's room first.</summary>
    public static long BytesPerSecond(this RipFormat format, int rate = 44100) => format == RipFormat.Flac ? rate * 4 : 40_000;
}

/// <summary>
/// Writes 16-bit sound (a CD's, a recording's, or a cleaned song's) as a FLAC or MP3 file, with BASSenc's encoders
/// (libFLAC and LAME). They hand back what to write, and GZCrate writes it, so a full or unplugged
/// drive is known as itself.
/// </summary>
internal sealed unsafe class SongEncoder : IDisposable
{
    private readonly Stream _to;
    private readonly GCHandle _self;
    private int _channel, _encoder;
    private Exception? _failed;
    private bool _closed;

    /// <param name="to">Where the file goes; the encoder goes back to its start to finish it.</param>
    /// <param name="samples">How long the song is, so a FLAC file can be sought in quickly.</param>
    /// <param name="rate">Samples a second: a CD's unless said.</param>
    /// <param name="channels">1 or 2.</param>
    public SongEncoder(RipFormat format, Stream to, long samples, int rate = 44100, int channels = 2)
    {
        _to = to;
        _self = GCHandle.Alloc(this);
        try
        {
            if (!Bass.Start())
                throw new InvalidOperationException("BASS isn't here");
            Bass.BASS_Encode_GetVersion();   // loaded first: the two encoders need it
            _channel = Bass.BASS_StreamCreate(rate, channels, Bass.Decode, 0, 0);   // never played: only says what the sound is like
            nint user = GCHandle.ToIntPtr(_self);
            // FLAC: small, and each block decoded again and compared as it's made (-V).
            _encoder = _channel == 0 ? 0 : format switch
            {
                RipFormat.Flac => Bass.BASS_Encode_FLAC_Start(_channel, string.Create(CultureInfo.InvariantCulture, $"-8 -V --until={samples}"), 0, &OnEncoded, user),
                RipFormat.Mp3320 => Bass.BASS_Encode_MP3_Start(_channel, "-b 320", 0, &OnEncoded, user),
                _ => Bass.BASS_Encode_MP3_Start(_channel, "-V 0", 0, &OnEncoded, user),
            };
            if (_encoder == 0)
                throw new InvalidOperationException($"the encoder didn't start (error {Bass.BASS_ErrorGetCode()})");
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            Dispose();
            throw new InvalidOperationException("the encoder isn't here", e);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void OnEncoded(int encoder, int channel, byte* data, int length, long offset, nint user)
    {
        if (GCHandle.FromIntPtr(user).Target is not SongEncoder self || self._failed is not null)
            return;
        try
        {
            if (self._to.Position != offset)
                self._to.Position = offset;
            self._to.Write(new ReadOnlySpan<byte>(data, length));
        }
        catch (Exception e)   // never through BASS
        {
            self._failed = e;
        }
    }

    /// <summary>Encodes <paramref name="length"/> bytes of sound. Throws <see cref="IOException"/> when the file can't be written.</summary>
    public void Write(byte[] sound, int length)
    {
        bool taken;
        fixed (byte* data = sound)
            taken = Bass.BASS_Encode_Write(_encoder, data, length);
        ThrowIfFailed();
        if (!taken)
            throw new InvalidOperationException($"the encoder stopped (error {Bass.BASS_ErrorGetCode()})");
    }

    /// <summary>Writes the rest, and the file's header as it now is.</summary>
    public void Finish()
    {
        int encoder = _encoder;
        _encoder = 0;
        bool finished = Bass.BASS_Encode_Stop(encoder);
        ThrowIfFailed();
        if (!finished)
            throw new InvalidOperationException("the encoder didn't finish");
        _to.Flush();
    }

    private void ThrowIfFailed()
    {
        if (_failed is { } e)
            throw e is IOException ? e : new IOException(e.Message, e);
    }

    public void Dispose()
    {
        if (_closed)
            return;
        _closed = true;
        if (_encoder != 0)
            Bass.BASS_Encode_Stop(_encoder);
        if (_channel != 0)
            Bass.BASS_StreamFree(_channel);
        _self.Free();
    }
}
