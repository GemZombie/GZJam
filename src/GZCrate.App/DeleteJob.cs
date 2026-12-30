using GZJam.Library;
using Microsoft.Data.Sqlite;

namespace GZCrate.App;

/// <summary>The bin deleted files go to: the computer's own, or a folder of a test's.</summary>
internal sealed record Bin(Func<string, bool> TakesFrom, Func<string, long?> Room, Func<string, Recycled> Put, Action<Recycled> TakeBack)
{
    public static Bin Computers { get; } = new(RecycleBin.CanRecycle, RecycleBin.Room, RecycleBin.Recycle, RecycleBin.Restore);
}

/// <summary>What deleting will do, looked at before anything goes (#570).</summary>
internal sealed record DeletePlan
{
    /// <summary>The folder deleted whole; null: songs.</summary>
    public string? Folder { get; init; }

    /// <summary>Why nothing can be deleted; null: it can.</summary>
    public string? WhyNot { get; init; }

    /// <summary>The songs that go.</summary>
    public IReadOnlyList<string> Songs { get; init; } = [];

    /// <summary>The other files that go: in the folder, or belonging to the songs (lyrics, covers).</summary>
    public IReadOnlyList<string> Others { get; init; } = [];

    /// <summary>The folders in <see cref="Folder"/>, itself first.</summary>
    public int Folders { get; init; }

    /// <summary>The songs that stay, and why.</summary>
    public IReadOnlyList<(string Path, string Why)> Stay { get; init; } = [];

    public GivenToSongs Given { get; init; }

    /// <summary>The steps to tell of: a folder goes in one.</summary>
    public int Work => Folder is null ? Songs.Count : 1;
}

/// <summary>
/// Songs or a folder deleted (#570): into the Recycle Bin, never for good, and out of GZJam's library
/// and playlists. A song takes its own lyrics and picture with it, and the last one of a folder the
/// album's cover and the folder. Undo takes it all out of the bin and puts back what GZJam kept.
/// </summary>
internal sealed class DeleteJob
{
    private const string FromServer = "it's from your server, and GZJam looks after it";

    private readonly SongStore _store;
    private readonly Bin _bin;
    private readonly List<(Recycled File, string? Song)> _files = [];
    private readonly List<TakenSongs> _taken = [];
    private readonly List<string> _removed = [];
    private readonly HashSet<string> _songs = new(StringComparer.Ordinal);

    private DeleteJob(SongStore store, Bin bin, string? folder) => (_store, _bin, Folder) = (store, bin, folder);

    /// <summary>The folder deleted whole; null: songs.</summary>
    public string? Folder { get; }

    /// <summary>The songs deleted.</summary>
    public IReadOnlyCollection<string> Songs => _songs;

    /// <summary>GZJam had one of the songs, or kept something for it.</summary>
    public bool FromLibrary => _taken.Count > 0;

    /// <summary>Something went.</summary>
    public bool Deleted => _files.Count > 0;

    /// <summary>What couldn't be, and why.</summary>
    public IReadOnlyList<(string Path, string Why)> NotDeleted { get; private set; } = [];

    /// <summary>Stopped before the last song.</summary>
    public bool Stopped { get; private set; }

    /// <summary>The steps of an Undo.</summary>
    public int Work => _files.Count;

    // ───────────── Before ─────────────

    /// <summary>Looks at the songs' files. Reads the drive: off the window's thread. <paramref name="downloads"/>: a server's songs, which stay.</summary>
    public static DeletePlan Plan(SongStore store, IReadOnlyList<string> songs, IReadOnlySet<string> downloads, Bin bin)
    {
        var stay = new List<(string, string)>();
        var going = new List<string>();
        var takes = new Dictionary<string, bool>(StringComparer.Ordinal);   // by folder
        foreach (string song in songs)
        {
            string folder = Path.GetDirectoryName(song)!;
            if (!takes.TryGetValue(folder, out bool has))
                takes[folder] = has = bin.TakesFrom(song) && bin.Room(song) is not 0;
            if (downloads.Contains(song))
                stay.Add((song, FromServer));
            else if (!File.Exists(song))
                stay.Add((song, "the file isn't there"));
            else if (!has)
                stay.Add((song, $"there's no {RecycleBin.Name} for its drive"));
            else
                going.Add(song);
        }
        if (going.Count == 0)
        {
            string why = stay.Count == 0 ? "there's nothing to delete" : stay.All(s => s.Item2 == stay[0].Item2) ? stay[0].Item2 : "they can't go there";
            return new DeletePlan { Stay = stay, WhyNot = why.StartsWith("there's no ", StringComparison.Ordinal) ? NoBin : $"Nothing was deleted: {why}." };
        }
        var others = new List<string>();
        try
        {
            foreach (var here in going.GroupBy(s => Path.GetDirectoryName(s)!, StringComparer.Ordinal))
                others.AddRange(GoingAlong.BelongingTo(here.ToList(), here.Key));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // What belongs to them stays, then.
        }
        return new DeletePlan { Songs = going, Others = others, Stay = stay, Given = store.Library.GivenTo(going), WhyNot = TooMuch([.. going, .. others], bin) };
    }

    /// <summary>Looks at everything in a folder. Reads the drive: off the window's thread.</summary>
    public static DeletePlan PlanFolder(SongStore store, string folder, IReadOnlySet<string> downloads, Bin bin)
    {
        folder = Path.TrimEndingDirectorySeparator(folder);
        var plan = new DeletePlan { Folder = folder };
        if (!Directory.Exists(folder))
            return plan with { WhyNot = "The folder isn't there." };
        if (!bin.TakesFrom(folder) || bin.Room(folder) is 0)
            return plan with { WhyNot = NoBin };
        var folders = new List<string>();
        var files = new List<string>();
        try
        {
            if (!FolderMove.Look(new DirectoryInfo(folder), folders, files))
                return plan with { WhyNot = "There's a link to another folder in it, so it stays." };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return plan with { WhyNot = "Some of it can't be read, so it stays." };
        }
        if (files.Any(downloads.Contains))
            return plan with { WhyNot = "It has songs from your server, and GZJam looks after those itself." };
        var songs = files.Where(LibraryScanner.IsAudioFile).ToList();
        return plan with
        {
            Songs = songs,
            Others = files.Where(f => !LibraryScanner.IsAudioFile(f)).ToList(),
            Folders = folders.Count,
            Given = store.Library.GivenTo(songs),
            WhyNot = TooMuch(files, bin),
        };
    }

    private static string NoBin => $"There's no {RecycleBin.Name} for that drive, so nothing was deleted: GZCrate never deletes for good.";

    /// <summary>More than the bin holds would push out what's in it, or be gone for good.</summary>
    private static string? TooMuch(IReadOnlyList<string> files, Bin bin)
    {
        foreach (var drive in files.GroupBy(f => Path.GetPathRoot(f)!, StringComparer.OrdinalIgnoreCase))
        {
            if (bin.Room(drive.First()) is not { } room)
                continue;
            long size = 0;
            foreach (string file in drive)
            {
                try
                {
                    size += new FileInfo(file).Length;
                }
                catch (IOException)
                {
                }
            }
            if (size >= room)
                return $"That's {CoverImages.Bytes(size)}, more than the {RecycleBin.Name} holds ({CoverImages.Bytes(room)}), so nothing was deleted: it would be gone for good.";
        }
        return null;
    }

    // ───────────── The delete ─────────────

    /// <summary>Deletes what was planned. <paramref name="keep"/>: folders that stay though they're left empty. Run off the window's thread.</summary>
    public static DeleteJob Run(SongStore store, DeletePlan plan, IReadOnlyList<string> keep, Bin bin, IProgress<int>? progress = null, CancellationToken stop = default)
    {
        var job = new DeleteJob(store, bin, plan.Folder);
        var failed = new List<(string, string)>();
        if (plan.Folder is { } whole)
        {
            job.Put(whole, plan.Songs, failed);
            job.NotDeleted = failed;
            return job;
        }
        int done = 0;
        foreach (string song in plan.Songs)
        {
            if (stop.IsCancellationRequested)
            {
                job.Stopped = true;
                break;
            }
            job.Put(song, [song], failed);
            progress?.Report(++done);
        }
        foreach (var here in job._songs.GroupBy(s => Path.GetDirectoryName(s)!, StringComparer.Ordinal).ToList())
        {
            try
            {
                // Looked at again: a song that couldn't go keeps its lyrics and the cover.
                foreach (string file in GoingAlong.BelongingTo(here.ToList(), here.Key))
                    job.Put(file, [], failed);
                if (!keep.Any(k => Folders.Same(k, here.Key) || FileSources.IsIn(k, here.Key)) && !FolderMove.IsTheComputers(here.Key) && FolderMove.RemoveEmpty(here.Key))
                    job._removed.Add(here.Key);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // They stay beside where the songs were.
            }
        }
        job.NotDeleted = failed;
        return job;
    }

    /// <summary>One file or folder into the bin, and its songs out of the library: both, or neither.</summary>
    private void Put(string path, IReadOnlyList<string> songs, List<(string, string)> failed)
    {
        Recycled recycled;
        try
        {
            recycled = _bin.Put(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            failed.Add((path, !Path.Exists(path) ? "it isn't there" : songs.Count == 1 && songs[0] == path ? "it's in use, or can't be deleted" : "it can't be deleted, or a program has a file in it open"));
            return;
        }
        try
        {
            // Only what GZJam has or keeps something for: its library isn't written for other songs.
            var known = _store.Library.FindTracks(songs).Keys.Union(_store.Library.KeptFor(songs), StringComparer.Ordinal).ToList();
            if (known.Count > 0)
                _taken.Add(_store.Library.TakeOut(known));
        }
        catch (SqliteException)
        {
            _bin.TakeBack(recycled);
            failed.Add((path, "GZJam's library can't be written to"));
            return;
        }
        _files.Add((recycled, songs.Count == 1 && songs[0] == path ? path : null));
        _songs.UnionWith(songs);
    }

    // ───────────── Undo ─────────────

    /// <summary>
    /// Takes it all out of the bin again, and puts back what GZJam kept for the songs: for one that
    /// can't come back too, for when the DJ takes it out by hand. What couldn't be. Run off the window's thread.
    /// </summary>
    public IReadOnlyList<(string Path, string Why)> Undo(IProgress<int>? progress = null)
    {
        var failed = new List<(string Path, string Why)>();
        foreach (string folder in Enumerable.Reverse(_removed))
        {
            try
            {
                Directory.CreateDirectory(folder);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The files in it say why.
            }
        }
        int done = 0;
        foreach (var (file, _) in _files)
        {
            try
            {
                _bin.TakeBack(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failed.Add((file.From, Path.Exists(file.From) ? "something has its name there now"
                    : e is FileNotFoundException ? $"it isn't in the {RecycleBin.Name} any more" : $"take it out of the {RecycleBin.Name} yourself"));
            }
            progress?.Report(++done);
        }
        var gone = _songs.Where(s => !File.Exists(s)).ToHashSet(StringComparer.Ordinal);
        foreach (var taken in _taken)
            _store.Library.PutBack(taken, gone);
        return failed;
    }
}
