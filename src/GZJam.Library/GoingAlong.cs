namespace GZJam.Library;

/// <summary>
/// What goes with songs moved or copied to another folder (#333): the lyrics, cue sheet and picture
/// named after a song, and the album's cover once no song is left behind to use it. A folder a
/// move leaves with nothing in it is removed. Nothing is ever written over, and a file GZJam doesn't
/// recognize stays, and its folder with it. Undo puts the files back. It touches the disk: never
/// on the window's thread.
/// </summary>
public sealed class GoingAlong
{
    /// <summary>A file that went along: with one song (where that song was), or with the whole folder.</summary>
    private sealed record Companion(string From, string To, string? Song);

    private static readonly string[] Images = [".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp"];

    /// <summary>A picture, rather than lyrics or a cue sheet.</summary>
    public static bool IsPicture(string file) => Images.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase);

    /// <summary>What a file with a song's name is, to belong to it.</summary>
    private static readonly HashSet<string> WithASong = new([".lrc", ".txt", ".cue", .. Images], StringComparer.OrdinalIgnoreCase);

    private static readonly string[] CoverNames = ["cover", "folder", "front"];

    /// <summary>Windows' and macOS's own files: a folder with only these has nothing in it.</summary>
    private static readonly string[] Housekeeping = ["desktop.ini", "Thumbs.db", ".DS_Store"];

    private readonly List<Companion> _files = [];
    private readonly List<string> _removed = [];
    private readonly List<string> _coversLeft = [];
    private readonly List<string> _failed = [];

    private GoingAlong()
    {
    }

    /// <summary>Nothing went along.</summary>
    public static GoingAlong Nothing { get; } = new();

    private static StringComparer PathComparer => OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    /// <summary>The files that went along: from, to.</summary>
    public IReadOnlyList<(string From, string To)> Files => _files.Select(f => (f.From, f.To)).ToList();

    /// <summary>Whether an album's cover went along.</summary>
    public bool TookCover => _files.Any(f => f.Song is null);

    /// <summary>The folders removed, an inner one before the one it was in.</summary>
    public IReadOnlyList<string> RemovedFolders => _removed;

    /// <summary>Covers left where they were: in the new folder they'd show on other albums' songs too.</summary>
    public IReadOnlyList<string> CoversLeft => _coversLeft;

    /// <summary>Files that should have gone along and couldn't.</summary>
    public IReadOnlyList<string> Failed => _failed;

    /// <summary>After songs were moved or copied: brings what belongs to them, and removes the folders left empty.</summary>
    /// <param name="songs">The songs that got there: from, to.</param>
    /// <param name="move">Whether they moved. A copy brings the files as copies, and removes nothing.</param>
    /// <param name="transfer">Moves (or copies) one file, never over another.</param>
    /// <param name="keep">Folders never removed, such as the music folders. Drives and the computer's own places never are.</param>
    /// <param name="albumsOf">The albums of songs, by path; null for a song that doesn't say.</param>
    public static GoingAlong After(IReadOnlyList<(string From, string To)> songs, bool move, Action<string, string> transfer,
        IEnumerable<string> keep, Func<IReadOnlyList<string>, IReadOnlyList<string?>> albumsOf)
    {
        var along = new GoingAlong();
        List<string> kept = [.. keep.Where(k => k.Length > 0), .. TheComputersOwn()];
        foreach (var folder in songs.GroupBy(s => Path.GetDirectoryName(s.From)!, PathComparer))
        {
            try
            {
                along.Bring(folder.Key, folder.ToList(), transfer, albumsOf);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                along._failed.Add(folder.Key);   // the folder can't be read
                continue;
            }
            if (move)
                along.RemoveIfEmpty(folder.Key, kept);
        }
        return along;
    }

    /// <summary>
    /// The files in <paramref name="folder"/> that would go with these songs of it: those named after
    /// one, and the album's covers when no other song is left to use them. For songs being deleted (#570).
    /// </summary>
    public static IReadOnlyList<string> BelongingTo(IReadOnlyCollection<string> songs, string folder)
    {
        if (!Directory.Exists(folder))
            return [];
        var going = songs.ToHashSet(PathComparer);
        var files = Directory.EnumerateFiles(folder).ToList();
        var staying = files.Where(f => LibraryScanner.IsAudioFile(f) && !going.Contains(f)).ToList();
        var stayingNames = staying.Select(f => Path.GetFileNameWithoutExtension(f)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var names = songs.Select(f => Path.GetFileName(f)).Concat(songs.Select(f => Path.GetFileNameWithoutExtension(f)).Where(n => !stayingNames.Contains(n)))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return files.Where(f => WithASong.Contains(Path.GetExtension(f)) && names.Contains(Path.GetFileNameWithoutExtension(f)) || staying.Count == 0 && IsCover(f)).ToList();
    }

    private void Bring(string folder, List<(string From, string To)> songs, Action<string, string> transfer,
        Func<IReadOnlyList<string>, IReadOnlyList<string?>> albumsOf)
    {
        if (!Directory.Exists(folder))
            return;
        var gone = songs.Select(s => s.From).ToHashSet(PathComparer);
        gone.ExceptWith(songs.Select(s => s.To));   // two songs that swapped names are both still here
        var files = Directory.EnumerateFiles(folder).ToList();
        var staying = files.Where(f => LibraryScanner.IsAudioFile(f) && !gone.Contains(f)).ToList();
        var stayingNames = staying.Select(f => Path.GetFileNameWithoutExtension(f)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (string file in files.Where(f => WithASong.Contains(Path.GetExtension(f))))
        {
            string name = Path.GetFileNameWithoutExtension(file);   // "Song" of Song.lrc, "Song.mp3" of Song.mp3.lrc
            foreach (var (from, to) in songs)
            {
                bool byFile = name.Equals(Path.GetFileName(from), StringComparison.OrdinalIgnoreCase);
                bool byName = name.Equals(Path.GetFileNameWithoutExtension(from), StringComparison.OrdinalIgnoreCase) && !stayingNames.Contains(name);
                if (!byFile && !byName)
                    continue;
                // A song given a number there ("Song (2)") has its files numbered with it.
                string now = (byFile ? Path.GetFileName(to) : Path.GetFileNameWithoutExtension(to)) + Path.GetExtension(file);
                Take(file, Path.Combine(Path.GetDirectoryName(to)!, now), from, transfer);
                break;
            }
        }

        if (staying.Count > 0)
            return;   // they're using the cover
        var covers = files.Where(IsCover).Where(File.Exists).ToList();
        if (covers.Count == 0)
            return;
        string there = songs.GroupBy(s => Path.GetDirectoryName(s.To)!, PathComparer).MaxBy(g => g.Count())!.Key;
        if (HasOtherAlbums(there, songs, albumsOf))
        {
            _coversLeft.AddRange(covers);
            return;
        }
        foreach (string cover in covers)
            Take(cover, Path.Combine(there, Path.GetFileName(cover)), null, transfer);
    }

    /// <summary>An album's cover by its name: cover, folder or front, or one Windows Media Player left (AlbumArtSmall.jpg, AlbumArt_{…}_Large.jpg).</summary>
    private static bool IsCover(string file)
    {
        string name = Path.GetFileNameWithoutExtension(file);
        return IsPicture(file)
            && (CoverNames.Contains(name, StringComparer.OrdinalIgnoreCase)
                || name.Equals("AlbumArtSmall", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("AlbumArt_{", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Whether the folder also holds songs of other albums, or that don't say: a folder's cover is
    /// shown for every song in it that has no picture of its own, so it would be the wrong one there.
    /// </summary>
    private static bool HasOtherAlbums(string folder, List<(string From, string To)> songs, Func<IReadOnlyList<string>, IReadOnlyList<string?>> albumsOf)
    {
        var came = songs.Select(s => s.To).ToHashSet(PathComparer);
        var others = Directory.EnumerateFiles(folder).Where(f => LibraryScanner.IsAudioFile(f) && !came.Contains(f)).ToList();
        if (others.Count == 0)
            return false;
        var albums = albumsOf(songs.Select(s => s.To).ToList()).OfType<string>().Select(a => a.Trim()).Where(a => a.Length > 0)
            .ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        return albumsOf(others).Any(a => a is null || !albums.Contains(a.Trim()));
    }

    private void Take(string from, string to, string? song, Action<string, string> transfer)
    {
        if (File.Exists(to))
            return;   // never over a file there: this one stays, and its folder
        try
        {
            transfer(from, to);
            _files.Add(new Companion(from, to, song));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _failed.Add(from);
        }
    }

    /// <summary>Removes a folder with nothing in it, then the one it was in if that's empty now, and so on up.</summary>
    private void RemoveIfEmpty(string start, List<string> keep)
    {
        for (string? folder = start; folder is not null && !keep.Any(k => FileSources.IsIn(k, folder)); folder = Path.GetDirectoryName(folder))
        {
            try
            {
                var here = new DirectoryInfo(folder);
                if (!here.Exists || here.LinkTarget is not null)
                    return;
                var left = here.EnumerateFileSystemInfos().ToList();
                if (left.Any(f => f is not FileInfo || !Housekeeping.Contains(f.Name, StringComparer.OrdinalIgnoreCase)))
                    return;
                foreach (FileSystemInfo file in left)
                    file.Delete();
                if (OperatingSystem.IsWindows() && here.Attributes.HasFlag(FileAttributes.ReadOnly))
                    here.Attributes &= ~FileAttributes.ReadOnly;   // how Windows marks a folder with an icon of its own
                here.Delete();   // not what's in it: a file that arrived just now stops it
                _removed.Add(folder);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return;   // left as it is: an empty folder does no harm
            }
        }
    }

    /// <summary>The drives, and the folders every computer has: never removed, whatever they hold.</summary>
    private static IEnumerable<string> TheComputersOwn()
    {
        Environment.SpecialFolder[] places =
        [
            Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments,
            Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyVideos,
        ];
        var all = places.Select(p => Environment.GetFolderPath(p)).Where(p => p.Length > 0).ToList();
        all.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
        try
        {
            all.AddRange(DriveInfo.GetDrives().Select(d => d.RootDirectory.FullName));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The top of a path has no folder above it, so it's never removed anyway.
        }
        return all;
    }

    /// <summary>
    /// Puts the files back, once the songs are (which brings their folders back): each one whose
    /// song, or for a cover any song, is there again, and never over a file. The ones that couldn't be.
    /// </summary>
    public IReadOnlyList<string> Undo(Action<string, string> move)
    {
        var failed = new List<string>();
        foreach (Companion file in Enumerable.Reverse(_files))
        {
            try
            {
                bool wanted = file.Song is { } song ? File.Exists(song)
                    : Directory.Exists(Path.GetDirectoryName(file.From)) && Directory.EnumerateFiles(Path.GetDirectoryName(file.From)!).Any(LibraryScanner.IsAudioFile);
                if (wanted && File.Exists(file.To) && !File.Exists(file.From))
                    move(file.To, file.From);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failed.Add(file.To);
            }
        }
        return failed;
    }
}
