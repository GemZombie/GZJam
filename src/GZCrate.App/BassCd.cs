using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace GZCrate.App;

/// <summary>The CD drives on Windows and Linux, read by BASSCD.</summary>
internal sealed class BassCdDrives : ICdDrives
{
    private int _found;
    private long _lookedAgain;

    public IReadOnlyList<ICdDrive> Find()
    {
        if (!Bass.Start())
            return [];
        try
        {
            var drives = List();
            // BASSCD looks for drives once: with none, look again now and then for a USB one plugged in since.
            if (drives.Count == 0 && (_found > 0 || Environment.TickCount64 - _lookedAgain > 10_000))
            {
                _lookedAgain = Environment.TickCount64;
                Bass.BASS_CD_SetInterface(0);
                drives = List();
            }
            _found = drives.Count;
            return drives;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return [];
        }
    }

    private static List<ICdDrive> List()
    {
        var drives = new List<ICdDrive>();
        while (drives.Count < 26 && Bass.BASS_CD_GetInfo(drives.Count, out var info))
            drives.Add(new BassCdDrive(drives.Count, info));
        return drives;
    }
}

/// <summary>One drive, by BASSCD's number for it.</summary>
internal sealed unsafe class BassCdDrive(int drive, Bass.CdInfo info) : ICdDrive
{
    private readonly bool _c2 = (info.Flags & Bass.CanReadC2) != 0;
    private readonly bool _cdText = info.CdText != 0;

    public string Name { get; } = OperatingSystem.IsWindows() && info.Letter is >= 0 and < 26 ? $"Audio CD ({(char)('A' + info.Letter)}:)" : "Audio CD";

    public CdContents? Read()
    {
        if (!Bass.BASS_CD_IsReady(drive))
            return null;
        // On Linux, BASSCD 2.4.8 crashes working out the tracks' positions in frames: it takes the size
        // for one with its bytes the other way round, and writes far past the end. As times, it doesn't.
        bool times = OperatingSystem.IsLinux();
        byte* toc = stackalloc byte[TocBytes];
        if (!Bass.BASS_CD_GetTOC(drive, times ? Bass.TocTimes : 0, toc))
            return null;
        var (starts, end) = TracksOf(new ReadOnlySpan<byte>(toc, TocBytes), times);
        var contents = CdContents.Of(starts, end, _cdText ? ReadText() : null);
        return contents.Songs.Count > 0 ? contents : null;
    }

    internal const int TocBytes = 4 + 100 * 8;

    /// <summary>
    /// The table of contents: two bytes of size (not to be trusted on Linux), the first and last track,
    /// then 8 bytes for each track, and for the disc's end (170) last. Where each starts is in frames,
    /// or as hours, minutes, seconds and frames, which count from two seconds before the first.
    /// </summary>
    internal static (List<(int Number, int Start, bool IsAudio)> Starts, int End) TracksOf(ReadOnlySpan<byte> toc, bool times)
    {
        var starts = new List<(int, int, bool)>();
        for (int at = 4; at + 8 <= toc.Length; at += 8)
        {
            var entry = toc.Slice(at, 8);
            int start = times ? ((entry[4] * 60 + entry[5]) * 60 + entry[6]) * 75 + entry[7] - 150 : MemoryMarshal.Read<int>(entry[4..]);
            if (entry[2] == 170)
                return (starts, start);
            if (entry[2] is >= 1 and <= 99)
                starts.Add((entry[2], start, (entry[1] & Bass.DataTrack) == 0));
        }
        return ([], 0);   // no end: not a disc to go by
    }

    /// <summary>The CD-Text: strings one after another, an empty one last.</summary>
    private CdText? ReadText()
    {
        byte* text = Bass.BASS_CD_GetID(drive, Bass.CdTextId);
        if (text == null)
            return null;
        var lines = new List<string>();
        while (*text != 0)
        {
            var line = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(text);
            lines.Add(TextOf(line));
            text += line.Length + 1;
        }
        return CdText.Of(lines);
    }

    /// <summary>CD-Text is Latin-1 by the book, but some discs hold UTF-8.</summary>
    internal static string TextOf(ReadOnlySpan<byte> text)
    {
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(text);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(text);
        }
    }

    public ICdTrackReader Open(CdTrack track)
    {
        // BASSCD counts from the disc's first track, data tracks too.
        int first = Read()?.Tracks[0].Number ?? throw new CdReadException("the CD isn't in the drive");
        int stream = Bass.BASS_CD_StreamCreate(drive, track.Number - first, Bass.Decode | (_c2 ? Bass.C2Errors : 0));
        bool c2 = _c2 && stream != 0;
        if (stream == 0 && _c2)
            stream = Bass.BASS_CD_StreamCreate(drive, track.Number - first, Bass.Decode);   // it says it can, but won't
        if (stream == 0)
            throw new CdReadException($"the drive can't read it (error {Bass.BASS_ErrorGetCode()})");
        return new Reader(drive, stream, track, c2);
    }

    public void Release() => Bass.BASS_CD_Release(drive);

    public void Eject()
    {
        if (OperatingSystem.IsLinux())
        {
            Release();
            LinuxCd.Eject(drive);
            return;
        }
        Bass.BASS_CD_Door(drive, Bass.DoorOpen);
        Release();
    }

    /// <summary>
    /// Reads a track. BASSCD reads ahead on its own thread, so no data yet isn't the end: the end is
    /// when the stream has stopped.
    /// </summary>
    private sealed class Reader : ICdTrackReader
    {
        private const int C2Bytes = 296;
        private const int C2Any = 294;   // after a bit for each byte of sound: all of them put together
        private static readonly TimeSpan Patience = TimeSpan.FromSeconds(90);   // a scratch tried again, slower each time

        private readonly int _drive, _stream, _frame;
        private readonly byte[] _raw;
        private readonly GCHandle _self;
        private long _left;
        private int _unreadable;
        private bool _closed;

        public Reader(int drive, int stream, CdTrack track, bool c2)
        {
            _drive = drive;
            _stream = stream;
            _frame = CdTrack.BytesPerFrame + (c2 ? C2Bytes : 0);
            _raw = new byte[_frame * 32];
            _left = track.Frames;
            _self = GCHandle.Alloc(this);
            Bass.BASS_ChannelSetSync(stream, Bass.CdErrorSync | Bass.Mixtime, 0, &OnError, GCHandle.ToIntPtr(_self));
        }

        public int Unreadable => Volatile.Read(ref _unreadable);

        public int Doubtful { get; private set; }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static void OnError(int sync, int channel, int data, nint user)
        {
            if (GCHandle.FromIntPtr(user).Target is Reader reader)
                Interlocked.Increment(ref reader._unreadable);
        }

        public int Read(byte[] buffer, CancellationToken stop)
        {
            int want = (int)Math.Min(_left, Math.Min(buffer.Length / CdTrack.BytesPerFrame, _raw.Length / _frame)) * _frame;
            if (want == 0)
                return 0;
            int got = 0;
            long started = Stopwatch.GetTimestamp();
            fixed (byte* raw = _raw)
            {
                // A whole number of frames, so the C2 bytes are always where they're looked for.
                while (got < want)
                {
                    stop.ThrowIfCancellationRequested();
                    int read = Bass.BASS_ChannelGetData(_stream, raw + got, want - got);
                    if (read > 0)
                    {
                        got += read;
                        started = Stopwatch.GetTimestamp();
                        continue;
                    }
                    if (Bass.BASS_ChannelIsActive(_stream) == 0)
                        break;
                    if (Stopwatch.GetElapsedTime(started) > Patience)
                        throw new CdReadException("the drive stopped answering");
                    Thread.Sleep(5);
                }
            }
            int frames = got / _frame;
            // Short of the track's end, or nothing but errors: the disc was taken out, perhaps.
            if (got < want || Unreadable > 0 && !Bass.BASS_CD_IsReady(_drive))
                throw new CdReadException(Bass.BASS_CD_IsReady(_drive) ? "the drive stopped before its end" : "the CD was taken out");
            for (int i = 0; i < frames; i++)
            {
                Buffer.BlockCopy(_raw, i * _frame, buffer, i * CdTrack.BytesPerFrame, CdTrack.BytesPerFrame);
                if (_frame > CdTrack.BytesPerFrame && _raw[i * _frame + CdTrack.BytesPerFrame + C2Any] != 0)
                    Doubtful++;
            }
            _left -= frames;
            return frames * CdTrack.BytesPerFrame;
        }

        public void Dispose()
        {
            if (_closed)
                return;
            _closed = true;
            Bass.BASS_StreamFree(_stream);   // its thread is done once this returns
            _self.Free();
        }
    }
}
