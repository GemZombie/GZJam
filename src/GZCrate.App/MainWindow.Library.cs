using Avalonia.Collections;
using Avalonia.Input;
using GZJam.Library;
using Microsoft.Data.Sqlite;

namespace GZCrate.App;

/// <summary>
/// Library (#546): GZJam's, as GZJam shows it. Songs is every song in one list, with GZJam's
/// search; Albums, one per folder; and the playlists (made and changed in MainWindow.Playlists).
/// A song is the same row in all of them, so its changes not saved are there wherever it's found.
/// </summary>
public partial class MainWindow
{
    private readonly LibraryItem _songsItem = new(LibraryItemKind.Songs, "Songs"), _albumsItem = new(LibraryItemKind.Albums, "Albums"),
        _playlistsItem = new(LibraryItemKind.Playlists, "Playlists") { IsExpanded = true };
    private readonly HashSet<long> _openFolders = [];
    private IReadOnlyList<PlaylistFolder> _playlistFolders = [];
    private IReadOnlyList<PlaylistInfo> _playlists = [];
    private Dictionary<long, LibraryItem> _playlistItems = [];
    private LibraryItem _at = null!;   // what's open in Library, or was before a CD or Files
    private List<SongRow> _listed = [];   // the songs found, in the order they were
    private bool _listing;   // they're in the table
    private bool _files;   // Files is on, not Library
    private int _playlistsAsked;
    private bool _choosingItem, _settingSearch, _playlistsWereOpen;
    private CancellationTokenSource? _searching;

    /// <summary>Done when the songs searched for are in the table (tests wait on it).</summary>
    internal Task Listed { get; private set; } = Task.CompletedTask;

    /// <summary>Done when the playlists are listed and the smart ones counted (tests wait on it).</summary>
    internal Task Playlists { get; private set; } = Task.CompletedTask;

    /// <summary>What's listed under Library.</summary>
    internal IReadOnlyList<LibraryItem> LibraryItems => LibraryList.ItemsSource as IReadOnlyList<LibraryItem> ?? [];

    private void SetUpLibrary()
    {
        _at = _songsItem;
        ShowLibraryItems();
        LibraryKey.Click += (_, _) =>
        {
            ShowKeys();
            if (_files)
                GoToLibrary();
        };
        FilesKey.Click += async (_, _) =>
        {
            ShowKeys();
            if (!_files)
                await GoToFilesAsync();
        };
        LibraryList.SelectionChanged += (_, _) =>
        {
            if (!_choosingItem && LibraryList.SelectedItem is LibraryItem { Folds: false } item)
                OpenItem(item);
        };
        LibraryList.AddHandler(TappedEvent, (_, e) =>
        {
            if (e.Source is Avalonia.StyledElement { DataContext: LibraryItem { Folds: true } item })
                Fold(item, !item.IsExpanded);
        });
        LibraryList.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (LibraryList.SelectedItem is not LibraryItem { Folds: true } item || e.Key is not (Key.Enter or Key.Space or Key.Left or Key.Right))
                return;
            e.Handled = true;
            Fold(item, e.Key == Key.Right || e.Key != Key.Left && !item.IsExpanded, chosen: true);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);   // before the list moves to another line
        SongSearchBox.TextChanged += () =>
        {
            if (_settingSearch || !_listing)
                return;
            _at.Search = SongSearchBox.Text;
            Listed = SearchAsync(wait: true);
        };
    }

    // ───────────── What's on the left ─────────────

    /// <summary>The playlists as GZJam has them now, then how many songs each smart one finds.</summary>
    private async Task ReadPlaylistsAsync()
    {
        if (await ListPlaylistsAsync())
            await CountSmartAsync();
    }

    /// <summary>Lists them as they are now; false when they couldn't be read, or are being read again already.</summary>
    private async Task<bool> ListPlaylistsAsync()
    {
        if (_database is not { } database)
            return false;
        int asked = ++_playlistsAsked;
        try
        {
            var (folders, playlists) = await Task.Run(() => (database.GetPlaylistFolders(), database.GetPlaylists()));
            if (asked != _playlistsAsked)
                return false;
            (_playlistFolders, _playlists) = (folders, playlists);
            ShowLibraryItems();
            ReadHeardIn();
            ShowKeyButtons();
            return true;
        }
        catch (SqliteException)
        {
            return false;   // GZJam is changing the library: as they were, until the next Refresh
        }
    }

    private async Task CountSmartAsync()
    {
        if (_database is not { } database)
            return;
        int asked = _playlistsAsked;
        try
        {
            var search = SongSearch.From(SettingsFile);
            foreach (var smart in _playlists.Where(p => p.IsSmart).ToList())
            {
                int found = (await Task.Run(() => search.Find(database, "", smart))).Songs.Count;
                if (asked != _playlistsAsked)
                    return;
                if (_playlistItems.TryGetValue(smart.Id, out var item))
                    item.Count = found;
            }
        }
        catch (SqliteException)
        {
            // As above.
        }
    }

    private void ShowLibraryItems()
    {
        List<LibraryItem> items = [_songsItem, _albumsItem];
        if (_database is not null)
        {
            _playlistsItem.Count = _playlists.Count;
            items.Add(_playlistsItem);
        }
        // Every playlist keeps its line: its search, and a smart one's count.
        var were = _playlistItems;
        var all = LibraryItem.Tree(_playlistFolders, _playlists, _playlistFolders.Select(f => f.Id).ToHashSet()).Where(i => i.Kind == LibraryItemKind.Playlist);
        _playlistItems = all.ToDictionary(i => i.Id, i =>
        {
            if (!were.TryGetValue(i.Id, out var was))
                return i;
            if (was.Playlist == i.Playlist && was.Indent == i.Indent)
                return was;
            i.Search = was.Search;
            i.Count ??= was.Count;
            return i;
        });
        if (_playlistsItem.IsExpanded)
            items.AddRange(LibraryItem.Tree(_playlistFolders, _playlists, _openFolders).Select(i => i.Kind == LibraryItemKind.Playlist ? _playlistItems[i.Id] : i));
        if (_at.Kind == LibraryItemKind.Playlist)
            _at = _playlistItems.GetValueOrDefault(_at.Id) ?? _at;   // deleted in GZJam, it stays open until another is chosen
        _choosingItem = true;
        LibraryList.ItemsSource = items;
        _choosingItem = false;
        ShowItemChosen();
    }

    private void Fold(LibraryItem item, bool open, bool chosen = false)
    {
        item.IsExpanded = open;
        if (item.Kind == LibraryItemKind.Folder && !(open ? _openFolders.Add(item.Id) : _openFolders.Remove(item.Id)))
            return;
        ShowLibraryItems();
        if (!chosen)
            return;
        // Folded with the keyboard: it stays there.
        _choosingItem = true;
        LibraryList.SelectedItem = LibraryItems.FirstOrDefault(i => i.Kind == item.Kind && i.Id == item.Id);
        LibraryList.ContainerFromIndex(LibraryList.SelectedIndex)?.Focus();
        _choosingItem = false;
    }

    /// <summary>My music's own counts.</summary>
    private void CountMusic()
    {
        _songsItem.Count = _albums.Sum(a => a.Songs.Count);
        _albumsItem.Count = _albums.Count;
    }

    private void ShowKeys() => (LibraryKey.IsChecked, FilesKey.IsChecked) = (!_files, _files);

    /// <summary>The bar beside what's open; none while a CD or a recording is.</summary>
    private void ShowItemChosen()
    {
        _choosingItem = true;
        LibraryList.SelectedItem = _cd is not null || _recordOpen ? null : LibraryItems.Contains(_at) ? _at : null;
        _choosingItem = false;
    }

    /// <summary>Library's list, or the folders; and under them the albums, when that's what's open.</summary>
    private void ShowLeft()
    {
        bool albums = !_files && _at.Kind == LibraryItemKind.Albums;
        if (albums != AlbumsPart.IsVisible && !_files)
        {
            // The albums take the playlists' room: they fold away meanwhile.
            if (albums)
                (_playlistsWereOpen, _playlistsItem.IsExpanded) = (_playlistsItem.IsExpanded, false);
            else
                _playlistsItem.IsExpanded |= _playlistsWereOpen;
            ShowLibraryItems();
        }
        ShowKeys();
        LibraryList.IsVisible = !_files;
        Column("Order").IsVisible = !_files && _at.Playlist is { IsSmart: false };
        LibraryList.MaxHeight = albums ? 190 : double.PositiveInfinity;
        FilesPart.IsVisible = _files;
        AlbumsPart.IsVisible = OnlyToFix.IsVisible = OnlyToFixMenu.IsEnabled = albums;
        ShowSaveKeys();
        ShowItemChosen();
        ShowAlbumPane();
    }

    /// <summary>An album was opened, or all of them: Library shows its albums.</summary>
    private void ShowAlbumsPart()
    {
        CloseList();
        _at = _albumsItem;
        ShowLeft();
    }

    /// <summary>Library, with what was open there.</summary>
    internal void GoToLibrary()
    {
        if (_busy || _database is null)
        {
            ShowKeys();
            return;
        }
        CloseCd();
        CloseRecording();
        LeaveFiles();
        ShowPlace();
    }

    /// <summary>The list, the album or all the albums that were open in Library.</summary>
    private void ShowPlace()
    {
        if (_at.HasSongs)
            OpenList(_at);
        else if (_openFolder is { } folder && AlbumIn(folder) is { } album)
            OpenOrSelect(album);
        else
            OpenWhole(force: true);
    }

    // ───────────── Its songs ─────────────

    /// <summary>Opens Songs, Albums or a playlist.</summary>
    internal void OpenItem(LibraryItem item)
    {
        if (_busy)
        {
            ShowItemChosen();
            return;
        }
        CloseCd();
        CloseRecording();
        LeaveFiles();
        if (item.HasSongs)
        {
            OpenList(item);
            return;
        }
        _at = item;
        CloseList();
        ShowLeft();
        ShowPlace();
    }

    /// <summary>
    /// Lists every song, or a playlist's, as its search box says. None is selected: a tool or a tag
    /// typed goes to the songs the DJ selects, not to thousands.
    /// </summary>
    private void OpenList(LibraryItem item)
    {
        LeaveAlbums();
        AlbumList.SelectedItem = null;
        WholeList.SelectedItem = null;
        if (!ReferenceEquals(item, _at) || !_listing)
            ShowList([], sorted: false);
        (_at, _listing) = (item, true);
        _settingSearch = true;
        SongSearchBox.Text = item.Search;
        ShowWhatIsSearched();
        _settingSearch = false;
        ShowLeft();
        Listed = SearchAsync();
    }

    private void ShowWhatIsSearched() => SongSearchBox.Placeholder = _at.Kind == LibraryItemKind.Songs ? "Search songs" : $"Search in {_at.Name}";

    private void CloseList()
    {
        _searching?.Cancel();
        _listing = false;
        _listed = [];
    }

    /// <summary>The album open is remembered, to open again.</summary>
    private void LeaveAlbums()
    {
        if (IsOpen && !_listing)
            _openFolder = _album?.FullFolder;
        (_album, _whole) = (null, null);
    }

    /// <summary>
    /// Finds the songs for the list that's open and shows them, unless more was typed meanwhile.
    /// <paramref name="keep"/>: the same songs stay selected.
    /// </summary>
    private async Task SearchAsync(bool wait = false, bool keep = false)
    {
        _searching?.Cancel();
        if (_database is not { } database)
            return;
        var stop = (_searching = new CancellationTokenSource()).Token;
        var item = _at;
        string text = item.Search;
        if (item.Kind == LibraryItemKind.Songs && string.IsNullOrWhiteSpace(text))
        {
            ShowFound(new FoundSongs(_albums.SelectMany(a => a.Songs).ToList(), 0), keep);   // read already, for the albums
            return;
        }
        string settings = SettingsFile;
        try
        {
            if (wait)
                await Task.Delay(180, stop);
            var found = await Task.Run(() => SongSearch.From(settings).Find(database, text, item.Playlist, stop), stop);
            if (!stop.IsCancellationRequested)
                ShowFound(found, keep);
        }
        catch (OperationCanceledException)
        {
            // Typed on, or gone elsewhere.
        }
        catch (SqliteException e)
        {
            StatusText.Text = $"The search didn't work: {e.Message.TrimEnd('.')}.";
        }
    }

    private void ShowFound(FoundSongs found, bool keep)
    {
        var chosen = keep ? _selected.Select(r => r.Path).ToHashSet(StringComparer.Ordinal) : null;
        var rows = RowsFor(found.Songs);
        if (found.Places is { } places)
            foreach (var row in rows)
                row.SetPlaces(places.GetValueOrDefault(row.Path));
        ShowList(rows, sorted: true, chosen);
        FoundText.Text = (found.Songs.Count == 0 && _at.Search.Length > 0 ? "No songs found" : Count(found.Songs.Count, "song"))
            + (found.NotHere > 0 ? $" · {found.NotHere:N0} not in your music folders" : "");
    }

    /// <summary>After a job: the same songs listed, those that <paramref name="moved"/> where they are now, without those gone.</summary>
    private void KeepList(IReadOnlyList<(string From, string To)>? moved)
    {
        var to = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (from, now) in moved ?? [])
            to[from] = now;
        string Now(string path) => to.GetValueOrDefault(path, path);
        var songs = _albums.SelectMany(a => a.Songs).ToDictionary(s => s.Path, StringComparer.Ordinal);
        var tracks = _listed.Select(r => songs.GetValueOrDefault(Now(r.Path))).OfType<Track>().ToList();
        ShowList(RowsFor(tracks), sorted: true, _selected.Select(r => Now(r.Path)).ToHashSet(StringComparer.Ordinal));
        FoundText.Text = Count(tracks.Count, "song");
    }

    /// <summary>The rows of these songs in the library: a change is the song's wherever it's found.</summary>
    private List<SongRow> RowsFor(IReadOnlyList<Track> tracks) => tracks.Select(t => RowOf(t, inLibrary: true)).ToList();

    /// <summary>Puts a list in the table, sorted by the column it was (<paramref name="sorted"/>), with these songs selected.</summary>
    private void ShowList(List<SongRow> rows, bool sorted, IReadOnlySet<string>? chosen = null)
    {
        if (_listing && _songs is not null && rows.Count > 0 && rows.SequenceEqual(_listed) && chosen is not null)
        {
            ShowSelection();   // the same songs: the table stays as it is
            return;
        }
        var sort = sorted ? _songs?.SortDescriptions.ToList() ?? [] : [];
        var top = chosen is null ? null : ShownRows().FirstOrDefault()?.DataContext as SongRow;
        _listed = rows;
        var songs = new DataGridCollectionView(rows);
        foreach (var by in sort)
            songs.SortDescriptions.Add(by);
        _choosingSongs = true;
        SongGrid.ItemsSource = _songs = songs;
        _choosingSongs = false;
        SelectSongs(chosen);
        // The same list, changed: it stays where it was scrolled to.
        if (top is not null && rows.Count > 0 && songs.IndexOf(top) > 0)
        {
            SongGrid.UpdateLayout();
            SongGrid.ScrollIntoView(songs[^1], null);
            SongGrid.ScrollIntoView(top, null);
        }
        ReadAdded();
    }

    /// <summary>Selects these songs of those in the table, and no others.</summary>
    private void SelectSongs(IReadOnlySet<string>? chosen)
    {
        _choosingSongs = true;
        SongGrid.SelectedItems.Clear();
        if (chosen is { Count: > 0 } && Songs is var rows)
        {
            var again = rows.Where(r => chosen.Contains(r.Path)).ToList();
            if (again.Count == rows.Count)
                SongGrid.SelectAll();
            else if (again.Count <= MostChosenAgain)
                foreach (var row in again)
                    SongGrid.SelectedItems.Add(row);
        }
        _choosingSongs = false;
        ShowSelection();
    }

    private bool _choosingSongs;

    /// <summary>More songs than this aren't selected again one by one, which takes the table long; all of them are, at once.</summary>
    private const int MostChosenAgain = 500;

    /// <summary>The album open, or in a list, the one all the selected songs are in; else null.</summary>
    private Album? AlbumHere
    {
        get
        {
            if (_album is not null || !_listing || _selected.Count == 0)
                return _album;
            string folder = _selected[0].Folder;
            if (!_selected.All(r => string.Equals(r.Folder, folder, StringComparison.Ordinal)))
                return null;
            return !_files ? AlbumIn(folder) : Album.InFolder(folder, _listed.Where(r => r.Folder == folder).Select(r => r.Track).ToList());
        }
    }

    /// <summary>Find songs: Library's search box, in Songs unless a playlist is open; in the albums, their filter.</summary>
    internal void Find()
    {
        if (_busy || !Editor.IsVisible || _database is null)
            return;
        if (AlbumsPart.IsVisible)
        {
            AlbumFilter.Focus();
            return;
        }
        if (_files)
            GoToLibrary();
        else if (!_listing)
            OpenItem(_at);
        SongSearchBox.Start();
    }
}
