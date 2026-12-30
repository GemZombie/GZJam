using Avalonia.Collections;
using Avalonia.Input;
using GZJam.Library;
using Microsoft.Data.Sqlite;

namespace GZCrate.App;

/// <summary>
/// Library (#546): GZJam's, as GZJam shows it. Songs is every song in one list, with GZJam's
/// search; Albums, one per folder; and the playlists, to find songs by (they're made in GZJam).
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
        LibraryKey.Click += async (_, _) =>
        {
            ShowKeys();
            if (_files)
                await GoToAsync(_music);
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
        if (_database is not { } database)
            return;
        try
        {
            (_playlistFolders, _playlists) = await Task.Run(() => (database.GetPlaylistFolders(), database.GetPlaylists()));
            ShowLibraryItems();
            var search = SongSearch.From(SettingsFile);
            foreach (var smart in _playlists.Where(p => p.IsSmart).ToList())
            {
                int found = (await Task.Run(() => search.Find(database, "", smart))).Songs.Count;
                if (_playlistItems.TryGetValue(smart.Id, out var item))
                    item.Count = found;
            }
        }
        catch (SqliteException)
        {
            // GZJam is changing the library: as they were, until the next Refresh.
        }
    }

    private void ShowLibraryItems()
    {
        List<LibraryItem> items = [_songsItem, _albumsItem];
        if (_playlists.Count + _playlistFolders.Count > 0)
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
        _songsItem.Count = _music.Albums.Sum(a => a.Songs.Count);
        _albumsItem.Count = _music.Albums.Count;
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
        bool albums = _files ? !_here.IsMusic : _at.Kind == LibraryItemKind.Albums;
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
        LibraryList.MaxHeight = albums ? 190 : double.PositiveInfinity;
        FilesPart.IsVisible = _files;
        PlaceList.IsVisible = _folders.Count > 0;
        NoFolders.IsVisible = _folders.Count == 0;
        AlbumsPart.IsVisible = OnlyToFix.IsVisible = AlbumFilter.IsVisible = OnlyToFixMenu.IsEnabled = albums;
        ShowItemChosen();
        ShowAlbumPane();
    }

    /// <summary>An album was opened, or all of them: Library shows its albums.</summary>
    private void ShowAlbumsPart()
    {
        CloseList();
        if (_here.IsMusic)
            _at = _albumsItem;
        ShowLeft();
    }

    /// <summary>Files: the folder last open there, or the first, or how to open one.</summary>
    internal async Task GoToFilesAsync()
    {
        if (_busy)
            return;
        if ((_folders.FirstOrDefault(f => ReferenceEquals(f, _lastFolder)) ?? _folders.FirstOrDefault()) is { } folder)
        {
            await GoToAsync(folder);
            return;
        }
        CloseCd();
        CloseRecording();
        CloseAlbums();
        _files = true;
        ShowLeft();
        Refresh();
    }

    private SongPlace? _lastFolder;   // the folder last open in Files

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
        SongSearchBox.Placeholder = item.Kind == LibraryItemKind.Songs ? "Search songs" : $"Search in {item.Name}";
        _settingSearch = false;
        ShowLeft();
        Listed = SearchAsync();
    }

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
            _here.OpenFolder = _album?.FullFolder;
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
            ShowFound(new FoundSongs(_music.Albums.SelectMany(a => a.Songs).ToList(), 0), keep);   // read already, for the albums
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
        ShowList(RowsFor(found.Songs), sorted: true, chosen);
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

    /// <summary>The rows of these songs: the ones their albums have, so a change is the song's wherever it's found.</summary>
    private List<SongRow> RowsFor(IReadOnlyList<Track> tracks)
    {
        var folders = new Dictionary<string, Dictionary<string, SongRow>>(StringComparer.Ordinal);
        var rows = new List<SongRow>(tracks.Count);
        foreach (var track in tracks)
        {
            string folder = Path.GetDirectoryName(track.Path)!;
            if (!folders.TryGetValue(folder, out var known))
            {
                var there = _music.AlbumIn(folder) is { } album ? RowsOf(album) : _music.Rows.GetValueOrDefault(folder) ?? [];
                folders[folder] = known = there.ToDictionary(r => r.Path, StringComparer.Ordinal);
            }
            if (known.TryGetValue(track.Path, out var row))
                row.Take(track);
            else
            {
                // GZJam found it since the albums were read.
                known[track.Path] = row = new SongRow(track);
                row.PropertyChanged += OnRowChanged;
                if (!_music.Rows.TryGetValue(folder, out var all))
                    _music.Rows[folder] = all = [];
                all.Add(row);
            }
            rows.Add(row);
        }
        return rows;
    }

    /// <summary>Puts a list in the table, sorted by the column it was (<paramref name="sorted"/>), with these songs selected.</summary>
    private void ShowList(List<SongRow> rows, bool sorted, IReadOnlySet<string>? chosen = null)
    {
        if (_listing && _songs is not null && rows.Count > 0 && rows.SequenceEqual(_listed) && chosen is not null)
        {
            ShowSelection();   // the same songs: the table stays as it is
            return;
        }
        var sort = sorted ? _songs?.SortDescriptions.ToList() ?? [] : [];
        _listed = rows;
        var songs = new DataGridCollectionView(rows);
        foreach (var by in sort)
            songs.SortDescriptions.Add(by);
        _choosingSongs = true;
        SongGrid.ItemsSource = _songs = songs;
        SongGrid.SelectedItems.Clear();
        if (chosen is { Count: > 0 })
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
            return _selected.All(r => string.Equals(r.Folder, folder, StringComparison.Ordinal)) ? _music.AlbumIn(folder) : null;
        }
    }

    /// <summary>Find songs: the search box, in Songs unless a playlist is open; in the albums, their filter.</summary>
    internal async Task FindAsync()
    {
        if (_busy || !Editor.IsVisible)
            return;
        if (AlbumsPart.IsVisible)
        {
            AlbumFilter.Focus();
            return;
        }
        if (_files)
            await GoToAsync(_music);
        else if (!_listing)
            OpenItem(_at);
        SongSearchBox.Start();
    }
}
