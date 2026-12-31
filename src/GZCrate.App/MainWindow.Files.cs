using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using GZJam.Library;
using Microsoft.Data.Sqlite;

namespace GZCrate.App;

/// <summary>
/// Files (#547): any folder on the computer, in the music or not, and its songs. One in GZJam's library is
/// marked ♪ and the library follows its file; of the others only the file changes. They're the same
/// rows as in Library, so a change not saved is on its song in both.
/// </summary>
public partial class MainWindow
{
    private readonly FilesTree _tree = new();
    private readonly FolderSongs _folderSongs = new();
    private IReadOnlyList<string> _musicFolders = [];
    private string? _folder;   // the folder listed, or last listed
    private bool _folderInMusic;
    private FilesItem? _folderItem;   // its line in the tree
    private bool _choosingFolder;
    private string _foldersFile = "";
    private readonly int[] _nameColumn = [-1, 3];   // where the file names are, in Library and in Files

    /// <summary>Where the folder open last is kept (tests use their own); set, Files opens there.</summary>
    internal string FoldersFile
    {
        get => _foldersFile;
        set
        {
            _foldersFile = value;
            var kept = KeptSettings.Load<FolderSettings>(value);
            _folder = kept.Folder.Length > 0 ? kept.Folder : null;
            BelowKey.IsChecked = kept.Below;
        }
    }

    /// <summary>The folders in Files (tests give it a computer of their own).</summary>
    internal FilesTree Tree => _tree;

    /// <summary>The folder listed in Files; null in Library.</summary>
    internal string? FolderOpen => _files ? _folder : null;

    private bool Below => BelowKey.IsChecked == true;

    private void SetUpFiles()
    {
        FolderList.ItemsSource = _tree.Items;
        FolderList.ContainerPrepared += (_, e) =>
        {
            // A heading isn't a folder: it can't be chosen, by the arrow keys either.
            bool heading = e.Index < _tree.Items.Count && _tree.Items[e.Index].IsHeading;
            (e.Container.IsHitTestVisible, e.Container.Focusable) = (!heading, !heading);
        };
        FolderList.SelectionChanged += (_, _) =>
        {
            if (_choosingFolder || FolderList.SelectedItem is not FilesItem item)
                return;
            FolderList.ScrollIntoView(item);   // it doesn't by itself (#583)
            Choose(item);
        };
        FolderList.AddHandler(Button.ClickEvent, async (_, e) =>
        {
            if (e.Source is Button { DataContext: FilesItem item })
                await FoldAsync(item, !item.IsExpanded);
        });
        FolderList.DoubleTapped += async (_, e) =>
        {
            if (OnName(e) is { CanOpen: true } item)
                await FoldAsync(item, !item.IsExpanded);
        };
        // Clicked again, a folder is read again: more songs arrived.
        FolderList.AddHandler(TappedEvent, (_, e) =>
        {
            if (OnName(e) is { } item && ReferenceEquals(item, _folderItem) && !_justChosen && !_busy)
                Listed = ListFolderAsync([]);
            _justChosen = false;
        });
        FolderList.AddHandler(KeyDownEvent, OnFolderKey, RoutingStrategies.Tunnel);   // before the list moves to another line
        FolderBar.SizeChanged += (_, e) =>
        {
            // In a narrow window the count goes under the folder, which would have no room beside it.
            bool narrow = e.NewSize.Width < 480;
            DockPanel.SetDock(FolderFound, narrow ? Dock.Bottom : Dock.Right);
            FolderFound.Margin = new Avalonia.Thickness(narrow ? 0 : 12, 0, 0, 0);
        };
        BelowKey.Click += (_, _) =>
        {
            if (_files && _folder is not null)
                Listed = ListFolderAsync();
        };
        OpenFolderButton.Click += async (_, _) => await PickFolderAsync();
        OpenFolderMenu.Click += async (_, _) => await PickFolderAsync();
    }

    private bool _justChosen;

    /// <summary>The folder tapped, unless it was on its arrow.</summary>
    private static FilesItem? OnName(RoutedEventArgs e) =>
        e.Source is Control { DataContext: FilesItem item } at && at.FindAncestorOfType<Button>(includeSelf: true) is null ? item : null;

    /// <summary>GZJam has no library yet: Files works all the same, and Library waits for it.</summary>
    private async Task ShowFilesAloneAsync()
    {
        _own = new OwnLibrary();
        _store = _own.Database;
        Message.IsVisible = false;
        Editor.IsVisible = true;
        LibraryKey.IsEnabled = false;
        ToolTip.SetTip(LibraryKey, Status?.Detail);
        ShowRecording();
        await GoToFilesAsync();
    }

    // ───────────── The tree ─────────────

    /// <summary>Files, where it was left.</summary>
    internal Task GoToFilesAsync() => GoToFilesAsync(_folder, asked: false);

    /// <summary>Goes to a folder in Files, wherever it is: chosen, dragged in, or kept from last time.</summary>
    internal Task OpenFolderAsync(string folder) => GoToFilesAsync(Path.GetFullPath(folder), asked: true);

    private async Task GoToFilesAsync(string? folder, bool asked)
    {
        if (_busy || _store is null || !Editor.IsVisible)
        {
            ShowKeys();
            return;
        }
        CloseCd();
        CloseRecording();
        if (!_files)
        {
            CloseAlbums();
            _files = true;
            ShowNamesColumn();
            StatusText.Text = SaveDoes;
        }
        ShowLeft();
        Refresh();
        _musicFolders = _database?.GetRoots().Select(r => r.Path).ToList() ?? [];
        await _tree.LoadAsync(_musicFolders);
        if (folder is null || !_files)
        {
            ShowFolderBars();
            return;
        }
        bool there = await Task.Run(() => Directory.Exists(folder));
        if (!there && asked)
        {
            StatusText.Text = $"{folder} isn't there.";
            return;
        }
        var item = there ? await _tree.ShowAsync(folder) : null;
        if (!_files || _busy)
            return;
        TakeFolder(item?.Path ?? folder, item);
        ShowFolderChosen(scroll: true);
        await (Listed = ListFolderAsync());
    }

    private async Task PickFolderAsync()
    {
        if (_store is null || _busy)
            return;
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Go to a folder" });
        if (picked is [var folder, ..] && folder.TryGetLocalPath() is { } path)
            await OpenFolderAsync(path);
    }

    private void Choose(FilesItem item)
    {
        if (item.IsHeading || _busy)
        {
            ShowFolderChosen();
            return;
        }
        if (item.Kind == FilesItemKind.Drive)
            BelowKey.IsChecked = false;   // never a whole drive by a click
        _justChosen = true;
        TakeFolder(item.Path, item);
        Listed = ListFolderAsync();
    }

    private void TakeFolder(string folder, FilesItem? item)
    {
        if (_folderItem is not null)
            _folderItem.Count = null;
        (_folder, _folderItem) = (folder, item);
        _folderInMusic = _musicFolders.Any(m => FileSources.IsIn(folder, m));
    }

    private async Task FoldAsync(FilesItem item, bool open)
    {
        if (open)
            await _tree.OpenAsync(item);
        else
            _tree.Close(item);
        ShowFolderChosen();
    }

    /// <summary>The arrow keys as in any tree: right opens a folder, then goes into it; left closes it, then goes out.</summary>
    private async void OnFolderKey(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || FolderList.SelectedItem is not FilesItem item || e.Key is not (Key.Left or Key.Right))
            return;
        e.Handled = true;
        if (e.Key == Key.Right && item is { CanOpen: true, IsExpanded: false } || e.Key == Key.Left && item.IsExpanded)
            await FoldAsync(item, e.Key == Key.Right);
        else if ((e.Key == Key.Right ? _tree.FirstIn(item) : item.Parent) is { } to)
        {
            FolderList.SelectedItem = to;
            FolderList.ScrollIntoView(to);
            FolderList.ContainerFromItem(to)?.Focus();
        }
    }

    /// <summary>The bar beside the folder listed; none while the folder it's in is closed.</summary>
    private void ShowFolderChosen(bool scroll = false)
    {
        if (_folderItem is null || !_tree.Items.Contains(_folderItem))
            _folderItem = _folder is { } folder ? _tree.Items.FirstOrDefault(i => i.IsFolder && i.Path == folder) : null;
        _choosingFolder = true;
        FolderList.SelectedItem = _folderItem;
        if (scroll && _folderItem is not null)
            FolderList.ScrollIntoView(_folderItem);
        _choosingFolder = false;
    }

    /// <summary>A stick put in or pulled out: the tree shows it, and the folder listed when it was on it.</summary>
    internal async Task CheckSticksAsync()
    {
        if (!_files || _busy)
            return;
        var changed = await _tree.CheckSticksAsync();
        if (changed.Count == 0 || !_files || _busy)
            return;
        if (_folder is { } folder && changed.Any(s => FileSources.IsIn(folder, s)))
            await GoToFilesAsync();
        else
            ShowFolderChosen();
    }

    // ───────────── The folder's songs ─────────────

    /// <summary>
    /// Lists the folder's songs, none selected, as in Library's Songs. After a job (<paramref name="moved"/>),
    /// the songs selected still are, where they are now.
    /// </summary>
    private async Task ListFolderAsync(IReadOnlyList<(string From, string To)>? moved = null)
    {
        _searching?.Cancel();
        if (_folder is not { } folder || _store is null)
            return;
        var stop = (_searching = new CancellationTokenSource()).Token;
        bool below = Below, done = false;
        if (moved is null)
            ShowList([], sorted: _listing);
        _listing = true;
        FolderText.Text = folder;
        ToolTip.SetTip(FolderText, folder);
        FolderFound.Text = below ? "Looking…" : "";
        ShowFolderBars();
        ShowAlbumPane();
        Refresh();
        var progress = new Progress<(int Read, int Of)>(p =>
        {
            if (!done && !stop.IsCancellationRequested)
                FolderFound.Text = $"Reading: {p.Read:N0} of {p.Of:N0} songs…";
        });
        var library = _database;
        IReadOnlyList<(Track Song, bool InLibrary)>? songs;
        try
        {
            songs = await Task.Run(() => _folderSongs.List(library, folder, below, progress, stop), stop);
        }
        catch (OperationCanceledException)
        {
            return;   // another folder was chosen
        }
        catch (SqliteException e)
        {
            StatusText.Text = $"The folder couldn't be read: {e.Message.TrimEnd('.')}.";
            return;
        }
        finally
        {
            done = true;
        }
        if (stop.IsCancellationRequested)
            return;
        var to = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (from, now) in moved ?? [])
            to[from] = now;
        var chosen = moved is null ? null : _selected.Select(r => to.GetValueOrDefault(r.Path, r.Path)).ToHashSet(StringComparer.Ordinal);
        ShowList(songs?.Select(s => RowOf(s.Song, s.InLibrary)).ToList() ?? [], sorted: true, chosen);
        int known = songs?.Count(s => s.InLibrary) ?? 0;
        FolderFound.Text = songs is null ? "It isn't there now"
            : songs.Count == 0 ? (below ? "No songs in it" : "No songs right in it")
            : known == 0 || _database is null ? Count(songs.Count, "song")
            : known == songs.Count ? $"{Count(known, "song")}, {(known == 1 ? "" : "all ")}in GZJam's library"
            : $"{known:N0} of {songs.Count:N0} in GZJam's library";
        if (_folderItem is not null)
            _folderItem.Count = songs is { Count: > 0 } ? songs.Count : null;
        ShowFolderChosen();
        ShowFolderBars();
        Refresh();
    }

    /// <summary>The bars over a folder's songs, and what to do when there are none to show.</summary>
    private void ShowFolderBars()
    {
        bool here = SongPane.IsVisible && _files, open = here && _listing;
        FolderBar.IsVisible = open;
        AddBar.IsVisible = open && _musicFolders.Count > 0 && !_folderInMusic;
        Column("♪").IsVisible = _files && _database is not null;
        FolderHint.IsVisible = here && !_listing;
        FolderHint.Text = "Choose a folder on the left to list its songs, or drag one here."
            + (_database is null ? "\n\nGZJam hasn't made its library yet, so here you change the files alone." : "");
    }

    private DataGridColumn Column(string header) => SongGrid.Columns.First(c => c.Header as string == header);

    /// <summary>The file names come first in Files, where a song may have no other name; each has its own place for them.</summary>
    private void ShowNamesColumn()
    {
        var names = Column("File name");
        _nameColumn[_files ? 0 : 1] = names.DisplayIndex;
        names.DisplayIndex = Math.Min(_nameColumn[_files ? 1 : 0], SongGrid.Columns.Count - 1);
    }

    /// <summary>Library, a CD or a recording is opened instead.</summary>
    private void LeaveFiles()
    {
        if (!_files)
            return;
        CloseList();
        SongGrid.ItemsSource = _songs = null;
        _files = false;
        ShowNamesColumn();
        KeepFolder();
        StatusText.Text = SaveDoes;
    }

    private void KeepFolder()
    {
        if (_foldersFile.Length > 0 && _folder is { } folder)
            KeptSettings.Save(new FolderSettings { Folder = folder, Below = Below }, _foldersFile);
    }
}
