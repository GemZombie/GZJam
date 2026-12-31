using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using GZJam.Library;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>
/// Trim song (#526): a shorter copy is saved beside the song, which never changes; the sound kept is
/// exactly the song's; and its cues move by what was cut from the start.
/// </summary>
public sealed class TrimTests : IDisposable
{
    private const int Rate = 44100, Second = RecordedSound.FramesPerSecond;

    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-trim-").FullName;
    private readonly string _music;
    private readonly LibraryDatabase _database;
    private readonly LibraryRoot _root;

    public TrimTests()
    {
        _database = new LibraryDatabase(Path.Combine(_folder, "library.db"));
        _music = Path.Combine(_folder, "Music");
        Directory.CreateDirectory(_music);
        _root = _database.AddRoot(_music);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>A tone each side, with silence before and after: 16-bit stereo.</summary>
    private string Song(string name, double before = 3, double tone = 20, double after = 5, int rate = Rate)
    {
        string path = Path.GetFullPath(Path.Combine(_music, name));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        int samples = (int)((before + tone + after) * rate);
        using (var file = new BinaryWriter(File.Create(path)))
        {
            file.Write("RIFF"u8); file.Write(36 + samples * 4); file.Write("WAVEfmt "u8); file.Write(16);
            file.Write((short)1); file.Write((short)2); file.Write(rate); file.Write(rate * 4);
            file.Write((short)4); file.Write((short)16); file.Write("data"u8); file.Write(samples * 4);
            for (int i = 0; i < samples; i++)
            {
                double t = (double)i / rate;
                bool on = t >= before && t < before + tone;
                file.Write((short)(on ? 12000 * Math.Sin(2 * Math.PI * 330 * t) : 0));
                file.Write((short)(on ? 9000 * Math.Sin(2 * Math.PI * 440 * t) : 0));
            }
        }
        using var tagged = TagLib.File.Create(path);
        TagWriter.Apply(tagged, new Dictionary<string, string?> { [SongFields.Title] = "Caldonia", [SongFields.Artist] = "Louis Jordan" });
        tagged.Save();
        return path;
    }

    private void Scan() => new LibraryScanner(_database).Scan(_root, cancellationToken: Token);

    private SongRow Row(string path) => new(_database.FindTrack(path)!);

    private static readonly SongMarks Unmarked = new(Rating.Unrated, Energy.Unset, []);

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    // ───────────── The copy ─────────────

    [Theory]
    [InlineData(44100)]
    [InlineData(48000)]
    [InlineData(22050)]
    [InlineData(8000)]
    public void What_is_kept_is_exactly_the_songs_sound(int rate)
    {
        string song = Song("Caldonia.wav", rate: rate);
        byte[] before = File.ReadAllBytes(song);
        Scan();
        var whole = SongReader.Read(song, Token);
        int frames = SoundPicture.FramesOf(whole);
        var job = CopyJob.Run(_database, [new TrimOrder(song, new SongTrim(5 * Second, 15 * Second, 0, 0, frames))], stop: Token);

        Assert.Empty(job.Failed);
        string copy = Path.Combine(_music, "Caldonia (trimmed).flac");
        Assert.Equal([copy], job.Made);
        Assert.Equal(before, File.ReadAllBytes(song));
        var kept = SongReader.Read(copy, Token);
        Assert.Equal((rate, 2, 10 * rate), (kept.Rate, kept.Channels.Length, kept.Samples));
        int edge = rate / Second + 1;   // the first and last 1/75 of a second fade
        for (int c = 0; c < 2; c++)
        {
            Assert.True(whole.Channels[c].AsSpan(5 * rate + edge, 10 * rate - 2 * edge).SequenceEqual(kept.Channels[c].AsSpan(edge, 10 * rate - 2 * edge)));
            Assert.True(Math.Abs(kept.Channels[c][0]) < 0.001 && Math.Abs(kept.Channels[c][^1]) < 0.001);
        }
        var track = _database.FindTrack(copy)!;
        Assert.Equal(("Caldonia (trimmed)", "Louis Jordan"), (track.Title, track.Artist));
        Assert.Equal(SongVersions.Key("Caldonia", "Louis Jordan"), SongVersions.Key(track.Title, track.Artist));
    }

    [Fact]
    public void An_end_not_cut_is_left_alone_and_a_fade_fades()
    {
        var song = new Recording([Enumerable.Repeat(0.5f, 10 * Rate).ToArray()], Rate);
        var start = new SongTrim(2 * Second, 10 * Second, 0, 0, 10 * Second).Of(song).Channels[0];
        Assert.Equal((8 * Rate, 0.5f), (start.Length, start[^1]));
        Assert.True(start[0] < 0.01);

        var faded = new SongTrim(0, 8 * Second, 0, 2 * Second, 10 * Second);
        var all = faded.Of(song).Channels[0];
        Assert.Equal((0.5f, 0.5f), (all[0], all[6 * Rate - 1]));
        Assert.InRange(all[7 * Rate], 0.24, 0.26);
        Assert.True(all[^1] < 0.001);
        // Its last seconds heard by themselves are the same as in the copy.
        Assert.Equal(all[(5 * Rate)..], faded.Of(song, 5 * Second, 3 * Second).Channels[0]);
    }

    [Fact]
    public void Cues_and_jumps_move_by_what_was_cut_and_the_rest_of_GZJams_goes_along()
    {
        string song = Song("Caldonia.wav");
        Scan();
        SongCue[] cues = [new(1, S(2)), new(2, S(4.98)), new(3, S(10.5)), new(4, S(24))];
        SongJump[] jumps = [new(S(8), S(12)), new(S(14), S(3))];
        _database.SetCues(song, cues);
        _database.SetJumps(song, jumps);
        _database.SetTrim(song, new ManualTrim(S(5), S(20), FadeOut: true));
        _database.SetRating([song], Rating.Loved);
        _database.SetManualBpm([song], 144);

        var job = CopyJob.Run(_database, [new TrimOrder(song, new SongTrim(5 * Second, 20 * Second, 0, 0, 28 * Second))], stop: Token);
        Assert.True(job.IsAdded);
        string copy = job.Made[0];
        // The first was cut off, and so was the last; one a hair before the cut is at the start.
        Assert.Equal([new(2, TimeSpan.Zero), new SongCue(3, S(5.5))], _database.GetCues(copy));
        Assert.Equal([new SongJump(S(3), S(7))], _database.GetJumps(copy));
        Assert.True(_database.GetTrim(copy).IsEmpty);
        var track = _database.FindTrack(copy)!;
        Assert.Equal((Rating.Loved, 144), (track.Rating, (int)track.Bpm!.Value));

        // The song's own are as they were, before and after Undo.
        Assert.Empty(job.Undo());
        Assert.Equal(cues, _database.GetCues(song));
        Assert.Equal(jumps, _database.GetJumps(song));
        Assert.Equal(new ManualTrim(S(5), S(20), FadeOut: true), _database.GetTrim(song));
        Assert.Empty(_database.GetCues(copy));
        Assert.False(File.Exists(copy));
        Assert.True(File.Exists(song));
    }

    [Fact]
    public void The_heart_and_labels_can_move_to_the_copy_and_Undo_gives_them_back()
    {
        string song = Song("Caldonia.wav");
        Scan();
        _database.SetRating([song], Rating.Loved);
        _database.SetEnergy([song], Energy.High);
        _database.AddLabel([song], "Lindy");
        _database.AddLabel([song], "Late");
        _database.SetManualBpm([song], 144);
        var marks = _database.GetSongMarks(song);
        Assert.Equal("heart, energy and labels", TrimWindow.DescribeMarks(marks));

        var job = CopyJob.Run(_database, [new TrimOrder(song, new SongTrim(Second, 20 * Second, 0, 0, 28 * Second), MovesMarks: true)], stop: Token);
        Assert.Equivalent(marks, _database.GetSongMarks(job.Made[0]), strict: true);
        Assert.True(_database.GetSongMarks(song).IsEmpty);
        Assert.Equal((144, 144), ((int)_database.FindTrack(song)!.Bpm!.Value, (int)_database.FindTrack(job.Made[0])!.Bpm!.Value));   // what it sounds like stays with both

        // What the DJ gave the song since wins over what comes back.
        _database.SetEnergy([song], Energy.Low);
        Assert.Empty(job.Undo());
        Assert.Equivalent(marks with { Energy = Energy.Low }, _database.GetSongMarks(song), strict: true);
        Assert.True(_database.GetSongMarks(job.Made[0]).IsEmpty);

        // A copy that Undo leaves keeps what it took.
        job = CopyJob.Run(_database, [new TrimOrder(song, new SongTrim(Second, 20 * Second, 0, 0, 28 * Second), MovesMarks: true)], stop: Token);
        File.AppendAllText(job.Made[0], "x");
        Assert.Single(job.Undo());
        Assert.True(_database.GetSongMarks(song).IsEmpty);
        Assert.Equal(Rating.Loved, _database.GetSongMarks(job.Made[0]).Rating);
    }

    [AvaloniaFact]
    public async Task Moving_them_is_offered_only_when_there_are_some_and_is_off_at_first()
    {
        string path = Song("Caldonia.wav");
        Scan();
        foreach (bool move in (bool[])[false, true])
        {
            var window = new TrimWindow(Row(path), [], default, Unmarked with { Rating = Rating.Loved }, new QuietPlayer(), () => false);
            window.Show();
            await window.Loaded;
            Assert.True(window.MoveCheck.IsVisible);
            Assert.Equal("Move its heart to the copy, off this song", window.MoveCheck.Content);
            if (move)
                window.MoveCheck.IsChecked = true;
            window.Save();
            Assert.Equal(move, window.Result!.MovesMarks);
        }
        var none = new TrimWindow(Row(path), [], default, Unmarked, new QuietPlayer(), () => false);
        Assert.False(none.MoveCheck.IsVisible);
        none.Close();
    }

    [Fact]
    public void The_version_played_first_stays_the_one_the_DJ_chose()
    {
        string song = Song("Caldonia.wav");
        Scan();
        _database.SetFirstVersion(song);
        var job = CopyJob.Run(_database, [new TrimOrder(song, new SongTrim(Second, 20 * Second, 0, 0, 28 * Second))], stop: Token);
        using var c = new SqliteConnection($"Data Source={_database.DatabasePath}");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT path FROM song_versions WHERE first = 1;";
        Assert.Equal(song, cmd.ExecuteScalar());
        Assert.Single(job.Made);
    }

    [Fact]
    public void A_song_changed_or_too_long_is_said()
    {
        string song = Song("Caldonia.wav");
        var job = CopyJob.Run(_database, [new TrimOrder(song, new SongTrim(0, Second, 0, 0, 99 * Second))], stop: Token);
        Assert.Equal([(song, "the file changed since it was opened")], job.Failed);
        Assert.Empty(job.Made);
        Assert.Equal("it's longer than 20 minutes", Assert.Throws<SongReadException>(() =>
            SongReader.Read(Song("side.wav", 0, 1201, 0, 8000), Token, SongTrim.Longest)).Message);
    }

    // ───────────── The window ─────────────

    /// <summary>A player that makes no sound, and says what it was asked.</summary>
    private sealed class QuietPlayer : IComparePlayer
    {
        public Recording? Sound { get; private set; }
        public bool Playing { get; private set; }
        public bool Released { get; private set; }
        public TimeSpan Position { get; set; }
        public void Load(Recording? sound) => (Sound, Playing, Position) = (sound, false, TimeSpan.Zero);
        public void Switch(Recording sound) => Sound = sound;
        public string? Play()
        {
            Playing = true;
            return null;
        }
        public void Stop() => Playing = false;
        public void Release() => (Playing, Released) = (false, true);
        public void Dispose() { }
    }

    [AvaloniaFact]
    public async Task The_window_finds_the_silence_and_the_ends_are_dragged()
    {
        string path = Song("Caldonia.wav");
        Scan();
        var player = new QuietPlayer();
        bool gzjam = false;
        var window = new TrimWindow(Row(path), [new(1, S(10)), new(2, S(22))], default, Unmarked, player, () => gzjam);
        window.Show();
        await window.Loaded;

        // Silence found at both ends, a little of it kept.
        Assert.InRange(window.Trim!.Start, 2.6 * Second, 3 * Second);
        Assert.InRange(window.Trim.End, 23 * Second, 24 * Second);
        Assert.Equal("Its cues go along, at the same places in the music.", window.CuesText.Text);
        window.MoveEdge(new SongEdge(0, IsEnd: false), 0);
        window.MoveEdge(new SongEdge(0, IsEnd: true), 28 * Second);
        Assert.True(window.Trim.IsWhole);
        Assert.False(window.SaveButton.IsEnabled);
        Assert.StartsWith("Nothing is cut yet", window.SummaryText.Text);

        // The end by the mouse, in the picture of all of it.
        window.UpdateLayout();
        var end = new SongEdge(0, IsEnd: true);
        var grip = window.Wave.HandleOf(isEnd: true).Center;
        Avalonia.Point At(Avalonia.Point p) => Avalonia.VisualExtensions.TranslatePoint(window.Wave, p, window)!.Value;
        window.MouseDown(At(grip), MouseButton.Left);
        var to = new Avalonia.Point(window.Wave.XOf(20 * Second) + grip.X - window.Wave.XOf(28 * Second), grip.Y);
        window.MouseMove(At(to));
        window.MouseUp(At(to), MouseButton.Left);
        Assert.InRange(window.Trim.End, 19.9 * Second, 20.1 * Second);
        Assert.Equal("Cue 2 is in a part that's cut off, so the copy won't have it. The others go along, at the same places in the music.", window.CuesText.Text);

        // Close up, where a tenth of a second is seen; by its key, and by the arrow keys.
        window.LookAt(end);
        Assert.Equal(20 * Second, window.Wave.View.To - window.Wave.View.From, 1.0);
        Assert.InRange(window.Trim.End, window.Wave.View.From, window.Wave.View.To);
        int was = window.Trim.End;
        window.EndEarlier.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Assert.InRange(was - window.Trim.End, 7, 8);
        window.LookAt(null);
        Assert.Equal((0, 28 * Second), window.Wave.View);
        window.Wave.Focus();
        window.MoveEdge(end, 20 * Second);
        window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.Shift);
        Assert.Equal(19 * Second, window.Trim.End);
        window.MoveEdge(new SongEdge(0, IsEnd: false), 4 * Second);
        window.FadeOutBox.SelectedIndex = 2;
        Assert.Equal((0, 2 * Second), (window.Trim.FadeIn, window.Trim.FadeOut));
        Assert.Equal("Cuts 0:04.0 off the start and 0:09.0 off the end. The song will be 0:15.0.", window.SummaryText.Text);

        // Its end is heard as it's saved, and the line follows.
        window.PlayEdge(end);
        Assert.True(player.Playing);
        Assert.Equal(7, player.Sound!.Length.TotalSeconds, 2);
        player.Position = S(3);
        window.Tick();
        Assert.Equal(15 * Second, window.Wave.At, 1.0);
        window.ChoosePlace(6 * Second);
        Assert.Equal((28, 6), ((int)player.Sound.Length.TotalSeconds, (int)player.Position.TotalSeconds));   // the song itself, from there

        gzjam = true;
        window.Tick();
        Assert.True(player is { Playing: false, Released: true });
        window.PlayOrStop();
        Assert.False(player.Playing);
        window.Save();
        Assert.Null(window.Result);
        gzjam = false;
        window.Tick();
        window.Save();
        Assert.Equal(new SongTrim(4 * Second, 19 * Second, 0, 2 * Second, 28 * Second), window.Result!.Trim);
    }

    [AvaloniaFact]
    public async Task It_opens_with_the_start_and_end_set_in_GZJam()
    {
        string path = Song("Caldonia.wav");
        Scan();
        var window = new TrimWindow(Row(path), [], new ManualTrim(S(6), S(18), FadeOut: true), Unmarked, new QuietPlayer(), () => false);
        window.Show();
        await window.Loaded;
        Assert.Equal(new SongTrim(6 * Second, 18 * Second, 0, 5 * Second, 28 * Second), window.Trim);
        Assert.False(window.CuesText.IsVisible);
        window.Reset();
        Assert.InRange(window.Trim!.Start, 2.6 * Second, 3 * Second);
        Assert.Equal(0, window.Trim.FadeOut);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_song_that_cant_be_read_says_why()
    {
        string path = Path.Combine(_music, "broken.mp3");
        File.WriteAllText(path, "no music here");
        Scan();
        var window = new TrimWindow(Row(path), [], default, Unmarked, new QuietPlayer(), () => false);
        window.Show();
        await window.Loaded;
        Assert.StartsWith("This song can't be trimmed: ", window.ProblemText.Text);
        Assert.False(window.SaveButton.IsEnabled);
        window.PlayOrStop();
        window.Tick();
        window.Close();
    }

    /// <summary>Selects just this song: the grid tells of a change once it's laid out.</summary>
    private static void Select(MainWindow window, string path)
    {
        window.SongGrid.SelectedItem = null;
        window.SongGrid.SelectedItem = window.Songs.Single(s => s.Path == path);
        window.UpdateLayout();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(path, Assert.Single(window.SongGrid.SelectedItems.OfType<SongRow>()).Path);
    }

    [AvaloniaFact]
    public async Task The_main_window_saves_the_copy_and_undoes_it()
    {
        string song = Song("Jump/01 Caldonia.wav"), other = Song("Jump/02 Choo Choo.wav");
        Scan();
        _database.SetCues(song, [new(1, S(10))]);
        bool gzjam = false;
        var window = new MainWindow(LibraryStatus.Of(_database.DatabasePath), () => gzjam) { NewPlayer = () => new QuietPlayer() };
        window.Show();
        await window.AlbumsLoaded;
        window.Open(window.AllAlbums[0]);
        window.ShowTrim = async trim =>
        {
            await trim.Loaded;
            trim.MoveEdge(new SongEdge(0, IsEnd: false), 4 * Second);
            trim.Save();
            return trim.Result;
        };
        window.SongGrid.SelectAll();
        await window.TrimAsync();
        Assert.StartsWith("Select one song to trim", window.StatusText.Text);

        Select(window, song);
        await window.TrimAsync();
        Assert.Equal("Saved “01 Caldonia (trimmed).flac” beside the song.", window.StatusText.Text);
        string copy = Path.Combine(_music, "Jump", "01 Caldonia (trimmed).flac");
        Assert.Equal([new SongCue(1, S(6))], _database.GetCues(copy));
        Assert.Contains(window.Songs, s => s.Path == copy);

        await window.UndoAsync();
        Assert.Equal("Took away 1 trimmed copy.", window.StatusText.Text);
        Assert.Equal([song, other], window.Songs.Select(s => s.Path).Order(StringComparer.Ordinal));
        Assert.Equal([new SongCue(1, S(10))], _database.GetCues(song));

        gzjam = true;
        window.Tick();
        Select(window, song);
        window.ShowTrim = _ => throw new InvalidOperationException("shown while GZJam is open");
        await window.TrimAsync();
        Assert.StartsWith("Close GZJam to trim a song", window.StatusText.Text);
        window.Close();
    }
}
