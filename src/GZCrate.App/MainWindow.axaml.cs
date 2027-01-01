using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GZJam.Library;
using GZJam.UI;
using GZJam.UI.Controls;

namespace GZCrate.App;

/// <summary>
/// GZCrate's window (#76), a tag editor as DJs know them: where the songs are on the left, the selected
/// songs' tags in the middle, the songs in a table on the right. On the left, Library (#546) is
/// GZJam's: every song, with its search, the albums, or a playlist; Files (#547), any folder on the
/// computer, and the songs of one outside the music can be added to it (#515). A CD in the drive opens there to be ripped
/// (#41), and a recording to be made and split (#523). Every change waits, shown in
/// the problem color, until Save writes it into the files; Undo puts them back. No song in GZJam's
/// library is written while GZJam is open, so a file it might be playing never changes under it,
/// and a long job on them stops if GZJam opens.
/// </summary>
public partial class MainWindow : Window
{
    private SongStore? _store;   // what the jobs work with: GZJam's library, or an empty one while there's none
    private IReadOnlyList<Album> _albums = [];   // the library's
    private Dictionary<string, Album>? _albumsByFolder;
    private readonly Dictionary<string, SongRow> _rows = new(StringComparer.Ordinal);   // by path: a song is one row wherever it's listed, and its changes stay on it
    private readonly HashSet<SongRow> _changed = [];
    private readonly Dictionary<SongRow, string> _problems = [];   // changes that can't be saved, and why
    private AlbumArtCache? _art, _otherArt;   // the library's covers, and those of songs outside it
    private OwnLibrary? _own;
    private object? _lastJob;
    private string? _openFolder;   // the album open when a CD, a list or Files was gone to; null for all of them
    private readonly IReadOnlyList<TagField> _fields = TagField.All();
    private DataGridCollectionView? _songs;
    private List<SongRow> _selected = [];
    private Album? _album;
    private IReadOnlyList<Album>? _whole;   // the albums open as the whole collection, instead of one album
    private CancellationTokenSource? _stop;   // the job writing into the files now, to stop
    private bool _stoppedForGZJam, _refreshQueued;
    private LibraryDatabase? _database;   // GZJam's library; null when it has none yet
    private MusicBrainz? _musicBrainz;
    private bool _busy, _gzjamOpen, _closingAnyway, _onLibrary;   // _onLibrary: the job running changes songs in the library
    private readonly Func<bool> _isGZJamOpen = () => GZJamPipe.IsRunning(GZJamPaths.DataDirectory);
    private string _recipesFile = RecipeBook.DefaultFile;
    private readonly ISoundPlayer? _soundPlayer;
    private bool _backedUp;
    private List<Recipe> _recipes = [];
    private readonly ICdDrives? _cdDrives;
    private Dictionary<string, CdAlbum> _cds = new(StringComparer.Ordinal);   // the CDs in the drives, by drive and disc
    private CdAlbum? _cd;   // the CD open, instead of an album
    private bool _checkingDrives, _ripping, _cleaning;
    private readonly RecordingItem _recording = new();
    private bool _recordOpen;   // the recording is open, instead of an album
    private readonly List<MenuItem> _recipeItems = [];

    private bool _libraryOnly;
    private string _saveSettingsFile = "";
    private bool _showingFields;

    /// <summary>The tags GZJam keeps in its library alone, by song: the tag panel's dots.</summary>
    private ILookup<string, string>? _edited;

    /// <summary>For the visual designer.</summary>
    public MainWindow()
    {
        InitializeComponent();
        ShowLookup = window => window.ShowDialog<LookupChoice?>(this);
        ShowRename = window => window.ShowDialog<IReadOnlyList<RenameStep>?>(this);
        ShowChanges = window => window.ShowDialog<IReadOnlyList<TagChange>?>(this);
        ShowTagKinds = window => window.ShowDialog<TagKindChoice?>(this);
        ShowCovers = window => window.ShowDialog<CoverChoice?>(this);
        ShowCollections = window => window.ShowDialog<IReadOnlyList<CollectionChoice>?>(this);
        ShowGZJamData = window => window.ShowDialog<IReadOnlyList<DataStep>?>(this);
        ShowTrackNumbers = window => window.ShowDialog<NumberChoice?>(this);
        ShowTrim = window => window.ShowDialog<TrimOrder?>(this);
        NewPlayer = () => new ComparePlayer(Output);
        ShowClean = window => window.ShowDialog<IReadOnlyList<CleanOrder>?>(this);
        ShowAdd = window => window.ShowDialog<AddChoice?>(this);
        ShowDuplicates = window => window.ShowDialog<AsideChoice?>(this);
        ShowMissing = window => window.ShowDialog<IReadOnlyList<(string From, string To)>?>(this);
        ShowRecipeRun = window => window.ShowDialog<RecipePlan?>(this);
        ShowRecipes = window => window.ShowDialog(this);
        AskDelete = async question => (await MoveDialogs.Question(question, "Delete").ShowDialog<MoveAnswer>(this)).Yes;
        AskMove = question => MoveDialogs.Question(question).ShowDialog<MoveAnswer>(this);
        ShowMoveTo = window => window.ShowDialog<string?>(this);
        AskSmart = window => window.ShowDialog<SmartSearch?>(this);
        AskName = window => window.ShowDialog<string?>(this);
        CdPane.ShowLookup = window => ShowLookup(window);
        RecordPane.Songs.ShowLookup = window => ShowLookup(window);
        RecordPane.Ask = (title, question, yes) => Confirm.ShowAsync(this, title, question, yes);
        Ask = (title, question, yes) => Confirm.ShowAsync(this, title, question, yes);
    }

    internal MainWindow(LibraryStatus status, Func<bool>? isGZJamOpen = null, MusicBrainz? musicBrainz = null, ICdDrives? cdDrives = null,
        ISoundSources? soundSources = null, ISoundPlayer? soundPlayer = null) : this()
    {
        Status = status;
        _isGZJamOpen = isGZJamOpen ?? _isGZJamOpen;
        _musicBrainz = musicBrainz;
        _cdDrives = cdDrives;
        Headline.Text = status.Headline;
        Detail.Text = status.Detail;
        TagFields.ItemsSource = _fields;
        SetUpValues();
        SizeChanged += (_, e) => Toolbar.Classes.Set("narrow", e.NewSize.Width < 1000);   // icons alone; the words are in their tips

        SaveButton.Click += async (_, _) => await SaveAsync();
        SaveMenu.Click += async (_, _) => await SaveAsync();
        UndoButton.Click += async (_, _) => await UndoAsync();
        UndoMenu.Click += async (_, _) => await UndoAsync();
        IntoFilesKey.Click += (_, _) => SaveInto(libraryOnly: false);
        LibraryOnlyKey.Click += (_, _) => SaveInto(libraryOnly: true);
        RevertButton.Click += async (_, _) => await AskRevertAsync();
        RevertMenu.Click += async (_, _) => await AskRevertAsync();
        ReloadMenu.Click += async (_, _) => await RefreshAsync();
        ReloadButton.Click += async (_, _) => await RefreshAsync();
        ExitMenu.Click += (_, _) => Close();
        FindMenu.Click += (_, _) => Find();
        SelectAllMenu.Click += (_, _) => SongGrid.SelectAll();
        LookupButton.Click += async (_, _) => await LookUpAsync();
        LookupMenu.Click += async (_, _) => await LookUpAsync();
        TrackNumbersMenu.Click += async (_, _) => await TrackNumbersAsync();
        RenameButton.Click += async (_, _) => await RenameAsync();
        RenameMenu.Click += async (_, _) => await RenameAsync();
        CaseMenu.Click += async (_, _) => await FixCaseAsync();
        ReplaceMenu.Click += async (_, _) => await ReplaceAsync();
        NamesToTagsMenu.Click += async (_, _) => await TagsFromNamesAsync();
        JunkMenu.Click += async (_, _) => await RemoveJunkAsync();
        SetUpCollections();
        SetUpMarks();
        SetUpColumns();
        TagKindsMenu.Click += async (_, _) => await MakeTagsOneKindAsync();
        CoversMenu.Click += async (_, _) => await CoversAsync();
        GZJamDataMenu.Click += async (_, _) => await GZJamDataIntoFilesAsync();
        TrimMenu.Click += async (_, _) => await TrimAsync();
        CleanMenu.Click += async (_, _) => await CleanUpAsync();
        DuplicatesMenu.Click += async (_, _) => await FindDuplicatesAsync();
        MissingMenu.Click += async (_, _) => await FindMissingAsync();
        RipButton.Click += async (_, _) => await OpenCdAsync();
        RipMenu.Click += async (_, _) => await OpenCdAsync();
        CdList.SelectionChanged += (_, _) => OpenCd(CdList.SelectedItem as CdAlbum);
        CdPane.Albums = () => _albums;
        CdPane.WhyNot = () => _gzjamOpen ? "Close GZJam to rip: GZCrate leaves the computer to the music while it's open." : null;
        CdPane.RipAsked += async order => await RipAsync(order);
        _soundPlayer = soundPlayer ?? new SoundPlayer(Output);
        RecordPane.SetUp(soundSources ?? new SoundSources(), _soundPlayer);
        RecordButton.Click += async (_, _) => await OpenRecordingAsync();
        RecordMenu.Click += async (_, _) => await OpenRecordingAsync();
        RecordList.ItemsSource = new[] { _recording };
        RecordList.SelectionChanged += async (_, _) =>
        {
            if (RecordList.SelectedItem is null)
                return;
            await OpenRecordingAsync();
            if (!_recordOpen)
                RecordList.SelectedItem = null;   // not while a job runs
        };
        RecordPane.Changed += ShowRecording;
        RecordPane.Songs.Albums = () => _albums;
        RecordPane.Songs.WhyNot = () => _gzjamOpen ? "Close GZJam to save the songs: GZCrate leaves the computer to the music while it's open." : null;
        RecordPane.Songs.RipAsked += async order => await RipAsync(order);
        _recipes = RecipeBook.Load(_recipesFile);
        ShowRecipeMenus();
        AboutMenu.Click += (_, _) => StatusText.Text = $"GZCrate {About}: tidy your music collection's tags and covers, for GZJam.";
        OnlyToFix.IsCheckedChanged += (_, _) => { OnlyToFixMenu.IsChecked = OnlyToFix.IsChecked == true; ShowAlbums(); };
        OnlyToFixMenu.Click += (_, _) => OnlyToFix.IsChecked = OnlyToFixMenu.IsChecked;
        AlbumFilter.TextChanged += (_, _) => ShowAlbums();
        SetUpLibrary();
        SetUpFilter();
        SetUpFiles();
        SetUpMoving();
        SetUpDeleting();
        SetUpPlaylists();
        SetUpDragging();
        SetUpCover();
        SetUpListening();
        AddButton.Click += async (_, _) => await AddToMusicAsync();
        AddMenu.Click += async (_, _) => await AddToMusicAsync();
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Link : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            var dropped = e.DataTransfer.TryGetFiles()?.Select(item => item.TryGetLocalPath()).OfType<string>().ToList() ?? [];
            if (dropped.Select(p => Directory.Exists(p) ? p : Path.GetDirectoryName(p)).OfType<string>().FirstOrDefault() is { } folder)
                await OpenFolderAsync(folder);
        });
        AlbumList.SelectionChanged += (_, _) => Open(AlbumList.SelectedItem as Album);
        WholeList.SelectionChanged += (_, _) =>
        {
            if (WholeList.SelectedItem is not null)
                OpenWhole();
        };
        StopButton.Click += (_, _) => _stop?.Cancel();
        foreach (var field in _fields)
            field.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(TagField.Text))
                    return;
                if (!_showingFields && HasChanges)
                    StatusText.Text = SaveDoes;   // typed: what Save will do, in place of what the last one did
                Refresh();   // once, after every selected song took it
            };
        SongGrid.SelectionChanged += (_, _) =>
        {
            if (!_choosingSongs)
                ShowSelection();
        };
        KeyDown += OnKeyDown;

        if (status.Database is { } database)
        {
            _database = database;
            _store = database;
            Detail.Text = $"{status.Detail}. Finding your songs…";
            SongSearchBox.Library = database;
            _art = new AlbumArtCache(database, Path.Combine(Path.GetDirectoryName(Path.GetFullPath(database.DatabasePath))!, "art"));
            AlbumArt.SetCache(this, _art);
            AlbumsLoaded = LoadAsync(database, status.Detail);
        }
        else if (status.Match == LibraryVersionMatch.Missing)
            AlbumsLoaded = ShowFilesAloneAsync();
        if (_store is not null)
        {
            // GZJam opening or closing changes whether Save can: look now and then.
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += async (_, _) =>
            {
                Tick();
                await CheckDrivesAsync();
                await CheckSticksAsync();
                await RecordPane.FindSourcesAsync();
            };
            Opened += (_, _) => timer.Start();
            Closed += (_, _) => timer.Stop();
        }
        Refresh();
    }

    internal LibraryStatus? Status { get; }

    /// <summary>Done when the albums are on screen (tests wait on it).</summary>
    internal Task AlbumsLoaded { get; private set; } = Task.CompletedTask;

    /// <summary>Done when the last save, undo, look-up or job is (tests wait on it).</summary>
    internal Task Working { get; private set; } = Task.CompletedTask;

    internal IReadOnlyList<Album> AllAlbums => _albums;

    /// <summary>
    /// GZJam has made its library since GZCrate started without one: these may be its songs now, so
    /// nothing changes until GZCrate is opened again and knows.
    /// </summary>
    private bool LibraryCame => _database is null && _store is not null && (_gzjamOpen || File.Exists(Status?.Path));

    /// <summary>GZJam is open and has the song, so it isn't changed: it might be playing it. A song outside its library isn't on air.</summary>
    private bool Held(SongRow song) => LibraryCame || _gzjamOpen && song.InLibrary;

    private bool Held(IReadOnlyList<SongRow> songs) => LibraryCame || _gzjamOpen && songs.Any(s => s.InLibrary);

    private string WhyHeld(string what) => LibraryCame ? "GZJam has a library now. Close GZJam and GZCrate, then open GZCrate again."
        : $"Close GZJam to {what}: GZCrate never changes a file GZJam might be playing.";

    private bool HasChanges => _changed.Count > 0;

    /// <summary>The whole collection is open: every album listed, as one.</summary>
    internal bool WholeOpen => _whole is not null;

    /// <summary>An album, the whole collection, or a list of songs is open.</summary>
    private bool IsOpen => _album is not null || _whole is not null || _listing;

    /// <summary>
    /// What Undo puts back: the last save (TagSave), rename (FileRename), change of tag kind
    /// (TagKindChange), covers (CoverJob), songs added to the music (AddToMusic) or another job
    /// writing into the files (TagJob). A job replaced lets go of its backups.
    /// </summary>
    private object? _last
    {
        get => _lastJob;
        set
        {
            if (!ReferenceEquals(value, _lastJob))
                (_lastJob as IDisposable)?.Dispose();
            if (value is not null)
                _marks.Clear();   // older than it
            _lastJob = value;
        }
    }

    /// <summary>The songs in the table, in its order.</summary>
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
    internal Func<TrackNumbersWindow, Task<NumberChoice?>> ShowTrackNumbers { get; set; }

    /// <summary>Shows Trim song; tests answer it themselves.</summary>
    internal Func<TrimWindow, Task<TrimOrder?>> ShowTrim { get; set; }

    /// <summary>Shows Clean up old recordings; tests answer it themselves.</summary>
    internal Func<CleanWindow, Task<IReadOnlyList<CleanOrder>?>> ShowClean { get; set; }

    /// <summary>Shows Add to my music; tests answer it themselves.</summary>
    internal Func<AddWindow, Task<AddChoice?>> ShowAdd { get; set; }

    /// <summary>Shows Find duplicates; tests answer it themselves.</summary>
    internal Func<DuplicatesWindow, Task<AsideChoice?>> ShowDuplicates { get; set; }

    /// <summary>Asks before changes not saved are forgotten; tests answer it themselves.</summary>
    internal Func<string, string, string, Task<bool>> Ask { get; set; }

    /// <summary>Shows Find missing files; tests answer it themselves.</summary>
    internal Func<MissingWindow, Task<IReadOnlyList<(string From, string To)>?>> ShowMissing { get; set; }

    /// <summary>Where the last choices of Add to my music are kept (tests use their own).</summary>
    internal string AddSettingsFile { get; set; } = AddSettings.DefaultFile;

    /// <summary>The pattern last renamed with; tests set their own.</summary>
    internal string RenameSettingsFile { get; set; } = RenameSettings.DefaultFile;

    /// <summary>What Trim song and Clean up old recordings play with; tests have one that makes no sound.</summary>
    internal Func<IComparePlayer> NewPlayer { get; set; }

    /// <summary>Shows what a recipe will change; tests answer it themselves.</summary>
    internal Func<RecipeRunWindow, Task<RecipePlan?>> ShowRecipeRun { get; set; }

    /// <summary>Shows the recipes to make and change; tests work it themselves.</summary>
    internal Func<RecipesWindow, Task> ShowRecipes { get; set; }

    /// <summary>Where the recipes are kept (tests use their own).</summary>
    internal string RecipesFile
    {
        get => _recipesFile;
        set
        {
            _recipesFile = value;
            _recipes = RecipeBook.Load(value);
            ShowRecipeMenus();
        }
    }

    internal IReadOnlyList<Recipe> Recipes => _recipes;

    /// <summary>
    /// Keep GZJam's automatic daily copy of the library before the first change (set as GZCrate
    /// starts; tests leave it off, so their throwaway libraries aren't copied).
    /// </summary>
    internal bool KeepsBackups { get; set; }

    /// <summary>GZJam's settings, which go into the backup with the library.</summary>
    internal string SettingsFile { get; set; } = GZJamPaths.SettingsFile;

    private static string About =>
        typeof(MainWindow).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion.Split('+')[0] ?? "";

    // ───────────── Albums ─────────────

    private async Task LoadAsync(LibraryDatabase database, string detail)
    {
        try
        {
            ShowLoaded(await Task.Run(() =>
            {
                TagBackups.CleanUp();
                OwnLibrary.CleanUp();
                _edited = database.GetTagEditFields();
                return Album.FromSongs(database.Search(null), Collections.IsMarked);
            }));
        }
        catch (Exception e)
        {
            Detail.Text = $"{detail}, but GZCrate couldn't read them: {e.Message}";
        }
    }

    private void ShowLoaded(IReadOnlyList<Album> albums)
    {
        Message.IsVisible = false;
        Editor.IsVisible = true;
        ShowRecording();
        TakeAlbums(albums);
        ShowAlbums();
        StatusText.Text = SaveDoes;
        OpenList(_songsItem);
        Playlists = ReadPlaylistsAsync();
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
        CountMusic();
        AlbumCount.Text = shown.Count == _albums.Count
            ? $"{Count(_albums.Count, "album")}, {toFix:N0} to fix"
            : $"{shown.Count:N0} of {Count(_albums.Count, "album")}";

        string name = filter.Length > 0 ? $"All albums with \"{filter}\""
            : OnlyToFix.IsChecked == true ? "All albums to fix"
            : "Whole collection";
        WholeList.ItemsSource = new[] { new WholeCollection(name, $"{Count(shown.Count, "album")} · {Count(shown.Sum(x => x.Songs.Count), "song")}") };
        if (_whole is not null)
        {
            WholeList.SelectedIndex = 0;
            if (!shown.SequenceEqual(_whole))
                OpenWhole(force: true);   // what's listed is what's open
        }
    }

    /// <summary>The albums shown in the list, in its order.</summary>
    private List<Album> Shown => AlbumList.ItemsSource is IEnumerable<Album> shown ? shown.ToList() : [];

    private void TakeAlbums(IReadOnlyList<Album> albums) => (_albums, _albumsByFolder) = (albums, null);

    /// <summary>The library's album in a folder on disk.</summary>
    private Album? AlbumIn(string folder) => (_albumsByFolder ??= _albums.ToDictionary(a => a.FullFolder, StringComparer.Ordinal)).GetValueOrDefault(folder);

    /// <summary>
    /// These albums' rows. A song that's gone stays with its album while changes wait on it.
    /// </summary>
    private List<SongRow> RowsOf(params IReadOnlyList<Album> albums)
    {
        var changed = _changed.Where(r => r.InLibrary).ToLookup(r => r.Folder, StringComparer.Ordinal);
        var rows = new List<SongRow>();
        foreach (var album in albums)
        {
            var songs = album.Songs.Select(s => RowOf(s, inLibrary: true, take: false)).ToList();
            songs.AddRange(changed[album.FullFolder].Except(songs));
            rows.AddRange(songs.OrderBy(r => r.FileName, StringComparer.OrdinalIgnoreCase));
        }
        return rows;
    }

    /// <summary>A song's row, made the first time; with <paramref name="take"/>, showing the song as it's given.</summary>
    private SongRow RowOf(Track song, bool inLibrary, bool take = true)
    {
        if (!_rows.TryGetValue(song.Path, out var row))
        {
            _rows[song.Path] = row = new SongRow(song, inLibrary);
            row.PropertyChanged += OnRowChanged;
            return row;
        }
        if (take || row.InLibrary != inLibrary)
            row.Take(song);
        row.InLibrary = inLibrary;
        return row;
    }

    /// <summary>A song's row let go (its file moved, say), with any changes on it.</summary>
    private void ForgetRow(string path)
    {
        if (!_rows.Remove(path, out var row))
            return;
        row.PropertyChanged -= OnRowChanged;
        _changed.Remove(row);
        _problems.Remove(row);
    }

    private void ForgetRows()
    {
        foreach (var row in _rows.Values)
            row.PropertyChanged -= OnRowChanged;
        _rows.Clear();
        _changed.Clear();
        _problems.Clear();
    }

    /// <summary>
    /// Opens every album listed as one (#76): their songs in the table, album after album, all
    /// selected, so the tag panel and every tool work on them all.
    /// </summary>
    internal void OpenWhole(bool force = false)
    {
        LeaveFiles();
        var shown = Shown;
        if (!force && _whole is not null && shown.SequenceEqual(_whole))
            return;
        _album = null;
        CloseCd();
        CloseRecording();
        _whole = shown;
        ShowAlbumsPart();
        AlbumList.SelectedItem = null;
        if (WholeList.SelectedIndex != 0)
            WholeList.SelectedIndex = 0;
        ShowRows(RowsOf(shown));
    }

    private void ShowRows(List<SongRow> rows)
    {
        _songs = new DataGridCollectionView(rows);
        SongGrid.ItemsSource = _songs;
        SongGrid.SelectAll();
        ShowSelection();
        ReadAdded();
    }

    /// <summary>Opens an album: its songs in the table, all selected. Changes to other albums wait, unsaved, until Save.</summary>
    internal void Open(Album? album)
    {
        if (album is null || ReferenceEquals(album, _album))
            return;
        LeaveFiles();
        _album = album;
        _whole = null;
        CloseCd();
        CloseRecording();
        ShowAlbumsPart();
        WholeList.SelectedItem = null;
        ShowRows(RowsOf(album));
    }

    // ───────────── CDs ─────────────

    /// <summary>
    /// Looks at the drives (#41): a CD put in shows above the albums, and one taken out goes from
    /// there. Not while a disc is being ripped, which has the drive to itself.
    /// </summary>
    internal async Task CheckDrivesAsync()
    {
        if (_cdDrives is not { } drives || _checkingDrives || _ripping || !Editor.IsVisible)
            return;
        _checkingDrives = true;
        try
        {
            var found = await Task.Run(() =>
            {
                var discs = new List<(string Key, ICdDrive Drive, CdContents Contents)>();
                foreach (var drive in drives.Find())
                {
                    if (drive.Read() is { } contents)
                        discs.Add(($"{discs.Count} {drive.Name} {contents.DiscId}", drive, contents));
                    drive.Release();
                }
                return discs;
            });
            if (_ripping || found.Select(f => f.Key).SequenceEqual(_cds.Keys))
                return;
            _cds = found.ToDictionary(f => f.Key, f => _cds.GetValueOrDefault(f.Key) ?? new CdAlbum(f.Drive, f.Contents), StringComparer.Ordinal);
            var open = _cd;
            CdList.ItemsSource = _cds.Values.ToList();
            CdList.IsVisible = _cds.Count > 0;
            if (open is null)
                return;
            if (_cds.ContainsValue(open))
                CdList.SelectedItem = open;
            else
                LeaveCd();
        }
        finally
        {
            _checkingDrives = false;
        }
    }

    /// <summary>Rip CD: opens the CD in the drive, or says there's none.</summary>
    internal async Task OpenCdAsync()
    {
        if (_busy)
            return;
        await CheckDrivesAsync();
        if (_cds.Count > 0)
            CdList.SelectedItem ??= _cds.Values.First();
        else
            StatusText.Text = "No audio CD found. Put one in the drive: it shows at the top left once it's read.";
    }

    /// <summary>Opens a CD where an album's songs are.</summary>
    internal void OpenCd(CdAlbum? cd)
    {
        if (cd is null || ReferenceEquals(cd, _cd))
            return;
        CloseRecording();
        LeaveFiles();
        _cd = cd;
        CloseAlbums();
        CdPane.MusicBrainz = _musicBrainz ??= new MusicBrainz(MusicBrainz.NewClient());
        CdPane.Roots = _database?.GetRoots() ?? [];
        ShowCdPane(true);
        ShowLeft();
        CdPane.Show(cd);
    }

    /// <summary>No album is open: a CD or a recording is, in its place.</summary>
    private void CloseAlbums()
    {
        LeaveAlbums();
        CloseList();
        AlbumList.SelectedItem = null;
        WholeList.SelectedItem = null;
        SongGrid.ItemsSource = _songs = null;
        ShowSelection();
    }

    /// <summary>An album is opened instead.</summary>
    private void CloseCd()
    {
        if (_cd is null)
            return;
        _cd = null;
        CdList.SelectedItem = null;
        ShowCdPane(false);
    }

    /// <summary>The CD was taken out: its last ripped album opens, or what was open before it.</summary>
    private void LeaveCd()
    {
        string? ripped = _rippedFolder;
        CloseCd();
        if (ripped is not null && _albums.FirstOrDefault(a => a.FullFolder == ripped) is { } album)
            OpenOrSelect(album);
        else
            ShowPlace();
    }

    private void OpenOrSelect(Album album)
    {
        if (Shown.Contains(album))
            AlbumList.SelectedItem = album;
        else
            Open(album);
    }

    private void ShowCdPane(bool show)
    {
        CdPane.IsVisible = show;
        ShowAlbumPane();
    }

    private void ShowAlbumPane()
    {
        TagPane.IsVisible = TagSplit.IsVisible = SongPane.IsVisible = SongGrid.IsVisible = !CdPane.IsVisible && !RecordPane.IsVisible;
        SearchBar.IsVisible = SongGrid.IsVisible && _listing && !_files;
        ShowFolderBars();
    }

    // ───────────── Songs from outside the music (#515) ─────────────

    /// <summary>
    /// The selected songs of a folder into the DJ's music (#515): the folder, the names, moved or
    /// copied, and every new place in a window first. It works while GZJam is open too: these songs
    /// aren't in its library, and it finds the new ones by itself.
    /// </summary>
    internal Task AddToMusicAsync()
    {
        if (_database is not { } library || !_files || _folder is not { } from || _folderInMusic || _busy || Outside() is not { Count: > 0 } songs)
            return Task.CompletedTask;
        if (songs.Any(r => r.IsChanged))
        {
            StatusText.Text = "Save or revert the changes first: the songs are added as their files are.";
            return Task.CompletedTask;
        }
        var found = _listed.GroupBy(r => r.Folder, StringComparer.Ordinal).Select(g => Album.InFolder(g.Key, g.Select(r => r.Track).ToList())).ToList();
        var albums = found.Where(a => !a.IsMixed).Select(a => a.FullFolder).ToHashSet(StringComparer.Ordinal);
        // The folder opened is itself an album: its name goes along with its songs.
        string? album = found.Any(a => !a.IsMixed && a.Songs.Count > 1 && Folders.Same(a.FullFolder, from))
            ? Path.GetFileName(Path.TrimEndingDirectorySeparator(from)) : null;
        Collections.Tell(songs, WholeAlbums());
        return Working = Run(async () =>
        {
            bool copies = await Task.Run(() => Folders.ComesAndGoes(from));
            if (await ShowAdd(new AddWindow(songs, from, album, copies, library.GetRoots(), AddSettingsFile)) is not { } choice)
                return;
            var adds = choice.Steps.Where(s => s.Adds).ToList();
            if (choice.Move && await KnownToGZJamAsync(adds.Select(s => s.Song.Path).ToList()) is { } known)
            {
                StatusText.Text = known;
                return;
            }
            var job = await Writing(choice.Move ? "Moving" : "Copying", adds.Count, (progress, stop) => InBackground(() =>
                AddToMusic.Run(library, adds, from, albums, choice.Move, _isGZJamOpen, progress, stop)), noun: "song", onLibrary: false, backUp: true);
            if (job.Done.Count > 0)
            {
                _last = job;
                if (job.Moves)
                    ListeningFollows(job.Done);
                await ReloadAsync(moved: job.Moves ? job.Done : []);
            }
            StatusText.Text = (job.Done.Count == 0 ? "No songs were added." : $"{(job.Moves ? "Moved" : "Copied")} {Count(job.Done.Count, "song")} into {choice.Into}: "
                    + (_gzjamOpen ? "GZJam shows them in a moment." : "they're in your library now."))
                + Failed(job.NotAdded) + StoppedText(job.Stopped);
        });
    }

    /// <summary>The selected songs that aren't in the music folders, in the table's order.</summary>
    private List<SongRow> Outside()
    {
        var roots = _musicFolders;
        return Picked().Where(r => !r.InLibrary && !roots.Any(m => FileSources.IsIn(r.Path, m))).ToList();
    }

    /// <summary>
    /// Why these files, outside GZJam's library, can't move while it's open: it keeps hearts, cues
    /// or playlists for some, which have to go along. Null: they can.
    /// </summary>
    private async Task<string?> KnownToGZJamAsync(IReadOnlyList<string> paths)
    {
        if (!_gzjamOpen || _database is not { } library)
            return null;
        int known = (await Task.Run(() => library.KeptFor(paths))).Count;
        return known == 0 ? null : $"Close GZJam first: {(known == 1 ? "one of these songs is" : $"{known:N0} of these songs are")} in its playlists or History, or marked there, and {(known == 1 ? "that goes" : "those go")} along when the file moves.";
    }

    // ───────────── Recording ─────────────

    /// <summary>Record: opens the recording there is, or the choice of what to record (#523).</summary>
    internal Task OpenRecordingAsync()
    {
        if (_database is not { } database || !Editor.IsVisible || _busy || _recordOpen)
            return Task.CompletedTask;
        CloseCd();
        LeaveFiles();
        _recordOpen = true;
        RestListening();
        CloseAlbums();
        RecordPane.Songs.MusicBrainz = _musicBrainz ??= new MusicBrainz(MusicBrainz.NewClient());
        RecordPane.Songs.Roots = database.GetRoots();
        RecordPane.IsVisible = true;
        ShowAlbumPane();
        ShowLeft();
        RecordPane.SetGZJamOpen(_gzjamOpen);
        ShowRecording();
        return RecordPane.ShowAsync();
    }

    /// <summary>An album is opened instead: a recording goes on without its screen.</summary>
    private void CloseRecording()
    {
        if (!_recordOpen)
            return;
        _recordOpen = false;
        RecordPane.IsVisible = false;
        ShowAlbumPane();
        RecordPane.Leave();
        ShowRecording();
    }

    /// <summary>The recording's line above the albums: while it's open, being made, or not saved, also one left from last time.</summary>
    private void ShowRecording()
    {
        TimeSpan? left = _recordOpen || RecordPane.HasSomething ? null : _leftRecording ??= RecordedSound.Left(RecordPane.RecordingFile) ?? TimeSpan.Zero;
        _recording.Name = RecordPane.ListName;
        _recording.Summary = left is { } length && length > TimeSpan.Zero ? $"{Math.Max(1, (int)Math.Round(length.TotalMinutes))} min, not saved"
            : RecordPane.ListSummary;
        RecordList.IsVisible = _recordOpen || RecordPane.HasSomething || left > TimeSpan.Zero;
        RecordList.SelectedItem = _recordOpen ? _recording : null;
        if (_recordOpen)
            _leftRecording = TimeSpan.Zero;   // it's opened now
    }

    private TimeSpan? _leftRecording;   // the length of the recording left from last time, once looked for

    private string? _rippedFolder;   // where the CD open was last ripped to

    /// <summary>
    /// Rips a CD's songs (#41) into the music, on a thread below normal priority, then has GZJam's
    /// library read them. As every job here, only while GZJam is closed: one that opens meanwhile
    /// stops it, and finds the songs done by itself.
    /// </summary>
    internal Task RipAsync(RipOrder order)
    {
        if (_database is not { } database || _busy)
            return Task.CompletedTask;
        int songs = order.Steps.Count(s => s.Rips);
        bool recorded = order.Album.IsRecording;
        var pane = recorded ? RecordPane.Songs : CdPane;
        return Working = Run(async () =>
        {
            if (_gzjamOpen || songs == 0)
                return;
            _ripping = true;
            _savesRecording = recorded;
            _rippedFolder = null;
            SetRipping(true);
            var progress = new Progress<RipProgress>(pane.ShowProgress);
            CdRip rip;
            try
            {
                rip = await Writing(recorded ? "Saving" : "Ripping", songs, (done, stop) => InBackground(() =>
                {
                    var ripped = CdRip.Run(order.Album.Drive, order.Album.Contents, order.Steps, order.Format, order.Files, progress, done, stop);
                    if (ripped.Done.Count > 0 && !_isGZJamOpen())
                        new LibraryScanner(database).AddFiles(ripped.Done);
                    if (order.Eject && ripped is { Stopped: false, GaveUp: null, Failed.Count: 0 })
                        order.Album.Drive.Eject();
                    return ripped;
                }), noun: "song", always: true);
            }
            finally
            {
                _ripping = false;
                SetRipping(false);
            }
            if (rip.Done.Count > 0)
            {
                _rippedFolder = Path.GetDirectoryName(rip.Done[0]);
                await ReloadAsync();
            }
            if (recorded)
                RecordPane.ShowResult(rip);
            else
                pane.ShowResult(rip);
            StatusText.Text = Said(rip, order.Folder, recorded);
        });

        void SetRipping(bool ripping)
        {
            if (recorded)
                RecordPane.SetSaving(ripping);
            else
                pane.SetRipping(ripping);
        }
    }

    private bool _savesRecording;   // what's being ripped is a recording's songs

    private string Said(CdRip rip, string folder, bool recorded)
    {
        string said = rip.Done.Count == 0 ? $"Nothing was {(recorded ? "saved" : "ripped")}." : $"{(recorded ? "Saved" : "Ripped")} {Count(rip.Done.Count, "song")} into {_rippedFolder ?? folder}.";
        if (rip.Failed.Count > 0)
            said += $" {rip.Failed.Count} couldn't be: " + string.Join("; ", rip.Failed.Take(3).Select(f => $"track {f.Track} ({f.Why})")) + (rip.Failed.Count > 3 ? $"; and {rip.Failed.Count - 3} more" : "") + ".";
        else if (rip.GaveUp is { } why)
            said += $" {char.ToUpperInvariant(why[0])}{why[1..]}.";
        if (rip.Troubled.Count > 0)
            said += $" Have a listen to {(rip.Troubled.Count == 1 ? "track" : "tracks")} {string.Join(", ", rip.Troubled.Select(t => t.Track))}: the drive had trouble reading {(rip.Troubled.Count == 1 ? "it" : "them")}.";
        return said + (!rip.Stopped ? "" : _stoppedForGZJam ? $" Stopped when GZJam opened: {(recorded ? "save" : "rip")} again once GZJam is closed, and it goes on from there."
            : $" Stopped before the rest: {(recorded ? "save" : "rip")} again to go on from there.");
    }

    /// <summary>Runs work that takes minutes on a thread of its own, giving way to everything else on the computer.</summary>
    private static T InBackground<T>(Func<T> work)
    {
        T result = default!;
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? failed = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = work();
            }
            catch (Exception e)
            {
                failed = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e);
            }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "GZCrate job" };
        thread.Start();
        thread.Join();
        failed?.Throw();
        return result;
    }

    // ───────────── The selection and its tags ─────────────

    private void ShowSelection()
    {
        _selected = SongGrid.SelectedItems.OfType<SongRow>().ToList();
        ShowFields();
        TagsHeader.Text = _selected.Count switch
        {
            0 => "TAGS",
            1 => "TAGS OF 1 SONG",
            var n => $"TAGS OF {n:N0} SONGS",
        } + (_files && _selected.Count(r => r.InLibrary) is > 0 and var known ? $" · {known:N0} IN LIBRARY" : "");
        ShowCover();
        Refresh();
    }

    /// <summary>The covers of songs GZJam doesn't have, which its library isn't told of.</summary>
    private AlbumArtCache OtherArt => _otherArt ??= new AlbumArtCache((_own ??= new OwnLibrary()).Database, _own.ArtFolder);

    /// <summary>
    /// A row changed: counted as changed (or not) and checked for a value Save can't write, then
    /// the window shown again once, after a tool has changed all the rows it's changing.
    /// </summary>
    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not SongRow row || e.PropertyName is not (nameof(SongRow.IsChanged) or null))
            return;
        if (row.IsChanged)
            _changed.Add(row);
        else
        {
            _changed.Remove(row);
            row.Waits = false;
        }
        if (Problem(row) is { } problem)
            _problems[row] = problem;
        else
            _problems.Remove(row);
        if (_refreshQueued)
            return;
        _refreshQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _refreshQueued = false;
            Refresh();
        });
    }

    /// <summary>A change on the row Save can't write ("The year isn't a number (Song.mp3).").</summary>
    private static string? Problem(SongRow row)
    {
        foreach (var (field, value) in row.Pending)
        {
            if (SongTools.Problem(field, value) is { } problem)
                return $"{problem} ({row.FileName}).";
        }
        return null;
    }

    /// <summary>The selected songs, in the table's order.</summary>
    private List<SongRow> Picked()
    {
        var picked = _selected.ToHashSet();
        return Songs.Where(picked.Contains).ToList();
    }

    // ───────────── Tools ─────────────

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
        if (!IsOpen || _busy || _selected.Count == 0)
            return Task.CompletedTask;
        var songs = Picked();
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
        if (_busy || _album is null && (!_listing || _selected.Count == 0))
            return Task.CompletedTask;
        if (AlbumHere is not { } album)
        {
            StatusText.Text = "Look up takes one album at a time: select songs from one album's folder.";
            return Task.CompletedTask;
        }
        if (album.IsMixed)
        {
            // One record's names, numbers and cover make no sense for songs from many (#516).
            StatusText.Text = "A mixed folder's songs come from many records: look each album up in a folder of its own.";
            return Task.CompletedTask;
        }
        var rows = _selected.Count > 0 ? _selected : Songs.ToList();
        string name = SongTools.Common(rows, SongFields.Album) is { Length: > 0 } a && a != SongTools.Keep ? a : album.Name;
        string? artist = SongTools.Common(rows, SongFields.AlbumArtist) is { Length: > 0 } aa && aa != SongTools.Keep ? aa
            : album.Artist is "Various artists" or "" ? null : album.Artist;
        _musicBrainz ??= new MusicBrainz(MusicBrainz.NewClient());
        return Working = Run(async () =>
        {
            byte[]? albumCover = await Task.Run(() => AlbumArtFinder.Find(album.FirstSong)?.Data);
            var window = new LookupWindow(_musicBrainz, name, artist, albumCover);
            if (await ShowLookup(window) is not { } choice)
                return;
            var (matched, ownYears) = SongTools.TakeRelease(rows, choice.Release, choice.Tracks, choice.FirstReleaseDate, choice.SongYears);
            string sameCover = "";
            if (choice.Cover is { } picture)
            {
                if (await GiveCoverAsync(rows, new NewCover(picture, "From MusicBrainz")) == 0)
                    sameCover = " It has the release's cover already.";
            }
            Done($"Took \"{choice.Release.Title}\" from MusicBrainz: {matched} of {Count(rows.Count, "song")} matched by title"
                + (matched < rows.Count ? " (the others keep their numbers)" : "")
                + (ownYears > 0 ? $", {Count(ownYears, "song")} with {(ownYears == 1 ? "its" : "their")} own year" : "") + "." + sameCover + " Check it, then Save.");
        });
    }

    /// <summary>
    /// Renames the selected songs' files from their tags (#332): the pattern and every new name
    /// in a window first, then the files, with GZJam's library following them.
    /// </summary>
    internal Task RenameAsync()
    {
        if (_store is not { } store || !IsOpen || _busy || _selected.Count == 0)
            return Task.CompletedTask;
        if (_selected.Any(r => r.IsChanged))
        {
            StatusText.Text = "Save or revert the changes first: the names come from the tags in the files.";
            return Task.CompletedTask;
        }
        if (Held(_selected))
        {
            StatusText.Text = WhyHeld("rename files");
            return Task.CompletedTask;
        }
        var songs = Picked();
        return Working = Run(async () =>
        {
            var roots = RootsFor(songs);
            Collections.Tell(songs, WholeAlbums());
            var downloads = await Task.Run(() => ServerDownloads(store.Library));
            if (await ShowRename(new RenameWindow(songs, roots, RenameSettingsFile, downloads)) is not { } plan)
                return;
            if (await WhyNotNowAsync(songs, "rename files") is { } why)
            {
                StatusText.Text = why;
                return;
            }
            if (await KnownToGZJamAsync(plan.Where(s => s.Moves).Select(s => s.Song.Path).ToList()) is { } known)
            {
                StatusText.Text = known;
                return;
            }
            var rename = await Writing("Renaming", plan.Count(s => s.Moves), (progress, stop) => FileRename.Run(store, plan, roots, progress, stop), onLibrary: InLibrary(songs));
            _last = rename;
            await AfterFilesMovedAsync(rename.Done);
            StatusText.Text = Said(rename.Done.Count, "Renamed", rename.NotRenamed)
                + WentAlong(rename) + StoppedText(rename.Stopped);
        });
    }

    private static bool InLibrary(IReadOnlyList<SongRow> songs) => songs.Any(s => s.InLibrary);

    /// <summary>
    /// The music folders these songs are renamed in; for songs outside them, the folder listed, which
    /// is where a pattern's folders are made then.
    /// </summary>
    private IReadOnlyList<LibraryRoot> RootsFor(IReadOnlyList<SongRow> songs)
    {
        var roots = _database?.GetRoots() ?? [];
        if (!_files || _folder is not { } folder || songs.All(s => roots.Any(r => FileSources.IsIn(s.Path, r.Path))))
            return roots;
        var here = new LibraryRoot(-1, folder);
        return songs.Any(s => roots.Any(r => FileSources.IsIn(s.Path, r.Path))) ? [.. roots, here] : [here];
    }

    /// <summary>
    /// Asked again as a job starts: GZJam may have opened while its window was, or found one of these
    /// songs for its library since they were listed. Null: go on.
    /// </summary>
    private async Task<string?> WhyNotNowAsync(IReadOnlyList<SongRow> songs, string what)
    {
        _gzjamOpen = _isGZJamOpen();
        if (_gzjamOpen && _database is { } library)
        {
            var known = await Task.Run(() => library.FindTracks(songs.Where(s => !s.InLibrary).Select(s => s.Path).ToList()));
            foreach (var song in songs.Where(s => known.ContainsKey(s.Path)))
                song.InLibrary = true;
        }
        return Held(songs) ? WhyHeld(what) : null;
    }

    /// <summary>A server's songs GZJam downloaded: it takes those away and brings them back by itself.</summary>
    private static HashSet<string> ServerDownloads(LibraryDatabase library) =>
        library.GetServers().SelectMany(s => library.GetServerDownloads(s.Id)).Select(d => d.Path).ToHashSet(StringComparer.Ordinal);

    /// <summary>" 12 covers and lyrics went along. Removed 3 empty folders.", or nothing.</summary>
    private static string WentAlong(FileRename? rename)
    {
        if (rename is null)
            return "";
        var along = rename.Along;
        int covers = along.Files.Count(f => GoingAlong.IsPicture(f.To)) + rename.CoversCopied, others = along.Files.Count + rename.CoversCopied - covers;
        string text = string.Join(" and ", new[] { covers > 0 ? Count(covers, "cover") : "", others > 0 ? Count(others, "lyrics or cue file") : "" }.Where(t => t.Length > 0));
        if (text.Length > 0)
            text = $" {text} went along.";
        if (along.RemovedFolders.Count > 0)
            text += $" Removed {Count(along.RemovedFolders.Count, "empty folder")}.";
        if (along.CoversLeft.Count > 0)
            text += $" {Count(along.CoversLeft.Count, "cover")} stayed: the new folder has other albums' songs too.";
        if (along.Failed.Count > 0)
            text += $" {Path.GetFileName(along.Failed[0])} couldn't go along.";
        return text;
    }

    /// <summary>
    /// Makes the selected songs' MP3 tags one kind (#76): the choices and every file's change in a
    /// window first, then the files, with GZJam's library reading them again.
    /// </summary>
    internal Task MakeTagsOneKindAsync()
    {
        if (_store is not { } store || !IsOpen || _busy || _selected.Count == 0)
            return Task.CompletedTask;
        if (WhyNotRewrite("change the tags") is { } why)
        {
            StatusText.Text = why;
            return Task.CompletedTask;
        }
        var songs = Picked();
        return Working = Run(async () =>
        {
            if (await ShowTagKinds(new TagKindsWindow(songs)) is not { } choice)
                return;
            if (await WhyNotNowAsync(songs, "change the tags") is { } held)
            {
                StatusText.Text = held;
                return;
            }
            var change = await Writing("Changing the tags", choice.Steps.Count(s => s.Outcome == TagKindOutcome.Changes),
                (progress, stop) => TagKindChange.Run(store, choice, progress, stop), onLibrary: InLibrary(songs));
            _last = change;
            await ReloadAsync(change.Paths);
            StatusText.Text = Said(change.Changed, "Changed the tags of", change.NotChanged)
                + (change.Changed > 0 ? $" They're ID3v2.{choice.Version} now{(choice.TakeOffOld ? ", with no ID3v1 or APE tags" : "")}." : "")
                + StoppedText(change.Stopped);
        });
    }

    /// <summary>Why a job that rewrites the selected songs' files can't run now; null: it can.</summary>
    private string? WhyNotRewrite(string what) =>
        _selected.Any(r => r.IsChanged) ? "Save or revert the changes first: this rewrites the tags in the files."
        : Held(_selected) ? WhyHeld(what)
        : null;

    /// <summary>
    /// Track numbers for the selected songs (#588): as they're listed or from their file names, as
    /// changes to save, or two digits in the files (#76); every song's change in a window first.
    /// </summary>
    internal Task TrackNumbersAsync()
    {
        if (_store is not { } store || !IsOpen || _busy || _selected.Count == 0)
            return Task.CompletedTask;
        var songs = Picked();
        return Working = Run(async () =>
        {
            if (await ShowTrackNumbers(new TrackNumbersWindow(songs, whyNotWrite: WhyNotRewrite("write into the files"))) is not { } choice)
                return;
            var plan = choice.Plan;
            if (choice.Way != NumberWay.TwoDigits)
            {
                int numbered = TrackNumberJob.Take(songs, plan);
                Done($"{(choice.Way == NumberWay.InOrder ? $"Numbered {Count(plan.Count, "song")} as listed" : $"Took {Count(numbered, "track number")} from the file names")}. Not saved yet.");
                return;
            }
            if (await WhyNotNowAsync(songs, "write into the files") is { } held)
            {
                StatusText.Text = held;
                return;
            }
            var job = await Writing("Writing the track numbers", plan.Count(s => s.Outcome == StepOutcome.Changes),
                (progress, stop) => TrackNumberJob.Run(store, plan, progress, stop), onLibrary: InLibrary(songs));
            _last = job;
            await ReloadAsync(job.Paths);
            StatusText.Text = Said(job.Changed, "Wrote the track numbers of", job.NotChanged) + StoppedText(job.Stopped);
        });
    }

    /// <summary>
    /// GZJam's BPM and hearts into the selected songs' files (#76), for other players and DJ
    /// tools; every file's change in a window first.
    /// </summary>
    internal Task GZJamDataIntoFilesAsync()
    {
        if (_store is not { } store || !IsOpen || _busy || _selected.Count == 0)
            return Task.CompletedTask;
        if (WhyNotRewrite("write into the files") is { } why)
        {
            StatusText.Text = why;
            return Task.CompletedTask;
        }
        var songs = Picked().Where(s => s.InLibrary).ToList();   // GZJam has no BPM or heart for the others
        if (songs.Count == 0)
            return Task.CompletedTask;
        return Working = Run(async () =>
        {
            if (await ShowGZJamData(new GZJamDataWindow(songs)) is not { } plan)
                return;
            if (await WhyNotNowAsync(songs, "write into the files") is { } held)
            {
                StatusText.Text = held;
                return;
            }
            var job = await Writing("Writing BPM and hearts", plan.Count(s => s.Outcome == StepOutcome.Changes),
                (progress, stop) => GZJamDataJob.Run(store, plan, progress, stop), onLibrary: InLibrary(songs));
            _last = job;
            await ReloadAsync(job.Paths);
            StatusText.Text = Said(job.Changed, "Wrote GZJam's BPM and hearts into", job.NotChanged) + StoppedText(job.Stopped);
        });
    }

    /// <summary>
    /// Covers (#76) for the selected songs: the folder's picture into each, a song's cover saved as
    /// the folder's, or big covers made smaller; every file's change in a window first.
    /// </summary>
    internal Task CoversAsync()
    {
        if (_store is not { } store || !IsOpen || _busy || _selected.Count == 0)
            return Task.CompletedTask;
        if (WhyNotRewrite("change the covers") is { } why)
        {
            StatusText.Text = why;
            return Task.CompletedTask;
        }
        var songs = Picked();
        return Working = Run(async () =>
        {
            if (await ShowCovers(new CoversWindow(songs)) is not { } choice)
                return;
            if (await WhyNotNowAsync(songs, "change the covers") is { } held)
            {
                StatusText.Text = held;
                return;
            }
            var job = await Writing(choice.Task == CoverTask.ToFolder ? "Saving folder pictures" : "Changing the covers",
                choice.Steps.Count(s => s.Outcome == CoverOutcome.Changes),
                (progress, stop) => CoverJob.Run(store, choice.Task, choice.Longest, choice.Steps, progress, stop), onLibrary: InLibrary(songs));
            _last = job;
            await ReloadAsync(job.Paths);
            StatusText.Text = choice.Task switch
            {
                CoverTask.ToFolder => Said(job.Changed, "Saved", job.NotChanged, "folder picture"),
                CoverTask.IntoSongs => Said(job.Changed, "Put the folder's picture into", job.NotChanged),
                _ => Said(job.Changed, "Made the covers smaller in", job.NotChanged),
            } + StoppedText(job.Stopped);
            ShowCover();
        });
    }

    /// <summary>
    /// Cleaned copies of the selected songs, from worn records (#275): heard before and after in a
    /// window first, then saved beside the songs and read into GZJam's library. The songs
    /// themselves never change.
    /// </summary>
    internal Task CleanUpAsync()
    {
        if (_store is not { } store || !IsOpen || _busy || _selected.Count == 0)
            return Task.CompletedTask;
        if (_gzjamOpen || LibraryCame)
        {
            StatusText.Text = LibraryCame ? WhyHeld("") : "Close GZJam to clean up recordings: GZCrate leaves the computer and its sound to GZJam while it's open.";
            return Task.CompletedTask;
        }
        var songs = Picked();
        return Working = Run(async () =>
        {
            RestListening();
            if (await ShowClean(new CleanWindow(songs, NewPlayer(), _isGZJamOpen)) is not { Count: > 0 } orders)
                return;
            var job = await SaveCopiesAsync("Cleaning", store, orders);
            StatusText.Text = (job.Made.Count == 0 ? "No copies were saved."
                    : job.Made.Count == 1 ? $"Saved “{Path.GetFileName(job.Made[0])}” beside the song."
                    : $"Saved {job.Made.Count:N0} cleaned copies beside their songs.")
                + Failed(job.Failed) + StoppedText(job.Stopped);
        });
    }

    /// <summary>
    /// The song selected without the applause or silence at its ends: shown in a window first, then
    /// saved as a copy beside it (#526), or, for an MP3, over the song itself with nothing encoded again
    /// (#590). Its cues move to match.
    /// </summary>
    internal Task TrimAsync()
    {
        if (_store is not { } store || !IsOpen || _busy || _selected.Count == 0)
            return Task.CompletedTask;
        if (_selected.Count > 1)
        {
            StatusText.Text = "Select one song to trim: each has its own start and end.";
            return Task.CompletedTask;
        }
        if (_gzjamOpen || LibraryCame)
        {
            StatusText.Text = LibraryCame ? WhyHeld("") : "Close GZJam to trim a song: GZCrate leaves the computer and its sound to GZJam while it's open.";
            return Task.CompletedTask;
        }
        var song = Picked()[0];
        return Working = Run(async () =>
        {
            RestListening();
            var (cues, set, marks) = await Task.Run(() => (store.Library.GetCues(song.Path), store.Library.GetTrim(song.Path), store.Library.GetSongMarks(song.Path)));
            string? WhyNotOver() => song.IsChanged ? "Save or revert this song's changes to crop the MP3 itself" : CropJob.WhyNot(song.Path, Bin);
            if (await ShowTrim(new TrimWindow(song, cues, set, marks, NewPlayer(), _isGZJamOpen, WhyNotOver)) is not { } order)
                return;
            if (order.OverSong)
            {
                await CropAsync(store, order);
                return;
            }
            var job = await SaveCopiesAsync("Trimming", store, [order]);
            StatusText.Text = (job.Made.Count == 0 ? "No copy was saved." : $"Saved “{Path.GetFileName(job.Made[0])}” beside the song."
                    + (!job.IsAdded && (cues.Count > 0 || !marks.IsEmpty) ? " GZJam opened first, so the song's cues and marks stayed with it." : ""))
                + Failed(job.Failed) + StoppedText(job.Stopped);
        });
    }

    private async Task CropAsync(SongStore store, TrimOrder order)
    {
        CropJob job;
        _cleaning = true;
        try
        {
            job = await Writing("Cropping", 1, (_, stop) => InBackground(() => CropJob.Run(store, order, Bin, stop, () => !_isGZJamOpen())), noun: "song", always: true);
        }
        finally
        {
            _cleaning = false;
        }
        string name = Path.GetFileName(order.Path);
        if (!job.Done)
        {
            StatusText.Text = $"“{name}” wasn't cropped, and is as it was: {job.Why}.";
            return;
        }
        _last = job;
        ListenAfresh(order.Path);
        await ReloadAsync(new HashSet<string>(StringComparer.Ordinal) { order.Path });
        StatusText.Text = $"Cropped “{name}”: it's {TrimWindow.Time(job.Length)} now. The MP3 as it was is in the {RecycleBin.Name}, and Undo brings it back.";
    }

    /// <summary>Saves cleaned or trimmed copies of songs, for Undo to take away.</summary>
    private async Task<CopyJob> SaveCopiesAsync(string doing, SongStore store, IReadOnlyList<CopyOrder> orders)
    {
        CopyJob job;
        _cleaning = true;
        try
        {
            job = await Writing(doing, orders.Count, (progress, stop) => InBackground(() =>
                CopyJob.Run(store, orders, progress, stop, () => !_isGZJamOpen())), noun: "song", always: true);
        }
        finally
        {
            _cleaning = false;
        }
        if (job.Made.Count > 0)
        {
            _last = job;
            await ReloadAsync();
        }
        return job;
    }

    // ───────────── The whole library (#490) ─────────────

    /// <summary>Why a job on GZJam's whole library can't run now; null: it can.</summary>
    private string? WhyNotLibrary(string what) =>
        _isGZJamOpen() ? $"Close GZJam to {what}: this changes its library."
        : HasChanges ? "Save or revert the changes first: this reads your music again."
        : null;

    /// <summary>The music folders as they are now, read into GZJam's library as it does itself. False: stopped.</summary>
    private async Task<bool> ScanMusicAsync(LibraryDatabase library)
    {
        var roots = library.GetRoots();
        bool whole = await Writing("Looking through", roots.Count, (progress, stop) => InBackground(() =>
        {
            var scanner = new LibraryScanner(library);
            for (int i = 0; i < roots.Count; i++)
            {
                try
                {
                    scanner.Scan(roots[i], cancellationToken: stop);
                }
                catch (OperationCanceledException)
                {
                    return false;
                }
                progress.Report(i + 1);
            }
            return true;
        }), noun: "music folder", always: true);
        await ReloadAsync();
        return whole;
    }

    /// <summary>
    /// Songs GZJam keeps something for whose files are gone (#490): the music folders are looked
    /// through first, then each is shown with the file it seems to be now. What GZJam keeps for the
    /// ones ticked goes to that file. No file changes.
    /// </summary>
    internal Task FindMissingAsync()
    {
        if (_database is not { } library || !Editor.IsVisible || _busy)
            return Task.CompletedTask;
        if (WhyNotLibrary("find missing files") is { } why)
        {
            StatusText.Text = why;
            return Task.CompletedTask;
        }
        return Working = Run(async () =>
        {
            if (!await ScanMusicAsync(library))
            {
                StatusText.Text = "Stopped.";
                return;
            }
            StatusText.Text = "Looking for missing files…";
            var (missing, away) = await Task.Run(() =>
            {
                var lost = MissingFiles.Lost(library);
                MissingFiles.Match(lost.Missing, library.Search(null));
                return lost;
            });
            string waiting = away == 0 ? "" : $" {Count(away, "song")} in a music folder that isn't connected {(away == 1 ? "wasn't" : "weren't")} looked for.";
            if (missing.Count == 0)
            {
                StatusText.Text = "No files are missing." + waiting;
                return;
            }
            StatusText.Text = "";
            if (await ShowMissing(new MissingWindow(missing, away)) is not { Count: > 0 } songs)
                return;
            if (WhyNotLibrary("find missing files") is { } opened)
            {
                StatusText.Text = opened;
                return;
            }
            var job = await Writing("Pointing", songs.Count, (_, _) => PointJob.Run(library, songs), canStop: false, noun: "song");
            _last = job;
            await ReloadAsync(songs.Select(s => s.To).ToHashSet(StringComparer.Ordinal));
            StatusText.Text = $"Pointed {Count(job.Count, "song")} to {(job.Count == 1 ? "its file" : "their files")}.";
        });
    }

    /// <summary>
    /// The same recordings saved more than once (#490): the music folders are looked through, the
    /// likely copies compared by their sound, and each song shown with the best copy ticked. The
    /// others move to a folder outside the music, what GZJam keeps for them going to the one kept.
    /// </summary>
    internal Task FindDuplicatesAsync()
    {
        if (_database is not { } library || !Editor.IsVisible || _busy)
            return Task.CompletedTask;
        if (WhyNotLibrary("find duplicates") is { } why)
        {
            StatusText.Text = why;
            return Task.CompletedTask;
        }
        return Working = Run(async () =>
        {
            if (!await ScanMusicAsync(library))
            {
                StatusText.Text = "Stopped.";
                return;
            }
            var candidates = await Task.Run(() =>
            {
                // Not a server's downloads: GZJam takes those away and brings them back by itself.
                var downloads = ServerDownloads(library);
                return Duplicates.Candidates(library.Search(null).Where(t => !downloads.Contains(t.Path)).ToList());
            });
            if (candidates.Count == 0)
            {
                StatusText.Text = "No duplicates.";
                return;
            }
            (IReadOnlyList<SongCopies> Found, int NotRead)? compared = await Writing("Listening to", candidates.Sum(c => c.Count), (progress, stop) => InBackground(() =>
            {
                try
                {
                    return Duplicates.Compare(candidates, progress, stop);
                }
                catch (OperationCanceledException)
                {
                    return ((IReadOnlyList<SongCopies>, int)?)null;
                }
            }), noun: "song", always: true);
            if (compared is not var (found, notRead))
            {
                StatusText.Text = _stoppedForGZJam ? "Stopped: GZJam opened." : "Stopped.";
                return;
            }
            string unread = notRead == 0 ? "" : $" {Count(notRead, "song")} couldn't be read.";
            if (found.Count == 0)
            {
                StatusText.Text = "No duplicates." + unread;
                return;
            }
            StatusText.Text = unread.Trim();
            var roots = library.GetRoots();
            RestListening();
            if (await ShowDuplicates(new DuplicatesWindow(found, roots, _soundPlayer!, _isGZJamOpen)) is not { } choice)
                return;
            if (WhyNotLibrary("put copies aside") is { } opened)
            {
                StatusText.Text = opened;
                return;
            }
            var job = await Writing("Putting aside", choice.Songs.Count, (progress, stop) => DuplicateJob.Run(library, choice.Songs, choice.Folder, progress, stop), noun: "file", always: true);
            if (job.Done.Count > 0)
                _last = job;
            ForgetRows();
            await ReloadAsync();
            StatusText.Text = (job.Done.Count == 0 ? "Nothing was put aside." : $"Put {Count(job.Done.Count, "copy", "copies")} aside in {choice.Folder}.") + Failed(job.NotMoved) + StoppedText(job.Stopped);
        });
    }

    // ───────────── Recipes ─────────────

    /// <summary>Tags › Recipes and the toolbar's Recipes: each recipe, then the window to make them.</summary>
    private void ShowRecipeMenus()
    {
        _recipeItems.Clear();
        foreach (var items in new[] { RecipesMenu.Items, ((MenuFlyout)RecipesButton.Flyout!).Items })
        {
            items.Clear();
            foreach (var recipe in _recipes)
            {
                var item = new MenuItem { Header = recipe.Name.Replace("_", "__", StringComparison.Ordinal) };
                item.Click += async (_, _) => await RunRecipeAsync(recipe);
                items.Add(item);
                _recipeItems.Add(item);
            }
            if (_recipes.Count > 0)
                items.Add(new Separator());
            var make = new MenuItem { Header = "_Make and change recipes…" };
            make.Click += async (_, _) => await MakeRecipesAsync();
            items.Add(make);
        }
        Refresh();
    }

    /// <summary>The recipe window: steps chosen in their tools' windows, on the songs selected.</summary>
    internal Task MakeRecipesAsync()
    {
        if (_busy)
            return Task.CompletedTask;
        var songs = IsOpen ? Picked() : [];
        return Working = Run(async () =>
        {
            var roots = _database?.GetRoots() ?? [];
            var window = new RecipesWindow(_recipes, _recipesFile, songs, roots, RenameSettingsFile);
            await ShowRecipes(window);
            ShowRecipeMenus();
            if (window.SaveProblem is { } why)
                StatusText.Text = why;
        });
    }

    /// <summary>
    /// Runs a recipe on the selected songs (#76): every step's change shown first, then all of it
    /// done in one go, undone in one go.
    /// </summary>
    internal Task RunRecipeAsync(Recipe recipe)
    {
        if (_store is not { } store || !IsOpen || _busy || _selected.Count == 0)
            return Task.CompletedTask;
        if (recipe.Steps.Count == 0)
        {
            StatusText.Text = $"“{recipe.Name}” has no steps yet: add them in Tags › Recipes › Make and change recipes.";
            return Task.CompletedTask;
        }
        if (WhyNotRewrite("run a recipe") is { } why)
        {
            StatusText.Text = why;
            return Task.CompletedTask;
        }
        var songs = Picked();
        return Working = Run(async () =>
        {
            var roots = RootsFor(songs);
            Collections.Tell(songs, WholeAlbums());
            if (await ShowRecipeRun(new RecipeRunWindow(recipe, songs, roots) { LibraryOnly = ToLibraryOnly && InLibrary(songs) }) is not { } plan)
                return;
            if (await WhyNotNowAsync(songs, "run a recipe") is { } held)
            {
                StatusText.Text = held;
                return;
            }
            if (recipe.Steps.Any(s => s.Kind == StepKind.Rename) && await KnownToGZJamAsync(songs.Select(s => s.Path).ToList()) is { } known)
            {
                StatusText.Text = known;
                return;
            }
            var job = await Writing($"Running “{recipe.Name}”", plan.Work, (progress, stop) => RecipeJob.Run(store, plan, roots, progress, stop), onLibrary: InLibrary(songs));
            _last = job;
            if (job.Rename is { Done.Count: > 0 } rename)
                await AfterFilesMovedAsync(rename.Done, job.Paths);
            else
                await ReloadAsync(job.Paths);
            int renamed = job.Rename?.Done.Count ?? 0;
            StatusText.Text = $"Ran “{recipe.Name}”: " + (job.Changed == 0 && renamed == 0 ? "nothing changed."
                    : string.Join(" and ", new[]
                    {
                        job.Changed > 0 ? $"changed {Count(job.Changed, "file")}" : "",
                        renamed > 0 ? $"renamed {Count(renamed, "file")}" : "",
                    }.Where(t => t.Length > 0)) + ".")
                + Failed(job.NotChanged) + WentAlong(job.Rename) + StoppedText(job.Stopped);
        });
    }

    /// <summary>
    /// Files renamed or put back: their songs are read again where they are now, and the album they're
    /// in is opened; a list has the same songs still. Changes not saved on other songs wait as they
    /// were. The rows of other files written (<paramref name="written"/>) take the songs as they are now.
    /// <paramref name="stay"/>: the album open stays open while it has songs.
    /// </summary>
    private async Task AfterFilesMovedAsync(IReadOnlyList<(string From, string To)> moved, IReadOnlySet<string>? written = null, bool stay = false)
    {
        if (moved.Count == 0)
            return;
        ListeningFollows(moved);
        bool album = _album is not null;
        if (written is null)
        {
            await RowsFollowAsync(moved);
            await ReloadAsync(new HashSet<string>(), []);   // the rows say where the songs are now
        }
        else
        {
            foreach (var (from, to) in moved)
            {
                ForgetRow(from);
                ForgetRow(to);
            }
            await ReloadAsync(written, moved);
        }
        if (album && !(stay && _album is not null) && AlbumIn(Path.GetDirectoryName(moved[0].To)!) is { } now)
        {
            _album = null;
            AlbumList.SelectedItem = null;
            OpenOrSelect(now);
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
        _showingFields = true;
        foreach (var field in _fields)
            field.Show(_selected, _edited);
        _showingFields = false;
    }

    // ───────────── Save, Undo, Revert ─────────────

    /// <summary>The songs with changes not saved, folder by folder.</summary>
    private List<SongRow> Changed => _changed.OrderBy(r => r.Folder, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.FileName, StringComparer.OrdinalIgnoreCase).ToList();

    private string? WhyNotSave()
    {
        if (!HasChanges)
            return "Nothing to save.";
        if (ToLibraryOnly && !_changed.Any(r => r.InLibrary && r.Pending.Count > 0))
            return _changed.Any(r => r.Pending.Count > 0) ? "GZJam's library doesn't have these songs, so their tags go into the files: choose Into the files to save them."
                : "A cover goes into the files: choose Into the files to save it.";
        if (_changed.All(Held))
            return WhyHeld("save");
        return _problems.Where(p => Saves(p.Key)).Select(p => p.Value).FirstOrDefault();
    }

    /// <summary>Save keeps the tags in GZJam's library and leaves the files alone (#548). In Files it writes the files, always.</summary>
    internal bool ToLibraryOnly => _libraryOnly && !_files;

    /// <summary>Save would do the song's changes now: GZJam doesn't hold it, and it's one the library can keep them for.</summary>
    private bool Saves(SongRow song) => !Held(song) && (!ToLibraryOnly || song.InLibrary && song.Pending.Count > 0);

    /// <summary>What Save does, said before it's pressed.</summary>
    private string SaveDoes => _files ? "Save writes the files. For the songs marked ♪, GZJam's library follows."
        : _libraryOnly ? "Save keeps the tags in GZJam's library only. The files stay as they are."
        : "Save writes the files, and GZJam's library follows.";

    /// <summary>Where the choice of <i>Into the files</i> or <i>Library only</i> is kept (tests use their own); set, it's read.</summary>
    internal string SaveSettingsFile
    {
        get => _saveSettingsFile;
        set
        {
            _saveSettingsFile = value;
            _libraryOnly = KeptSettings.Load<SaveSettings>(value).LibraryOnly;
            ShowSaveKeys();
            if (Editor.IsVisible)
                StatusText.Text = SaveDoes;
        }
    }

    /// <summary>One of the keys above Save.</summary>
    internal void SaveInto(bool libraryOnly)
    {
        if (!_busy && libraryOnly != _libraryOnly)
        {
            _libraryOnly = libraryOnly;
            if (_saveSettingsFile.Length > 0)
                KeptSettings.Save(new SaveSettings { LibraryOnly = libraryOnly }, _saveSettingsFile);
            StatusText.Text = SaveDoes;
        }
        ShowSaveKeys();
        Refresh();
    }

    private void ShowSaveKeys()
    {
        SaveKeys.IsVisible = !_files;
        IntoFilesKey.IsChecked = !_libraryOnly;
        LibraryOnlyKey.IsChecked = _libraryOnly;
        ToolTip.SetTip(SaveButton, ToLibraryOnly ? "Keep the changes in GZJam's library (Ctrl+S)" : "Write the changes into the files (Ctrl+S)");
    }

    /// <summary>
    /// Saves the changes, into the files or in GZJam's library only. While GZJam is open, the songs
    /// in its library wait, and the others are saved.
    /// </summary>
    internal Task SaveAsync()
    {
        if (_store is not { } store || _busy || WhyNotSave() is not null)
        {
            if (!_busy && _store is not null)
                StatusText.Text = WhyNotSave();
            return Task.CompletedTask;
        }
        return Working = Run(async () =>
        {
            _ = await WhyNotNowAsync(Changed, "save");
            var songs = Changed.Where(Saves).ToList();
            if (songs.Count == 0)
            {
                StatusText.Text = WhyHeld("save");
                return;
            }
            var changes = songs.Where(r => r.Pending.Count > 0).ToDictionary(r => r.Path, r => (IReadOnlyDictionary<string, string?>)r.Pending.ToDictionary(), StringComparer.Ordinal);
            if (ToLibraryOnly)
            {
                var kept = await Writing("Saving", changes.Count, (progress, stop) => LibraryOnlySave.Write(store, changes, progress, stop), noun: "song");
                _last = kept;
                await ReloadAsync(kept.Paths.ToHashSet(StringComparer.Ordinal));
                ShowCover();
                int others = _changed.Count(r => !r.InLibrary && r.Pending.Count > 0), covers = Covers;
                StatusText.Text = $"Saved {Count(kept.Paths.Count, "song")} in GZJam's library only. The files are as they were."
                    + (covers > 0 ? $" {(covers == 1 ? "The new cover isn't" : "The new covers aren't")} saved: covers go into the files." : "")
                    + (others > 0 ? $" {Count(others, "song")} GZJam doesn't have {(others == 1 ? "waits" : "wait")}: choose Into the files to save {(others == 1 ? "it" : "them")}." : "")
                    + (kept.Stopped ? StoppedText(true).Replace("do it again", "save again", StringComparison.Ordinal) : "");
                return;
            }
            var pictures = songs.Where(r => r.Cover is not null).ToDictionary(r => r.Path, r => r.Cover!.Picture, StringComparer.Ordinal);
            var save = await Writing("Saving", songs.Count, (progress, stop) => TagSave.Write(store, changes, pictures, progress, stop), onLibrary: InLibrary(songs));
            _last = save;
            foreach (var row in songs.Where(r => save.Covered.Contains(r.Path)))
                row.SetCover(null);   // one that couldn't be put in still waits
            await ReloadAsync(save.Paths.ToHashSet(StringComparer.Ordinal));
            ShowCover();
            int waiting = _gzjamOpen ? _changed.Count(Held) : 0;
            StatusText.Text = Said(save.Written, "Saved", save.NotWritten)
                + (save.CoversPut > 0 ? $" New cover in {Count(save.CoversPut, "song")}{InPlaceOf(save.FolderPictures)}." : "")
                + (save.Stopped ? StoppedText(true).Replace("do it again", "save again", StringComparison.Ordinal)
                    : waiting > 0 ? $" {Count(waiting, "song")} in GZJam's library {(waiting == 1 ? "waits" : "wait")}: close GZJam, then save again." : "");
        });
    }

    /// <summary>The files a job changed, where they are now.</summary>
    private static IEnumerable<string> FilesOf(object job) => job switch
    {
        TagSave save => save.Paths,
        LibraryOnlySave kept => kept.Paths,
        CoverJob covers => covers.Paths,
        CopyJob copies => copies.Made,
        TagJob data => data.Paths,
        TagKindChange change => change.Paths,
        FileRename rename => rename.Done.Select(d => d.To),
        FolderMove folder => folder.Done.Select(d => d.To),
        DeleteJob deleted => deleted.Songs,
        RecipeJob recipe => recipe.Paths.Concat(recipe.Rename?.Done.Select(d => d.To) ?? []),
        _ => [],
    };

    /// <summary>Why the last job can't be undone now, GZJam being open; null: it can.</summary>
    private async Task<string?> WhyNotUndoAsync(object job)
    {
        if (LibraryCame)
            return WhyHeld("undo");
        if (!_gzjamOpen || _database is not { } library)
            return null;
        // A folder's picture is its songs' too, so a cover waits for GZJam to close whoever's it is.
        bool held = job is AddToMusic or DuplicateJob or PointJob or CoverJob or TagSave { FolderPictures.Count: > 0 }
            || job is DeleteJob { FromLibrary: true } || CrossesMusic(job) || await Task.Run(() => library.FindTracks(FilesOf(job).ToList()).Count > 0);
        return held ? WhyHeld("undo")
            : job is FileRename or RecipeJob or FolderMove
                ? await KnownToGZJamAsync((job is FolderMove folder ? folder.Done : ((job as FileRename) ?? ((RecipeJob)job).Rename)?.Done)?.Select(d => d.To).ToList() ?? [])
            : null;
    }

    /// <summary>Putting it back changes the music folders: songs would leave GZJam's library or join it, or a folder there move.</summary>
    private bool CrossesMusic(object job)
    {
        var roots = Roots;
        return job switch
        {
            FileRename rename => rename.Done.Any(d => InMusic(d.From, roots) != InMusic(d.To, roots)),
            FolderMove folder => InMusic(folder.From, roots) || InMusic(folder.To, roots),
            DeleteJob deleted => deleted.Songs.Concat(deleted.Folder is { } folder ? [folder] : []).Any(p => InMusic(p, roots)),
            _ => false,
        };
    }

    internal Task UndoAsync()
    {
        if (_store is not null && !_busy && (_marks.Count > 0 || !Marking.IsCompleted))
            return Working = UndoMarkAsync();
        if (_store is null || _last is not { } last || _busy)
            return Task.CompletedTask;
        return Working = Run(async () =>
        {
            if (await WhyNotUndoAsync(last) is { } why)
            {
                StatusText.Text = why;
                return;
            }
            switch (last)
            {
                case AddToMusic added:
                {
                    int count = added.Done.Count;
                    var failed = await Writing(added.Moves ? "Putting back" : "Taking away", count, (progress, _) => added.Undo(progress), canStop: false);
                    _last = null;
                    if (added.Moves)
                        ListeningFollows([.. added.Done.Select(d => (d.To, d.From))]);
                    await ReloadAsync(moved: [.. added.Done.Select(d => (d.To, d.From))]);
                    StatusText.Text = Said(count - failed.Count(f => added.Done.Any(d => d.To == f.Path)), added.Moves ? "Put back" : "Took away", failed, added.Moves ? "song" : "copy", added.Moves ? null : "copies");
                    break;
                }
                case DeleteJob deleted:
                {
                    await StopListingAsync();
                    var failed = await Writing("Putting back", deleted.Work, (progress, _) => InBackground(() => deleted.Undo(progress)), canStop: false);
                    _last = null;
                    if (_files && failed.Count == 0 && deleted.Folder is { } back)
                        await FollowAsync(back);
                    await ReloadAsync();
                    if (deleted.Folder is { } folder)
                    {
                        StatusText.Text = failed.Count == 0 ? $"Put back the folder {Path.GetFileName(folder)}." : $"The folder {Path.GetFileName(folder)} couldn't be put back: {failed[0].Why}.";
                    }
                    else
                        StatusText.Text = Said(deleted.Songs.Count(File.Exists), "Put back", failed, "song");
                    break;
                }
                case TagSave save:
                {
                    var failed = await Writing("Putting back", save.Work, (progress, _) => save.Undo(progress), canStop: false);
                    _last = null;
                    await ReloadAsync(save.Paths.ToHashSet(StringComparer.Ordinal));
                    ShowCover();
                    StatusText.Text = Said(save.Written - failed.Count, "Put back", failed);
                    break;
                }
                case LibraryOnlySave kept:
                {
                    var failed = await Writing("Putting back", kept.Paths.Count, (progress, _) => kept.Undo(progress), canStop: false, noun: "song");
                    _last = null;
                    await ReloadAsync(kept.Paths.ToHashSet(StringComparer.Ordinal));
                    StatusText.Text = Said(kept.Paths.Count - failed.Count, "Put back", failed, "song");
                    break;
                }
                case CoverJob covers:
                {
                    var failed = await Writing("Putting back", covers.Changed, (progress, _) => covers.Undo(progress), canStop: false);
                    _last = null;
                    await ReloadAsync(covers.Paths);
                    StatusText.Text = covers.Paths.Count > 0
                        ? Said(covers.Changed - failed.Count, "Put back the covers of", failed)
                        : Said(covers.Changed - failed.Count, "Took away", failed, "folder picture");
                    ShowCover();
                    break;
                }
                case CopyJob cleaned:
                {
                    var left = await Writing("Taking away", cleaned.Made.Count, (progress, _) => cleaned.Undo(progress), canStop: false);
                    _last = null;
                    await ReloadAsync();
                    StatusText.Text = Said(cleaned.Made.Count - left.Count, "Took away", left, $"{cleaned.Kind} copy", $"{cleaned.Kind} copies");
                    break;
                }
                case CropJob cropped:
                {
                    string? stays = await Writing("Putting back", 1, (_, _) => InBackground(cropped.Undo), canStop: false, noun: "song");
                    string name = Path.GetFileName(cropped.Path);
                    if (stays is not null)
                    {
                        StatusText.Text = $"“{name}” stayed as it is: {stays}.";
                        break;
                    }
                    _last = null;
                    ListenAfresh(cropped.Path);
                    await ReloadAsync(new HashSet<string>(StringComparer.Ordinal) { cropped.Path });
                    StatusText.Text = $"Put back “{name}” as it was.";
                    break;
                }
                case DuplicateJob aside:
                {
                    var failed = await Writing("Putting back", aside.Done.Count, (progress, _) => aside.Undo(progress), canStop: false);
                    _last = null;
                    ForgetRows();
                    await ReloadAsync();
                    StatusText.Text = Said(aside.Done.Count - failed.Count, "Put back", failed, "copy", "copies");
                    break;
                }
                case PointJob pointed:
                    await Writing("Putting back", pointed.Count, (_, _) => { pointed.Undo(); return true; }, canStop: false, noun: "song");
                    _last = null;
                    await ReloadAsync();
                    StatusText.Text = $"Put back {Count(pointed.Count, "song")} as {(pointed.Count == 1 ? "it was" : "they were")}.";
                    break;
                case TagJob data:
                {
                    var failed = await Writing("Putting back", data.Changed, (progress, _) => data.Undo(progress), canStop: false);
                    _last = null;
                    await ReloadAsync(data.Paths);
                    StatusText.Text = Said(data.Changed - failed.Count, "Put back the tags of", failed);
                    break;
                }
                case TagKindChange change:
                {
                    var failed = await Writing("Putting back", change.Changed, (progress, _) => change.Undo(progress), canStop: false);
                    _last = null;
                    await ReloadAsync(change.Paths);
                    StatusText.Text = Said(change.Changed - failed.Count, "Put back the tags of", failed);
                    break;
                }
                case RecipeJob recipe:
                {
                    var renamed = recipe.Rename?.Done.ToList() ?? [];
                    var failed = await Writing("Putting back", recipe.Work, (progress, _) => recipe.Undo(progress), canStop: false);
                    _last = null;
                    if (renamed.Count > 0)
                        await AfterFilesMovedAsync(renamed.Select(r => (r.To, r.From)).ToList(), recipe.Paths);
                    else
                        await ReloadAsync(recipe.Paths);
                    StatusText.Text = $"Put back what “{recipe.Name}” changed." + Failed(failed);
                    break;
                }
                case FileRename rename:
                {
                    var renamed = rename.Done.ToList();
                    var failed = await Writing("Putting back", renamed.Count, (progress, _) => rename.Undo(progress), canStop: false);
                    _last = null;
                    await AfterFilesMovedAsync(renamed.Select(r => (r.To, r.From)).ToList());
                    StatusText.Text = Said(renamed.Count - failed.Count(f => renamed.Any(r => r.To == f.Path)), "Put back", failed);
                    break;
                }
                case FolderMove folder:
                {
                    var songs = folder.Done;
                    await StopListingAsync();
                    var failed = await Writing("Putting back", folder.Work, (progress, _) => folder.Undo(progress), canStop: false, noun: folder.Work == 1 ? "folder" : "file");
                    string name = Path.GetFileName(folder.From);
                    if (failed.Any(f => f.Path == folder.To))
                    {
                        await ListAgainAsync();
                        StatusText.Text = $"The folder {name} stayed where it is: {failed[0].Why}. Undo can try again.";
                        break;
                    }
                    _last = null;
                    await AfterFolderMovedAsync(folder.To, folder.From, songs.Where(s => !failed.Any(f => f.Path == s.To || f.Path == folder.To)).Select(s => (s.To, s.From)).ToList());
                    StatusText.Text = $"Put back the folder {name}{(failed.Count == 0 ? "" : ", but for some files")}." + Failed(failed);
                    break;
                }
            }
        });
    }

    /// <summary>Revert: asks first, as there's no Undo for it.</summary>
    internal async Task AskRevertAsync()
    {
        if (!HasChanges || _busy)
            return;
        int songs = _changed.Count;
        if (await Ask("Revert", $"Forget the changes to {Count(songs, "song")}? They aren't saved, and can't be brought back.", "Forget them"))
            Revert();
    }

    /// <summary>Forgets every change not saved.</summary>
    internal void Revert()
    {
        foreach (var row in Changed)
            row.Reset();
        Done("Changes not saved were forgotten.");
    }

    /// <summary>Refresh (F5): what's on screen, read again as it is now.</summary>
    private async Task RefreshAsync()
    {
        if (_store is null || _busy)
            return;
        if (HasChanges)
        {
            StatusText.Text = "Save or revert the changes first: reading the songs again would forget them.";
            return;
        }
        ForgetRows();
        await ReloadAsync();
        Playlists = ReadPlaylistsAsync();
    }

    /// <summary>
    /// The songs read again after a job (an album's problems change with a save), with what was open
    /// still open, and the rows of the files written (<paramref name="written"/>) taking the songs as
    /// they are now; null: any may have come or gone. A list in Library stays as it was after a save,
    /// so a song whose tags don't fit the search any more doesn't go from under the DJ; Files shows
    /// what's in the folder.
    /// </summary>
    private async Task ReloadAsync(IReadOnlySet<string>? written = null, IReadOnlyList<(string From, string To)>? moved = null)
    {
        if (_store is not { } store)
            return;
        // A cover may have changed, in the files or beside them.
        _art?.LookAgain(written);
        _otherArt?.LookAgain(written);
        var outside = (written ?? new HashSet<string>()).Where(p => _rows.TryGetValue(p, out var row) && !row.InLibrary).ToList();
        _folderSongs.Forget(outside);
        bool library = _database is not null && (written is null || moved is not null || outside.Count < written.Count);   // else none of it is the library's
        var (albums, read, edited) = await Task.Run(() => (library ? Album.FromSongs(store.Library.Search(null), Collections.IsMarked) : null, store.Find(outside),
            library ? store.Library.GetTagEditFields() : _edited));
        _edited = edited;
        TakeAlbums(albums ?? _albums);
        TakeWritten(written, read);
        ShowAgain(moved);
        SongSearchBox.Forget();
        if (_files)
        {
            if (written is null || moved is not null)
                await _tree.RefreshAsync();   // folders came or went
            await (Listed = ListFolderAsync(moved ?? []));
        }
        else if (_listing && written is null)
            await (Listed = SearchAsync(keep: true));
    }

    /// <summary>The rows of the files written take the songs as they are now.</summary>
    private void TakeWritten(IReadOnlySet<string>? written, IReadOnlyDictionary<string, Track> outside)
    {
        foreach (string path in written ?? new HashSet<string>())
        {
            if (_rows.TryGetValue(path, out var row))
                row.Reset(outside.GetValueOrDefault(path) ?? _store?.Library.FindTrack(path), keepCover: true);
        }
    }

    /// <summary>The albums listed again, with what was open opened again.</summary>
    private void ShowAgain(IReadOnlyList<(string From, string To)>? moved = null)
    {
        string? open = _album?.FullFolder;
        bool whole = _whole is not null;
        _album = null;
        _whole = null;
        ShowAlbums();
        if (_files)
            return;   // the folder is listed again
        if (_listing)
            KeepList(moved);
        else if (whole)
            OpenWhole();
        else if (open is not null && AlbumIn(open) is { } again)
            OpenOrSelect(again);
    }

    // ───────────── State ─────────────

    /// <summary>What the timer does every two seconds; tests call it, as timers don't run in them.</summary>
    internal void Tick() => Refresh();

    private void Refresh()
    {
        bool gzjamWasOpen = _gzjamOpen;
        _gzjamOpen = _isGZJamOpen();
        if (_gzjamOpen && (_onLibrary || _cleaning || _ripping) && _stop is { IsCancellationRequested: false } stop)
        {
            _stoppedForGZJam = true;   // never writing a file GZJam might be playing
            stop.Cancel();
        }
        if (gzjamWasOpen && !_gzjamOpen)
        {
            // The song may have been given others there.
            ReadHeardIn();
            ReadCues();
        }
        ShowWaiting();
        bool waits = _gzjamOpen && !_files && !WaitBar.IsVisible;   // else the line above the songs says it
        GZJamState.Text = _store is null ? "" : waits ? "GZJam is open: close it to save" : _gzjamOpen ? "GZJam is open" : "GZJam is closed";
        GZJamState.Foreground = this.TryFindResource(waits ? "ChangedBrush" : "MutedBrush", ActualThemeVariant, out var brush) ? brush as Avalonia.Media.IBrush : null;
        bool can = !_busy && WhyNotSave() is null;
        SaveButton.IsEnabled = SaveMenu.IsEnabled = can;
        UndoButton.IsEnabled = UndoMenu.IsEnabled = !_busy && (_last is not null || _marks.Count > 0);
        bool open = IsOpen && !_busy;
        LookupButton.IsEnabled = LookupMenu.IsEnabled = !_busy && (_album is not null || _listing && _selected.Count > 0);
        TagFields.IsEnabled = !_busy;
        RenameButton.IsEnabled = RenameMenu.IsEnabled = TagKindsMenu.IsEnabled = CoversMenu.IsEnabled = TrimMenu.IsEnabled = CleanMenu.IsEnabled = GZJamDataMenu.IsEnabled = TrackNumbersMenu.IsEnabled = open && _selected.Count > 0;
        CaseMenu.IsEnabled = ReplaceMenu.IsEnabled = NamesToTagsMenu.IsEnabled = JunkMenu.IsEnabled = CollectionMenu.IsEnabled = open && _selected.Count > 0;
        GZJamDataMenu.IsEnabled &= InLibrary(_selected);   // GZJam knows no BPM or hearts for the others
        LibraryList.IsEnabled = FolderList.IsEnabled = BelowKey.IsEnabled = !_busy;
        LibraryKey.IsEnabled = !_busy && _database is not null;
        FilesKey.IsEnabled = OpenFolderMenu.IsEnabled = !_busy && _store is not null;
        DuplicatesMenu.IsEnabled = MissingMenu.IsEnabled = !_busy && _database is not null;
        int adds = AddBar.IsVisible ? Outside().Count : 0;
        AddMenu.IsVisible = _files;
        AddMenu.IsEnabled = AddButton.IsEnabled = open && adds > 0;
        AddButton.Content = adds > 0 ? $"Add {Count(adds, "song")} to my music…" : "Add to my music…";
        MoveMenu.IsEnabled = DeleteMenu.IsEnabled = MoveSongsButton.IsEnabled = open && _selected.Count > 0;
        NewFolderButton.IsEnabled = !_busy && _files && _folderItem is not null;
        DeleteFolderMenu.IsVisible = _files;
        RenameFolderButton.IsEnabled = DeleteFolderMenu.IsEnabled = MoveFolderButton.IsEnabled = NewFolderButton.IsEnabled && _folderItem?.Kind == FilesItemKind.Folder;
        RevertButton.IsEnabled = RevertMenu.IsEnabled = HasChanges && !_busy;
        CoverButton.IsEnabled = CoverSongs.Count > 0 && !_busy;
        foreach (var item in _recipeItems)
            item.IsEnabled = open && _selected.Count > 0;
        RecipesButton.IsEnabled = RecipesMenu.IsEnabled = !_busy;
        RipButton.IsEnabled = RipMenu.IsEnabled = !_busy && _database is not null;
        if (_cd is not null && gzjamWasOpen != _gzjamOpen)
            CdPane.ShowPlan();   // whether it can rip changed
        RecordPane.SetGZJamOpen(_gzjamOpen);
        RecordButton.IsEnabled = RecordMenu.IsEnabled = !_busy && _database is not null;
        ReloadButton.IsEnabled = ReloadMenu.IsEnabled = !_busy;
        int changed = _changed.Count;
        string songs = !IsOpen ? "" : $"{Count(_songs?.Count ?? 0, "song")}, {_selected.Count:N0} selected";
        SummaryText.Text = songs;
        PendingText.Text = changed == 0 ? "No changes to save" : $"{Count(changed, "song")} changed, not saved";
        PendingText.Classes.Set("changed", changed > 0);
        PendingText.Classes.Set("muted", changed == 0);
        SaveKeys.IsEnabled = !_busy;
        ShowListening();
    }

    /// <summary>While GZJam is open: the changed songs that wait for it to close are marked, and a line above the songs says so.</summary>
    private void ShowWaiting()
    {
        int waiting = 0;
        foreach (var row in _changed)
        {
            row.Waits = Held(row);
            waiting += row.Waits ? 1 : 0;
        }
        Column("Waits").IsVisible = waiting > 0;
        WaitBar.IsVisible = waiting > 0;
        if (!WaitBar.IsVisible)
            return;
        WaitText.Text = LibraryCame ? WhyHeld("save")
            : $"GZJam is open, so {Count(waiting, "changed song")} in its library {(waiting == 1 ? "waits" : "wait")}: close GZJam to save {(waiting == 1 ? "it" : "them")}."
                + (_changed.Any(Saves) ? " The others can be saved now." : "");
    }

    /// <summary>
    /// Runs a job that writes into the files, off the window's thread: the status bar says how
    /// far it got, and Stop stops it after the file it's on; so does GZJam opening, when it's
    /// <paramref name="onLibrary"/>, on songs GZJam has. Those are backed up for first, as is a job that adds to the library.
    /// </summary>
    private async Task<T> Writing<T>(string doing, int files, Func<IProgress<int>, CancellationToken, T> job, bool canStop = true,
        string noun = "file", bool always = false, bool onLibrary = true, bool backUp = false)
    {
        if (onLibrary || backUp)
            await BackUpFirstAsync();
        using var stop = new CancellationTokenSource();
        bool finished = false;
        (_stop, _onLibrary) = (canStop ? stop : null, onLibrary);
        _stoppedForGZJam = false;
        StopButton.IsVisible = canStop && (files > 1 || always);
        ToolTip.SetTip(StopButton, _ripping || _cleaning ? "Stop now. The songs done stay; the one it's on is let go." : "Stop after the file it's on. The files done stay done, and Undo puts them back.");
        StatusText.Text = $"{doing} {Count(files, noun)}…";
        var progress = new Progress<int>(done =>
        {
            if (!finished)
                StatusText.Text = $"{doing}: {done:N0} of {Count(files, noun)}…";
        });
        try
        {
            return await Task.Run(() => job(progress, stop.Token));
        }
        finally
        {
            finished = true;
            _stop = null;
            StopButton.IsVisible = false;
        }
    }

    /// <summary>
    /// Before GZCrate first changes anything (#76): the copy of GZJam's library GZJam keeps each
    /// day, beside it, unless today's is made already. Nothing changes if it can't be made.
    /// </summary>
    private async Task BackUpFirstAsync()
    {
        if (!KeepsBackups || _backedUp || _database is not { } database)
            return;
        StatusText.Text = "Backing up GZJam's library first…";
        string settingsFile = SettingsFile;
        try
        {
            await Task.Run(() =>
            {
                string settings = File.Exists(settingsFile) ? File.ReadAllText(settingsFile) : "{}";
                LibraryBackupFile.KeepAutomatic(database, settings, DateTime.Now, About);
            });
            _backedUp = true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            throw new NotBackedUpException(e is UnauthorizedAccessException ? "its folder can't be written to" : e.Message.TrimEnd('.'));
        }
    }

    /// <summary>The library couldn't be backed up first, so nothing was changed.</summary>
    private sealed class NotBackedUpException(string why) : Exception(why);

    /// <summary>What's said after a job that stopped before its last file.</summary>
    private string StoppedText(bool stopped) => !stopped ? ""
        : _stoppedForGZJam ? " Stopped when GZJam opened: do it again once GZJam is closed to go on."
        : " Stopped before the rest: do it again to go on.";

    private async Task Run(Func<Task> work, bool onFiles = true)
    {
        _busy = true;
        if (onFiles && _player is { HoldsFile: true } && _heard is { } held)
            ListenAfresh(held);   // the job may write into its file, or move it
        Refresh();
        try
        {
            await work();
        }
        catch (NotBackedUpException e)
        {
            StatusText.Text = $"GZCrate changed nothing: it couldn't back up GZJam's library first ({e.Message}).";
        }
        finally
        {
            _busy = false;
            Refresh();
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.M && e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift))
        {
            _ = MoveToAsync();
            e.Handled = true;
        }
        if (!e.Handled && (PlaylistKey(e) || DeleteKey(e)))
            e.Handled = true;
        if (e.Key == Key.F2 && e.KeyModifiers == KeyModifiers.None && _files && FolderList.IsKeyboardFocusWithin)
        {
            _ = RenameFolderAsync(_folderItem);
            e.Handled = true;
        }
        if (e.Handled || e.KeyModifiers != KeyModifiers.Control && e.Key != Key.F5)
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
            case Key.D: _ = OpenCdAsync(); break;
            case Key.E: _ = OpenRecordingAsync(); break;
            case Key.O: _ = PickFolderAsync(); break;
            case Key.M: _ = AddToMusicAsync(); break;
            case Key.A when e.Source is not TextBox: SongGrid.SelectAll(); break;
            case Key.F when e.KeyModifiers == KeyModifiers.Control: Find(); break;
            case Key.F5: _ = RefreshAsync(); break;
            default: return;
        }
        e.Handled = true;
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_ripping || _cleaning)
        {
            // Stopped first, so half a song isn't left behind.
            e.Cancel = true;
            if (await (_savesRecording && _ripping ? Confirm.ShowAsync(this, "Saving songs", "The recording's songs are being saved. Stop and close? The songs done stay.", "Stop and close")
                    : _ripping ? Confirm.ShowAsync(this, "Ripping a CD", "A CD is being ripped. Stop and close? The songs done stay.", "Stop and close")
                    : Confirm.ShowAsync(this, "Saving copies", "Copies of songs are being saved. Stop and close? The copies done stay.", "Stop and close")))
            {
                _stop?.Cancel();
                await Working;
                Close();
            }
            return;
        }
        if (RecordPane.IsRecording && !_closingAnyway)
        {
            e.Cancel = true;
            if (await Confirm.ShowAsync(this, "Recording", "GZCrate is recording. Stop and close? What's recorded so far is kept, and is here next time.", "Stop and close"))
            {
                await RecordPane.RecordOrStopAsync();
                Close();
            }
            return;
        }
        if (_closingAnyway || !HasChanges)
            return;
        e.Cancel = true;
        if (await Ask("Changes not saved", NotSaved(), "Close without saving"))
        {
            _closingAnyway = true;
            Close();
        }
    }

    /// <summary>"3 songs changed in GZCrate aren't saved, and 1 of them waits for GZJam to close. Close and forget the changes?"</summary>
    private string NotSaved()
    {
        int songs = _changed.Count, waiting = _changed.Count(Held);
        return $"{Count(songs, "song")} changed in GZCrate {(songs == 1 ? "isn't" : "aren't")} saved"
            + (waiting == 0 || LibraryCame ? "" : waiting == songs ? $", and {(waiting == 1 ? "waits" : "wait")} for GZJam to close"
                : $", and {waiting:N0} of them {(waiting == 1 ? "waits" : "wait")} for GZJam to close")
            + $". Close and forget the {(songs == 1 ? "change" : "changes")}?";
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _stop?.Cancel();
        RecordPane.CloseDown();
        _listenTimer?.Stop();
        _drawing?.Cancel();
        _listenAsked++;
        _player?.Dispose();
        _searching?.Cancel();
        _looking?.Cancel();
        _last = null;   // its backups on disk go
        KeepFolder();
        _art?.Dispose();
        _otherArt?.Dispose();
        _own?.Dispose();
    }

    /// <summary>"Saved 12 files." or "Saved 11 files. 1 couldn't be: Song.mp3 (the file is read-only)."</summary>
    private static string Said(int done, string what, IReadOnlyList<(string Path, string Why)> failed, string noun = "file", string? nouns = null) =>
        $"{what} {(done == 1 ? $"1 {noun}" : $"{done:N0} {nouns ?? noun + "s"}")}." + Failed(failed);

    /// <summary>" 2 couldn't be: a.mp3 (why); b.mp3 (why).", or nothing.</summary>
    private static string Failed(IReadOnlyList<(string Path, string Why)> failed) =>
        failed.Count == 0 ? ""
        : $" {failed.Count} couldn't be: " + string.Join("; ", failed.Take(3).Select(f => $"{Path.GetFileName(f.Path)} ({f.Why})"))
            + (failed.Count > 3 ? $"; and {failed.Count - 3} more" : "") + ".";

    private static string Count(int n, string what, string? many = null) => n == 1 ? $"1 {what}" : $"{n:N0} {many ?? what + "s"}";
}
