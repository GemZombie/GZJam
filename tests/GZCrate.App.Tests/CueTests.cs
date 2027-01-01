using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using GZJam.Audio;
using GZJam.Library;
using GZJam.Testing;
using GZJam.UI.Controls;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>Cues marked, moved and gone to on the player's waveform (#598), as GZJam has them.</summary>
public sealed class CueTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-cues-").FullName;
    private readonly string _music, _splanky, _corner;
    private readonly LibraryDatabase _database;
    private readonly QuietSongs _player = new();   // every song is 3:00
    private bool _gzjamOpen;

    public CueTests()
    {
        _database = new LibraryDatabase(Path.Combine(_folder, "library.db"));
        _music = Path.GetFullPath(Path.Combine(_folder, "Music"));
        Directory.CreateDirectory(_music);
        _splanky = Path.Combine(_music, "1.mp3");
        _corner = Path.Combine(_music, "2.mp3");
        TestMp3.Write(_splanky, new(Title: "Splanky", Artist: "Count Basie", Album: "Atomic"));
        TestMp3.Write(_corner, new(Title: "Corner Pocket", Artist: "Count Basie", Album: "Atomic"));
        new LibraryScanner(_database).Scan(_database.AddRoot(_music), cancellationToken: TestContext.Current.CancellationToken);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private async Task<MainWindow> WindowAsync(int width = 1360, int height = 820)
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
            Width = width, Height = height,
        };
        window.Tree.Places = window.Tree.Sticks = () => [];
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
        }
        Dispatcher.UIThread.RunJobs();
    }

    private static T Part<T>(MainWindow window, string name) where T : Control => window.FindControl<T>(name)!;

    private static SongRow Row(MainWindow window, string title) => window.Songs.Single(r => r.Title == title);

    private static string? Said(MainWindow window) => Part<TextBlock>(window, "StatusText").Text;

    private static TimeSpan At(double seconds) => TimeSpan.FromSeconds(seconds);

    private List<(int, double)> Kept(string path) => _database.GetCues(path).Select(c => (c.Number, c.At.TotalSeconds)).ToList();

    private static List<string> Keys(MainWindow window) => Part<StackPanel>(window, "CueKeys").Children.Cast<Button>().Select(b => (string)b.Content!).ToList();

    private static async Task PressAsync(MainWindow window, Key key, RawInputModifiers with = RawInputModifiers.None)
    {
        window.KeyPress(key, with, PhysicalKey.None, null);
        window.KeyRelease(key, with, PhysicalKey.None, null);
        await SettledAsync(window);
    }

    /// <summary>Right-clicks the waveform a way along it, and says what its menu has.</summary>
    private static List<MenuItem> RightClick(MainWindow window, double along)
    {
        var seek = Part<SeekBar>(window, "ListenSeek");
        var at = seek.TranslatePoint(new Point(seek.Bounds.Width * along, 30), window)!.Value;
        window.MouseDown(at, MouseButton.Right);
        window.MouseUp(at, MouseButton.Right);
        Dispatcher.UIThread.RunJobs();
        return seek.ContextMenu!.Items.OfType<MenuItem>().ToList();
    }

    private static string Name(MenuItem item) => ((string)item.Header!).Replace("_", "", StringComparison.Ordinal);

    private static async Task ChooseAsync(MainWindow window, List<MenuItem> menu, string name)
    {
        var item = menu.Single(i => Name(i).StartsWith(name, StringComparison.Ordinal));
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
        Part<SeekBar>(window, "ListenSeek").ContextMenu!.Close();
        await SettledAsync(window);
    }

    [AvaloniaFact]
    public async Task Cues_are_marked_while_listening_gone_to_and_removed_with_Undo()
    {
        var window = await WindowAsync();
        Assert.False(Part<Button>(window, "AddCueKey").IsEnabled);
        await window.ListenAsync(Row(window, "Splanky"));
        _player.Position = At(30);
        await PressAsync(window, Key.C);
        Assert.Equal([(1, 30)], Kept(_splanky));
        Assert.Equal("“Splanky”: cue 1 at 0:30.", Said(window));
        Assert.Equal(["1", "+ Cue"], Keys(window));
        Assert.Equal([new CueMarker(30 / 180.0, 1)], Part<SeekBar>(window, "ListenSeek").Cues);

        // Where it was clicked, and where the song is.
        var menu = RightClick(window, 0.5);
        Assert.Equal(["Go to cue 1 (0:30)", "Cue 2 here (1:30)", "Cue 2 at the playhead (0:30)", "Remove cue 1 (0:30)"], menu.Select(Name));
        await ChooseAsync(window, menu, "Cue 2 here");
        Assert.InRange(_database.GetCues(_splanky)[1].At.TotalSeconds, 89.5, 90.5);

        _player.Position = At(5);
        ((Button)Part<StackPanel>(window, "CueKeys").Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.InRange(_player.Position.TotalSeconds, 89.5, 90.5);
        Assert.True(_player.Playing);

        // One that's there already isn't marked twice, and a removed one's number is the next one's.
        _player.Position = At(30.4);
        await PressAsync(window, Key.C);
        Assert.Equal("Cue 1 is there already.", Said(window));
        await ChooseAsync(window, RightClick(window, 0.9), "Remove cue 1");
        _player.Position = At(150);
        await PressAsync(window, Key.C);
        Assert.Equal((1, 150), Kept(_splanky)[0]);

        await window.UndoAsync();
        await window.UndoAsync();
        Assert.Equal((1, 30), Kept(_splanky)[0]);
        Assert.Equal(["1", "2", "+ Cue"], Keys(window));
        await window.UndoAsync();
        await window.UndoAsync();
        Assert.Empty(Kept(_splanky));
        Assert.Equal(["+ Cue"], Keys(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_cue_is_dragged_along_the_waveform_and_back_if_another_is_there()
    {
        _database.SetCues(_splanky, [new SongCue(1, At(45)), new SongCue(2, At(90))]);
        var window = await WindowAsync();
        await window.ListenAsync(Row(window, "Splanky"));
        await SettledAsync(window);
        var seek = Part<SeekBar>(window, "ListenSeek");
        _player.Position = At(10);

        await DragAsync(0.25, 0.75);
        Assert.InRange(_database.GetCues(_splanky)[0].At.TotalSeconds, 134, 136);
        Assert.Equal(10, _player.Position.TotalSeconds);   // dragging it isn't seeking
        await DragAsync(0.75, 0.5);
        Assert.Equal("Cue 2 is there already.", Said(window));
        Assert.InRange(_database.GetCues(_splanky)[0].At.TotalSeconds, 134, 136);
        Assert.InRange(seek.Cues![0].At, 0.74, 0.76);
        await window.UndoAsync();
        Assert.Equal([(1, 45), (2, 90)], Kept(_splanky));
        window.Close();

        async Task DragAsync(double from, double to)
        {
            window.UpdateLayout();
            Point Along(double at) => seek.TranslatePoint(new Point(seek.Bounds.Width * at, 30), window)!.Value;
            window.MouseDown(Along(from), MouseButton.Left);
            window.MouseMove(Along((from + to) / 2));
            window.MouseMove(Along(to));
            window.MouseUp(Along(to), MouseButton.Left);
            await SettledAsync(window);
        }
    }

    [AvaloniaFact]
    public async Task Each_song_has_its_own_four_at_most_and_none_change_while_GZJam_is_open()
    {
        _database.SetCues(_splanky, [.. Enumerable.Range(1, 4).Select(n => new SongCue(n, At(n * 20)))]);
        var window = await WindowAsync();
        await window.ListenAsync(Row(window, "Splanky"));
        await SettledAsync(window);
        Assert.Equal(["1", "2", "3", "4", "+ Cue"], Keys(window));
        Assert.False(Part<Button>(window, "AddCueKey").IsEnabled);
        _player.Position = At(150);
        await PressAsync(window, Key.C);
        Assert.Equal("This song has four cues already: remove one first.", Said(window));
        await window.ListenAsync(Row(window, "Corner Pocket"));
        Assert.Equal(["+ Cue"], Keys(window));
        Assert.Empty(Part<SeekBar>(window, "ListenSeek").Cues!);

        _gzjamOpen = true;
        window.Tick();
        await PressAsync(window, Key.C);
        Assert.Empty(Kept(_corner));
        // One marked in GZJam meanwhile is here once that's closed.
        _database.SetCues(_corner, [new SongCue(1, At(12))]);
        _gzjamOpen = false;
        window.Tick();
        Assert.Equal(["1", "+ Cue"], Keys(window));
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("Dark", 1360, 820)]
    [InlineData("Light", 1360, 820)]
    [InlineData("Dark", 900, 700)]
    [InlineData("Light", 900, 560)]
    public async Task How_it_looks(string theme, int width, int height)
    {
        Application.Current!.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        try
        {
            _player.Picture = ListenTests.Wave();
            _database.SetCues(_splanky, [new SongCue(1, At(20)), new SongCue(2, At(96)), new SongCue(3, At(150))]);
            var window = await WindowAsync(width, height);
            await window.ListenAsync(Row(window, "Splanky"));
            _player.Position = At(61);
            window.ListenTick();
            await SettledAsync(window);
            RightClick(window, 0.7);
            window.UpdateLayout();
            var keys = Part<StackPanel>(window, "ListenKeys");
            Assert.True(keys.TranslatePoint(new Point(keys.Bounds.Width, 0), window)!.Value.X <= width - 10);
            var words = Part<DockPanel>(window, "ListenWords");
            Assert.True(!words.IsVisible || words.Bounds.Width >= 100, $"the song's name has {words.Bounds.Width:0}, the keys {keys.Bounds.Width:0}");
            using var frame = window.CaptureRenderedFrame();
            frame?.Save(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "gzjam-screenshots")).FullName, $"gzcrate-cues-{theme}-{width}.png"), new PngBitmapEncoderOptions());
            window.Close();
        }
        finally
        {
            Application.Current.RequestedThemeVariant = ThemeVariant.Default;
        }
    }
}
