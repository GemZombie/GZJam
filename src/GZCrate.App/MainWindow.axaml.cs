using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using GZJam.Library;
using GZJam.UI;
using GZJam.UI.Controls;

namespace GZCrate.App;

/// <summary>
/// GZCrate's window (#76), a tag editor as DJs know them: the albums on the left, the selected
/// songs' tags in the middle, the album's songs in a table on the right. Every change waits,
/// shown in the problem color, until Save writes it into the files; Undo puts them back. Nothing
/// is written while GZJam is open, so a file it might be playing never changes under it.
/// </summary>
public partial class MainWindow : Window
{
    private IReadOnlyList<Album> _albums = [];
    private readonly Dictionary<string, List<SongRow>> _rowsByFolder = new(StringComparer.Ordinal);
    private readonly Dictionary<string, byte[]> _newCovers = new(StringComparer.Ordinal);
    private readonly IReadOnlyList<TagField> _fields = TagField.All();
    private DataGridCollectionView? _songs;
    private List<SongRow> _selected = [];
    private Album? _album;
    private AlbumArtCache? _art;
    private LibraryDatabase? _database;
    private MusicBrainz? _musicBrainz;
    private object? _last;   // the last save (TagSave), rename (FileRename), change of tag kind (TagKindChange) covers (CoverJob) or another job writing into the files (TagJob): what Undo puts back
    private bool _busy, _gzjamOpen, _closingAnyway;
    private readonly Func<bool> _isGZJamOpen = () => GZJamPipe.IsRunning(GZJamPaths.DataDirectory);

    /// <summary>For the visual designer.</summary>
    public MainWindow()
    {
        InitializeComponent();
        ShowLookup = window => window.ShowDialog<LookupChoice?>(this);
        ShowRename = window => window.ShowDialog<IReadOnlyList<RenameStep>?>(this);
        ShowChanges = window => window.ShowDialog<IReadOnlyList<TagChange>?>(this);
        ShowTagKinds = window => window.ShowDialog<TagKindChoice?>(this);
        ShowCovers = window => window.ShowDialog<CoverChoice?>(this);
        ShowGZJamData = window => window.ShowDialog<IReadOnlyList<DataStep>?>(this);
        ShowTrackNumbers = window => window.ShowDialog<IReadOnlyList<TrackStep>?>(this);
    }

    internal MainWindow(LibraryStatus status, Func<bool>? isGZJamOpen = null, MusicBrainz? musicBrainz = null) : this()
    {
        Status = status;
        _isGZJamOpen = isGZJamOpen ?? _isGZJamOpen;
        _musicBrainz = musicBrainz;
        Headline.Text = status.Headline;
        Detail.Text = status.Detail;
        TagFields.ItemsSource = _fields;

        SaveButton.Click += async (_, _) => await SaveAsync();
        SaveMenu.Click += async (_, _) => await SaveAsync();
        UndoButton.Click += async (_, _) => await UndoAsync();
        UndoMenu.Click += async (_, _) => await UndoAsync();
        RevertMenu.Click += (_, _) => Revert();
        ReloadMenu.Click += async (_, _) => await ReloadAsync();
        ReloadButton.Click += async (_, _) => await ReloadAsync();
        ExitMenu.Click += (_, _) => Close();
        SelectAllMenu.Click += (_, _) => SongGrid.SelectAll();
        LookupButton.Click += async (_, _) => await LookUpAsync();
        LookupMenu.Click += async (_, _) => await LookUpAsync();
        NumberButton.Click += (_, _) => NumberTracks();
        NumberMenu.Click += (_, _) => NumberTracks();
        NumbersFromNamesMenu.Click += (_, _) => NumbersFromFileNames();
        TrackNumbersMenu.Click += async (_, _) => await TrackNumbersAsync();
        RenameButton.Click += async (_, _) => await RenameAsync();
        RenameMenu.Click += async (_, _) => await RenameAsync();
        CaseMenu.Click += async (_, _) => await FixCaseAsync();
        ReplaceMenu.Click += async (_, _) => await ReplaceAsync();
        NamesToTagsMenu.Click += async (_, _) => await TagsFromNamesAsync();
        JunkMenu.Click += async (_, _) => await RemoveJunkAsync();
        TagKindsMenu.Click += async (_, _) => await MakeTagsOneKindAsync();
        CoversMenu.Click += async (_, _) => await CoversAsync();
        GZJamDataMenu.Click += async (_, _) => await GZJamDataIntoFilesAsync();
        AboutMenu.Click += (_, _) => StatusText.Text = $"GZCrate {About}: tidy your music collection's tags and covers, for GZJam.";
        OnlyToFix.IsCheckedChanged += (_, _) => { OnlyToFixMenu.IsChecked = OnlyToFix.IsChecked == true; ShowAlbums(); };
        OnlyToFixMenu.Click += (_, _) => OnlyToFix.IsChecked = OnlyToFixMenu.IsChecked;
        AlbumFilter.TextChanged += (_, _) => ShowAlbums();
        AlbumList.SelectionChanged += (_, _) => Open(AlbumList.SelectedItem as Album);
        SongGrid.SelectionChanged += (_, _) => ShowSelection();
        KeyDown += OnKeyDown;

        if (status.Database is { } database)
        {
            _database = database;
            Detail.Text = $"{status.Detail}. Finding your albums…";
            _art = new AlbumArtCache(database, Path.Combine(Path.GetDirectoryName(Path.GetFullPath(database.DatabasePath))!, "art"));
            AlbumArt.SetCache(this, _art);
            AlbumsLoaded = LoadAsync(database, status.Detail);

            // GZJam opening or closing changes whether Save can: look now and then.
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += (_, _) => Refresh();
            Opened += (_, _) => timer.Start();
            Closed += (_, _) => timer.Stop();
        }
        Refresh();
    }

    internal LibraryStatus? Status { get; }

    /// <summary>Done when the albums are on screen (tests wait on it).</summary>
    internal Task AlbumsLoaded { get; private set; } = Task.CompletedTask;

    /// <summary>Done when the last save, undo or look-up is (tests wait on it).</summary>
    internal Task Working { get; private set; } = Task.CompletedTask;

    internal IReadOnlyList<Album> AllAlbums => _albums;

    /// <summary>The open album's songs, in the table's order.</summary>
    internal IReadOnlyList<SongRow> Songs => _songs?.Cast<SongRow>().ToList() ?? [];

    internal IReadOnlyList<TagField> Fields => _fields;

    /// <summary>Shows the look-up window; tests answer it themselves.</summary>
    internal Func<LookupWindow, Task<LookupChoice?>> ShowLookup { get; set; }

    /// <summary>Shows the rename window; tests answer it themselves.</summary>
    internal Func<RenameWindow, Task<IReadOnlyList<RenameStep>?>> ShowRename { get; set; }

    /// <summary>Shows Fix case, Replace in tags, Tags from file names or Remove junk; tests answer it themselves.</summary>
    internal Func<Window, Task<IReadOnlyList<TagChange>?>> ShowChanges { get; set; }

    /// <summary>Shows Make MP3 tags the same kind; tests answer it themselves.</summary>
    internal Func<TagKindsWindow, Task<TagKindChoice?>> ShowTagKinds { get; set; }

    /// <summary>Shows Covers; tests answer it themselves.</summary>
    internal Func<CoversWindow, Task<CoverChoice?>> ShowCovers { get; set; }

    /// <summary>Shows BPM and hearts into the files; tests answer it themselves.</summary>
    internal Func<GZJamDataWindow, Task<IReadOnlyList<DataStep>?>> ShowGZJamData { get; set; }

    /// <summary>Shows Track numbers; tests answer it themselves.</summary>
    internal Func<TrackNumbersWindow, Task<IReadOnlyList<TrackStep>?>> ShowTrackNumbers { get; set; }

    private static string About =>
        typeof(MainWindow).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion.Split('+')[0] ?? "";

    // ───────────── Albums ─────────────

    private async Task LoadAsync(LibraryDatabase database, string detail)
    {
        try
        {
            ShowLoaded(await Task.Run(() => Album.FromSongs(database.Search(null))));
        }
        catch (Exception e)
        {
            Detail.Text = $"{detail}, but GZCrate couldn't read them: {e.Message}";
        }
    }

    private void ShowLoaded(IReadOnlyList<Album> albums)
    {
        string? open = _album?.FullFolder;
        _albums = albums;
        Message.IsVisible = false;
        Editor.IsVisible = true;
        ShowAlbums();
        if (open is not null && _albums.FirstOrDefault(a => a.FullFolder == open) is { } again)
            AlbumList.SelectedItem = again;
    }

    private void ShowAlbums()
    {
        string filter = AlbumFilter.Text?.Trim() ?? "";
        var shown = _albums
            .Where(a => OnlyToFix.IsChecked != true || a.HasProblems)
            .Where(a => filter.Length == 0 || a.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                        || a.Artist.Contains(filter, StringComparison.OrdinalIgnoreCase)
                        || a.Folder.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var selected = AlbumList.SelectedItem;
        AlbumList.ItemsSource = shown;
        if (selected is Album a && shown.Contains(a))
            AlbumList.SelectedItem = a;
        int toFix = _albums.Count(x => x.HasProblems);
        AlbumCount.Text = shown.Count == _albums.Count
            ? $"{Count(_albums.Count, "album")}, {toFix:N0} to fix"
            : $"{shown.Count:N0} of {Count(_albums.Count, "album")}";
    }

    /// <summary>Opens an album: its songs in the table, all selected. Changes to other albums wait, unsaved, until Save.</summary>
    internal void Open(Album? album)
    {
        if (album is null || ReferenceEquals(album, _album))
            return;
        _album = album;
        if (!_rowsByFolder.TryGetValue(album.FullFolder, out var rows))
        {
            rows = album.Songs.OrderBy(s => s.FileName, StringComparer.OrdinalIgnoreCase).Select(s => new SongRow(s)).ToList();
            foreach (var row in rows)
                row.PropertyChanged += OnRowChanged;
            _rowsByFolder[album.FullFolder] = rows;
        }
        _songs = new DataGridCollectionView(rows);
        SongGrid.ItemsSource = _songs;
        SongGrid.SelectAll();
        ShowSelection();
    }

    // ───────────── The selection and its tags ─────────────

    private void ShowSelection()
    {
        _selected = SongGrid.SelectedItems.OfType<SongRow>().ToList();
        ShowFields();
        TagsHeader.Text = _selected.Count switch
        {
            0 => "Tags",
            1 => "Tags of 1 song",
            var n => $"Tags of {n} songs",
        };
        ShowCover();
        Refresh();
    }

    private void ShowCover()
    {
        string? folder = _album?.FullFolder;
        if (folder is not null && _newCovers.TryGetValue(folder, out var picture) && Picture(picture) is { } bitmap)
        {
            NewCover.Source = bitmap;
            NewCover.IsVisible = true;
            CoverText.Text = "From MusicBrainz, saved into the folder as folder.jpg with the tags.";
        }
        else
        {
            NewCover.IsVisible = false;
            NewCover.Source = null;
            CoverText.Text = "";
        }
        Cover.SongPath = _selected.FirstOrDefault()?.Path ?? _album?.FirstSong;
    }

    /// <summary>The picture, or null when it isn't one (then it isn't saved either).</summary>
    private Bitmap? Picture(byte[] picture)
    {
        try
        {
            using var stream = new MemoryStream(picture);
            return new Bitmap(stream);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException or IOException)
        {
            if (_album is { } album)
                _newCovers.Remove(album.FullFolder);
            return null;
        }
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SongRow.IsChanged) or null)
            Refresh();
    }

    // ───────────── Tools ─────────────

    private void NumberTracks()
    {
        var rows = Songs.Where(_selected.Contains).ToList();
        SongTools.NumberInOrder(rows);
        Done($"Numbered {Count(rows.Count, "song")} 1 to {rows.Count}, in the table's order. Not saved yet.");
    }

    private void NumbersFromFileNames()
    {
        int found = SongTools.NumbersFromFileNames(_selected);
        Done(found == 0 ? "No file name here starts with a track number." : $"Took {Count(found, "track number")} from the file names. Not saved yet.");
    }

    /// <summary>Fixes the case of the selected songs' tags: the choices and every change in a window first.</summary>
    internal Task FixCaseAsync() => TakeChangesAsync(songs => new CaseWindow(songs), "Fixed case");

    /// <summary>Replaces words in the selected songs' tags: the choices and every change in a window first.</summary>
    internal Task ReplaceAsync() => TakeChangesAsync(songs => new ReplaceWindow(songs), "Replaced");

    /// <summary>Takes junk out of the selected songs' tags: the choices and every change in a window first.</summary>
    internal Task RemoveJunkAsync() => TakeChangesAsync(songs => new JunkWindow(songs), "Took out junk");

    /// <summary>Reads the selected songs' file and folder names into their tags: the pattern and every change in a window first.</summary>
    internal Task TagsFromNamesAsync() => TakeChangesAsync(songs => new NamesToTagsWindow(songs), "Read from the file names");

    private Task TakeChangesAsync(Func<IReadOnlyList<SongRow>, Window> window, string did)
    {
        if (_album is null || _busy || _selected.Count == 0)
            return Task.CompletedTask;
        var songs = Songs.Where(_selected.Contains).ToList();
        return Working = Run(async () =>
        {
            if (await ShowChanges(window(songs)) is not { Count: > 0 } changes)
                return;
            int changed = TagTools.Take(changes);
            Done($"{did}: {Count(changes.Count, "tag")} in {Count(changed, "song")} changed. Not saved yet.");
        });
    }

    /// <summary>Looks the album up on MusicBrainz, and takes the release chosen as changes to check.</summary>
    internal Task LookUpAsync()
    {
        if (_album is not { } album || _busy)
            return Task.CompletedTask;
        var rows = _selected.Count > 0 ? _selected : Songs.ToList();
        string name = SongTools.Common(rows, SongFields.Album) is { Length: > 0 } a && a != SongTools.Keep ? a : album.Name;
        string? artist = SongTools.Common(rows, SongFields.AlbumArtist) is { Length: > 0 } aa && aa != SongTools.Keep ? aa
            : album.Artist is "Various artists" or "" ? null : album.Artist;
        _musicBrainz ??= new MusicBrainz(MusicBrainz.NewClient());
        return Working = Run(async () =>
        {
            bool hasCover = await Task.Run(() => AlbumArtFinder.Find(album.FirstSong) is not null);
            var window = new LookupWindow(_musicBrainz, name, artist, hasCover);
            if (await ShowLookup(window) is not { } choice)
                return;
            var (matched, ownYears) = SongTools.TakeRelease(rows, choice.Release, choice.Tracks, choice.FirstReleaseDate, choice.SongYears);
            if (choice.Cover is { } cover)
                _newCovers[album.FullFolder] = cover;
            Done($"Took \"{choice.Release.Title}\" from MusicBrainz: {matched} of {Count(rows.Count, "song")} matched by title"
                + (matched < rows.Count ? " (the others keep their numbers)" : "")
                + (ownYears > 0 ? $", {Count(ownYears, "song")} with {(ownYears == 1 ? "its" : "their")} own year" : "") + ". Check it, then Save.");
        });
    }

    /// <summary>
    /// Renames the selected songs' files from their tags (#332): the pattern and every new name
    /// in a window first, then the files, with GZJam's library following them.
    /// </summary>
    internal Task RenameAsync()
    {
        if (_database is not { } database || _album is null || _busy || _selected.Count == 0)
            return Task.CompletedTask;
        if (_selected.Any(r => r.IsChanged))
        {
            StatusText.Text = "Save or revert the changes first: the names come from the tags in the files.";
            return Task.CompletedTask;
        }
        if (_gzjamOpen)
        {
            StatusText.Text = "Close GZJam to rename files: GZCrate never changes a file GZJam might be playing.";
            return Task.CompletedTask;
        }
        var songs = Songs.Where(_selected.Contains).ToList();
        return Working = Run(async () =>
        {
            var roots = database.GetRoots();
            if (await ShowRename(new RenameWindow(songs, roots)) is not { } plan)
                return;
            var rename = await Task.Run(() => FileRename.Run(database, plan, roots));
            _last = rename;
            await AfterFilesMovedAsync(database, rename.Done, toNew: true);
            StatusText.Text = Said(rename.Done.Count, "Renamed", rename.NotRenamed)
                + (rename.CoversCopied > 0 ? $" {Count(rename.CoversCopied, "folder picture")} copied along." : "");
        });
    }

    /// <summary>
    /// Makes the selected songs' MP3 tags one kind (#76): the choices and every file's change in a
    /// window first, then the files, with GZJam's library reading them again.
    /// </summary>
    internal Task MakeTagsOneKindAsync()
    {
        if (_database is not { } database || _album is null || _busy || _selected.Count == 0)
            return Task.CompletedTask;
        if (WhyNotRewrite("change the tags") is { } why)
        {
            StatusText.Text = why;
            return Task.CompletedTask;
        }
        var songs = Songs.Where(_selected.Contains).ToList();
        return Working = Run(async () =>
        {
            if (await ShowTagKinds(new TagKindsWindow(songs)) is not { } choice)
                return;
            var change = await Task.Run(() => TagKindChange.Run(database, choice));
            _last = change;
            foreach (var row in songs.Where(r => change.Paths.Contains(r.Path)))
                row.Reset(database.FindTrack(row.Path));
            await ReloadAlbumsAsync(database);
            StatusText.Text = Said(change.Changed, "Changed the tags of", change.NotChanged)
                + (change.Changed > 0 ? $" They're ID3v2.{choice.Version} now{(choice.TakeOffOld ? ", with no ID3v1 or APE tags" : "")}." : "");
        });
    }

    /// <summary>Why a job that rewrites the selected songs' files can't run now; null: it can.</summary>
    private string? WhyNotRewrite(string what) =>
        _selected.Any(r => r.IsChanged) ? "Save or revert the changes first: this rewrites the tags in the files."
        : _gzjamOpen ? $"Close GZJam to {what}: GZCrate never changes a file GZJam might be playing."
        : null;

    /// <summary>
    /// Track numbers in the selected songs' files (#76): two digits, and songs with none numbered;
    /// every file's change in a window first.
    /// </summary>
    internal Task TrackNumbersAsync()
    {
        if (_database is not { } database || _album is null || _busy || _selected.Count == 0)
            return Task.CompletedTask;
        if (WhyNotRewrite("write into the files") is { } why)
        {
            StatusText.Text = why;
            return Task.CompletedTask;
        }
        var songs = Songs.Where(_selected.Contains).ToList();
        return Working = Run(async () =>
        {
            if (await ShowTrackNumbers(new TrackNumbersWindow(songs)) is not { } plan)
                return;
            var job = await Task.Run(() => TrackNumberJob.Run(database, plan));
            _last = job;
            foreach (var row in songs.Where(r => job.Paths.Contains(r.Path)))
                row.Reset(database.FindTrack(row.Path));
            await ReloadAlbumsAsync(database);
            StatusText.Text = Said(job.Changed, "Wrote the track numbers of", job.NotChanged);
        });
    }

    /// <summary>
    /// GZJam's BPM and hearts into the selected songs' files (#76), for other players and DJ
    /// tools; every file's change in a window first.
    /// </summary>
    internal Task GZJamDataIntoFilesAsync()
    {
        if (_database is not { } database || _album is null || _busy || _selected.Count == 0)
            return Task.CompletedTask;
        if (WhyNotRewrite("write into the files") is { } why)
        {
            StatusText.Text = why;
            return Task.CompletedTask;
        }
        var songs = Songs.Where(_selected.Contains).ToList();
        return Working = Run(async () =>
        {
            if (await ShowGZJamData(new GZJamDataWindow(songs)) is not { } plan)
                return;
            var job = await Task.Run(() => GZJamDataJob.Run(database, plan));
            _last = job;
            foreach (var row in songs.Where(r => job.Paths.Contains(r.Path)))
                row.Reset(database.FindTrack(row.Path));
            await ReloadAlbumsAsync(database);
            StatusText.Text = Said(job.Changed, "Wrote GZJam's BPM and hearts into", job.NotChanged);
        });
    }

    /// <summary>
    /// Covers (#76) for the selected songs: the folder's picture into each, a song's cover saved as
    /// the folder's, or big covers made smaller; every file's change in a window first.
    /// </summary>
    internal Task CoversAsync()
    {
        if (_database is not { } database || _album is null || _busy || _selected.Count == 0)
            return Task.CompletedTask;
        if (WhyNotRewrite("change the covers") is { } why)
        {
            StatusText.Text = why;
            return Task.CompletedTask;
        }
        var songs = Songs.Where(_selected.Contains).ToList();
        return Working = Run(async () =>
        {
            if (await ShowCovers(new CoversWindow(songs)) is not { } choice)
                return;
            var job = await Task.Run(() => CoverJob.Run(database, choice.Task, choice.Longest, choice.Steps));
            _last = job;
            foreach (var row in songs.Where(r => job.Paths.Contains(r.Path)))
                row.Reset(database.FindTrack(row.Path));
            await ReloadAlbumsAsync(database);
            StatusText.Text = choice.Task switch
            {
                CoverTask.ToFolder => Said(job.Changed, "Saved", job.NotChanged, "folder picture"),
                CoverTask.IntoSongs => Said(job.Changed, "Put the folder's picture into", job.NotChanged),
                _ => Said(job.Changed, "Made the covers smaller in", job.NotChanged),
            };
            ShowCover();
        });
    }

    /// <summary>
    /// Files renamed or put back: the albums they left and joined are read again, and the album
    /// they're in now is opened. Changes not saved in other albums wait as they were.
    /// </summary>
    private async Task AfterFilesMovedAsync(LibraryDatabase database, IReadOnlyList<(string From, string To)> moved, bool toNew)
    {
        foreach (var (from, to) in moved)
        {
            _rowsByFolder.Remove(Path.GetDirectoryName(from)!);
            _rowsByFolder.Remove(Path.GetDirectoryName(to)!);
        }
        if (moved.Count > 0)
        {
            string now = Path.GetDirectoryName(toNew ? moved[0].To : moved[^1].To)!;
            _album = null;
            var albums = await Task.Run(() => Album.FromSongs(database.Search(null)));
            _albums = albums;
            ShowAlbums();
            if (albums.FirstOrDefault(a => a.FullFolder == now) is { } there)
            {
                if (AlbumList.ItemsSource is IEnumerable<Album> shown && shown.Contains(there))
                    AlbumList.SelectedItem = there;
                else
                    Open(there);
            }
        }
    }

    /// <summary>A tool changed songs: the panel shows them again, and says what was done.</summary>
    private void Done(string said)
    {
        ShowSelection();
        StatusText.Text = said;
    }

    private void ShowFields()
    {
        foreach (var field in _fields)
            field.Show(_selected);
    }

    // ───────────── Save, Undo, Revert ─────────────

    private List<SongRow> Changed => _rowsByFolder.Values.SelectMany(r => r).Where(r => r.IsChanged).ToList();

    private string? WhyNotSave()
    {
        var changed = Changed;
        if (changed.Count == 0 && _newCovers.Count == 0)
            return "Nothing to save.";
        foreach (var row in changed)
        {
            foreach (var (field, value) in row.Pending)
            {
                if (SongTools.Problem(field, value) is { } problem)
                    return $"{problem} ({row.FileName}).";
            }
        }
        return _gzjamOpen ? "Close GZJam to save: GZCrate never changes a file GZJam might be playing." : null;
    }

    internal Task SaveAsync()
    {
        if (_database is not { } database || _busy || WhyNotSave() is { } why)
        {
            if (!_busy && _database is not null)
                StatusText.Text = WhyNotSave();
            return Task.CompletedTask;
        }
        return Working = Run(async () =>
        {
            var rows = Changed;
            var changes = rows.ToDictionary(r => r.Path, r => r.Pending, StringComparer.Ordinal);
            var covers = _newCovers.Select(c => (c.Key, c.Value)).ToList();
            var save = await Task.Run(() => TagSave.Write(database, changes, covers));
            _last = save;
            _newCovers.Clear();
            var failed = save.NotWritten.Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
            foreach (var row in rows.Where(r => !failed.Contains(r.Path)))
                row.Reset(database.FindTrack(row.Path));
            await ReloadAlbumsAsync(database);
            StatusText.Text = Said(save.Written, "Saved", save.NotWritten) + (save.CoversSaved > 0 ? $" {Count(save.CoversSaved, "cover")} saved in {(save.CoversSaved == 1 ? "its folder" : "their folders")}." : "");
        });
    }

    internal Task UndoAsync()
    {
        if (_database is not { } database || _last is null || _busy)
            return Task.CompletedTask;
        if (_gzjamOpen)
        {
            StatusText.Text = "Close GZJam to undo: GZCrate never changes a file GZJam might be playing.";
            return Task.CompletedTask;
        }
        return Working = Run(async () =>
        {
            switch (_last)
            {
                case TagSave save:
                {
                    var failed = await Task.Run(save.Undo);
                    _last = null;
                    foreach (var row in _rowsByFolder.Values.SelectMany(r => r).Where(r => save.Paths.Contains(r.Path)))
                        row.Reset(database.FindTrack(row.Path));
                    await ReloadAlbumsAsync(database);
                    StatusText.Text = Said(save.Written - failed.Count, "Put back", failed);
                    break;
                }
                case CoverJob covers:
                {
                    var failed = await Task.Run(covers.Undo);
                    _last = null;
                    foreach (var row in _rowsByFolder.Values.SelectMany(r => r).Where(r => covers.Paths.Contains(r.Path)))
                        row.Reset(database.FindTrack(row.Path));
                    await ReloadAlbumsAsync(database);
                    StatusText.Text = covers.Paths.Count > 0
                        ? Said(covers.Changed - failed.Count, "Put back the covers of", failed)
                        : Said(covers.Changed - failed.Count, "Took away", failed, "folder picture");
                    ShowCover();
                    break;
                }
                case TagJob data:
                {
                    var failed = await Task.Run(data.Undo);
                    _last = null;
                    foreach (var row in _rowsByFolder.Values.SelectMany(r => r).Where(r => data.Paths.Contains(r.Path)))
                        row.Reset(database.FindTrack(row.Path));
                    await ReloadAlbumsAsync(database);
                    StatusText.Text = Said(data.Changed - failed.Count, "Put back the tags of", failed);
                    break;
                }
                case TagKindChange change:
                {
                    var failed = await Task.Run(change.Undo);
                    _last = null;
                    foreach (var row in _rowsByFolder.Values.SelectMany(r => r).Where(r => change.Paths.Contains(r.Path)))
                        row.Reset(database.FindTrack(row.Path));
                    await ReloadAlbumsAsync(database);
                    StatusText.Text = Said(change.Changed - failed.Count, "Put back the tags of", failed);
                    break;
                }
                case FileRename rename:
                {
                    var renamed = rename.Done.ToList();
                    var failed = await Task.Run(rename.Undo);
                    _last = null;
                    await AfterFilesMovedAsync(database, renamed.Select(r => (r.To, r.From)).ToList(), toNew: true);
                    StatusText.Text = Said(renamed.Count - failed.Count(f => renamed.Any(r => r.To == f.Path)), "Put back", failed);
                    break;
                }
            }
        });
    }

    /// <summary>Forgets every change not saved.</summary>
    internal void Revert()
    {
        foreach (var row in Changed)
            row.Reset();
        _newCovers.Clear();
        Done("Changes not saved were forgotten.");
    }

    private async Task ReloadAsync()
    {
        if (_database is not { } database || _busy)
            return;
        if (Changed.Count > 0 || _newCovers.Count > 0)
        {
            StatusText.Text = "Save or revert the changes first: reading the library again would forget them.";
            return;
        }
        _rowsByFolder.Clear();
        _album = null;
        await ReloadAlbumsAsync(database);
    }

    /// <summary>The album list read again (its problems change with a save), the open album still open.</summary>
    private async Task ReloadAlbumsAsync(LibraryDatabase database)
    {
        var albums = await Task.Run(() => Album.FromSongs(database.Search(null)));
        string? open = _album?.FullFolder;
        _album = null;
        _albums = albums;
        ShowAlbums();
        if (open is not null && albums.FirstOrDefault(a => a.FullFolder == open) is { } again)
        {
            if (AlbumList.ItemsSource is IEnumerable<Album> shown && shown.Contains(again))
                AlbumList.SelectedItem = again;
            else
                Open(again);
        }
    }

    // ───────────── State ─────────────

    private void Refresh()
    {
        _gzjamOpen = _isGZJamOpen();
        GZJamState.Text = _database is null ? "" : _gzjamOpen ? "GZJam is open: close it to save" : "GZJam is closed";
        GZJamState.Foreground = this.TryFindResource(_gzjamOpen ? "ChangedBrush" : "MutedBrush", ActualThemeVariant, out var brush) ? brush as Avalonia.Media.IBrush : null;
        bool can = !_busy && WhyNotSave() is null;
        SaveButton.IsEnabled = SaveMenu.IsEnabled = can;
        UndoButton.IsEnabled = UndoMenu.IsEnabled = !_busy && _last is not null;
        bool open = _album is not null && !_busy;
        LookupButton.IsEnabled = LookupMenu.IsEnabled = open;
        NumberButton.IsEnabled = NumberMenu.IsEnabled = NumbersFromNamesMenu.IsEnabled = open && _selected.Count > 0;
        RenameButton.IsEnabled = RenameMenu.IsEnabled = TagKindsMenu.IsEnabled = CoversMenu.IsEnabled = GZJamDataMenu.IsEnabled = TrackNumbersMenu.IsEnabled = open && _selected.Count > 0;
        CaseMenu.IsEnabled = ReplaceMenu.IsEnabled = NamesToTagsMenu.IsEnabled = JunkMenu.IsEnabled = open && _selected.Count > 0;
        RevertMenu.IsEnabled = Changed.Count > 0 || _newCovers.Count > 0;
        ReloadButton.IsEnabled = ReloadMenu.IsEnabled = !_busy;
        int changed = Changed.Count;
        string songs = _album is null ? "" : $"{Count(_songs?.Count ?? 0, "song")}, {_selected.Count:N0} selected";
        string pending = changed == 0 && _newCovers.Count == 0 ? ""
            : $"{Count(changed, "song")} changed{(_newCovers.Count > 0 ? $", {Count(_newCovers.Count, "cover")}" : "")}, not saved";
        SummaryText.Text = string.Join(" · ", new[] { songs, pending }.Where(s => s.Length > 0));
        PendingDot.IsVisible = pending.Length > 0;
    }

    private async Task Run(Func<Task> work)
    {
        _busy = true;
        Refresh();
        try
        {
            await work();
        }
        finally
        {
            _busy = false;
            Refresh();
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.Control && e.Key != Key.F5)
            return;
        switch (e.Key)
        {
            case Key.S: _ = SaveAsync(); break;
            case Key.Z when e.Source is not TextBox: _ = UndoAsync(); break;
            case Key.L: _ = LookUpAsync(); break;
            case Key.R: _ = RenameAsync(); break;
            case Key.K: _ = FixCaseAsync(); break;
            case Key.H: _ = ReplaceAsync(); break;
            case Key.T: _ = TagsFromNamesAsync(); break;
            case Key.J: _ = RemoveJunkAsync(); break;
            case Key.A when e.Source is not TextBox: SongGrid.SelectAll(); break;
            case Key.F5: _ = ReloadAsync(); break;
            default: return;
        }
        e.Handled = true;
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_closingAnyway || (Changed.Count == 0 && _newCovers.Count == 0))
            return;
        e.Cancel = true;
        if (await Confirm.ShowAsync(this, "Changes not saved",
                $"{Count(Changed.Count, "song")} changed in GZCrate aren't saved. Close and forget them?", "Close without saving"))
        {
            _closingAnyway = true;
            Close();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _art?.Dispose();
    }

    /// <summary>"Saved 12 files." or "Saved 11 files. 1 couldn't be: Song.mp3 (the file is read-only)."</summary>
    private static string Said(int done, string what, IReadOnlyList<(string Path, string Why)> failed, string noun = "file")
    {
        string text = $"{what} {Count(done, noun)}.";
        if (failed.Count > 0)
            text += $" {failed.Count} couldn't be: " + string.Join("; ", failed.Take(3).Select(f => $"{Path.GetFileName(f.Path)} ({f.Why})"))
                + (failed.Count > 3 ? $"; and {failed.Count - 3} more" : "") + ".";
        return text;
    }

    private static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n:N0} {what}s";
}
