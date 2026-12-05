using GZJam.Library;

namespace GZJam.App.ViewModels;

/// <summary>
/// Versions of the same song in the song list (#9): one row for a song, its other versions folded
/// under it behind a chip. Only in My music: a playlist, a server's songs and Files show each file.
/// </summary>
public sealed partial class LibraryViewModel
{
    /// <summary>The songs whose versions are unfolded, by version key, kept while browsing.</summary>
    private readonly HashSet<string> _openVersions = new(StringComparer.Ordinal);

    /// <summary>Each unfolded song's other versions as read from the library, until the list changes.</summary>
    private readonly Dictionary<string, IReadOnlyList<Track>> _versionsRead = new(StringComparer.Ordinal);

    /// <summary>Whether the list shown folds versions: My music's, not a playlist's.</summary>
    private bool FoldsVersions => Source == LibrarySource.MyMusic && SelectedPlaylist is null;

    /// <summary>Shows <paramref name="rows"/>, in their order, with versions folded.</summary>
    private void ShowRows(IReadOnlyList<Track> rows)
    {
        _versionsRead.Clear();
        ResultRows.Replace(Folded(rows, FoldsVersions));
    }

    /// <summary>
    /// The rows with each song's versions as one: the version the DJ chose to play first, else
    /// the most played, else a hearted one, else the first in the list's order, where that one
    /// sorts. A song unfolded has its other versions under it, all of them, matched or not.
    /// </summary>
    internal IReadOnlyList<Track> Folded(IReadOnlyList<Track> rows, bool fold)
    {
        Dictionary<string, Track>? top = null;
        if (fold)
        {
            foreach (Track track in rows)
            {
                if (track.VersionCount > 1 && track.VersionKey is { } key)
                {
                    top ??= new(StringComparer.Ordinal);
                    if (!top.TryGetValue(key, out Track? best) || Before(track, best))
                        top[key] = track;
                }
            }
        }
        if (top is null)
        {
            foreach (Track track in rows)
                Plain(track);
            return rows;
        }

        var shown = new List<Track>(rows.Count);
        foreach (Track track in rows)
        {
            if (track.VersionCount <= 1 || track.VersionKey is not { } key)
            {
                Plain(track);
                shown.Add(track);
                continue;
            }
            if (!ReferenceEquals(top[key], track))
                continue;   // one of the versions folded under it
            track.IsOtherVersion = false;
            track.HasVersionsChip = true;
            track.AreVersionsOpen = _openVersions.Contains(key);
            shown.Add(track);
            if (track.AreVersionsOpen)
                shown.AddRange(OtherVersions(key, track));
        }
        return shown;

        static void Plain(Track track)
        {
            track.HasVersionsChip = false;
            track.AreVersionsOpen = false;
            track.IsOtherVersion = false;
        }
    }

    /// <summary>Whether <paramref name="a"/> is the one for its song's row rather than <paramref name="b"/>, which came first.</summary>
    private static bool Before(Track a, Track b) =>
        a.IsFirstVersion != b.IsFirstVersion ? a.IsFirstVersion
        : a.PlayCount != b.PlayCount ? a.PlayCount > b.PlayCount
        : (a.Rating == Rating.Loved) && b.Rating != Rating.Loved;

    /// <summary>A song's versions other than <paramref name="row"/>, marked for under it: the list's own copy of each where it has one.</summary>
    private IReadOnlyList<Track> OtherVersions(string key, Track row)
    {
        if (!_versionsRead.TryGetValue(key, out IReadOnlyList<Track>? versions))
            _versionsRead[key] = versions = _database.VersionsOf(key);
        var others = new List<Track>(versions.Count);
        foreach (Track version in versions)
        {
            if (version.Path == row.Path)
                continue;
            Track shown = ResultFor(version.Path) ?? version;
            if (TonightSince() is { } since)
                shown.IsPlayedTonight = shown.LastPlayedUtc >= since;
            shown.HasVersionsChip = false;
            shown.AreVersionsOpen = false;
            shown.IsOtherVersion = true;
            others.Add(shown);
        }
        return others;
    }

    /// <summary>
    /// Unfolds or folds a song's versions in the list (its chip, → and ←), leaving the rest of the
    /// list where it is. <paramref name="track"/> is its row or one of the versions under it.
    /// Returns its row, or null if the list doesn't show it.
    /// </summary>
    public Track? ShowVersions(Track track, bool open)
    {
        if (track.VersionKey is not { } key)
            return null;
        int at = -1;
        for (int i = 0; i < ResultRows.Count; i++)
        {
            if (ResultRows[i].HasVersionsChip && ResultRows[i].VersionKey == key)
            {
                at = i;
                break;
            }
        }
        if (at < 0)
            return null;
        Track row = ResultRows[at];
        if (row.AreVersionsOpen == open)
            return row;
        if (open)
        {
            _openVersions.Add(key);
            row.AreVersionsOpen = true;
            ResultRows.Insert(at + 1, OtherVersions(key, row));
        }
        else
        {
            _openVersions.Remove(key);
            row.AreVersionsOpen = false;
            int count = 0;
            while (at + 1 + count < ResultRows.Count && ResultRows[at + 1 + count] is { IsOtherVersion: true } under && under.VersionKey == key)
                count++;
            ResultRows.RemoveAt(at + 1, count);
        }
        return row;
    }

    /// <summary>The chip clicked: the song's versions unfolded, or folded again.</summary>
    public Track? ToggleVersions(Track row) => ShowVersions(row, !row.AreVersionsOpen);
}
