using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using GZJam.Library;
using GZJam.UI.Controls;
using Microsoft.Data.Sqlite;

namespace GZCrate.App;

/// <summary>
/// Hearts, energy, labels and playlists (#594), BPM and versions (#597), for the songs selected and for the one in the player:
/// GZJam's own, kept in its library at once. There's nothing to save, and Undo takes each back. Only
/// while GZJam is closed, as with all GZCrate changes there.
/// </summary>
public partial class MainWindow
{
    private readonly Stack<MarkJob> _marks = new();   // made since the last save or job, so Undo takes them back first

    /// <summary>Done when what was last given is in the library (tests wait on it).</summary>
    internal Task Marking { get; private set; } = Task.CompletedTask;

    private void SetUpMarks()
    {
        SetUpKeys();
        SetUpBpm();
        SetUpCues();
        SongsMenu.SubmenuOpened += (_, e) =>
        {
            if (e.Source == SongsMenu)   // not a menu inside it
                FillMarks(MarksOfMenu, InTable);
        };
        SongMenu.Opening += (_, _) => FillMarks(MarksOfSongs, InTable);
        SongMenu.Opened += (_, _) => FlyoutMenus.RefitIfWrongSize(SongMenu);   // some of its rows come and go
        HeartKey.Click += (_, _) => GiveHeard(Rating.Loved);
        BrokenHeartKey.Click += (_, _) => GiveHeard(Rating.Rejected);
        EnergyKey.Click += (_, _) => NextEnergyOfHeard();
        FillAsWanted(LabelsKey, items => FillLabels(items, InPlayer));
        FillAsWanted(PlaylistsKey, items => FillPlaylists(items, InPlayer));
        // A heart or an energy in the table is tapped, as in GZJam.
        SongGrid.AddHandler(Button.ClickEvent, (_, e) =>
        {
            if (e.Source is not Button { DataContext: SongRow row, Tag: string what })
                return;
            e.Handled = true;
            if (what == "heart")
                Rate([row], was => was switch { Rating.Unrated => Rating.Loved, Rating.Loved => Rating.Rejected, _ => Rating.Unrated });
            else
                SetEnergy([row], Next);
        });
    }

    /// <summary>A key's menu, filled before it opens: its window keeps the size it opens with.</summary>
    private static void FillAsWanted(Button key, Action<ItemCollection> fill)
    {
        var menu = (MenuFlyout)key.Flyout!;
        FlyoutMenus.FillBeforeOpening(key, menu, () => fill(menu.Items));
    }

    private sealed record MarkMenus(MenuItem Rating, MenuItem Energy, MenuItem Labels, MenuItem Playlists, MenuItem Bpm, MenuItem Versions);

    private MarkMenus MarksOfMenu => new(RatingMenu, EnergyMenu, LabelsMenu, PlaylistsMenu, BpmMenu, VersionsMenu);

    private MarkMenus MarksOfSongs => new(SongsRatingItem, SongsEnergyItem, SongsLabelsItem, SongsPlaylistsItem, SongsBpmItem, SongsVersionsItem);

    private List<SongRow> InTable => [.. _selected];

    /// <summary>The song in the player, alone.</summary>
    private List<SongRow> InPlayer => HeardRow is { } row ? [row] : [];

    private SongRow? HeardRow => _heard is { } path ? RowAt(path) : null;

    // ───────────── The menus ─────────────

    private void FillMarks(MarkMenus menus, List<SongRow> rows)
    {
        var songs = rows.Where(r => r.InLibrary).ToList();
        string? why = WhyNotMark(songs);
        foreach (var menu in new[] { menus.Rating, menus.Energy, menus.Labels, menus.Playlists, menus.Bpm, menus.Versions })
        {
            menu.IsEnabled = why is null;
            ToolTip.SetTip(menu, why);
            ToolTip.SetShowOnDisabled(menu, true);
        }
        FillChoices(menus.Rating.Items, [(Rating.Loved, "I'd play it"), (Rating.Rejected, "I wouldn't play it"), (Rating.Unrated, "Unrated")], songs, r => r.Track.Rating,
            r => new RatingIcon { Rating = r, Width = 14, Height = 14 }, r => Rate(songs, _ => r));
        FillChoices(menus.Energy.Items, [(Energy.High, "High energy"), (Energy.Medium, "Medium energy"), (Energy.Low, "Low energy"), (Energy.Unset, "Not set")], songs, r => r.Track.Energy,
            e => new EnergyIcon { Energy = e, ShowUnset = false, Width = 14, Height = 12 }, e => SetEnergy(songs, _ => e));
        FillLabels(menus.Labels.Items, songs);
        FillPlaylists(menus.Playlists.Items, songs);
        FillBpm(menus.Bpm.Items, songs);
        FillVersions(menus.Versions.Items, songs);
    }

    private static void FillChoices<T>(ItemCollection into, (T Value, string Text)[] choices, List<SongRow> songs, Func<SongRow, T> of, Func<T, Control> icon, Action<T> choose) where T : struct
    {
        into.Clear();
        var now = songs.Select(of).Distinct().ToList();
        foreach (var (value, text) in choices)
        {
            var item = new MenuItem
            {
                Header = text, Icon = icon(value), ToggleType = MenuItemToggleType.Radio, GroupName = typeof(T).Name,
                IsChecked = now is [var only] && EqualityComparer<T>.Default.Equals(only, value),
            };
            item.Click += (_, _) => choose(value);
            into.Add(item);
        }
    }

    /// <summary>A label or a playlist: ticked when all the songs have it, and choosing it again takes it away.</summary>
    private static MenuItem Ticked(string name, int have, List<SongRow> songs, Action<bool> set)
    {
        bool all = songs.Count > 0 && have == songs.Count;
        var item = new MenuItem
        {
            Header = new TextBlock { Text = have > 0 && !all ? $"{name}  (some)" : name },   // as it's written, a _ in it too
            ToggleType = MenuItemToggleType.CheckBox, IsChecked = all,
        };
        item.Click += (_, _) => set(!all);
        return item;
    }

    private void FillLabels(ItemCollection into, List<SongRow> rows)
    {
        into.Clear();
        var songs = rows.Where(r => r.InLibrary).ToList();
        if (WhyNotMark(songs) is { } why)
        {
            into.Add(new MenuItem { Header = why, IsEnabled = false });
            return;
        }
        var labels = Read(l => l.GetLabels(), []);
        foreach (var label in labels)
            into.Add(Ticked(label.Name, songs.Count(s => s.Track.Labels.Contains(label.Name, StringComparer.OrdinalIgnoreCase)), songs, on => SetLabel(songs, label.Name, on)));
        if (labels.Count > 0)
            into.Add(new Separator());
        var create = new MenuItem { Header = "_New label…" };
        create.Click += async (_, _) =>
        {
            if (await AskName(MoveDialogs.Words("New label", $"For {Those(songs)}", "", "Add")) is { } name)
                SetLabel(songs, name, on: true);
        };
        into.Add(create);
        if (labels.Count == 0)
            return;
        var rename = new MenuItem { Header = "_Rename a label" };
        foreach (var label in labels)
        {
            var item = new MenuItem { Header = new TextBlock { Text = $"{label.Name}  ({label.Count:N0})" } };
            item.Click += async (_, _) =>
            {
                if (await AskName(MoveDialogs.Words($"Rename the label {label.Name}", $"{Count(label.Count, "song")}. If another label has the name already, the two become one.", label.Name, "Rename")) is { } name)
                    Mark(library => MarkJob.RenameLabel(library, label.Name, name));
            };
            rename.Items.Add(item);
        }
        into.Add(rename);
    }

    private void FillPlaylists(ItemCollection into, List<SongRow> rows)
    {
        into.Clear();
        var songs = rows.Where(r => r.InLibrary).ToList();
        if (WhyNotMark(songs) is { } why)
        {
            into.Add(new MenuItem { Header = why, IsEnabled = false });
            return;
        }
        var have = Read(l => l.CountInPlaylists(songs.Select(s => s.Path)), new Dictionary<long, int>());
        AddPlaylists(into, playlist => Ticked(playlist.Name, have.GetValueOrDefault(playlist.Id), songs, on => PutIn(songs, playlist, on)));
        if (into.Count > 0)
            into.Add(new Separator());
        var create = new MenuItem { Header = "_New playlist…" };
        create.Click += async (_, _) =>
        {
            if (await AskName(MoveDialogs.Words("New playlist", $"With {Those(songs)}", "", "Make")) is { } name)
                Mark(library => MarkJob.NewPlaylist(library, name, null, Paths(songs), made => $"Made the playlist {made}, with {Count(songs.Count, "song")}."));
        };
        into.Add(create);
    }

    /// <summary>The playlists songs can be put in, in their folders. Not the ones that fill themselves: a smart one's search, a server's or iTunes' own.</summary>
    private void AddPlaylists(ItemCollection into, Func<PlaylistInfo, MenuItem> item)
    {
        var (folders, playlists) = Read(l => (l.GetPlaylistFolders(), l.GetPlaylists()), ([], []));
        var inside = folders.ToLookup(f => f.ParentId);
        var own = playlists.Where(p => p.IsOwnSongs && p.Follows is null).ToLookup(p => p.FolderId);
        Level(into, null);

        void Level(ItemCollection items, long? folder)
        {
            foreach (var sub in inside[folder])
            {
                var menu = new MenuItem { Header = new TextBlock { Text = sub.Name } };
                Level(menu.Items, sub.Id);
                if (menu.Items.Count > 0)
                    items.Add(menu);
            }
            foreach (var playlist in own[folder])
                items.Add(item(playlist));
        }
    }

    /// <summary>Reads GZJam's library for a menu; <paramref name="none"/> if it can't be read now.</summary>
    private T Read<T>(Func<LibraryDatabase, T> read, T none)
    {
        try
        {
            return _database is { } library ? read(library) : none;
        }
        catch (SqliteException)
        {
            return none;
        }
    }

    // ───────────── The song in the player ─────────────

    /// <summary>A heart, or a broken one, for the song heard; given again, it's taken away.</summary>
    internal void GiveHeard(Rating rating)
    {
        if (HeardToMark() is { } row)
            Rate([row], was => was == rating ? Rating.Unrated : rating);
        ShowListening();   // the key shows what the song has, whatever was pressed
    }

    internal void NextEnergyOfHeard()
    {
        if (HeardToMark() is { } row)
            SetEnergy([row], Next);
    }

    /// <summary>Unset, low, medium, high, and unset again.</summary>
    private static Energy Next(Energy was) => was == Energy.High ? Energy.Unset : was + 1;

    private SongRow? HeardToMark()
    {
        if (HeardRow is not { } row)
            StatusText.Text = "Play a song first: that's for the song you hear.";
        else if (WhyNotMark(row.InLibrary ? [row] : []) is { } why)
            StatusText.Text = why;
        else
            return row;
        return null;
    }

    /// <summary>The keys for the song heard, as it's marked.</summary>
    private void ShowMarks(SongRow? row)
    {
        string? why = row is null ? null : WhyNotMark(row.InLibrary ? [row] : []);
        foreach (var key in new Control[] { HeartKey, BrokenHeartKey, EnergyKey, LabelsKey, PlaylistsKey, BpmKey })
            key.IsEnabled = row is not null && why is null;
        var track = row?.Track;
        HeartKey.IsChecked = track?.Rating == Rating.Loved;
        BrokenHeartKey.IsChecked = track?.Rating == Rating.Rejected;
        HeartIcon.Rating = track?.Rating == Rating.Loved ? Rating.Loved : Rating.Unrated;
        EnergyKeyIcon.Energy = track?.Energy ?? Energy.Unset;
        if (!ReferenceEquals(HeardLabels.ItemsSource, track?.Labels))
            HeardLabels.ItemsSource = track?.Labels;
        ShowBpm(row);
        ShowKeysLit();
    }

    // ───────────── Giving and taking away ─────────────

    /// <summary>Rates songs, by what the first is now: a key pressed again before it's shown still counts.</summary>
    internal void Rate(IReadOnlyList<SongRow> rows, Func<Rating, Rating> to)
    {
        var not = GZJamSettings.ServersNotSentHearts(SettingsFile);
        Mark(library =>
        {
            var rating = to(library.GetMarks(rows[0].Path).Rating);
            return MarkJob.Rate(library, Paths(rows), rating, not, rating switch
            {
                Rating.Loved => $"{Those(rows)}: I'd play {ItOrThem(rows)}.",
                Rating.Rejected => $"{Those(rows)}: I wouldn't play {ItOrThem(rows)}.",
                _ => $"{Those(rows)}: unrated.",
            });
        });
    }

    internal void SetEnergy(IReadOnlyList<SongRow> rows, Func<Energy, Energy> to) => Mark(library =>
    {
        var energy = to(library.GetMarks(rows[0].Path).Energy);
        return MarkJob.SetEnergy(library, Paths(rows), energy, $"{Those(rows)}: {(energy == Energy.Unset ? "no energy set" : $"{energy.ToString().ToLowerInvariant()} energy")}.");
    });

    internal void SetLabel(IReadOnlyList<SongRow> rows, string label, bool on)
    {
        if (!string.IsNullOrWhiteSpace(label))
            Mark(library => MarkJob.Label(library, Paths(rows), label, on, $"{Those(rows)}: {(on ? "labeled" : "not labeled")} {label.Trim()}."));
    }

    internal void PutIn(IReadOnlyList<SongRow> rows, PlaylistInfo playlist, bool on) =>
        Mark(library => on
            ? MarkJob.AddTo(library, playlist, Paths(rows), added => $"Added {(added == rows.Count ? Those(rows) : $"{Count(added, "song")}, as the others were in it,")} to {playlist.Name}.")
            : MarkJob.TakeOut(library, playlist, Paths(rows), _ => $"Took {Those(rows)} out of {playlist.Name}."));

    private static List<string> Paths(IReadOnlyList<SongRow> rows) => rows.Select(r => r.Path).ToList();

    private static string ItOrThem(IReadOnlyList<SongRow> rows) => rows.Count == 1 ? "it" : "them";

    /// <summary>“Splanky”, or "12 songs".</summary>
    private static string Those(IReadOnlyList<SongRow> rows) => rows.Count == 1 ? $"“{rows[0].Title ?? rows[0].FileName}”" : Count(rows.Count, "song");

    /// <summary>Why these songs can't be given anything now; null when they can. None: none of them is GZJam's.</summary>
    private string? WhyNotMark(IReadOnlyList<SongRow> songs) =>
        _database is null || LibraryCame ? "GZJam hasn't made its library yet, and these are kept there."
        : _isGZJamOpen() ? "Close GZJam to change this here: it's kept in its library."
        : songs.Count == 0 ? "Hearts, labels and playlists are for songs in GZJam's library."
        : null;

    /// <summary>Does it, once what was given before is in: a key pressed twice quickly is two changes, in order.</summary>
    private void Mark(Func<LibraryDatabase, MarkJob> give) => Marking = MarkAsync(Marking, give);

    private async Task MarkAsync(Task before, Func<LibraryDatabase, MarkJob> give)
    {
        await before;
        if (_busy || _database is not { } library)
        {
            StatusText.Text = "GZCrate is busy: try again when it's done.";
            return;
        }
        if (_isGZJamOpen())
        {
            StatusText.Text = WhyHeld("change that");
            return;
        }
        if (KeepsBackups && !_backedUp)
        {
            await Run(BackUpFirstAsync, onFiles: false);
            if (!_backedUp)
                return;   // it said why
        }
        try
        {
            var job = await Task.Run(() => give(library));
            if (job.Changed)
                _marks.Push(job);
            // A number a playlist had before it was deleted may be this one's now: a key set to that one isn't for this.
            if (job.Made is { } made)
                foreach (var key in _keys.Where(k => k.Playlist == made.Id).ToList())
                    SetKey(key.Number, null);
            if (job.MadeFolder is { } folder)
                _openFolders.Add(folder);   // made to put things in
            if (job.Renamed is { } label)
                KeysFollow(label.From, label.To);
            await ShowMarkedAsync(job);
            StatusText.Text = job.Said;
        }
        catch (SqliteException e)
        {
            StatusText.Text = $"GZJam's library didn't take it: {e.Message.TrimEnd('.')}.";
        }
        Refresh();
    }

    /// <summary>Takes back what was given last.</summary>
    private async Task UndoMarkAsync()
    {
        await Marking;
        if (_isGZJamOpen())
        {
            StatusText.Text = WhyHeld("undo");
            return;
        }
        if (!_marks.TryPop(out var job))
            return;
        try
        {
            await Task.Run(job.Undo);
            if (job.Renamed is { } label)
                KeysFollow(label.To, label.From);
            await ShowMarkedAsync(job);
            StatusText.Text = $"Undone: {job.Said}";
        }
        catch (SqliteException e)
        {
            _marks.Push(job);
            StatusText.Text = $"GZJam's library didn't take it: {e.Message.TrimEnd('.')}.";
        }
        Refresh();
    }

    /// <summary>Shows a job's songs as they're marked now, wherever they are. They stay listed, even where a search would no longer find them.</summary>
    private async Task ShowMarkedAsync(MarkJob job)
    {
        if (_database is not { } library)
            return;
        var now = await Task.Run(() => job.Paths.ToDictionary(p => p, library.GetSongMarks, StringComparer.Ordinal));
        var read = job.ChangesSongs ? await Task.Run(() => library.FindTracks(job.Paths)) : null;
        foreach (var folder in now.GroupBy(s => Path.GetDirectoryName(s.Key) ?? ""))
        {
            var songs = AlbumIn(folder.Key)?.Songs.ToLookup(s => s.Path, StringComparer.Ordinal);
            foreach (var (path, marks) in folder)
            {
                var song = read?.GetValueOrDefault(path);
                foreach (var track in songs?[path] ?? [])
                    Take(track, marks, song);
                if (!_rows.TryGetValue(path, out var row))
                    continue;
                Take(row.Track, marks, song);
                row.MarksChanged();
            }
        }
        if (job.ChangesLabels)
            SongSearchBox.Forget();
        if (_heard is { } heard && job.Paths.Contains(heard))
            ReadCues();
        if (job.ChangesPlaylists)
        {
            ReadHeardIn();
            string? searched = _at.Playlist?.Search;
            if (await ListPlaylistsAsync())
                Playlists = CountSmartAsync();
            bool shown = !_files && _listing;
            if (_at.Playlist is { } open && _playlists.All(p => p.Id != open.Id))
            {
                // It's gone.
                if (shown)
                    OpenItem(_songsItem);
                else
                    _at = _songsItem;
            }
            else if (shown && _at.Playlist is { } playlist)
            {
                ShowWhatIsSearched();   // it may have another name
                if (playlist.IsOwnSongs || playlist.Search != searched)
                    await (Listed = SearchAsync(keep: true));   // the one open may have them, or not any more
            }
        }
        ShowListening();

        static void Take(Track track, SongMarks marks, Track? song)
        {
            (track.Rating, track.Energy, track.Labels) = (marks.Rating, marks.Energy, marks.Labels);
            if (song is null)
                return;
            (track.ManualBpm, track.BpmRange, track.DetectedBpm) = (song.ManualBpm, song.BpmRange, song.DetectedBpm);
            (track.VersionKey, track.VersionCount, track.IsFirstVersion) = (song.VersionKey, song.VersionCount, song.IsFirstVersion);
        }
    }
}
