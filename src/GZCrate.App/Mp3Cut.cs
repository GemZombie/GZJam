using System.Buffers.Binary;
using System.Text;

namespace GZCrate.App;

/// <summary>
/// Cuts an MP3 without encoding it again (#590). An MP3 is a row of short frames, 1/40 of a second
/// each: the ones before the start and after the end are left out, and the others stay as they are,
/// byte for byte. Three things make that come out exactly:
/// <list type="bullet">
/// <item>A frame's sound may begin in the bytes of the frames before it (the "bit reservoir"). Those
/// bytes go into a silent frame put first, with a frame or two before the start, which the decoder needs to warm up.</item>
/// <item>The header every encoder writes since LAME says how many samples to skip at both ends, so
/// the song starts and ends to the sample, not to the frame. Players that don't know it start a hair early.</item>
/// <item>Each half frame has its own volume. A fade turns those down, in steps of 1.5 dB that the
/// frames' overlap smooths; nothing else of the frame changes. An end that's cut fades for a moment, so it doesn't click.</item>
/// </list>
/// What comes out is decoded, and compared with the song, before it's used (<see cref="Make"/>).
/// </summary>
internal sealed class Mp3Cut
{
    /// <summary>How late a decoder's sound comes out, in samples: every MP3 player skips this too.</summary>
    private const int DecoderDelay = 529;

    /// <summary>The most samples the header can say to skip (12 bits).</summary>
    private const int MostSkipped = 4095;

    private static readonly int[] s_bitrates1 = [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320];
    private static readonly int[] s_bitrates2 = [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160];
    private static readonly int[] s_rates = [44100, 48000, 32000];

    /// <summary>One frame: where it is, and what its first four bytes say.</summary>
    private readonly record struct Frame(int At, uint Header)
    {
        public bool IsMpeg1 => (Header >> 19 & 3) == 3;
        public bool HasCrc => (Header >> 16 & 1) == 0;
        public int Bitrate => (int)(Header >> 12 & 15);
        public int Rate => s_rates[Header >> 10 & 3] >> ((Header >> 19 & 3) switch { 3 => 0, 2 => 1, _ => 2 });
        public int Channels => (Header >> 6 & 3) == 3 ? 1 : 2;
        public int Samples => IsMpeg1 ? 1152 : 576;
        public int Granules => IsMpeg1 ? 2 : 1;
        public int SideLength => IsMpeg1 ? Channels == 1 ? 17 : 32 : Channels == 1 ? 9 : 17;
        public int Side => At + (HasCrc ? 6 : 4);
        public int Main => Side + SideLength;
        public int Length => (IsMpeg1 ? 144 : 72) * (IsMpeg1 ? s_bitrates1 : s_bitrates2)[Bitrate] * 1000 / Rate + (int)(Header >> 9 & 1);
        public int End => At + Length;

        /// <summary>An MPEG layer III frame with a bitrate that's said.</summary>
        public static bool IsOne(uint header) => header >> 21 == 0x7FF && (header >> 19 & 3) != 1 && (header >> 17 & 3) == 1
            && (header >> 12 & 15) is not (0 or 15) && (header >> 10 & 3) != 3;

        /// <summary>A frame of the same sound: the same version, rate and channels.</summary>
        public bool IsLike(uint other) => IsOne(other) && (other & 0xFFFE0C00) == (Header & 0xFFFE0C00) && (other >> 6 & 3) == 3 == (Channels == 1);
    }

    private readonly byte[] _file;
    private readonly List<Frame> _frames = [];   // the sound's, without the header frame
    private readonly int _start, _tail;          // where the first of them is, and where the tags after them are
    private readonly byte[]? _lame;              // what the encoder says of itself, if it does
    private readonly bool _isXing;

    private Mp3Cut(byte[] file)
    {
        _file = file;
        _start = FirstFrame(file);
        int at = _start;
        var first = new Frame(at, Header(at));
        while (at + 4 <= file.Length && first.IsLike(Header(at)))
        {
            var frame = new Frame(at, Header(at));
            if (frame.End > file.Length)
                break;   // cut short: no sound comes from it
            _frames.Add(frame);
            at = frame.End;
        }
        _tail = Tail(file, _frames[^1].End);
        if (HeaderFrame(first) is { } info)
        {
            _frames.RemoveAt(0);
            _isXing = info.IsXing;
            _lame = info.Lame;
        }
        if (_frames.Count < 4)
            throw new SongReadException("there's too little sound in it");
    }

    private uint Header(int at) => BinaryPrimitives.ReadUInt32BigEndian(_file.AsSpan(at));

    /// <summary>Whether a file is an MP3 that can be cut so. Null: it is; else why not.</summary>
    public static string? WhyNot(byte[] file)
    {
        try
        {
            _ = new Mp3Cut(file);
            return null;
        }
        catch (SongReadException e)
        {
            return e.Message;
        }
    }

    // ───────────── What's in the file ─────────────

    /// <summary>The first frame, with three like it after it, past the tags in front.</summary>
    private static int FirstFrame(byte[] file)
    {
        int at = 0;
        while (Id3Length(file, at) is > 0 and var tag)
            at += tag;
        for (; at + 4 <= file.Length; at++)
        {
            if (file[at] != 0xFF)
                continue;
            int next = at;
            for (int row = 0; ; row++)
            {
                uint header = next + 4 <= file.Length ? BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(next)) : 0;
                if (!Frame.IsOne(header) || row > 0 && !new Frame(at, BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at))).IsLike(header))
                    break;
                if (row == 3)
                    return at;
                next = new Frame(next, header).End;
            }
        }
        throw new SongReadException("it isn't an MP3 GZCrate knows how to cut");
    }

    /// <summary>How long the ID3v2 tag here is; 0 if there's none.</summary>
    private static int Id3Length(byte[] file, int at)
    {
        if (at + 10 > file.Length || !file.AsSpan(at, 3).SequenceEqual("ID3"u8) || file.AsSpan(at + 6, 4).ContainsAnyExceptInRange((byte)0, (byte)127))
            return 0;
        int length = 10 + Synchsafe(file, at + 6) + ((file[at + 5] & 0x10) != 0 ? 10 : 0);
        return at + length <= file.Length ? length : 0;
    }

    private static int Synchsafe(byte[] bytes, int at) => bytes[at] << 21 | bytes[at + 1] << 14 | bytes[at + 2] << 7 | bytes[at + 3];

    /// <summary>
    /// Where the tags after the sound start (APE, Lyrics3, ID3v1), found from the file's end. What's between the
    /// sound and them is no sound: padding, or what a ripper left behind, which is let go.
    /// </summary>
    private static int Tail(byte[] file, int sound)
    {
        int at = file.Length;
        if (at - 128 >= sound && file.AsSpan(at - 128).StartsWith("TAG"u8))
            at -= 128;
        if (at - 15 >= sound && file.AsSpan(at - 9, 9).SequenceEqual("LYRICS200"u8) && int.TryParse(file.AsSpan(at - 15, 6), out int lyrics) && at - 15 - lyrics >= sound)
            at -= 15 + lyrics;
        if (at - 32 >= sound && file.AsSpan(at - 32).StartsWith("APETAGEX"u8))
        {
            int length = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(at - 20)) + (file[at - 9] >= 0x80 ? 32 : 0);
            if (length >= 32 && at - length >= sound)
                at -= length;
        }
        return at;
    }

    /// <summary>The first frame when it's no sound but a header (Xing's, LAME's or Fraunhofer's); null when it's sound.</summary>
    private (bool IsXing, byte[]? Lame)? HeaderFrame(Frame frame)
    {
        var all = _file.AsSpan(frame.At, frame.Length);
        if (all.Length > 40 && all[36..].StartsWith("VBRI"u8))
            return (true, null);
        foreach (int offset in (int[])[4 + frame.SideLength, 6 + frame.SideLength])
        {
            if (offset + 8 > all.Length || !all[offset..].StartsWith("Xing"u8) && !all[offset..].StartsWith("Info"u8))
                continue;
            bool isXing = all[offset] == 'X';
            int flags = BinaryPrimitives.ReadInt32BigEndian(all[(offset + 4)..]);
            int lame = offset + 8 + ((flags & 1) != 0 ? 4 : 0) + ((flags & 2) != 0 ? 4 : 0) + ((flags & 4) != 0 ? 100 : 0) + ((flags & 8) != 0 ? 4 : 0);
            return (isXing, lame + 36 <= all.Length && (all[lame..].StartsWith("LAME"u8) || all[lame..].StartsWith("Lav"u8)) ? all.Slice(lame, 36).ToArray() : null);
        }
        return null;
    }

    // ───────────── The cut ─────────────

    /// <summary>
    /// The MP3 with only the part of its sound from <paramref name="start"/> to <paramref name="end"/>
    /// (in samples), and its tags. What it plays is compared with the song, sample by sample, before it's
    /// given back. Throws <see cref="SongReadException"/> when it can't be cut so.
    /// </summary>
    /// <param name="song">What the MP3 plays, all of it.</param>
    /// <param name="fadeIn">How long it fades in, in samples; 0: only a moment, if the start is cut.</param>
    /// <param name="decode">Plays the new MP3, as <see cref="SongReader.Read"/> does.</param>
    public static byte[] Make(byte[] file, Recording song, int start, int end, int fadeIn, int fadeOut, Func<byte[], Recording> decode)
    {
        var mp3 = new Mp3Cut(file);
        if (mp3._frames[0].Rate != song.Rate || mp3._frames[0].Channels != song.Channels.Length)
            throw new SongReadException("its sound isn't what its frames say");
        // How many samples the player skips before the song's first: what the header says, or what players
        // take when it doesn't. One written by something odd is found by where the cut song turns out to start.
        int skipped = (mp3._lame is { } lame ? lame[21] << 4 | lame[22] >> 4 : 0) + DecoderDelay;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            byte[] cut = mp3.Cut(start, end, song.Samples, fadeIn, fadeOut, skipped);
            var plays = decode(cut);
            if (Matches(song, start, end, Fade(fadeIn, start > 0), Fade(fadeOut, end < song.Samples), plays))
                return cut;
            if (Late(song, start, plays) is not (not 0 and var late) || skipped + late < 0)
                break;
            skipped += late;
        }
        throw new SongReadException("what was cut didn't come out the same");

        int Fade(int fade, bool cutThere) => Math.Max(fade, cutThere ? song.Rate / 40 : 0);
    }

    /// <summary>How much later in the song than it should the cut starts, in samples, found at its loudest; 0 if it can't be told.</summary>
    private static int Late(Recording song, int start, Recording cut)
    {
        const int Look = 3000, Probe = 1500;
        var (was, now) = (song.Channels[0], cut.Channels[0]);
        int at = -1;
        double loudest = 0;
        for (int from = Look; from + Probe <= Math.Min(cut.Samples, was.Length - start - Look); from += Probe)
        {
            double power = 0;
            for (int i = from; i < from + Probe; i++)
                power += (double)now[i] * now[i];
            if (power > loudest)
                (at, loudest) = (from, power);
        }
        for (int late = -Look; at >= 0 && late <= Look; late++)
        {
            bool same = start + at - late >= 0;
            for (int i = at; same && i < at + Probe; i++)
                same = Math.Abs(now[i] - was[start + i - late]) < 1e-4f;
            if (same)
                return late;
        }
        return 0;
    }

    /// <summary>Whether what was cut plays just what was kept of the song, and no louder where it fades.</summary>
    internal static bool Matches(Recording song, int start, int end, int fadeIn, int fadeOut, Recording cut)
    {
        const float Same = 1e-4f;   // under what 16 bits hold
        const int Overlap = 2 * 1152;   // a fade's first and last frames reach into what's beside them
        int length = end - start;
        if (cut.Samples != length || cut.Rate != song.Rate || cut.Channels.Length != song.Channels.Length)
            return false;
        int from = fadeIn > 0 ? Math.Min(length, fadeIn + Overlap) : 0, to = fadeOut > 0 ? Math.Max(from, length - fadeOut - Overlap) : length;
        for (int c = 0; c < cut.Channels.Length; c++)
        {
            var was = song.Channels[c].AsSpan(start, length);
            var now = cut.Channels[c].AsSpan();
            for (int i = from; i < to; i++)
            {
                if (Math.Abs(was[i] - now[i]) > Same)
                    return false;
            }
            if (Power(now[..from]) > Power(was[..from]) * 1.5 + 1e-6 || Power(now[to..]) > Power(was[to..]) * 1.5 + 1e-6)
                return false;
        }
        return true;

        static double Power(ReadOnlySpan<float> sound)
        {
            double sum = 0;
            foreach (float s in sound)
                sum += (double)s * s;
            return sound.IsEmpty ? 0 : sum / sound.Length;
        }
    }

    /// <summary>
    /// The file with only a part of its sound, and its tags. Throws <see cref="SongReadException"/> when it can't be cut so.
    /// </summary>
    /// <param name="start">The first sample kept, as the song is decoded.</param>
    /// <param name="end">The first after the last kept.</param>
    /// <param name="samples">How long the song is.</param>
    /// <param name="fadeIn">How long it fades in, in samples; 0: only a moment, if the start is cut.</param>
    /// <param name="skipped">How many samples the player skips before the song's first.</param>
    private byte[] Cut(int start, int end, int samples, int fadeIn, int fadeOut, int skipped)
    {
        var sound = _frames[0];
        int each = sound.Samples, rawStart = skipped + start, rawEnd = skipped + end;
        int warm = sound.IsMpeg1 ? 1 : 2;
        int first = Math.Clamp(rawStart / each - warm, 0, _frames.Count - 1), last = Math.Clamp((rawEnd - 1) / each, first, _frames.Count - 1);
        if (rawEnd > _frames.Count * each + DecoderDelay)
            throw new SongReadException("its sound is damaged near the end: crop it before that");
        int reservoir = MainDataBegin(_frames[first]);
        int skip = rawStart - first * each - DecoderDelay;
        bool leads = first > 0 && reservoir > 0 || skip < 0;
        if (leads)
            skip += each;
        int frames = last - first + 1 + (leads ? 1 : 0), pad = Math.Max(0, frames * each - skip - (end - start));
        if (skip is < 0 or > MostSkipped || pad > MostSkipped)
            throw new SongReadException("it can't be cut there");

        using var to = new MemoryStream(_file.Length);
        to.Write(WithoutTimes(_file.AsSpan(0, _start).ToArray()));
        int header = (int)to.Position;
        byte[] info = InfoFrame(sound, frames, skip, pad, first, last);
        to.Write(info);
        var places = new List<int>(frames);
        if (leads)
        {
            places.Add((int)to.Position - header);
            to.Write(SilentFrame(_frames[first], reservoir, first));
        }
        // An end that's cut fades for a moment: the frames overlap, so a fortieth of a second is the least there is.
        int least = sound.Rate / 40;
        double fadesIn = Math.Max(fadeIn, start > 0 ? least : 0), fadesOut = Math.Max(fadeOut, end < samples ? least : 0);
        for (int i = first; i <= last; i++)
        {
            places.Add((int)to.Position - header);
            var frame = _frames[i];
            byte[] bytes = _file.AsSpan(frame.At, frame.Length).ToArray();
            bool turned = false;
            for (int g = 0; g < frame.Granules; g++)
            {
                // Where in the kept part the middle of what this half frame sounds like is.
                double middle = (double)i * each + g * 576 + 576 + 240 - rawStart;
                double level = SongFade.At(middle, end - start, fadesIn, fadesOut);
                if (level < 1)
                    turned |= TurnDown(bytes, frame, g, level <= 0.0001 ? 255 : (int)Math.Round(-4 * Math.Log2(level)));
            }
            if (turned && frame.HasCrc)
                BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(4), FrameCrc(bytes, frame.SideLength));
            to.Write(bytes);
        }
        int length = (int)to.Position - header;
        to.Write(_file.AsSpan(_tail));   // the tags after it
        byte[] all = to.ToArray();
        FinishInfo(all.AsSpan(header, length), info.Length, sound, places);
        return all;
    }

    /// <summary>How many bytes of a frame's sound are in the frames before it.</summary>
    private int MainDataBegin(Frame frame) => frame.IsMpeg1 ? _file[frame.Side] << 1 | _file[frame.Side + 1] >> 7 : _file[frame.Side];

    /// <summary>Turns half a frame down by this many steps of 1.5 dB, each channel's; whether that changed it.</summary>
    private static bool TurnDown(byte[] bytes, Frame frame, int granule, int steps)
    {
        if (steps <= 0)
            return false;
        int side = frame.Side - frame.At, one = frame.IsMpeg1 ? 59 : 63;
        int head = (frame.IsMpeg1, frame.Channels) switch { (true, 1) => 18, (true, _) => 20, (false, 1) => 9, _ => 10 };
        for (int c = 0; c < frame.Channels; c++)
        {
            int bit = head + (granule * frame.Channels + c) * one + 21, at = side + bit / 8, shift = 8 - bit % 8;
            int two = bytes[at] << 8 | bytes[at + 1], gain = two >> shift & 255;
            two = two & ~(255 << shift) | Math.Max(0, gain - steps) << shift;
            (bytes[at], bytes[at + 1]) = ((byte)(two >> 8), (byte)two);
        }
        return true;
    }

    /// <summary>The check of a frame that has one: of half its header, and what says how to decode it.</summary>
    private static ushort FrameCrc(byte[] frame, int side)
    {
        uint crc = 0xFFFF;
        foreach (byte b in (byte[])[frame[2], frame[3], .. frame.AsSpan(6, side)])
        {
            crc ^= (uint)b << 8;
            for (int i = 0; i < 8; i++)
                crc = (crc & 0x8000) != 0 ? crc << 1 ^ 0x8005 : crc << 1;
        }
        return (ushort)crc;
    }

    /// <summary>A frame of silence that ends in the bytes the next one's sound begins with.</summary>
    private byte[] SilentFrame(Frame next, int reservoir, int index)
    {
        uint plain = next.Header & 0xFFFF0DFF | 0x10000;   // no check, no padding, no bitrate yet
        var frame = Enumerable.Range(0, 14).Select(i => new Frame(0, plain | (uint)(i == 0 ? next.Bitrate : i) << 12))
            .First(f => f.Bitrate == 14 || f.Length - 4 - f.SideLength >= reservoir);
        byte[] bytes = new byte[frame.Length];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, frame.Header);
        for (int left = reservoir, i = index - 1; left > 0 && i >= 0; i--)
        {
            var before = _file.AsSpan(_frames[i].Main, Math.Max(0, _frames[i].End - _frames[i].Main));
            int take = Math.Min(left, before.Length);
            before[^take..].CopyTo(bytes.AsSpan(bytes.Length - (reservoir - left) - take));
            left -= take;
        }
        return bytes;
    }

    // ───────────── Its header ─────────────

    /// <summary>The frame that says how long the song is, where to seek, and what to skip at its ends.</summary>
    private byte[] InfoFrame(Frame sound, int frames, int skip, int pad, int first, int last)
    {
        bool same = Enumerable.Range(first, last - first + 1).All(i => _frames[i].Bitrate == _frames[first].Bitrate);
        int needs = 4 + sound.SideLength + 120 + 36;
        uint plain = sound.Header & 0xFFFF0DFF | 0x10000;
        var frame = Enumerable.Range(0, 15).Select(i => new Frame(0, plain | (uint)(i == 0 ? sound.Bitrate : i) << 12)).First(f => f.Bitrate == 14 || f.Length >= needs);
        byte[] bytes = new byte[frame.Length];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, frame.Header);
        var info = bytes.AsSpan(4 + sound.SideLength);
        (_isXing || !same ? "Xing"u8 : "Info"u8).CopyTo(info);
        BinaryPrimitives.WriteInt32BigEndian(info[4..], 15);
        BinaryPrimitives.WriteInt32BigEndian(info[8..], frames);
        var lame = info[120..];
        if (_lame is not null)
            _lame.CopyTo(lame);
        else
            "LAME"u8.CopyTo(lame);   // players look for the name before they read what to skip
        lame[21] = (byte)(skip >> 4);
        lame[22] = (byte)(skip << 4 | pad >> 8);
        lame[23] = (byte)pad;
        return bytes;
    }

    /// <summary>What's only known once all of it is there: its length, where to seek, and the checks.</summary>
    private static void FinishInfo(Span<byte> all, int infoLength, Frame sound, List<int> places)
    {
        var info = all[(4 + sound.SideLength)..];
        BinaryPrimitives.WriteInt32BigEndian(info[12..], all.Length);
        for (int i = 0; i < 100; i++)
            info[16 + i] = (byte)Math.Min(255, 256L * places[i * places.Count / 100] / all.Length);
        var lame = info[120..];
        BinaryPrimitives.WriteInt32BigEndian(lame[28..], all.Length);
        BinaryPrimitives.WriteUInt16BigEndian(lame[32..], LameCrc(all[infoLength..]));
        BinaryPrimitives.WriteUInt16BigEndian(lame[34..], LameCrc(all[..(4 + sound.SideLength + 120 + 34)]));
    }

    private static ushort LameCrc(ReadOnlySpan<byte> bytes)
    {
        uint crc = 0;
        foreach (byte b in bytes)
        {
            crc ^= b;
            for (int i = 0; i < 8; i++)
                crc = (crc & 1) != 0 ? crc >> 1 ^ 0xA001 : crc >> 1;
        }
        return (ushort)crc;
    }

    /// <summary>
    /// The tags in front, without what's no longer so: how long the song is (TLEN), where its frames
    /// are (MLLT), and iTunes' note of what to skip (iTunSMPB). Everything else stays, byte for byte.
    /// </summary>
    internal static byte[] WithoutTimes(byte[] tags)
    {
        for (int tag = 0; Id3Length(tags, tag) is > 0 and var length; tag += length)
        {
            int version = tags[tag + 3], flags = tags[tag + 5];
            if (version is < 2 or > 4 || (flags & 0xD0) != 0)
                continue;   // written in a way few programs do (unsynchronized, extended, with a footer): left alone
            int idLength = version == 2 ? 3 : 4, head = version == 2 ? 6 : 10, at = tag + 10, end = tag + length;
            while (at + head <= end && tags[at] != 0)
            {
                int size = version switch
                {
                    2 => tags[at + 3] << 16 | tags[at + 4] << 8 | tags[at + 5],
                    3 => BinaryPrimitives.ReadInt32BigEndian(tags.AsSpan(at + 4)),
                    _ => Synchsafe(tags, at + 4),
                };
                if (size < 0 || size > end - at - head)
                    break;
                string id = Encoding.ASCII.GetString(tags, at, idLength);
                bool goes = id is "TLEN" or "TLE" or "MLLT" or "MLL"
                    || id is "COMM" or "COM" && Encoding.ASCII.GetString(tags.AsSpan(at + head, size).ToArray().Where(b => b != 0).ToArray()).Contains("iTunSMPB", StringComparison.Ordinal);
                if (!goes)
                {
                    at += head + size;
                    continue;
                }
                tags.AsSpan((at + head + size)..end).CopyTo(tags.AsSpan(at));
                tags.AsSpan(end - head - size, head + size).Clear();   // padding, so the tag is as long as it was
            }
        }
        return tags;
    }
}
