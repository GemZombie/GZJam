using System.Collections.Concurrent;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// The songs in any folder on the computer, for Files (#547): the ones GZJam's library has as it has
/// them, the others as their own tags say. A file read once is read again only when it changed, so
/// a big folder on a stick is listed at once the second time.
/// </summary>
internal sealed class FolderSongs
{
    private readonly ConcurrentDictionary<string, Track> _read = new(StringComparer.Ordinal);

    /// <summary>
    /// The songs in <paramref name="folder"/>, and with <paramref name="below"/> in the folders in it; null when it
    /// isn't there (a stick pulled out). Run off the window's thread.
    /// </summary>
    public IReadOnlyList<(Track Song, bool InLibrary)>? List(LibraryDatabase? library, string folder, bool below,
        IProgress<(int Read, int Of)>? progress = null, CancellationToken stop = default)
    {
        if (!Directory.Exists(folder))
            return null;
        var files = below ? FileSources.SongsBelow(folder, stop).Select(s => s.File).ToList() : FileSources.Songs(folder);
        var roots = library?.GetRoots() ?? [];
        var paths = files.Select(f => AsLibraryHas(f.FullName, roots)).ToList();
        var known = library?.FindTracks(paths) ?? [];
        var songs = new Track?[files.Count];
        var unread = new List<int>();
        for (int i = 0; i < songs.Length; i++)
        {
            if (known.TryGetValue(paths[i], out var track) || _read.TryGetValue(paths[i], out track) && IsAsRead(track, files[i]))
                songs[i] = track;
            else
                unread.Add(i);
        }
        int read = 0;
        Parallel.ForEach(unread, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 8), CancellationToken = stop }, i =>
        {
            try
            {
                songs[i] = _read[paths[i]] = LibraryDatabase.ReadFile(paths[i]);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Gone as we looked.
            }
            progress?.Report((Interlocked.Increment(ref read), unread.Count));
        });
        return songs.OfType<Track>().Select(s => (s, known.ContainsKey(s.Path))).ToList();
    }

    /// <summary>GZCrate wrote these files: they're read again, though a stick's clock may not tell (FAT counts in two seconds).</summary>
    public void Forget(IEnumerable<string> paths)
    {
        foreach (string path in paths)
            _read.TryRemove(path, out _);
    }

    private static bool IsAsRead(Track track, FileInfo file) => track.FileSize == file.Length && track.ModifiedUtc == file.LastWriteTimeUtc;

    /// <summary>
    /// A file's path as GZJam's library writes it: a music folder added as "d:\music" and opened here
    /// as "D:\Music" is one folder, and its songs must be known as the library's.
    /// </summary>
    internal static string AsLibraryHas(string path, IReadOnlyList<LibraryRoot> roots)
    {
        foreach (var root in roots)
        {
            string folder = Path.TrimEndingDirectorySeparator(root.Path);
            if (FileSources.IsIn(path, folder))
                return path.StartsWith(folder, StringComparison.Ordinal) ? path : folder + path[folder.Length..];
        }
        return path;
    }
}

/// <summary>Folders on the computer: whether two are one, and whether they stay.</summary>
internal static class Folders
{
    public static bool Same(string a, string b) => string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b),
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a folder is on a USB stick or a network drive: what's there is copied, unless the DJ says otherwise.</summary>
    public static bool ComesAndGoes(string folder) => !RecycleBin.CanRecycle(folder) || FileSources.Sticks().Any(s => FileSources.IsIn(folder, s.Path));
}

/// <summary>Where Files was left, kept from one run to the next.</summary>
internal sealed record FolderSettings
{
    /// <summary>The folder open last; empty before the first.</summary>
    public string Folder { get; init; } = "";

    /// <summary><i>Subfolders too</i> was on.</summary>
    public bool Below { get; init; }

    public static string DefaultFile => Path.Combine(GZJamPaths.SettingsDirectory, "gzcrate-folders.json");
}

/// <summary>How songs were last added to the music (#515).</summary>
internal sealed record AddSettings
{
    /// <summary>The folder in My music; empty until chosen (the first music folder is offered).</summary>
    public string Into { get; init; } = "";

    /// <summary>Named from their tags, rather than as they are.</summary>
    public bool ByTags { get; init; }

    public string Pattern { get; init; } = RipSettings.DefaultPattern;

    public static string DefaultFile => Path.Combine(GZJamPaths.SettingsDirectory, "gzcrate-add.json");
}
