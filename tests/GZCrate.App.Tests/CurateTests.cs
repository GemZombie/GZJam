using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GZCrate.App.Look;
using GZJam.Audio;
using GZJam.Library;
using GZJam.Testing;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>GZJam's Filter menu, BPM put right and versions of one song, in GZCrate (#597).</summary>
public sealed class CurateTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-curate-").FullName;
    private readonly string _music;
    private readonly LibraryDatabase _database;
    private readonly QuietSongs _player = new();
    private bool _gzjamOpen;
    private string? _name;

    public CurateTests()
    {
        _database = new LibraryDatabase(Path.Combine(_folder, "library.db"));
        _music = Path.GetFullPath(Path.Combine(_folder, "Music"));
        Directory.CreateDirectory(_music);
        Write("Basie/1.mp3", "April in Paris", "April in Paris", "142", 1956);
        Write("Basie/2.mp3", "Corner Pocket", "April in Paris", "132", 1956);
        Write("Atomic/1.mp3", "Splanky", "The Atomic Mr. Basie", "128", 1958);
        Write("Live/1.mp3", "Splanky (Live)", "Live at the Sands", "260", 1966);
        Write("Best/1.mp3", "Splankey", "The Best of Basie", "129", 1962);
        new LibraryScanner(_database).Scan(_database.AddRoot(_music), cancellationToken: Token);
    }

    private void Write(string path, string title, string album, string bpm, int year) =>
        TestMp3.Write(In(path), new(Title: title, Artist: "Count Basie", Album: album, Bpm: bpm, Year: year));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string In(string relative) => Path.Combine(_music, relative.Replace('/', Path.DirectorySeparatorChar));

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
        };
        window.Tree.Places = window.Tree.Sticks = () => [];
        if (size is { } wanted)
            (window.Width, window.Height) = (wanted.Width, wanted.Height);
        window.Show();
        await window.AlbumsLoaded;
        await SettledAsync(window);
        return window;
    }

    private static T Part<T>(MainWindow window, string name) where T : Control => window.FindControl<T>(name)!;

    private static SongRow Row(MainWindow window, string title) => window.Songs.Single(r => r.Title == title);

    private static string? Said(MainWindow window) => Part<TextBlock>(window, "StatusText").Text;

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
        }
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task SelectAsync(MainWindow window, params string[] titles)
    {
        var grid = Part<DataGrid>(window, "SongGrid");
        grid.SelectedItems.Clear();
        foreach (string title in titles)
            grid.SelectedItems.Add(Row(window, title));
        grid.Focus();
        await SettledAsync(window);
    }

    private static async Task PressAsync(MainWindow window, Key key, RawInputModifiers with = RawInputModifiers.None)
    {
        window.KeyPress(key, with, PhysicalKey.None, null);
        window.KeyRelease(key, with, PhysicalKey.None, null);
        await SettledAsync(window);
    }

    private static async Task ClickAsync(MainWindow window, string button)
    {
        var key = Part<Button>(window, button);
        Assert.True(key.IsEnabled, button);
        key.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, key));
        await SettledAsync(window);
    }

    private static string Name(object? item) => item is not MenuItem menu ? "-" : (menu.Header as TextBlock)?.Text ?? ((string)menu.Header!).Replace("_", "", StringComparison.Ordinal);

    private static async Task ChooseAsync(MainWindow window, IEnumerable<object?> items, params string[] names)
    {
        MenuItem? item = null;
        foreach (string name in names)
        {
            item = items.OfType<MenuItem>().Single(i => Name(i) == name);
            Assert.True(item.IsEnabled, name);
            items = item.Items;
        }
        item!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
        await SettledAsync(window);
    }

    /// <summary>One of the Songs menu's menus, as it opens.</summary>
    private static ItemCollection Menu(MainWindow window, string menu)
    {
        var songs = Part<MenuItem>(window, "SongsMenu");
        songs.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, songs));
        return Part<MenuItem>(window, menu).Items;
    }

    private static MenuFlyout OpenFilter(MainWindow window)
    {
        var flyout = (MenuFlyout)Part<Button>(window, "FilterKey").Flyout!;
        Part<Button>(window, "FilterKey").Focus();
        window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.None, null);
        window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(flyout.IsOpen);
        return flyout;
    }

    private static async Task FilterAsync(MainWindow window, params string[] names)
    {
        var flyout = OpenFilter(window);
        await ChooseAsync(window, flyout.Items, names);
        flyout.Hide();
        await SettledAsync(window);
    }

    // ───────────── The Filter menu ─────────────

    [AvaloniaFact]
    public async Task Filters_from_the_menu_are_written_in_the_box_and_the_key_is_lit_while_one_is_there()
    {
        _database.AddLabel([In("Basie/2.mp3")], "Slow_er");
        _database.SetEnergy([In("Basie/1.mp3")], Energy.High);
        var window = await WindowAsync();
        var (box, key) = (Part<SearchField>(window, "SongSearchBox"), Part<Avalonia.Controls.Primitives.ToggleButton>(window, "FilterKey"));
        Assert.False(key.IsChecked);

        await FilterAsync(window, "BPM", "Medium (100–160)");
        Assert.Equal("bpm:100-160", box.Text);
        Assert.Equal(4, window.Songs.Count);
        Assert.True(key.IsChecked);

        await FilterAsync(window, "Energy", "High");
        Assert.Equal("bpm:100-160 energy:high", box.Text);
        Assert.Equal(["April in Paris"], window.Songs.Select(s => s.Title));

        await FilterAsync(window, "Energy", "Any energy");
        await FilterAsync(window, "BPM", "Any BPM");
        Assert.Equal("", box.Text);
        Assert.False(key.IsChecked);

        await FilterAsync(window, "Label", "Slow_er  (1)");
        Assert.Equal(["Corner Pocket"], window.Songs.Select(s => s.Title));
        box.Text = "corner";
        await SettledAsync(window);
        Assert.False(key.IsChecked);
        await FilterAsync(window, "Search only in", "Title");
        Assert.Equal("title:corner", box.Text);
        box.Text = "";
        await FilterAsync(window, "Year", "1960s  (2)");
        Assert.Equal("year:1960-1969", box.Text);
        Assert.Equal(2, window.Songs.Count);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Songs_near_the_one_heard_are_found_by_its_BPM()
    {
        var window = await WindowAsync();
        var flyout = OpenFilter(window);
        var near = ((MenuItem)flyout.Items[0]!).Items.OfType<MenuItem>().First();
        Assert.Equal(("Near the song you hear", false), (Name(near), near.IsEnabled));
        flyout.Hide();
        await window.ListenAsync(Row(window, "Splanky"));
        await FilterAsync(window, "BPM", "Near the song you hear (128 BPM)");
        Assert.Equal("~bpm:128", Part<SearchField>(window, "SongSearchBox").Text);
        Assert.Equal(["Corner Pocket", "Splankey", "Splanky"], window.Songs.Select(s => s.Title).Order());
        window.Close();
    }

    // ───────────── BPM ─────────────

    private double? Bpm(string path) => _database.FindTrack(In(path))!.Bpm;

    [AvaloniaFact]
    public async Task A_BPM_is_halved_doubled_and_typed_with_Undo_and_never_in_the_file()
    {
        var bytes = File.ReadAllBytes(In("Live/1.mp3"));
        var window = await WindowAsync();
        await SelectAsync(window, "Splanky (Live)");
        await ChooseAsync(window, Menu(window, "BpmMenu"), "Halve it: 260 to 130");
        Assert.Equal(130, Bpm("Live/1.mp3"));
        Assert.Equal("130", Row(window, "Splanky (Live)").Bpm);
        Assert.Equal("“Splanky (Live)”: 130 BPM.", Said(window));

        _name = "131.5";
        await ChooseAsync(window, Menu(window, "BpmMenu"), "Type it…");
        Assert.Equal(131.5, Bpm("Live/1.mp3"));
        _name = "fast";
        await ChooseAsync(window, Menu(window, "BpmMenu"), "Type it…");
        Assert.Equal("“fast” isn't a BPM: type a number like 156 or 128.5.", Said(window));
        Assert.Equal(131.5, Bpm("Live/1.mp3"));

        await window.UndoAsync();
        Assert.Equal(130, Bpm("Live/1.mp3"));
        await window.UndoAsync();
        Assert.Equal(260, Bpm("Live/1.mp3"));
        Assert.Equal("260", Row(window, "Splanky (Live)").Bpm);
        Assert.Equal(bytes, File.ReadAllBytes(In("Live/1.mp3")));

        // Several, each its own.
        await SelectAsync(window, "April in Paris", "Splanky");
        await ChooseAsync(window, Menu(window, "BpmMenu"), "Double it");
        Assert.Equal((284, 256), (Bpm("Basie/1.mp3"), Bpm("Atomic/1.mp3")));
        Assert.Equal("2 songs: twice the BPM.", Said(window));
        // One that GZJam changed since keeps that.
        _database.SetManualBpm([In("Atomic/1.mp3")], 127);
        await window.UndoAsync();
        Assert.Equal((142, 127), (Bpm("Basie/1.mp3"), Bpm("Atomic/1.mp3")));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_BPM_tapped_along_with_the_song_heard_is_its_own()
    {
        var window = await WindowAsync();
        await SelectAsync(window, "Corner Pocket");   // not the one heard
        await window.ListenAsync(Row(window, "Splanky (Live)"));
        var panel = (Flyout)Part<Button>(window, "BpmKey").Flyout!;
        Assert.Equal("260", Part<TextBlock>(window, "BpmText").Text);

        // Held down, T is one tap.
        window.KeyPress(Key.T, RawInputModifiers.None, PhysicalKey.None, null);
        window.KeyPress(Key.T, RawInputModifiers.None, PhysicalKey.None, null);
        window.KeyRelease(Key.T, RawInputModifiers.None, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(panel.IsOpen);
        Assert.Equal("1 tap: keep going", Part<TextBlock>(window, "TapDetail").Text);
        Assert.False(Part<Button>(window, "TapSetButton").IsEnabled);

        for (int i = 0; i < 9; i++)
            window.Tap(TimeSpan.FromSeconds(1000 + i * 60 / 130.0));
        Assert.Equal("130", Part<TextBlock>(window, "TapBpm").Text);
        Assert.Equal("9 taps · steady", Part<TextBlock>(window, "TapDetail").Text);
        await PressAsync(window, Key.Space);   // on the pad it taps: the song plays on
        Assert.True(_player.Playing);
        for (int i = 0; i < 9; i++)
            window.Tap(TimeSpan.FromSeconds(9000 + i * 60 / 130.0));
        await PressAsync(window, Key.Enter);
        Assert.False(panel.IsOpen);
        Assert.Equal((130, 132), (Bpm("Live/1.mp3"), Bpm("Basie/2.mp3")));
        Assert.Equal("130", Part<TextBlock>(window, "BpmText").Text);
        Assert.True(Part<DataGrid>(window, "SongGrid").IsKeyboardFocusWithin);   // back where it was

        await PressAsync(window, Key.Z, RawInputModifiers.Control);
        Assert.Equal(260, Bpm("Live/1.mp3"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Taps_for_one_song_are_never_given_to_the_next()
    {
        var window = await WindowAsync();
        await window.ListenAsync(Row(window, "Splanky"));
        ((Flyout)Part<Button>(window, "BpmKey").Flyout!).ShowAt(Part<Button>(window, "BpmKey"));
        for (int i = 0; i < 9; i++)
            window.Tap(TimeSpan.FromSeconds(1000 + i * 0.5));
        await window.ListenAsync(Row(window, "Corner Pocket"));
        Assert.Equal("–", Part<TextBlock>(window, "TapBpm").Text);
        window.SetTapped();
        await SettledAsync(window);
        Assert.Equal((128, 132), (Bpm("Atomic/1.mp3"), Bpm("Basie/2.mp3")));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Songs_are_listened_to_again_in_a_range_and_Undo_puts_back_what_was_there()
    {
        string live = In("Live/1.mp3"), atomic = In("Atomic/1.mp3");
        var before = Analysis(261);
        _database.SaveAnalysis(live, FileVersion.Of(live)!.Value, before);
        _database.SetManualBpm([live], 99);
        var window = await WindowAsync();
        window.ListenForBpm = (path, range, _) => path == atomic ? throw new IOException("no") : Analysis(range == new BpmRange(100, 160) ? 130 : 261);
        await SelectAsync(window, "Splanky (Live)", "Splanky", "Corner Pocket");
        await ChooseAsync(window, Menu(window, "BpmMenu"), "Medium (100–160)");
        Assert.Equal("Listened for the BPM of 2 songs again. 1 song couldn't be read.", Said(window));
        Assert.Equal((130, 130, 128), (Bpm("Live/1.mp3"), Bpm("Basie/2.mp3"), Bpm("Atomic/1.mp3")));
        Assert.Equal("130", Row(window, "Splanky (Live)").Bpm);
        Assert.Equal(new BpmRange(100, 160), _database.GetBpmRange(live));

        await window.UndoAsync();
        Assert.Equal((99, 132), (Bpm("Live/1.mp3"), Bpm("Basie/2.mp3")));
        Assert.Null(_database.GetBpmRange(live));
        Assert.Equal(261, _database.GetAnalysis(live, FileVersion.Of(live)!.Value)!.Bpm);

        // Back to automatic: GZJam's own is there already, so nothing is listened to.
        window.ListenForBpm = (_, _, _) => throw new InvalidOperationException();
        await SelectAsync(window, "Splanky (Live)");
        await ChooseAsync(window, Menu(window, "BpmMenu"), "Automatic");
        Assert.Null(_database.GetManualBpm(live));
        Assert.Equal("“Splanky (Live)”: 260 BPM.", Said(window));   // the tag's
        window.Close();
    }

    [AvaloniaFact]
    public async Task Listening_stops_when_GZJam_opens_and_writes_nothing_more()
    {
        var window = await WindowAsync();
        using var listening = new SemaphoreSlim(0);
        window.ListenForBpm = (_, _, stop) =>
        {
            listening.Release();
            stop.WaitHandle.WaitOne(TimeSpan.FromSeconds(20));
            return Analysis(130);
        };
        window.FindBpm([Row(window, "Splanky (Live)")], new BpmRange(100, 160));
        for (int i = 0; i < 400 && listening.CurrentCount == 0; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10, Token);
        }
        _gzjamOpen = true;
        window.Tick();
        await SettledAsync(window);
        Assert.Equal(260, Bpm("Live/1.mp3"));
        Assert.Null(_database.GetBpmRange(In("Live/1.mp3")));
        Assert.Contains("Stopped when GZJam opened", Said(window));
        window.Close();
    }

    [Fact]
    public void A_song_is_really_listened_to()
    {
        string path = In("Basie/1.mp3");
        var found = MainWindow.ListenWith(path, null, Token);
        Assert.True(found.Length > TimeSpan.Zero);
        Assert.NotNull(found.Waveform);
    }

    private static StoredAnalysis Analysis(double bpm) =>
        new(TrackAnalyzer.Version, TimeSpan.FromMinutes(3), TimeSpan.Zero, TimeSpan.FromMinutes(3), bpm, null);

    // ───────────── Versions ─────────────

    [AvaloniaFact]
    public async Task Versions_are_heard_from_the_menu_and_one_is_played_first()
    {
        var window = await WindowAsync();
        Assert.Equal(("2", "2", ""), (Row(window, "Splanky").Versions, Row(window, "Splanky (Live)").Versions, Row(window, "Corner Pocket").Versions));
        await SelectAsync(window, "Splanky");
        var menu = Menu(window, "VersionsMenu");
        Assert.StartsWith("2 versions", Name(menu[0]));
        string live = Name(menu.OfType<MenuItem>().Single(i => Name(i).Contains("Sands", StringComparison.Ordinal)));
        await ChooseAsync(window, menu, live);
        Assert.Equal(In("Live/1.mp3"), window.Heard);

        await SelectAsync(window, "Splanky (Live)");
        await ChooseAsync(window, Menu(window, "VersionsMenu"), "Play this version first in GZJam");
        Assert.Equal(In("Live/1.mp3"), _database.VersionsOf(Row(window, "Splanky").Track.VersionKey!)[0].Path);
        Assert.Equal("“Splanky (Live)” from Live at the Sands is played first.", Said(window));
        Assert.True(Menu(window, "VersionsMenu").OfType<MenuItem>().Single(i => Name(i) == "Play this version first in GZJam").IsChecked);

        // The other takes it, and Undo gives it back.
        await SelectAsync(window, "Splanky");
        await ChooseAsync(window, Menu(window, "VersionsMenu"), "Play this version first in GZJam");
        Assert.False(Row(window, "Splanky (Live)").Track.IsFirstVersion);
        await window.UndoAsync();
        Assert.True(_database.VersionChoiceOf(In("Live/1.mp3"))!.First);
        Assert.True(Row(window, "Splanky (Live)").Track.IsFirstVersion);
        await window.UndoAsync();
        Assert.Null(_database.VersionChoiceOf(In("Live/1.mp3")));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Versions_GZJam_missed_are_joined_and_one_that_is_not_is_split_off()
    {
        var window = await WindowAsync();
        await SelectAsync(window, "Splankey", "Splanky");
        await ChooseAsync(window, Menu(window, "VersionsMenu"), "Versions of one song");
        Assert.Equal(["3", "3", "3"], new[] { "Splanky", "Splankey", "Splanky (Live)" }.Select(t => Row(window, t).Versions));
        Assert.Equal("2 songs are versions of “Splanky” now.", Said(window));
        Assert.False(Menu(window, "VersionsMenu").OfType<MenuItem>().Single(i => Name(i) == "Versions of one song").IsEnabled);   // they are already

        await SelectAsync(window, "Splanky (Live)");
        await ChooseAsync(window, Menu(window, "VersionsMenu"), "Not a version of this song");
        Assert.Equal(["2", "2", ""], new[] { "Splanky", "Splankey", "Splanky (Live)" }.Select(t => Row(window, t).Versions));

        await window.UndoAsync();
        Assert.Equal("3", Row(window, "Splanky").Versions);
        await window.UndoAsync();
        Assert.Equal(["2", "", "2"], new[] { "Splanky", "Splankey", "Splanky (Live)" }.Select(t => Row(window, t).Versions));
        Assert.Null(_database.VersionChoiceOf(In("Best/1.mp3")));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Sorted_by_versions_each_songs_are_together_on_top()
    {
        var window = await WindowAsync();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Part<DataGrid>(window, "SongGrid").Columns.Single(c => c.Header as string == "Versions").Sort(System.ComponentModel.ListSortDirection.Ascending);
        await SettledAsync(window);
        Assert.Equal(["Splanky", "Splanky (Live)"], window.Songs.Take(2).Select(s => s.Title).Order());
        window.Close();
    }

    [AvaloniaFact]
    public async Task Nothing_of_it_changes_while_GZJam_is_open()
    {
        _gzjamOpen = true;
        var window = await WindowAsync();
        await SelectAsync(window, "Splanky");
        _ = Menu(window, "BpmMenu");
        Assert.False(Part<MenuItem>(window, "BpmMenu").IsEnabled);
        Assert.False(Part<MenuItem>(window, "VersionsMenu").IsEnabled);
        window.TimesBpm([Row(window, "Splanky")], 2);
        await SettledAsync(window);
        Assert.Equal(128, Bpm("Atomic/1.mp3"));
        Assert.False(OpenFilter(window).Items.OfType<MenuItem>().Single(i => Name(i) == "Save as smart playlist…").IsEnabled);
        window.Close();
    }

    // ───────────── How it looks ─────────────

    [AvaloniaTheory]
    [InlineData("Dark", 1360, 820)]
    [InlineData("Light", 1360, 820)]
    [InlineData("Dark", 900, 560)]
    public async Task How_it_looks(string theme, int width, int height)
    {
        Application.Current!.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        try
        {
            _database.AddLabel([In("Basie/2.mp3")], "Slow");
            var window = await WindowAsync(new Size(width, height));
            await SelectAsync(window, "Splanky (Live)");
            await window.ListenAsync(Row(window, "Splanky (Live)"));
            window.KeyPress(Key.T, RawInputModifiers.None, PhysicalKey.None, null);
            window.KeyRelease(Key.T, RawInputModifiers.None, PhysicalKey.None, null);
            for (int i = 0; i < 9; i++)
                window.Tap(TimeSpan.FromSeconds(1000 + i * 60 / 130.4));
            Save(window, $"gzcrate-curate-{theme}-{width}-tap");
            // All of it on screen, with room to spare for wider fonts.
            foreach (string name in new[] { "TapPad", "TapSetButton", "FindBpmKey" })
            {
                var part = Part<Control>(window, name);
                var at = part.TranslatePoint(new Point(part.Bounds.Width, part.Bounds.Height), TopLevel.GetTopLevel(part)!)!.Value;
                Assert.True(part.Bounds.Width > 0 && at.X <= width && at.Y <= height, $"{name} ends at {at}");
            }
            ((Flyout)Part<Button>(window, "BpmKey").Flyout!).Hide();
            var flyout = OpenFilter(window);
            ((MenuItem)flyout.Items[4]!).IsSubMenuOpen = true;
            Save(window, $"gzcrate-curate-{theme}-{width}-filter");
            flyout.Hide();
            var menu = Part<DataGrid>(window, "SongGrid").ContextMenu!;
            var row = Part<DataGrid>(window, "SongGrid").GetVisualDescendants().OfType<DataGridRow>().Single(r => r.DataContext == Row(window, "Splanky (Live)"));
            var point = row.TranslatePoint(new Point(190, row.Bounds.Height / 2), window)!.Value;
            window.MouseDown(point, MouseButton.Right);
            window.MouseUp(point, MouseButton.Right);
            Dispatcher.UIThread.RunJobs();
            Assert.True(menu.IsOpen);
            Part<MenuItem>(window, "SongsVersionsItem").IsSubMenuOpen = true;
            Save(window, $"gzcrate-curate-{theme}-{width}-versions");
            Part<MenuItem>(window, "SongsVersionsItem").IsSubMenuOpen = false;
            Part<MenuItem>(window, "SongsBpmItem").IsSubMenuOpen = true;
            Save(window, $"gzcrate-curate-{theme}-{width}-bpm");
            menu.Close();
            window.Close();
        }
        finally
        {
            Application.Current.RequestedThemeVariant = ThemeVariant.Default;
        }
    }

    private static void Save(MainWindow window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "gzjam-screenshots")).FullName, name + ".png"), new PngBitmapEncoderOptions());
    }
}
