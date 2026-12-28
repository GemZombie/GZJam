using GZJam.Library;

namespace GZJam.App.ViewModels;

/// <summary>Smart playlists (#455) in the song list: a search kept by name, opened like a playlist.</summary>
public sealed partial class LibraryViewModel
{
    /// <summary>The open playlist is a search kept by name: no order of its own, nor songs to add or take out.</summary>
    public bool IsSmartPlaylistOpen => SelectedPlaylist is { IsSmart: true };

    /// <summary>The open playlist is songs in an order: numbered, added to and reordered.</summary>
    public bool IsSongPlaylistOpen => SelectedPlaylist is { IsSmart: false };

    /// <summary>
    /// What's in the search box, and where it's looking, as a smart playlist would keep them. In an
    /// open smart playlist, its search with this one. Null with no search, and where one can't be
    /// kept: a playlist of songs, a server, or the computer's files.
    /// </summary>
    public (string Search, string? In)? SearchToSave
    {
        get
        {
            if (LibraryDatabase.TidySearch(SearchText) is not { Length: > 0 } search || SelectedServerPlaylist is not null)
                return null;
            if (SelectedPlaylist is { } open)
                return open.Search is { } within ? ($"{within} {search}", open.SearchIn) : null;
            return Source switch
            {
                LibrarySource.Servers or LibrarySource.Files => null,
                _ when SelectedFolder is { IsFolder: true } folder => (search, folder.Node.FullPath),
                LibrarySource.ITunes => SelectedFolder?.Node.PlaylistId is null ? (search, LibraryDatabase.InITunes) : null,
                _ => (search, null),
            };
        }
    }

    /// <summary>Where a smart playlist looks, by name: "My music", "iTunes", or its folder's.</summary>
    public string PlaceName(string? searchIn) =>
        searchIn == LibraryDatabase.InITunes && ITunesName is { } name ? name : PlaylistInfo.PlaceName(searchIn);

    /// <summary>Reads a playlist's songs. Made on the window's thread; what it returns can run on any.</summary>
    internal Func<IReadOnlyList<Track>> PlaylistReader(PlaylistInfo playlist)
    {
        var (near, venue, notIn) = (NearBpm, Venue, NotMyMusic);
        return () => _database.Search(null, nearBpm: near, playlist: playlist.Id, notInRoots: notIn, venue: venue);
    }

    /// <summary>Whether the open smart playlist filters on <paramref name="field"/>, either way round.</summary>
    private bool OpenSearchHas(string field) =>
        SelectedPlaylist?.Search is { } search && LibraryDatabase.SearchTokens(search).Any(t => IsFieldFilter(t, field));

    /// <summary>"14 songs · 46:20 · 3 played tonight · bpm:120-140 rating:yes": the search last, as it can be long.</summary>
    private string SmartSummary(PlaylistInfo playlist)
    {
        string search = playlist.SearchIn is null ? playlist.Search! : $"{playlist.Search} in {PlaceName(playlist.SearchIn)}";
        if (!Equals(_shownKey, ResultsKey()))
            return search;   // its songs are still being found
        string songs = Results.Count == 1 ? "1 song" : $"{Format.Count(Results.Count)} songs";
        if (!string.IsNullOrWhiteSpace(SearchText))
            return $"{songs} {(Results.Count == 1 ? "matches" : "match")} · {search}";
        int played = Results.Count(t => t.IsPlayedTonight), missing = Results.Count(t => t.IsMissing);
        return songs + (Results.Count > 0 ? $" · {Format.Duration(Results.Aggregate(TimeSpan.Zero, (sum, t) => sum + t.Duration))}" : "")
            + (played > 0 ? $" · {played} played tonight" : "") + (missing > 0 ? $" · {missing} missing" : "") + $" · {search}";
    }
}
