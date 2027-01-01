using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GZJam.Audio;
using GZJam.Library;
using GZJam.Testing;
using GZJam.UI.Controls;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>The player under the songs (#593): hear a song, decide where it goes, hear the next. Never while GZJam is open.</summary>
public sealed class ListenTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-listen-").FullName;
    private readonly string _music;
    private readonly LibraryDatabase _database;
    private readonly LibraryRoot _root;
    private readonly QuietSongs _player = new();
    private bool _gzjamOpen;

    public ListenTests()
    {
        _database = new LibraryDatabase(Path.Combine(_folder, "library.db"));
        _music = Path.GetFullPath(Path.Combine(_folder, "Music"));
        Directory.CreateDirectory(_music);
        _root = _database.AddRoot(_music);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string In(string relative) => Path.Combine(_music, relative.Replace('/', Path.DirectorySeparatorChar));

    private void Songs()
    {
        TestMp3.Write(In("April/01.mp3"), new(Title: "April in Paris", Artist: "Count Basie", Album: "April in Paris", Track: 1));
        TestMp3.Write(In("April/02.mp3"), new(Title: "Corner Pocket", Artist: "Count Basie", Album: "April in Paris", Track: 2));
        TestMp3.Write(In("April/10.mp3"), new(Title: "Shiny Stockings", Artist: "Count Basie", Album: "April in Paris", Track: 10));
        TestMp3.Write(In("Atomic/09.mp3"), new(Title: "Splanky", Artist: "Count Basie", Album: "The Atomic Mr. Basie", Track: 9));
        new LibraryScanner(_database).Scan(_root, cancellationToken: Token);
    }

    private async Task<MainWindow> WindowAsync()
    {
        SqliteConnection.ClearAllPools();
        var window = new MainWindow(LibraryStatus.Of(_database.DatabasePath), () => _gzjamOpen)
        {
            FoldersFile = Path.Combine(_folder, "folders.json"),
            RenameSettingsFile = Path.Combine(_folder, "rename.json"),
            SettingsFile = Path.Combine(_folder, "settings.json"),
            ListenSettingsFile = Path.Combine(_folder, "listen.json"),
            NewSongPlayer = () => _player,
        };
        window.Tree.Places = window.Tree.Sticks = () => [];
        window.Show();
        await window.AlbumsLoaded;
        await window.Playlists;
        Dispatcher.UIThread.RunJobs();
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
        Dispatcher.UIThread.RunJobs();
        await window.Listening;
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task PressAsync(MainWindow window, Key key, RawInputModifiers with = RawInputModifiers.None)
    {
        window.KeyPress(key, with, PhysicalKey.None, null);
        await SettledAsync(window);
    }

    private static string? Selected(MainWindow window) =>
        Part<DataGrid>(window, "SongGrid").SelectedItems.OfType<SongRow>().ToList() is [var one] ? one.Title : null;

    // ───────────── In the window ─────────────

    [AvaloniaFact]
    public async Task A_song_is_heard_with_Enter_and_paused_with_the_space_bar()
    {
        Songs();
        var window = await WindowAsync();
        Assert.Equal("Double-click a song to hear it.", Part<TextBlock>(window, "ListenArtist").Text);
        await SelectAsync(window, "Corner Pocket");
        await PressAsync(window, Key.Enter);
        Assert.Equal((In("April/02.mp3"), true), (_player.Path, _player.Playing));
        Assert.Equal("Corner Pocket", Selected(window));   // the table didn't take Enter
        Assert.Equal(("Corner Pocket", "Count Basie"), (Part<TextBlock>(window, "ListenTitle").Text, Part<TextBlock>(window, "ListenArtist").Text));
        Assert.Equal(["Corner Pocket"], window.Songs.Where(r => r.IsHeard).Select(r => r.Title));

        await PressAsync(window, Key.Space);
        Assert.False(_player.Playing);
        Assert.Equal("PLAY", Part<TextBlock>(window, "PlayKeyText").Text);
        await PressAsync(window, Key.Right);
        Assert.Equal(TimeSpan.FromSeconds(10), _player.Position);
        await PressAsync(window, Key.Left);
        await PressAsync(window, Key.Left);
        Assert.Equal(TimeSpan.Zero, _player.Position);

        // Another is looked at: the space bar goes on with the one in the player.
        await SelectAsync(window, "Splanky");
        await PressAsync(window, Key.Space);
        Assert.Equal((In("April/02.mp3"), true), (_player.Path, _player.Playing));
        // A key of the player pressed last doesn't keep the space bar.
        Part<ToggleButton>(window, "PlayOnKey").Focus();
        await PressAsync(window, Key.Space);
        Assert.False(_player.Playing);
        Assert.True(window.Listen.PlayOn);
        // Nor does what's open on the left.
        var list = Part<ListBox>(window, "LibraryList");
        list.ContainerFromIndex(0)!.Focus();
        await PressAsync(window, Key.Space);
        Assert.True(_player.Playing);
        window.Close();
        Assert.True(_player.IsDisposed);
    }

    [AvaloniaFact]
    public async Task A_double_click_plays_a_song()
    {
        Songs();
        var window = await WindowAsync();
        window.UpdateLayout();
        var cell = window.GetVisualDescendants().OfType<DataGridRow>().Single(r => (r.DataContext as SongRow)?.Title == "Shiny Stockings")
            .GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Shiny Stockings");
        var at = cell.TranslatePoint(new Point(10, 5), window)!.Value;
        for (int click = 0; click < 2; click++)
        {
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
        }
        await SettledAsync(window);
        Assert.Equal((In("April/10.mp3"), true), (_player.Path, _player.Playing));
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_next_song_is_the_lists_next_and_the_selection_goes_along()
    {
        Songs();
        var window = await WindowAsync();
        await SelectAsync(window, "April in Paris");
        await PressAsync(window, Key.Enter);
        await PressAsync(window, Key.N);
        Assert.Equal(("Corner Pocket", In("April/02.mp3")), (Selected(window), _player.Path));

        // It ends: the next one starts, and its tags are shown.
        _player.End();
        window.ListenTick();
        await SettledAsync(window);
        Assert.Equal(("Shiny Stockings", In("April/10.mp3"), true), (Selected(window), _player.Path, _player.Playing));

        // Well into a song, back is to its start; at its start, to the one before.
        _player.Position = TimeSpan.FromSeconds(30);
        await PressAsync(window, Key.N, RawInputModifiers.Shift);
        Assert.Equal((In("April/10.mp3"), TimeSpan.Zero), (_player.Path, _player.Position));
        await PressAsync(window, Key.N, RawInputModifiers.Shift);
        Assert.Equal("Corner Pocket", Selected(window));

        // Another song's tags are looked at: they stay on screen.
        await SelectAsync(window, "Splanky");
        await PressAsync(window, Key.N);
        Assert.Equal(("Splanky", In("April/10.mp3")), (Selected(window), _player.Path));

        // Another list is searched for: the one it was started in goes on.
        window.FindControl<Look.SearchField>("SongSearchBox")!.Text = "corner";
        await window.Listed;
        Dispatcher.UIThread.RunJobs();
        Assert.Single(window.Songs);
        _player.End();
        window.ListenTick();
        await SettledAsync(window);
        Assert.Equal(In("Atomic/09.mp3"), _player.Path);

        // The last one: it stops, at its start.
        _player.End();
        window.ListenTick();
        await SettledAsync(window);
        Assert.Equal((In("Atomic/09.mp3"), false, TimeSpan.Zero), (_player.Path, _player.Playing, _player.Position));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_tag_being_typed_stays_on_screen_when_the_next_song_starts()
    {
        Songs();
        var window = await WindowAsync();
        await SelectAsync(window, "April in Paris");
        await PressAsync(window, Key.Enter);
        var box = Part<ItemsControl>(window, "TagFields").GetVisualDescendants().OfType<TextBox>().First();
        box.Focus();
        await PressAsync(window, Key.N);   // a letter in the title, not the next song
        Assert.Equal(In("April/01.mp3"), _player.Path);
        await PressAsync(window, Key.Space);
        Assert.True(_player.Playing);
        _player.End();
        window.ListenTick();
        await SettledAsync(window);
        Assert.Equal(("April in Paris", In("April/02.mp3")), (Selected(window), _player.Path));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Without_play_on_it_stops_at_the_songs_end_and_the_choices_are_kept()
    {
        Songs();
        var window = await WindowAsync();
        await SelectAsync(window, "April in Paris");
        await PressAsync(window, Key.Enter);
        Part<ToggleButton>(window, "PlayOnKey").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.True(window.Listen.PlayOn);   // raised, not pressed: as it was
        Click(window, "PlayOnKey");
        Click(window, "PhonesKey");
        Part<Slider>(window, "ListenVolume").Value = 40;
        Assert.Equal(0.4, _player.Volume, 3);
        Assert.True(_player.Playing);   // it went on in the headphones
        Assert.Equal(1, _player.Released);
        _player.End();
        window.ListenTick();
        await SettledAsync(window);
        Assert.Equal((In("April/01.mp3"), false), (_player.Path, _player.Playing));
        Click(window, "SpeakersKey");
        Click(window, "PhonesKey");
        window.Close();
        Assert.Equal(new ListenSettings { PlayOn = false, Phones = true, Volume = 0.4 }, KeptSettings.Load<ListenSettings>(Path.Combine(_folder, "listen.json")));
    }

    private static void Click(MainWindow window, string name)
    {
        window.UpdateLayout();
        var key = Part<Control>(window, name);
        var at = key.TranslatePoint(new Point(key.Bounds.Width / 2, key.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task It_stops_and_lets_the_sound_go_when_GZJam_opens()
    {
        Songs();
        var window = await WindowAsync();
        await SelectAsync(window, "Splanky");
        await PressAsync(window, Key.Enter);
        _player.Position = TimeSpan.FromSeconds(42);
        _gzjamOpen = true;
        window.ListenTick();
        Assert.Equal((false, 1), (_player.Playing, _player.Released));
        Assert.False(Part<ToggleButton>(window, "PlayKey").IsEnabled);
        Assert.StartsWith("GZJam is open", Part<TextBlock>(window, "ListenArtist").Text);
        await PressAsync(window, Key.Space);
        await PressAsync(window, Key.Enter);
        await PressAsync(window, Key.N);
        Assert.False(_player.Playing);

        _gzjamOpen = false;
        window.Tick();
        Assert.Equal("Splanky", Part<TextBlock>(window, "ListenTitle").Text);
        Assert.False(_player.Playing);   // not by itself
        await PressAsync(window, Key.Space);
        Assert.Equal((true, TimeSpan.FromSeconds(42)), (_player.Playing, _player.Position));
        window.Close();
    }

    [AvaloniaFact]
    public async Task It_stops_even_if_GZJam_opens_while_the_song_is_being_read()
    {
        Songs();
        var window = await WindowAsync();
        await SelectAsync(window, "Splanky");
        _player.Loading = new TaskCompletionSource();
        window.PlaySelected();
        for (int i = 0; i < 200 && !_player.IsLoading; i++)
        {
            await Task.Delay(10, Token);
            Dispatcher.UIThread.RunJobs();
        }
        Assert.True(_player.IsLoading);
        _gzjamOpen = true;
        _player.Loading.SetResult();
        await SettledAsync(window);
        Assert.False(_player.Playing);
        Assert.Equal(0, _player.Started);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_song_renamed_or_moved_plays_on_and_its_list_too()
    {
        Songs();
        var window = await WindowAsync();
        window.AskMove = _ => Task.FromResult(new MoveAnswer(true, false));
        window.ShowMoveTo = _ => Task.FromResult<string?>(In("Atomic"));
        await SelectAsync(window, "Corner Pocket");
        await PressAsync(window, Key.Enter);
        await window.MoveToAsync();
        await window.Working;
        await SettledAsync(window);
        Assert.True(File.Exists(In("Atomic/02.mp3")), Part<TextBlock>(window, "StatusText").Text);
        Assert.Equal(In("Atomic/02.mp3"), window.Heard);
        Assert.True(_player.Playing);
        Assert.Equal(1, _player.Loads);
        Assert.True(Row(window, "Corner Pocket").IsHeard);
        await window.UndoAsync();
        Assert.Equal(In("April/02.mp3"), window.Heard);
        Assert.True(_player.Playing);
        await PressAsync(window, Key.N);
        Assert.Equal(In("April/10.mp3"), _player.Path);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_song_deleted_makes_way_for_the_next()
    {
        Songs();
        var window = await WindowAsync();
        window.Bin = new(_ => true, _ => null, path => RecycleBin.Freedesktop.Recycle(path, Path.Combine(_folder, "trash"), path), RecycleBin.Restore);
        window.AskDelete = _ => Task.FromResult(true);
        await SelectAsync(window, "April in Paris", "Corner Pocket");
        await PressAsync(window, Key.Enter);
        Assert.Equal(In("April/01.mp3"), _player.Path);   // the first of those selected
        await window.DeleteAsync();
        await window.Working;
        await SettledAsync(window);
        Assert.False(File.Exists(In("April/01.mp3")), Part<TextBlock>(window, "StatusText").Text);
        Assert.Equal((In("April/10.mp3"), true), (_player.Path, _player.Playing));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_song_that_cant_be_played_says_why()
    {
        Songs();
        var window = await WindowAsync();
        _player.Broken = "the file is damaged";
        await SelectAsync(window, "Splanky");
        await PressAsync(window, Key.Enter);
        Assert.Equal("“09.mp3” can't be played: the file is damaged.", Part<TextBlock>(window, "ListenArtist").Text);
        Assert.Equal("PLAY", Part<TextBlock>(window, "PlayKeyText").Text);
        _player.Broken = null;
        await PressAsync(window, Key.Enter);
        Assert.Equal("Splanky", Part<TextBlock>(window, "ListenTitle").Text);
        Assert.True(_player.Playing);

        _player.Unplug();
        window.ListenTick();
        Assert.Equal("The sound stopped: is the output still plugged in?", Part<TextBlock>(window, "ListenArtist").Text);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("Dark", 1360, 820)]
    [InlineData("Light", 1360, 820)]
    [InlineData("Dark", 900, 520)]
    public async Task The_player_fits_under_the_songs(string theme, int width, int height)
    {
        Application.Current!.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        Songs();
        _player.Picture = Wave();
        var window = await WindowAsync();
        (window.Width, window.Height) = (width, height);
        await SelectAsync(window, "Corner Pocket");
        await PressAsync(window, Key.Enter);
        _player.Position = TimeSpan.FromSeconds(71);
        window.ListenTick();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var pane = Part<Border>(window, "ListenPane");
        Assert.True(pane.TranslatePoint(default, window)!.Value.Y + pane.Bounds.Height <= height);
        foreach (string name in (string[])["PreviousSongKey", "PlayKey", "NextSongKey", "PlayOnKey", "SpeakersKey", "PhonesKey", "ListenVolume", "ListenTime"])
        {
            var key = Part<Control>(window, name);
            double left = key.TranslatePoint(default, pane)!.Value.X;
            Assert.True(left >= 0 && left + key.Bounds.Width <= pane.Bounds.Width, $"{name}: {left} + {key.Bounds.Width} in {pane.Bounds.Width}");
            Assert.True(key.DesiredSize.Width <= key.Bounds.Width + key.Margin.Left + key.Margin.Right + 0.5, $"{name}: needs {key.DesiredSize.Width}, has {key.Bounds.Width}");
        }
        // The volume's cap is whole, and in line with the keys.
        var cap = Part<Slider>(window, "ListenVolume").GetVisualDescendants().OfType<Thumb>().Single();
        var phones = Part<Control>(window, "PhonesKey");
        double top = cap.TranslatePoint(default, pane)!.Value.Y, middle = top + cap.Bounds.Height / 2;
        double keysMiddle = phones.TranslatePoint(new Point(0, phones.Bounds.Height / 2), pane)!.Value.Y;
        Assert.True(top + cap.Bounds.Height <= pane.Bounds.Height && Math.Abs(middle - keysMiddle) < 3, $"cap at {middle}, keys at {keysMiddle}");
        var seek = Part<SeekBar>(window, "ListenSeek");
        var words = Part<Control>(window, "ListenWords");
        Assert.True(seek.Bounds.Width > 160, $"waveform {seek.Bounds.Width}");
        if (height < 640)
        {
            Assert.False(words.IsVisible);   // one row, to leave the lists their room
            Assert.Equal("Corner Pocket · Count Basie", ToolTip.GetTip(seek));
            Assert.True(pane.Bounds.Height < 60, $"player {pane.Bounds.Height}");
            _gzjamOpen = true;
            window.ListenTick();
            window.UpdateLayout();
            Assert.True(words.IsVisible && !seek.IsVisible);   // why it can't play is said there
            _gzjamOpen = false;
            window.ListenTick();
            await PressAsync(window, Key.Space);
        }
        else
        {
            double end = words.TranslatePoint(new Point(words.Bounds.Width, 0), pane)!.Value.X, keys = Part<Control>(window, "ListenKeys").TranslatePoint(default, pane)!.Value.X;
            Assert.True(words.Bounds.Width > 200 && end <= keys, $"words {words.Bounds.Width}, to {end}; keys from {keys}");
        }
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "gzjam-screenshots")).FullName, $"gzcrate-player-{theme}-{width}.png"),
            new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        window.Close();
    }

    private static Waveform Wave()
    {
        const int slices = 1000;
        byte[] low = new byte[slices], mid = new byte[slices], high = new byte[slices], loud = new byte[slices];
        for (int i = 0; i < slices; i++)
        {
            double beat = Math.Abs(Math.Sin(i * 0.31) * Math.Sin(i * 0.083)), rise = Math.Min(1, i / 60.0) * Math.Min(1, (slices - i) / 40.0);
            low[i] = (byte)(rise * (90 + 130 * beat));
            mid[i] = (byte)(rise * (80 + 90 * Math.Abs(Math.Sin(i * 0.05))));
            high[i] = (byte)(rise * (50 + 70 * Math.Abs(Math.Sin(i * 0.17))));
            loud[i] = (byte)(rise * (100 + 90 * beat));
        }
        return new Waveform(low, mid, high, loud);
    }

    // ───────────── The sound ─────────────

    /// <summary>A quiet tone, 16-bit mono.</summary>
    private string Tone(string name, double seconds, int rate = 22050)
    {
        string path = In(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        int samples = (int)(seconds * rate);
        using var file = new BinaryWriter(File.Create(path));
        file.Write("RIFF"u8); file.Write(36 + samples * 2); file.Write("WAVEfmt "u8); file.Write(16);
        file.Write((short)1); file.Write((short)1); file.Write(rate); file.Write(rate * 2);
        file.Write((short)2); file.Write((short)16); file.Write("data"u8); file.Write(samples * 2);
        for (int i = 0; i < samples; i++)
            file.Write((short)(8000 * Math.Sin(2 * Math.PI * 330 * i / rate)));
        return path;
    }

    /// <summary>BASS's "no sound" device: it plays, in time, and nothing is heard.</summary>
    private static readonly AudioDevice Nowhere = new(0, "No sound", "", false);

    private static async Task UntilAsync(Func<bool> done, string what)
    {
        var waited = Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(20), what);
            await Task.Delay(20, Token);
        }
    }

    [Fact]
    public async Task A_song_plays_on_while_its_file_is_renamed_and_deleted()
    {
        string song = Tone("Tone.wav", 6);
        using var player = new SongPlayer(() => (Nowhere, null));
        Assert.Null(await player.LoadAsync(song, gainDb: -3));
        Assert.Equal((true, false, false), (player.IsLoaded, player.Playing, player.HoldsFile));
        Assert.Equal(6, player.Length.TotalSeconds, 2);
        Assert.Null(player.Play());
        await UntilAsync(() => player.Position > TimeSpan.FromSeconds(0.3), "it doesn't play");
        File.Move(song, song + ".moved");
        using (File.Open(song + ".moved", FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }   // nothing holds it
        File.Delete(song + ".moved");

        player.Position = TimeSpan.FromSeconds(3);
        await UntilAsync(() => player.Position > TimeSpan.FromSeconds(3.2), "it doesn't play on");
        player.Pause();
        Assert.False(player.Playing);
        var paused = player.Position;
        await Task.Delay(150, Token);
        Assert.Equal(paused.TotalSeconds, player.Position.TotalSeconds, 1);

        // The output let go: it goes on where it was heard, not where it had been read to.
        player.Release();
        Assert.Equal(paused.TotalSeconds, player.Position.TotalSeconds, 1);
        Assert.True(player.IsLoaded);
        Assert.Null(player.Play());
        player.Position = TimeSpan.FromSeconds(5.5);
        Assert.False(player.Ended);
        await UntilAsync(() => player.Ended, "it doesn't end");
        Assert.False(player.Playing);
        Assert.Null(player.Play());
        Assert.True(player.Playing);
        Assert.True(player.Position < TimeSpan.FromSeconds(2));   // from the start again
        player.Position = TimeSpan.FromSeconds(5.5);
        await UntilAsync(() => player.Ended, "it doesn't end again");
        player.Pause();
        player.Position = TimeSpan.FromSeconds(1);   // it had ended, and is played from somewhere else
        Assert.Null(player.Play());
        await UntilAsync(() => player.Position > TimeSpan.FromSeconds(1.3), "it doesn't play after its end");
        Assert.True(player.Playing);
    }

    [Fact]
    public async Task The_later_of_two_songs_asked_for_stays_and_a_song_is_drawn()
    {
        string first = Tone("First.wav", 2), second = Tone("Second.wav", 3);
        using var player = new SongPlayer(() => (null, "This computer has no sound output to play on."));
        var one = player.LoadAsync(first, 0);
        var two = player.LoadAsync(second, 0);
        Assert.Null(await one);
        Assert.Null(await two);
        Assert.Equal(3, player.Length.TotalSeconds, 2);
        Assert.Equal("This computer has no sound output to play on.", player.Play());
        Assert.False(player.Playing);
        Assert.True((await player.DrawAsync(second, Token))!.Count > 100);

        File.WriteAllText(In("Broken.mp3"), "not a song");
        Assert.NotNull(await player.LoadAsync(In("Broken.mp3"), 0));
        Assert.False(player.IsLoaded);
        Assert.Null(await player.DrawAsync(In("Broken.mp3"), Token));
    }

    [Fact]
    public void The_speakers_fall_back_to_the_computers_own_and_the_headphones_never_do()
    {
        string settings = Path.Combine(_folder, "settings.json");
        Assert.True(PlayOutput.MatchesLoudness(settings));
        File.WriteAllText(settings, "{ \"MatchLoudness\": false, \"MainDevice\": { \"Name\": \"The gig's mixer\", \"Driver\": \"a\" }, \"CueDevice\": { \"Name\": \"The gig's headphones\", \"Driver\": \"b\" } }");
        Assert.False(PlayOutput.MatchesLoudness(settings));
        var usual = PlayOutput.Find(Path.Combine(_folder, "none.json"), phones: false);
        Assert.Equal(usual, PlayOutput.Find(settings, phones: false));
        Assert.Equal((null, "The headphones chosen in GZJam (The gig's headphones) aren't plugged in."), PlayOutput.Find(settings, phones: true));
    }

    /// <summary>A player that makes no sound, and says what it was asked.</summary>
    private sealed class QuietSongs : ISongPlayer
    {
        public string? Path { get; private set; }
        public int Loads { get; private set; }
        public int Started { get; private set; }
        public int Released { get; private set; }
        public bool IsDisposed { get; private set; }
        public bool IsLoading { get; private set; }
        public string? Broken { get; set; }
        public Waveform? Picture { get; set; }
        public TaskCompletionSource? Loading { get; set; }

        public bool IsLoaded => Path is not null;
        public bool Playing { get; private set; }
        public bool Ended { get; private set; }
        public bool HoldsFile => false;
        public TimeSpan Position { get; set; }
        public TimeSpan Length => IsLoaded ? TimeSpan.FromMinutes(3) : TimeSpan.Zero;
        public double Volume { get; set; }

        public async Task<string?> LoadAsync(string path, double gainDb)
        {
            Unload();
            IsLoading = true;
            if (Loading is { } loading)
                await loading.Task;
            IsLoading = false;
            Loads++;
            if (Broken is null)
                Path = path;
            return Broken;
        }

        public void ReadAhead(string path) { }
        public Task<Waveform?> DrawAsync(string path, CancellationToken stop) => Task.FromResult(Picture);

        public string? Play()
        {
            if (Ended)
                Position = TimeSpan.Zero;
            (Playing, Ended) = (true, false);
            Started++;
            return null;
        }

        public void Pause() => (Playing, Ended) = (false, false);
        public void End() => (Playing, Ended, Position) = (false, true, Length);
        public void Unplug() => Playing = false;

        public void Release()
        {
            Pause();
            Released++;
        }

        public void Unload()
        {
            Pause();
            (Path, Position) = (null, TimeSpan.Zero);
        }

        public void Dispose()
        {
            Unload();
            IsDisposed = true;
        }
    }
}
