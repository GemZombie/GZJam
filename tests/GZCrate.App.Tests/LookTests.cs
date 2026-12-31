using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GZCrate.App.Look;
using GZJam.Library;
using GZJam.Testing;
using Microsoft.Data.Sqlite;
using SkiaSharp;

namespace GZCrate.App.Tests;

/// <summary>GZCrate's look (#550): GZJam's parts in slate or aluminum. Renders the windows, in both, to look over.</summary>
public sealed class LookTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-look-").FullName;
    private readonly LibraryDatabase _database;

    public LookTests()
    {
        _database = new LibraryDatabase(Path.Combine(_folder, "library.db"));
        var root = _database.AddRoot(Directory.CreateDirectory(Path.Combine(_folder, "Music")).FullName);
        Album("Count Basie/April in Paris", "Count Basie", "April in Paris", 1956, new SKColor(0x23, 0x48, 0x5C), "April in Paris", "Corner Pocket", "Shiny Stockings");
        Album("Count Basie/The Atomic Mr. Basie", "Count Basie", "The Atomic Mr. Basie", 1958, new SKColor(0xC8, 0x45, 0x2F),
            "The Kid from Red Bank", "Duet", "After Supper", "Flight of the Foo Birds", "Double-O", "Teddy the Toad", "Whirly-Bird", "Midnite Blue", "Splanky", "Fantail", "Li'l Darlin'");
        Album("Ella Fitzgerald/Ella and Basie", "Ella Fitzgerald", "Ella and Basie!", 1963, new SKColor(0x2F, 0x5D, 0x50), "Honeysuckle Rose", "Shiny Stockings");
        Album("Lucky Millinder/Apollo Jump", "Lucky Millinder", "Apollo Jump", 1983, new SKColor(0xD9, 0xA4, 0x41), "Apollo Jump", "Mason Flyer");
        for (int n = 1; n <= 6; n++)
            Album($"Various/Swing Vol {n}", "Various", $"Swing Vol {n}", null, null, $"Song {n}", $"Another {n}");
        new LibraryScanner(_database).Scan(root, cancellationToken: TestContext.Current.CancellationToken);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private void Album(string folder, string artist, string album, int? year, SKColor? cover, params string[] titles)
    {
        for (int i = 0; i < titles.Length; i++)
            TestMp3.Write(Path.Combine(_folder, "Music", folder, $"{i + 1:00} {titles[i]}.mp3"),
                new(Title: titles[i], Artist: artist, Album: album, Track: year is null ? null : i + 1, Year: year, Genre: "Swing"));
        if (cover is { } color)
            File.WriteAllBytes(Path.Combine(_folder, "Music", folder, "folder.jpg"), FakeMusicBrainz.Picture(200, 200, color));
    }

    private async Task<MainWindow> WindowAsync(string theme, bool gzjamOpen = false)
    {
        Application.Current!.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        SqliteConnection.ClearAllPools();
        var window = new MainWindow(LibraryStatus.Of(_database.DatabasePath), () => gzjamOpen);
        window.Show();
        await window.AlbumsLoaded;
        window.FindControl<ListBox>("AlbumList")!.SelectedItem = window.AllAlbums.Single(a => a.Songs.Count == 11);
        return window;
    }

    private static void Shot(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "gzjam-screenshots")).FullName, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    /// <summary>In the menu bar's menus, a right-click menu and a key's menu, the words start as far in as the lines between them (#584).</summary>
    [AvaloniaFact]
    public async Task Menus_have_room_at_their_left_edge()
    {
        var window = await WindowAsync("Dark");
        var tools = window.FindControl<MenuItem>("TagsMenu")!;
        tools.Open();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(12, window.FindControl<MenuItem>("CaseMenu")!.Padding.Left);
        tools.Close();
        var songs = window.FindControl<ContextMenu>("SongMenu")!;
        songs.Open(window.FindControl<DataGrid>("SongGrid")!);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(12, window.FindControl<MenuItem>("SongsMoveItem")!.Padding.Left);
        songs.Close();
        var cover = window.FindControl<Button>("CoverButton")!;
        cover.Flyout!.ShowAt(cover);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(12, window.FindControl<MenuItem>("CoverChooseItem")!.Padding.Left);
        window.Close();
    }

    /// <summary>Save, where it goes and Revert, under the tags (#586): all of them seen, in the narrowest window and the widest letters.</summary>
    [AvaloniaTheory]
    [InlineData(1360, 820)]
    [InlineData(900, 520)]
    public async Task Save_and_its_keys_fit_under_the_tags(int width, int height)
    {
        var window = await WindowAsync("Dark");
        (window.Width, window.Height) = (width, height);
        Change(window, "Lindy hop", 5, 8, 10);
        window.UpdateLayout();
        var part = window.FindControl<Border>("SavePart")!;
        var words = part.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).ToList();
        Assert.Superset(new HashSet<string?> { "INTO THE FILES", "LIBRARY ONLY", "SAVE", "REVERT" }, words.Select(t => t.Text).ToHashSet());
        foreach (string name in (string[])["IntoFilesKey", "LibraryOnlyKey", "SaveButton", "RevertButton"])
        {
            var key = window.FindControl<Control>(name)!;
            var inside = (Control)key.GetVisualDescendants().OfType<StackPanel>().FirstOrDefault()! ?? key.GetVisualDescendants().OfType<TextBlock>().First();
            Assert.True(inside.DesiredSize.Width <= key.Bounds.Width - 4, $"{name}: {inside.DesiredSize.Width} in {key.Bounds.Width}");
            Assert.InRange(key.TranslatePoint(default, window)!.Value.Y + key.Bounds.Height, 0, height);
        }
        // The toolbar's words, or its icons alone in a narrow window, don't run into the key at its right.
        var tools = window.FindControl<DockPanel>("Toolbar")!;
        double needs = tools.Children.Sum(c => c.DesiredSize.Width);
        Assert.True(needs <= tools.Bounds.Width, $"toolbar {needs} in {tools.Bounds.Width}");
        TestContext.Current.TestOutputHelper?.WriteLine($"toolbar {needs} of {tools.Bounds.Width}; " + string.Join(", ", tools.Children.Select(c => c.DesiredSize.Width)));
        window.Close();
    }

    private static void Change(MainWindow window, string genre, params int[] rows)
    {
        var grid = window.FindControl<DataGrid>("SongGrid")!;
        grid.SelectedItems.Clear();
        foreach (int row in rows)
            grid.SelectedItems.Add(window.Songs[row]);
        Dispatcher.UIThread.RunJobs();
        window.Fields.Single(f => f.Field == SongFields.Genre).Text = genre;
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaTheory]
    [InlineData("Light", 1360, 820)]
    [InlineData("Dark", 1360, 820)]
    [InlineData("Dark", 900, 520)]
    public async Task The_songs_changed_are_counted_and_only_the_tag_changed_is_colored(string theme, int width, int height)
    {
        var window = await WindowAsync(theme);
        (window.Width, window.Height) = (width, height);
        Assert.False(window.FindControl<Button>("SaveButton")!.IsEnabled);
        Assert.Equal("No changes to save", window.FindControl<TextBlock>("PendingText")!.Text);
        Change(window, "Lindy hop", 5, 8, 10);
        Assert.Equal("3 songs changed, not saved", window.FindControl<TextBlock>("PendingText")!.Text);
        Assert.True(window.FindControl<Button>("SaveButton")!.IsEnabled);
        for (int i = 0; i < 40 && !window.GetVisualDescendants().OfType<GZJam.UI.Controls.AlbumArt>().Any(a => a.HasPicture); i++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);   // the covers come from their own thread
            Dispatcher.UIThread.RunJobs();
        }
        Shot(window, $"look-main-{width}-{theme}");

        Assert.True(window.TryFindResource("ChangedBrush", window.ActualThemeVariant, out var changed));
        IBrush? Color(string text) => window.FindControl<DataGrid>("SongGrid")!.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == text).Foreground;
        if (width > 1000)   // the narrow window's Genre column is out of sight
            Assert.Equal(((ISolidColorBrush)changed!).Color, ((ISolidColorBrush)Color("Lindy hop")!).Color);
        Assert.NotEqual(((ISolidColorBrush)changed!).Color, ((ISolidColorBrush)Color("Splanky")!).Color);
        window.Revert();
        Assert.False(window.FindControl<Button>("SaveButton")!.IsEnabled);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public async Task Every_tool_window_has_the_look(string theme)
    {
        var window = await WindowAsync(theme);
        var songs = window.Songs;
        var roots = _database.GetRoots();
        var recipe = new Recipe { Name = "New rips", Steps = [] };
        (string Name, Window Window)[] all =
        [
            ("rename", new RenameWindow(songs, roots, Path.Combine(_folder, "rename.json"))),
            ("case", new CaseWindow(songs)), ("replace", new ReplaceWindow(songs)), ("junk", new JunkWindow(songs)),
            ("names", new NamesToTagsWindow(songs)), ("covers", new CoversWindow(songs)), ("kinds", new TagKindsWindow(songs)),
            ("numbers", new TrackNumbersWindow(songs)), ("data", new GZJamDataWindow(songs)),
            ("add", new AddWindow(songs, Path.Combine(_folder, "Music"), null, false, roots, Path.Combine(_folder, "add.json"))),
            ("clean", new CleanWindow(songs, new CleanTests.QuietPlayer(), () => false)),
            ("lookup", new LookupWindow(new MusicBrainz(new HttpClient(new FakeMusicBrainz())), "The Atomic Mr. Basie", "Count Basie", null)),
            ("recipes", new RecipesWindow([recipe], Path.Combine(_folder, "recipes.json"), songs, roots)),
        ];
        foreach (var (name, tool) in all)
        {
            tool.Show();
            Shot(tool, $"look-{name}-{theme}");
            Assert.All(tool.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("accent")), key =>
                Assert.Contains(key.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == key.Content!.ToString()!.ToUpperInvariant()));
            tool.Close();
        }
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_year_and_the_track_share_a_line()
    {
        var window = await WindowAsync("Dark");
        Dispatcher.UIThread.RunJobs();
        double Top(string label)
        {
            var text = window.FindControl<ItemsControl>("TagFields")!.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == label);
            return text.TranslatePoint(default, window)!.Value.Y;
        }
        Assert.Equal(Top(SongFields.Describe(SongFields.Year)), Top(SongFields.Describe(SongFields.Track)));
        Assert.True(Top(SongFields.Describe(SongFields.Genre)) > Top(SongFields.Describe(SongFields.Track)));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Touch_mode_in_GZJam_gives_finger_sized_keys_and_rows()
    {
        string settings = Path.Combine(_folder, "settings.json");
        Assert.False(TouchSizes.IsOn(settings));
        File.WriteAllText(settings, """{ "TouchMode": false }""");
        Assert.False(TouchSizes.IsOn(settings));
        File.WriteAllText(settings, "not settings");
        Assert.False(TouchSizes.IsOn(settings));
        File.WriteAllText(settings, """{ "Volume": 1, "TouchMode": true }""");
        Assert.True(TouchSizes.IsOn(settings));

        var window = await WindowAsync("Dark");
        TouchSizes.Apply(window.Resources);   // the window's, so the other tests keep the usual sizes
        Shot(window, "look-touch");
        Assert.True(window.FindControl<Button>("SaveButton")!.Bounds.Height >= 42);
        Assert.True(window.FindControl<DataGrid>("SongGrid")!.GetVisualDescendants().OfType<DataGridRow>().First().Bounds.Height >= 42);
        window.Close();
    }
}
