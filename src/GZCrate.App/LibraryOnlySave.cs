using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// Keeps tag changes in GZJam's library alone (#548), as an edit in GZJam's song info is kept: over
/// what the file says, until the DJ writes it into the file or forgets it. No file is touched, so
/// it works for songs on a drive that isn't here, too. Undo puts back only what's still as it was
/// left: an edit made in GZJam since stays.
/// </summary>
internal sealed class LibraryOnlySave
{
    private sealed record Kept(IReadOnlyDictionary<string, string?> Written, IReadOnlyDictionary<string, string?> Shown,
        IReadOnlyDictionary<string, string?> Edits, IReadOnlyCollection<string> ForFile);

    private readonly SongStore _store;
    private readonly Dictionary<string, Kept> _songs = new(StringComparer.Ordinal);

    private LibraryOnlySave(SongStore store) => _store = store;

    /// <summary>The songs changed.</summary>
    public IReadOnlyCollection<string> Paths => _songs.Keys;

    /// <summary>Stopped before the last song (Stop, or GZJam opening): the ones not reached keep their changes waiting.</summary>
    public bool Stopped { get; private set; }

    /// <summary>Keeps <paramref name="changes"/> (by song) in the library. Run off the UI thread.</summary>
    public static LibraryOnlySave Write(SongStore store, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string?>> changes,
        IProgress<int>? progress = null, CancellationToken stop = default)
    {
        var save = new LibraryOnlySave(store);
        int done = 0;
        foreach (var (path, fields) in changes)
        {
            if (stop.IsCancellationRequested)
            {
                save.Stopped = true;
                break;
            }
            progress?.Report(++done);
            if (store.Library.FindTrack(path) is not { } track)
                continue;
            var (edits, forFile) = store.EditsOf(path);
            var shown = fields.Keys.ToDictionary(f => f, f => SongFields.ValueOf(track, f), StringComparer.Ordinal);
            store.Library.EditTags([path], fields);
            save._songs[path] = new Kept(fields, shown, edits, forFile);
        }
        return save;
    }

    /// <summary>Puts the songs' tags back as they were. The ones changed since, and why. Run off the UI thread.</summary>
    public IReadOnlyList<(string Path, string Why)> Undo(IProgress<int>? progress = null)
    {
        var failed = new List<(string, string)>();
        int done = 0;
        foreach (var (path, kept) in _songs)
        {
            progress?.Report(++done);
            var (now, nowForFile) = _store.EditsOf(path);
            var edits = new Dictionary<string, string?>(now, StringComparer.Ordinal);
            var forFile = nowForFile.ToHashSet(StringComparer.Ordinal);
            var back = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var (field, value) in kept.Written)
            {
                if (!now.TryGetValue(field, out string? current) || current != value)
                    continue;   // changed in GZJam since, or written into the file
                edits.Remove(field);
                forFile.Remove(field);
                back[field] = kept.Shown[field];
                foreach (var (was, before) in kept.Edits.Where(e => SongFields.Same(e.Key, field)))
                {
                    edits[was] = before;
                    if (kept.ForFile.Contains(was))
                        forFile.Add(was);
                }
            }
            if (back.Count < kept.Written.Count)
                failed.Add((path, "it changed since"));
            if (back.Count == 0)
                continue;
            _store.Library.EditTags([path], back);   // shown again even when the file isn't here to read
            _store.PutEditsBack(path, edits, forFile);
        }
        return failed;
    }
}

/// <summary>Where Save puts the tags of GZJam's songs, kept from one run to the next.</summary>
internal sealed record SaveSettings
{
    /// <summary><i>Library only</i> was on, rather than <i>Into the files</i>.</summary>
    public bool LibraryOnly { get; init; }

    public static string DefaultFile => Path.Combine(GZJamPaths.SettingsDirectory, "gzcrate-save.json");
}
