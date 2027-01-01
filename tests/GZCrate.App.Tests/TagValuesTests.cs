using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GZJam.Library;
using GZJam.Testing;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>A tag the selected songs don't share lists the values they have, to give one of them to all (#606).</summary>
public sealed class TagValuesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-values-").FullName;
    private readonly LibraryDatabase _database;

    public TagValuesTests()
    {
        _database = new LibraryDatabase(Path.Combine(_folder, "library.db"));
        var root = _database.AddRoot(Directory.CreateDirectory(Path.Combine(_folder, "Music")).FullName);
        Write("1", new(Title: "Splanky", Artist: "Count Basie", Album: "The Atomic Mr. Basie", Year: 1958, Track: 9, Genre: "Swing"));
        Write("2", new(Title: "Fantail", Artist: "Count Basie", Album: "The Atomic Mr. Basie", Year: 1994, Track: 10, Genre: "Swing"));
        Write("3", new(Title: "Li'l Darlin'", Artist: "Count Basie & His Orchestra", Album: "The Atomic Mr. Basie", Year: 1958, Track: 11, Genre: "Swing"));
        Write("4", new(Title: "Duet", Artist: "Count Basie", Album: "The Atomic Mr. Basie", Track: 2, Genre: "Swing"));
        new LibraryScanner(_database).Scan(root, cancellationToken: TestContext.Current.CancellationToken);

        void Write(string name, TestMp3.Tags tags) => TestMp3.Write(Path.Combine(_folder, "Music", "Atomic", name + ".mp3"), tags);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private async Task<MainWindow> WindowAsync()
    {
        SqliteConnection.ClearAllPools();
        var window = new MainWindow(LibraryStatus.Of(_database.DatabasePath), () => false) { SaveSettingsFile = Path.Combine(_folder, "save.json") };
        window.Show();
        await window.AlbumsLoaded;
        window.Open(window.AllAlbums[0]);
        window.SongGrid.SelectAll();
        Settle(window);
        return window;
    }

    private static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static TagField Field(MainWindow window, string field) => window.Fields.Single(f => f.Field == field);

    private static TextBox Box(MainWindow window, string field) =>
        window.GetVisualDescendants().OfType<TextBox>().Single(b => b.DataContext is TagField f && f.Field == field);

    private static Button Arrow(MainWindow window, string field) => Box(window, field).GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("values"));

    /// <summary>The list open now.</summary>
    private static List<MenuItem> Listed(MainWindow window) =>
        window.GetVisualDescendants().OfType<MenuFlyoutPresenter>().Single().GetLogicalDescendants().OfType<MenuItem>().ToList();

    private static List<MenuItem> Press(MainWindow window, string field)
    {
        var arrow = Arrow(window, field);
        arrow.BringIntoView();
        Settle(window);
        var at = arrow.TranslatePoint(new Point(arrow.Bounds.Width / 2, arrow.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Settle(window);
        return Listed(window);
    }

    private static string Says(MenuItem item) => string.Join(" | ", ((Panel)item.Header!).Children.OfType<TextBlock>().Reverse().Select(t => t.Text));

    private static void Choose(MainWindow window, List<MenuItem> from, string says)
    {
        var item = from.Single(i => Says(i) == says);
        var at = item.TranslatePoint(new Point(20, item.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Settle(window);
    }

    private static IEnumerable<string?> Years(MainWindow window) => window.Songs.OrderBy(s => s.FileName).Select(s => s.Year);

    [AvaloniaFact]
    public async Task One_songs_value_is_given_to_all_of_them_swapped_for_another_and_taken_back()
    {
        var window = await WindowAsync();
        Assert.True(Arrow(window, SongFields.Year).IsVisible);
        Assert.False(Arrow(window, SongFields.Album).IsVisible);   // they share it
        var list = Press(window, SongFields.Year);
        Assert.Equal(["< keep > | each song's own", "1958 | 2 songs", "1994 | 1 song", "(empty) | 1 song"], list.Select(Says));
        Assert.Equal([true, false, false, false], list.Select(i => i.IsChecked));

        Choose(window, list, "1958 | 2 songs");
        Assert.Equal("1958", Box(window, SongFields.Year).Text);
        Assert.Equal(["1958", "1958", "1958", "1958"], Years(window));
        Assert.Equal(2, window.Songs.Count(s => s.IsChanged));   // the two that said otherwise
        Assert.True(window.FindControl<Button>("SaveButton")!.IsEnabled);

        // The list stays, to change your mind.
        list = Press(window, SongFields.Year);
        Assert.Equal(["< keep > | each song's own", "1958 | 2 songs", "1994 | 1 song", "(empty) | 1 song"], list.Select(Says));
        Assert.Equal([false, true, false, false], list.Select(i => i.IsChecked));
        Choose(window, list, "(empty) | 1 song");
        Assert.All(window.Songs, s => Assert.Null(s.Year));
        Choose(window, Press(window, SongFields.Year), "< keep > | each song's own");
        Assert.Equal(["1958", "1994", "1958", null], Years(window));
        Assert.Equal(SongTools.Keep, Box(window, SongFields.Year).Text);
        Assert.DoesNotContain(window.Songs, s => s.IsChanged);

        // Saved, they share it; undone, they don't.
        Choose(window, Press(window, SongFields.Year), "1958 | 2 songs");
        await window.SaveAsync();
        Settle(window);
        using (var file = TagLib.File.Create(Path.Combine(_folder, "Music", "Atomic", "2.mp3")))
            Assert.Equal(1958u, file.Tag.Year);
        window.SongGrid.SelectAll();
        Settle(window);
        Assert.False(Arrow(window, SongFields.Year).IsVisible);
        await window.UndoAsync();
        window.SongGrid.SelectAll();
        Settle(window);
        Assert.True(Arrow(window, SongFields.Year).IsVisible);
        Assert.Equal(["1958", "1994", "1958", null], Years(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task By_keyboard_what_was_typed_is_listed_too_and_one_song_has_no_list()
    {
        var window = await WindowAsync();
        var box = Box(window, SongFields.Artist);
        box.Focus();
        box.Text = "Basie";
        window.KeyPress(Key.Down, RawInputModifiers.Alt, PhysicalKey.ArrowDown, null);
        Settle(window);
        Assert.Equal(["< keep > | each song's own", "Count Basie | 3 songs", "Count Basie & His Orchestra | 1 song", "Basie | 4 songs"], Listed(window).Select(Says));
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Settle(window);
        Assert.Empty(window.GetVisualDescendants().OfType<MenuFlyoutPresenter>());
        Assert.True(box.IsKeyboardFocusWithin);
        Assert.Equal("Basie", box.Text);
        window.Revert();
        Settle(window);

        window.SongGrid.SelectedItem = null;
        window.SongGrid.SelectedItem = window.Songs[0];
        Settle(window);
        Assert.False(Arrow(window, SongFields.Year).IsVisible);
        Assert.False(Field(window, SongFields.Year).HasValues);
        window.Close();
    }

    [Fact]
    public void One_changed_by_a_tool_is_listed_after_what_was_saved_and_can_be_put_back()
    {
        var rows = _database.Search(null, cancellationToken: TestContext.Current.CancellationToken).Select(t => new SongRow(t)).ToList();
        var genre = TagField.All().Single(f => f.Field == SongFields.Genre);
        genre.Show(rows);
        Assert.False(genre.HasValues);
        rows[0].Set(SongFields.Genre, "Blues");   // a tool changed one
        genre.Show(rows);
        Assert.True(genre.HasValues);
        Assert.Equal([("Swing", 4), ("Blues", 1)], genre.Values());
        genre.KeepEach();
        Assert.Equal("Swing", genre.Text);
        Assert.False(rows[0].IsChanged);
    }

    /// <summary>Pressing the arrow moves the focus to its box, which scrolls into view under the mouse: the list opens all the same.</summary>
    [AvaloniaTheory]
    [InlineData(8)]
    [InlineData(14)]
    [InlineData(24)]
    public async Task The_arrow_of_a_box_half_out_of_sight_opens_its_list(double seen)
    {
        var window = await WindowAsync();
        (window.Width, window.Height) = (900, 560);
        Settle(window);
        var (box, arrow) = (Box(window, SongFields.Year), Arrow(window, SongFields.Year));
        Assert.InRange(arrow.Bounds.Height, box.Bounds.Height - 1, box.Bounds.Height + 1);
        var fields = box.FindAncestorOfType<ScrollViewer>()!;
        fields.Offset = new Vector(0, 0);
        Settle(window);
        fields.Offset = new Vector(0, box.TranslatePoint(new Point(0, seen), fields)!.Value.Y - fields.Bounds.Height);
        Settle(window);
        Assert.Equal(fields.Bounds.Height - seen, box.TranslatePoint(default, fields)!.Value.Y, 1);
        var at = arrow.TranslatePoint(new Point(arrow.Bounds.Width / 2, seen - 2), window)!.Value;
        window.MouseDown(at, MouseButton.Left);
        Settle(window);
        window.MouseUp(at, MouseButton.Left);
        Settle(window);
        Assert.Equal(4, Listed(window).Count);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("Dark", 1360, 820)]
    [InlineData("Light", 1360, 820)]
    [InlineData("Dark", 900, 560)]
    public async Task How_it_looks(string theme, int width, int height)
    {
        Application.Current!.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        try
        {
            var window = await WindowAsync();
            (window.Width, window.Height) = (width, height);
            Settle(window);
            Press(window, SongFields.Year);
            var box = Box(window, SongFields.Year);
            var arrow = Arrow(window, SongFields.Year);
            Assert.True(box.Bounds.Height < 34, $"the box is {box.Bounds.Height} high");
            Assert.True(box.Bounds.Width - arrow.Bounds.Width > 70, $"the box {box.Bounds.Width}, its arrow {arrow.Bounds.Width}");
            using var frame = window.CaptureRenderedFrame();
            frame?.Save(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "gzjam-screenshots")).FullName, $"gzcrate-values-{theme}-{width}.png"), new PngBitmapEncoderOptions());
            window.Close();
        }
        finally
        {
            Application.Current.RequestedThemeVariant = ThemeVariant.Default;
        }
    }
}
