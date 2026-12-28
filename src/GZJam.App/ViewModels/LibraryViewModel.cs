using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GZJam.Library;

namespace GZJam.App.ViewModels;

/// <summary>The folder tree, search box and search results.</summary>
public sealed partial class LibraryViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan SearchDelay = TimeSpan.FromMilliseconds(120);

    private readonly LibraryDatabase _database;
    private readonly LibraryScanner _scanner;
    private readonly LibraryWatcher _watcher = new();
    private readonly SemaphoreSlim _scanLock = new(1, 1);
    /// <summary>Canceled as GZJam closes: a scan stops between songs, writing no more (#350).</summary>
    private readonly CancellationTokenSource _closing = new();
    /// <summary>The scan reading files and writing to the library, if one is: closing waits for it to stop.</summary>
    private Task? _scanning;
    private CancellationTokenSource? _typingDelay;
    private CancellationTokenSource? _searchCancel;
    private double _nearBpm = LibraryDatabase.DefaultNearBpm;
    private int _searchVersion;
    private bool _suppressSearch;
    private (string RootPath, string Folder)? _pendingSelection;
    private ResultIndex _resultsByPath = ResultIndex.Empty;

    public LibraryViewModel(LibraryDatabase database)
    {
        _database = database;
        _scanner = new LibraryScanner(database);
        _watcher.RootChanged += root => Dispatcher.UIThread.Post(() => _ = ScanAsync(root));
        Roots.CollectionChanged += OnRootsChanged;
    }

    public ObservableCollection<FolderNodeViewModel> Roots { get; } = [];

    /// <summary>A scan added, changed or removed tracks.</summary>
    public event Action? Scanned;

    /// <summary>
    /// A scan found songs renamed or moved (old path, new path), within a music folder or to
    /// another one, so what's holding an old path (the queue, a deck) can follow.
    /// </summary>
    public event Action<IReadOnlyList<(string From, string To)>>? SongsMoved;

    [ObservableProperty]
    public partial FolderNodeViewModel? SelectedFolder { get; set; }


    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    /// <summary>Every playlist, alphabetically, under the folder tree.</summary>
    public ObservableCollection<PlaylistInfo> Playlists { get; } = [];

    /// <summary>The playlist the song list shows, in its order; null for the library (a folder, or all of it).</summary>
    [ObservableProperty]
    public partial PlaylistInfo? SelectedPlaylist { get; set; }

    public bool IsPlaylistOpen => SelectedPlaylist is not null;

    private ServerPlaylistRow? _selectedServerPlaylist;

    /// <summary>
    /// One of a server's playlists open in the song list (#355), chosen in the Playlists panel: its
    /// songs in its order, those not on the computer marked. Null for none.
    /// </summary>
    public ServerPlaylistRow? SelectedServerPlaylist
    {
        get => _selectedServerPlaylist;
        set
        {
            if (Equals(_selectedServerPlaylist, value))
                return;
            _selectedServerPlaylist = value;
            OnPropertyChanged();
            if (value is not null)
            {
                // One thing open at a time: not a playlist of the DJ's, nor a folder, too.
                bool suppressed = _suppressSearch;
                _suppressSearch = true;
                SelectedPlaylist = null;
                SelectedFolder = null;
                Source = LibrarySource.Playlists;   // its column shows it (#423)
                _suppressSearch = suppressed;
            }
            OnPropertyChanged(nameof(SelectedPlaylistRow));
            OnPlaylistShown();
            if (!_suppressSearch)
                RunSearch();
        }
    }

    /// <summary>The open playlist's name, for the bar above the song list ("" if none is open).</summary>
    public string PlaylistName => SelectedPlaylist?.Name ?? "";

    /// <summary>"14 songs · 46:20 · 3 played tonight", or with a search, "3 of 14 songs".</summary>
    public string PlaylistSummary
    {
        get
        {
            if (SelectedPlaylist is not { } playlist)
                return "";
            if (playlist.IsSmart)
                return SmartSummary(playlist);
            int count = playlist.Count;
            string songs = count == 1 ? "1 song" : $"{count} songs";
            if (!string.IsNullOrWhiteSpace(SearchText))
                return $"{Results.Count} of {songs} match";
            if (count == 0)
                return "Empty: drag songs onto its name, or right-click songs › Add to playlist";
            int played = Results.Count(t => t.IsPlayedTonight), missing = Results.Count(t => t.IsMissing);
            return $"{songs} · {Format.Duration(playlist.Length)}" + (played > 0 ? $" · {played} played tonight" : "")
                + (missing > 0 ? $" · {missing} missing" : "");
        }
    }

    /// <summary>Rows can be dragged into a new order: a playlist, shown whole and in its own order.</summary>
    public bool CanReorderPlaylist => IsSongPlaylistOpen && string.IsNullOrWhiteSpace(SearchText) && !IsSorted;

    /// <summary>
    /// Whose sort the song list shows (#376): each playlist its own, and My music, Servers and
    /// Files one each, shared by their folders.
    /// </summary>
    public string SortKey => SelectedPlaylist is { } playlist ? PlaylistSortKey(playlist.Id)
        // The Playlists source with none open shows My music (#423): My music's sort.
        : Source == LibrarySource.Playlists ? nameof(LibrarySource.MyMusic) : Source.ToString();

    /// <summary>A playlist's <see cref="SortKey"/>.</summary>
    public static string PlaylistSortKey(long id) => $"playlist:{id}";

    /// <summary>The song list is sorted by a column, not in its own order.</summary>
    public bool IsSorted => Order is not null;

    /// <summary>
    /// The column the song list is sorted by, or null in its own order: set by the window from
    /// the header the DJ clicks (#376). The songs are put in that order here, a big list on a
    /// worker thread (#368), and the grid shows them as they come.
    /// </summary>
    public AppSettings.ListSort? Order
    {
        get => Volatile.Read(ref _order);
        private set
        {
            if (Equals(_order, value))
                return;
            Volatile.Write(ref _order, value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsSorted));
            OnPropertyChanged(nameof(CanReorderPlaylist));
        }
    }

    private AppSettings.ListSort? _order;
    private int _sortVersion;

    /// <summary>
    /// Sorts the song list by <paramref name="order"/> (null: its own order). Done when the rows
    /// show it; a big list is sorted on a worker thread. A list on its way (a search running)
    /// comes in this order by itself.
    /// </summary>
    public Task SortByAsync(AppSettings.ListSort? order)
    {
        Order = order;
        return SortAgainAsync();
    }

    /// <summary>Puts the list shown in <see cref="Order"/>: a big one on a worker thread.</summary>
    private async Task SortAgainAsync()
    {
        AppSettings.ListSort? order = Order;
        int version = ++_sortVersion;
        IReadOnlyList<Track> results = Results;
        IReadOnlyList<Track> rows = order is null ? results
            : results.Count <= ListOrder.SortHereUpTo ? ListOrder.Sort(results, order)
            : await Task.Run(() => ListOrder.Sort(results, order));
        if (version != _sortVersion || !ReferenceEquals(results, Results))
            return;   // sorted again meanwhile, or another list came, in the order asked for now
        ShowRows(rows);
    }

    /// <summary>
    /// Reads the playlists again (one was made, renamed, deleted or changed), keeping the open one
    /// open. Only the rows that changed are touched, so the list stays where the DJ scrolled it
    /// (#205). The song list is read again only when <paramref name="changed"/> is the open
    /// playlist, so adding to another playlist keeps its search and place.
    /// </summary>
    public void RefreshPlaylists(long? changed = null)
    {
        long? open = SelectedPlaylist?.Id;
        var playlists = _database.GetPlaylists();
        _suppressSearch = true;
        try
        {
            var wanted = playlists.Select(p => p.Id).ToHashSet();
            for (int i = Playlists.Count - 1; i >= 0; i--)
            {
                if (!wanted.Contains(Playlists[i].Id))
                    Playlists.RemoveAt(i);
            }
            for (int i = 0; i < playlists.Count; i++)
            {
                PlaylistInfo playlist = playlists[i];
                int at = IndexOfPlaylist(playlist.Id, from: i);
                if (at < 0)
                {
                    Playlists.Insert(i, playlist);
                    continue;
                }
                if (at != i)
                    Playlists.Move(at, i);   // renamed: its place in the alphabet changed
                if (Playlists[i] != playlist)
                    Playlists[i] = playlist;
            }
            // The panel's rows first, then the open playlist selected again, as it is now: a
            // changed row is a new one, and the panel can only choose a row it has.
            PlaylistFolders = _database.GetPlaylistFolders();
            _playlistFoldersRead = true;
            SyncPlaylistRows();
            SelectedPlaylist = playlists.FirstOrDefault(p => p.Id == open);
        }
        finally
        {
            _suppressSearch = false;
        }
        OnPlaylistShown();
        if (open is not null && (changed == open || SelectedPlaylist is null))
            RunSearch();
    }

    private int IndexOfPlaylist(long id, int from)
    {
        for (int i = from; i < Playlists.Count; i++)
        {
            if (Playlists[i].Id == id)
                return i;
        }
        return -1;
    }

    /// <summary>Opens a playlist in the song list (null: back to the library).</summary>
    public void OpenPlaylist(long? id) =>
        SelectedPlaylist = id is null ? null : Playlists.FirstOrDefault(p => p.Id == id);

    partial void OnSelectedPlaylistChanged(PlaylistInfo? value)
    {
        if (value is not null)
        {
            _selectedServerPlaylist = null;   // one or the other (#355)
            Source = LibrarySource.Playlists;   // its column shows it (#423)
            ShowPlaylistRow(value);   // in a folder that's closed: it opens (#354)
        }
        OnPropertyChanged(nameof(SelectedPlaylistRow));
        if (!_suppressSearch)
        {
            if (value is not null && SelectedFolder is not null)
            {
                // One or the other: a playlist isn't within a folder.
                _suppressSearch = true;
                SelectedFolder = null;
                _suppressSearch = false;
            }
            RunSearch();
        }
        OnPlaylistShown();
    }

    private void OnPlaylistShown()
    {
        OnPropertyChanged(nameof(IsPlaylistOpen));
        OnPropertyChanged(nameof(IsSmartPlaylistOpen));
        OnPropertyChanged(nameof(IsSongPlaylistOpen));
        OnPropertyChanged(nameof(PlaylistName));
        OnPropertyChanged(nameof(PlaylistSummary));
        OnPropertyChanged(nameof(CanReorderPlaylist));
        OnPropertyChanged(nameof(HasScope));
        OnPropertyChanged(nameof(ScopeText));
        OnPropertyChanged(nameof(EmptyMessage));
        OnPropertyChanged(nameof(SelectedSource));
        OnPropertyChanged(nameof(IsServerShowing));
        OnPropertyChanged(nameof(IsFilesShowing));
        OnPropertyChanged(nameof(SortKey));
        OnPropertyChanged(nameof(SearchPlaceholder));
        OnPropertyChanged(nameof(CanFilter));
        OnPropertyChanged(nameof(HasNoRoots));
        OnPropertyChanged(nameof(HasNoResults));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResultSummary), nameof(EmptyMessage), nameof(HasNoResults))]
    public partial IReadOnlyList<Track> Results { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoRoots))]
    public partial bool HasLoaded { get; private set; }

    [ObservableProperty]
    public partial string? ScanStatus { get; private set; }

    [ObservableProperty]
    public partial double ScanPercent { get; private set; }

    /// <summary>My music has no music folder yet: what to do first, in place of the song list.</summary>
    public bool HasNoRoots => HasLoaded && SelectedPlaylist is null && Source == LibrarySource.MyMusic && !Roots.Any(r => r.IsMyMusicFolder);
    public bool HasNoResults => HasLoaded && !HasNoRoots && Results.Count == 0;
    public bool HasScope => SelectedFolder is not null || SelectedPlaylist is not null || SelectedServerPlaylist is not null;
    public string ScopeText => SelectedPlaylist is { } p ? $"in playlist {p.Name}"
        : SelectedServerPlaylist is { } sp ? $"in {sp.FullName} on {sp.ServerName}: songs not on this computer are marked"
        : SelectedFolder is { IsServer: true } s ? $"on {s.DisplayPath}: songs not on this computer are marked"
        : SelectedFolder is { IsFiles: true } files ? $"in {files.DisplayPath}"
        : SelectedFolder is { } f ? $"in {f.DisplayPath} · all subfolders"
        : Source == LibrarySource.Servers ? "Every server"
        : Source == LibrarySource.ITunes ? $"All of {ITunesName}" : "All of My music";
    public string ResultSummary => Results.Count == 1 ? "1 track" : $"{Format.Count(Results.Count)} tracks";

    public string EmptyMessage
    {
        get
        {
            if (FilesMessage() is { } files)
                return files;
            if (SelectedFolder is { IsServer: true } server)
                return ServerProblem ?? (string.IsNullOrWhiteSpace(SearchText)
                    ? $"Nothing added to {server.Name} lately."
                    : $"Nothing on {server.Name} matches \"{SearchText.Trim()}\".");
            if (SelectedPlaylist is { Search: { } search } smart && string.IsNullOrWhiteSpace(SearchText))
                return $"Nothing in {PlaceName(smart.SearchIn)} matches \"{smart.Name}\" right now: {search}";
            if (SelectedPlaylist is { } playlist && string.IsNullOrWhiteSpace(SearchText))
                return $"\"{playlist.Name}\" is empty. Drag songs onto its name, or right-click songs › Add to playlist.";
            if (SelectedPlaylist is null && SelectedFolder is null && Source == LibrarySource.Servers)
                return ServerProblem ?? (string.IsNullOrWhiteSpace(SearchText)
                    ? "Nothing added to your servers lately."
                    : $"Nothing on your servers matches \"{SearchText.Trim()}\".");
            string where = SelectedPlaylist is { } p ? $" in {p.Name}" : SelectedFolder is { } f ? $" in {f.Name}" : "";
            return string.IsNullOrWhiteSpace(SearchText) ? $"No tracks{where}." : $"Nothing matches \"{SearchText.Trim()}\"{where}.";
        }
    }

    /// <summary>When tonight's session began, so its songs can be dimmed; null if nothing's been played yet.</summary>
    public Func<DateTime?> TonightSince { get; set; } = () => null;

    /// <summary>What the song list shows: <see cref="Results"/>, in a collection the grid keeps (#343).</summary>
    public ResultRows ResultRows { get; } = new();

    /// <summary>A list made ready to show: its index and its rows (sorted) made on the thread that read it (#368).</summary>
    private sealed record ReadyList(IReadOnlyList<Track> Results, IReadOnlyList<Track> Rows, AppSettings.ListSort? Order, ResultIndex Index);

    private ReadyList? _ready;

    /// <summary>Makes a list ready to show, in <paramref name="order"/>: on a worker thread for a big list.</summary>
    private static ReadyList Ready(IReadOnlyList<Track> results, AppSettings.ListSort? order, CancellationToken cancel = default) =>
        new(results, order is null ? results : ListOrder.Sort(results, order, cancel), order, ResultIndex.Of(results));

    partial void OnResultsChanged(IReadOnlyList<Track> value)
    {
        if (TonightSince() is { } since)
        {
            foreach (Track track in value)
                track.IsPlayedTonight = track.HistoryLastPlayedUtc >= since;
        }
        ReadyList ready = _ready is { } r && ReferenceEquals(r.Results, value) ? r : Ready(value, null);
        _ready = null;
        _resultsByPath = ready.Index;
        AppSettings.ListSort? order = Order;
        if (Equals(ready.Order, order))
            ShowRows(ready.Rows);
        else if (order is not null && value.Count <= ListOrder.SortHereUpTo)
            ShowRows(ListOrder.Sort(value, order));
        else
        {
            // Sorted again while a big list was read: a moment in the order it came in, then this one.
            ShowRows(ready.Rows);
            _ = SortAgainAsync();
        }
        OnPropertyChanged(nameof(PlaylistSummary));
    }

    /// <summary>The track for a file in the current results, if it's there.</summary>
    public Track? ResultFor(string path) => _resultsByPath.First(path);

    /// <summary>Every row for a file in the current results: more than one in a playlist that has it twice.</summary>
    public IReadOnlyList<Track> ResultsFor(string path) => _resultsByPath.All(path);

    partial void OnSelectedFolderChanged(FolderNodeViewModel? value)
    {
        // Picking a folder by hand overrides a remembered one that hasn't appeared yet.
        if (!_suppressSearch)
            _pendingSelection = null;
        if (value is not null && SelectedPlaylist is not null)
        {
            // A folder: back from the playlist to the library.
            bool suppressed = _suppressSearch;
            _suppressSearch = true;
            SelectedPlaylist = null;
            _suppressSearch = suppressed;
            OnPlaylistShown();
        }
        // A folder of the other source (a server's, from "Also:" or Show in folder tree): its tree.
        if (value is not null)
        {
            Source = SourceOf(value);
            if (_selectedServerPlaylist is not null)
            {
                _selectedServerPlaylist = null;   // a folder in place of a server's playlist (#355)
                OnPropertyChanged(nameof(SelectedServerPlaylist));
                OnPropertyChanged(nameof(SelectedPlaylistRow));
            }
        }
        OnPropertyChanged(nameof(HasScope));
        OnPropertyChanged(nameof(ScopeText));
        OnPropertyChanged(nameof(IsServerShowing));
        OnPropertyChanged(nameof(IsFilesShowing));
        OnPropertyChanged(nameof(SortKey));
        OnPropertyChanged(nameof(SelectedFolderRow));
        OnPropertyChanged(nameof(SelectedSource));
        OnPropertyChanged(nameof(HasNoRoots));
        OnPropertyChanged(nameof(HasNoResults));
        if (!_suppressSearch)
            RunSearch();
    }

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(CanReorderPlaylist));
        OnPropertyChanged(nameof(BpmFilter));
        OnPropertyChanged(nameof(BpmFilterLabel));
        OnPropertyChanged(nameof(HasBpmFilter));
        OnPropertyChanged(nameof(LabelFilter));
        OnPropertyChanged(nameof(LabelFilterLabel));
        OnPropertyChanged(nameof(HasLabelFilter));
        OnPropertyChanged(nameof(HasMoreFilters));
        // Debounce typing: each keystroke restarts the delay, so a fast typist triggers one search.
        _typingDelay?.Cancel();
        if (_suppressSearch)
            return;
        IsSearching = true;
        var delay = _typingDelay = new CancellationTokenSource();
        Task.Delay(SearchDelay, delay.Token).ContinueWith(_ => Dispatcher.UIThread.Post(() =>
        {
            if (!delay.IsCancellationRequested)
                RunSearch();
        }), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
    }

    /// <summary>The BPM filter in the search text (<c>bpm:130-150</c>, <c>~bpm:140</c>), if any.</summary>
    public string? BpmFilter => FindBpmFilters(SearchText).LastOrDefault();

    /// <summary>The BPM button's label: "BPM", or the filter it has set ("BPM 130-150", "BPM ≈140").</summary>
    public string BpmFilterLabel => BpmFilter switch
    {
        null => "BPM",
        var f when f.StartsWith('~') => $"BPM ≈{f[5..]}",
        var f => $"BPM {f[4..]}",
    };

    public bool HasBpmFilter => BpmFilter is not null;

    /// <summary>
    /// Puts a BPM filter in the search text in place of any already there (null: removes it), so
    /// tapping a range and typing one are the same thing.
    /// </summary>
    public void SetBpmFilter(string? filter) => SearchText = ReplaceBpmFilter(SearchText, filter);

    internal static string ReplaceBpmFilter(string text, string? filter) => ReplaceFilter(text, IsBpmFilter, filter);

    /// <summary>Swaps the filters <paramref name="matches"/> picks out of the search text for <paramref name="filter"/> (null: just removes them).</summary>
    private static string ReplaceFilter(string text, Func<string, bool> matches, string? filter)
    {
        var tokens = WithoutFilters(LibraryDatabase.SearchTokens(text).ToList(), matches);
        if (filter is not null)
            tokens.Add(filter);
        return string.Join(' ', tokens);
    }

    /// <summary>
    /// The tokens without those <paramref name="matches"/> picks, each taking the <c>OR</c> that
    /// joined it with it, so what's left isn't joined by mistake (<c>rating:yes OR energy:high
    /// basie</c> without energy is <c>rating:yes basie</c>) and no <c>OR</c> is left behind (#245).
    /// </summary>
    private static List<string> WithoutFilters(List<string> tokens, Func<string, bool> matches)
    {
        const string or = LibraryDatabase.OrWord;
        var kept = new List<string>();
        for (int i = 0; i < tokens.Count; i++)
        {
            if (!matches(tokens[i]))
            {
                if (tokens[i] != or || (kept.Count > 0 && kept[^1] != or))
                    kept.Add(tokens[i]);
                continue;
            }
            if (kept.Count > 0 && kept[^1] == or)
                kept.RemoveAt(kept.Count - 1);   // "a OR this"
            else if (i + 1 < tokens.Count && tokens[i + 1] == or)
                i++;                             // "this OR b"
        }
        if (kept.Count > 0 && kept[^1] == or)
            kept.RemoveAt(kept.Count - 1);
        return kept;
    }

    // ───────────── Label filter ─────────────

    /// <summary>The label being filtered on ("Lindy"), "none" for songs without labels, or null.</summary>
    public string? LabelFilter => LibraryDatabase.SearchTokens(SearchText).Where(IsLabelFilter)
        .Select(t => t[(t.IndexOf(':') + 1)..].Trim('"')).LastOrDefault(v => v.Length > 0);

    /// <summary>The label button's text: "Label", the label it's filtering on, or "Balboa +1" for either of two (#245).</summary>
    public string LabelFilterLabel => LabelFilter switch
    {
        null => "Label",
        var l when l.Equals("none", StringComparison.OrdinalIgnoreCase) => "No label",
        var l when LibraryDatabase.SearchTokens(SearchText).Count(t => IsLabelFilter(t) && !t.EndsWith(':')) is var n and > 1 => $"{l} +{n - 1}",
        var l => l,
    };

    public bool HasLabelFilter => LabelFilter is not null;

    /// <summary>Filters on a label (quoted if it has spaces), "none", or (null) no label filter.</summary>
    public void SetLabelFilter(string? label) => SearchText = ReplaceLabelFilter(SearchText, label);

    internal static string ReplaceLabelFilter(string text, string? label) =>
        ReplaceFilter(text, IsLabelFilter, label is null ? null : label.Contains(' ') ? $"label:\"{label}\"" : $"label:{label}");

    private static bool IsLabelFilter(string token) =>
        token.StartsWith("label:", StringComparison.OrdinalIgnoreCase) || token.StartsWith("labels:", StringComparison.OrdinalIgnoreCase);

    /// <summary>A label was renamed: a search for it follows the new name (else its results may have changed).</summary>
    public void LabelRenamed(string name, string newName)
    {
        ForgetSuggestionValues();
        if (name.Equals(LabelFilter, StringComparison.OrdinalIgnoreCase))
            SetLabelFilter(newName);
        else
            LabelsChanged();
    }

    /// <summary>How far <c>~bpm:</c> reaches either side, as a fraction (Settings › Library).</summary>
    public double NearBpm
    {
        get => _nearBpm;
        set
        {
            if (value == _nearBpm)
                return;
            _nearBpm = value;
            if (FindBpmFilters(SearchText + " " + SelectedPlaylist?.Search).Any(f => f.StartsWith('~')))
                RunSearch();   // the near-BPM search reaches further or less far now
        }
    }

    private string? _venue;

    /// <summary>The venue the DJ is at, where <c>played-here:</c> looks (#457); null for none.</summary>
    public string? Venue
    {
        get => _venue;
        set
        {
            if (value == _venue)
                return;
            _venue = value;
            VenueNightsChanged();
        }
    }

    /// <summary>What was played here may have changed: a search for it runs again.</summary>
    internal void VenueNightsChanged()
    {
        if (FieldFilter("played-here") is not null || OpenSearchHas("played-here"))
            RunSearch();
    }

    /// <summary>
    /// Songs' tags were edited (#129): the songs change in place in the list, staying where they are
    /// (and selected) until the next search; the suggestions are found again. Retitled as a
    /// version of another song, or no longer one (<paramref name="versionKeys"/>, old and new),
    /// they're folded in, or out, at once (#9).
    /// </summary>
    public void TagsEdited(IReadOnlyCollection<string>? versionKeys = null)
    {
        ForgetSuggestionValues();
        if (versionKeys is { Count: > 0 })
            _ = RefoldAsync([.. versionKeys]);
    }

    /// <summary>Labels were added or taken off: a label filter's results may have changed.</summary>
    public void LabelsChanged()
    {
        ForgetSuggestionValues();
        if (HasLabelFilter || OpenSearchHas("label") || OpenSearchHas("labels"))
            RunSearch();
    }

    private static bool IsBpmFilter(string token) =>
        token.StartsWith("bpm:", StringComparison.OrdinalIgnoreCase) || token.StartsWith("~bpm:", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<string> FindBpmFilters(string text) =>
        text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(IsBpmFilter).Select(t => t.ToLowerInvariant());

    /// <summary>The chip's ×: all of the source again, the search kept.</summary>
    [RelayCommand]
    private void ClearScope() => ChooseSource(Source);

    [RelayCommand]
    private void ClearSearch() => SearchText = "";

    // ───────────── Lifecycle ─────────────

    /// <summary>Shows what's already indexed immediately, then rescans every root in the background.</summary>
    /// <param name="source">The source shown last time (null: My music, or Servers if My music has no folder yet).</param>
    public async Task StartAsync(string? selectedRootPath, string? selectedFolder, long? openPlaylist = null, LibrarySource? source = null)
    {
        RefreshTree();
        RefreshPlaylists();
        _suppressSearch = true;
        Source = source ?? (Roots.Any(r => r.IsMyMusicFolder) || !Roots.Any(r => r.IsServer) ? LibrarySource.MyMusic : LibrarySource.Servers);
        if (!Sources.Any(s => s.Kind == Source))
            Source = LibrarySource.MyMusic;
        _suppressSearch = false;
        OnSourceShown();
        if (openPlaylist is not null)
        {
            _suppressSearch = true;
            OpenPlaylist(openPlaylist);
            _suppressSearch = false;
            OnPlaylistShown();
        }
        if (selectedRootPath is not null && SelectedPlaylist is null)
        {
            _pendingSelection = (selectedRootPath, selectedFolder ?? "");
            _suppressSearch = true;
            RestorePendingSelection();
            _suppressSearch = false;
        }
        HasLoaded = true;
        RunSearch("startup");

        foreach (LibraryRoot r in _database.GetRoots())
        {
            _watcher.Watch(r);
            await ScanAsync(r);
        }
    }

    /// <summary>What to remember: the selected folder as (root path, relative folder).</summary>
    public (string? RootPath, string? Folder) GetSelection()
    {
        if (SelectedFolder is not { IsFolder: true } f)
            return (null, null);
        string? rootPath = _database.GetRoots().FirstOrDefault(r => r.Id == f.Node.RootId)?.Path;
        return (rootPath, f.Node.RelativePath);
    }

    public async Task AddRootAsync(string path)
    {
        LibraryRoot root = _database.AddRoot(path);
        RefreshTree();
        _watcher.Watch(root);
        await ScanAsync(root);
    }

    /// <summary>
    /// Work that moves songs' files itself (the downloads folder moving, #290), with no scan
    /// meanwhile: a scan halfway through would take a moved song for one gone.
    /// </summary>
    public async Task<T> WithoutScansAsync<T>(Func<Task<T>> work)
    {
        await _scanLock.WaitAsync();
        try
        {
            return await work();
        }
        finally
        {
            _scanLock.Release();
        }
    }

    /// <summary>Scans a music folder again, and returns once it's done.</summary>
    public async Task ScanRootAsync(long rootId)
    {
        if (_database.GetRoots().FirstOrDefault(r => r.Id == rootId) is { } root)
            await ScanAsync(root);
    }

    /// <summary>GZJam moved these songs' files: the tree and results show them there, and the queue and decks follow.</summary>
    public void FollowMoves(IReadOnlyList<(string From, string To)> moves)
    {
        RefreshTree();
        RunSearch("songs moved");
        if (moves.Count > 0)
            SongsMoved?.Invoke(moves);
    }

    public void RemoveRoot(long rootId)
    {
        _watcher.Unwatch(rootId);
        _database.RemoveRoot(rootId);
        RefreshTree();
        RunSearch("folder removed");
    }

    /// <param name="readAllTags">Read every song's tags again, not only changed files (see <see cref="LibraryScanner.ScanAsync"/>).</param>
    public void RescanRoot(long rootId, bool readAllTags = false)
    {
        if (_database.GetRoots().FirstOrDefault(r => r.Id == rootId) is { } root)
            _ = ScanAsync(root, readAllTags);
    }

    private async Task ScanAsync(LibraryRoot root, bool readAllTags = false)
    {
        await _scanLock.WaitAsync();
        try
        {
            if (_disposed)
                return;   // waited behind a scan that closing stopped (#350)
            bool firstImport = _database.GetFolderCounts().All(c => c.RootId != root.Id);
            Log.Info($"Scanning {root.Path}" + (firstImport ? " (first time)" : "") + (readAllTags ? ", reading every song's tags again" : ""));
            DateTime lastRefresh = DateTime.UtcNow;
            TimeSpan refreshEvery = TimeSpan.FromSeconds(1.5);
            bool found = false;
            var progress = new Progress<ScanProgress>(p =>
            {
                // Reported on the window's thread, a moment later: GZJam may have closed since,
                // and its library with it (#419).
                if (_disposed)
                    return;
                if (!p.Enumerating && !found)
                {
                    found = true;
                    Log.Info($"Scan of {root.Path}: {Format.Count(p.FilesFound)} songs found, {Format.Count(p.FilesToRead)} to read");
                }
                if (p.Enumerating)
                {
                    ScanStatus = $"Looking for music… {Format.Count(p.FilesFound)}";
                    ScanPercent = 0;
                    return;
                }
                if (p.FilesToRead == 0)
                    return;
                ScanStatus = $"Reading tags… {Format.Count(p.FilesRead)} / {Format.Count(p.FilesToRead)}";
                ScanPercent = 100.0 * p.FilesRead / p.FilesToRead;

                // During a first import, let the library fill in as it goes: soon, then every few
                // seconds, since each time reads the whole list again, 60,000 songs for some (#368).
                if (firstImport && DateTime.UtcNow - lastRefresh > refreshEvery)
                {
                    lastRefresh = DateTime.UtcNow;
                    refreshEvery = TimeSpan.FromSeconds(5);
                    RefreshTree();
                    RunSearch("first scan, filling in");
                }
            });

            Task<ScanResult> scanning = _scanner.ScanAsync(root, progress, readAllTags, _closing.Token);
            _scanning = scanning;
            ScanResult result = await scanning;
            if (_disposed)
                return;   // closed while it scanned (#419): nothing left to show it in
            Log.Info($"Scanned {root.Path} in {result.Elapsed.TotalSeconds:0.0} s: {Format.Count(result.Added)} added, " +
                     $"{Format.Count(result.Updated)} updated, {Format.Count(result.Removed)} removed, {Format.Count(result.Moved)} moved, " +
                     $"{Format.Count(result.Unchanged)} unchanged");
            if (result.ChangedAnything)
            {
                RefreshTree();
                // A remembered folder may only exist once its root has been scanned (e.g. a fresh database).
                RestorePendingSelection();
                RunSearch("scan finished");
                if (result.Moves.Count > 0)
                    SongsMoved?.Invoke(result.Moves);
                Scanned?.Invoke();
            }
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
            Log.Info($"Scan of {root.Path} stopped: GZJam is closing");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Couldn't scan {root.Path}", ex);
            ScanStatus = $"Couldn't scan {root.Path}: {ex.Message}";
            await Task.Delay(TimeSpan.FromSeconds(5));
        }
        catch (Exception ex)
        {
            // Never silently: the library may be left showing less than the database holds.
            Log.Error($"Scan of {root.Path} failed", ex);
            ScanStatus = $"Couldn't scan {root.Path}: {ex.Message}";
            await Task.Delay(TimeSpan.FromSeconds(5));
        }
        finally
        {
            ScanStatus = null;
            ScanPercent = 0;
            _scanLock.Release();
        }
    }

    // ───────────── Tree ─────────────

    /// <summary>Rebuilds the tree from the database, keeping expansion and selection.</summary>
    /// <param name="remake">Made again even if only the counts changed: a server's own changes (its playlists kept, say) show on its nodes.</param>
    private void RefreshTree(bool remake = false)
    {
        var expanded = Roots.SelectMany(r => r.SelfAndDescendants()).Where(n => n.IsExpanded).Select(n => n.Key).ToHashSet();
        var selected = SelectedFolder?.Key;
        bool firstBuild = Roots.Count == 0;
        ForgetSuggestionValues();   // the songs, so their artists and genres, may have changed

        var roots = _database.GetRoots();
        _serversRoots = roots.Where(IsServersRoot).Select(r => r.Id).ToHashSet();
        _itunesRoots = ITunesName is null ? [] : roots.Where(r => !_serversRoots.Contains(r.Id) && IsITunesRoot(r)).Select(r => r.Id).ToHashSet();
        MusicFolders = roots.Where(r => !_serversRoots.Contains(r.Id) && !_itunesRoots.Contains(r.Id)).Select(r => r.Path).ToList();
        ITunesFolders = roots.Where(r => _itunesRoots.Contains(r.Id)).Select(r => r.Path).ToList();
        _itunesCount = ITunesName is null ? 0 : _database.CountITunesSongs();
        var tree = FolderTree.Build(roots.Where(r => !_serversRoots.Contains(r.Id)).ToList(), _database.GetFolderCounts(), _itunesRoots);
        Log.Info($"Library tree: {string.Join("; ", tree.Select(r => $"{r.FullPath}, {Format.Count(r.TrackCount)} songs in {r.Children.Count} folders"))}");
        var servers = _serverNodes ??= ServerNodes();
        var files = _fileNodes ??= FileNodes();

        // The same music folders and servers (a scan after a download, a file added): each keeps
        // its place in the tree and takes the new counts, and only one whose folders changed (an
        // album's first song arrived) is made again. Made again, a tree stayed in memory with the
        // rows it had shown (Avalonia keeps them), so a sync, scanning with every song, filled
        // memory with copies of the server's thousands of folders (#286).
        var all = (ITunesListsNode() is { } lists ? tree.Prepend(lists) : tree).Concat(servers).Concat(files).ToList();
        _suppressSearch = true;
        HoldRows();
        if (!firstBuild && !remake && Roots.Count == all.Count && Roots.Zip(all).All(p => SameRoot(p.First.Node, p.Second)))
        {
            bool reselect = false;
            for (int i = 0; i < all.Count; i++)
            {
                if (Roots[i].SameShape(all[i]))
                {
                    Roots[i].Follow(all[i]);
                    continue;
                }
                reselect |= SelectedFolder is { } chosen && chosen.SelfAndAncestors().Contains(Roots[i]);
                Roots[i] = NewRoot(all[i], expanded, firstBuild);
            }
            if (reselect)
                SelectedFolder = selected is { } again ? Find(again.RootId, again.Folder) : null;
        }
        else
        {
            Roots.Clear();
            foreach (FolderNode node in all)
                Roots.Add(NewRoot(node, expanded, firstBuild));
            SelectedFolder = selected is { } key ? Find(key.RootId, key.Folder) : null;
        }
        ReleaseRows();
        _suppressSearch = false;
        RefreshSources();
        OnPropertyChanged(nameof(HasNoRoots));
        OnPropertyChanged(nameof(HasNoResults));
        OnPropertyChanged(nameof(ScopeText));
    }

    private static bool SameRoot(FolderNode a, FolderNode b) =>
        a.RootId == b.RootId && a.FullPath == b.FullPath && a.IsServer == b.IsServer && a.ServerId == b.ServerId && a.Files == b.Files
        && a.IsITunes == b.IsITunes;

    /// <summary>A music folder's or a server's place in the tree, opened as it was.</summary>
    private FolderNodeViewModel NewRoot(FolderNode node, HashSet<(long RootId, string Folder)> expanded, bool firstBuild)
    {
        var vm = new FolderNodeViewModel(this, node, null);
        if (node.ServerId is { } id)
        {
            vm.IsOffline = ServerOffline(id);
            vm.IsSyncing = ServerSyncing(id);
            (vm.IsKeepingWhole, vm.IsKeepWholePaused) = ServerKeepWhole(id);
        }
        foreach (var n in vm.SelfAndDescendants())
            n.IsExpanded = expanded.Contains(n.Key) || (firstBuild && n.IsRoot && n.IsFolder)
                || (n.IsComputer && !_computerShown)   // open the first time it shows, as the DJ left it after
                || (n.IsITunesList && n.Depth == 0 && !_itunesListsShown);
        _computerShown |= vm.IsComputer;
        _itunesListsShown |= vm.IsITunesList;
        return vm;
    }

    private FolderNodeViewModel? Find(long rootId, string folder) =>
        Roots.Where(r => r.Node.RootId == rootId).SelectMany(r => r.SelfAndDescendants()).FirstOrDefault(n => n.Node.RelativePath == folder);

    private void RestorePendingSelection()
    {
        if (_pendingSelection is not { } pending ||
            _database.GetRoots().FirstOrDefault(r => string.Equals(r.Path, pending.RootPath, StringComparison.OrdinalIgnoreCase)) is not { } root ||
            Find(root.Id, pending.Folder) is null)
            return;

        _pendingSelection = null;
        Reveal(root.Id, pending.Folder);
    }

    /// <summary>Selects a folder in the tree, expanding its parents so it's visible.</summary>
    public void Reveal(long rootId, string folder)
    {
        if (Find(rootId, folder) is not { } node)
            return;
        HoldRows();
        for (var p = node.Parent; p is not null; p = p.Parent)
            p.IsExpanded = true;
        ReleaseRows();
        SelectedFolder = node;
    }

    /// <summary>Jumps the tree to a track's own folder and clears the search, showing its album.</summary>
    public void RevealTrack(Track track)
    {
        _suppressSearch = true;
        SearchText = "";
        if (IsServersRootId(track.RootId) && ServerFolderOf(track) is var (serverId, folder))
            Reveal(-serverId, folder);   // a server's song on this computer: under its server (#318)
        else
            Reveal(track.RootId, track.Folder);
        _suppressSearch = false;
        RunSearch();
    }

    // ───────────── Search ─────────────

    /// <summary>Searches again, e.g. after History changed what's been played.</summary>
    public void RefreshResults() => RunSearch();

    /// <summary>
    /// Just before the song list's results are replaced: true when it's the same list again (the
    /// same folder or playlist and search, read again after a scan or a song downloaded), whose
    /// place and selection the window keeps; false for a new one, which starts at the top.
    /// </summary>
    public event Action<bool>? ResultsReplacing;

    private object? _shownKey;

    /// <summary>What the list shows: a list read again for the same one is the same list.</summary>
    private object ResultsKey() => (SelectedPlaylist?.Id, SelectedFolder?.Node.Scope, SelectedFolder?.Node.ServerId,
        SelectedFolder?.Node.RelativePath, SearchText, OnlyHere, Source, (SelectedServerPlaylist?.ServerId, SelectedServerPlaylist?.PlaylistId));

    private void ShowResults(ReadyList ready, object key)
    {
        ResultsReplacing?.Invoke(Equals(key, _shownKey));
        _shownKey = key;
        _ready = ready;
        Results = ready.Results;
    }

    /// <summary>
    /// Shows a list read for search <paramref name="version"/>, made ready on a worker thread if
    /// it's big (#368). False when a newer search came meanwhile: that one shows.
    /// </summary>
    private async Task<bool> ShowResultsAsync(IReadOnlyList<Track> results, object key, int version)
    {
        ReadyList ready = results.Count <= ListOrder.SortHereUpTo ? Ready(results, Order) : await Task.Run(() => Ready(results, Order));
        if (version != _searchVersion)
            return false;
        ShowResults(ready, key);
        return true;
    }

    /// <summary>A search is waiting out the typing delay or running: <see cref="Results"/> is about to change.</summary>
    internal bool IsSearching { get; private set; }

    /// <param name="why">For the log: searches made by GZJam itself (startup, a scan) are logged, typing isn't.</param>
    private void RunSearch(string? why = null)
    {
        IsSearching = true;
        _searchCancel?.Cancel();
        var cancel = _searchCancel = new CancellationTokenSource();
        int version = ++_searchVersion;
        string text = SearchText;
        object key = ResultsKey();
        AlsoOnText = null;
        ServerNote = null;
        if (SelectedServerPlaylist is { } serverPlaylist)
        {
            // A server's playlist from the Playlists panel (#355): as the server's tree opened one.
            _ = RunServerSearchAsync(serverPlaylist.ServerId, FolderNode.ServerPlaylistPath(serverPlaylist.PlaylistId), text, version, key, cancel.Token);
            return;
        }
        if (SelectedPlaylist is null && SelectedFolder is { IsServer: true, Node.ServerId: long serverId })
        {
            _ = RunServerSearchAsync(serverId, SelectedFolder.Node.RelativePath, text, version, key, cancel.Token);
            return;
        }
        if (SelectedPlaylist is null && SelectedFolder is null && Source == LibrarySource.Servers)
        {
            _ = RunServersSearchAsync(text, version, key, cancel.Token);
            return;
        }
        if (SelectedPlaylist is null && Source == LibrarySource.Files)
        {
            _ = RunFilesListAsync(SelectedFolder, text, version, key, cancel.Token);
            return;
        }
        FolderScope? scope = SelectedPlaylist is null ? SelectedFolder?.Node.Scope : null;
        long? playlist = SelectedPlaylist?.Id;
        bool onlyITunes = false;
        if (SelectedPlaylist is null && Source == LibrarySource.ITunes && SelectedFolder is not { IsFolder: true })
        {
            // iTunes or Music (#97): one of its playlists, or all its songs, wherever they are.
            scope = null;
            playlist = SelectedFolder?.Node.PlaylistId;
            onlyITunes = playlist is null;
        }
        double near = NearBpm;
        string? venue = Venue;
        // All of My music: not the servers' downloads, which are theirs (#318), nor iTunes' own folder (#97).
        // A playlist of songs takes no notice of it; a smart one of all My music does (#455).
        IReadOnlyCollection<long>? notIn = scope is null && !onlyITunes ? NotMyMusic : null;

        var started = System.Diagnostics.Stopwatch.StartNew();
        (string Text, int Count)? didYouMean = null;
        Task.Run(() =>
        {
            var found = _database.Search(text, scope, cancel.Token, near, playlist, notIn, onlyITunes, venue);
            if (found.Count == 0)
                didYouMean = DidYouMeanFor(text, scope, cancel.Token, near, playlist, notIn, onlyITunes, venue);
            return Ready(found, Order, cancel.Token);   // the order now: the DJ may have sorted meanwhile
        }, cancel.Token).ContinueWith(t =>
        {
            if (t.IsFaulted && t.Exception?.InnerException is not OperationCanceledException)
                Log.Error($"Search \"{text}\" failed", t.Exception);
            if (why is not null)
                Log.Info(t.IsCompletedSuccessfully
                    ? $"Library list ({why}): {Format.Count(t.Result.Results.Count)} songs in {started.ElapsedMilliseconds} ms" +
                      (version == _searchVersion ? "" : ", replaced by a newer search")
                    : $"Library list ({why}): {(t.IsCanceled ? "canceled by a newer search" : "failed")} after {started.ElapsedMilliseconds} ms");
            if (version == _searchVersion)
                Dispatcher.UIThread.Post(() =>
                {
                    if (version != _searchVersion)
                        return;
                    if (t.IsCompletedSuccessfully)
                    {
                        DidYouMean = didYouMean?.Text;
                        DidYouMeanText = didYouMean is var (better, count)
                            ? $"Did you mean {better}?  {(count == 1 ? "1 song" : $"{Format.Count(count)} songs")}"
                            : null;
                        ShowResults(t.Result, key);
                        if (playlist is null && text.Trim().Length > 1)
                            _ = FindAlsoOnAsync(text, version, cancel.Token);
                    }
                    IsSearching = false;
                });
        }, TaskScheduler.Default);
    }

    // ───────────── Servers in the library (#290) ─────────────

    /// <summary>The servers' places in the tree, after the music folders.</summary>
    public Func<IReadOnlyList<FolderNode>> ServerNodes
    {
        get => _serverNodesSource;
        set
        {
            _serverNodesSource = value;
            _serverNodes = null;   // the tree can be made before the servers are hooked up: never keep their absence
        }
    }

    private Func<IReadOnlyList<FolderNode>> _serverNodesSource = () => [];

    /// <summary>The servers' places as last read: from their song lists, which a scan doesn't change.</summary>
    private IReadOnlyList<FolderNode>? _serverNodes;

    /// <summary>Whether a server can't be reached right now, for its mark in the tree.</summary>
    public Func<long, bool> ServerOffline { get; set; } = _ => false;

    /// <summary>Whether a server's playlist is kept on the computer, for its menu.</summary>
    public Func<long, string, bool> ServerPlaylistKept { get; set; } = (_, _) => false;

    /// <summary>Whether a server is syncing now, for its node.</summary>
    public Func<long, bool> ServerSyncing { get; set; } = _ => false;

    /// <summary>Whether a server is being kept whole in the library (#285), and whether that's paused, for its menu.</summary>
    public Func<long, (bool Keeping, bool Paused)> ServerKeepWhole { get; set; } = _ => (false, false);

    /// <summary>Keeping a whole server started, paused, resumed or stopped: its node's menu.</summary>
    public void SetServerKeepWhole(long serverId, bool keeping, bool paused)
    {
        foreach (FolderNodeViewModel node in Roots.Where(r => r.IsServerItself && r.Node.ServerId == serverId))
        {
            node.IsKeepingWhole = keeping;
            node.IsKeepWholePaused = paused;
        }
    }

    /// <summary>A server started or finished syncing: its node in the tree.</summary>
    public void SetServerSyncing(long serverId, bool syncing)
    {
        foreach (FolderNodeViewModel node in Roots.Where(r => r.IsServerItself && r.Node.ServerId == serverId))
            node.IsSyncing = syncing;
    }

    /// <summary>A server went or came back: its mark in the tree.</summary>
    public void SetServerOffline(long serverId, bool offline)
    {
        foreach (FolderNodeViewModel node in Roots.Where(r => r.IsServerItself && r.Node.ServerId == serverId))
            node.IsOffline = offline;
    }

    /// <summary>
    /// A server's songs, only those on this computer: what can be played tonight. On by itself while
    /// the server can't be reached (and off again when it answers), or by hand.
    /// </summary>
    [ObservableProperty]
    public partial bool OnlyHere { get; set; }

    partial void OnOnlyHereChanged(bool value)
    {
        if (IsServerShowing)
            RunSearch();
    }

    /// <summary>Files, or a folder in it, is showing (not a playlist): its songs have the Added column (#383).</summary>
    public bool IsFilesShowing => SelectedPlaylist is null && Source == LibrarySource.Files;

    /// <summary>The servers, a server or one of its folders, is showing: the "Only on this computer" switch shows.</summary>
    public bool IsServerShowing => SelectedPlaylist is null
        && (SelectedFolder?.IsServer == true || (SelectedFolder is null && Source == LibrarySource.Servers));

    /// <summary>A server's songs for the song list: what was added lately, or a search's.</summary>
    public Func<long, string, string, CancellationToken, Task<ServerBrowse>>? BrowseServer { get; set; }

    /// <summary>Under a library search: a server with songs it finds that aren't here, and what to say.</summary>
    public Func<string, CancellationToken, Task<(long ServerId, string Text)?>>? AlsoOnServers { get; set; }

    /// <summary>Why a server's songs can't be shown, for the empty list; null when they can.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyMessage))]
    public partial string? ServerProblem { get; private set; }

    /// <summary>A word about a server's search: that the library's own filters were left out.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFooter))]
    public partial string? ServerNote { get; private set; }

    /// <summary>"Also: 12 on synology" under a search of My music, "Also: 3 in My music" under one of the servers (#318); null if none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAlsoOn), nameof(HasFooter))]
    public partial string? AlsoOnText { get; private set; }

    public bool HasAlsoOn => AlsoOnText is not null;
    public bool HasFooter => AlsoOnText is not null || ServerNote is not null;

    private long? _alsoOnServer;

    /// <summary>
    /// The servers were added, renamed or removed: the tree again (the downloads folder in My music
    /// or not, with a server or without), and the song list if a server was showing.
    /// </summary>
    public void RefreshServers()
    {
        bool showingServer = SelectedFolder?.IsServer == true;
        var wasServers = _serversRoots;
        _serverNodes = null;   // read again: a scan only reads the music folders again
        RefreshTree(remake: true);
        SyncPlaylistRows();   // their playlists in the Playlists panel too (#355)
        if ((showingServer && SelectedFolder is null) || !wasServers.SetEquals(_serversRoots))
            RunSearch();
    }

    /// <summary>Where the "Also:" line points, with the same search: a server, or My music.</summary>
    [RelayCommand]
    private void ShowAlsoOn()
    {
        if (_alsoInMyMusic)
            ChooseSource(LibrarySource.MyMusic);
        else if (_alsoOnServer is { } id && Roots.FirstOrDefault(r => r.IsServerItself && r.Node.ServerId == id) is { } node)
            SelectedFolder = node;
    }

    private async Task RunServerSearchAsync(long serverId, string folder, string text, int version, object key, CancellationToken cancel)
    {
        if (BrowseServer is null)
            return;
        ServerBrowse found;
        try
        {
            found = await BrowseServer(serverId, folder, text, cancel);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (version != _searchVersion)
            return;
        DidYouMean = null;
        DidYouMeanText = null;
        ServerProblem = found.Problem;
        ServerNote = found.Note;
        if (!await ShowResultsAsync(OnlyHere ? found.Tracks.Where(t => !t.IsOnServerOnly).ToList() : found.Tracks, key, version))
            return;
        IsSearching = false;
        OnPropertyChanged(nameof(EmptyMessage));
    }

    private async Task FindAlsoOnAsync(string text, int version, CancellationToken cancel)
    {
        if (AlsoOnServers is null)
            return;
        var found = await AlsoOnServers(text, cancel);
        if (version != _searchVersion || cancel.IsCancellationRequested)
            return;
        _alsoInMyMusic = false;
        _alsoOnServer = found?.ServerId;
        AlsoOnText = found?.Text;
    }

    /// <summary>GZJam has closed this library: a scan that finishes or reports later leaves it alone (#419).</summary>
    private bool _disposed;

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _typingDelay?.Cancel();
        _searchCancel?.Cancel();
        _watcher.Dispose();
        StopScanning();
    }

    /// <summary>
    /// Stops a scan under way and waits for it, so it writes nothing to the library once it's
    /// closed (#350). It stops between songs, or at the latest after a batch's tags are read and
    /// written; a scan stuck on a slow drive is left after a few seconds rather than keep GZJam open.
    /// </summary>
    private void StopScanning()
    {
        _closing.Cancel();
        if (_scanning is not { IsCompleted: false } scanning)
            return;
        try
        {
            if (!scanning.Wait(ScanStopWait))
                Log.Info($"The library scan didn't stop within {ScanStopWait.TotalSeconds:0} s of closing");
        }
        catch (AggregateException) { /* stopped, or failed: either way it's done */ }
    }

    private static readonly TimeSpan ScanStopWait = TimeSpan.FromSeconds(5);
}
