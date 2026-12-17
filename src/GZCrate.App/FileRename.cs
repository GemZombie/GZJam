using GZJam.Library;

namespace GZCrate.App;

/// <summary>One song in a rename's preview: where it is, where it goes, or why it stays.</summary>
internal sealed record RenameStep(SongRow Song, string? To, string? Why)
{
    public string Now => Song.Path;

    /// <summary>Its folder now, as the preview's groups show it.</summary>
    public string Folder => Previews.FolderOf(Song.Path);

    /// <summary>The new name as the preview shows it: under the music folder when it moves, else just the name.</summary>
    public string Shown { get; init; } = "";

    /// <summary>The name now, shown the same way.</summary>
    public string Before { get; init; } = "";

    public bool Moves => To is not null && !string.Equals(To, Song.Path, StringComparison.Ordinal);

    public bool AlreadyRight => To is not null && !Moves;
}

/// <summary>
/// Renaming songs from their tags (#332): the plan first, every new path shown; then the files
/// renamed (moved, when the pattern makes folders) with GZJam's library following each one, and
/// Undo putting every file back. Each file is whole in one place or the other however it ends.
/// </summary>
internal sealed class FileRename
{
    private readonly LibraryDatabase _database;
    private readonly List<(string From, string To)> _done = [];
    private readonly List<string> _coversCopied = [];

    private readonly IReadOnlyList<LibraryRoot> _roots;

    private FileRename(LibraryDatabase database, IReadOnlyList<LibraryRoot> roots)
    {
        _database = database;
        _roots = roots;
    }

    /// <summary>The songs renamed: from, to.</summary>
    public IReadOnlyList<(string From, string To)> Done => _done;

    /// <summary>The songs that couldn't be, and why.</summary>
    public IReadOnlyList<(string Path, string Why)> NotRenamed { get; private set; } = [];

    /// <summary>Folder pictures copied to the songs' new folders.</summary>
    public int CoversCopied => _coversCopied.Count;

    /// <summary>Stopped before the last file (Stop, or GZJam opening).</summary>
    public bool Stopped { get; private set; }

    private static StringComparer PathComparer => OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    /// <summary>
    /// Where each of <paramref name="songs"/> goes by <paramref name="pattern"/>. Two songs never
    /// land on one path, nor on a file that's there: the later gets " (2)". Reads the drive, so run
    /// it off the window's thread for many songs.
    /// </summary>
    public static IReadOnlyList<RenameStep> Plan(string pattern, IReadOnlyList<SongRow> songs, IReadOnlyList<LibraryRoot> roots)
    {
        var steps = new List<RenameStep>();
        var taken = new HashSet<string>(PathComparer);
        var leaving = songs.Select(s => s.Path).ToHashSet(PathComparer);
        foreach (var song in songs)
        {
            string musicFolder = roots.FirstOrDefault(r => r.Id == song.Track.RootId)?.Path ?? Path.GetDirectoryName(song.Path)!;
            var (to, why) = FileNamePattern.PathFor(pattern, song, musicFolder);
            bool folders = FileNamePattern.MakesFolders(pattern);
            string Show(string path) => folders ? Path.GetRelativePath(musicFolder, path) : Path.GetFileName(path);
            if (to is null)
            {
                steps.Add(new RenameStep(song, null, why) { Before = Show(song.Path), Shown = $"Stays: {why}" });
                continue;
            }
            if (PathComparer.Equals(to, song.Path))
                to = string.Equals(to, song.Path, StringComparison.Ordinal) ? song.Path : to;   // a change of case only: still a rename
            else
                to = Free(to, p => taken.Contains(p) || (!leaving.Contains(p) && File.Exists(p)));
            taken.Add(to);
            steps.Add(new RenameStep(song, to, null) { Before = Show(song.Path), Shown = Show(to) });
        }
        return steps;
    }

    /// <summary>A path nothing's at: "Song (2).mp3", "Song (3).mp3"…</summary>
    private static string Free(string path, Func<string, bool> used)
    {
        string folder = Path.GetDirectoryName(path)!, name = Path.GetFileNameWithoutExtension(path), extension = Path.GetExtension(path);
        for (int n = 2; used(path); n++)
            path = Path.Combine(folder, $"{name} ({n}){extension}");
        return path;
    }

    /// <summary>
    /// Renames each step that moves, and tells the library. A song whose new name another song
    /// is still leaving waits its turn, and names swapped between songs go through a free name,
    /// so any order works. Folders left empty go, never a music folder itself. Run off the
    /// window's thread.
    /// </summary>
    public static FileRename Run(LibraryDatabase database, IReadOnlyList<RenameStep> steps, IReadOnlyList<LibraryRoot> roots,
        IProgress<int>? progress = null, CancellationToken stop = default)
    {
        var rename = new FileRename(database, roots);
        var failed = new List<(string, string)>();
        rename.Stopped = rename.Move(steps.Where(s => s.Moves).Select(s => (s.Song.Path, s.To!)).ToList(), failed, copyCovers: true, progress, stop);
        rename.NotRenamed = failed;
        return rename;
    }

    /// <summary>Puts every file renamed back, and the library with them. The files that couldn't be. Run off the window's thread.</summary>
    public IReadOnlyList<(string Path, string Why)> Undo(IProgress<int>? progress = null)
    {
        var failed = new List<(string, string)>();
        foreach (string cover in _coversCopied)
        {
            try
            {
                File.Delete(cover);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failed.Add((cover, "the picture couldn't be taken away"));
            }
        }
        _coversCopied.Clear();
        var back = _done.Select(d => (d.To, d.From)).Reverse().ToList();
        _done.Clear();
        Move(back, failed, copyCovers: false, progress);
        _done.Clear();
        return failed;
    }

    private sealed class Pending(string from, string to)
    {
        public string Original { get; } = from;
        public string From { get; set; } = from;
        public string To { get; } = to;
    }

    /// <summary>Makes the moves, telling <paramref name="progress"/> how many are done. Whether it stopped before the last.</summary>
    private bool Move(List<(string From, string To)> moves, List<(string, string)> failed, bool copyCovers,
        IProgress<int>? progress = null, CancellationToken stop = default)
    {
        var left = new HashSet<string>(PathComparer);
        var pending = moves.Select(m => new Pending(m.From, m.To)).ToList();
        var leaving = pending.Select(p => p.From).ToHashSet(PathComparer);
        bool Blocked(Pending p) => !PathComparer.Equals(p.From, p.To) && leaving.Contains(p.To);
        int done = 0;
        bool stopped = false;
        void Finish(Pending p)
        {
            _done.Add((p.Original, p.To));
            _database.RenameSongFiles([(p.From, p.To)]);   // from where the library has it: its old name, or the free one in a swap
            string old = Path.GetDirectoryName(p.Original)!, now = Path.GetDirectoryName(p.To)!;
            if (!PathComparer.Equals(old, now))
            {
                if (copyCovers)
                    CopyCover(old, now);
                left.Add(old);
            }
        }

        // Those whose new name is free (or freed by one before them), as long as that helps…
        for (bool moved = true; moved && pending.Count > 0 && !stopped;)
        {
            moved = false;
            var waiting = new List<Pending>();
            foreach (var p in pending)
            {
                stopped = stopped || stop.IsCancellationRequested;
                if (stopped || Blocked(p))
                {
                    waiting.Add(p);
                    continue;
                }
                leaving.Remove(p.From);
                moved = true;
                if (TryMove(p.From, p.To, failed))
                    Finish(p);
                progress?.Report(++done);
            }
            pending = waiting;
        }
        // …then the rest are names swapped among themselves: each out of the way first.
        if (stopped)
            pending.Clear();
        foreach (var p in pending)
        {
            string through = Free(p.From + ".gzcrate", File.Exists);
            if (TryMove(p.From, through, failed))
            {
                _database.RenameSongFiles([(p.From, through)]);   // the library follows, so no song is ever where another is going
                p.From = through;
            }
        }
        foreach (var p in pending.Where(p => !PathComparer.Equals(p.From, p.Original)))
        {
            if (TryMove(p.From, p.To, failed))
                Finish(p);
            else if (TryMove(p.From, p.Original, failed))   // back where it was rather than under a strange name
                _database.RenameSongFiles([(p.From, p.Original)]);
            progress?.Report(++done);
        }

        // Folders left with nothing in them go; ones still holding anything (a picture, a .cue) stay.
        foreach (string folder in left.OrderByDescending(f => f.Length))
            RemoveIfEmpty(folder);
        return stopped;
    }

    private static bool TryMove(string from, string to, List<(string, string)> failed)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            BusyFile.Move(from, to);   // never over a file: one there stops it
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            failed.Add((from, e is UnauthorizedAccessException ? "it can't be renamed there"
                : File.Exists(from) ? (File.Exists(to) ? "a file has that name now" : "it's in use") : "the file isn't there"));
            return false;
        }
    }

    /// <summary>The old folder's picture goes along (copied) when the new folder has none, so the album keeps its cover.</summary>
    private void CopyCover(string oldFolder, string newFolder)
    {
        if (AlbumArtFinder.FolderImage(oldFolder) is not { } picture || AlbumArtFinder.FolderImage(newFolder) is not null)
            return;
        string copy = Path.Combine(newFolder, Path.GetFileName(picture));
        try
        {
            File.Copy(picture, copy, overwrite: false);
            _coversCopied.Add(copy);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The songs are moved all the same; the album shows its own art, if it has any.
        }
    }

    private void RemoveIfEmpty(string folder)
    {
        try
        {
            while (Directory.Exists(folder) && !_roots.Any(r => PathComparer.Equals(Path.TrimEndingDirectorySeparator(r.Path), folder))
                   && _roots.Any(r => LibraryScanner.IsInside(folder, r.Path))
                   && !Directory.EnumerateFileSystemEntries(folder).Any())
            {
                Directory.Delete(folder);
                folder = Path.GetDirectoryName(folder)!;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Left as it is: an empty folder does no harm.
        }
    }
}
