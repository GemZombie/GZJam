using System.Runtime.InteropServices;

namespace GZCrate.App;

/// <summary>
/// The text on a CD in a Mac's drive (CD-Text). macOS names the disc and its songs in Finder, but not
/// who they're by, so GZCrate asks the drive, as the DJ who put the disc in may.
/// </summary>
internal sealed unsafe partial class MacCdText
{
    private const int ReadOnly = 0, NonBlocking = 0x4, CloseOnExec = 0x1000000;
    private const uint ReadToc = 0xC0186464;   // DKIOCCDREADTOC
    private const byte TextFormat = 5;         // kCDTOCFormatTEXT
    private const int StatBytes = 2168, StatKind = 72, StatDevice = 1112;   // struct statfs: f_fstypename, f_mntfromname

    private sealed record Seen(string Volume, string Toc, CdText? Text);
    private Seen? _seen;

    /// <summary>
    /// The text on the CD at <paramref name="volume"/>, whose tracks are <paramref name="toc"/>; null
    /// with none. Read once for each disc: GZCrate looks at the drive every two seconds.
    /// </summary>
    public CdText? Of(string volume, string toc)
    {
        if (_seen is { } seen && seen.Volume == volume && seen.Toc == toc)
            return seen.Text;
        var text = OperatingSystem.IsMacOS() && DeviceOf(volume) is { } device ? Read(device) : null;
        _seen = new Seen(volume, toc, text);
        return text;
    }

    /// <summary>The drive with the CD shown at <paramref name="volume"/> ("/dev/rdisk4"); null if it's no audio CD.</summary>
    private static string? DeviceOf(string volume)
    {
        byte* stat = stackalloc byte[StatBytes * 2];   // room to spare
        int failed = RuntimeInformation.ProcessArchitecture == Architecture.X64 ? StatIntel(volume, stat) : Stat(volume, stat);
        if (failed != 0 || Marshal.PtrToStringUTF8((nint)(stat + StatKind)) != "cddafs")
            return null;
        string? device = Marshal.PtrToStringUTF8((nint)(stat + StatDevice));
        return device?.StartsWith("/dev/disk", StringComparison.Ordinal) == true ? "/dev/r" + device[5..] : null;
    }

    private static CdText? Read(string device)
    {
        int file = Open(device, ReadOnly | NonBlocking | CloseOnExec);
        if (file < 0)
            return null;
        try
        {
            var data = new byte[ushort.MaxValue - 1];
            fixed (byte* buffer = data)
            {
                var ask = new TocRequest { Format = TextFormat, Length = (ushort)data.Length, Buffer = buffer };
                // ioctl takes its last argument as C's "...", which Apple's own processors look for on
                // the stack: after eight others, which fill the registers, that's where it is.
                int failed = RuntimeInformation.ProcessArchitecture == Architecture.X64
                    ? RequestIntel(file, ReadToc, &ask)
                    : Request(file, ReadToc, 0, 0, 0, 0, 0, 0, &ask);
                return failed != 0 ? null : CdText.OfPacks(data.AsSpan(0, Math.Min(ask.Length, data.Length)));
            }
        }
        finally
        {
            Close(file);
        }
    }

    /// <summary>dk_cd_read_toc_t.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct TocRequest
    {
        [FieldOffset(0)] public byte Format;
        [FieldOffset(14)] public ushort Length;   // the room there is, then how much was read
        [FieldOffset(16)] public byte* Buffer;
    }

    [LibraryImport("libc", EntryPoint = "statfs", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Stat(string path, byte* stat);

    [LibraryImport("libc", EntryPoint = "statfs$INODE64", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int StatIntel(string path, byte* stat);

    [LibraryImport("libc", EntryPoint = "open", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Open(string path, int flags);

    [LibraryImport("libc", EntryPoint = "ioctl")]
    private static partial int Request(int file, nuint request, nint r2, nint r3, nint r4, nint r5, nint r6, nint r7, TocRequest* ask);

    [LibraryImport("libc", EntryPoint = "ioctl")]
    private static partial int RequestIntel(int file, nuint request, TocRequest* ask);

    [LibraryImport("libc", EntryPoint = "close")]
    private static partial int Close(int file);
}
