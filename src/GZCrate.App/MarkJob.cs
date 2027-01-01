using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// What the DJ gives songs in GZJam's library (#594): a heart, an energy, a label, a place in a
/// playlist. Kept in the library at once, as GZJam keeps it, and never in the files. Undo puts back
/// only what's still as it was left: what's been changed in GZJam since stays. Run off the UI thread.
/// </summary>
internal sealed partial class MarkJob
{
    private readonly Action _undo;

    private MarkJob(IReadOnlyCollection<string> paths, Action undo, bool playlists = false, bool labels = false) =>
        (Paths, _undo, ChangesPlaylists, ChangesLabels) = (paths, undo, playlists, labels);

    /// <summary>The songs changed; none when there was nothing to do.</summary>
    public IReadOnlyCollection<string> Paths { get; }

    /// <summary>There's something for Undo to take back.</summary>
    public bool Changed { get => field || Paths.Count > 0; private init; }

    /// <summary>The playlists are others now, or hold others.</summary>
    public bool ChangesPlaylists { get; }

    /// <summary>A label came, went or has another name.</summary>
    public bool ChangesLabels { get; }

    /// <summary>What was done, as the status bar says it: "Gave “Splanky” a heart."</summary>
    public string Said { get; private init; } = "";

    public void Undo() => _undo();

    /// <summary>Rates songs; those that are a music server's are starred there too, once GZJam is open (#286).</summary>
    public static MarkJob Rate(LibraryDatabase library, IReadOnlyList<string> paths, Rating rating, IReadOnlySet<long> serversNotTold, string said)
    {
        var were = paths.Select(p => (Path: p, library.GetMarks(p).Rating)).Where(s => s.Rating != rating).ToList();
        void Set(List<string> songs, Rating to)
        {
            library.SetRating(songs, to);
            var stars = library.GetServerSongsAt(songs).Where(s => !serversNotTold.Contains(s.ServerId)).ToList();
            if (stars.Count > 0)
                library.AddServerHeartsOut(stars.Select(s => (s.ServerId, s.SongId, to == Rating.Loved)));
        }
        var changed = were.Select(s => s.Path).ToList();
        if (changed.Count > 0)
            Set(changed, rating);
        return new MarkJob(changed, () =>
        {
            foreach (var group in were.Where(s => library.GetMarks(s.Path).Rating == rating).ToList().GroupBy(s => s.Rating))
                Set(group.Select(s => s.Path).ToList(), group.Key);
        }) { Said = said };
    }

    public static MarkJob SetEnergy(LibraryDatabase library, IReadOnlyList<string> paths, Energy energy, string said)
    {
        var were = paths.Select(p => (Path: p, library.GetMarks(p).Energy)).Where(s => s.Energy != energy).ToList();
        var changed = were.Select(s => s.Path).ToList();
        library.SetEnergy(changed, energy);
        return new MarkJob(changed, () =>
        {
            foreach (var group in were.Where(s => library.GetMarks(s.Path).Energy == energy).ToList().GroupBy(s => s.Energy))
                library.SetEnergy(group.Select(s => s.Path), group.Key);
        }) { Said = said };
    }

    /// <summary>Puts a label on songs, making it if it's new, or takes it off.</summary>
    public static MarkJob Label(LibraryDatabase library, IReadOnlyList<string> paths, string name, bool on, string said)
    {
        var have = library.GetFilesLabeled(name.Trim()).ToHashSet(StringComparer.Ordinal);
        var changed = paths.Where(p => have.Contains(p) != on).ToList();
        void Set(bool put)
        {
            if (put)
                library.AddLabel(changed, name);
            else
                library.RemoveLabel(changed, name);
        }
        if (changed.Count > 0)
            Set(on);
        return new MarkJob(changed, () => Set(!on), labels: true) { Said = said };
    }

    /// <summary>
    /// Renames a label, in the smart playlists that search for it too, as GZJam does; with a name another
    /// has, the two become one. Undo parts them again, and gives each playlist the search it had.
    /// </summary>
    public static MarkJob RenameLabel(LibraryDatabase library, string name, string newName)
    {
        var songs = library.GetFilesLabeled(name);
        bool merges = !string.Equals(name, newName.Trim(), StringComparison.OrdinalIgnoreCase) && library.GetLabels().Any(l => string.Equals(l.Name, newName.Trim(), StringComparison.OrdinalIgnoreCase));
        var had = merges ? library.GetFilesLabeled(newName.Trim()).ToHashSet(StringComparer.Ordinal) : [];
        string? stored = library.RenameLabel(name, newName);
        var searches = library.GetPlaylists().Where(p => p.IsSmart).ToDictionary(p => p.Id, p => p.Search!);
        if (stored is not null)
            library.RenameLabelInSmartPlaylists(name, stored);
        var follow = library.GetPlaylists().Where(p => p.IsSmart && searches.GetValueOrDefault(p.Id) is { } was && was != p.Search)
            .Select(p => (p.Id, Was: searches[p.Id], Now: p.Search)).ToList();
        return new MarkJob(stored is null ? [] : songs, () =>
        {
            var now = library.GetPlaylists().Where(p => p.IsSmart).ToDictionary(p => p.Id, p => p.Search);
            foreach (var (id, was, _) in follow.Where(f => now.GetValueOrDefault(f.Id) == f.Now))
                library.SetPlaylistSearch(id, was);
            if (!merges)
            {
                library.RenameLabel(stored!, name);
                return;
            }
            library.AddLabel(songs, name);
            library.RemoveLabel(songs.Where(s => !had.Contains(s)), stored!);
        }, playlists: follow.Count > 0, labels: true) { Renamed = stored is null ? null : (name, stored), Said = merges ? $"The label {name} is one with {stored} now." : $"The label {name} is {stored} now." };
    }

    /// <summary>Adds songs at a playlist's end, but for those in it already.</summary>
    public static MarkJob AddTo(LibraryDatabase library, PlaylistInfo playlist, IReadOnlyList<string> paths, Func<int, string> said)
    {
        var have = library.GetPlaylistEntries(playlist.Id).Select(e => e.Path).ToHashSet(StringComparer.Ordinal);
        var adding = paths.Where(p => !have.Contains(p)).ToList();
        if (adding.Count > 0)
            library.AddToPlaylist(playlist.Id, adding);
        return new MarkJob(adding, () => TakeBack(library, playlist.Id, adding), playlists: true) { Said = said(adding.Count) };
    }

    /// <summary>Takes songs out again, the last of each. By song, as an entry taken out and put back since is another.</summary>
    private static void TakeBack(LibraryDatabase library, long playlist, IReadOnlyList<string> songs)
    {
        var last = library.GetPlaylistEntries(playlist).GroupBy(e => e.Path, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Last().EntryId, StringComparer.Ordinal);
        library.RemoveFromPlaylist(playlist, songs.Where(last.ContainsKey).Select(s => last[s]));
    }

    /// <summary>Takes songs out of a playlist, however often they're in it. Undo puts each back where it was.</summary>
    public static MarkJob TakeOut(LibraryDatabase library, PlaylistInfo playlist, IReadOnlyList<string> paths, Func<int, string> said)
    {
        var leaving = paths.ToHashSet(StringComparer.Ordinal);
        var gone = library.GetPlaylistEntries(playlist.Id).Select((e, at) => (e.EntryId, e.Path, At: at)).Where(e => leaving.Contains(e.Path)).ToList();
        library.RemoveFromPlaylist(playlist.Id, gone.Select(e => e.EntryId));
        var songs = gone.Select(e => e.Path).Distinct(StringComparer.Ordinal).ToList();
        return new MarkJob(songs, () =>
        {
            foreach (var (_, path, at) in gone)
                library.AddToPlaylist(playlist.Id, [path], at);
        }, playlists: true) { Said = said(songs.Count) };
    }

    /// <summary>Makes a playlist of songs. Undo takes it away again, unless others were put in since.</summary>
    public static MarkJob NewPlaylist(LibraryDatabase library, string name, long? folder, IReadOnlyList<string> paths, Func<string, string> said)
    {
        var made = library.CreatePlaylist(name, folder);
        if (paths.Count > 0)
            library.AddToPlaylist(made.Id, paths);
        return new MarkJob(paths, () =>
        {
            TakeBack(library, made.Id, paths);
            if (library.GetPlaylistEntries(made.Id).Count == 0)
                library.DeletePlaylist(made.Id);
        }, playlists: true) { Changed = true, Said = said(made.Name), Made = made };
    }

    /// <summary>A label's old name and its new one.</summary>
    public (string From, string To)? Renamed { get; private init; }

    /// <summary>The playlist made.</summary>
    public PlaylistInfo? Made { get; private init; }

    /// <summary>The folder of playlists made.</summary>
    public long? MadeFolder { get; private init; }
}
