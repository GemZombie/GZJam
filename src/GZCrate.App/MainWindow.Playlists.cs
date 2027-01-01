using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using GZJam.Library;
using GZJam.UI.Controls;

namespace GZCrate.App;

/// <summary>
/// The playlists themselves (#596): made, renamed, moved between folders and deleted from Library's
/// list, and their songs put in order in the table. In GZJam's library at once, each with Undo, only
/// while GZJam is closed.
/// </summary>
public partial class MainWindow
{
    private LibraryItem? _menuItem;   // whose menu is open

    /// <summary>Asks what a smart playlist searches for (tests answer it).</summary>
    internal Func<SmartPlaylistWindow, Task<SmartSearch?>> AskSmart { get; set; }

    private void SetUpPlaylists()
    {
        FlyoutMenus.FillAsItOpens(PlaylistMenu, e =>
        {
            bool has = !_busy && _menuItem is { Kind: LibraryItemKind.Playlists or LibraryItemKind.Folder or LibraryItemKind.Playlist };
            if (e is not null)
                e.Cancel = !has;
            if (has)
                FillPlaylistMenu(PlaylistMenu.Items, _menuItem!);
        });
        LibraryList.AddHandler(Button.ClickEvent, (_, e) =>
        {
            if (e.Source is not Button { Tag: "new" } key)
                return;
            e.Handled = true;
            var menu = new MenuFlyout();
            FillNew(menu.Items, null);
            menu.ShowAt(key);
        });
        NewPlaylistMenu.Click += async (_, _) => await NewPlaylistAsync(null);
        NewSmartMenu.Click += async (_, _) => await NewSmartAsync(null);
        NewPlaylistFolderMenu.Click += async (_, _) => await NewPlaylistFolderAsync(null);
        foreach (var item in new[] { TakeOutMenu, SongsTakeOutItem })
            item.Click += (_, _) => TakeOut();
        SongsMenu.SubmenuOpened += (_, _) => ShowTakeOut(TakeOutMenu, DeleteMenu);
        SongMenu.Opening += (_, _) => ShowTakeOut(SongsTakeOutItem, SongsDeleteItem);
        // Before the table takes the arrows for itself.
        SongGrid.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.KeyModifiers != KeyModifiers.Alt || e.Key is not (Key.Up or Key.Down) || PlaylistOpen is null)
                return;
            e.Handled = true;
            Nudge(e.Key == Key.Up ? -1 : 1);
        }, RoutingStrategies.Tunnel);
    }

    // ───────────── The menus ─────────────

    private void FillNew(ItemCollection into, long? folder)
    {
        string? why = WhyNotPlaylists();
        if (why is not null)
            into.Add(new MenuItem { Header = why, IsEnabled = false });
        into.Add(Does("New _playlist…", () => NewPlaylistAsync(folder), why));
        into.Add(Does("New _smart playlist…", () => NewSmartAsync(folder), why));
        into.Add(Does("New _folder…", () => NewPlaylistFolderAsync(folder), why));
    }

    private void FillPlaylistMenu(ItemCollection into, LibraryItem item)
    {
        into.Clear();
        if (item.Kind == LibraryItemKind.Playlists)
        {
            FillNew(into, null);
            return;
        }
        string? why = WhyNotPlaylists();
        if (item.Kind == LibraryItemKind.Folder)
        {
            FillNew(into, item.Id);
            into.Add(new Separator());
        }
        else
        {
            into.Add(Does("_Play from the top", () => PlayFromTopAsync(item)));
            into.Add(new Separator());
            if (why is not null)
                into.Add(new MenuItem { Header = why, IsEnabled = false });
            if (item.Playlist!.IsSmart)
                into.Add(Does("_Change its search…", () => ChangeSearchAsync(item.Playlist), why));
        }
        into.Add(Does("_Rename…", () => RenamePlaylistAsync(item), why, new KeyGesture(Key.F2)));
        into.Add(MoveToMenu(item, why));
        into.Add(new Separator());
        into.Add(Does("_Delete…", () => DeletePlaylistAsync(item), why, new KeyGesture(Key.Delete)));
    }

    private static MenuItem Does(string header, Func<Task> what, string? why = null, KeyGesture? key = null)
    {
        var item = new MenuItem { Header = header, IsEnabled = why is null, InputGesture = key };
        item.Click += async (_, _) => await what();
        return item;
    }

    /// <summary>The top, then every folder it can go in by its path ("Setlists › 2026"), where it is now ticked.</summary>
    private MenuItem MoveToMenu(LibraryItem item, string? why)
    {
        var menu = new MenuItem { Header = "Mo_ve to", IsEnabled = why is null };
        long? now = FolderHolding(item);
        void Add(string name, long? folder)
        {
            var choice = new MenuItem { Header = new TextBlock { Text = name }, ToggleType = MenuItemToggleType.Radio, IsChecked = folder == now, IsEnabled = folder != now };
            choice.Click += (_, _) => MovePlaylistTo(item, folder);
            menu.Items.Add(choice);
        }
        Add("The top", null);
        var not = item.Kind == LibraryItemKind.Folder ? FoldersWithin(item.Id) : [];
        foreach (var (path, id) in _playlistFolders.Where(f => !not.Contains(f.Id)).Select(f => (FolderPath(f.Id), f.Id)).OrderBy(f => f.Item1, StringComparer.OrdinalIgnoreCase))
            Add(path, id);
        menu.IsVisible = menu.Items.Count > 1;
        return menu;
    }

    private long? FolderHolding(LibraryItem item) =>
        item.Kind == LibraryItemKind.Folder ? _playlistFolders.FirstOrDefault(f => f.Id == item.Id)?.ParentId : item.Playlist?.FolderId;

    /// <summary>A folder and every folder inside it.</summary>
    private HashSet<long> FoldersWithin(long folder)
    {
        var within = new HashSet<long> { folder };
        while (_playlistFolders.Where(f => f.ParentId is { } p && within.Contains(p) && !within.Contains(f.Id)).ToList() is { Count: > 0 } more)
            within.UnionWith(more.Select(f => f.Id));
        return within;
    }

    /// <summary>"Setlists › 2026", or "the top".</summary>
    private string FolderPath(long? folder)
    {
        var names = new List<string>();
        for (var at = _playlistFolders.FirstOrDefault(f => f.Id == folder); at is not null && names.Count <= _playlistFolders.Count; at = _playlistFolders.FirstOrDefault(f => f.Id == at.ParentId))
            names.Insert(0, at.Name);
        return names.Count == 0 ? "the top" : string.Join(" › ", names);
    }

    private string? WhyNotPlaylists() =>
        _database is null || LibraryCame ? "GZJam hasn't made its library yet, and playlists are kept there."
        : _isGZJamOpen() ? "Close GZJam to change playlists here: they're kept in its library."
        : null;

    private bool CanChangePlaylists()
    {
        if (WhyNotPlaylists() is not { } why)
            return !_busy;
        StatusText.Text = why;
        return false;
    }

    // ───────────── Making and changing them ─────────────

    internal async Task NewPlaylistAsync(long? folder)
    {
        if (!CanChangePlaylists() || await AskName(MoveDialogs.Words("New playlist", folder is null ? "Songs in the order you put them. Drag songs onto it to add them." : $"In {FolderPath(folder)}. Drag songs onto it to add them.", "", "Make")) is not { } name)
            return;
        ShowInside(folder);
        Mark(library => MarkJob.NewPlaylist(library, name, folder, [], made => $"Made the playlist {made}. Drag songs onto it to add them."));
        await Marking;
    }

    internal async Task NewPlaylistFolderAsync(long? parent)
    {
        if (!CanChangePlaylists() || await AskName(MoveDialogs.Words("New folder", "For playlists that go together: setlists, practice, other DJs'.", "", "Make")) is not { } name)
            return;
        ShowInside(parent);
        Mark(library => MarkJob.NewFolder(library, name, parent));
        await Marking;
    }

    /// <summary>Makes a smart playlist, of what's in the search box if something is, and opens it.</summary>
    internal async Task NewSmartAsync(long? folder)
    {
        if (!CanChangePlaylists() || _database is not { } database)
            return;
        // In a smart playlist, its search with this one, as in GZJam.
        var from = !_files && _listing && _at.Search.Trim().Length > 0 && _at.Playlist is null or { IsSmart: true } ? _at : null;
        string? searchIn = from?.Playlist?.SearchIn;
        var window = SmartWindow(database, null, from is null ? "" : $"{from.Playlist?.Search} {from.Search}".Trim(), searchIn);
        if (await AskSmart(window) is not { } wanted)
            return;
        ShowInside(folder);
        PlaylistInfo? made = null;
        Mark(library =>
        {
            var job = MarkJob.NewSmart(library, wanted.Name, wanted.Search, searchIn, folder);
            made = job.Made;
            return job;
        });
        await Marking;
        if (made is null || !_playlistItems.TryGetValue(made.Id, out var item))
            return;
        if (from is not null)
            from.Search = "";   // it's the playlist's now
        OpenItem(item);
    }

    internal async Task ChangeSearchAsync(PlaylistInfo playlist)
    {
        if (!CanChangePlaylists() || _database is not { } database
            || await AskSmart(SmartWindow(database, playlist, playlist.Search ?? "", playlist.SearchIn)) is not { } wanted)
            return;
        Mark(library => MarkJob.SetSearch(library, playlist, wanted.Search));
        await Marking;
    }

    private SmartPlaylistWindow SmartWindow(LibraryDatabase database, PlaylistInfo? playlist, string search, string? searchIn)
    {
        var found = SongSearch.From(SettingsFile);
        return new SmartPlaylistWindow(database, playlist, search, searchIn is null ? "your music" : PlaylistInfo.PlaceName(searchIn),
            searchIn is null ? (text, stop) => found.Count(database, text, stop) : null);
    }

    internal async Task RenamePlaylistAsync(LibraryItem item)
    {
        if (!CanChangePlaylists() || item.Kind is not (LibraryItemKind.Folder or LibraryItemKind.Playlist)
            || await AskName(MoveDialogs.Words($"Rename {item.Name}", item.Playlist is { IsSmart: false } p ? Count(p.Count, "song") : item.Playlist?.Search ?? Count(item.Count ?? 0, "playlist"), item.Name, "Rename")) is not { } name)
            return;
        if (item.Playlist is { } playlist)
            Mark(library => MarkJob.Rename(library, playlist, name));
        else if (_playlistFolders.FirstOrDefault(f => f.Id == item.Id) is { } folder)
            Mark(library => MarkJob.RenameFolder(library, folder, name));
        await Marking;
    }

    internal void MovePlaylistTo(LibraryItem item, long? into)
    {
        if (!CanChangePlaylists())
            return;
        ShowInside(into);
        if (item.Playlist is { } playlist)
            Mark(library => MarkJob.Move(library, playlist, into));
        else if (_playlistFolders.FirstOrDefault(f => f.Id == item.Id) is { } folder)
            Mark(library => MarkJob.MoveFolder(library, folder, into));
    }

    /// <summary>Deletes a playlist or a folder of them. Asked first, unless there's nothing in it.</summary>
    internal async Task DeletePlaylistAsync(LibraryItem item)
    {
        if (!CanChangePlaylists())
            return;
        if (item.Playlist is { } playlist)
        {
            if ((playlist.IsSmart || playlist.Count > 0) && !await AskDelete(new MoveQuestion($"Delete the playlist {playlist.Name}?",
                playlist.IsSmart ? $"The songs it finds stay; only its search goes: {playlist.Search}" : $"Its {Count(playlist.Count, "song")} {(playlist.Count == 1 ? "stays" : "stay")} in your library; only the list goes.", "", CanSkip: false)))
                return;
            Mark(library => MarkJob.Delete(library, playlist));
        }
        else if (_playlistFolders.FirstOrDefault(f => f.Id == item.Id) is { } folder)
        {
            if (folder.Count > 0 && !await AskDelete(new MoveQuestion($"Delete the folder {folder.Name}?",
                $"The {Count(folder.Count, "playlist")} in it {(folder.Count == 1 ? "goes" : "go")} with it. Their songs stay in your library; only the lists go.", "", CanSkip: false)))
                return;
            Mark(library => MarkJob.DeleteFolder(library, folder));
        }
        await Marking;
    }

    private async Task PlayFromTopAsync(LibraryItem item)
    {
        OpenItem(item);
        await Listed;
        if (ReferenceEquals(_at, item) && Songs.FirstOrDefault() is { } first)
            await (Listening = ListenAsync(first));
    }

    /// <summary>What's put in a folder shows: the folder opens, and those it's in.</summary>
    private void ShowInside(long? folder)
    {
        _playlistsItem.IsExpanded = true;
        for (var at = _playlistFolders.FirstOrDefault(f => f.Id == folder); at is not null && _openFolders.Add(at.Id); at = _playlistFolders.FirstOrDefault(f => f.Id == at.ParentId))
        {
        }
    }

    /// <summary>F2 and Delete, for the line of Library's list they're pressed on.</summary>
    private bool PlaylistKey(KeyEventArgs e)
    {
        if (_files || !LibraryList.IsKeyboardFocusWithin || LibraryList.SelectedItem is not LibraryItem { Kind: LibraryItemKind.Folder or LibraryItemKind.Playlist } item)
            return false;
        if (IsDelete(e))
            _ = DeletePlaylistAsync(item);
        else if (e.Key == Key.F2 && e.KeyModifiers == KeyModifiers.None)
            _ = RenamePlaylistAsync(item);
        else
            return false;
        return true;
    }

    // ───────────── The songs of the one open ─────────────

    /// <summary>The playlist whose songs are in the table, if they're the DJ's to put in and take out.</summary>
    private PlaylistInfo? PlaylistOpen => !_files && _listing && _at.Playlist is { IsOwnSongs: true, Follows: null } playlist ? playlist : null;

    /// <summary>In a playlist, Delete takes songs out of it. Their files are deleted from the menu alone.</summary>
    private void ShowTakeOut(MenuItem takeOut, MenuItem delete)
    {
        takeOut.IsVisible = PlaylistOpen is not null;
        takeOut.Header = new TextBlock { Text = $"Take out of {PlaylistOpen?.Name}" };
        takeOut.IsEnabled = _selected.Count > 0 && WhyNotPlaylists() is null;
        delete.InputGesture = PlaylistOpen is null ? new KeyGesture(Key.Delete) : null;
    }

    internal void TakeOut()
    {
        if (PlaylistOpen is { } playlist && _selected.Count > 0 && CanChangePlaylists())
            PutIn(Picked(), playlist, on: false);
    }

    /// <summary>Why the open list's songs can't be put in another order now; null when they can.</summary>
    private string? WhyNotOrder() =>
        _at.Playlist is { IsSmart: true } ? $"{_at.Name} is a smart playlist: it has no order of its own."
        : _at.Playlist?.Follows is { } follows ? $"{_at.Name} comes from {follows}: change its order there."
        : WhyNotPlaylists() is { } why ? why
        : _at.Search.Trim().Length > 0 ? "Clear the search to put songs in another order."
        : !InOrder ? "Click Order over the table first: it's sorted by something else."
        : null;

    /// <summary>The table shows the playlist in its own order.</summary>
    private bool InOrder => _songs is not { SortDescriptions: { Count: > 0 } sorted }
        || sorted[0] is { PropertyPath: nameof(SongRow.Place), Direction: System.ComponentModel.ListSortDirection.Ascending };

    internal void Reorder(IReadOnlyList<SongRow> songs, SongRow beside, bool after)
    {
        if (PlaylistOpen is { } playlist && WhyNotOrder() is null)
            Mark(library => MarkJob.Reorder(library, playlist, Paths(songs), beside.Path, after, Those(songs)));
    }

    /// <summary>Alt with ↑ or ↓: the songs selected go one place up or down, together.</summary>
    private void Nudge(int step)
    {
        if (WhyNotOrder() is { } why)
        {
            StatusText.Text = why;
            return;
        }
        var all = Songs.ToList();
        var chosen = _selected.ToHashSet();
        int first = all.FindIndex(chosen.Contains), last = all.FindLastIndex(chosen.Contains), beside = step < 0 ? first - 1 : last + 1;
        if (first >= 0 && beside >= 0 && beside < all.Count)
            Reorder(Picked(), all[beside], after: step > 0);
    }

    /// <summary>Where songs let go here would go in the open playlist, and how far down the table that is.</summary>
    private (SongRow Beside, bool After, double Y)? PlaceAt(Point at)
    {
        if (!IsOver(SongGrid, at))
            return null;
        (SongRow, bool, double)? below = null;
        foreach (var row in ShownRows())
        {
            double y = this.TranslatePoint(at, row)?.Y ?? -1, top = row.TranslatePoint(default, OrderLineArea)?.Y ?? 0;
            if (y < 0)
                break;
            bool after = y >= row.Bounds.Height / 2;
            below = ((SongRow)row.DataContext!, after, top + (after ? row.Bounds.Height : 0));
            if (y < row.Bounds.Height)
                break;
        }
        return below;
    }

    /// <summary>The table's rows on the screen, from the top.</summary>
    private List<DataGridRow> ShownRows() => SongGrid.GetVisualDescendants().OfType<DataGridRow>()
        .Where(r => r.IsVisible && r.DataContext is SongRow).OrderBy(r => r.Index).ToList();
}
