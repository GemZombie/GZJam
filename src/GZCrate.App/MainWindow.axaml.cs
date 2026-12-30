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
/// GZJam's: every song, with its search, the albums, or a playlist; Files, any folder
/// opened outside it (#515), whose songs can be added to it. A CD in the drive opens there to be ripped
/// (#41), and a recording to be made and split (#523). Every change waits, shown in
/// the problem color, until Save writes it into the files; Undo puts them back. Nothing in the
/// library is written while GZJam is open, so a file it might be playing never changes under it,
/// and a long job stops if GZJam opens.
/// </summary>
public partial class MainWindow : Window
{
    private SongPlace _music = new(library: null);
    private SongPlace _here;   // the place whose albums are listed
    private readonly System.Collections.ObjectModel.ObservableCollection<SongPlace> _folders = [];
    private string _foldersFile = FolderSettings.DefaultFile;
    private bool _choosingPlace;
    private readonly IReadOnlyList<TagField> _fields = TagField.All();
    private DataGridCollectionView? _songs;
    private List<SongRow> _selected = [];
    private Album? _album;
    private IReadOnlyList<Album>? _whole;   // the albums open as the whole collection, instead of one album
    private CancellationTokenSource? _stop;   // the job writing into the files now, to stop
    private bool _stoppedForGZJam, _refreshQueued;
    private LibraryDatabase? _database;
    private MusicBrainz? _musicBrainz;
    private bool _busy, _gzjamOpen, _closingAnyway;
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

    /// <summary>For the visual designer.</summary>
    public MainWindow()
    {
        InitializeComponent();
        _here = _music;
        ShowLookup = window => window.ShowDialog<LookupChoice?>(this);
        ShowRename = window => window.ShowDialog<IReadOnlyList<RenameStep>?>(this);
        ShowChanges = window => window.ShowDialog<IReadOnlyList<TagChange>?>(this);
        ShowTagKinds = window => window.ShowDialog<TagKindChoice?>(this);
        ShowCovers = window => window.ShowDialog<CoverChoice?>(this);
        ShowGZJamData = window => window.ShowDialog<IReadOnlyList<DataStep>?>(this);
        ShowTrackNumbers = window => window.ShowDialog<IReadOnlyList<TrackStep>?>(this);
        ShowTrim = window => window.ShowDialog<TrimOrder?>(this);
        ShowClean = window => window.ShowDialog<IReadOnlyList<CleanOrder>?>(this);
        ShowAdd = window => window.ShowDialog<AddChoice?>(this);
        ShowDuplicates = window => window.ShowDialog<AsideChoice?>(this);
        ShowMissing = window => window.ShowDialog<IReadOnlyList<(string From, string To)>?>(this);
        ShowRecipeRun = window => window.ShowDialog<RecipePlan?>(this);
        ShowRecipes = window => window.ShowDialog(this);
        CdPane.ShowLookup = window => ShowLookup(window);
        RecordPane.Songs.ShowLookup = window => ShowLookup(window);
        RecordPane.Ask = (title, question, yes) => Confirm.ShowAsync(this, title, question, yes);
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
        SizeChanged += (_, e) => Toolbar.Classes.Set("narrow", e.NewSize.Width < 1220);   // icons alone; the words are in their tips

        SaveButton.Click += async (_, _) => await SaveAsync();
        SaveMenu.Click += async (_, _) => await SaveAsync();
        UndoButton.Click += async (_, _) => await UndoAsync();
        UndoMenu.Click += async (_, _) => await UndoAsync();
        RevertMenu.Click += (_, _) => Revert();
        ReloadMenu.Click += async (_, _) => await ReloadAsync();
        ReloadButton.Click += async (_, _) => await ReloadAsync();
        ExitMenu.Click += (_, _) => Close();
        FindMenu.Click += async (_, _) => await FindAsync();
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
        _soundPlayer = soundPlayer ?? new SoundPlayer(GZJamPaths.SettingsFile);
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
        PlaceList.ItemsSource = _folders;
        PlaceList.SelectionChanged += async (_, _) =>
        {
            if (!_choosingPlace && PlaceList.SelectedItem is SongPlace place)
                await GoToAsync(place);
        };
        PlaceList.AddHandler(Button.ClickEvent, async (_, e) =>
        {
            if (e.Source is Button { DataContext: SongPlace place })
                await ClosePlaceAsync(place);
        });
        // Clicked again, a folder is read again: a stick is back, or more songs arrived.
        PlaceList.AddHandler(PointerPressedEvent, async (_, e) =>
        {
            if (e.Source is Control { DataContext: SongPlace place } source && source.FindAncestorOfType<Button>(includeSelf: true) is null
                && ReferenceEquals(place, _here) && !_busy)
                await ReadPlaceAsync(place);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        OpenFolderButton.Click += async (_, _) => await ChooseFolderAsync();
        OpenFolderMenu.Click += async (_, _) => await ChooseFolderAsync();
        AddButton.Click += async (_, _) => await AddToMusicAsync();
        AddMenu.Click += async (_, _) => await AddToMusicAsync();
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Link : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            var dropped = e.DataTransfer.TryGetFiles()?.Select(item => item.TryGetLocalPath()).OfType<string>().ToList() ?? [];
            foreach (string folder in dropped.Select(p => Directory.Exists(p) ? p : Path.GetDirectoryName(p)).OfType<string>().Distinct().ToList())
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
                if (e.PropertyName == nameof(TagField.Text))
                    Refresh();   // typed: once, after every selected song took it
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
            _here = _music = new SongPlace(database);
            Detail.Text = $"{status.Detail}. Finding your songs…";
            SongSearchBox.Library = database;
            _music.Art = new AlbumArtCache(database, Path.Combine(Path.GetDirectoryName(Path.GetFullPath(database.DatabasePath))!, "art"));
            AlbumArt.SetCache(this, _music.Art);
            AlbumsLoaded = LoadAsync(database, status.Detail);

            // GZJam opening or closing changes whether Save can: look now and then.
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += async (_, _) =>
            {
                Tick();
                await CheckDrivesAsync();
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

    // What's kept for each place, for the one that's open.
    private IReadOnlyList<Album> _albums { get => _here.Albums; set => _here.Albums = value; }
    private Dictionary<string, List<SongRow>> _rowsByFolder => _here.Rows;
    private Dictionary<string, AlbumCover> _newCovers => _here.NewCovers;
    private HashSet<SongRow> _changed => _here.Changed;
    private Dictionary<SongRow, string> _problems => _here.Problems;

    internal IReadOnlyList<Album> AllAlbums => _albums;

    /// <summary>My music, which is Library, then the folders open in Files.</summary>
    internal IReadOnlyList<SongPlace> Places => _database is null ? [] : [_music, .. _folders];

    internal SongPlace Here => _here;

    /// <summary>GZJam is open, so nothing here changes: it might be playing these files. A folder outside its library isn't on air.</summary>
    private bool Held => _gzjamOpen && _here.IsMusic;

    /// <summary>The whole collection is open: every album listed, as one.</summary>
    internal bool WholeOpen => _whole is not null;

    /// <summary>An album, the whole collection, or a list of songs is open.</summary>
    private bool IsOpen => _album is not null || _whole is not null || _listing;

    /// <summary>
    /// What Undo puts back in this place: the last save (TagSave), rename (FileRename), change of
    /// tag kind (TagKindChange), covers (CoverJob), songs added to the music (AddToMusic) or
    /// another job writing into the files (TagJob).
    /// </summary>
    private object? _last { get => _here.LastJob; set => _here.LastJob = value; }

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
    internal Func<TrackNumbersWindow, Task<IReadOnlyList<TrackStep>?>> ShowTrackNumbers { get; set; }

    /// <summary>Shows Trim song; tests answer it themselves.</summary>
    internal Func<TrimWindow, Task<TrimOrder?>> ShowTrim { get; set; }

    /// <summary>Shows Clean up old recordings; tests answer it themselves.</summary>
    internal Func<CleanWindow, Task<IReadOnlyList<CleanOrder>?>> ShowClean { get; set; }

    /// <summary>Shows Add to my music; tests answer it themselves.</summary>
    internal Func<AddWindow, Task<AddChoice?>> ShowAdd { get; set; }

    /// <summary>Shows Find duplicates; tests answer it themselves.</summary>
    internal Func<DuplicatesWindow, Task<AsideChoice?>> ShowDuplicates { get; set; }

    /// <summary>Shows Find missing files; tests answer it themselves.</summary>
    internal Func<MissingWindow, Task<IReadOnlyList<(string From, string To)>?>> ShowMissing { get; set; }

    /// <summary>Where the last choices of Add to my music are kept (tests use their own).</summary>
    internal string AddSettingsFile { get; set; } = AddSettings.DefaultFile;

    /// <summary>The pattern last renamed with; tests set their own.</summary>
    internal string RenameSettingsFile { get; set; } = RenameSettings.DefaultFile;

    /// <summary>Where the folders open are kept (tests use their own); set, they're listed.</summary>
    internal string FoldersFile
    {
        get => _foldersFile;
        set
        {
            _foldersFile = value;
            ListFolders();
        }
    }

    /// <summary>What Trim song and Clean up old recordings play with; tests have one that makes no sound.</summary>
    internal Func<IComparePlayer> NewPlayer { get; set; } = () => new ComparePlayer(GZJamPaths.SettingsFile);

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
                SongPlace.CleanUp();
                return Album.FromSongs(database.Search(null));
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
        ShowAgain(albums);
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
        _here.Summary = _here.IsMusic ? Count(_albums.Sum(a => a.Songs.Count), "song")
            : _albums.Count == 0 ? "No songs in it"
            : $"{Count(_albums.Count, "album")} · {Count(_albums.Sum(a => a.Songs.Count), "song")}";
        if (_here.IsMusic)
            CountMusic();
        AlbumCount.Text = shown.Count == _albums.Count
            ? $"{Count(_albums.Count, "album")}, {toFix:N0} to fix"
            : $"{shown.Count:N0} of {Count(_albums.Count, "album")}";

        string name = filter.Length > 0 ? $"All albums with \"{filter}\""
            : OnlyToFix.IsChecked == true ? "All albums to fix"
            : _here.IsMusic ? "Whole collection" : "Whole folder";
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

    /// <summary>An album's rows, made the first time: changes not saved stay on them while another album is open.</summary>
    private List<SongRow> RowsOf(Album album)
    {
        if (!_rowsByFolder.TryGetValue(album.FullFolder, out var rows))
        {
            rows = album.Songs.OrderBy(s => s.FileName, StringComparer.OrdinalIgnoreCase).Select(s => new SongRow(s)).ToList();
            foreach (var row in rows)
                row.PropertyChanged += OnRowChanged;
            _rowsByFolder[album.FullFolder] = rows;
        }
        return rows;
    }

    /// <summary>A folder's rows let go (its files moved, or the library read again), with any changes on them.</summary>
    private void ForgetRows(string folder)
    {
        if (!_rowsByFolder.Remove(folder, out var rows))
            return;
        foreach (var row in rows)
        {
            row.PropertyChanged -= OnRowChanged;
            _changed.Remove(row);
            _problems.Remove(row);
        }
    }

    /// <summary>
    /// Opens every album listed as one (#76): their songs in the table, album after album, all
    /// selected, so the tag panel and every tool work on them all.
    /// </summary>
    internal void OpenWhole(bool force = false)
    {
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
        ShowRows(shown.SelectMany(RowsOf).ToList());
    }

    private void ShowRows(List<SongRow> rows)
    {
        _songs = new DataGridCollectionView(rows);
        SongGrid.ItemsSource = _songs;
        SongGrid.SelectAll();
        ShowSelection();
    }

    /// <summary>Opens an album: its songs in the table, all selected. Changes to other albums wait, unsaved, until Save.</summary>
    internal void Open(Album? album)
    {
        if (album is null || ReferenceEquals(album, _album))
            return;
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
        UseMusic();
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
        AddBar.IsVisible = SongGrid.IsVisible && !_here.IsMusic;
        SearchBar.IsVisible = SongGrid.IsVisible && _listing;
    }

    // ───────────── Places: My music, and folders beside it (#515) ─────────────

    /// <summary>The folders kept from last time, listed; each is read when it's opened.</summary>
    private void ListFolders()
    {
        if (_database is not { } database)
            return;
        var roots = database.GetRoots();
        foreach (string folder in KeptSettings.Load<FolderSettings>(_foldersFile).Folders)
        {
            // One that's a music folder by now is in My music, where nothing is saved while GZJam is open.
            if (folder.Length > 0 && !roots.Any(r => FileSources.IsIn(folder, r.Path)) && !_folders.Any(p => p.Folder is { } open && SongPlace.SameFolder(open, folder)))
                _folders.Add(new SongPlace(folder));
        }
    }

    private void KeepFolders() => KeptSettings.Save(new FolderSettings { Folders = _folders.Select(p => p.Folder).OfType<string>().ToList() }, _foldersFile);

    private async Task ChooseFolderAsync()
    {
        if (_database is null || _busy)
            return;
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Open a folder of songs" });
        if (picked is [var folder, ..] && folder.TryGetLocalPath() is { } path)
            await OpenFolderAsync(path);
    }

    /// <summary>Opens a folder beside My music: its songs grouped into albums, for every tool.</summary>
    internal async Task OpenFolderAsync(string folder)
    {
        if (_database is not { } database || _busy || !Editor.IsVisible)
            return;
        folder = Path.GetFullPath(folder);
        if (_folders.FirstOrDefault(p => p.Folder is { } open && SongPlace.SameFolder(open, folder)) is { } there)
        {
            await GoToAsync(there);
            return;
        }
        var roots = database.GetRoots();
        if (roots.Any(r => FileSources.IsIn(folder, r.Path)))
        {
            await GoToMusicAsync(folder);
            return;
        }
        if (roots.FirstOrDefault(r => FileSources.IsIn(r.Path, folder)) is { } inner)
        {
            StatusText.Text = $"Your music folder {inner.Path} is inside that one: open a folder beside it instead.";
            return;
        }
        var place = new SongPlace(folder);
        _folders.Add(place);
        KeepFolders();
        await GoToAsync(place);
    }

    /// <summary>Lists a place's albums. What was open there opens again; a folder is read again, for what's new in it.</summary>
    internal async Task GoToAsync(SongPlace place)
    {
        if (_busy)
        {
            ShowPlaceChosen();
            return;
        }
        if (place.Folder is { } folder && !place.HasChanges && _database is { } database && database.GetRoots().Any(r => FileSources.IsIn(folder, r.Path)))
        {
            // Made a music folder in GZJam since it was opened here.
            await ClosePlaceAsync(place);
            await GoToMusicAsync(folder);
            return;
        }
        bool wasFiles = _files;
        _files = !place.IsMusic;
        if (!ReferenceEquals(place, _here))
            Use(place);
        else if (IsOpen && wasFiles == _files)
            return;
        CloseCd();
        CloseRecording();
        ShowPlace();
        if (!place.IsMusic)
            await ReadPlaceAsync(place);
    }

    private async Task GoToMusicAsync(string folder)
    {
        await GoToAsync(_music);
        StatusText.Text = $"“{Path.GetFileName(Path.TrimEndingDirectorySeparator(folder))}” is in your music folders, so its songs are here in Library.";
    }

    /// <summary>A CD's or a recording's songs go into the music, so that's the place then.</summary>
    private void UseMusic()
    {
        _files = false;
        if (!_here.IsMusic)
            Use(_music);
    }

    private void Use(SongPlace place)
    {
        CloseAlbums();
        _here = place;
        if (!place.IsMusic)
            _lastFolder = place;
        ShowPlaceChosen();
        AlbumArt.SetCache(this, place.Art);
        AlbumFilter.Text = "";
        AddText.Text = place.Folder ?? "";
        ShowAlbums();
        ShowLeft();
        StatusText.Text = "";
        Refresh();
    }

    private void ShowPlaceChosen()
    {
        _choosingPlace = true;
        PlaceList.SelectedItem = _here.IsMusic ? null : _here;
        _choosingPlace = false;
    }

    /// <summary>Opens what was open in this place, or all of it.</summary>
    private void ShowPlace()
    {
        ShowPlaceChosen();
        if (_here.IsMusic && _at.HasSongs)
            OpenList(_at);
        else if (_here.OpenFolder is { } folder && _albums.FirstOrDefault(a => a.FullFolder == folder) is { } album)
            OpenOrSelect(album);
        else
            OpenWhole(force: true);
    }

    /// <summary>Reads a folder's songs again, and lists them if it's still the place open.</summary>
    private async Task ReadPlaceAsync(SongPlace place)
    {
        var albums = await place.ReadAsync();
        while (_busy)
            await Task.Delay(100);   // a job began meanwhile: its songs stay as they are until it's done
        if (albums is null || !_folders.Contains(place))
            return;
        if (place.Art is null && place.ArtFolder is { } art)
            place.Art = new AlbumArtCache(place.Database!, art);
        if (!ReferenceEquals(place, _here))
        {
            place.Albums = albums;
            return;
        }
        AlbumArt.SetCache(this, place.Art);
        bool first = _albums.Count == 0;
        TakeWritten(place.Database!, albums, _rowsByFolder.Values.SelectMany(r => r).Where(r => !r.IsChanged).Select(r => r.Path).ToHashSet(StringComparer.Ordinal));
        MatchRows(albums);
        ShowAgain(albums);
        if (first && _whole is not null && albums is [var only])
            OpenOrSelect(only);   // one album: that's what was meant
        Refresh();
    }

    /// <summary>Takes a folder off the list; its files stay as they are.</summary>
    internal async Task ClosePlaceAsync(SongPlace place)
    {
        if (place.IsMusic || _busy)
            return;
        if (place.HasChanges && !await Confirm.ShowAsync(this, "Changes not saved",
                $"{Count(place.Changed.Count, "song")} changed in “{place.Name}” aren't saved. Close the folder and forget them?", "Close without saving"))
            return;
        if (_busy)
            return;
        bool here = ReferenceEquals(place, _here);
        if (here)
            Use(_music);
        _folders.Remove(place);
        KeepFolders();
        place.Dispose();
        if (here)
            await GoToFilesAsync();   // another folder, if there is one
    }

    /// <summary>
    /// The selected songs of a folder into the DJ's music (#515): the folder, the names, moved or
    /// copied, and every new place in a window first. It works while GZJam is open too: these songs
    /// aren't in its library, and it finds the new ones by itself.
    /// </summary>
    internal Task AddToMusicAsync()
    {
        if (_database is not { } library || _here.Folder is not { } from || !IsOpen || _busy || _selected.Count == 0)
            return Task.CompletedTask;
        if (_selected.Any(r => r.IsChanged) || _newCovers.Count > 0)
        {
            StatusText.Text = "Save or revert the changes first: the songs are added as their files are.";
            return Task.CompletedTask;
        }
        var songs = Picked();
        var albums = _albums.Where(a => !a.IsMixed).Select(a => a.FullFolder).ToHashSet(StringComparer.Ordinal);
        // The folder opened is itself an album: its name goes along with its songs.
        string? album = _albums.Any(a => !a.IsMixed && a.Songs.Count > 1 && SongPlace.SameFolder(a.FullFolder, from))
            ? Path.GetFileName(Path.TrimEndingDirectorySeparator(from)) : null;
        var place = _here;
        return Working = Run(async () =>
        {
            bool copies = await Task.Run(() => SongPlace.ComesAndGoes(from));
            if (await ShowAdd(new AddWindow(songs, from, album, copies, library.GetRoots(), AddSettingsFile)) is not { } choice)
                return;
            var adds = choice.Steps.Where(s => s.Adds).ToList();
            if (choice.Move && await KnownToGZJamAsync(adds.Select(s => s.Song.Path).ToList()) is { } known)
            {
                StatusText.Text = known;
                return;
            }
            var job = await Writing(choice.Move ? "Moving" : "Copying", adds.Count, (progress, stop) => InBackground(() =>
                AddToMusic.Run(library, adds, from, albums, choice.Move, _isGZJamOpen, progress, stop)), noun: "song", changesLibrary: true);
            if (job.Done.Count > 0)
            {
                _last = job;
                await ReadMusicAsync(library);
                await ReadAgainAsync(place);
            }
            StatusText.Text = (job.Done.Count == 0 ? "No songs were added." : $"{(job.Moves ? "Moved" : "Copied")} {Count(job.Done.Count, "song")} into {choice.Into}: "
                    + (_gzjamOpen ? "GZJam shows them in a moment." : "they're in My music now."))
                + Failed(job.NotAdded) + StoppedText(job.Stopped);
        });
    }

    /// <summary>My music's albums, after songs came or went without it being open.</summary>
    private async Task ReadMusicAsync(LibraryDatabase library)
    {
        _music.Albums = await Task.Run(() => Album.FromSongs(library.Search(null)));
        _music.Summary = Count(_music.Albums.Sum(a => a.Songs.Count), "song");
        CountMusic();
        foreach (string folder in _music.Rows.Where(r => !r.Value.Any(row => row.IsChanged)).Select(r => r.Key).ToList())
            _music.Rows.Remove(folder);   // made again, as they are now, when they're opened
    }

    /// <summary>A folder's songs after some left it or came back, in the middle of a job.</summary>
    private async Task ReadAgainAsync(SongPlace place)
    {
        if (await place.ReadAsync() is not { } albums)
            return;
        MatchRows(albums);
        ShowAgain(albums);
        if (!IsOpen)
            OpenWhole();   // the album that was open has gone
    }

    /// <summary>
    /// Why these files, outside GZJam's library, can't move while it's open: it keeps hearts, cues
    /// or playlists for some, which have to go along. Null: they can.
    /// </summary>
    private async Task<string?> KnownToGZJamAsync(IReadOnlyList<string> paths)
    {
        if (!_gzjamOpen || _here.IsMusic || _database is not { } library)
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
        UseMusic();
        _recordOpen = true;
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
                await ReloadAlbumsAsync(database);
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
        };
        ShowCover();
        Refresh();
    }

    private void ShowCover()
    {
        string? folder = AlbumHere?.FullFolder;
        if (folder is not null && _newCovers.TryGetValue(folder, out var cover) && Picture(cover.Picture) is { } bitmap)
        {
            NewCover.Source = bitmap;
            NewCover.IsVisible = true;
            CoverText.Text = $"From MusicBrainz, {CoverImages.Describe(cover.Picture)}. {cover.WillDo}";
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
            if (AlbumHere is { } album)
                _newCovers.Remove(album.FullFolder);
            return null;
        }
    }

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
            _changed.Remove(row);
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

    /// <summary>Numbers the selected songs 1, 2, 3… in the table's order, each folder from 1.</summary>
    private void NumberTracks()
    {
        var folders = Picked().GroupBy(r => r.Folder, StringComparer.Ordinal).Select(g => g.ToList()).ToList();
        foreach (var rows in folders)
            SongTools.NumberInOrder(rows);
        int songs = folders.Sum(f => f.Count);
        Done(folders.Count <= 1
            ? $"Numbered {Count(songs, "song")} 1 to {songs}, in the table's order. Not saved yet."
            : $"Numbered {Count(songs, "song")} in {folders.Count:N0} folders, each from 1, in the table's order. Not saved yet.");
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
                // Where it'll go: where the album's cover is now, in its folder and its songs.
                var songs = RowsOf(album).Select(r => r.Path).ToList();
                var cover = await Task.Run(() => AlbumCover.Plan(album.FullFolder, picture, songs));
                if (cover.Nothing)
                    sameCover = " It has the release's cover already.";
                else
                    _newCovers[album.FullFolder] = cover;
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
        if (_here.Database is not { } database || !IsOpen || _busy || _selected.Count == 0)
            return Task.CompletedTask;
        if (_selected.Any(r => r.IsChanged))
        {
            StatusText.Text = "Save or revert the changes first: the names come from the tags in the files.";
            return Task.CompletedTask;
        }
        if (Held)
        {
            StatusText.Text = "Close GZJam to rename files: GZCrate never changes a file GZJam might be playing.";
            return Task.CompletedTask;
        }
        var songs = Picked();
        return Working = Run(async () =>
        {
            var roots = database.GetRoots();
            var downloads = await Task.Run(() => ServerDownloads(database));
            if (await ShowRename(new RenameWindow(songs, roots, RenameSettingsFile, downloads)) is not { } plan)
                return;
            if (await KnownToGZJamAsync(plan.Where(s => s.Moves).Select(s => s.Song.Path).ToList()) is { } known)
            {
                StatusText.Text = known;
                return;
            }
            var rename = await Writing("Renaming", plan.Count(s => s.Moves), (progress, stop) => FileRename.Run(database, plan, roots, progress, stop));
            _last = rename;
            await AfterFilesMovedAsync(database, rename.Done, toNew: true);
            StatusText.Text = Said(rename.Done.Count, "Renamed", rename.NotRenamed)
                + WentAlong(rename) + StoppedText(rename.Stopped);
        });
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
        if (_here.Database is not { } database || !IsOpen || _busy || _selected.Count == 0)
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
            var change = await Writing("Changing the tags", choice.Steps.Count(s => s.Outcome == TagKindOutcome.Changes),
                (progress, stop) => TagKindChange.Run(database, choice, progress, stop));
            _last = change;
            await ReloadAlbumsAsync(database, change.Paths);
            StatusText.Text = Said(change.Changed, "Changed the tags of", change.NotChanged)
                + (change.Changed > 0 ? $" They're ID3v2.{choice.Version} now{(choice.TakeOffOld ? ", with no ID3v1 or APE tags" : "")}." : "")
                + StoppedText(change.Stopped);
        });
    }

    /// <summary>Why a job that rewrites the selected songs' files can't run now; null: it can.</summary>
    private string? WhyNotRewrite(string what) =>
        _selected.Any(r => r.IsChanged) ? "Save or revert the changes first: this rewrites the tags in the files."
        : Held ? $"Close GZJam to {what}: GZCrate never changes a file GZJam might be playing."
        : null;

    /// <summary>
    /// Track numbers in the selected songs' files (#76): two digits, and songs with none numbered;
    /// every file's change in a window first.
    /// </summary>
    internal Task TrackNumbersAsync()
    {
        if (_here.Database is not { } database || !IsOpen || _busy || _selected.Count == 0)
            return Task.CompletedTask;
        if (WhyNotRewrite("write into the files") is { } why)
        {
            StatusText.Text = why;
            return Task.CompletedTask;
        }
        var songs = Picked();
        return Working = Run(async () =>
        {
            if (await ShowTrackNumbers(new TrackNumbersWindow(songs)) is not { } plan)
                return;
            var job = await Writing("Writing the track numbers", plan.Count(s => s.Outcome == StepOutcome.Changes),
                (progress, stop) => TrackNumberJob.Run(database, plan, progress, stop));
            _last = job;
            await ReloadAlbumsAsync(database, job.Paths);
            StatusText.Text = Said(job.Changed, "Wrote the track numbers of", job.NotChanged) + StoppedText(job.Stopped);
        });
    }

    /// <summary>
    /// GZJam's BPM and hearts into the selected songs' files (#76), for other players and DJ
    /// tools; every file's change in a window first.
    /// </summary>
    internal Task GZJamDataIntoFilesAsync()
    {
        if (_here.Database is not { } database || !IsOpen || _busy || _selected.Count == 0)
            return Task.CompletedTask;
        if (WhyNotRewrite("write into the files") is { } why)
        {
            StatusText.Text = why;
            return Task.CompletedTask;
        }
        var songs = Picked();
        return Working = Run(async () =>
        {
            if (await ShowGZJamData(new GZJamDataWindow(songs)) is not { } plan)
                return;
            var job = await Writing("Writing BPM and hearts", plan.Count(s => s.Outcome == StepOutcome.Changes),
                (progress, stop) => GZJamDataJob.Run(database, plan, progress, stop));
            _last = job;
            await ReloadAlbumsAsync(database, job.Paths);
            StatusText.Text = Said(job.Changed, "Wrote GZJam's BPM and hearts into", job.NotChanged) + StoppedText(job.Stopped);
        });
    }

    /// <summary>
    /// Covers (#76) for the selected songs: the folder's picture into each, a song's cover saved as
    /// the folder's, or big covers made smaller; every file's change in a window first.
    /// </summary>
    internal Task CoversAsync()
    {
        if (_here.Database is not { } database || !IsOpen || _busy || _selected.Count == 0)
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
            var job = await Writing(choice.Task == CoverTask.ToFolder ? "Saving folder pictures" : "Changing the covers",
                choice.Steps.Count(s => s.Outcome == CoverOutcome.Changes),
                (progress, stop) => CoverJob.Run(database, choice.Task, choice.Longest, choice.Steps, progress, stop));
            _last = job;
            await ReloadAlbumsAsync(database, job.Paths);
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
        if (_here.Database is not { } database || !IsOpen || _busy || _selected.Count == 0)
            return Task.CompletedTask;
        if (_gzjamOpen)
        {
            StatusText.Text = "Close GZJam to clean up recordings: GZCrate leaves the computer and its sound to GZJam while it's open.";
            return Task.CompletedTask;
        }
        var songs = Picked();
        return Working = Run(async () =>
        {
            if (await ShowClean(new CleanWindow(songs, NewPlayer(), _isGZJamOpen)) is not { Count: > 0 } orders)
                return;
            var job = await SaveCopiesAsync("Cleaning", database, orders);
            StatusText.Text = (job.Made.Count == 0 ? "No copies were saved."
                    : job.Made.Count == 1 ? $"Saved “{Path.GetFileName(job.Made[0])}” beside the song."
                    : $"Saved {job.Made.Count:N0} cleaned copies beside their songs.")
                + Failed(job.Failed) + StoppedText(job.Stopped);
        });
    }

    /// <summary>
    /// A shorter copy of the song selected (#526), without the applause or silence at its ends:
    /// shown in a window first, then saved beside it, with its cues moved to match. The song itself
    /// never changes.
    /// </summary>
    internal Task TrimAsync()
    {
        if (_here.Database is not { } database || _database is not { } library || !IsOpen || _busy || _selected.Count == 0)
            return Task.CompletedTask;
        if (_selected.Count > 1)
        {
            StatusText.Text = "Select one song to trim: each has its own start and end.";
            return Task.CompletedTask;
        }
        if (_gzjamOpen)
        {
            StatusText.Text = "Close GZJam to trim a song: GZCrate leaves the computer and its sound to GZJam while it's open.";
            return Task.CompletedTask;
        }
        var song = Picked()[0];
        return Working = Run(async () =>
        {
            var (cues, set, marks) = await Task.Run(() => (library.GetCues(song.Path), library.GetTrim(song.Path), library.GetSongMarks(song.Path)));
            if (await ShowTrim(new TrimWindow(song, cues, set, marks, NewPlayer(), _isGZJamOpen)) is not { } order)
                return;
            var job = await SaveCopiesAsync("Trimming", database, [order]);
            StatusText.Text = (job.Made.Count == 0 ? "No copy was saved." : $"Saved “{Path.GetFileName(job.Made[0])}” beside the song."
                    + (!job.IsAdded && (cues.Count > 0 || !marks.IsEmpty) ? " GZJam opened first, so the song's cues and marks stayed with it." : ""))
                + Failed(job.Failed) + StoppedText(job.Stopped);
        });
    }

    /// <summary>Saves cleaned or trimmed copies of songs, for Undo to take away.</summary>
    private async Task<CopyJob> SaveCopiesAsync(string doing, LibraryDatabase database, IReadOnlyList<CopyOrder> orders)
    {
        CopyJob job;
        _cleaning = true;
        try
        {
            job = await Writing(doing, orders.Count, (progress, stop) => InBackground(() =>
                CopyJob.Run(database, orders, progress, stop, () => !_isGZJamOpen(), _database)), noun: "song", always: true);
        }
        finally
        {
            _cleaning = false;
        }
        if (job.Made.Count > 0)
        {
            _last = job;
            await ReloadAlbumsAsync(database);
        }
        return job;
    }

    // ───────────── The whole library (#490) ─────────────

    /// <summary>Why a job on GZJam's whole library can't run now; null: it can.</summary>
    private string? WhyNotLibrary(string what) =>
        _isGZJamOpen() ? $"Close GZJam to {what}: this changes its library."
        : _music.HasChanges ? "Save or revert the changes first: this reads your music again."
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
        await ReloadAlbumsAsync(library);
        return whole;
    }

    /// <summary>
    /// Songs GZJam keeps something for whose files are gone (#490): the music folders are looked
    /// through first, then each is shown with the file it seems to be now. What GZJam keeps for the
    /// ones ticked goes to that file. No file changes.
    /// </summary>
    internal Task FindMissingAsync()
    {
        if (_database is not { } library || !_here.IsMusic || !Editor.IsVisible || _busy)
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
            await ReloadAlbumsAsync(library, songs.Select(s => s.To).ToHashSet(StringComparer.Ordinal));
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
        if (_database is not { } library || !_here.IsMusic || !Editor.IsVisible || _busy)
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
            foreach (string folder in _rowsByFolder.Keys.ToList())
                ForgetRows(folder);
            await ReloadAlbumsAsync(library);
            StatusText.Text = (job.Done.Count == 0 ? "Nothing was put aside." : $"Put {Count(job.Done.Count, "copy", "copies")} aside in {choice.Folder}.") + Failed(job.NotMoved) + StoppedText(job.Stopped);
        });
    }

    // ───────────── Recipes ─────────────

    /// <summary>Tools › Recipes and the toolbar's Recipes: each recipe, then the window to make them.</summary>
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
            var roots = _here.Database?.GetRoots() ?? [];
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
        if (_here.Database is not { } database || !IsOpen || _busy || _selected.Count == 0)
            return Task.CompletedTask;
        if (recipe.Steps.Count == 0)
        {
            StatusText.Text = $"“{recipe.Name}” has no steps yet: add them in Tools › Recipes › Make and change recipes.";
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
            var roots = database.GetRoots();
            if (await ShowRecipeRun(new RecipeRunWindow(recipe, songs, roots)) is not { } plan)
                return;
            if (recipe.Steps.Any(s => s.Kind == StepKind.Rename) && await KnownToGZJamAsync(songs.Select(s => s.Path).ToList()) is { } known)
            {
                StatusText.Text = known;
                return;
            }
            var job = await Writing($"Running “{recipe.Name}”", plan.Work, (progress, stop) => RecipeJob.Run(database, plan, roots, progress, stop));
            _last = job;
            if (job.Rename is { Done.Count: > 0 } rename)
                await AfterFilesMovedAsync(database, rename.Done, toNew: true, job.Paths);
            else
                await ReloadAlbumsAsync(database, job.Paths);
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
    /// Files renamed or put back: the albums they left and joined are read again, and the album
    /// they're in now is opened. Changes not saved in other albums wait as they were. The rows of
    /// other files written (<paramref name="written"/>) take the songs as the library has them now.
    /// </summary>
    private async Task AfterFilesMovedAsync(LibraryDatabase database, IReadOnlyList<(string From, string To)> moved, bool toNew,
        IReadOnlySet<string>? written = null)
    {
        foreach (var (from, to) in moved)
        {
            ForgetRows(Path.GetDirectoryName(from)!);
            ForgetRows(Path.GetDirectoryName(to)!);
        }
        if (moved.Count > 0)
        {
            if (!_here.IsMusic && _database is { } library)
                await Task.Run(() => library.MoveSongFiles(moved.Where(m => library.KeptFor([m.From]).Count > 0).ToList()));   // what GZJam keeps for songs outside its folders
            string now = Path.GetDirectoryName(toNew ? moved[0].To : moved[^1].To)!;
            var albums = await Task.Run(() => Album.FromSongs(database.Search(null)));
            TakeWritten(database, albums, written);
            if (_whole is not null || _listing)
            {
                ShowAgain(albums, moved);   // the same songs stay open, where they are now
                return;
            }
            _album = null;
            _albums = albums;
            ShowAlbums();
            if (albums.FirstOrDefault(a => a.FullFolder == now) is { } there)
            {
                if (Shown.Contains(there))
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

    /// <summary>The songs with changes not saved, in the order their albums were opened.</summary>
    private List<SongRow> Changed => _rowsByFolder.Values.SelectMany(r => r).Where(_changed.Contains).ToList();

    private string? WhyNotSave()
    {
        if (_changed.Count == 0 && _newCovers.Count == 0)
            return "Nothing to save.";
        if (_problems.Count > 0)
            return _problems.Values.First();
        return Held ? "Close GZJam to save: GZCrate never changes a file GZJam might be playing." : null;
    }

    internal Task SaveAsync()
    {
        if (_here.Database is not { } database || _busy || WhyNotSave() is { } why)
        {
            if (!_busy && _here.Database is not null)
                StatusText.Text = WhyNotSave();
            return Task.CompletedTask;
        }
        return Working = Run(async () =>
        {
            var changes = Changed.ToDictionary(r => r.Path, r => (IReadOnlyDictionary<string, string?>)r.Pending.ToDictionary(), StringComparer.Ordinal);
            var covers = _newCovers.Values.ToList();
            var save = await Writing("Saving", changes.Count, (progress, stop) => TagSave.Write(database, changes, covers, progress, stop));
            _last = save;
            if (!save.Stopped)   // stopped, the covers (saved last) wait with the songs not reached
                _newCovers.Clear();
            await ReloadAlbumsAsync(database, save.Paths.ToHashSet(StringComparer.Ordinal));
            ShowCover();
            StatusText.Text = Said(save.Written, "Saved", save.NotWritten)
                + (save.CoversSaved > 0 ? $" {Count(save.CoversSaved, "cover")} saved in {(save.CoversSaved == 1 ? "its folder" : "their folders")}." : "")
                + (save.CoversReplaced > 0 ? $" {(save.CoversReplaced == 1 ? "1 album's cover" : $"{save.CoversReplaced:N0} albums' covers")} replaced"
                    + (save.SongCoversReplaced > 0 ? $", in {Count(save.SongCoversReplaced, "song")} too." : ".") : "")
                + (save.Stopped ? StoppedText(true).Replace("do it again", "save again", StringComparison.Ordinal) : "");
        });
    }

    internal Task UndoAsync()
    {
        if (_here.Database is not { } database || _last is null || _busy)
            return Task.CompletedTask;
        if (Held || _gzjamOpen && _last is AddToMusic)
        {
            StatusText.Text = "Close GZJam to undo: GZCrate never changes a file GZJam might be playing.";
            return Task.CompletedTask;
        }
        return Working = Run(async () =>
        {
            if (_last is FileRename or RecipeJob && await KnownToGZJamAsync(((_last as FileRename) ?? ((RecipeJob)_last).Rename)?.Done.Select(d => d.To).ToList() ?? []) is { } known)
            {
                StatusText.Text = known;
                return;
            }
            switch (_last)
            {
                case AddToMusic added when _database is { } library:
                {
                    var place = _here;
                    int count = added.Done.Count;
                    var failed = await Writing(added.Moves ? "Putting back" : "Taking away", count, (progress, _) => added.Undo(progress), canStop: false, changesLibrary: true);
                    _last = null;
                    await ReadMusicAsync(library);
                    await ReadAgainAsync(place);
                    StatusText.Text = Said(count - failed.Count(f => added.Done.Any(d => d.To == f.Path)), added.Moves ? "Put back" : "Took away", failed, added.Moves ? "song" : "copy", added.Moves ? null : "copies");
                    break;
                }
                case TagSave save:
                {
                    var failed = await Writing("Putting back", save.Work, (progress, _) => save.Undo(progress), canStop: false);
                    _last = null;
                    await ReloadAlbumsAsync(database, save.Paths.ToHashSet(StringComparer.Ordinal));
                    ShowCover();
                    StatusText.Text = Said(save.Written - failed.Count, "Put back", failed);
                    break;
                }
                case CoverJob covers:
                {
                    var failed = await Writing("Putting back", covers.Changed, (progress, _) => covers.Undo(progress), canStop: false);
                    _last = null;
                    await ReloadAlbumsAsync(database, covers.Paths);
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
                    await ReloadAlbumsAsync(database);
                    StatusText.Text = Said(cleaned.Made.Count - left.Count, "Took away", left, $"{cleaned.Kind} copy", $"{cleaned.Kind} copies");
                    break;
                }
                case DuplicateJob aside:
                {
                    var failed = await Writing("Putting back", aside.Done.Count, (progress, _) => aside.Undo(progress), canStop: false);
                    _last = null;
                    foreach (string folder in _rowsByFolder.Keys.ToList())
                        ForgetRows(folder);
                    await ReloadAlbumsAsync(database);
                    StatusText.Text = Said(aside.Done.Count - failed.Count, "Put back", failed, "copy", "copies");
                    break;
                }
                case PointJob pointed:
                    await Writing("Putting back", pointed.Count, (_, _) => { pointed.Undo(); return true; }, canStop: false, noun: "song");
                    _last = null;
                    await ReloadAlbumsAsync(database);
                    StatusText.Text = $"Put back {Count(pointed.Count, "song")} as {(pointed.Count == 1 ? "it was" : "they were")}.";
                    break;
                case TagJob data:
                {
                    var failed = await Writing("Putting back", data.Changed, (progress, _) => data.Undo(progress), canStop: false);
                    _last = null;
                    await ReloadAlbumsAsync(database, data.Paths);
                    StatusText.Text = Said(data.Changed - failed.Count, "Put back the tags of", failed);
                    break;
                }
                case TagKindChange change:
                {
                    var failed = await Writing("Putting back", change.Changed, (progress, _) => change.Undo(progress), canStop: false);
                    _last = null;
                    await ReloadAlbumsAsync(database, change.Paths);
                    StatusText.Text = Said(change.Changed - failed.Count, "Put back the tags of", failed);
                    break;
                }
                case RecipeJob recipe:
                {
                    var renamed = recipe.Rename?.Done.ToList() ?? [];
                    var failed = await Writing("Putting back", recipe.Work, (progress, _) => recipe.Undo(progress), canStop: false);
                    _last = null;
                    if (renamed.Count > 0)
                        await AfterFilesMovedAsync(database, renamed.Select(r => (r.To, r.From)).ToList(), toNew: true, recipe.Paths);
                    else
                        await ReloadAlbumsAsync(database, recipe.Paths);
                    StatusText.Text = $"Put back what “{recipe.Name}” changed." + Failed(failed);
                    break;
                }
                case FileRename rename:
                {
                    var renamed = rename.Done.ToList();
                    var failed = await Writing("Putting back", renamed.Count, (progress, _) => rename.Undo(progress), canStop: false);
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
        if (_here.Database is not { } database || _busy)
            return;
        if (_changed.Count > 0 || _newCovers.Count > 0)
        {
            StatusText.Text = "Save or revert the changes first: reading the library again would forget them.";
            return;
        }
        if (!_here.IsMusic)
        {
            await ReadPlaceAsync(_here);
            return;
        }
        foreach (string folder in _rowsByFolder.Keys.ToList())
            ForgetRows(folder);
        await ReloadAlbumsAsync(database);
        Playlists = ReadPlaylistsAsync();
    }

    /// <summary>
    /// The album list read again (its problems change with a save), what was open still open, and the
    /// rows of the files written (<paramref name="written"/>) taking the songs as the library has
    /// them now. A list of songs stays as it was after a save, so a song whose tags don't fit
    /// the search any more doesn't go from under the DJ; songs that came or went are searched for again.
    /// </summary>
    private async Task ReloadAlbumsAsync(LibraryDatabase database, IReadOnlySet<string>? written = null)
    {
        var albums = await Task.Run(() => Album.FromSongs(database.Search(null)));
        TakeWritten(database, albums, written);
        MatchRows(albums);
        ShowAgain(albums);
        SongSearchBox.Forget();
        if (_listing && written is null)
            await (Listed = SearchAsync(keep: true));
    }

    /// <summary>Rows for the songs new to an album opened before, and none for those gone from it, unless changes wait on them.</summary>
    private void MatchRows(IReadOnlyList<Album> albums)
    {
        var byFolder = albums.ToDictionary(a => a.FullFolder, StringComparer.Ordinal);
        foreach (var (folder, rows) in _rowsByFolder.ToList())
        {
            var songs = (byFolder.GetValueOrDefault(folder)?.Songs ?? []).ToDictionary(s => s.Path, StringComparer.Ordinal);
            foreach (var row in rows.Where(r => !songs.ContainsKey(r.Path) && !r.IsChanged).ToList())
            {
                row.PropertyChanged -= OnRowChanged;
                rows.Remove(row);
            }
            var there = rows.Select(r => r.Path).ToHashSet(StringComparer.Ordinal);
            foreach (var song in songs.Values.Where(s => !there.Contains(s.Path)))
            {
                var row = new SongRow(song);
                row.PropertyChanged += OnRowChanged;
                int at = rows.FindIndex(r => StringComparer.OrdinalIgnoreCase.Compare(r.FileName, row.FileName) > 0);
                rows.Insert(at < 0 ? rows.Count : at, row);
            }
        }
    }

    /// <summary>The rows of the files written take the songs as the library has them now.</summary>
    private void TakeWritten(LibraryDatabase database, IReadOnlyList<Album> albums, IReadOnlySet<string>? written)
    {
        if (written is not { Count: > 0 })
            return;
        var now = albums.SelectMany(a => a.Songs).ToDictionary(t => t.Path, StringComparer.Ordinal);
        foreach (var row in _rowsByFolder.Values.SelectMany(r => r).Where(r => written.Contains(r.Path)))
            row.Reset(now.GetValueOrDefault(row.Path) ?? database.FindTrack(row.Path));
    }

    /// <summary>The albums listed again, with what was open opened again.</summary>
    private void ShowAgain(IReadOnlyList<Album> albums, IReadOnlyList<(string From, string To)>? moved = null)
    {
        string? open = _album?.FullFolder;
        bool whole = _whole is not null;
        _album = null;
        _whole = null;
        _albums = albums;
        ShowAlbums();
        if (_listing)
            KeepList(moved);
        else if (whole)
            OpenWhole();
        else if (open is not null && albums.FirstOrDefault(a => a.FullFolder == open) is { } again)
        {
            if (Shown.Contains(again))
                AlbumList.SelectedItem = again;
            else
                Open(again);
        }
    }

    // ───────────── State ─────────────

    /// <summary>What the timer does every two seconds; tests call it, as timers don't run in them.</summary>
    internal void Tick() => Refresh();

    private void Refresh()
    {
        bool gzjamWasOpen = _gzjamOpen;
        _gzjamOpen = _isGZJamOpen();
        if ((Held || _gzjamOpen && (_cleaning || _ripping)) && _stop is { IsCancellationRequested: false } stop)
        {
            _stoppedForGZJam = true;   // never writing a file GZJam might be playing
            stop.Cancel();
        }
        GZJamState.Text = _database is null ? "" : Held ? "GZJam is open: close it to save" : _gzjamOpen ? "GZJam is open" : "GZJam is closed";
        GZJamState.Foreground = this.TryFindResource(Held ? "ChangedBrush" : "MutedBrush", ActualThemeVariant, out var brush) ? brush as Avalonia.Media.IBrush : null;
        bool can = !_busy && WhyNotSave() is null;
        SaveButton.IsEnabled = SaveMenu.IsEnabled = can;
        UndoButton.IsEnabled = UndoMenu.IsEnabled = !_busy && _last is not null;
        bool open = IsOpen && !_busy;
        LookupButton.IsEnabled = LookupMenu.IsEnabled = !_busy && (_album is not null || _listing && _selected.Count > 0);
        TagFields.IsEnabled = !_busy;
        NumberButton.IsEnabled = NumberMenu.IsEnabled = NumbersFromNamesMenu.IsEnabled = open && _selected.Count > 0;
        RenameButton.IsEnabled = RenameMenu.IsEnabled = TagKindsMenu.IsEnabled = CoversMenu.IsEnabled = TrimMenu.IsEnabled = CleanMenu.IsEnabled = GZJamDataMenu.IsEnabled = TrackNumbersMenu.IsEnabled = open && _selected.Count > 0;
        CaseMenu.IsEnabled = ReplaceMenu.IsEnabled = NamesToTagsMenu.IsEnabled = JunkMenu.IsEnabled = open && _selected.Count > 0;
        if (!_here.IsMusic)
            GZJamDataMenu.IsEnabled = false;   // GZJam knows no BPM or hearts for them
        LibraryList.IsEnabled = LibraryKey.IsEnabled = FilesKey.IsEnabled = !_busy;
        PlaceList.IsEnabled = OpenFolderButton.IsEnabled = OpenFolderMenu.IsEnabled = !_busy && _database is not null;
        AddMenu.IsVisible = !_here.IsMusic;
        DuplicatesMenu.IsEnabled = MissingMenu.IsEnabled = !_busy && _here.IsMusic && _database is not null;
        AddMenu.IsEnabled = AddButton.IsEnabled = !_here.IsMusic && open && _selected.Count > 0;
        AddButton.Content = _selected.Count > 0 ? $"Add {Count(_selected.Count, "song")} to my music…" : "Add to my music…";
        RevertMenu.IsEnabled = _changed.Count > 0 || _newCovers.Count > 0;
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
        string pending = changed == 0 && _newCovers.Count == 0 ? ""
            : $"{Count(changed, "song")} changed{(_newCovers.Count > 0 ? $", {Count(_newCovers.Count, "cover")}" : "")}, not saved";
        SummaryText.Text = songs;
        PendingText.Text = pending;
        PendingText.IsVisible = pending.Length > 0;
        SaveText.Text = changed > 0 ? $"SAVE {changed:N0}" : "SAVE";
    }

    /// <summary>
    /// Runs a job that writes into the files, off the window's thread: the status bar says how
    /// far it got, and Stop (or GZJam opening) stops it after the file it's on.
    /// </summary>
    private async Task<T> Writing<T>(string doing, int files, Func<IProgress<int>, CancellationToken, T> job, bool canStop = true,
        string noun = "file", bool always = false, bool changesLibrary = false)
    {
        if (_here.IsMusic || changesLibrary)
            await BackUpFirstAsync();
        using var stop = new CancellationTokenSource();
        bool finished = false;
        _stop = canStop ? stop : null;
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

    private async Task Run(Func<Task> work)
    {
        _busy = true;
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
            case Key.D: _ = OpenCdAsync(); break;
            case Key.E: _ = OpenRecordingAsync(); break;
            case Key.O: _ = ChooseFolderAsync(); break;
            case Key.M: _ = AddToMusicAsync(); break;
            case Key.A when e.Source is not TextBox: SongGrid.SelectAll(); break;
            case Key.F when e.KeyModifiers == KeyModifiers.Control: _ = FindAsync(); break;
            case Key.F5: _ = ReloadAsync(); break;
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
        if (_closingAnyway || !Places.Any(p => p.HasChanges))
            return;
        e.Cancel = true;
        if (await Confirm.ShowAsync(this, "Changes not saved",
                $"{Count(Places.Sum(p => p.Changed.Count), "song")} changed in GZCrate aren't saved. Close and forget them?", "Close without saving"))
        {
            _closingAnyway = true;
            Close();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _stop?.Cancel();
        RecordPane.CloseDown();
        _searching?.Cancel();
        _music.Dispose();
        foreach (var place in _folders)
            place.Dispose();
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
