using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GZCrate.App.Look;
using GZJam.Library;
using GZJam.Testing;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>Playlists, folders of them and smart playlists made and changed in GZCrate (#596), each with Undo.</summary>
public sealed class PlaylistTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-playlists-").FullName;
    private readonly string _music;
    private readonly LibraryDatabase _database;
    private readonly QuietSongs _player = new();
    private readonly List<string> _asked = [];
    private bool _gzjamOpen;
    private string? _name;
    private bool _yes = true;

    public PlaylistTests()
    {
        _database = new LibraryDatabase(Path.Combine(_folder, "library.db"));
        _music = Path.GetFullPath(Path.Combine(_folder, "Music"));
        Directory.CreateDirectory(_music);
        string[] titles = ["April in Paris", "Corner Pocket", "Shiny Stockings", "Splanky", "Li'l Darlin'"];
        for (int i = 0; i < titles.Length; i++)
            TestMp3.Write(In($"Basie/{i + 1}.mp3"), new(Title: titles[i], Artist: "Count Basie", Album: "Basie", Track: i + 1, Genre: i < 3 ? "Swing" : "Blues"));
        new LibraryScanner(_database).Scan(_database.AddRoot(_music), cancellationToken: Token);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string In(string relative) => Path.Combine(_music, relative.Replace('/', Path.DirectorySeparatorChar));

    private string Song(int number) => In($"Basie/{number}.mp3");

    private async Task<MainWindow> WindowAsync(Size? size = null)
    {
        SqliteConnection.ClearAllPools();
        var window = new MainWindow(LibraryStatus.Of(_database.DatabasePath), () => _gzjamOpen)
        {
            FoldersFile = Path.Combine(_folder, "folders.json"),
            SettingsFile = Path.Combine(_folder, "settings.json"),
            ListenSettingsFile = Path.Combine(_folder, "listen.json"),
            ColumnsFile = Path.Combine(_folder, "columns.json"),
            KeysFile = Path.Combine(_folder, "keys.json"),
            NewSongPlayer = () => _player,
            AskName = _ => Task.FromResult(_name),
            AskDelete = question =>
            {
                _asked.Add(question.Title);
                return Task.FromResult(_yes);
            },
        };
        window.Tree.Places = window.Tree.Sticks = () => [];
        if (size is { } s)
            (window.Width, window.Height) = (s.Width, s.Height);
        window.Show();
        await window.AlbumsLoaded;
        await SettledAsync(window);
        return window;
    }

    private static async Task SettledAsync(MainWindow window)
    {
        for (int i = 0; i < 2; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await window.Listening;
            await window.Marking;
            await window.Working;
            await window.Playlists;
            await window.Listed;
            await window.AddedRead;
        }
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static T Part<T>(MainWindow window, string name) where T : Control => window.FindControl<T>(name)!;

    private static LibraryItem Item(MainWindow window, string name) => window.LibraryItems.Single(i => i.Name == name);

    /// <summary>The playlists' part of Library's list, with a dot for each folder a line is in.</summary>
    private static List<string> Lines(MainWindow window) => window.LibraryItems.Skip(3).Select(i => new string('.', (int)(i.Indent.Left / 16) - 1) + i.Name).ToList();

    private static List<string?> Titles(MainWindow window) => window.Songs.Select(s => s.Title).ToList();

    private static string? Said(MainWindow window) => Part<TextBlock>(window, "StatusText").Text;

    private List<string> In(PlaylistInfo playlist) => _database.GetPlaylistEntries(playlist.Id).Select(e => Path.GetFileNameWithoutExtension(e.Path)).ToList();

    private PlaylistInfo Playlist(string name) => _database.GetPlaylists().Single(p => p.Name == name);

    private static async Task OpenAsync(MainWindow window, string name)
    {
        window.OpenItem(Item(window, name));
        await SettledAsync(window);
    }

    private static async Task SelectAsync(MainWindow window, params string[] titles)
    {
        var grid = Part<DataGrid>(window, "SongGrid");
        grid.SelectedItems.Clear();
        foreach (string title in titles)
            grid.SelectedItems.Add(window.Songs.Single(s => s.Title == title));
        grid.Focus();
        await SettledAsync(window);
    }

    private static async Task UndoAsync(MainWindow window)
    {
        await window.UndoAsync();
        await SettledAsync(window);
    }

    private static string Name(object? item) => item is not MenuItem menu ? "-" : ((menu.Header as TextBlock)?.Text ?? ((string)menu.Header!).Replace("_", "", StringComparison.Ordinal)) + (menu.IsChecked ? " ✓" : "");

    private static Point Middle(MainWindow window, Control control, double x = 60) => control.TranslatePoint(new Point(x, control.Bounds.Height / 2), window)!.Value;

    private static Point LineAt(MainWindow window, string name) => Middle(window, Part<ListBox>(window, "LibraryList").ContainerFromItem(Item(window, name))!);

    private static DataGridRow RowOf(MainWindow window, string title) =>
        Part<DataGrid>(window, "SongGrid").GetVisualDescendants().OfType<DataGridRow>().Single(r => r.IsVisible && r.DataContext is SongRow s && s.Title == title);

    private static Point SongAt(MainWindow window, string title, double down = 0.5)
    {
        var row = RowOf(window, title);
        return row.TranslatePoint(new Point(220, row.Bounds.Height * down), window)!.Value;
    }

    /// <summary>Right-clicks a line, and gives its menu's items.</summary>
    private static List<MenuItem> MenuOf(MainWindow window, string name, bool keep = false)
    {
        var at = LineAt(window, name);
        window.MouseDown(at, MouseButton.Right);
        window.MouseUp(at, MouseButton.Right);
        Dispatcher.UIThread.RunJobs();
        var menu = Part<ListBox>(window, "LibraryList").ContextMenu!;
        Assert.True(menu.IsOpen);
        if (!keep)
            menu.Close();
        return menu.Items.OfType<MenuItem>().ToList();
    }

    private static async Task ChooseAsync(MainWindow window, string line, params string[] names)
    {
        var items = MenuOf(window, line);
        MenuItem? item = null;
        foreach (string name in names)
        {
            item = items.Single(i => Name(i) == name);
            items = item.Items.OfType<MenuItem>().ToList();
        }
        item!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
        await SettledAsync(window);
    }

    private static void Drag(MainWindow window, Point from, Point to, bool drop = true)
    {
        window.MouseDown(from, MouseButton.Left);
        for (int i = 1; i <= 6; i++)
        {
            window.MouseMove(from + (to - from) * (i / 6.0), RawInputModifiers.LeftMouseButton);
            Dispatcher.UIThread.RunJobs();
        }
        if (drop)
            window.MouseUp(to, MouseButton.Left);
    }

    private static string? Tag(MainWindow window) => OverlayLayer.GetOverlayLayer(window)!.Children.OfType<Border>().SingleOrDefault(b => b.Classes.Contains("drag-tag")) is { } tag
        ? string.Join(" | ", tag.GetLogicalDescendants().OfType<TextBlock>().Where(t => t.IsVisible).Select(t => t.Text)) : null;

    // ───────────── Making, renaming, moving, deleting ─────────────

    [AvaloniaFact]
    public async Task Playlists_and_folders_are_made_renamed_moved_and_deleted_each_with_Undo()
    {
        var window = await WindowAsync();
        Assert.Equal(["Songs", "Albums", "Playlists"], window.LibraryItems.Select(i => i.Name));   // with none yet, the heading is where they're made
        Assert.Equal(["New playlist…", "New smart playlist…", "New folder…"], MenuOf(window, "Playlists").Select(Name));
        _name = "Setlists";
        await ChooseAsync(window, "Playlists", "New folder…");
        _name = "2026";
        await ChooseAsync(window, "Setlists", "New folder…");
        _name = "Friday";
        await ChooseAsync(window, "2026", "New playlist…");
        Assert.Equal(["Setlists", ".2026", "..Friday"], Lines(window));
        Assert.Equal("Made the playlist Friday. Drag songs onto it to add them.", Said(window));

        _name = "Saturday";
        await ChooseAsync(window, "Friday", "Rename…");
        Assert.Equal(["The top", "Setlists", "Setlists › 2026 ✓"], MenuOf(window, "Saturday").Single(i => Name(i) == "Move to").Items.Select(Name));
        await ChooseAsync(window, "Saturday", "Move to", "The top");
        Assert.Equal(["Setlists", ".2026", "Saturday"], Lines(window));
        Assert.Equal("Moved Saturday to the top.", Said(window));
        Assert.Equal(["The top", "Setlists ✓"], MenuOf(window, "2026").Single(i => Name(i) == "Move to").Items.Select(Name));   // not into itself
        await ChooseAsync(window, "Saturday", "Delete…");
        Assert.Empty(_asked);   // nothing in it
        Assert.Empty(_database.GetPlaylists());

        await UndoAsync(window);
        await UndoAsync(window);
        await UndoAsync(window);
        Assert.Equal(["Setlists", ".2026", "..Friday"], Lines(window));
        _database.AddToPlaylist(Playlist("Friday").Id, [Song(2), Song(1), Song(2)]);
        window.KeyPress(Key.F5, RawInputModifiers.None, PhysicalKey.None, null);
        await window.AlbumsLoaded;
        await SettledAsync(window);
        long id = Playlist("Friday").Id;
        await ChooseAsync(window, "Setlists", "Delete…");
        Assert.Equal("Delete the folder Setlists?", _asked.Single());
        Assert.Empty(Lines(window));
        Assert.Equal("Deleted the folder Setlists, with 1 playlist. Their songs stay.", Said(window));
        await UndoAsync(window);
        Assert.Equal(["Setlists", ".2026", "..Friday"], Lines(window));
        Assert.Equal((id, "Setlists › 2026"), (Playlist("Friday").Id, string.Join(" › ", _database.PlaylistFolderPath(Playlist("Friday").FolderId))));
        Assert.Equal(["2", "1", "2"], In(Playlist("Friday")));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Deleting_asks_and_the_one_open_goes_back_to_all_the_songs()
    {
        var friday = _database.CreatePlaylist("Friday");
        _database.AddToPlaylist(friday.Id, [Song(3)]);
        var window = await WindowAsync();
        await OpenAsync(window, "Friday");
        Assert.Equal(["Shiny Stockings"], Titles(window));
        _yes = false;
        await ChooseAsync(window, "Friday", "Delete…");
        Assert.Single(_database.GetPlaylists());
        _yes = true;
        Part<ListBox>(window, "LibraryList").ContainerFromItem(Item(window, "Friday"))!.Focus();
        window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.None, null);
        await SettledAsync(window);
        Assert.Empty(_database.GetPlaylists());
        Assert.Equal(5, window.Songs.Count);
        Assert.True(File.Exists(Song(3)));
        window.Close();
    }

    [AvaloniaFact]
    public async Task While_GZJam_is_open_nothing_changes_and_it_says_why()
    {
        _database.CreatePlaylist("Friday");
        _gzjamOpen = true;
        var window = await WindowAsync();
        var items = MenuOf(window, "Friday");
        Assert.Equal(["Play from the top"], items.Where(i => i.IsEnabled).Select(Name));
        Assert.Contains("Close GZJam to change playlists here: they're kept in its library.", items.Select(Name));
        _name = "Saturday";
        await window.NewPlaylistAsync(null);
        Assert.Equal("Close GZJam to change playlists here: they're kept in its library.", Said(window));
        Assert.Single(_database.GetPlaylists());
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_number_key_is_not_for_a_new_playlist_that_has_a_deleted_one_s_number()
    {
        var friday = _database.CreatePlaylist("Friday");
        var window = await WindowAsync();
        window.SetKey(1, new NumberKey(1, NumberKeyKind.Playlist, "Friday", friday.Id));
        await ChooseAsync(window, "Friday", "Delete…");
        await UndoAsync(window);
        Assert.Single(window.NumberKeys);   // it's the same playlist again
        await ChooseAsync(window, "Friday", "Delete…");
        _name = "Saturday";
        await window.NewPlaylistAsync(null);
        await SettledAsync(window);
        Assert.Equal(friday.Id, Playlist("Saturday").Id);
        Assert.Empty(window.NumberKeys);
        window.Close();
    }

    // ───────────── Smart playlists ─────────────

    [AvaloniaFact]
    public async Task A_search_becomes_a_smart_playlist_and_its_search_can_be_changed()
    {
        var window = await WindowAsync();
        Part<SearchField>(window, "SongSearchBox").Text = "genre:swing";
        await SettledAsync(window);
        string? found = null, started = null;
        window.AskSmart = async smart =>
        {
            started = smart.FindControl<SearchField>("SearchBox")!.Text;
            await smart.Counted;
            found = smart.FindControl<TextBlock>("FoundText")!.Text;
            return new SmartSearch("Swing", started);
        };
        await window.NewSmartAsync(null);
        await SettledAsync(window);
        Assert.Equal(("genre:swing", "3 songs in your music now."), (started, found));
        Assert.Equal(3, window.Songs.Count);
        Assert.Equal("", Part<SearchField>(window, "SongSearchBox").Text);   // it's the playlist's now
        Assert.Equal("3", Item(window, "Swing").CountText);
        Assert.False(Part<DataGrid>(window, "SongGrid").Columns.Single(c => c.Header as string == "Order").IsVisible);

        window.AskSmart = smart => Task.FromResult<SmartSearch?>(new SmartSearch("", "genre:blues"));
        await ChooseAsync(window, "Swing", "Change its search…");
        Assert.Equal(["Splanky", "Li'l Darlin'"], Titles(window).OrderByDescending(t => t, StringComparer.Ordinal));
        Assert.Equal("2", Item(window, "Swing").CountText);
        await UndoAsync(window);
        Assert.Equal(3, window.Songs.Count);
        await UndoAsync(window);
        Assert.Empty(_database.GetPlaylists());
        Assert.Equal(5, window.Songs.Count);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_smart_playlist_window_takes_its_search_for_its_name_when_none_is_given()
    {
        var owner = await WindowAsync();
        var smart = new SmartPlaylistWindow(_database, null, "", "your music", (_, _) => 1);
        var answer = smart.ShowDialog<SmartSearch?>(owner);
        Dispatcher.UIThread.RunJobs();
        Assert.False(smart.FindControl<Button>("SaveButton")!.IsEnabled);
        smart.FindControl<SearchField>("SearchBox")!.Text = "label:Lindy ";
        await smart.Counted;
        Assert.Equal("1 song in your music now.", smart.FindControl<TextBlock>("FoundText")!.Text);
        smart.Use();
        Assert.Equal(new SmartSearch("label:Lindy", "label:Lindy"), await answer);
        owner.Close();
    }

    // ───────────── Its songs ─────────────

    [AvaloniaFact]
    public async Task Songs_are_dragged_to_another_place_in_their_playlist()
    {
        var friday = _database.CreatePlaylist("Friday");
        _database.AddToPlaylist(friday.Id, [Song(1), Song(2), Song(3), Song(1), Song(4)]);
        var window = await WindowAsync(new Size(1360, 800));
        await OpenAsync(window, "Friday");
        Assert.Equal(["1, 4", "2", "3", "5"], window.Songs.Select(s => s.Places));
        Drag(window, SongAt(window, "Splanky"), SongAt(window, "Corner Pocket", 0.2), drop: false);
        Assert.Equal("“Splanky”", Tag(window));
        Assert.True(Part<Border>(window, "OrderLine").IsVisible);
        window.MouseUp(SongAt(window, "Corner Pocket", 0.2), MouseButton.Left);
        await SettledAsync(window);
        Assert.Equal(["1", "4", "2", "3", "1"], In(friday));
        Assert.Equal(["April in Paris", "Splanky", "Corner Pocket", "Shiny Stockings"], Titles(window));
        Assert.False(Part<Border>(window, "OrderLine").IsVisible);
        Assert.Equal("Moved “Splanky” in Friday.", Said(window));

        // Several go together, and the keys do it too.
        await SelectAsync(window, "April in Paris", "Splanky");
        window.KeyPress(Key.Down, RawInputModifiers.Alt, PhysicalKey.None, null);
        await SettledAsync(window);
        Assert.Equal(["2", "1", "4", "3", "1"], In(friday));
        Assert.Equal(["April in Paris", "Splanky"], Part<DataGrid>(window, "SongGrid").SelectedItems.OfType<SongRow>().Select(s => s.Title).Order());
        window.KeyPress(Key.Up, RawInputModifiers.Alt, PhysicalKey.None, null);
        await SettledAsync(window);
        Assert.Equal(["1", "4", "2", "3", "1"], In(friday));
        await UndoAsync(window);
        await UndoAsync(window);
        await UndoAsync(window);
        Assert.Equal(["1", "2", "3", "1", "4"], In(friday));

        // Sorted by something else, or searched, there's no place to drop it, and it says what to do.
        Part<DataGrid>(window, "SongGrid").Columns.Single(c => c.Header as string == "Title").Sort(System.ComponentModel.ListSortDirection.Ascending);
        await SettledAsync(window);
        Drag(window, SongAt(window, "Splanky"), SongAt(window, "Corner Pocket", 0.2));
        await SettledAsync(window);
        Assert.Equal("Click Order over the table first: it's sorted by something else.", Said(window));
        Assert.Equal(["1", "2", "3", "1", "4"], In(friday));
        Part<DataGrid>(window, "SongGrid").Columns.Single(c => c.Header as string == "Order").Sort(System.ComponentModel.ListSortDirection.Ascending);
        await SettledAsync(window);
        Drag(window, SongAt(window, "Splanky"), SongAt(window, "Corner Pocket", 0.2));
        await SettledAsync(window);
        Assert.Equal(["1", "4", "2", "3", "1"], In(friday));
        Assert.Equal(["April in Paris", "Splanky", "Corner Pocket", "Shiny Stockings"], Titles(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_long_playlist_stays_where_it_was_scrolled_to_when_a_song_is_moved()
    {
        for (int i = 10; i < 90; i++)
            TestMp3.Write(In($"Many/{i}.mp3"), new(Title: $"Song {i}", Artist: "Somebody"));
        new LibraryScanner(_database).Scan(_database.GetRoots()[0], cancellationToken: Token);
        var friday = _database.CreatePlaylist("Friday");
        _database.AddToPlaylist(friday.Id, Enumerable.Range(10, 80).Select(i => In($"Many/{i}.mp3")));
        var window = await WindowAsync(new Size(1360, 700));
        await OpenAsync(window, "Friday");
        var grid = Part<DataGrid>(window, "SongGrid");
        grid.ScrollIntoView(window.Songs.Last(), null);
        grid.ScrollIntoView(window.Songs.Single(s => s.Title == "Song 50"), null);
        Dispatcher.UIThread.RunJobs();
        string? Top() => grid.GetVisualDescendants().OfType<DataGridRow>().Where(r => r.IsVisible).MinBy(r => r.Index)?.DataContext is SongRow s ? s.Title : null;
        Assert.Equal("Song 50", Top());
        await SelectAsync(window, "Song 53");
        window.KeyPress(Key.Down, RawInputModifiers.Alt, PhysicalKey.None, null);
        await SettledAsync(window);
        Assert.Equal(["Song 54", "Song 53"], Titles(window).Skip(43).Take(2));
        Assert.Equal("Song 50", Top());
        window.Close();
    }

    [AvaloniaFact]
    public async Task Songs_dragged_onto_a_playlist_go_into_it_and_Delete_takes_them_out()
    {
        var friday = _database.CreatePlaylist("Friday");
        _database.AddToPlaylist(friday.Id, [Song(1)]);
        _database.CreateSmartPlaylist("Swing", "genre:swing");
        var window = await WindowAsync(new Size(1360, 800));
        await SelectAsync(window, "Splanky", "April in Paris");
        Drag(window, SongAt(window, "Splanky"), LineAt(window, "Swing"), drop: false);
        Assert.Equal("2 songs | Swing fills itself: it's a smart playlist.", Tag(window));
        window.MouseMove(LineAt(window, "Friday"), RawInputModifiers.LeftMouseButton);
        Assert.Equal("2 songs → Friday", Tag(window));
        window.MouseUp(LineAt(window, "Friday"), MouseButton.Left);
        await SettledAsync(window);
        Assert.Equal(["1", "4"], In(friday));
        Assert.Equal("Added 1 song, as the others were in it, to Friday.", Said(window));

        await OpenAsync(window, "Friday");
        await SelectAsync(window, "April in Paris");
        window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.None, null);
        await SettledAsync(window);
        Assert.Equal(["4"], In(friday));
        Assert.True(File.Exists(Song(1)));
        Assert.Empty(_asked);
        var menu = Part<DataGrid>(window, "SongGrid").ContextMenu!;
        Part<DataGrid>(window, "SongGrid").RaiseEvent(new ContextRequestedEventArgs());
        Assert.Contains("Take out of Friday", menu.Items.OfType<MenuItem>().Where(i => i.IsVisible).Select(Name));
        menu.Close();
        await UndoAsync(window);
        Assert.Equal(["1", "4"], In(friday));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Playlists_are_dragged_into_folders_and_out_to_the_top()
    {
        var setlists = _database.CreatePlaylistFolder("Setlists");
        _database.CreatePlaylistFolder("2026", setlists.Id);
        _database.CreatePlaylist("Friday");
        var window = await WindowAsync(new Size(1360, 800));
        Assert.Equal(["Setlists", "Friday"], Lines(window));
        Drag(window, LineAt(window, "Friday"), LineAt(window, "Setlists"));
        await SettledAsync(window);
        Assert.Equal(["Setlists", ".2026", ".Friday"], Lines(window));
        Drag(window, LineAt(window, "Setlists"), LineAt(window, "2026"), drop: false);
        Assert.Equal("Setlists | Setlists can't go inside itself.", Tag(window));
        window.MouseUp(LineAt(window, "2026"), MouseButton.Left);
        await SettledAsync(window);
        Assert.Equal("Setlists can't go inside itself.", Said(window));
        Drag(window, LineAt(window, "Friday"), LineAt(window, "Playlists"));
        await SettledAsync(window);
        Assert.Equal(["Setlists", ".2026", "Friday"], Lines(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task By_finger_a_song_held_is_put_elsewhere_in_its_playlist()
    {
        var friday = _database.CreatePlaylist("Friday");
        _database.AddToPlaylist(friday.Id, [Song(1), Song(2), Song(3)]);
        var window = await WindowAsync(new Size(1360, 800));
        await OpenAsync(window, "Friday");
        var finger = window.TouchBegin(SongAt(window, "Shiny Stockings"));
        for (int i = 0; i < 300 && !window.IsDragging; i++)
        {
            await Task.Delay(20, Token);
            Dispatcher.UIThread.RunJobs();
        }
        window.TouchMove(finger, SongAt(window, "April in Paris", 0.2));
        window.TouchEnd(finger, SongAt(window, "April in Paris", 0.2));
        await SettledAsync(window);
        Assert.Equal(["3", "1", "2"], In(friday));
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public async Task Pictures_of_it(string theme)
    {
        var setlists = _database.CreatePlaylistFolder("Setlists");
        var friday = _database.CreatePlaylist("Friday", setlists.Id);
        _database.AddToPlaylist(friday.Id, [Song(1), Song(2), Song(3), Song(4), Song(5), Song(2)]);
        _database.CreatePlaylist("Beginner class");
        _database.CreateSmartPlaylist("Swing", "genre:swing");
        var window = await WindowAsync(new Size(1360, 800));
        window.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        window.MouseDown(LineAt(window, "Setlists"), MouseButton.Left);
        window.MouseUp(LineAt(window, "Setlists"), MouseButton.Left);
        await SettledAsync(window);
        await OpenAsync(window, "Friday");
        await SelectAsync(window, "Splanky");
        Drag(window, SongAt(window, "Splanky"), SongAt(window, "Corner Pocket", 0.2), drop: false);
        Save(window, $"gzcrate-playlists-{theme}-order");
        window.MouseMove(LineAt(window, "Beginner class"), RawInputModifiers.LeftMouseButton);
        Save(window, $"gzcrate-playlists-{theme}-drop");
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null);
        window.MouseUp(default, MouseButton.Left);
        MenuOf(window, "Friday", keep: true);
        Save(window, $"gzcrate-playlists-{theme}-menu");
        Part<ListBox>(window, "LibraryList").ContextMenu!.Close();
        var smart = new SmartPlaylistWindow(_database, null, "genre:swing", "your music", (_, _) => 3) { RequestedThemeVariant = window.RequestedThemeVariant };
        smart.Show();
        await smart.Counted;
        Save(smart, $"gzcrate-playlists-{theme}-smart");
        smart.Close();
        window.Close();
    }

    private static void Save(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "gzjam-screenshots")).FullName, name.ToLowerInvariant() + ".png"), new PngBitmapEncoderOptions());
    }
}
