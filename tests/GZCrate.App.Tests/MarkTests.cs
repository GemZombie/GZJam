using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GZJam.Library;
using GZJam.Library.Servers;
using GZJam.Testing;
using GZJam.UI.Controls;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>Hearts, energy, labels and playlists (#594): kept in GZJam's library at once, with Undo, and never in the files.</summary>
public sealed class MarkTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-marks-").FullName;
    private readonly string _music;
    private readonly LibraryDatabase _database;
    private readonly QuietSongs _player = new();
    private bool _gzjamOpen;
    private string? _name;   // what's typed when a name is asked for

    public MarkTests()
    {
        _database = new LibraryDatabase(Path.Combine(_folder, "library.db"));
        _music = Path.GetFullPath(Path.Combine(_folder, "Music"));
        Directory.CreateDirectory(_music);
        TestMp3.Write(In("April/01.mp3"), new(Title: "April in Paris", Artist: "Count Basie", Album: "April in Paris", Track: 1));
        TestMp3.Write(In("April/02.mp3"), new(Title: "Corner Pocket", Artist: "Count Basie", Album: "April in Paris", Track: 2));
        TestMp3.Write(In("April/10.mp3"), new(Title: "Shiny Stockings", Artist: "Count Basie", Album: "April in Paris", Track: 10));
        TestMp3.Write(In("Atomic/09.mp3"), new(Title: "Splanky", Artist: "Count Basie", Album: "The Atomic Mr. Basie", Track: 9));
        new LibraryScanner(_database).Scan(_database.AddRoot(_music), cancellationToken: Token);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string In(string relative) => Path.Combine(_music, relative.Replace('/', Path.DirectorySeparatorChar));

    private string Splanky => In("Atomic/09.mp3");

    private string Corner => In("April/02.mp3");

    private async Task<MainWindow> WindowAsync()
    {
        SqliteConnection.ClearAllPools();
        var window = new MainWindow(LibraryStatus.Of(_database.DatabasePath), () => _gzjamOpen)
        {
            FoldersFile = Path.Combine(_folder, "folders.json"),
            SettingsFile = Path.Combine(_folder, "settings.json"),
            ListenSettingsFile = Path.Combine(_folder, "listen.json"),
            ColumnsFile = Path.Combine(_folder, "columns.json"),
            NewSongPlayer = () => _player,
            AskName = _ => Task.FromResult(_name),
        };
        window.Tree.Places = window.Tree.Sticks = () => [];
        window.Show();
        await window.AlbumsLoaded;
        await SettledAsync(window);
        return window;
    }

    private static T Part<T>(MainWindow window, string name) where T : Control => window.FindControl<T>(name)!;

    private static SongRow Row(MainWindow window, string title) => window.Songs.Single(r => r.Title == title);

    private static async Task SelectAsync(MainWindow window, params string[] titles)
    {
        var grid = Part<DataGrid>(window, "SongGrid");
        grid.SelectedItems.Clear();
        foreach (string title in titles)
            grid.SelectedItems.Add(Row(window, title));
        grid.Focus();
        await SettledAsync(window);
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
    }

    private static async Task PressAsync(MainWindow window, Key key, RawInputModifiers with = RawInputModifiers.None)
    {
        window.KeyPress(key, with, PhysicalKey.None, null);
        await SettledAsync(window);
    }

    private static string Name(object? item) => item is not MenuItem menu ? "-" : ((menu.Header as TextBlock)?.Text ?? (string)menu.Header!).Replace("_", "", StringComparison.Ordinal) + (menu.IsChecked ? " ✓" : "");

    /// <summary>What's in a menu, as the Songs menu opens it.</summary>
    private static List<string> Menu(MainWindow window, string menu)
    {
        var songs = Part<MenuItem>(window, "SongsMenu");
        songs.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, songs));
        return Part<MenuItem>(window, menu).Items.Select(Name).ToList();
    }

    /// <summary>Chooses in one of the Songs menu's menus.</summary>
    private static async Task ChooseAsync(MainWindow window, string menu, params string[] names)
    {
        Menu(window, menu);
        var item = Part<MenuItem>(window, menu);
        foreach (string name in names)
            item = item.Items.OfType<MenuItem>().Single(i => Name(i).Replace(" ✓", "", StringComparison.Ordinal) == name);
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
        await SettledAsync(window);
    }

    private static string? Said(MainWindow window) => Part<TextBlock>(window, "StatusText").Text;

    private List<string> InPlaylist(long id) => _database.GetPlaylistEntries(id).Select(e => Path.GetFileName(e.Path)).ToList();

    // ───────────── The song that's heard ─────────────

    [AvaloniaFact]
    public async Task The_song_heard_is_marked_with_its_keys_and_Undo_takes_each_back()
    {
        var bytes = File.ReadAllBytes(Splanky);
        var window = await WindowAsync();
        Assert.False(Part<WrapPanel>(window, "MarksRow").IsEnabled);
        await SelectAsync(window, "Splanky");
        await PressAsync(window, Key.H);
        Assert.Equal("Play a song first: that's for the song you hear.", Said(window));
        Assert.Equal(Rating.Unrated, _database.GetMarks(Splanky).Rating);

        await PressAsync(window, Key.Enter);
        await SelectAsync(window, "Corner Pocket");   // looked at, not heard
        await PressAsync(window, Key.H);
        Assert.Equal((Rating.Loved, Energy.Unset), _database.GetMarks(Splanky));
        Assert.Equal(Rating.Unrated, _database.GetMarks(Corner).Rating);
        Assert.Equal((Rating.Loved, true, false), (Row(window, "Splanky").Rating, Part<ToggleButton>(window, "HeartKey").IsChecked, Part<ToggleButton>(window, "BrokenHeartKey").IsChecked));
        Assert.Equal("“Splanky”: I'd play it.", Said(window));

        await PressAsync(window, Key.X);
        Assert.Equal((Rating.Rejected, false, true), (_database.GetMarks(Splanky).Rating, Part<ToggleButton>(window, "HeartKey").IsChecked, Part<ToggleButton>(window, "BrokenHeartKey").IsChecked));
        await PressAsync(window, Key.E);
        await PressAsync(window, Key.E);
        Assert.Equal((Rating.Rejected, Energy.Medium), _database.GetMarks(Splanky));
        Assert.Equal(Energy.Medium, Part<EnergyIcon>(window, "EnergyKeyIcon").Energy);

        // Each is taken back, the last first.
        foreach (var was in new[] { (Rating.Rejected, Energy.Low), (Rating.Rejected, Energy.Unset), (Rating.Loved, Energy.Unset), (Rating.Unrated, Energy.Unset) })
        {
            await window.UndoAsync();
            await SettledAsync(window);
            Assert.Equal(was, _database.GetMarks(Splanky));
            Assert.Equal(was, (Row(window, "Splanky").Rating, Row(window, "Splanky").Energy));
        }
        Assert.False(Part<Button>(window, "UndoButton").IsEnabled);
        Assert.Equal(bytes, File.ReadAllBytes(Splanky));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Two_quick_presses_are_two_changes_and_typing_is_not_one()
    {
        var window = await WindowAsync();
        await SelectAsync(window, "Splanky");
        await PressAsync(window, Key.Enter);
        window.KeyPress(Key.H, RawInputModifiers.None, PhysicalKey.None, null);
        window.KeyPress(Key.H, RawInputModifiers.None, PhysicalKey.None, null);
        await SettledAsync(window);
        Assert.Equal(Rating.Unrated, _database.GetMarks(Splanky).Rating);

        window.Find();
        Dispatcher.UIThread.RunJobs();
        await PressAsync(window, Key.H);
        Assert.Equal(Rating.Unrated, _database.GetMarks(Splanky).Rating);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Undo_takes_back_a_heart_before_the_save_made_before_it()
    {
        var window = await WindowAsync();
        await SelectAsync(window, "Splanky");
        Row(window, "Splanky").Set(SongFields.Genre, "Swing");
        window.Fields.Single(f => f.Field == SongFields.Genre).Text = "Big band";
        Dispatcher.UIThread.RunJobs();
        await window.SaveAsync();
        await ChooseAsync(window, "RatingMenu", "I'd play it");
        Row(window, "Splanky").Set(SongFields.Comment, "Not saved");
        await window.UndoAsync();
        await SettledAsync(window);
        Assert.Equal((Rating.Unrated, "Big band"), (_database.GetMarks(Splanky).Rating, _database.FindTrack(Splanky)!.Genre));
        Assert.Equal("Not saved", Row(window, "Splanky").Comment);   // and what isn't saved waits on
        await window.UndoAsync();
        await SettledAsync(window);
        Assert.NotEqual("Big band", _database.FindTrack(Splanky)!.Genre);
        window.Close();
    }

    // ───────────── The songs selected ─────────────

    [AvaloniaFact]
    public async Task Several_songs_are_rated_and_Undo_gives_each_what_it_had()
    {
        _database.SetRating([Splanky], Rating.Rejected);
        _database.SetEnergy([Splanky], Energy.High);
        var window = await WindowAsync();
        await SelectAsync(window, "Splanky", "Corner Pocket");
        Assert.Equal(["I'd play it", "I wouldn't play it", "Unrated"], Menu(window, "RatingMenu"));   // not all one
        await ChooseAsync(window, "RatingMenu", "I'd play it");
        Assert.Equal(["I'd play it ✓", "I wouldn't play it", "Unrated"], Menu(window, "RatingMenu"));
        Assert.Equal("2 songs: I'd play them.", Said(window));
        await ChooseAsync(window, "EnergyMenu", "Low energy");
        Assert.Equal((Rating.Loved, Energy.Low), _database.GetMarks(Corner));
        await window.UndoAsync();
        // Changed in GZJam since: that stays.
        _database.SetRating([Corner], Rating.Rejected);
        await window.UndoAsync();
        Assert.Equal((Rating.Rejected, Energy.High), _database.GetMarks(Splanky));
        Assert.Equal((Rating.Rejected, Energy.Unset), _database.GetMarks(Corner));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Labels_are_put_on_taken_off_and_renamed()
    {
        _database.AddLabel([Splanky], "Lindy");
        _database.AddLabel([Corner], "Slow_one");
        var window = await WindowAsync();
        await SelectAsync(window, "Splanky", "Corner Pocket");
        Assert.Equal(["Lindy  (some)", "Slowone  (some)", "-", "New label…", "Rename a label"], Menu(window, "LabelsMenu"));   // Name leaves out the _ here
        await ChooseAsync(window, "LabelsMenu", "Lindy  (some)");
        Assert.Equal(["Lindy", "Slow_one"], Row(window, "Corner Pocket").Labels);
        Assert.Equal("Lindy ✓", Menu(window, "LabelsMenu")[0]);

        _name = "Balboa";
        await ChooseAsync(window, "LabelsMenu", "New label…");
        Assert.Equal(["Balboa", "Lindy"], _database.GetLabels(Splanky));
        await ChooseAsync(window, "LabelsMenu", "Balboa");
        Assert.DoesNotContain(_database.GetLabels(), l => l.Name == "Balboa");

        // Two labels become one, and Undo parts them.
        _name = "lindy";
        await ChooseAsync(window, "LabelsMenu", "Rename a label", "Slowone  (1)");
        Assert.Equal(["Lindy"], _database.GetLabels(Corner));
        Assert.Equal("The label Slow_one is one with Lindy now.", Said(window));
        await window.UndoAsync();
        Assert.Equal(["Lindy", "Slow_one"], _database.GetLabels(Corner));
        Assert.Equal(["Lindy"], _database.GetLabels(Splanky));
        await window.UndoAsync();   // Balboa, taken off
        await window.UndoAsync();   // Balboa, put on
        await window.UndoAsync();   // Lindy, on the one without it
        await SettledAsync(window);
        Assert.Equal(["Slow_one"], _database.GetLabels(Corner));
        Assert.Equal(["Lindy"], _database.GetLabels(Splanky));
        Assert.Equal(["Slow_one"], Row(window, "Corner Pocket").Labels);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_smart_playlist_follows_a_label_renamed_and_Undo_gives_it_the_search_it_had()
    {
        _database.AddLabel([Splanky], "Lindy");
        _database.AddLabel([Corner], "Slow");
        var both = _database.CreateSmartPlaylist("Both", "label:Lindy OR label:Slow");
        var slow = _database.CreateSmartPlaylist("Slow ones", "label:Slow");
        string Search(PlaylistInfo playlist) => _database.GetPlaylists().Single(p => p.Id == playlist.Id).Search!;
        var window = await WindowAsync();
        await SelectAsync(window, "Corner Pocket");
        _name = "Lindy";
        await ChooseAsync(window, "LabelsMenu", "Rename a label", "Slow  (1)");
        Assert.Equal(("label:Lindy OR label:Lindy", "label:Lindy"), (Search(both), Search(slow)));
        Assert.Equal("label:Lindy", window.LibraryItems.Single(i => i.Name == "Slow ones").Playlist!.Search);

        _database.SetPlaylistSearch(slow.Id, "label:Lindy heart:yes");   // changed in GZJam since: that stays
        await window.UndoAsync();
        Assert.Equal(("label:Lindy OR label:Slow", "label:Lindy heart:yes"), (Search(both), Search(slow)));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Songs_go_into_playlists_once_and_come_out_to_where_they_were()
    {
        var folder = _database.CreatePlaylistFolder("Dances", null);
        var friday = _database.CreatePlaylist("Friday", folder.Id);
        _database.AddToPlaylist(friday.Id, [Corner, In("April/10.mp3"), Corner]);
        _database.CreateSmartPlaylist("Loved", "heart:yes", null);
        _database.CreatePlaylistFolder("Empty", null);
        var window = await WindowAsync();
        await SelectAsync(window, "Splanky", "Corner Pocket");
        Assert.Equal(["Dances", "-", "New playlist…"], Menu(window, "PlaylistsMenu"));
        await ChooseAsync(window, "PlaylistsMenu", "Dances", "Friday  (some)");
        Assert.Equal(["02.mp3", "10.mp3", "02.mp3", "09.mp3"], InPlaylist(friday.Id));
        Assert.Equal("Added 1 song, as the others were in it, to Friday.", Said(window));

        await ChooseAsync(window, "PlaylistsMenu", "Dances", "Friday");
        Assert.Equal(["10.mp3"], InPlaylist(friday.Id));
        await window.UndoAsync();
        Assert.Equal(["02.mp3", "10.mp3", "02.mp3", "09.mp3"], InPlaylist(friday.Id));
        await window.UndoAsync();
        Assert.Equal(["02.mp3", "10.mp3", "02.mp3"], InPlaylist(friday.Id));

        _name = "Saturday";
        await ChooseAsync(window, "PlaylistsMenu", "New playlist…");
        var saturday = _database.GetPlaylists().Single(p => p.Name == "Saturday");
        Assert.Equal(2, InPlaylist(saturday.Id).Count);
        Assert.Contains(window.LibraryItems, i => i.Name == "Saturday");
        await window.UndoAsync();
        await SettledAsync(window);
        Assert.DoesNotContain(_database.GetPlaylists(), p => p.Name == "Saturday");
        Assert.DoesNotContain(window.LibraryItems, i => i.Name == "Saturday");
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_playlist_thats_open_shows_what_goes_out_of_it()
    {
        var friday = _database.CreatePlaylist("Friday");
        _database.AddToPlaylist(friday.Id, [Corner, Splanky]);
        var window = await WindowAsync();
        window.OpenItem(window.LibraryItems.Single(i => i.Name == "Friday"));
        await SettledAsync(window);
        await SelectAsync(window, "Splanky");
        await ChooseAsync(window, "PlaylistsMenu", "Friday");
        Assert.Equal(["Corner Pocket"], window.Songs.Select(r => r.Title));
        await window.UndoAsync();
        await SettledAsync(window);
        Assert.Equal(["Corner Pocket", "Splanky"], window.Songs.Select(r => r.Title));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_heart_in_the_table_is_tapped()
    {
        var window = await WindowAsync();
        window.UpdateLayout();
        Button Cell(string what) => window.GetVisualDescendants().OfType<DataGridRow>().Single(r => (r.DataContext as SongRow)?.Title == "Splanky")
            .GetVisualDescendants().OfType<Button>().Single(b => (string?)b.Tag == what);
        async Task TapAsync(string what)
        {
            var cell = Cell(what);
            var at = cell.TranslatePoint(new Point(cell.Bounds.Width / 2, cell.Bounds.Height / 2), window)!.Value;
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            await SettledAsync(window);
        }
        await TapAsync("heart");
        Assert.Equal(Rating.Loved, _database.GetMarks(Splanky).Rating);
        await TapAsync("heart");
        Assert.Equal(Rating.Rejected, _database.GetMarks(Splanky).Rating);
        Assert.Null(window.Heard);   // two taps aren't a double-click on the song
        await TapAsync("heart");
        Assert.Equal(Rating.Unrated, _database.GetMarks(Splanky).Rating);
        window.Close();
    }

    // ───────────── When it can't ─────────────

    [AvaloniaFact]
    public async Task Nothing_is_given_while_GZJam_is_open()
    {
        var window = await WindowAsync();
        await SelectAsync(window, "Splanky");
        await PressAsync(window, Key.Enter);
        await PressAsync(window, Key.H);
        _gzjamOpen = true;
        window.Tick();
        Assert.False(Part<WrapPanel>(window, "MarksRow").IsEnabled);
        Menu(window, "LabelsMenu");
        Assert.False(Part<MenuItem>(window, "LabelsMenu").IsEnabled);
        await PressAsync(window, Key.X);
        Assert.Equal("Close GZJam to change this here: it's kept in its library.", Said(window));
        await window.UndoAsync();
        Assert.Equal(Rating.Loved, _database.GetMarks(Splanky).Rating);
        _gzjamOpen = false;
        window.Tick();
        await window.UndoAsync();
        Assert.Equal(Rating.Unrated, _database.GetMarks(Splanky).Rating);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_song_GZJam_doesnt_have_gets_nothing()
    {
        string elsewhere = Path.Combine(_folder, "Downloads");
        TestMp3.Write(Path.Combine(elsewhere, "New.mp3"), new(Title: "New", Artist: "Someone"));
        var window = await WindowAsync();
        await window.OpenFolderAsync(elsewhere);
        await SettledAsync(window);
        await SelectAsync(window, "New");
        Assert.Equal(["Hearts, labels and playlists are for songs in GZJam's library."], Menu(window, "LabelsMenu"));
        await PressAsync(window, Key.Enter);
        Assert.False(Part<WrapPanel>(window, "MarksRow").IsEnabled);
        await PressAsync(window, Key.H);
        Assert.Equal(Rating.Unrated, _database.GetMarks(Path.Combine(elsewhere, "New.mp3")).Rating);
        window.Close();
    }

    [Fact]
    public void A_servers_song_is_starred_there_too_unless_that_server_isnt_told()
    {
        Assert.Empty(GZJamSettings.ServersNotSentHearts(Path.Combine(_folder, "none.json")));
        string settings = Path.Combine(_folder, "settings.json");
        File.WriteAllText(settings, "{ \"ServerHeartsNotSent\": [3, 7] }");
        Assert.Equal([3L, 7L], GZJamSettings.ServersNotSentHearts(settings).Order());

        var server = _database.AddServer("Home", "http://localhost:4533", "dj");
        _database.SaveServerSong(new ServerSongCopy(server.Id, "s1", Splanky, 1, null, true), DateTime.UtcNow);
        var job = MarkJob.Rate(_database, [Splanky, Corner], Rating.Loved, new HashSet<long>(), "");
        Assert.Equal([("s1", true)], _database.GetServerHeartsOut(server.Id));
        job.Undo();
        Assert.Equal([("s1", false)], _database.GetServerHeartsOut(server.Id));
        _database.ForgetServerHeartsOut(server.Id);
        MarkJob.Rate(_database, [Splanky], Rating.Loved, new HashSet<long> { server.Id }, "");
        Assert.Empty(_database.GetServerHeartsOut(server.Id));
    }

    // ───────────── The table ─────────────

    [AvaloniaFact]
    public async Task Columns_are_turned_off_and_stay_off()
    {
        var window = await WindowAsync();
        DataGridColumn Column(MainWindow w, string name) => Part<DataGrid>(w, "SongGrid").Columns.Single(c => (c.Header as string) == name);
        Assert.StartsWith("Today", Row(window, "Splanky").Added);
        Assert.DoesNotContain("Title", Part<MenuItem>(window, "ColumnsMenu").Items.OfType<MenuItem>().Select(i => (string)i.Header!));
        window.ShowColumn(Column(window, "Added"), false);
        window.ShowColumn(Column(window, "Genre"), false);
        window.ShowColumn(Column(window, "Genre"), true);
        window.Close();

        var again = await WindowAsync();
        Assert.Equal((false, true, true), (Column(again, "Added").IsVisible, Column(again, "Genre").IsVisible, Column(again, "Labels").IsVisible));
        Assert.Null(Row(again, "Splanky").AddedUtc);   // and nothing's read for it
        File.SetCreationTimeUtc(Corner, DateTime.UtcNow.AddDays(-40));
        again.ShowColumn(Column(again, "Added"), true);
        Column(again, "Added").Sort(ListSortDirection.Ascending);
        await SettledAsync(again);
        if (!OperatingSystem.IsLinux())   // which keeps no created date to set
            Assert.Equal("Corner Pocket", again.Songs[0].Title);
        again.Close();
    }

    [AvaloniaFact]
    public async Task Columns_dragged_stay_where_they_were_put_in_Library_and_in_Files()
    {
        var window = await WindowAsync();
        List<string> Order(MainWindow w) => Part<DataGrid>(w, "SongGrid").Columns.OrderBy(c => c.DisplayIndex).Select(c => c.Header as string ?? "").ToList();
        void Drag(MainWindow w, string name, int to)
        {
            var grid = Part<DataGrid>(w, "SongGrid");
            grid.Columns.Single(c => (c.Header as string) == name).DisplayIndex = to;
            w.KeepColumns();   // as the table says once one is let go
        }
        Drag(window, "Genre", 5);
        await window.OpenFolderAsync(In("April"));
        await SettledAsync(window);
        Drag(window, "File name", 7);
        var files = Order(window);
        window.Close();

        var again = await WindowAsync();
        Assert.Equal((5, files.Count - 4), (Order(again).IndexOf("Genre"), Order(again).IndexOf("File name")));
        await again.OpenFolderAsync(In("April"));
        await SettledAsync(again);
        Assert.Equal(files, Order(again));
        again.Close();
    }

    [AvaloniaTheory]
    [InlineData(false, 1360, 820)]
    [InlineData(true, 1360, 820)]
    [InlineData(true, 900, 520)]
    public async Task The_marks_fit_their_window(bool dark, int width, int height)
    {
        _database.AddLabel([Splanky], "Lindy");
        _database.AddLabel([Splanky, Corner], "Big band");
        _database.SetRating([Splanky], Rating.Loved);
        _database.SetRating([Corner], Rating.Rejected);
        _database.SetEnergy([Splanky], Energy.Medium);
        var window = await WindowAsync();
        window.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        (window.Width, window.Height) = (width, height);
        await SelectAsync(window, "Splanky");
        await PressAsync(window, Key.Enter);
        window.UpdateLayout();
        bool low = height < 640;
        var marks = Part<WrapPanel>(window, "MarksRow");
        Assert.Equal(low, Part<Button>(window, "MarksKey").IsVisible);
        if (low)
        {
            Part<Button>(window, "MarksKey").Flyout!.ShowAt(Part<Button>(window, "MarksKey"));
            Dispatcher.UIThread.RunJobs();
        }
        Assert.True(marks.IsEffectivelyVisible && marks.Bounds.Height is > 20 and < 48, $"marks {marks.Bounds}");
        Assert.Equal(["Big band", "Lindy"], Part<LabelChips>(window, "HeardLabels").ItemsSource!.Cast<string>());
        using var frame = window.CaptureRenderedFrame();
        string shots = Path.Combine(Path.GetTempPath(), "gzjam-screenshots");
        Directory.CreateDirectory(shots);
        frame!.Save(Path.Combine(shots, $"gzcrate-marks-{(dark ? "dark" : "light")}-{width}.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        window.Close();
    }
}
