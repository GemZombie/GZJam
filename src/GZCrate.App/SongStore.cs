using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// What the jobs tell of the files they change (#547). A song in GZJam's library is followed there: its
/// tags are read again, and its hearts, cues and playlists stay with it when its file is renamed.
/// A song that isn't has only its file: the library is never told of it, so one job can do a
/// folder with both, and GZJam's library isn't written for songs it doesn't have.
/// </summary>
internal sealed class SongStore(LibraryDatabase library)
{
    private static readonly Dictionary<string, string?> s_none = [];

    public LibraryDatabase Library { get; } = library;

    public static implicit operator SongStore(LibraryDatabase library) => new(library);

    /// <summary>Whether GZJam's library has the song.</summary>
    public bool Has(string path) => Library.FindTrack(path) is not null;

    /// <summary>The song as GZJam has it, or as its file says; null when neither does.</summary>
    public Track? Find(string path) => Library.FindTrack(path) ?? Read(path);

    /// <summary>The songs as GZJam has them, or as their files say; without those that are gone.</summary>
    public Dictionary<string, Track> Find(IReadOnlyList<string> paths)
    {
        var found = Library.FindTracks(paths);
        foreach (string path in paths)
        {
            if (!found.ContainsKey(path) && Read(path) is { } track)
                found[path] = track;
        }
        return found;
    }

    /// <summary>A song GZJam doesn't have, from its own tags; null when it's gone.</summary>
    private Track? Read(string path)
    {
        try
        {
            return File.Exists(path) ? Library.TrackForFile(path) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>GZJam's own edits for the song; none for one it doesn't have.</summary>
    public (IReadOnlyDictionary<string, string?> Edits, IReadOnlyCollection<string> ForFile) EditsOf(string path) =>
        Has(path) ? (Library.GetTagEdits(path), Library.GetEditsForFile(path).Keys.ToList()) : (s_none, []);

    /// <summary>The file's tags were written, not its music: what GZJam worked out from the music still holds.</summary>
    public void TagsWritten(string path, FileVersion before)
    {
        if (Has(path))
            Library.TagsWritten(path, before);
    }

    /// <summary>The changes are in the file now, so GZJam's own edits of those tags aren't needed.</summary>
    public void EditsWritten(string path, IReadOnlyDictionary<string, string?> written)
    {
        if (Has(path))
            Library.EditsWritten(path, written);
    }

    /// <summary>GZJam's own edits put back as they were.</summary>
    public void PutEditsBack(string path, IReadOnlyDictionary<string, string?> edits, IReadOnlyCollection<string> forFile)
    {
        if (Has(path))
            Library.SetTagEdits(path, edits, forFile);
    }

    public void ReadTagsAgain(IEnumerable<string> paths)
    {
        var known = Library.FindTracks(paths).Keys.ToList();
        if (known.Count > 0)
            Library.ReadTagsAgain(known);
    }

    /// <summary>A song's file is somewhere else now.</summary>
    public void Renamed(string from, string to) => Renamed([(from, to)]);

    /// <summary>
    /// GZJam's songs follow their files. One moved out of the music folders leaves the library, and one
    /// moved in joins it (#564); what GZJam keeps for a song (in a playlist, say) goes along either way.
    /// </summary>
    public void Renamed(IReadOnlyList<(string From, string To)> files)
    {
        var roots = Library.GetRoots();
        bool InMusic(string path) => roots.Any(r => LibraryScanner.IsInside(path, r.Path));
        var known = Library.FindTracks(files.Select(f => f.From).ToList());
        var library = files.ToLookup(f => known.ContainsKey(f.From));
        var stays = library[true].ToLookup(f => InMusic(f.To));
        if (stays[true].ToList() is { Count: > 0 } within)
            Library.RenameSongFiles(within);
        if (stays[false].ToList() is { Count: > 0 } outside)
            Library.MoveSongFilesOut(outside);
        var others = library[false].ToList();
        if (others.Count == 0)
            return;
        var kept = Library.KeptFor(others.Select(f => f.From).ToList()).ToHashSet(StringComparer.Ordinal);
        if (kept.Count > 0)
            Library.MoveSongFiles(others.Where(f => kept.Contains(f.From)).ToList());
        if (others.Where(f => InMusic(f.To) && !InMusic(f.From)).Select(f => f.To).ToList() is { Count: > 0 } joining)
            new LibraryScanner(Library).AddFiles(joining);
    }
}
