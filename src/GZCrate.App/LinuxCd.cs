using System.Runtime.InteropServices;

namespace GZCrate.App;

/// <summary>
/// Ejecting on Linux. The system locks the door when a disc goes in (udev, so the drive's button asks
/// first), and BASSCD can't unlock it: it opens the drive only for reading, and gets a refusal.
/// The kernel's own requests, as the eject command makes them, do both.
/// </summary>
internal static partial class LinuxCd
{
    private const int ReadOnly = 0, NonBlocking = 0x800, CloseOnExec = 0x80000;
    private const int LockDoor = 0x5329, EjectDisc = 0x5309;   // CDROM_LOCKDOOR, CDROMEJECT

    /// <summary>
    /// Opens the door of BASSCD's drive of that number, which is /dev/sr's too. BASSCD has let go of
    /// it by now. Tried for two seconds: another program looking at the drive makes it busy.
    /// </summary>
    public static bool Eject(int drive)
    {
        for (int tries = 0; tries < 10; tries++)
        {
            if (tries > 0)
                Thread.Sleep(200);
            int file = Open($"/dev/sr{drive}", ReadOnly | NonBlocking | CloseOnExec);
            if (file < 0)
                continue;
            try
            {
                // Anything but 0 is a refusal: a drive that's still locked answers with a number above it.
                if (Request(file, LockDoor, 0) == 0 && Request(file, EjectDisc, 0) == 0)
                    return true;
            }
            finally
            {
                Close(file);
            }
        }
        return false;
    }

    [LibraryImport("libc", EntryPoint = "open", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Open(string path, int flags);

    [LibraryImport("libc", EntryPoint = "ioctl")]
    private static partial int Request(int file, nuint request, nint argument);

    [LibraryImport("libc", EntryPoint = "close")]
    private static partial int Close(int file);
}
