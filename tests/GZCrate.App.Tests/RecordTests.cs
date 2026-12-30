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

    // ───────────── A song's own start and end (#526) ─────────────

    private static SongEdge StartOf(int song) => new(song, IsEnd: false);
    private static SongEdge EndOf(int song) => new(song, IsEnd: true);

    [Fact]
    public void A_song_cropped_stays_so_whatever_is_done_to_the_others()
    {
        var first = Side.Of(Rate, (2, false), (40, true), (2, false), (40, true), (2, false), (40, true), (2, false));
        var splits = new SongSplits(Levels(first));
        var found = splits.Songs.ToList();
        int split = splits.Marks[1];
        splits.MoveEdge(StartOf(1), 0);
        Assert.Equal(split, splits.Songs[1].Start);   // never into the song before
        splits.MoveEdge(StartOf(1), 50 * Second);
        splits.MoveEdge(EndOf(1), 40 * Second);
        Assert.Equal((50 * Second, 51 * Second), splits.Songs[1]);   // a second is left
        splits.MoveEdge(EndOf(1), 70 * Second);
        splits.Fade(EndOf(1), 3 * Second);
        Assert.Equal([found[0], (50 * Second, 70 * Second), found[2]], splits.Songs);
        Assert.Equal([(0, 0), (0, 3 * Second), (0, 0)], splits.Fades);
        Assert.Equal([false, true, false], Enumerable.Range(0, 3).Select(splits.IsCropped));

        // The silence, the search and the record's other side.
        splits.Trims = false;
        Assert.Equal((50 * Second, 70 * Second), splits.Songs[1]);
        Assert.Equal(0, splits.Songs[0].Start);
        splits.Trims = true;
        splits.Move(1, split + Second);
        splits.Split(20 * Second);
        splits.FindAgain([]);
        Assert.Equal([0, split + Second, splits.Marks[2], first.Length / 2 / Rate * Second], splits.Marks);
        Assert.Equal((50 * Second, 70 * Second), splits.Songs[1]);
        int length = first.Length / 2 / Rate * Second;
        splits.GoOn(Levels([.. first, .. Side.Of(Rate, (2, false), (35, true), (2, false))]), length);
        Assert.Equal((4, (50 * Second, 70 * Second), (0, 3 * Second)), (splits.Songs.Count, splits.Songs[1], splits.Fades[1]));

        // Split, each half keeps its own end; joined, the ends are the outer ones.
        splits.Split(60 * Second);
        Assert.Equal((50 * Second, 70 * Second), (splits.Songs[1].Start, splits.Songs[2].End));
        Assert.Equal([(0, 0), (0, 3 * Second)], splits.Fades.Skip(1).Take(2));
        splits.Join(2);
        Assert.Equal(((50 * Second, 70 * Second), (0, 3 * Second)), (splits.Songs[1], splits.Fades[1]));

        // A split dragged over its end pushes it, and lets it go again.
        splits.Move(2, 65 * Second);
        Assert.Equal(65 * Second, splits.Songs[1].End);
        splits.Move(2, 85 * Second);
        Assert.Equal(70 * Second, splits.Songs[1].End);
        splits.Uncrop(1);
        Assert.False(splits.IsCropped(1));
        Near(84.5, splits.Songs[1].End);
        Assert.Equal((0, 0), splits.Fades[1]);
    }

    [Fact]
    public void A_short_song_has_room_for_both_its_fades()
    {
        var splits = new SongSplits(Levels(Side.Of(Rate, (12, true))));
        splits.Fade(StartOf(0), 10 * Second);
        splits.Fade(EndOf(0), 10 * Second);
        Assert.Equal((6 * Second, 6 * Second), splits.Fades[0]);
        Assert.Equal(10 * Second, splits.FadeOf(EndOf(0)));   // as chosen, once there's room
    }

    [Fact]
    public void Fades_are_in_the_sound_saved_and_what_is_played_to_check_is_the_same()
    {
        var level = new short[Rate * 2 * 10];
        Array.Fill(level, (short)10000);
        using var sound = RecordedSound.Create(_file, Rate);
        sound.Append(level);
        sound.Finish();
        var song = new CdTrack(1, 2 * Second, 6 * Second, true) { FadeIn = Second, FadeOut = 2 * Second };
        var saved = new byte[song.Frames * sound.BytesPerFrame];
        using (var reader = sound.Read(song.Start, song.Frames, song.FadeIn, song.FadeOut))
        {
            // In pieces, as it's encoded.
            var piece = new byte[sound.BytesPerFrame * 32];
            int at = 0;
            for (int read; (read = reader.Read(piece, Token)) > 0; at += read)
                piece.AsSpan(0, read).CopyTo(saved.AsSpan(at));
            Assert.Equal(saved.Length, at);
        }
        var whole = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(saved).ToArray();
        short At(double seconds) => whole[(int)(seconds * Rate) * 2];
        Assert.Equal((0, 0), (whole[0], whole[^1]));
        Assert.InRange(At(0.5), 4990, 5010);
        Assert.Equal((10000, 10000), (At(1), At(3.99)));
        Assert.InRange(At(5), 4990, 5010);
        for (int i = 2; i < Rate * 2; i += 2)
            Assert.True(whole[i] >= whole[i - 2], $"steps down at {i}");

        Assert.Equal(whole[..(3 * Rate * 2)], sound.Part(song, last: false, 3 * Second));
        Assert.Equal(whole[^(3 * Rate * 2)..], sound.Part(song, last: true, 3 * Second));
        Assert.Equal(whole, sound.Part(song, last: true, 60 * Second));
        sound.Delete();
    }

    [Fact]
    public async Task A_part_played_to_check_ends_by_itself()
    {
        SongReader.Engine.UseNoSoundDevice();
        int stream = SoundPlayer.Open(Side.Of(Rate, (0.5, true)), Rate);
        Assert.NotEqual(0, stream);
        try
        {
            Assert.True(ManagedBass.Bass.ChannelPlay(stream));
            Assert.Equal(ManagedBass.PlaybackState.Playing, ManagedBass.Bass.ChannelIsActive(stream));
            for (int i = 0; i < 100 && ManagedBass.Bass.ChannelIsActive(stream) != ManagedBass.PlaybackState.Stopped; i++)
                await Task.Delay(50, Token);
            Assert.Equal(ManagedBass.PlaybackState.Stopped, ManagedBass.Bass.ChannelIsActive(stream));   // never stalled, waiting for more
        }
        finally
        {
            ManagedBass.Bass.StreamFree(stream);
        }
    }

    [AvaloniaFact]
    public async Task A_song_is_cropped_and_faded_in_the_window_heard_and_saved_so()
    {
        var window = await WindowAsync();
        await PickAsync(window);
        await RecordAsync(window, TwoSongs);
        await Pane(window).RecordOrStopAsync();
        var pane = Pane(window);
        var album = pane.Songs.Album!;
        (album.Name, album.Artist, album.Songs[0].Title, album.Songs[1].Title) = ("Atomic Sides", "Count Basie", "One", "Two");
        var close = pane.FindControl<SplitWave>("Close")!;
        var found = pane.Splits!.Songs.ToList();

        window.UpdateLayout();
        // Its row chosen, the tools are for it, and its start is in the closer look.
        pane.Songs.FindControl<DataGrid>("SongGrid")!.SelectedIndex = 1;
        Assert.Equal("Song 2", pane.FindControl<TextBlock>("SongText")!.Text);
        Assert.Equal(StartOf(1), close.ChosenEdge);
        Assert.False(Button(window, "UncropButton").IsEnabled);
        Button(window, "EndButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Assert.Equal(5 * Rate * 2, _player.Part!.Length);
        Assert.Equal((found[1].End - 5.0 * Second) / Second, _player.Position.TotalSeconds, 0.01);
        pane.PlayOrStop();

        // Its end dragged by its grip, 6 seconds in; the split and the first song stay.
        window.UpdateLayout();
        var grip = close.GripOf(EndOf(1));
        var at = close.TranslatePoint(grip.Center, window)!.Value;
        double second = close.XOf(Second) - close.XOf(0);
        window.MouseDown(at, MouseButton.Left);
        window.MouseMove(at - new Point(3 * second, 0));
        window.MouseMove(at - new Point(6 * second, 0));
        window.MouseUp(at - new Point(6 * second, 0), MouseButton.Left);
        Assert.InRange(pane.Splits.Songs[1].End, found[1].End - 6 * Second - 3, found[1].End - 6 * Second + 3);
        Assert.Equal((found[0], found[1].Start), (pane.Splits.Songs[0], pane.Splits.Songs[1].Start));
        int end = pane.Splits.Songs[1].End;
        window.KeyPress(Key.Left, RawInputModifiers.Shift, PhysicalKey.ArrowLeft, null);
        Assert.Equal(end - Second, pane.Splits.Songs[1].End);
        window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
        Assert.NotNull(_player.Part);   // its last seconds, not what comes after it
        window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
        Assert.False(_player.Playing);

        // Typing another song's name while one is heard doesn't stop it.
        pane.ChoosePlace(10 * Second);
        pane.PlayOrStop();
        pane.Songs.FindControl<DataGrid>("SongGrid")!.SelectedIndex = 1;
        Assert.True(_player.Playing && _player.Position == TimeSpan.FromSeconds(10));
        Assert.Equal("Song 2", pane.FindControl<TextBlock>("SongText")!.Text);
        pane.PlayOrStop();

        pane.FindControl<ComboBox>("FadeOutBox")!.SelectedIndex = 3;
        Assert.Equal((0, 3 * Second), pane.Splits.Fades[1]);
        Assert.Equal(EndOf(1), close.ChosenEdge);
        pane.ChooseEdge(StartOf(0));
        Assert.Equal(0, pane.FindControl<ComboBox>("FadeOutBox")!.SelectedIndex);   // the first song has none
        Assert.False(Button(window, "UncropButton").IsEnabled);
        pane.FindAgain();
        Dispatcher.UIThread.RunJobs();

        pane.Songs.Rip();
        await window.Working;
        var saved = SongReader.Read(Path.Combine(_music, "Count Basie", "Atomic Sides", "02 - Two.flac"), Token);
        Assert.Equal((end - Second - found[1].Start) * (Rate / Second), saved.Samples);
        Assert.InRange(saved.Channels[0][^(Rate / 4)..].Max(Math.Abs), 0, 0.02f);   // faded away
        Assert.True(pane.Sound!.IsSaved);

        pane.ChooseEdge(EndOf(1));
        pane.Uncrop();
        Assert.Equal(found, pane.Splits.Songs);
        Assert.False(pane.Sound.IsSaved);   // what's saved isn't this any more
        window.Close();
    }

    [AvaloniaFact]
    public async Task Grips_of_songs_that_touch_are_side_by_side_and_leave_the_split_free()
    {
        var window = await WindowAsync();
        await PickAsync(window);
        await RecordAsync(window, TwoSongs);
        await Pane(window).RecordOrStopAsync();
        var pane = Pane(window);
        pane.FindControl<CheckBox>("SilenceCheck")!.IsChecked = false;   // each song goes to the split
        pane.ChooseMark(1);
        window.UpdateLayout();
        var close = pane.FindControl<SplitWave>("Close")!;
        double x = close.XOf(pane.Splits!.Marks[1]), low = close.Bounds.Height - 5;
        Assert.Equal(EndOf(0), close.EdgeAt(new Point(x - 6, low)));
        Assert.Equal(StartOf(1), close.EdgeAt(new Point(x + 6, low)));
        Assert.Null(close.EdgeAt(new Point(x + 1, 30)));   // higher up, the split
        Assert.Equal(1, close.MarkAt(new Point(x + 1, 30)));
        Assert.Null(close.EdgeAt(new Point(x + 5, 5)));    // and its number
        Assert.Null(pane.FindControl<SplitWave>("Whole")!.EdgeAt(new Point(0, 70)));
        pane.Songs.Album!.Songs[1].Rip = false;
        Assert.NotEqual(StartOf(1), close.EdgeAt(new Point(x + 6, low)));   // left out: nothing to set
        window.Close();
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

    // ───────────── Which of the album's songs they are (#563) ─────────────

    private static readonly short[] OneSong = Side.Of(Rate, (3, false), (33, true), (3, false));

    /// <summary>An album of songs named "Song 1" on, each as long as said (null: MusicBrainz doesn't say).</summary>
    private static List<ReleaseTrack> Tracks(int disc, params int?[] seconds) =>
        [.. seconds.Select((s, i) => new ReleaseTrack(disc, i + 1, $"Song {i + 1}{(disc > 1 ? $" of disc {disc}" : "")}", i == 5 ? "Joe Williams" : "Count Basie",
            i == 5 ? "1955" : null, s is { } length ? TimeSpan.FromSeconds(length) : null))];

    /// <summary>Records a sound and finds its album by name, as the DJ does.</summary>
    private async Task<(MainWindow Window, CdView Songs, CdAlbum Album)> FoundAsync(short[] sound, List<ReleaseTrack> tracks, Action<CdAlbum>? typed = null)
    {
        var window = await WindowAsync();
        await PickAsync(window);
        await RecordAsync(window, sound);
        await Pane(window).RecordOrStopAsync();
        var songs = Pane(window).Songs;
        typed?.Invoke(songs.Album!);
        songs.ShowLookup = _ => Task.FromResult<LookupChoice?>(new LookupChoice(
            new Release("atomic", "Atomic Sides", "Count Basie", "1958", "1958", "US", "LP", tracks.Count), tracks, "1958", null));
        await songs.SearchAsync();
        Dispatcher.UIThread.RunJobs();
        return (window, songs, songs.Album!);
    }

    private static string LookupSaid(CdView songs) => songs.FindControl<TextBlock>("LookupText")!.Text ?? "";

    [AvaloniaFact]
    public async Task One_song_recorded_is_the_album_s_song_of_its_length()
    {
        var (window, songs, album) = await FoundAsync(OneSong, Tracks(1, 200, 150, 260, 90, 180, 34, 220));
        var song = Assert.Single(album.Songs);
        Assert.Equal(("6", "Song 6", "Joe Williams", "1955"), (song.NumberText, song.Title, song.Artist, song.Year));
        Assert.Contains("by its length", LookupSaid(songs));

        // Its number on the album is the file's, in its name and its tags.
        songs.Rip();
        await window.Working;
        string path = Path.Combine(_music, "Count Basie", "Atomic Sides", "06 - Song 6.flac");
        Assert.True(File.Exists(path), string.Join(", ", Directory.GetFiles(_music, "*.flac", SearchOption.AllDirectories)));
        using var file = TagLib.File.Create(path);
        Assert.Equal((6u, "Song 6", 1955u), (file.Tag.Track, file.Tag.Title, file.Tag.Year));
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(34)]    // two as long as it
    [InlineData(null)]  // MusicBrainz doesn't say how long one is
    public async Task One_song_that_could_be_any_is_asked_about_never_taken_for_the_first(int? third)
    {
        var (window, songs, album) = await FoundAsync(OneSong, Tracks(1, 200, 150, third, 90, 180, 34, 220));
        var song = Assert.Single(album.Songs);
        Assert.Equal(("", ""), (song.NumberText, song.Title));
        Assert.Equal("Which of the album's 7 songs is this? Pick it with ▾ beside its title.", LookupSaid(songs));
        Assert.False(songs.FindControl<Button>("RipButton")!.IsEnabled);
        Assert.Equal("Which song is it?", song.State);
        Assert.StartsWith("Pick which song it is", songs.FindControl<TextBlock>("RipText")!.Text);
        Shoot(window, "record-which-song");

        var menu = songs.SongMenu(song)!;
        Assert.Equal(7, menu.Items.Count);
        var sixth = (MenuItem)menu.Items[5]!;
        Assert.Equal("6. Song 6 · Joe Williams · 0:34", ((TextBlock)sixth.Header!).Text);
        sixth.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(("6", "Song 6", "Joe Williams", "1955"), (song.NumberText, song.Title, song.Artist, song.Year));
        Assert.DoesNotContain("Which of", LookupSaid(songs));
        Assert.True(songs.FindControl<Button>("RipButton")!.IsEnabled);
        Assert.EndsWith("06 - Song 6.flac", song.WillBe);
        Shoot(window, "record-song-picked");
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_title_typed_says_which_song_it_is()
    {
        var (window, _, album) = await FoundAsync(OneSong, Tracks(1, null, null, null, null, null, null), a => a.Songs[0].Title = "song 4");
        Assert.Equal(("4", "Song 4"), (album.Songs[0].NumberText, album.Songs[0].Title));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Side_B_is_picked_once_and_the_songs_after_it_follow_on()
    {
        // Nothing says where it starts: from the first, to check.
        var (window, songs, album) = await FoundAsync(TwoSongs, Tracks(1, null, null, null, null, null, null));
        Assert.Equal(["Song 1", "Song 2"], album.Songs.Select(s => s.Title));
        Assert.Contains("6 songs and the recording 2", LookupSaid(songs));
        album.Pick(album.Songs[0], album.Match!.Tracks[3]);
        Assert.Equal(["Song 4", "Song 5"], album.Songs.Select(s => s.Title));
        Assert.Equal(["4", "5"], album.Songs.Select(s => s.NumberText));

        // A number typed is that song too, but never over a title of the DJ's own.
        album.Songs[1].NumberText = "6";
        Assert.Equal(["Song 4", "Song 6"], album.Songs.Select(s => s.Title));
        album.Songs[1].Title = "Encore";
        album.Songs[1].NumberText = "2";
        Assert.Equal(("2", "Encore"), (album.Songs[1].NumberText, album.Songs[1].Title));
        album.Pick(album.Songs[0], album.Match!.Tracks[0]);
        Assert.Equal(["Song 1", "Encore"], album.Songs.Select(s => s.Title));
        album.Songs[1].NumberText = "two";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Not a number", album.Songs[1].State);
        Assert.False(songs.FindControl<Button>("RipButton")!.IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Side_B_is_found_by_its_lengths_and_what_is_recorded_after_goes_on()
    {
        var (window, songs, album) = await FoundAsync(TwoSongs, Tracks(1, 200, 150, 260, 33, 34, 220));
        Assert.Equal(["4", "5"], album.Songs.Select(s => s.NumberText));
        Assert.Contains("by their lengths", LookupSaid(songs));

        await RecordAsync(window, Side.Of(Rate, (2, false), (31, true), (2, false)));
        await Pane(window).RecordOrStopAsync();
        Assert.Equal(["Song 4", "Song 5", "Song 6"], album.Songs.Select(s => s.Title));
        Assert.Equal("6", album.Songs[2].NumberText);

        // Split in two by hand: which song the new one is, isn't known.
        Pane(window).ChoosePlace(20 * Second);
        Pane(window).Split();
        Assert.Equal(["4", "", "5", "6"], album.Songs.Select(s => s.NumberText));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_set_of_discs_is_searched_for_the_song_and_offers_each_disc()
    {
        var (window, songs, album) = await FoundAsync(OneSong, [.. Tracks(1, 200, 150, 260), .. Tracks(2, 180, 34)]);
        Assert.Equal(("2", "Song 2 of disc 2"), (album.Songs[0].NumberText, album.Songs[0].Title));
        Assert.Equal("Atomic Sides (Disc 2)", album.Name);
        Assert.Equal([1, 2], album.Matches!.Select(m => m.Disc));
        Assert.Equal(2, ((DiscMatch)songs.FindControl<ComboBox>("MatchBox")!.SelectedItem!).Disc);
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
            Pane(window).Fade(EndOf(1), 5 * Second);
            Pane(window).MoveEdge(EndOf(1), Pane(window).Splits!.Songs[1].End - 3 * Second);
            Shoot(window, $"record-crop-{theme}");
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
