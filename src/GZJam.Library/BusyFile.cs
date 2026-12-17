namespace GZJam.Library;

/// <summary>
/// Moving, deleting or writing the tags of a song file that another program has open for a moment. On Windows, the
/// antivirus scans a file when it's read (GZJam reads the next songs ahead of time, #346), and an
/// indexer or a backup may open one too: a move at that instant fails with "being used by another
/// process". Waiting a moment and trying again is all it needs. Never call it from the window's
/// thread: it can wait up to <see cref="MaxWait"/>.
/// </summary>
public static class BusyFile
{
    private const int Tries = 10;
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(200);

    /// <summary>The longest it waits for a file to be free: <see cref="Tries"/> × <see cref="Pause"/>.</summary>
    public static TimeSpan MaxWait => Pause * Tries;

    /// <summary><see cref="File.Move(string, string)"/>, trying again while the file is in use.</summary>
    public static void Move(string from, string to) => Retry(() => File.Move(from, to));

    /// <summary>
    /// <see cref="File.Move(string, string, bool)"/> over the file at <paramref name="to"/>, trying
    /// again while either is in use. Windows says "access denied", not "in use", when the file
    /// replaced is open elsewhere, so that's tried again too.
    /// </summary>
    public static void Replace(string from, string to) => Retry(() =>
    {
        File.Move(from, to, overwrite: true);
        return 0;
    }, accessDeniedToo: true);

    /// <summary><see cref="File.Delete"/>, trying again while the file is in use.</summary>
    public static void Delete(string path) => Retry(() => File.Delete(path));

    /// <summary><see cref="File.ReadAllBytes"/>, trying again while another program has the file open to write.</summary>
    public static byte[] ReadAllBytes(string path) => Retry(() => File.ReadAllBytes(path));

    /// <summary>
    /// Runs <paramref name="work"/>, which opens a file, again while the file is in use: for
    /// writing a song's tags (#504), which fails the same way as a move.
    /// </summary>
    public static T Retry<T>(Func<T> work) => Retry(work, accessDeniedToo: false);

    private static T Retry<T>(Func<T> work, bool accessDeniedToo)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return work();
            }
            catch (IOException e) when (attempt < Tries && InUse(e))
            {
                Thread.Sleep(Pause);
            }
            catch (UnauthorizedAccessException) when (accessDeniedToo && attempt < Tries)
            {
                Thread.Sleep(Pause);
            }
        }
    }

    private static void Retry(Action action) => Retry(() =>
    {
        action();
        return 0;
    });

    /// <summary>Windows' "being used by another process" (sharing violation) and "locked" (lock violation).</summary>
    public static bool InUse(IOException e) => (e.HResult & 0xFFFF) is 32 or 33;
}
