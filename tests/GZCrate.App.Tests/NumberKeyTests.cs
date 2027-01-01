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

/// <summary>The number keys (#595): one press files the song that's heard.</summary>
public sealed class NumberKeyTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-keys-").FullName;
    private readonly string _music;
    private readonly LibraryDatabase _database;
    private readonly QuietSongs _player = new();
    private string? _name, _chosen;   // what's typed when a name is asked for, and the folder chosen
    private readonly List<string> _asked = [];

    public NumberKeyTests()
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
        var window = new MainWindow(LibraryStatus.Of(_database.DatabasePath), () => false)
        {
            FoldersFile = Path.Combine(_folder, "folders.json"),
            SettingsFile = Path.Combine(_folder, "settings.json"),
            ListenSettingsFile = Path.Combine(_folder, "listen.json"),
            KeysFile = Path.Combine(_folder, "keys.json"),
            ShowMoveTo = _ => Task.FromResult(_chosen),
            AskMove = question =>
            {
                _asked.Add(question.Warning);
                return Task.FromResult(new MoveAnswer(true, false));
            },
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

    private static ToggleButton KeyOf(MainWindow window, int number) =>
        Part<WrapPanel>(window, "MarksRow").Children.OfType<ToggleButton>().Single(b => b.Tag is NumberKey key && key.Number == number);

    private static (bool Lit, bool Works) Shown(MainWindow window, int number) => (KeyOf(window, number).IsChecked == true, KeyOf(window, number).IsEnabled);

    /// <summary>Chooses in the menu of +, or of a key that's set.</summary>
    private static async Task SetAsync(MainWindow window, int? number, params string[] names)
    {
        ItemCollection items;
        if (number is { } n)
        {
            var menu = KeyOf(window, n).ContextMenu!;
            KeyOf(window, n).RaiseEvent(new ContextRequestedEventArgs());
            items = menu.Items;
        }
        else
        {
            var flyout = (MenuFlyout)Part<Button>(window, "AddKey").Flyout!;
            flyout.ShowAt(Part<Button>(window, "AddKey"));
            items = flyout.Items;
        }
        MenuItem? item = null;
        foreach (string name in names)
        {
            item = items.OfType<MenuItem>().Single(i => Name(i).Replace(" ✓", "", StringComparison.Ordinal) == name);
            items = item.Items;
        }
        item!.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
        KeyOfOrNull(window, number)?.ContextMenu!.Close();
        Part<Button>(window, "AddKey").Flyout!.Hide();
        Part<DataGrid>(window, "SongGrid").Focus();
        await SettledAsync(window);
    }

    private static ToggleButton? KeyOfOrNull(MainWindow window, int? number) =>
        Part<WrapPanel>(window, "MarksRow").Children.OfType<ToggleButton>().SingleOrDefault(b => b.Tag is NumberKey key && key.Number == number);

    private static string? Said(MainWindow window) => Part<TextBlock>(window, "StatusText").Text;

    private List<string> InPlaylist(long id) => _database.GetPlaylistEntries(id).Select(e => Path.GetFileName(e.Path)).ToList();

    [AvaloniaFact]
    public async Task A_key_is_set_to_a_label_and_files_the_song_heard()
    {
        _database.AddLabel([Corner], "Lindy");
        var window = await WindowAsync();
        Assert.Equal("+ Quick sort", Part<Button>(window, "AddKey").Content);
        await SetAsync(window, null, "Label for key 1", "Lindy");
        _name = "Balboa";
        await SetAsync(window, null, "Label for key 2", "New label…");
        Assert.Equal("Key 2: the label Balboa.", Said(window));
        Assert.Equal("+", Part<Button>(window, "AddKey").Content);
        Assert.Equal((false, false), Shown(window, 1));
        await PressAsync(window, Key.D1);
        Assert.Equal("Play a song first: Quick sort files the song you hear.", Said(window));

        await SelectAsync(window, "Splanky");
        await PressAsync(window, Key.Enter);
        Assert.Equal((false, true), Shown(window, 1));
        await PressAsync(window, Key.D1);
        await PressAsync(window, Key.NumPad2);
        Assert.Equal(["Balboa", "Lindy"], _database.GetLabels(Splanky));
        Assert.Equal((true, true), Shown(window, 1));
        await PressAsync(window, Key.D1);
        Assert.Equal(["Balboa"], _database.GetLabels(Splanky));
        Assert.Equal((false, true), Shown(window, 1));
        await window.UndoAsync();
        await SettledAsync(window);
        Assert.Equal((true, true), Shown(window, 1));

        // The next song: the keys show what it has.
        await SelectAsync(window, "Corner Pocket");
        await PressAsync(window, Key.Enter);
        Assert.Equal((true, false), (Shown(window, 1).Lit, Shown(window, 2).Lit));
        await PressAsync(window, Key.D7);
        Assert.StartsWith("Key 7 isn't set yet", Said(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_playlist_key_puts_the_song_in_and_takes_it_out()
    {
        var friday = _database.CreatePlaylist("Friday");
        _database.AddToPlaylist(friday.Id, [Corner]);
        var window = await WindowAsync();
        await SetAsync(window, null, "Playlist for key 1", "Friday");
        _name = "Class";
        await SetAsync(window, null, "Playlist for key 2", "New playlist…");
        Assert.Equal([friday.Id, _database.GetPlaylists().Single(p => p.Name == "Class").Id], window.NumberKeys.Select(k => k.Playlist));
        await SelectAsync(window, "Splanky");
        await PressAsync(window, Key.Enter);
        await PressAsync(window, Key.D1);
        Assert.Equal(["02.mp3", "09.mp3"], InPlaylist(friday.Id));
        Assert.Equal(("Added “Splanky” to Friday.", true), (Said(window), Shown(window, 1).Lit));
        await PressAsync(window, Key.D1);
        Assert.Equal(["02.mp3"], InPlaylist(friday.Id));
        Assert.False(Shown(window, 1).Lit);

        // Renamed in GZJam, it's the same playlist; gone, the key says so.
        _database.RenamePlaylist(friday.Id, "Saturday");
        _database.DeletePlaylist(window.NumberKeys[1].Playlist);
        Part<MenuItem>(window, "ReloadMenu").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await SettledAsync(window);
        await UntilAsync(window, () => KeyOf(window, 1).GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Saturday"));
        await PressAsync(window, Key.D2);
        Assert.Equal("The playlist Class is gone. Right-click key 2 to set it to another.", Said(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_folder_key_moves_the_song_and_it_plays_on()
    {
        _database.SetRating([Splanky], Rating.Loved);
        string slow = In("Slow");
        Directory.CreateDirectory(slow);
        var window = await WindowAsync();
        _chosen = slow;
        await SetAsync(window, null, "Folder for key 1…");
        await SelectAsync(window, "Splanky");
        await PressAsync(window, Key.Enter);
        await PressAsync(window, Key.D1);
        string now = Path.Combine(slow, "09.mp3");
        Assert.True(File.Exists(now) && !File.Exists(Splanky));
        Assert.Equal((now, true, Rating.Loved), (window.Heard, _player.Playing, _database.GetMarks(now).Rating));
        Assert.Empty(_asked);   // the DJ said where when they set the key
        Assert.True(Shown(window, 1).Lit);
        await PressAsync(window, Key.D1);
        Assert.Equal("“Splanky” is in Music › Slow already.".Replace("Music › ", "", StringComparison.Ordinal), Said(window));
        await window.UndoAsync();
        await SettledAsync(window);
        Assert.True(File.Exists(Splanky));
        Assert.Equal((Splanky, false), (window.Heard, Shown(window, 1).Lit));

        // Its last song gone, the folder went too: in the music it's made again, elsewhere it's said.
        Assert.False(Directory.Exists(slow));
        await PressAsync(window, Key.D1);
        Assert.True(File.Exists(now));
        string stick = Path.Combine(_folder, "Stick");
        window.SetKey(2, new NumberKey(2, NumberKeyKind.Folder, "Stick", Folder: stick));
        await PressAsync(window, Key.D2);
        Assert.Equal(($"The folder {stick} isn't there.", true), (Said(window), File.Exists(now)));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_folder_key_files_a_new_download_which_no_other_key_can()
    {
        string downloads = Path.Combine(_folder, "Downloads"), slow = In("Slow");
        Directory.CreateDirectory(slow);
        TestMp3.Write(Path.Combine(downloads, "New.mp3"), new(Title: "New", Artist: "Someone"));
        TestMp3.Write(Path.Combine(downloads, "Newer.mp3"), new(Title: "Newer", Artist: "Someone"));
        var window = await WindowAsync();
        window.SetKey(1, new NumberKey(1, NumberKeyKind.Folder, "Slow", Folder: slow));
        window.SetKey(2, new NumberKey(2, NumberKeyKind.Label, "Lindy"));
        await window.OpenFolderAsync(downloads);
        await SettledAsync(window);
        await SelectAsync(window, "New");
        await PressAsync(window, Key.Enter);
        Assert.Equal(Path.Combine(downloads, "New.mp3"), window.Heard);
        Assert.Equal((true, false), (Shown(window, 1).Works, Shown(window, 2).Works));
        await PressAsync(window, Key.D2);
        Assert.Empty(_database.GetLabels());
        await PressAsync(window, Key.D1);
        Assert.NotNull(_database.FindTrack(Path.Combine(slow, "New.mp3")));
        Assert.Equal(["Newer"], window.Songs.Select(r => r.Title));
        Assert.True(Shown(window, 2).Works);   // it's GZJam's now
        await PressAsync(window, Key.N);
        Assert.Equal("Newer", Path.GetFileNameWithoutExtension(window.Heard));   // and on with the folder
        window.Close();
    }

    [AvaloniaFact]
    public async Task Keys_keep_their_numbers_and_are_there_the_next_time()
    {
        _database.AddLabel([Corner], "Lindy");
        string slow = In("Slow");
        Directory.CreateDirectory(Path.Combine(slow, "Blues"));
        var window = await WindowAsync();
        window.SetKey(1, new NumberKey(1, NumberKeyKind.Label, "Balboa"));
        window.SetKey(2, new NumberKey(2, NumberKeyKind.Label, "Lindy"));
        window.SetKey(3, new NumberKey(3, NumberKeyKind.Folder, "Blues", Folder: Path.Combine(slow, "Blues")));
        await SetAsync(window, 1, "Take the key away");
        Assert.Equal([2, 3], window.NumberKeys.Select(k => k.Number));
        await SetAsync(window, null, "Label for key 1", "Lindy");
        window.SetKey(1, null);

        // The label's new name and the folder's new place are the keys' too.
        await window.OpenFolderAsync(slow);
        await SettledAsync(window);
        _name = "Slower";
        await window.RenameFolderAsync(window.Tree.Items.Single(i => i.Path == slow));
        await SettledAsync(window);
        Assert.Equal(Path.Combine(In("Slower"), "Blues"), window.NumberKeys[1].Folder);
        window.Close();

        var again = await WindowAsync();
        Assert.Equal([(2, "Lindy"), (3, "Blues")], again.NumberKeys.Select(k => (k.Number, k.Name)));
        Assert.Equal(2, Part<WrapPanel>(again, "MarksRow").Children.OfType<ToggleButton>().Count(b => b.Tag is NumberKey));
        again.Close();
    }

    [AvaloniaTheory]
    [InlineData(false, 1360, 820)]
    [InlineData(true, 1360, 820)]
    [InlineData(true, 900, 520)]
    public async Task The_keys_fit_under_the_player(bool dark, int width, int height)
    {
        var friday = _database.CreatePlaylist("Friday");
        var lesson = _database.CreatePlaylist("Beginner class");
        _database.AddToPlaylist(friday.Id, [Splanky]);
        _database.AddLabel([Splanky], "Lindy");
        _database.SetRating([Splanky], Rating.Loved);
        var window = await WindowAsync();
        window.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        (window.Width, window.Height) = (width, height);
        foreach (string label in (string[])["Lindy", "Balboa", "Blues"])
            window.SetKey(window.NumberKeys.Count + 1, new NumberKey(window.NumberKeys.Count + 1, NumberKeyKind.Label, label));
        window.SetKey(4, new NumberKey(4, NumberKeyKind.Playlist, "Friday", friday.Id));
        window.SetKey(5, new NumberKey(5, NumberKeyKind.Playlist, "Beginner class", lesson.Id));
        window.SetKey(6, new NumberKey(6, NumberKeyKind.Folder, "Slow", Folder: In("Slow")));
        await SelectAsync(window, "Splanky");
        await PressAsync(window, Key.Enter);
        window.UpdateLayout();
        if (height < 640)
        {
            Part<Button>(window, "MarksKey").Flyout!.ShowAt(Part<Button>(window, "MarksKey"));
            Dispatcher.UIThread.RunJobs();
        }
        var marks = Part<WrapPanel>(window, "MarksRow");
        Assert.True(marks.Bounds.Height is > 20 and < 90, $"marks {marks.Bounds}");
        Assert.True(height >= 640 || marks.Bounds.Width <= marks.MaxWidth, $"marks {marks.Bounds}");   // in two rows rather than scrolled
        foreach (var key in marks.Children)
            Assert.True(key.TranslatePoint(default, window)!.Value.X >= 0 && key.Bounds.Right <= marks.Bounds.Width + 0.5 && key.Bounds.Bottom <= marks.Bounds.Height + 0.5, $"{key.Name ?? (key as ToggleButton)?.Tag?.ToString()} {key.Bounds} in {marks.Bounds}");
        using var frame = window.CaptureRenderedFrame();
        string shots = Path.Combine(Path.GetTempPath(), "gzjam-screenshots");
        Directory.CreateDirectory(shots);
        frame!.Save(Path.Combine(shots, $"gzcrate-keys-{(dark ? "dark" : "light")}-{width}.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        window.Close();
    }

    /// <summary>Before any key is set, the button and its menu say what they're for (#608), with no mouse to hover.</summary>
    [AvaloniaTheory]
    [InlineData(false, 1360, 820)]
    [InlineData(true, 1360, 820)]
    [InlineData(true, 900, 700)]
    public async Task Quick_sort_says_what_it_does_before_a_key_is_set(bool dark, int width, int height)
    {
        var window = await WindowAsync();
        window.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        (window.Width, window.Height) = (width, height);
        await SelectAsync(window, "Splanky");
        await PressAsync(window, Key.Enter);
        var add = Part<Button>(window, "AddKey");
        Assert.Equal("+ Quick sort", add.Content);
        Assert.InRange(add.TranslatePoint(new Point(add.Bounds.Width, 0), window)!.Value.X, 0, width);
        var flyout = (MenuFlyout)add.Flyout!;
        var at = add.TranslatePoint(new Point(add.Bounds.Width / 2, add.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, MouseButton.Left);   // a real press: that's what fills it, before it opens
        window.MouseUp(at, MouseButton.Left);
        await SettledAsync(window);
        Assert.True(((MenuItem)flyout.Items[0]!).Bounds.Width > 150, $"the first line {((MenuItem)flyout.Items[0]!).Bounds}");
        Assert.Equal(["Press 1 to file the song you hear:", "Label for key 1", "Playlist for key 1", "Folder for key 1…"], flyout.Items.Select(Name));
        Assert.False(((MenuItem)flyout.Items[0]!).IsEnabled);
        using var frame = window.CaptureRenderedFrame();
        string shots = Path.Combine(Path.GetTempPath(), "gzjam-screenshots");
        Directory.CreateDirectory(shots);
        frame!.Save(Path.Combine(shots, $"gzcrate-quicksort-{(dark ? "dark" : "light")}-{width}.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        window.Close();
    }

    private static async Task UntilAsync(MainWindow window, Func<bool> done)
    {
        for (int i = 0; i < 100 && !done(); i++)
        {
            await Task.Delay(20, Token);
            await SettledAsync(window);
        }
        Assert.True(done(), Said(window));
    }
}
