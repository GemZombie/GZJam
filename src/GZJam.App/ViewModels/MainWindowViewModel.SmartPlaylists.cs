using GZJam.Library;

namespace GZJam.App.ViewModels;

/// <summary>
/// Smart playlists (#455): the search in the box kept by name among the playlists. Its songs are
/// found again each time it's opened, queued, played, exported or sent, in the order the DJ sorted
/// its list by, and read off the window's thread, as a search is: there can be thousands.
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>
    /// Asks for a name, then keeps the search as a smart playlist, in the folder a new playlist
    /// goes in, sorted as the list is now, and opens it. Null (saying how) with no search to keep.
    /// </summary>
    public async Task<PlaylistInfo?> SaveSmartPlaylistAsync()
    {
        if (Library.SearchToSave is not var (search, searchIn))
        {
            ShowNotice("Search My music first (type words, or choose filters), then Filter › Save as smart playlist…", 8);
            return null;
        }
        if (PromptAsync is null)
            return null;
        AppSettings.ListSort? sort = SortFor(Library.SortKey);
        long? folderId = Library.NewPlaylistFolder;
        string message = $"The songs matching  {search}  in {Library.PlaceName(searchIn)}, found again each time you open it."
            + (folderId is null ? "" : $" In {FolderPathText(folderId)}.");
        if (await PromptAsync("New smart playlist", message, "Save", search) is not { } name || string.IsNullOrWhiteSpace(name))
            return null;
        PlaylistInfo playlist = _database.CreateSmartPlaylist(name, search, searchIn, folderId);
        RememberSort(LibraryViewModel.PlaylistSortKey(playlist.Id), sort);
        OpenFolder(folderId);
        Log.Info($"Smart playlist \"{playlist.Name}\" made: {search} in {searchIn ?? "My music"}");
        Library.RefreshPlaylists();
        Library.SearchText = "";   // it's the playlist's now
        Library.OpenPlaylist(playlist.Id);
        return playlist;
    }

    /// <summary>Asks for a smart playlist's search, as it is now, to change it.</summary>
    public async Task ChangePlaylistSearchAsync(PlaylistInfo playlist)
    {
        if (PromptAsync is null || playlist.Search is not { } now
            || await PromptAsync($"What \"{playlist.Name}\" searches for", $"Words and filters, as in the search box. It looks in {Library.PlaceName(playlist.SearchIn)}.",
                "Save", now) is not { } search
            || LibraryDatabase.TidySearch(search) is not { Length: > 0 } tidy || tidy == now)
            return;
        _database.SetPlaylistSearch(playlist.Id, tidy);
        Log.Info($"Smart playlist \"{playlist.Name}\" searches for {tidy} (was {now})");
        Library.RefreshPlaylists(playlist.Id);
    }

    /// <summary>
    /// Reads a playlist's songs, in its order, or a smart one's in the order its list is sorted by.
    /// Made on the window's thread; what it returns can run on any.
    /// </summary>
    public Func<IReadOnlyList<Track>> PlaylistReader(PlaylistInfo playlist)
    {
        Func<IReadOnlyList<Track>> read = Library.PlaylistReader(playlist);
        return playlist.IsSmart && SortFor(LibraryViewModel.PlaylistSortKey(playlist.Id)) is { } sort
            ? () => ListOrder.Sort(read(), sort)
            : read;
    }

    /// <summary>A playlist's songs, read off the window's thread.</summary>
    public Task<IReadOnlyList<Track>> ReadPlaylistAsync(PlaylistInfo playlist) => Task.Run(PlaylistReader(playlist));

    /// <summary>Finds a smart playlist's songs off the window's thread, then queues or plays them.</summary>
    private async Task WithSmartSongsAsync(PlaylistInfo playlist, bool shuffled, Action<List<Track>> then)
    {
        IReadOnlyList<Track> songs;
        try
        {
            songs = await ReadPlaylistAsync(playlist);
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            Log.Error($"Smart playlist \"{playlist.Name}\" couldn't be read", ex);
            ShowNotice($"Couldn't find \"{playlist.Name}\"'s songs: {ex.Message}", 8);
            return;
        }
        then(ForQueue(songs, null, shuffled));
    }
}
