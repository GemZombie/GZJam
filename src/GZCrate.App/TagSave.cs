using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// Writes tag changes into song files for GZCrate, and back again for Undo: the same writer GZJam
/// uses (#129), only the tags, never the audio. The library is updated to match at once: the
/// files are read again, their analysis kept (the audio didn't change), and any edit GZJam kept
/// for a field that's now in the file is let go, since the file says it now. Undo writes the old
/// values back and puts those edits back as they were. A new cover goes into the songs (#568),
/// changed as the Covers job changes them (only the picture, never the music). Where every song of
/// a folder has it now, it takes the place of the folder's own picture too (#514), if there is one,
/// so apps that show that one don't show the old cover; no new picture is left beside the songs.
/// </summary>
internal sealed class TagSave : IDisposable
{
    private readonly SongStore _store;
    private readonly Dictionary<string, IReadOnlyDictionary<string, string?>> _fileBefore = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (IReadOnlyDictionary<string, string?> Edits, IReadOnlyCollection<string> ForFile)> _editsBefore = new(StringComparer.Ordinal);

    private TagSave(SongStore store) => _store = store;

    /// <summary>The files that couldn't be, and why ("the file is read-only").</summary>
    public IReadOnlyList<(string Path, string Why)> NotWritten { get; private set; } = [];

    // Folders' pictures replaced: the old one's name and bytes kept for Undo.
    private readonly List<(string New, byte[] Picture, string Old, byte[] OldPicture)> _folderPictures = [];
    private readonly TagBackups _songCovers = new();
    private readonly HashSet<string> _paths = new(StringComparer.Ordinal);

    /// <summary>The songs written: their tags, their cover or both.</summary>
    public IReadOnlyCollection<string> Paths => _paths;

    /// <summary>How many files were written.</summary>
    public int Written => _paths.Count;

    /// <summary>How many writes Undo puts back: each file's tags and each song's cover.</summary>
    public int Work => _fileBefore.Count + _songCovers.Count;

    /// <summary>The songs a new cover was put into.</summary>
    public int CoversPut => _songCovers.Count;

    /// <summary>The folders' pictures a new cover took the place of, as they were called.</summary>
    public IReadOnlyList<string> FolderPictures => _folderPictures.Select(f => f.Old).ToList();

    /// <summary>The songs that have their new cover now: put in, or there already.</summary>
    public IReadOnlySet<string> Covered => _covered;

    private readonly HashSet<string> _covered = new(StringComparer.Ordinal);

    /// <summary>Stopped before the last file (Stop, or GZJam opening): the files not reached keep their changes waiting.</summary>
    public bool Stopped { get; private set; }

    /// <summary>
    /// Writes <paramref name="changes"/> and the new <paramref name="covers"/> (both by file) and
    /// updates the library. Run off the UI thread.
    /// </summary>
    public static TagSave Write(SongStore store, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string?>> changes,
        IReadOnlyDictionary<string, byte[]>? covers = null, IProgress<int>? progress = null, CancellationToken stop = default)
    {
        var save = new TagSave(store);
        var failed = new List<(string, string)>();
        int done = 0;
        var none = new Dictionary<string, string?>();
        foreach (string path in changes.Keys.Union(covers?.Keys ?? [], StringComparer.Ordinal))
        {
            if (stop.IsCancellationRequested)
            {
                save.Stopped = true;
                break;
            }
            progress?.Report(++done);
            // The cover after the tags, so Undo (in the other order) finds the file as it left it.
            if (save.WriteTags(path, changes.GetValueOrDefault(path) ?? none, failed) && covers is not null && covers.TryGetValue(path, out byte[]? cover))
                save.WriteCover(path, cover, failed);
        }
        if (covers is not null)
            save.WriteFolderPictures(covers, failed);
        save.NotWritten = failed;
        return save;
    }

    /// <summary>Writes a song's tags; false when it couldn't be.</summary>
    private bool WriteTags(string path, IReadOnlyDictionary<string, string?> fields, List<(string, string)> failed)
    {
        if (fields.Count == 0)
            return true;
        var old = TagWriter.ReadFields(path, fields.Keys);
        if (old is null || FileVersion.Of(path) is not { } version)
        {
            failed.Add((path, "the file isn't there"));
            return false;
        }
        var kept = _store.EditsOf(path);
        if (TagWriter.Write(path, fields) is { } why)
        {
            failed.Add((path, why));
            return false;
        }
        _store.TagsWritten(path, version);
        _fileBefore[path] = old;
        _editsBefore[path] = kept;
        _store.EditsWritten(path, fields);   // reads the file again
        _paths.Add(path);
        return true;
    }

    private void WriteCover(string path, byte[] cover, List<(string, string)> failed)
    {
        var (backup, why) = SafeTagWrite.Make(path, file => SongCovers.SetFront(file, cover));
        if (why is not null)
        {
            failed.Add((path, why));
            return;
        }
        _covered.Add(path);
        if (backup is null)
            return;   // it had this one
        _store.TagsWritten(path, backup.Before);
        _songCovers.Add(backup);
        _paths.Add(path);
        _store.ReadTagsAgain([path]);
    }

    /// <summary>The picture beside the songs, in each folder where every song has the same new cover now.</summary>
    private void WriteFolderPictures(IReadOnlyDictionary<string, byte[]> covers, List<(string, string)> failed)
    {
        foreach (var songs in _covered.GroupBy(p => Path.GetDirectoryName(p)!, StringComparer.Ordinal))
        {
            byte[] cover = covers[songs.First()];
            if (!songs.All(s => covers[s].AsSpan().SequenceEqual(cover)) || AlbumArtFinder.FolderImage(songs.Key) is not { } old)
                continue;
            string path = Path.Combine(songs.Key, NewCover.FileName(old, cover));
            bool renamed = !string.Equals(path, old, StringComparison.OrdinalIgnoreCase);
            try
            {
                var given = songs.Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (Directory.EnumerateFiles(songs.Key).Where(LibraryScanner.IsAudioFile).Any(f => !given.Contains(Path.GetFileName(f)) && !NewCover.IsIn(f, cover)))
                    continue;   // other songs show it
                byte[] before = File.ReadAllBytes(old);
                if (before.AsSpan().SequenceEqual(cover))
                    continue;
                if (renamed && File.Exists(path))
                    throw new IOException();   // "cover.jpg" for "cover.png", with a cover.jpg there already: left alone
                WritePicture(path, cover);
                if (renamed)
                    BusyFile.Delete(old);
                _folderPictures.Add((path, cover, old, before));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failed.Add((path, e is UnauthorizedAccessException ? "the folder can't be written to" : "the picture couldn't be saved"));
            }
        }
    }

    /// <summary>Puts every file written back as it was, and GZJam's edits for them. The files that couldn't be. Run off the UI thread.</summary>
    public IReadOnlyList<(string Path, string Why)> Undo(IProgress<int>? progress = null)
    {
        // The covers first: they were written last.
        var failed = TagJob.Restore(_store, _songCovers, progress);
        _store.ReadTagsAgain(_songCovers.All.Select(b => b.Path).ToList());
        foreach (var (path, picture, old, oldPicture) in _folderPictures)
        {
            try
            {
                if (File.Exists(path) && !File.ReadAllBytes(path).AsSpan().SequenceEqual(picture))
                {
                    failed.Add((path, "it changed since"));
                    continue;
                }
                WritePicture(old, oldPicture);
                if (!string.Equals(path, old, StringComparison.OrdinalIgnoreCase))
                    BusyFile.Delete(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failed.Add((path, "the picture couldn't be put back"));
            }
        }
        int done = _songCovers.Count;
        foreach (var (path, old) in _fileBefore)
        {
            progress?.Report(++done);
            if (FileVersion.Of(path) is not { } version)
            {
                failed.Add((path, "the file isn't there"));
                continue;
            }
            if (TagWriter.Write(path, old) is { } why)
            {
                failed.Add((path, why));
                continue;
            }
            _store.TagsWritten(path, version);
            var (edits, forFile) = _editsBefore[path];
            _store.PutEditsBack(path, edits, forFile);   // reads the file again
        }
        return failed;
    }

    /// <summary>Writes a picture whole beside <paramref name="path"/>, then moves it into its place: never half a picture.</summary>
    private static void WritePicture(string path, byte[] picture)
    {
        string temporary = path + ".gzcrate";
        File.WriteAllBytes(temporary, picture);
        try
        {
            BusyFile.Replace(temporary, path);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    public void Dispose() => _songCovers.Dispose();
}
