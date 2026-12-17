using System.Security.Cryptography;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>The jobs the Covers window does.</summary>
internal enum CoverTask
{
    /// <summary>The folder's picture (folder.jpg, cover.jpg…) put into each song.</summary>
    IntoSongs,

    /// <summary>A song's cover saved as its folder's picture, where the folder has none.</summary>
    ToFolder,

    /// <summary>Covers bigger than a size swapped for smaller copies.</summary>
    Shrink,
}

/// <summary>What happens to one song, or one folder.</summary>
internal enum CoverOutcome
{
    Changes,
    AlreadyRight,
    Stays,
}

/// <summary>
/// One line of the plan: a song (or, saving to folders, the folder's picture to be), what it has
/// now and what it'll have, or why it stays. <see cref="Picture"/> is what's written.
/// </summary>
internal sealed record CoverStep(string Path, CoverOutcome Outcome, string Now, string WillBe, byte[]? Picture = null)
{
    public string Name => System.IO.Path.GetFileName(Path);

    /// <summary>Its folder, as the preview's groups show it.</summary>
    public string Folder => Previews.FolderOf(Path);
}

/// <summary>
/// Covers (#76): works out what a job does to the songs chosen, every file shown before anything
/// is written, then does it, and puts it back for Undo. Songs change through
/// <see cref="SafeTagWrite"/> (only the pictures, never the music); a folder's new picture is a
/// new file beside the songs, never over one that's there.
/// </summary>
internal sealed class CoverJob : IDisposable
{
    private readonly LibraryDatabase _database;
    private readonly TagBackups _songs = new();
    private readonly HashSet<string> _paths = new(StringComparer.Ordinal);
    private readonly List<(string Path, byte[] Picture)> _folderPictures = [];

    private CoverJob(LibraryDatabase database) => _database = database;

    /// <summary>How many files changed or were made.</summary>
    public int Changed => _songs.Count + _folderPictures.Count;

    /// <summary>The songs changed.</summary>
    public IReadOnlySet<string> Paths => _paths;

    /// <summary>The files that couldn't be, and why.</summary>
    public IReadOnlyList<(string Path, string Why)> NotChanged { get; private set; } = [];

    /// <summary>Stopped before the last file (Stop, or GZJam opening).</summary>
    public bool Stopped { get; private set; }

    // ───────────── The plan ─────────────

    /// <summary>What <paramref name="task"/> would do to these songs. Reads the files, and makes smaller copies to show their size.</summary>
    public static IReadOnlyList<CoverStep> Plan(IReadOnlyList<string> songs, CoverTask task, bool replace, int longest) => task switch
    {
        CoverTask.IntoSongs => IntoSongs(songs, replace),
        CoverTask.ToFolder => ToFolders(songs),
        _ => Shrink(songs, longest),
    };

    private static List<CoverStep> IntoSongs(IReadOnlyList<string> songs, bool replace)
    {
        var steps = new List<CoverStep>();
        var folders = new Dictionary<string, (string? Name, byte[]? Picture)>(StringComparer.Ordinal);
        foreach (string song in songs)
        {
            string folder = Path.GetDirectoryName(song)!;
            if (!folders.TryGetValue(folder, out var picture))
                folders[folder] = picture = FolderPicture(folder);
            var (pictures, why) = Read(song);
            if (why is not null)
            {
                steps.Add(new CoverStep(song, CoverOutcome.Stays, "", "Stays: " + why));
                continue;
            }
            string now = Now(pictures!);
            if (picture.Picture is not { } data)
                steps.Add(new CoverStep(song, CoverOutcome.Stays, now, "Stays: no picture in its folder"));
            else if (pictures!.Count > 0 && pictures[0].SequenceEqual(data))
                steps.Add(new CoverStep(song, CoverOutcome.AlreadyRight, now, "Already has the folder's picture"));
            else if (pictures.Count > 0 && !replace)
                steps.Add(new CoverStep(song, CoverOutcome.AlreadyRight, now, "Keeps the cover it has"));
            else
                steps.Add(new CoverStep(song, CoverOutcome.Changes, now, $"{picture.Name}, {CoverImages.Describe(data)}", data));
        }
        return steps;
    }

    private static List<CoverStep> ToFolders(IReadOnlyList<string> songs)
    {
        var steps = new List<CoverStep>();
        foreach (var group in songs.GroupBy(s => Path.GetDirectoryName(s)!, StringComparer.Ordinal))
        {
            string folder = group.Key;
            if (AlbumArtFinder.FolderImage(folder) is { } there)
            {
                steps.Add(new CoverStep(there, CoverOutcome.AlreadyRight, Path.GetFileName(there), "The folder has a picture already"));
                continue;
            }
            (string Song, byte[] Picture)? found = null;
            foreach (string song in group)
            {
                if (Read(song).Pictures is [var first, ..])
                {
                    found = (song, first);
                    break;
                }
            }
            if (found is not var (from, data))
            {
                steps.Add(new CoverStep(Path.Combine(folder, "folder.jpg"), CoverOutcome.Stays, "No picture", "Stays: no song here has a cover"));
                continue;
            }
            string? extension = SongCovers.MimeType(data) switch
            {
                "image/png" => ".png",
                "image/webp" => ".webp",
                "image/jpeg" => ".jpg",
                _ => null,
            };
            string path = Path.Combine(folder, "folder" + (extension ?? ".jpg"));
            steps.Add(extension is null
                ? new CoverStep(path, CoverOutcome.Stays, "No picture", "Stays: its songs' cover is a GIF")
                : new CoverStep(path, CoverOutcome.Changes, "No picture",
                    $"The cover of {Path.GetFileName(from)}, {CoverImages.Describe(data)}", data));
        }
        return steps;
    }

    private static List<CoverStep> Shrink(IReadOnlyList<string> songs, int longest)
    {
        var steps = new List<CoverStep>();
        var made = new Dictionary<string, byte[]?>(StringComparer.Ordinal);   // an album's songs mostly share one picture
        foreach (string song in songs)
        {
            if (SongCovers.KeepsItsSize(song))
            {
                steps.Add(new CoverStep(song, CoverOutcome.Stays, "", $"Stays: {Path.GetExtension(song).TrimStart('.').ToUpperInvariant()} files keep their size"));
                continue;
            }
            var (pictures, why) = Read(song);
            if (why is not null)
            {
                steps.Add(new CoverStep(song, CoverOutcome.Stays, "", "Stays: " + why));
                continue;
            }
            string now = Now(pictures!);
            if (pictures!.Count == 0)
            {
                steps.Add(new CoverStep(song, CoverOutcome.Stays, now, "Stays: no cover"));
                continue;
            }
            var smaller = pictures.Select(p => Smaller(p, longest, made)).ToList();
            if (smaller.All(s => s is null))
            {
                steps.Add(new CoverStep(song, CoverOutcome.AlreadyRight, now, $"Small enough: {longest:N0} pixels or less"));
                continue;
            }
            int index = smaller.FindIndex(s => s is not null);
            string willBe = CoverImages.Describe(smaller[index]!) + (pictures.Count > 1 ? $" ({pictures.Count} pictures)" : "");
            steps.Add(new CoverStep(song, CoverOutcome.Changes, now, willBe));
        }
        return steps;
    }

    private static byte[]? Smaller(byte[] picture, int longest, Dictionary<string, byte[]?> made)
    {
        string key = $"{longest}:{Convert.ToHexString(SHA256.HashData(picture))}";
        if (!made.TryGetValue(key, out var smaller))
            made[key] = smaller = CoverImages.Shrink(picture, longest);
        return smaller;
    }

    /// <summary>The folder's picture and its name, read once.</summary>
    private static (string? Name, byte[]? Picture) FolderPicture(string folder)
    {
        if (AlbumArtFinder.FolderImage(folder) is not { } path)
            return (null, null);
        try
        {
            byte[] data = File.ReadAllBytes(path);
            return CoverImages.Size(data) is null ? (null, null) : (Path.GetFileName(path), data);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (null, null);
        }
    }

    /// <summary>A song's pictures (the front cover first), or why they can't be read.</summary>
    private static (IReadOnlyList<byte[]>? Pictures, string? Why) Read(string song)
    {
        var (file, why) = SafeTagWrite.Open(song);
        if (file is null)
            return (null, why);
        using (file)
        {
            try
            {
                return (SongCovers.Pictures(file).Select(p => p.Data.Data).ToList(), null);
            }
            catch (Exception e) when (e is TagLib.CorruptFileException or NotSupportedException or ArgumentException or InvalidOperationException)
            {
                return (null, "its tags can't be read");
            }
        }
    }

    private static string Now(IReadOnlyList<byte[]> pictures) => pictures.Count switch
    {
        0 => "No cover",
        1 => CoverImages.Describe(pictures[0]),
        var n => $"{CoverImages.Describe(pictures[0])} ({n} pictures)",
    };

    // ───────────── Doing it ─────────────

    /// <summary>Does every step that changes, until <paramref name="stop"/>. Run off the window's thread.</summary>
    public static CoverJob Run(LibraryDatabase database, CoverTask task, int longest, IReadOnlyList<CoverStep> plan,
        IProgress<int>? progress = null, CancellationToken stop = default)
    {
        var job = new CoverJob(database);
        var failed = new List<(string, string)>();
        var made = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
        int done = 0;
        foreach (var step in plan.Where(s => s.Outcome == CoverOutcome.Changes))
        {
            if (stop.IsCancellationRequested)
            {
                job.Stopped = true;
                break;
            }
            if (task == CoverTask.ToFolder)
            {
                if (job.SaveFolderPicture(step.Path, step.Picture!) is { } why)
                    failed.Add((step.Path, why));
                progress?.Report(++done);
                continue;
            }
            var (backup, whyNot) = SafeTagWrite.Make(step.Path, task == CoverTask.IntoSongs
                ? file =>
                {
                    SongCovers.Put(file, step.Picture!);
                    return true;
                }
                : file => SongCovers.Swap(file, picture => Smaller(picture, longest, made)));
            progress?.Report(++done);
            if (whyNot is not null)
                failed.Add((step.Path, whyNot));
            if (backup is null)
                continue;
            database.TagsWritten(step.Path, backup.Before);
            job._songs.Add(backup);
            job._paths.Add(step.Path);
        }
        database.ReadTagsAgain(job.Paths);
        job.NotChanged = failed;
        return job;
    }

    private string? SaveFolderPicture(string path, byte[] picture)
    {
        try
        {
            if (AlbumArtFinder.FolderImage(Path.GetDirectoryName(path)!) is not null)
                return "the folder has a picture now";
            using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                file.Write(picture);
            _folderPictures.Add((path, picture));
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return e is UnauthorizedAccessException ? "the folder can't be written to" : "the picture couldn't be saved";
        }
    }

    /// <summary>Puts every song's old covers back, and takes away the folder pictures made. The files that couldn't be. Run off the window's thread.</summary>
    public IReadOnlyList<(string Path, string Why)> Undo(IProgress<int>? progress = null)
    {
        var failed = TagJob.Restore(_database, _songs, progress);
        _database.ReadTagsAgain(Paths);
        foreach (var (path, picture) in _folderPictures)
        {
            try
            {
                if (!File.Exists(path))
                    continue;
                if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(picture))
                {
                    failed.Add((path, "it changed since"));
                    continue;
                }
                File.Delete(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failed.Add((path, "the picture couldn't be taken away"));
            }
        }
        return failed;
    }

    public void Dispose() => _songs.Dispose();
}
