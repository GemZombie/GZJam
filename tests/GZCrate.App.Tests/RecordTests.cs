using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using GZJam.Library;
using GZJam.Testing;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>
/// Recording (#523): what comes in is what's saved; a side is split at its gaps; a recording is
/// never lost by a crash, GZJam opening or an unplugged turntable; no source is opened unasked.
/// </summary>
public sealed class RecordTests : IDisposable
{
    private const int Rate = 48000, Second = RecordedSound.FramesPerSecond;

    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-record-").FullName;
    private readonly string _music, _file;
    private readonly LibraryDatabase _database;
    private readonly FakeSources _sources = new();
    private readonly FakePlayer _player = new();
    private bool _gzjamOpen;

    public RecordTests()
    {
        _music = Directory.CreateDirectory(Path.Combine(_folder, "Music")).FullName;
        _file = Path.Combine(_folder, "recording.wav");
        _database = new LibraryDatabase(Path.Combine(_folder, "library.db"));
        _database.AddRoot(_music);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // ───────────── The file ─────────────

    private static byte[] Bytes(ReadOnlySpan<short> sound) => System.Runtime.InteropServices.MemoryMarshal.AsBytes(sound).ToArray();

    [Theory]
    [InlineData(44100)]
    [InlineData(48000)]
    public void What_comes_in_is_in_the_file_exactly(int rate)
    {
        var played = Side.Of(rate, (3, true));
        _sources.Rate = rate;
        using var recorder = new SoundRecorder(_sources);
        recorder.Listen(FakeSources.Turntable);
        _sources.Open!.Play(played);   // only listened to: not recorded
        using var sound = RecordedSound.Create(_file, recorder.Rate);
        recorder.Record(sound);
        _sources.Open.Play(played);
        recorder.Stop();
        Assert.Null(_sources.Open);
        Assert.Null(recorder.Problem);
        Assert.Equal(3 * Second, sound.Frames);

        using var reader = sound.Read(0, sound.Frames);
        var read = new byte[played.Length * 2];
        Assert.Equal(read.Length, reader.Read(read, Token));
        int fade = sound.BytesPerFrame;   // the first and last 1/75 second, so it doesn't click
        Assert.Equal(Bytes(played)[fade..^fade], read[fade..^fade]);
        Assert.Equal((0, 0), (read[0] | read[1], read[^1] | read[^2]));

        // BASS plays it while GZCrate has it open to go on with, and it's a WAV any program knows.
        var heard = SongReader.Read(_file, Token);
        Assert.Equal((rate, played.Length / 2), (heard.Rate, heard.Samples));
        Assert.Equal(played[20_001] / 32768f, heard.Channels[1][10_000]);
        using var stream = new FileStream(_file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var wav = TagLib.File.Create(new Reading(_file, stream), "taglib/wav", TagLib.ReadStyle.Average);
        Assert.Equal((rate, 2, 3.0), (wav.Properties.AudioSampleRate, wav.Properties.AudioChannels, Math.Round(wav.Properties.Duration.TotalSeconds, 2)));
    }

    private sealed class Reading(string name, Stream stream) : TagLib.File.IFileAbstraction
    {
        public string Name => name;
        public Stream ReadStream => stream;
        public Stream WriteStream => throw new NotSupportedException();
        public void CloseStream(Stream s) { }
    }

    [Fact]
    public void A_recording_cut_off_by_a_crash_is_found_again_and_one_saved_is_gone()
    {
        var played = Side.Of(Rate, (2, true));
        using (var sound = RecordedSound.Create(_file, Rate))
            sound.Append(played);   // never finished: its header says nothing's in it
        File.AppendAllBytes(_file, [1, 2, 3]);
        Assert.Equal(2, RecordedSound.Left(_file)!.Value.TotalSeconds, 0.01);
        using (var again = RecordedSound.Open(_file)!)
        {
            Assert.Equal((Rate, 2 * Second), (again.Rate, again.Frames));
            Assert.Null(RecordedSound.Open(_file));   // another GZCrate can't have it too
            Assert.ThrowsAny<IOException>(() => RecordedSound.Create(_file, Rate));
            Assert.Equal(2 * Second, again.Frames);
        }
        using (var again = RecordedSound.Open(_file)!)
            again.IsSaved = true;
        Assert.False(File.Exists(_file));
        Assert.False(File.Exists(_file + ".lock"));
        Assert.Null(RecordedSound.Open(_file));

        File.WriteAllText(_file, "not a recording, and longer than a WAV file's header is");
        Assert.Null(RecordedSound.Open(_file));
        Assert.True(File.Exists(_file));
    }

    [Fact]
    public void Too_loud_and_no_sound_are_told()
    {
        using var recorder = new SoundRecorder(_sources);
        recorder.Listen(FakeSources.Turntable);
        _sources.Open!.Play(Side.Of(Rate, (0.5, true)));
        Assert.True(recorder.SinceCutOff > TimeSpan.FromHours(1));
        var (left, right) = recorder.TakePeaks();
        Assert.InRange(left, 0.3f, 0.4f);
        Assert.InRange(right, 0.2f, left);
        Assert.Equal((0, 0), recorder.TakePeaks());
        var loud = new short[2000];
        for (int i = 500; i < 520; i += 2)
            loud[i] = short.MaxValue;
        _sources.Open.Play(loud);
        Assert.True(recorder.SinceCutOff < TimeSpan.FromSeconds(5));
    }

    // ───────────── The songs in it ─────────────

    private static float[] Levels(short[] sound, int rate = Rate)
    {
        string file = Path.GetTempFileName();
        using var recorded = RecordedSound.Create(file, rate);
        recorded.Append(sound);
        recorded.Delete();
        return recorded.Levels();
    }

    private static void Near(double seconds, int frame, double off = 0.6) =>
        Assert.True(Math.Abs(seconds - (double)frame / Second) <= off, $"{(double)frame / Second:0.00} s, not {seconds:0.00}");

    [Theory]
    [InlineData(0.0015)]   // a clean LP
    [InlineData(0.008)]    // a worn one
    [InlineData(0)]        // the computer's own silence
    public void A_side_is_split_in_the_gaps_and_the_groove_before_and_after_left_out(double hiss)
    {
        var splits = new SongSplits(Levels(Side.Of(Rate, hiss, (4, false), (40, true), (2.5, false), (35, true), (2, false), (50, true), (6, false))));
        Assert.Equal(5 - 1, splits.Marks.Count);
        Near(45.25, splits.Marks[1], 0.8);
        Near(82.5, splits.Marks[2], 0.8);
        Assert.Equal(3, splits.Songs.Count);
        Near(3.8, splits.Songs[0].Start);
        Near(44.5, splits.Songs[0].End);
        Near(46.3, splits.Songs[1].Start);
        Near(82, splits.Songs[1].End);
        Near(83.3, splits.Songs[2].Start);
        Near(134, splits.Songs[2].End);
        // Never into the music.
        Assert.True(splits.Songs[0].Start <= 4 * Second && splits.Songs[0].End >= 44 * Second && splits.Songs[2].Start <= 83.5 * Second);
    }

    [Fact]
    public void A_pause_in_a_song_and_a_click_in_a_gap_fool_nobody()
    {
        // A break of a second and a half, ten seconds in: too short a song before it.
        var sound = Side.Of(Rate, (2, false), (10, true), (1.5, false), (60, true), (2.5, false), (40, true), (2, false));
        foreach (double at in (double[])[0.5, 74.2, 75])   // the needle going down, and dust in the gap
            for (int i = 0; i < 200; i++)
                sound[(int)(at * Rate) * 2 + i] = (short)(i % 7 < 3 ? 20000 : -20000);
        var splits = new SongSplits(Levels(sound));
        Assert.Equal(3, splits.Marks.Count);
        Near(74.75, splits.Marks[1], 0.8);
        Near(1.8, splits.Songs[0].Start);

        // One song, with nothing before or after it.
        splits = new SongSplits(Levels(Side.Of(Rate, (45, true))));
        Assert.Equal([(0, 45 * Second)], splits.Songs);
        // And nothing at all.
        splits = new SongSplits(Levels(new short[Rate * 2 * 5]));
        Assert.Equal([(0, 5 * Second)], splits.Songs);
    }

    [Fact]
    public void A_slow_fade_is_kept_to_its_end()
    {
        var sound = Side.Of(Rate, 0.0005, (60, true), (5, false));
        for (int i = 0; i < 20 * Rate; i++)   // the last 20 seconds of the music, down 60 dB
        {
            double down = Math.Pow(10, -3.0 * i / (20 * Rate));
            int at = (40 * Rate + i) * 2;
            (sound[at], sound[at + 1]) = ((short)(sound[at] * down), (short)(sound[at + 1] * down));
        }
        var song = Assert.Single(new SongSplits(Levels(sound)).Songs);
        Assert.True(song.End > 56 * Second, $"cut at {(double)song.End / Second:0.0} s");
    }

    [Fact]
    public void Splits_move_join_and_divide_and_stay_when_the_record_is_turned_over()
    {
        var first = Side.Of(Rate, (2, false), (40, true), (2, false), (40, true), (2, false));
        var splits = new SongSplits(Levels(first));
        int length = 86 * Second;
        splits.Move(1, 0);
        Assert.Equal(SongSplits.Least, splits.Marks[1]);   // not past the one before
        splits.Move(1, 30 * Second);
        Assert.False(splits.CanSplit(30 * Second + 10));
        Assert.Equal(2, splits.Split(60 * Second));
        Assert.Equal([0, 30 * Second, 60 * Second, length], splits.Marks);
        Assert.False(splits.IsSplit(0) || splits.IsSplit(3));
        splits.Join(2);
        splits.Trims = false;
        Assert.Equal([(0, 30 * Second), (30 * Second, length)], splits.Songs);

        splits.GoOn(Levels([.. first, .. Side.Of(Rate, (3, false), (35, true), (2, false), (35, true), (1, false))]), length);
        Assert.Equal([0, 30 * Second, length], splits.Marks.Take(3));   // the DJ's own stays, and the sides never run together
        Assert.Equal(5, splits.Marks.Count);
        Near(86 + 39, splits.Marks[3], 0.8);
    }

    // ───────────── In the window ─────────────

    private async Task<MainWindow> WindowAsync()
    {
        if (!Directory.Exists(Path.Combine(_music, "Basie")))
            TestMp3.Write(Path.Combine(_music, "Basie", "01 - Splanky.mp3"), new(Title: "Splanky", Artist: "Count Basie", Album: "Atomic", Track: 1));
        new LibraryScanner(_database).Scan(_database.GetRoots()[0], cancellationToken: Token);
        var window = new MainWindow(LibraryStatus.Of(_database.DatabasePath), () => _gzjamOpen, new MusicBrainz(new HttpClient(new FakeMusicBrainz()), TimeSpan.Zero),
            soundSources: _sources, soundPlayer: _player);
        var pane = Pane(window);
        (pane.RecordingFile, pane.SettingsFile) = (_file, Path.Combine(_folder, "record.json"));
        pane.Songs.SettingsFile = Path.Combine(_folder, "rip.json");
        window.Show();
        await window.AlbumsLoaded;
        return window;
    }

    private static RecordView Pane(MainWindow window) => window.FindControl<RecordView>("RecordPane")!;
    private static string Said(MainWindow window) => Pane(window).FindControl<TextBlock>("StateText")!.Text ?? "";
    private static Button Button(MainWindow window, string name) => Pane(window).FindControl<Button>(name)!;

    /// <summary>Opens Record and picks the turntable, as the DJ does.</summary>
    private static async Task PickAsync(MainWindow window, SoundSource? source = null)
    {
        await window.OpenRecordingAsync();
        Pane(window).FindControl<ComboBox>("SourceBox")!.SelectedItem = source ?? FakeSources.Turntable;
        await Pane(window).Working;
    }

    private async Task RecordAsync(MainWindow window, short[] sound)
    {
        await Pane(window).RecordOrStopAsync();
        Assert.True(Pane(window).IsRecording);
        _sources.Open!.Play(sound);
        Pane(window).Tick();
    }

    private static readonly short[] TwoSongs = Side.Of(Rate, (3, false), (32, true), (2, false), (33, true), (3, false));

    private static void Shoot(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "gzjam-screenshots")).FullName, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    [AvaloniaFact]
    public async Task No_source_is_opened_until_one_is_chosen_and_it_is_let_go_when_left()
    {
        var window = await WindowAsync();
        Assert.False(window.FindControl<ListBox>("RecordList")!.IsVisible);
        await window.OpenRecordingAsync();
        Assert.Empty(_sources.Opened);
        Assert.Equal("Choose what to record.", Said(window));
        Assert.False(Button(window, "RecordButton").IsEnabled);

        await PickAsync(window);
        Assert.NotNull(_sources.Open);
        Assert.True(Button(window, "RecordButton").IsEnabled);
        window.OpenWhole();
        await Pane(window).Working;
        Assert.Null(_sources.Open);
        Assert.True(window.FindControl<DataGrid>("SongGrid")!.IsVisible);
        Assert.False(window.FindControl<ListBox>("RecordList")!.IsVisible);

        // The next time GZCrate opens, it's chosen already.
        window.Close();
        window = await WindowAsync();
        await window.OpenRecordingAsync();
        Assert.Equal(["usb", "usb"], _sources.Opened);
        window.Close();
        Assert.Null(_sources.Open);
        Assert.False(File.Exists(_file));
    }

    [AvaloniaFact]
    public async Task A_side_is_recorded_split_named_and_saved_into_the_library()
    {
        var window = await WindowAsync();
        await PickAsync(window);
        await RecordAsync(window, TwoSongs);
        Assert.StartsWith("Recording.", Said(window));
        Assert.False(Pane(window).Songs.IsVisible);

        // Another album meanwhile: it goes on.
        window.OpenWhole();
        Assert.True(Pane(window).IsRecording);
        Assert.True(window.FindControl<ListBox>("RecordList")!.IsVisible);
        await window.OpenRecordingAsync();

        await Pane(window).RecordOrStopAsync();
        Assert.Null(_sources.Open);
        var album = Pane(window).Songs.Album!;
        Assert.Equal(["1", "2"], album.Songs.Select(s => s.NumberText));
        (album.Name, album.Artist, album.Year) = ("Atomic Sides", "Count Basie", "1958");
        (album.Songs[0].Title, album.Songs[1].Title) = ("Whirly-Bird", "Li'l Darlin'");
        Dispatcher.UIThread.RunJobs();
        var save = Pane(window).Songs.FindControl<Button>("RipButton")!;
        Assert.Equal("Save 2 songs", save.Content);
        Assert.False(Pane(window).Songs.FindControl<CheckBox>("EjectCheck")!.IsVisible);
        Pane(window).Songs.Rip();
        await window.Working;
        Assert.Contains("Saved 2 songs into", window.FindControl<TextBlock>("StatusText")!.Text);

        string path = Path.Combine(_music, "Count Basie", "Atomic Sides", "02 - Li'l Darlin'.flac");
        using (var file = TagLib.File.Create(path))
        {
            Assert.Equal(("Li'l Darlin'", "Count Basie", 1958u, 2u), (file.Tag.Title, file.Tag.FirstPerformer, file.Tag.Year, file.Tag.Track));
            Assert.Equal($"Recorded from line in (Line In (USB Audio CODEC)), {DateTime.Now:yyyy-MM-dd}", file.Tag.Comment);
            Assert.Equal(Rate, file.Properties.AudioSampleRate);
            Assert.Equal(33.7, file.Properties.Duration.TotalSeconds, 0.7);   // without the groove around it
        }
        // The FLAC holds just what came in, its ends faded.
        var recorded = SongReader.Read(path, Token);
        int from = Pane(window).Splits!.Songs[1].Start * Rate / Second;
        for (int i = Rate; i < Rate + 2000; i++)
            Assert.Equal(TwoSongs[(from + i) * 2] / 32768f, recorded.Channels[0][i]);
        Assert.Contains(window.AllAlbums, a => a.Name == "Atomic Sides" && a.Songs.Count == 2);

        // Saved: another starts without a question, and nothing's left behind.
        await Pane(window).NewAsync();
        Assert.Null(Pane(window).Sound);
        Assert.False(File.Exists(_file));
        Assert.NotNull(_sources.Open);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Splits_are_changed_in_the_window_and_the_names_stay_with_their_songs()
    {
        var window = await WindowAsync();
        await PickAsync(window);
        await RecordAsync(window, TwoSongs);
        await Pane(window).RecordOrStopAsync();
        var pane = Pane(window);
        var album = pane.Songs.Album!;
        (album.Songs[0].Title, album.Songs[1].Title) = ("One", "Two");

        pane.ChoosePlace(20 * Second);
        pane.Split();
        Assert.Equal(["One", "", "Two"], album.Songs.Select(s => s.Title));
        Assert.Equal(["1", "2", "3"], album.Songs.Select(s => s.NumberText));
        album.Songs[0].Rip = false;   // the announcer: left out, and the numbers follow on
        Assert.Equal(["", "1", "2"], album.Songs.Select(s => s.NumberText));
        album.Songs[0].Rip = true;
        pane.Join();   // the split just made is the one chosen
        Assert.Equal(["One", "Two"], album.Songs.Select(s => s.Title));

        // Dragged, close up.
        window.UpdateLayout();
        var close = pane.FindControl<SplitWave>("Close")!;
        int before = pane.Splits!.Marks[1];
        pane.ChooseMark(1);
        window.UpdateLayout();
        var at = close.TranslatePoint(new Point(close.XOf(before), 50), window)!.Value;
        double second = close.XOf(before + Second) - close.XOf(before);
        window.MouseDown(at, MouseButton.Left);
        window.MouseMove(at + new Point(second / 2, 0));
        window.MouseMove(at + new Point(second, 0));
        window.MouseUp(at + new Point(second, 0), MouseButton.Left);
        Assert.InRange(pane.Splits.Marks[1], before + Second - 3, before + Second + 3);
        close.Focus();
        window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
        Assert.InRange(pane.Splits.Marks[1], before + Second - 3 - 7, before + Second + 3 - 7);
        window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
        Assert.True(_player.Playing);
        Assert.Equal((double)pane.Splits.Marks[1] / Second, _player.Position.TotalSeconds, 0.01);
        window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
        Assert.False(_player.Playing);

        // The other side goes on at its end.
        await RecordAsync(window, Side.Of(Rate, (2, false), (31, true), (2, false)));
        await pane.RecordOrStopAsync();
        Assert.Equal(["One", "Two", ""], album.Songs.Select(s => s.Title));
        Assert.Equal("3", album.Songs[2].NumberText);
        window.Close();
    }

    [AvaloniaFact]
    public async Task GZJam_opening_stops_it_and_what_was_recorded_is_kept_even_when_GZCrate_closes()
    {
        var window = await WindowAsync();
        await PickAsync(window);
        await RecordAsync(window, TwoSongs);
        _gzjamOpen = true;
        window.Tick();
        await Pane(window).Working;
        Assert.False(Pane(window).IsRecording);
        Assert.Null(_sources.Open);
        Assert.Contains("stopped when GZJam opened", Said(window));
        Assert.Equal(2, Pane(window).Songs.Album!.Songs.Count);
        Assert.False(Button(window, "RecordButton").IsEnabled);
        var album = Pane(window).Songs.Album!;
        (album.Name, album.Artist, album.Songs[0].Title, album.Songs[1].Title) = ("Atomic", "Count Basie", "One", "Two");
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("Close GZJam to save", Pane(window).Songs.FindControl<TextBlock>("RipText")!.Text);
        Pane(window).PlayOrStop();
        Assert.False(_player.Playing);   // never in the room
        window.Close();

        // Not saved: it's here the next time.
        _gzjamOpen = false;
        window = await WindowAsync();
        Assert.True(window.FindControl<ListBox>("RecordList")!.IsVisible);
        await window.OpenRecordingAsync();
        Assert.Equal(2, Pane(window).Songs.Album!.Songs.Count);
        Assert.Contains("not saved", Pane(window).ListSummary);

        // A new one only after asking.
        Pane(window).Ask = (_, _, _) => Task.FromResult(false);
        await Pane(window).NewAsync();
        Assert.NotNull(Pane(window).Sound);
        Pane(window).Ask = (_, _, _) => Task.FromResult(true);
        await Pane(window).NewAsync();
        Assert.Null(Pane(window).Sound);
        Assert.False(File.Exists(_file));
        window.Close();
    }

    [AvaloniaFact]
    public async Task An_unplugged_turntable_keeps_the_recording_and_one_in_use_can_be_tried_again()
    {
        _sources.Broken["usb"] = "another program is using it";
        var window = await WindowAsync();
        await PickAsync(window);
        Assert.Contains("another program is using it", Said(window));
        _sources.Broken.Clear();
        await RecordAsync(window, TwoSongs);   // Record tries it again

        _sources.Open!.Ended = true;
        Pane(window).Tick();
        await Pane(window).Working;
        Assert.Contains("may have been unplugged", Said(window));
        Assert.Equal(2, Pane(window).Songs.Album!.Songs.Count);

        // Stopped before anything came: no recording, and it says so.
        Pane(window).Ask = (_, _, _) => Task.FromResult(true);
        await Pane(window).NewAsync();
        await Pane(window).RecordOrStopAsync();
        await Pane(window).RecordOrStopAsync();
        Assert.Null(Pane(window).Sound);
        Assert.Contains("Nothing was recorded", Said(window));
        Assert.NotNull(_sources.Open);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_songs_have_room_in_the_smallest_window()
    {
        var window = await WindowAsync();
        foreach (var theme in new[] { Avalonia.Styling.ThemeVariant.Light, Avalonia.Styling.ThemeVariant.Dark })
        {
            window.RequestedThemeVariant = theme;
            await PickAsync(window);
            Pane(window).Tick();
            _sources.Open!.Play(Side.Of(Rate, (1, true)));
            Pane(window).Tick();
            Shoot(window, $"record-ready-{theme}");
            await RecordAsync(window, [.. TwoSongs, .. TwoSongs]);
            _sources.Open!.Play(Side.Of(Rate, (1, true)));
            Pane(window).Tick();
            Shoot(window, $"record-recording-{theme}");
            await Pane(window).RecordOrStopAsync();
            var album = Pane(window).Songs.Album!;
            (album.Name, album.Artist, album.Year, album.Genre) = ("Live at the Savoy", "The Test Orchestra", "1957", "Swing");
            string[] titles = ["Opening Number", "Second Set Blues", "A Slow One", "Closing Time"];
            for (int i = 0; i < album.Songs.Count; i++)
                album.Songs[i].Title = titles[i % 4];
            Pane(window).ChooseMark(1);
            Shoot(window, $"record-split-{theme}");
            (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
            Shoot(window, $"record-small-{theme}");
            var songs = Pane(window).Songs.FindControl<DataGrid>("SongGrid")!;
            Assert.True(songs.Bounds.Height > 60, $"the songs have {songs.Bounds.Height} of {Pane(window).Bounds.Height}");
            (window.Width, window.Height) = (1360, 820);
            Pane(window).Ask = (_, _, _) => Task.FromResult(true);
            await Pane(window).NewAsync();
        }
        window.Close();
    }
}
