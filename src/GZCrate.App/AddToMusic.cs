using GZJam.Library;

namespace GZCrate.App;

/// <summary>One song in the preview of Add to my music: where it is, where it goes, or why it stays.</summary>
internal sealed record AddStep(SongRow Song, string? To, string? Why)
{
    /// <summary>The very file, by its name and size, is there already: it isn't added twice.</summary>
    public bool IsThere { get; init; }

    public bool Adds => To is not null && !IsThere;

    /// <summary>Its folder now, as the preview's groups show it.</summary>
    public string Folder => Previews.FolderOf(Song.Path);

    /// <summary>Where it is now, under the folder opened.</summary>
    public string Before { get; init; } = "";

    /// <summary>Where it'll be, under the folder it's added to.</summary>
    public string Shown { get; init; } = "";
}

/// <summary>
/// Songs from a folder outside the library put into one of the DJ's music folders (#515): moved
/// there, or copied. Each is whole in one place or the other however it ends, and nothing there is
/// written over. An album's picture goes along. GZJam's library reads the songs at once while GZJam
/// is closed, with whatever it kept for them; open, GZJam finds them by itself. Undo puts every
/// file back.
/// </summary>
internal sealed class AddToMusic
{
    private readonly LibraryDatabase _library;
    private readonly string _from;
    private readonly bool _moves;
    private readonly List<(string From, string To, long Size, DateTime Written)> _done = [];
    private readonly List<(string From, string To, bool Moved)> _pictures = [];
    private readonly List<string> _made = [];   // folders made for them, an outer one before its inner ones

    private AddToMusic(LibraryDatabase library, string from, bool moves) => (_library, _from, _moves) = (library, from, moves);

    private static StringComparer PathComparer => OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    /// <summary>Whether they were moved, rather than copied.</summary>
    public bool Moves => _moves;

    /// <summary>The songs added: from, to.</summary>
    public IReadOnlyList<(string From, string To)> Done => _done.Select(d => (d.From, d.To)).ToList();

    /// <summary>The ones that couldn't be, and why.</summary>
    public IReadOnlyList<(string Path, string Why)> NotAdded { get; private set; } = [];

    /// <summary>Stopped before the last one.</summary>
    public bool Stopped { get; private set; }

    /// <summary>
    /// Where each song goes in <paramref name="into"/>: by a pattern of its tags, or with the names
    /// and folders it has in <paramref name="from"/> (under <paramref name="album"/> for the songs
    /// right in it, when that folder is an album of its own). Two songs never land on one path.
    /// </summary>
    public static IReadOnlyList<AddStep> Plan(IReadOnlyList<SongRow> songs, string from, string into, string? pattern, string? album = null)
    {
        var steps = new List<AddStep>();
        var taken = new HashSet<string>(PathComparer);
        var folders = new FileNamePattern.FoldersThere(into);
        foreach (var song in songs)
        {
            string before = Path.GetRelativePath(from, song.Path);
            string? to, why = null;
            if (pattern is null)
                to = Path.Combine(into, Path.GetDirectoryName(before) is { Length: > 0 } ? before : Path.Combine(album ?? "", before));
            else
            {
                (to, why) = FileNamePattern.PathFor(pattern, song, into);
                if (to is not null && !FileNamePattern.MakesFolders(pattern))
                    to = Path.Combine(into, Path.GetFileName(to));
            }
            if (to is null)
            {
                steps.Add(new AddStep(song, null, why) { Before = before, Shown = $"Stays: {why}" });
                continue;
            }
            to = folders.Name(to);
            bool there = !taken.Contains(to) && IsSame(song.Path, to);
            if (!there)
            {
                string name = Path.Combine(Path.GetDirectoryName(to)!, Path.GetFileNameWithoutExtension(to)), extension = Path.GetExtension(to);
                for (int n = 2; taken.Contains(to) || File.Exists(to); n++)
                    to = $"{name} ({n}){extension}";
            }
            taken.Add(to);
            steps.Add(new AddStep(song, to, null) { IsThere = there, Before = before, Shown = there ? "There already" : Path.GetRelativePath(into, to) });
        }
        return steps;
    }

    private static bool IsSame(string a, string b)
    {
        var (first, second) = (new FileInfo(a), new FileInfo(b));
        return second.Exists && first.Exists && first.Length == second.Length;
    }

    /// <summary>
    /// Adds each song that goes. <paramref name="albums"/> are the folders whose picture belongs to
    /// their songs. Run off the window's thread.
    /// </summary>
    public static AddToMusic Run(LibraryDatabase library, IReadOnlyList<AddStep> steps, string from, IReadOnlySet<string> albums, bool move,
        Func<bool> isGZJamOpen, IProgress<int>? progress = null, CancellationToken stop = default)
    {
        var add = new AddToMusic(library, from, move);
        var failed = new List<(string, string)>();
        int done = 0;
        foreach (var step in steps.Where(s => s.Adds))
        {
            if (stop.IsCancellationRequested)
            {
                add.Stopped = true;
                break;
            }
            string? why = add.One(step.Song.Path, step.To!, stop, out bool full);
            if (stop.IsCancellationRequested && why is not null)
            {
                add.Stopped = true;
                break;
            }
            progress?.Report(++done);
            if (why is not null)
                failed.Add((step.Song.Path, why));
            if (full)
                break;   // the next one has no room either
        }
        add.TakePictures(albums);
        foreach (string folder in Enumerable.Reverse(add._made))
            RemoveIfEmpty(folder);   // made for a song that couldn't be added after all
        if (add._done.Count > 0)
        {
            // GZJam opened meanwhile: only what it kept for these songs, which it couldn't find by itself.
            bool open = isGZJamOpen();
            var kept = open ? library.KeptFor(add._done.Select(d => d.From).ToList()).ToHashSet(StringComparer.Ordinal) : null;
            var follow = add.Done.Where(d => kept is null || kept.Contains(d.From)).ToList();
            if (move)
                library.MoveSongFiles(follow);
            else
                library.CopySongFiles(follow);
            if (!open)
                new LibraryScanner(library).AddFiles(add._done.Select(d => d.To));
        }
        add.NotAdded = failed;
        return add;
    }

    private string? One(string from, string to, CancellationToken stop, out bool full)
    {
        full = false;
        try
        {
            MakeFolder(Path.GetDirectoryName(to)!, _made);
            Transfer(from, to, _moves, stop);
            var file = new FileInfo(to);
            _done.Add((from, to, file.Length, file.LastWriteTimeUtc));
            return null;
        }
        catch (OperationCanceledException)
        {
            return "stopped";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            full = CdRip.IsFull(e);
            return full ? "the drive is full"
                : !File.Exists(from) ? "the file isn't there"
                : e is UnauthorizedAccessException ? (_moves ? "it can't be moved there" : "it can't be copied there")
                : File.Exists(to) ? "a file has that name now"
                : "it's in use";
        }
    }

    /// <summary>Makes a folder, adding the ones made to a list, an outer one before its inner ones.</summary>
    internal static void MakeFolder(string folder, List<string> all)
    {
        var made = new List<string>();
        for (string? up = folder; up is not null && !Directory.Exists(up); up = Path.GetDirectoryName(up))
            made.Insert(0, up);
        Directory.CreateDirectory(folder);
        all.AddRange(made);
    }

    /// <summary>
    /// A file moved or copied, never over one that's there. On one drive a move is a rename; else
    /// it's copied whole under another name first, and only then the original goes.
    /// </summary>
    internal static void Transfer(string from, string to, bool move, CancellationToken stop = default)
    {
        if (move && DriveOf(from) == DriveOf(to))
        {
            BusyFile.Move(from, to);
            return;
        }
        string partial = to + ".partial";
        try
        {
            using (var source = BusyFile.Retry(() => new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16)))
            using (var target = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
            {
                var part = new byte[1 << 20];
                for (int read; (read = source.Read(part)) > 0;)
                {
                    stop.ThrowIfCancellationRequested();
                    target.Write(part, 0, read);
                }
                target.Flush(flushToDisk: move);   // the original goes next
                if (target.Length != source.Length)
                    throw new IOException("the copy isn't whole");
            }
            File.SetLastWriteTimeUtc(partial, File.GetLastWriteTimeUtc(from));
            BusyFile.Move(partial, to);
        }
        finally
        {
            if (File.Exists(partial))
                File.Delete(partial);
        }
        if (!move)
            return;
        try
        {
            BusyFile.Delete(from);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            File.Delete(to);   // it can't leave: as it was
            throw;
        }
    }

    /// <summary>The drive a path is on: the one mounted nearest above it.</summary>
    internal static string DriveOf(string path)
    {
        if (OperatingSystem.IsWindows())
            return Path.GetPathRoot(Path.GetFullPath(path))!.ToUpperInvariant();
        return DriveInfo.GetDrives().Select(d => d.RootDirectory.FullName)
            .Where(d => FileSources.IsIn(path, d)).MaxBy(d => d.Length) ?? "/";
    }

    /// <summary>
    /// An album's picture goes with its songs, into a folder made for them. Once every song has
    /// moved out of the old one, the picture isn't left behind, nor the folder if it's empty then.
    /// </summary>
    private void TakePictures(IReadOnlySet<string> albums)
    {
        foreach (var (old, now) in _done.Select(d => (Path.GetDirectoryName(d.From)!, Path.GetDirectoryName(d.To)!)).Distinct().ToList())
        {
            if (!albums.Contains(old) || !_made.Contains(now) || AlbumArtFinder.FolderImage(old) is not { } picture || AlbumArtFinder.FolderImage(now) is not null)
                continue;
            string to = Path.Combine(now, Path.GetFileName(picture));
            try
            {
                Transfer(picture, to, move: false);
                bool moved = _moves && !HasSongs(old);
                if (moved)
                    BusyFile.Delete(picture);
                _pictures.Add((picture, to, moved));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The songs are there all the same; the album shows its own art, if it has any.
            }
        }
        if (!_moves)
            return;
        foreach (string old in _done.Select(d => Path.GetDirectoryName(d.From)!).Distinct(PathComparer).OrderByDescending(f => f.Length))
        {
            // Up to the folder opened, never that one.
            for (string? folder = old; folder is not null && LibraryScanner.IsInside(folder, _from) && RemoveIfEmpty(folder); folder = Path.GetDirectoryName(folder)) { }
        }
    }

    private static bool HasSongs(string folder)
    {
        try
        {
            return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any(LibraryScanner.IsAudioFile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    internal static bool RemoveIfEmpty(string folder)
    {
        try
        {
            if (!Directory.Exists(folder))
                return true;
            if (Directory.EnumerateFileSystemEntries(folder).Any())
                return false;
            Directory.Delete(folder);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;   // an empty folder does no harm
        }
    }

    /// <summary>
    /// Puts every song back where it was, or takes the copies away; a copy that changed since stays.
    /// GZJam's library forgets them again. The ones that couldn't be. Run off the window's thread,
    /// with GZJam closed.
    /// </summary>
    public IReadOnlyList<(string Path, string Why)> Undo(IProgress<int>? progress = null)
    {
        var failed = new List<(string, string)>();
        var back = new List<(string From, string To)>();
        foreach (var (from, to, moved) in _pictures)
        {
            try
            {
                if (!File.Exists(to))
                    continue;
                if (moved && !File.Exists(from))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(from)!);
                    Transfer(to, from, move: true);
                }
                else
                    BusyFile.Delete(to);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failed.Add((to, "the picture couldn't be put back"));
            }
        }
        int done = 0;
        foreach (var (from, to, size, written) in Enumerable.Reverse(_done))
        {
            try
            {
                var file = new FileInfo(to);
                if (!file.Exists)
                    failed.Add((to, "the file isn't there"));
                else if (_moves)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(from)!);
                    Transfer(to, from, move: true);
                    back.Add((to, from));
                }
                else if (file.Length != size || file.LastWriteTimeUtc != written)
                    failed.Add((to, "it changed since"));
                else
                {
                    BusyFile.Delete(to);
                    back.Add((to, from));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failed.Add((to, File.Exists(from) && _moves ? "a file is there now" : "it's in use"));
            }
            progress?.Report(++done);
        }
        if (_moves)
            _library.MoveSongFiles(back);
        else
        {
            var gone = back.Select(b => b.From).ToList();
            _library.ForgetSongFiles(gone);
            _library.RemoveSongFiles(gone);
        }
        foreach (string folder in Enumerable.Reverse(_made))
            RemoveIfEmpty(folder);
        return failed;
    }
}
