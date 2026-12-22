using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// Writes tag changes into song files for GZCrate, and back again for Undo: the same writer GZJam
/// uses (#129), only the tags, never the audio. The library is updated to match at once: the
/// files are read again, their analysis kept (the audio didn't change), and any edit GZJam kept
/// for a field that's now in the file is let go, since the file says it now. Undo writes the old
/// values back and puts those edits back as they were. A cover from MusicBrainz goes where the
/// album's cover was (#514): the folder's picture, kept for Undo, and the songs' front covers,
/// changed as the Covers job changes them (only the picture, never the music).
/// </summary>
internal sealed class TagSave : IDisposable
{
    private readonly LibraryDatabase _database;
    private readonly Dictionary<string, IReadOnlyDictionary<string, string?>> _fileBefore = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (IReadOnlyDictionary<string, string?> Edits, IReadOnlyCollection<string> ForFile)> _editsBefore = new(StringComparer.Ordinal);

    private TagSave(LibraryDatabase database) => _database = database;

    /// <summary>The files that couldn't be, and why ("the file is read-only").</summary>
    public IReadOnlyList<(string Path, string Why)> NotWritten { get; private set; } = [];

    // Folder pictures made (Old null) or put in place of one (its name and bytes kept for Undo).
    private readonly List<(string New, byte[] Picture, string? Old, byte[]? OldPicture)> _folderPictures = [];
    private readonly TagBackups _songCovers = new();
    private readonly HashSet<string> _paths = new(StringComparer.Ordinal);

    /// <summary>The songs written: their tags, their cover or both.</summary>
    public IReadOnlyCollection<string> Paths => _paths;

    /// <summary>How many files were written.</summary>
    public int Written => _paths.Count;

    /// <summary>How many writes Undo puts back: each file's tags and each song's cover.</summary>
    public int Work => _fileBefore.Count + _songCovers.Count;

    /// <summary>The covers saved into albums' folders where they had none.</summary>
    public int CoversSaved => _folderPictures.Count(f => f.Old is null);

    /// <summary>The albums whose cover was put in place of the one they had.</summary>
    public int CoversReplaced { get; private set; }

    /// <summary>The songs whose front cover was.</summary>
    public int SongCoversReplaced => _songCovers.Count;

    /// <summary>Stopped before the last file (Stop, or GZJam opening): the files not reached keep their changes waiting.</summary>
    public bool Stopped { get; private set; }

    /// <summary>
    /// Writes <paramref name="changes"/> (by file) and updates the library; with <paramref name="covers"/>,
    /// puts each where its album's cover is (<see cref="AlbumCover"/>). Run off the UI thread.
    /// </summary>
    public static TagSave Write(LibraryDatabase database, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string?>> changes,
        IEnumerable<AlbumCover>? covers = null, IProgress<int>? progress = null, CancellationToken stop = default)
    {
        var save = new TagSave(database);
        var failed = new List<(string, string)>();
        int done = 0;
        foreach (var (path, fields) in changes)
        {
            if (stop.IsCancellationRequested)
            {
                save.Stopped = true;
                break;
            }
            progress?.Report(++done);
            var old = TagWriter.ReadFields(path, fields.Keys);
            if (old is null || FileVersion.Of(path) is not { } version)
            {
                failed.Add((path, "the file isn't there"));
                continue;
            }
            var edits = database.GetTagEdits(path);
            var forFile = database.GetEditsForFile(path).Keys.ToList();
            if (TagWriter.Write(path, fields) is { } why)
            {
                failed.Add((path, why));
                continue;
            }
            database.TagsWritten(path, version);
            save._fileBefore[path] = old;
            save._editsBefore[path] = (edits, forFile);
            database.ClearTagEdits([path], fields.Keys);   // reads the file again
            save._paths.Add(path);
        }
        // The covers after the tags, so Undo (in the other order) finds each file as it left it.
        foreach (var cover in save.Stopped ? [] : covers ?? [])
            save.SaveCover(cover, failed);
        save.NotWritten = failed;
        return save;
    }

    private void SaveCover(AlbumCover cover, List<(string, string)> failed)
    {
        if (cover.Nothing)
            return;
        bool replaced = false;
        string path = Path.Combine(cover.Folder, AlbumCover.NewName(cover.FolderPicture, cover.Picture));
        try
        {
            if (cover.FolderPicture is not { } old)
            {
                // Its first cover: never over a picture put there since.
                if (!cover.Replaces && AlbumArtFinder.FolderImage(cover.Folder) is null)
                {
                    using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                        file.Write(cover.Picture);
                    _folderPictures.Add((path, cover.Picture, null, null));
                }
            }
            else if (File.Exists(old))
            {
                byte[] before = File.ReadAllBytes(old);
                if (!string.Equals(path, old, StringComparison.OrdinalIgnoreCase) && File.Exists(path))
                    throw new IOException();   // "cover.jpg" for "cover.png", with a cover.jpg there already: left alone
                WritePicture(path, cover.Picture);
                if (!string.Equals(path, old, StringComparison.OrdinalIgnoreCase))
                    BusyFile.Delete(old);
                _folderPictures.Add((path, cover.Picture, old, before));
                replaced = true;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            failed.Add((path, e is UnauthorizedAccessException ? "the folder can't be written to" : "the picture couldn't be saved"));
        }
        foreach (string song in cover.Songs)
        {
            var (backup, why) = SafeTagWrite.Make(song, file => SongCovers.ReplaceFront(file, cover.Picture));
            if (why is not null)
                failed.Add((song, why));
            if (backup is null)
                continue;
            _database.TagsWritten(song, backup.Before);
            _songCovers.Add(backup);
            _paths.Add(song);
            replaced = true;
        }
        _database.ReadTagsAgain(cover.Songs.Where(_paths.Contains).ToList());
        if (replaced)
            CoversReplaced++;
    }

    /// <summary>Puts every file written back as it was, and GZJam's edits for them. The files that couldn't be. Run off the UI thread.</summary>
    public IReadOnlyList<(string Path, string Why)> Undo(IProgress<int>? progress = null)
    {
        // The covers first: they were written last.
        var failed = TagJob.Restore(_database, _songCovers, progress);
        _database.ReadTagsAgain(_songCovers.All.Select(b => b.Path).ToList());
        foreach (var (path, picture, old, oldPicture) in _folderPictures)
        {
            try
            {
                if (File.Exists(path) && !File.ReadAllBytes(path).AsSpan().SequenceEqual(picture))
                {
                    failed.Add((path, "it changed since"));
                    continue;
                }
                if (old is not null)
                {
                    WritePicture(old, oldPicture!);
                    if (!string.Equals(path, old, StringComparison.OrdinalIgnoreCase))
                        BusyFile.Delete(path);
                }
                else
                {
                    BusyFile.Delete(path);
                }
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
            _database.TagsWritten(path, version);
            var (edits, forFile) = _editsBefore[path];
            _database.SetTagEdits(path, edits, forFile);   // reads the file again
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
