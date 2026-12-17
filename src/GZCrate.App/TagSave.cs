using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// Writes tag changes into song files for GZCrate, and back again for Undo: the same writer GZJam
/// uses (#129), only the tags, never the audio. The library is updated to match at once: the
/// files are read again, their analysis kept (the audio didn't change), and any edit GZJam kept
/// for a field that's now in the file is let go, since the file says it now. Undo writes the old
/// values back and puts those edits back as they were.
/// </summary>
internal sealed class TagSave
{
    private readonly LibraryDatabase _database;
    private readonly Dictionary<string, IReadOnlyDictionary<string, string?>> _fileBefore = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (IReadOnlyDictionary<string, string?> Edits, IReadOnlyCollection<string> ForFile)> _editsBefore = new(StringComparer.Ordinal);

    private TagSave(LibraryDatabase database) => _database = database;

    /// <summary>How many files were written.</summary>
    public int Written => _fileBefore.Count;

    /// <summary>The files that couldn't be, and why ("the file is read-only").</summary>
    public IReadOnlyList<(string Path, string Why)> NotWritten { get; private set; } = [];

    private readonly List<string> _covers = [];

    /// <summary>The songs written.</summary>
    public IReadOnlyCollection<string> Paths => _fileBefore.Keys;

    /// <summary>The covers saved into albums' folders.</summary>
    public int CoversSaved => _covers.Count;

    /// <summary>Stopped before the last file (Stop, or GZJam opening): the files not reached keep their changes waiting.</summary>
    public bool Stopped { get; private set; }

    /// <summary>
    /// Writes <paramref name="changes"/> (by file) and updates the library; with <paramref name="covers"/>,
    /// saves each as its folder's picture too (never over one that's there). Run off the UI thread.
    /// </summary>
    public static TagSave Write(LibraryDatabase database, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string?>> changes,
        IEnumerable<(string Folder, byte[] Picture)>? covers = null, IProgress<int>? progress = null, CancellationToken stop = default)
    {
        var save = new TagSave(database);
        var failed = new List<(string, string)>();
        foreach (var (folder, picture) in covers ?? [])
        {
            string path = Path.Combine(folder, IsPng(picture) ? "folder.png" : "folder.jpg");
            try
            {
                if (AlbumArtFinder.FolderImage(folder) is null)
                {
                    using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                        file.Write(picture);
                    save._covers.Add(path);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failed.Add((path, e is UnauthorizedAccessException ? "the folder can't be written to" : "the picture couldn't be saved"));
            }
        }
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
        }
        save.NotWritten = failed;
        return save;
    }

    /// <summary>Puts every file written back as it was, and GZJam's edits for them. The files that couldn't be. Run off the UI thread.</summary>
    public IReadOnlyList<(string Path, string Why)> Undo(IProgress<int>? progress = null)
    {
        var failed = new List<(string, string)>();
        foreach (string cover in _covers)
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
        int done = 0;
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

    private static bool IsPng(byte[] picture) => picture is [0x89, (byte)'P', (byte)'N', (byte)'G', ..];
}
