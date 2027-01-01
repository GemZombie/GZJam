using System.Runtime.InteropServices;

namespace GZCrate.App;

/// <summary>
/// The parts of BASS GZCrate rips with (#41): BASSCD to read the disc, BASSenc's FLAC and MP3
/// encoders to write the songs. BASS runs on its "no sound" device here, so ripping can't be heard
/// in the room or take GZJam's speakers; only its players (<see cref="PlayOutput"/>) open an output.
/// </summary>
internal static unsafe partial class Bass
{
    public const int Decode = 0x200000;      // BASS_STREAM_DECODE: read, never played
    public const int C2Errors = 0x800;       // BASS_CD_C2ERRORS: 296 bytes after each frame, saying which of it is doubtful
    public const int CanReadC2 = 0x10000000; // BASS_CD_RWFLAG_READC2
    public const int DataTrack = 4;          // BASS_CD_TOC_CON_DATA
    public const int TocTimes = 0x100;       // BASS_CD_TOC_TIME: positions as hours, minutes, seconds and frames
    public const int CdTextId = 4;           // BASS_CDID_TEXT
    public const int CdErrorSync = 1000;     // BASS_SYNC_CD_ERROR
    public const int Mixtime = 0x40000000;   // BASS_SYNC_MIXTIME
    public const int DoorOpen = 1;           // BASS_CD_DOOR_OPEN

    private const int ConfigCdRetry = 0x10201, ConfigCdAutoSpeed = 0x10202, ConfigCdSkipError = 0x10203;
    private const int ErrorAlready = 14;

    private static readonly Lock Starting = new();
    private static bool? s_ready;

    /// <summary>Starts BASS with no sound device, once. False if it can't be: its libraries aren't there.</summary>
    public static bool Start()
    {
        lock (Starting)
        {
            if (s_ready is { } ready)
                return ready;
            try
            {
                s_ready = BASS_Init(0, 44100, 0, 0, 0) || BASS_ErrorGetCode() == ErrorAlready;
                // A frame that can't be read: slower, five more times, then silence in its place, and it's counted.
                BASS_SetConfig(ConfigCdRetry, 5);
                BASS_SetConfig(ConfigCdAutoSpeed, 1);
                BASS_SetConfig(ConfigCdSkipError, 1);
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                s_ready = false;
            }
            return s_ready.Value;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct CdInfo
    {
        public nint Vendor, Product, Revision;
        public int Letter;
        public uint Flags;
        public int CanOpen, CanLock;
        public uint MaxSpeed, Cache;
        public int CdText;
    }

    [LibraryImport("bass")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool BASS_Init(int device, int frequency, int flags, nint window, nint clsid);

    [LibraryImport("bass")]
    public static partial int BASS_ErrorGetCode();

    [LibraryImport("bass")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool BASS_SetConfig(int option, int value);

    [LibraryImport("bass")]
    public static partial int BASS_StreamCreate(int frequency, int channels, int flags, nint proc, nint user);

    [LibraryImport("bass")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool BASS_StreamFree(int handle);

    [LibraryImport("bass")]
    public static partial int BASS_ChannelGetData(int handle, byte* buffer, int length);

    [LibraryImport("bass")]
    public static partial int BASS_ChannelIsActive(int handle);

    [LibraryImport("bass")]
    public static partial int BASS_ChannelSetSync(int handle, int type, long parameter, delegate* unmanaged[Stdcall]<int, int, int, nint, void> proc, nint user);

    [LibraryImport("basscd")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool BASS_CD_GetInfo(int drive, out CdInfo info);

    [LibraryImport("basscd")]
    public static partial int BASS_CD_SetInterface(int which);

    [LibraryImport("basscd")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool BASS_CD_IsReady(int drive);

    [LibraryImport("basscd")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool BASS_CD_GetTOC(int drive, int mode, byte* toc);

    [LibraryImport("basscd")]
    public static partial byte* BASS_CD_GetID(int drive, int id);

    [LibraryImport("basscd")]
    public static partial int BASS_CD_StreamCreate(int drive, int track, int flags);

    [LibraryImport("basscd")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool BASS_CD_Release(int drive);

    [LibraryImport("basscd")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool BASS_CD_Door(int drive, int action);

    [LibraryImport("bassenc")]
    public static partial int BASS_Encode_GetVersion();

    [LibraryImport("bassenc")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool BASS_Encode_Write(int handle, byte* buffer, int length);

    [LibraryImport("bassenc")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool BASS_Encode_Stop(int handle);

    [LibraryImport("bassenc_flac", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int BASS_Encode_FLAC_Start(int handle, string options, int flags, delegate* unmanaged[Stdcall]<int, int, byte*, int, long, nint, void> proc, nint user);

    [LibraryImport("bassenc_mp3", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int BASS_Encode_MP3_Start(int handle, string options, int flags, delegate* unmanaged[Stdcall]<int, int, byte*, int, long, nint, void> proc, nint user);
}
