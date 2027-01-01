using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using GZJam.Library;

namespace GZCrate.App;

/// <summary>
/// Moving songs and folders (#564): dragged in Files, or with Move to… from any list, onto a folder.
/// It says what will happen first, the covers and lyrics go along, GZJam's library follows every
/// song, and Undo puts it all back. In Files, folders are made and renamed too.
/// </summary>
public partial class MainWindow
{
    private const string ServersFolder = "GZJam keeps the songs from your server there, and looks after that folder itself.";

    private string _moveSettingsFile = "";
    private bool _askMove = true;
    private string? _lastInto;   // where songs were moved last: the next are often for there too
    private FilesItem? _menuFolder;   // the folder the menu is for

    /// <summary>Where <i>Ask before moving</i> is kept (tests use their own); set, it's read.</summary>
    internal string MoveSettingsFile
    {
        get => _moveSettingsFile;
        set
        {
            _moveSettingsFile = value;
            AskMoveMenu.IsChecked = _askMove = KeptSettings.Load<MoveSettings>(value).Ask;
        }
    }

    /// <summary>Asks before a move; tests answer it themselves.</summary>
    internal Func<MoveQuestion, Task<MoveAnswer>> AskMove { get; set; }

    /// <summary>Shows Move to; tests answer it themselves.</summary>
    internal Func<MoveToWindow, Task<string?>> ShowMoveTo { get; set; }

    /// <summary>Asks for a folder's name; tests answer it themselves.</summary>
    internal Func<Window, Task<string?>> AskName { get; set; }

    private void SetUpMoving()
    {
        MoveMenu.Click += async (_, _) => await MoveToAsync();
        MoveSongsButton.Click += async (_, _) => await MoveToAsync();
        AskMoveMenu.IsChecked = _askMove;
        AskMoveMenu.Click += (_, _) => AskBeforeMoving(AskMoveMenu.IsChecked);
        NewFolderButton.Click += async (_, _) => await NewFolderAsync(_folderItem);
        RenameFolderButton.Click += async (_, _) => await RenameFolderAsync(_folderItem);
        MoveFolderButton.Click += async (_, _) => await MoveFolderAsync(_folderItem?.Path);

        SongsMoveItem.Click += async (_, _) => await MoveToAsync();
        SongsShowItem.Click += async (_, _) => await ShowInFilesAsync();
        SongsRenameItem.Click += async (_, _) => await RenameAsync();
        SongsLookupItem.Click += async (_, _) => await LookUpAsync();
        SongsTrimItem.Click += async (_, _) => await TrimAsync();
        SongMenu.Opening += (_, e) =>
        {
            e.Cancel = _busy || _selected.Count == 0;
            SongsShowItem.IsVisible = !_files || Below;
            SongsLookupItem.IsEnabled = LookupMenu.IsEnabled;
        };
        AlbumMoveItem.Click += async (_, _) => await MoveToAsync();
        AlbumShowItem.Click += async (_, _) => await ShowInFilesAsync();
        AlbumMenu.Opening += (_, e) => e.Cancel = _busy || _album is null || _selected.Count == 0;
        FolderNewItem.Click += async (_, _) => await NewFolderAsync(_menuFolder);
        FolderRenameItem.Click += async (_, _) => await RenameFolderAsync(_menuFolder);
        FolderMoveItem.Click += async (_, _) => await MoveFolderAsync(_menuFolder?.Path);
        FolderList.AddHandler(ContextRequestedEvent, (sender, e) =>
        {
            if (!e.TryGetPosition(FolderList, out _))
                _menuFolder = _folderItem;   // from the keyboard
        }, RoutingStrategies.Tunnel);
        FolderMenu.Opening += (_, e) => e.Cancel = _busy || _menuFolder is not { IsFolder: true };
    }

    private void AskBeforeMoving(bool ask)
    {
        AskMoveMenu.IsChecked = _askMove = ask;
        if (_moveSettingsFile.Length > 0)
            KeptSettings.Save(new MoveSettings { Ask = ask }, _moveSettingsFile);
    }

    // ───────────── What can go where ─────────────

    private IReadOnlyList<LibraryRoot> Roots => _database?.GetRoots() ?? [];

    private static bool InMusic(string path, IReadOnlyList<LibraryRoot> roots) => roots.Any(r => FileSources.IsIn(path, r.Path));

    /// <summary>The folder GZJam downloads a server's songs to: its own setting, or where it starts out.</summary>
    private string ServerDownloadsFolder()
    {
        try
        {
            using var settings = JsonDocument.Parse(File.ReadAllText(SettingsFile));
            if (settings.RootElement.ValueKind == JsonValueKind.Object && settings.RootElement.TryGetProperty("ServerDownloadsFolder", out var folder)
                && folder.ValueKind == JsonValueKind.String && folder.GetString() is { Length: > 0 } chosen)
                return chosen;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // No settings yet, or not readable: as GZJam starts out.
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "GZJam from servers");
    }

    /// <summary>Why songs can't go into a folder, told without reading the drive; null: they can.</summary>
    private Func<string, string?> WhyNotSongs(IReadOnlyList<SongRow> songs)
    {
        var (roots, servers) = (Roots, ServerDownloadsFolder());
        var folders = songs.Select(s => s.Folder).Distinct(StringComparer.Ordinal).ToList();
        bool fromMusic = songs.Any(s => s.InLibrary || InMusic(s.Path, roots));
        return into => folders is [var one] && Folders.Same(one, into) ? $"{(songs.Count == 1 ? "It's" : "They're")} in there already."
            : FileSources.IsIn(into, servers) ? ServersFolder
            : LibraryCame || _gzjamOpen && (fromMusic || InMusic(into, roots)) ? WhyHeld("move songs")
            : null;
    }

    /// <summary>Why a folder can't go into another, told without reading the drive; null: it can.</summary>
    private Func<string, string?> WhyNotFolder(string folder)
    {
        var (roots, servers) = (Roots, ServerDownloadsFolder());
        bool fromMusic = InMusic(folder, roots);
        return into => WhyNotTouch(folder, into, roots, servers)
            ?? (LibraryCame || _gzjamOpen && (fromMusic || InMusic(into, roots)) ? WhyHeld("move songs") : null);
    }

    private static string? WhyNotTouch(string folder, string? into, IReadOnlyList<LibraryRoot> roots, string servers) =>
        FolderMove.WhyNot(folder, into, roots)
            ?? (FileSources.IsIn(folder, servers) || FileSources.IsIn(servers, folder) || into is not null && FileSources.IsIn(into, servers) ? ServersFolder : null);

    // ───────────── Songs ─────────────

    /// <summary>Move to…: the album open, folder and all, when all of it is selected; else the songs selected.</summary>
    internal Task MoveToAsync()
    {
        return WholeAlbum() is { } folder ? MoveFolderAsync(folder) : MoveSongsAsync(Picked());
    }

    /// <summary>The folder of the album open, when all of the album is selected and the folder is its own; else null.</summary>
    private string? WholeAlbum() =>
        _album is { IsMixed: false } album && _selected.Count == Songs.Count && _selected.Count > 0
            && !_albums.Any(a => a != album && FileSources.IsIn(a.FullFolder, album.FullFolder))
            && WhyNotTouch(album.FullFolder, null, Roots, ServerDownloadsFolder()) is null ? album.FullFolder : null;

    /// <summary>
    /// These songs into a folder: the one they were dropped on, or one to choose. <paramref name="settled"/>: the
    /// DJ chose it before, for a number key, so only a move with something to know is asked about.
    /// </summary>
    internal Task MoveSongsAsync(IReadOnlyList<SongRow> songs, string? into = null, bool settled = false)
    {
        if (_store is not { } store || _busy || songs.Count == 0)
            return Task.CompletedTask;
        if (Held(songs))
        {
            StatusText.Text = WhyHeld("move songs");
            return Task.CompletedTask;
        }
        return Working = Run(async () =>
        {
            var whyNot = WhyNotSongs(songs);
            bool chosen = into is null || settled;
            into ??= await ShowMoveTo(MoveTo($"Move {These(songs)} to", _lastInto ?? songs[0].Folder, whyNot));
            if (into is null)
                return;
            into = Path.TrimEndingDirectorySeparator(into);
            if (whyNot(into) is { } why)
            {
                StatusText.Text = why;
                return;
            }
            var roots = Roots;
            var plan = await Task.Run(() => FileRename.PlanInto(songs, into, ServerDownloads(store.Library)));
            var going = plan.Where(s => s.Moves).ToList();
            string there = FolderNames.Shown(into, PathsOf(roots));
            if (going.Count == 0)
            {
                StatusText.Text = plan.FirstOrDefault(s => s.Why is not null) is { } stays ? $"No songs moved: {(plan.Count == 1 ? "it's" : "they're")} {stays.Why}." : $"They're in {there} already.";
                return;
            }
            bool music = InMusic(into, roots), within = music && going.All(s => InMusic(s.Now, roots));
            if (!await AgreedAsync(AboutSongs(going, plan, into, there, roots), within, chosen))
                return;
            if (await WhyNotNowAsync(songs, "move songs") is { } held)
            {
                StatusText.Text = held;
                return;
            }
            if (whyNot(into) is { } now)
            {
                StatusText.Text = now;   // GZJam opened meanwhile
                return;
            }
            if (await KnownToGZJamAsync(going.Select(s => s.Now).ToList()) is { } known)
            {
                StatusText.Text = known;
                return;
            }
            await StopListingAsync();
            // The folder listed stays when its last song goes: it may be where songs come in. Others left empty go.
            var kept = _files && _folder is { } here ? [.. roots, new LibraryRoot(-1, here)] : roots;
            var move = await Writing("Moving", going.Count, (progress, stop) => InBackground(() => FileRename.Run(store, plan, kept, progress, stop)), noun: "song",
                onLibrary: music || going.Any(s => s.Song.InLibrary || InMusic(s.Now, roots)));
            if (move.Done.Count > 0)
            {
                (_last, _lastInto) = (move, into);
                await AfterFilesMovedAsync(move.Done, stay: true);
            }
            else
                await ListAgainAsync();
            StatusText.Text = (move.Done.Count == 0 ? "No songs moved." : $"Moved {Count(move.Done.Count, "song")} to {there}.")
                + Failed([.. move.NotRenamed, .. plan.Where(s => s.Why is not null).Select(s => (s.Now, s.Why!))]) + WentAlong(move) + StoppedText(move.Stopped);
        });
    }

    private static IReadOnlyList<string> PathsOf(IReadOnlyList<LibraryRoot> roots) => roots.Select(r => r.Path).ToList();

    private static string These(IReadOnlyList<SongRow> songs) => songs is [var one] ? $"“{one.Title ?? one.FileName}”" : Count(songs.Count, "song");

    private MoveToWindow MoveTo(string what, string? start, Func<string, string?> whyNot)
    {
        // Library is about the music; from Files, anywhere Files goes.
        var tree = _files ? new FilesTree { Places = _tree.Places, Sticks = _tree.Sticks } : new FilesTree { Places = () => [], Sticks = () => [] };
        return new MoveToWindow(what, PathsOf(Roots), tree, start, whyNot);
    }

    /// <summary>
    /// What the DJ is told, and their yes. Not asked again when the folder was just chosen in a
    /// window, or for moves inside the music when they said so; always when there's something to know.
    /// </summary>
    private async Task<bool> AgreedAsync(MoveQuestion question, bool within, bool chosen)
    {
        if (question.Warning.Length == 0 && (chosen || within && !_askMove))
            return true;
        var answer = await AskMove(question with { CanSkip = within && question.Warning.Length == 0 });
        if (answer is { Yes: true, DontAsk: true })
            AskBeforeMoving(false);
        return answer.Yes;
    }

    private static MoveQuestion AboutSongs(IReadOnlyList<RenameStep> going, IReadOnlyList<RenameStep> plan, string into, string there, IReadOnlyList<LibraryRoot> roots)
    {
        var from = going.Select(s => s.Song.Folder).Distinct(StringComparer.Ordinal).ToList();
        int known = going.Count(s => s.Song.InLibrary), numbered = going.Count(s => Path.GetFileName(s.To) != s.Song.FileName),
            stay = plan.Count(s => s.Why is not null);
        bool music = InMusic(into, roots);
        var about = new List<string> { from is [var one] ? $"From {one}" : $"From {Count(from.Count, "folder")}" };
        if (known > 0)
            about.Add($"Hearts, cues, plays and playlists go with {(going.Count == 1 ? "it" : "them")}.");
        if (music && going.Any(s => !InMusic(s.Now, roots)))
            about.Add($"{(going.Count == 1 ? "It joins" : "They join")} GZJam's library.");
        var warnings = new List<string>();
        if (from.Count > 10)
            warnings.Add($"They come out of {Count(from.Count, "different folder")}.");
        if (numbered > 0)
            warnings.Add(Taken(numbered));
        if (known > 0 && !music)
            warnings.Add(Leaving(known));
        if (stay > 0)
            warnings.Add($"{Count(stay, "song")} {(stay == 1 ? "stays: it's" : "stay: they're")} from your server, so GZJam looks after {(stay == 1 ? "it" : "them")}.");
        return new MoveQuestion($"Move {These(going.Select(s => s.Song).ToList())} to {there}?", string.Join("\n", about), string.Join(" ", warnings), false);
    }

    private static string Taken(int numbered) => numbered == 1 ? "1 song has a name that's taken there, and gets a (2)." : $"{numbered:N0} songs have names that are taken there, and get a (2).";

    private static string Leaving(int known) => $"That's outside your music folders, so {(known == 1 ? "1 song leaves" : $"{known:N0} songs leave")} GZJam's library.";

    // ───────────── Folders ─────────────

    /// <summary>A folder and everything in it into another: the one it was dropped on, or one to choose.</summary>
    internal Task MoveFolderAsync(string? folder, string? into = null)
    {
        if (_store is null || _busy || folder is null || !MayChange(folder))
            return Task.CompletedTask;
        folder = Path.TrimEndingDirectorySeparator(folder);
        return Working = Run(async () =>
        {
            var whyNot = WhyNotFolder(folder);
            string name = Path.GetFileName(folder);
            bool chosen = into is null;
            into ??= await ShowMoveTo(MoveTo($"Move the folder {name} to", Path.GetDirectoryName(folder), whyNot));
            if (into is null)
                return;
            if (whyNot(into) is { } why)
            {
                StatusText.Text = why;
                return;
            }
            string there = FolderNames.Shown(into, PathsOf(Roots));
            await MoveFolderAsync(folder, Path.Combine(into, name), plan => AboutFolder(plan, name, there), chosen, whyNot: () => whyNot(into),
                move => $"Moved the folder {name} into {there}{(move.Done.Count > 0 ? $": {Count(move.Done.Count, "song")}" : "")}.");
        });
    }

    /// <summary>A folder's new name, typed in a small window.</summary>
    internal Task RenameFolderAsync(FilesItem? item)
    {
        if (_store is null || _busy || item is not { IsFolder: true } || !MayChange(item.Path))
            return Task.CompletedTask;
        string folder = Path.TrimEndingDirectorySeparator(item.Path), above = Path.GetDirectoryName(folder)!, name = Path.GetFileName(folder);
        return Working = Run(async () =>
        {
            var window = MoveDialogs.Name($"Rename the folder {name}", name, "Rename", now =>
                Path.Combine(above, now) is var to && Path.Exists(to) && !Folders.Same(to, folder) ? "That name is taken there." : null);
            if (await AskName(window) is not { Length: > 0 } wanted || wanted == name)
                return;
            string? WhyNow() => LibraryCame || _gzjamOpen && InMusic(folder, Roots) ? WhyHeld("rename the folder") : null;
            if (Path.Combine(above, wanted) is var taken && Path.Exists(taken) && !Folders.Same(taken, folder))
            {
                StatusText.Text = $"“{wanted}” is taken there.";
                return;
            }
            await MoveFolderAsync(folder, Path.Combine(above, wanted), null, chosen: true, WhyNow, _ => $"Renamed the folder {name} to {wanted}.");
        });
    }

    /// <summary>Said, and false, when a folder has to stay as it is, wherever it would go.</summary>
    private bool MayChange(string folder, string what = "move or rename a folder in your music")
    {
        var roots = Roots;
        string? why = WhyNotTouch(folder, null, roots, ServerDownloadsFolder())
            ?? (LibraryCame || _gzjamOpen && InMusic(folder, roots) ? WhyHeld(what) : null);
        if (why is not null)
            StatusText.Text = why;
        return why is null;
    }

    private async Task MoveFolderAsync(string folder, string to, Func<FolderPlan, MoveQuestion>? about, bool chosen, Func<string?> whyNot, Func<FolderMove, string> said)
    {
        if (_store is not { } store)
            return;
        StatusText.Text = "Looking at what's in the folder…";
        var plan = await Task.Run(() => FolderMove.Plan(store, folder, to, ServerDownloads(store.Library)));
        if (plan.WhyNot is { } why)
        {
            StatusText.Text = why;
            return;
        }
        var roots = Roots;
        bool within = InMusic(folder, roots) && InMusic(to, roots);
        if (about is not null && !await AgreedAsync(about(plan), within, chosen))
        {
            StatusText.Text = "";
            return;
        }
        _gzjamOpen = _isGZJamOpen();
        if ((whyNot() ?? await KnownToGZJamAsync(plan.Files.Select(f => f.From).Where(LibraryScanner.IsAudioFile).ToList())) is { } held)
        {
            StatusText.Text = held;
            return;
        }
        await StopListingAsync();
        var move = await Writing(about is null ? "Renaming" : "Moving", plan.Work, (progress, stop) => InBackground(() => FolderMove.Run(store, plan, progress, stop)),
            noun: plan.Whole ? "folder" : "file", onLibrary: InMusic(folder, roots) || InMusic(to, roots));
        if (move.Moved)
        {
            _last = move;
            await AfterFolderMovedAsync(move.From, move.To, move.Done);
        }
        else
            await ListAgainAsync();
        StatusText.Text = (move.Moved ? said(move) : "The folder stayed where it was.") + Failed(move.NotMoved) + StoppedText(move.Stopped);
    }

    private MoveQuestion AboutFolder(FolderPlan plan, string name, string there)
    {
        var roots = Roots;
        int songs = plan.Songs, folders = plan.Folders.Count, others = plan.Files.Count - songs;
        string inside = songs == 0 ? (others == 0 ? "There's nothing in it." : $"No songs, {Count(others, "other file")}.")
            : $"{Count(songs, "song")}{(folders > 1 ? $" in {Count(folders, "folder")}" : "")}{(others > 0 ? $", with {(songs == 1 ? "its" : "their")} covers and other files" : "")}.";
        var about = new List<string> { inside };
        bool music = InMusic(plan.To, roots);
        if (plan.InLibrary > 0)
            about.Add($"Hearts, cues, plays and playlists go with {(songs == 1 ? "it" : "them")}.");
        if (songs > 0 && music && !InMusic(plan.From, roots))
            about.Add($"{(songs == 1 ? "It joins" : "They join")} GZJam's library.");
        var warnings = new List<string>();
        if (plan.Joins)
            warnings.Add($"{there} has a {Path.GetFileName(plan.To)} already: the two become one.");
        if (plan.Numbered > 0)
            warnings.Add(Taken(plan.Numbered));
        if (plan.InLibrary > 0 && !music)
            warnings.Add(Leaving(plan.InLibrary));
        return new MoveQuestion($"Move the folder {name} into {there}?", string.Join("\n", about), string.Join(" ", warnings), false);
    }

    /// <summary>A new folder in this one. The folder listed stays listed.</summary>
    internal Task NewFolderAsync(FilesItem? into)
    {
        if (_store is null || _busy || into is not { IsFolder: true })
            return Task.CompletedTask;
        return Working = Run(async () =>
        {
            if (FileSources.IsIn(into.Path, ServerDownloadsFolder()))
            {
                StatusText.Text = ServersFolder;
                return;
            }
            if (await FolderNames.NewFolderAsync(into.Path, PathsOf(Roots), AskName) is not { } made)
                return;
            if (made.Why is { } why)
            {
                StatusText.Text = why;
                return;
            }
            var line = await _tree.ShowAsync(made.Path);
            ShowFolderChosen();
            FolderList.ScrollIntoView(line);
            StatusText.Text = $"Made the folder {FolderNames.Shown(made.Path, PathsOf(Roots))}. Drag songs onto it to fill it.";
        });
    }

    // ───────────── After ─────────────

    /// <summary>Nothing reads the folder's songs while it moves: a file open keeps a folder where it is.</summary>
    private async Task StopListingAsync()
    {
        if (!_files)
            return;
        _searching?.Cancel();
        await Listed;
    }

    /// <summary>Nothing moved after all: the folder's songs, as they were.</summary>
    private Task ListAgainAsync() => _files ? Listed = ListFolderAsync([]) : Task.CompletedTask;

    /// <summary>A folder is somewhere else: its songs are read again there, and Files follows if it's the one listed.</summary>
    private async Task AfterFolderMovedAsync(string from, string to, IReadOnlyList<(string From, string To)> songs)
    {
        KeysFollowFolder(from, to);
        if (_folder is { } folder && FileSources.IsIn(folder, from) && !await Task.Run(() => Directory.Exists(folder)))
        {
            string inside = Path.GetRelativePath(from, folder);
            await FollowAsync(inside == "." ? to : Path.Combine(to, inside));
        }
        if (songs.Count > 0)
            await AfterFilesMovedAsync(songs, stay: true);
        else if (_files)
        {
            await _tree.RefreshAsync();
            ShowFolderChosen();
            await (Listed = ListFolderAsync([]));
        }
        ShowFolderChosen(scroll: true);
    }

    /// <summary>Files lists the folder where it is now, or if that's gone too, the nearest one above it.</summary>
    private async Task FollowAsync(string folder)
    {
        string? there = await Task.Run(() =>
        {
            string? at = folder;
            while (at is not null && !Directory.Exists(at))
                at = Path.GetDirectoryName(at);
            return at;
        });
        if (there is null)
            return;
        if (!_files)
        {
            _folder = there;   // for when Files is gone to
            return;
        }
        await _tree.RefreshAsync();
        TakeFolder(there, await _tree.ShowAsync(there));
    }

    /// <summary>The rows of songs whose files moved: the same rows, with any changes not saved, where the songs are now.</summary>
    private async Task RowsFollowAsync(IReadOnlyList<(string From, string To)> moved)
    {
        if (_store is not { } store)
            return;
        var rows = new List<(string To, SongRow Row)>();
        foreach (var (from, to) in moved)
        {
            if (_rows.Remove(from, out var row))
                rows.Add((to, row));
        }
        var paths = rows.Select(r => r.To).ToList();
        var (known, found) = await Task.Run(() => (store.Library.FindTracks(paths), store.Find(paths)));
        foreach (var (to, row) in rows)
        {
            ForgetRow(to);   // what was listed there before
            _rows[to] = row;
            if (found.TryGetValue(to, out var song))
                row.MovedTo(song, known.ContainsKey(to));
            else
                ForgetRow(to);
        }
    }

    /// <summary>Goes to the selected songs' folder in Files, with them selected.</summary>
    internal async Task ShowInFilesAsync()
    {
        if (_busy || Picked() is not [var first, ..] picked)
            return;
        var songs = picked.Where(r => r.Folder == first.Folder).Select(r => r.Path).ToHashSet(StringComparer.Ordinal);
        await OpenFolderAsync(first.Folder);
        if (_files && _folder is { } folder && Folders.Same(folder, first.Folder))
        {
            SelectSongs(songs);
            if (_selected.FirstOrDefault() is { } row)
                SongGrid.ScrollIntoView(row, null);
        }
    }
}
