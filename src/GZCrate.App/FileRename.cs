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
/// renamed (moved, when the pattern makes folders) with GZJam's library following each one, covers
/// and lyrics going along as they do in Organize music (<see cref="GoingAlong"/>, #333), and Undo
/// putting every file back. Each file is whole in one place or the other however it ends.
/// </summary>
internal sealed class FileRename
{
    private readonly SongStore _store;
    private readonly List<(string From, string To)> _done = [];
    private readonly List<string> _coversCopied = [];
    private readonly IReadOnlyList<LibraryRoot> _roots;
    private bool _full;

    private FileRename(SongStore store, IReadOnlyList<LibraryRoot> roots)
    {
        _store = store;
        _roots = roots;
    }

    /// <summary>The songs renamed: from, to.</summary>
    public IReadOnlyList<(string From, string To)> Done => _done;

    /// <summary>The songs that couldn't be, and why.</summary>
    public IReadOnlyList<(string Path, string Why)> NotRenamed { get; private set; } = [];

    /// <summary>What went along: covers, lyrics, cue sheets.</summary>
    public GoingAlong Along { get; private set; } = GoingAlong.Nothing;

    /// <summary>Covers copied besides, for an album whose songs went to several folders or partly stayed.</summary>
    public int CoversCopied => _coversCopied.Count;

    /// <summary>Stopped before the last file (Stop, or GZJam opening).</summary>
    public bool Stopped { get; private set; }

    private static StringComparer PathComparer => OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    /// <summary>
    /// Where each of <paramref name="songs"/> goes by <paramref name="pattern"/>. Two songs never
    /// land on one path, nor on a file that's there: the later gets " (2)". Reads the drive, so run
    /// it off the window's thread for many songs.
    /// </summary>
    /// <param name="into">Where the pattern's folders are made; null for the music folder each song is in.</param>
    /// <param name="downloads">A server's songs, which GZJam puts in its downloads folder and takes away again: they don't leave it.</param>
    public static IReadOnlyList<RenameStep> Plan(string pattern, IReadOnlyList<SongRow> songs, IReadOnlyList<LibraryRoot> roots,
        string? into = null, IReadOnlySet<string>? downloads = null)
    {
        var steps = new List<RenameStep>();
        var there = new Dictionary<string, FileNamePattern.FoldersThere>(PathComparer);
        bool folders = FileNamePattern.MakesFolders(pattern);
        var taken = new HashSet<string>(PathComparer);
        var leaving = songs.Select(s => s.Path).ToHashSet(PathComparer);
        foreach (var song in songs)
        {
            string musicFolder = (roots.FirstOrDefault(r => r.Id == song.Track.RootId)
                ?? roots.Where(r => FileSources.IsIn(song.Path, r.Path)).MaxBy(r => r.Path.Length))?.Path ?? Path.GetDirectoryName(song.Path)!;
            string target = folders && into is not null ? into : musicFolder;
            string Show(string path, string under) => folders ? Path.GetRelativePath(under, path) : Path.GetFileName(path);
            var (to, why) = !Folders.Same(target, musicFolder) && downloads?.Contains(song.Path) == true
                ? (null, "from your server, so GZJam looks after it")
                : FileNamePattern.PathFor(pattern, song, target);
            if (to is null)
            {
                steps.Add(new RenameStep(song, null, why) { Before = Show(song.Path, musicFolder), Shown = $"Stays: {why}" });
                continue;
            }
            if (folders)
            {
                if (!there.TryGetValue(target, out var names))
                    there[target] = names = new(target);
                to = names.Name(to);
            }
            if (PathComparer.Equals(to, song.Path))
                to = string.Equals(to, song.Path, StringComparison.Ordinal) ? song.Path : to;   // a change of case only: still a rename
            else
                to = Free(to, p => taken.Contains(p) || (!leaving.Contains(p) && File.Exists(p)));
            taken.Add(to);
            steps.Add(new RenameStep(song, to, null) { Before = Show(song.Path, musicFolder), Shown = Show(to, target) });
        }
        return steps;
    }

    /// <summary>
    /// Each song into one folder with the name it has (#564); one whose name is taken there gets " (2)".
    /// Reads the drive.
    /// </summary>
    public static IReadOnlyList<RenameStep> PlanInto(IReadOnlyList<SongRow> songs, string folder, IReadOnlySet<string> downloads)
    {
        var steps = new List<RenameStep>();
        var taken = new HashSet<string>(PathComparer);
        foreach (var song in songs)
        {
            if (Folders.Same(song.Folder, folder))
                steps.Add(new RenameStep(song, song.Path, null));
            else if (downloads.Contains(song.Path))
                steps.Add(new RenameStep(song, null, "from your server, so GZJam looks after it"));
            else
            {
                string to = Free(Path.Combine(folder, song.FileName), p => taken.Contains(p) || File.Exists(p));
                taken.Add(to);
                steps.Add(new RenameStep(song, to, null));
            }
        }
        return steps;
    }

    /// <summary>
    /// The albums a plan takes apart: together in a folder now, going to several because no album
    /// artist says they belong together, so each song goes by its own artist.
    /// </summary>
    public static IReadOnlyList<string> SplitAlbums(IReadOnlyList<RenameStep> steps) =>
        steps.Where(s => s.To is not null).GroupBy(s => Path.GetDirectoryName(s.Song.Path)!, PathComparer)
            .SelectMany(folder => folder.Where(s => !string.IsNullOrWhiteSpace(s.Song.Album))
                .GroupBy(s => s.Song.Album!.Trim(), StringComparer.CurrentCultureIgnoreCase)
                .Where(album => album.Count() * 2 >= folder.Count()   // not a folder of singles
                    && album.Any(s => string.IsNullOrWhiteSpace(s.Song.AlbumArtist))
                    && album.Select(s => s.Song.Artist?.Trim()).Distinct(StringComparer.CurrentCultureIgnoreCase).Skip(1).Any()
                    && album.Select(s => Path.GetDirectoryName(s.To)!).Distinct(PathComparer).Skip(1).Any())
                .Select(album => album.Key))
            .ToList();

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
    /// so any order works. Then covers and lyrics go along, and folders left empty go, never a music
    /// folder itself. Run off the window's thread.
    /// </summary>
    public static FileRename Run(SongStore store, IReadOnlyList<RenameStep> steps, IReadOnlyList<LibraryRoot> roots,
        IProgress<int>? progress = null, CancellationToken stop = default)
    {
        var rename = new FileRename(store, roots);
        var failed = new List<(string, string)>();
        var moves = steps.Where(s => s.Moves).Select(s => (s.Song.Path, To: s.To!)).ToList();
        rename.Stopped = rename.Move(moves, failed, progress, stop);
        rename.Along = GoingAlong.After(rename._done, move: true, rename.Transfer, roots.Select(r => r.Path), rename.AlbumsOf);
        rename.CopyCovers();
        if (failed.Count > 0)
            rename.RemoveEmpty(moves.Select(m => m.To));   // made for a song that couldn't go there after all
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
        Move(back, failed, progress);
        var said = _done.Select(d => d.From).Concat(failed.Select(f => f.Item1)).ToHashSet(StringComparer.Ordinal);
        failed.AddRange(back.Where(b => !said.Contains(b.To)).Select(b => (b.To, "the drive is full")));   // where it stopped trying
        _done.Clear();
        failed.AddRange(Along.Undo(Transfer).Select(f => (f, "it couldn't be put back")));
        Along = GoingAlong.Nothing;
        RemoveEmpty(back.Select(b => b.To));
        return failed;
    }

    private sealed class Pending(string from, string to)
    {
        public string Original { get; } = from;
        public string From { get; set; } = from;
        public string To { get; } = to;
    }

    /// <summary>Makes the moves, telling <paramref name="progress"/> how many are done. Whether it stopped before the last.</summary>
    private bool Move(List<(string From, string To)> moves, List<(string, string)> failed,
        IProgress<int>? progress = null, CancellationToken stop = default)
    {
        _full = false;
        var pending = moves.Select(m => new Pending(m.From, m.To)).ToList();
        var leaving = pending.Select(p => p.From).ToHashSet(PathComparer);
        bool Blocked(Pending p) => !PathComparer.Equals(p.From, p.To) && leaving.Contains(p.To);
        int done = 0;
        bool stopped = false;
        void Finish(Pending p)
        {
            _done.Add((p.Original, p.To));
            _store.Renamed(p.From, p.To);   // from where the library has it: its old name, or the free one in a swap
        }

        // Those whose new name is free (or freed by one before them), as long as that helps…
        for (bool moved = true; moved && pending.Count > 0 && !stopped;)
        {
            moved = false;
            var waiting = new List<Pending>();
            foreach (var p in pending)
            {
                stopped = stopped || stop.IsCancellationRequested;
                if (stopped || _full || Blocked(p))
                {
                    waiting.Add(p);
                    continue;
                }
                leaving.Remove(p.From);
                moved = true;
                if (TryMove(p.From, p.To, failed, stop))
                    Finish(p);
                progress?.Report(++done);
            }
            pending = waiting;
        }
        // …then the rest are names swapped among themselves: each out of the way first.
        stopped = stopped || stop.IsCancellationRequested;
        if (stopped || _full)
            pending.Clear();   // the next one has no room either
        foreach (var p in pending)
        {
            string through = Free(p.From + ".gzcrate", File.Exists);
            if (TryMove(p.From, through, failed))
            {
                _store.Renamed(p.From, through);   // the library follows, so no song is ever where another is going
                p.From = through;
            }
        }
        foreach (var p in pending.Where(p => !PathComparer.Equals(p.From, p.Original)))
        {
            if (TryMove(p.From, p.To, failed))
                Finish(p);
            else if (TryMove(p.From, p.Original, failed))   // back where it was rather than under a strange name
                _store.Renamed(p.From, p.Original);
            progress?.Report(++done);
        }
        return stopped;
    }

    private bool TryMove(string from, string to, List<(string, string)> failed, CancellationToken stop = default)
    {
        try
        {
            Transfer(from, to, stop);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;   // stopped halfway to another drive: it's still where it was
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _full = CdRip.IsFull(e);
            failed.Add((from, _full ? "the drive is full" : e is UnauthorizedAccessException ? (Folders.Same(Path.GetDirectoryName(from)!, Path.GetDirectoryName(to)!) ? "it can't be renamed there" : "it can't be moved there")
                : File.Exists(from) ? (File.Exists(to) ? "a file has that name now" : "it's in use") : "the file isn't there"));
            return false;
        }
    }

    private void Transfer(string from, string to) => Transfer(from, to, default);

    /// <summary>Never over a file: one there stops it. To another music folder, maybe on another drive, it's whole in one or the other.</summary>
    private void Transfer(string from, string to, CancellationToken stop)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        if (_roots.Any(r => LibraryScanner.IsInside(from, r.Path) && LibraryScanner.IsInside(to, r.Path)))
            BusyFile.Move(from, to);
        else
            AddToMusic.Transfer(from, to, move: true, stop);
    }

    private IReadOnlyList<string?> AlbumsOf(IReadOnlyList<string> songs) => Of(_store.Find(songs), songs);

    private static List<string?> Of(Dictionary<string, Track> known, IReadOnlyList<string> songs) => songs.Select(s => known.GetValueOrDefault(s)?.Album).ToList();

    /// <summary>
    /// The cover goes with an album's last song to one folder. An album whose songs went to several
    /// (one for each artist, say), or some of whose songs stayed, has it copied where there's none.
    /// </summary>
    private void CopyCovers()
    {
        foreach (var old in _done.GroupBy(d => Path.GetDirectoryName(d.From)!, PathComparer))
        {
            string? picture = null;
            foreach (string now in old.Select(d => Path.GetDirectoryName(d.To)!).Distinct(PathComparer).Where(f => !PathComparer.Equals(f, old.Key)))
            {
                if (AlbumArtFinder.FolderImage(now) is not null)
                    continue;
                try
                {
                    picture ??= Along.Files.Where(f => PathComparer.Equals(Path.GetDirectoryName(f.From), old.Key)).Select(f => Path.GetDirectoryName(f.To)!)
                        .Append(old.Key).Select(AlbumArtFinder.FolderImage).FirstOrDefault(p => p is not null);
                    if (picture is null)
                        break;
                    var songs = old.Select(d => d.To).Concat(SongsIn(old.Key)).Concat(SongsIn(now)).Distinct(PathComparer).ToList();
                    if (AlbumsOf(songs).Select(a => a?.Trim() ?? "").Distinct(StringComparer.CurrentCultureIgnoreCase).ToList() is not [{ Length: > 0 }])
                        continue;   // it would show on another album's songs
                    string copy = Path.Combine(now, Path.GetFileName(picture));
                    File.Copy(picture, copy, overwrite: false);
                    _coversCopied.Add(copy);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // The songs are moved all the same; the album shows its own art, if it has any.
                }
            }
        }
    }

    private static IEnumerable<string> SongsIn(string folder) =>
        Directory.Exists(folder) ? Directory.EnumerateFiles(folder).Where(LibraryScanner.IsAudioFile) : [];

    /// <summary>The folders of these files, those with nothing in them.</summary>
    private void RemoveEmpty(IEnumerable<string> files)
    {
        foreach (string folder in files.Select(f => Path.GetDirectoryName(f)!).Distinct(PathComparer).OrderByDescending(f => f.Length))
            RemoveIfEmpty(folder);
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
