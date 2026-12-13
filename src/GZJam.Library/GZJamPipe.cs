using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;

namespace GZJam.Library;

/// <summary>
/// The local pipe a running GZJam listens on, one per data folder (#336): a second GZJam started
/// hands it the songs it was given, and GZCrate (#76) will use it to tell GZJam which songs it
/// changed. Each message is lines of text, one per argument, ended by closing the pipe. GZJam's
/// own end (holding the lock, listening) is SingleInstance in GZJam.App.
/// </summary>
public static class GZJamPipe
{
    /// <summary>The lock's and the pipe's name for a data folder: the same folder, the same name.</summary>
    public static string NameFor(string dataFolder)
    {
        string folder = Path.GetFullPath(dataFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
            folder = folder.ToUpperInvariant();   // folders whose names differ only in case are one there
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(folder));
        return "GZJam-" + Convert.ToHexString(hash, 0, 8);
    }

    /// <summary>The name of the lock a running GZJam holds for <paramref name="name"/> (see <see cref="NameFor"/>).</summary>
    public static string LockName(string name) => OperatingSystem.IsWindows() ? @"Local\" + name : name;

    /// <summary>
    /// Whether a GZJam is running on <paramref name="dataFolder"/>: its lock is there. Only looks,
    /// never takes it, so a GZJam starting meanwhile isn't kept waiting.
    /// </summary>
    public static bool IsRunning(string dataFolder)
    {
        try
        {
            if (!Mutex.TryOpenExisting(LockName(NameFor(dataFolder)), out var mutex))
                return false;
            mutex.Dispose();
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;   // there, but another user's
        }
    }

    /// <summary>Sends <paramref name="lines"/> to the GZJam listening on <paramref name="name"/>; false if none answered in time.</summary>
    public static bool Send(string name, IReadOnlyList<string> lines)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.Out);
            pipe.Connect(3000);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false));
            foreach (string line in lines)
                writer.WriteLine(line);
            writer.Flush();
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
