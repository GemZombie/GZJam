using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using GZJam.Library;
using GZJam.Testing;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>
/// Clean up old recordings (#275): clicks and hiss go and the music stays; the copy is saved beside
/// the song, which never changes; and nothing sounds or is saved while GZJam is open.
/// </summary>
public sealed class CleanTests : IDisposable
{
    private const int Rate = 44100;

    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-clean-").FullName;
    private readonly string _music;
    private readonly LibraryDatabase _database;
    private readonly LibraryRoot _root;

    public CleanTests()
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

    // ───────────── Songs to clean ─────────────

    /// <summary>Notes with overtones up to 5 kHz, struck twice a second and dying away.</summary>
    private static float[] Notes(double seconds, int rate = Rate)
    {
        var sound = new float[(int)(seconds * rate)];
        double[] pitches = [220, 277, 330, 247, 294, 370];
        for (int i = 0; i < sound.Length; i++)
        {
            double t = (double)i / rate, struck = t % 0.5, pitch = pitches[(int)(t * 2) % pitches.Length], value = 0;
            for (int n = 1; n * pitch < Math.Min(5000, rate / 2.5); n++)
                value += Math.Sin(2 * Math.PI * n * pitch * t) / (n * n);
            sound[i] = (float)(0.3 * value * Math.Exp(-struck * 8) * Math.Min(1, struck * 100) * Math.Min(1, (0.5 - struck) * 20));
        }
        return sound;
    }

    private static float[] Hiss(int samples, double level, int seed = 1)
    {
        var random = new Random(seed);
        var hiss = new float[samples];
        for (int i = 0; i < samples; i++)
            hiss[i] = (float)(level * Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble()));
        return hiss;
    }

    /// <summary>Clicks of a fraction of a millisecond, <paramref name="every"/> samples or so apart.</summary>
    private static float[] Clicks(int samples, int every = 9000)
    {
        var random = new Random(2);
        var clicks = new float[samples];
        for (int at = every / 2; at + 40 < samples; at += every / 2 + random.Next(every))
        {
            double size = 0.2 + random.NextDouble() * 0.4;
            for (int i = 0; i < 30; i++)
                clicks[at + i] = (float)(size * Math.Exp(-i / 5.0) * Math.Cos(i * 1.1));
        }
        return clicks;
    }

    private static float[] Sum(params float[][] sounds) =>
        Enumerable.Range(0, sounds[0].Length).Select(i => sounds.Sum(s => s[i])).ToArray();

    /// <summary>How big a difference is against a sound, in dB.</summary>
    private static double Off(float[] sound, float[] from) =>
        10 * Math.Log10(sound.Zip(from, (a, b) => (double)(a - b) * (a - b)).Sum() / from.Sum(b => (double)b * b) + 1e-20);

    private static double Level(ReadOnlySpan<float> sound)
    {
        double sum = 0;
        foreach (float s in sound)
            sum += s * s;
        return 10 * Math.Log10(sum / sound.Length + 1e-20);
    }

    private string Wav(string name, params float[][] channels) => Wav(name, Rate, channels);

    private string Wav(string name, int rate, params float[][] channels)
    {
        string path = Path.GetFullPath(Path.Combine(_music, name));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = new BinaryWriter(File.Create(path));
        int bytes = channels[0].Length * channels.Length * 2;
        file.Write("RIFF"u8); file.Write(36 + bytes); file.Write("WAVEfmt "u8); file.Write(16);
        file.Write((short)1); file.Write((short)channels.Length); file.Write(rate); file.Write(rate * channels.Length * 2);
        file.Write((short)(channels.Length * 2)); file.Write((short)16); file.Write("data"u8); file.Write(bytes);
        for (int i = 0; i < channels[0].Length; i++)
            foreach (var channel in channels)
                file.Write((short)(Math.Clamp(channel[i], -1, 1) * 32767));
        return path;
    }

    /// <summary>A song as from a worn record, the same on both sides.</summary>
    private string Worn(string name, double seconds = 6)
    {
        var worn = Sum(Notes(seconds), Hiss((int)(seconds * Rate), 0.004), Clicks((int)(seconds * Rate)));
        return Wav(name, worn, worn);
    }

    private List<SongRow> Scanned()
    {
        new LibraryScanner(_database).Scan(_root, cancellationToken: Token);
        return _database.Search(null, cancellationToken: Token).OrderBy(t => t.Path).Select(t => new SongRow(t)).ToList();
    }

    // ───────────── Clicks ─────────────

    [Fact]
    public void Clicks_go_and_the_music_stays()
    {
        float[] music = Sum(Notes(6), Hiss(6 * Rate, 0.0005)), clicks = Clicks(6 * Rate), worn = Sum(music, clicks);
        var (cleaned, perSecond) = ClickRemover.Clean(worn, Rate, Token);
        Assert.InRange(perSecond, 2, 8);
        double before = Off(worn, music), after = Off(cleaned, music);
        Assert.True(after < before - 15, $"{before:0.0} dB off before, {after:0.0} after");
    }

    [Fact]
    public void A_song_without_clicks_comes_out_as_it_was()
    {
        float[] music = Sum(Notes(5), Hiss(5 * Rate, 0.0005));
        var (cleaned, perSecond) = ClickRemover.Clean(music, Rate, Token);
        Assert.Equal(0, perSecond);
        Assert.True(Off(cleaned, music) < -55, $"{Off(cleaned, music):0.0} dB off");
    }

    [Fact]
    public void A_trumpets_pulses_arent_clicks()
    {
        // A pulse each turn of the pitch, as sharp as a click: what brass sounds like close by.
        var brass = Hiss(4 * Rate, 0.0008);
        for (int at = 200; at + 60 < brass.Length; at += 150)
            for (int i = 0; i < 50; i++)
                brass[at + i] += (float)(0.5 * Math.Exp(-i / 6.0) * Math.Cos(i * 0.9));
        var (cleaned, _) = ClickRemover.Clean(brass, Rate, Token);
        Assert.True(Off(cleaned, brass) < -30, $"{Off(cleaned, brass):0.0} dB off");
    }

    // ───────────── Hiss ─────────────

    [Fact]
    public void Hiss_is_turned_down_evenly_and_more_at_a_higher_strength()
    {
        // The last two seconds have no music, only the hiss.
        var music = Notes(10);
        Array.Clear(music, 8 * Rate, 2 * Rate);
        var song = new Recording([Sum(music, Hiss(music.Length, 0.004))], Rate);
        var cleaner = SongCleaner.Listen(song, Token);
        double Left(double strength) => Level(cleaner.Clean(strength, Token).Channels[0].AsSpan((int)(8.5 * Rate), Rate)) - Level(song.Channels[0].AsSpan((int)(8.5 * Rate), Rate));

        Assert.InRange(Left(0), -0.5, 0.5);      // clicks only
        Assert.InRange(Left(0.5), -13, -9);      // the usual: 12 dB at most
        Assert.InRange(Left(1), -21, -15);
        Assert.True(Left(0.25) > Left(0.5));

        // Closer to the music alone than it was, in the music itself too.
        var usual = cleaner.Clean(SongCleaner.Usual, Token).Channels[0];
        Assert.True(Off(usual, music) < Off(song.Channels[0], music) - 3, $"{Off(song.Channels[0], music):0.0} dB off before, {Off(usual, music):0.0} after");
    }

    [Fact]
    public void Its_wear_is_measured_and_said()
    {
        float[] music = Notes(6), clean = Sum(music, Hiss(music.Length, 0.00001));
        var fine = SongCleaner.Listen(new Recording([clean], Rate), Token).Wear;
        var worn = SongCleaner.Listen(new Recording([Sum(music, Hiss(music.Length, 0.01), Clicks(music.Length))], Rate), Token).Wear;
        Assert.True(worn.HissDb > fine.HissDb + 20);
        Assert.Equal("Hardly any clicks, hardly any hiss. It may not need cleaning: compare, and trust your ears.", CleanWindow.Describe(fine));
        Assert.Matches("^About \\d clicks a second, a lot of hiss\\.$", CleanWindow.Describe(worn));
    }

    [Theory]
    [InlineData(8000)]
    [InlineData(22050)]
    [InlineData(48000)]
    [InlineData(96000)]
    public void Every_sample_rate_is_cleaned(int rate)
    {
        var music = Notes(5, rate);
        var song = new Recording([Sum(music, Hiss(music.Length, 0.004))], rate);
        var clean = SongCleaner.Listen(song, Token).Clean(SongCleaner.Usual, Token);
        Assert.Equal((rate, music.Length), (clean.Rate, clean.Samples));
        Assert.True(Off(clean.Channels[0], music) < Off(song.Channels[0], music) - 2);
    }

    [Fact]
    public void Silence_and_very_short_songs_come_out_as_they_were()
    {
        foreach (var sound in new[] { new float[5 * Rate], new float[100], new float[1], Notes(1) })
        {
            var clean = SongCleaner.Listen(new Recording([sound], Rate), Token).Clean(1, Token).Channels[0];
            Assert.Equal(sound.Length, clean.Length);
            Assert.All(clean, s => Assert.True(float.IsFinite(s)));
            Assert.True(sound.All(s => s == 0) ? clean.All(s => s == 0) : Off(clean, sound) < -40);
        }
    }

    [Fact]
    public void A_mono_record_in_a_stereo_file_becomes_mono_and_real_stereo_stays()
    {
        var music = Notes(4);
        var mono = SongCleaner.Listen(new Recording([Sum(music, Hiss(music.Length, 0.004, 1)), Sum(music, Hiss(music.Length, 0.004, 2))], Rate), Token);
        Assert.Single(mono.Clean(0.5, Token).Channels);

        var other = Notes(4).Reverse().ToArray();
        var stereo = SongCleaner.Listen(new Recording([Sum(music, Hiss(music.Length, 0.004, 1)), Sum(other, Hiss(music.Length, 0.004, 2))], Rate), Token);
        var clean = stereo.Clean(0.5, Token);
        Assert.Equal(2, clean.Channels.Length);
        Assert.True(Off(clean.Channels[0], music) < -20 && Off(clean.Channels[1], other) < -20);
    }

    // ───────────── Reading ─────────────

    [Theory]
    [InlineData("tone.mp3")]
    [InlineData("tone.flac")]
    [InlineData("tone.opus")]
    [InlineData("tone-alac.m4a")]
    public void Songs_are_read_in_GZJams_formats(string file)
    {
        var sound = SongReader.Read(Path.Combine(AppContext.BaseDirectory, "Formats", file), Token);
        Assert.InRange(sound.Channels.Length, 1, 2);
        Assert.True(sound.Length > TimeSpan.FromSeconds(0.5) && Level(sound.Channels[0]) > -60);
    }

    [Fact]
    public void A_file_that_cant_be_read_says_why()
    {
        string broken = Path.Combine(_music, "broken.mp3");
        File.WriteAllText(broken, "no music here");
        Assert.NotEmpty(Assert.Throws<SongReadException>(() => SongReader.Read(broken, Token)).Message);
        Assert.Throws<SongReadException>(() => SongReader.Read(Path.Combine(_music, "gone.wav"), Token));
        string longOne = Wav("side.wav", 8000, new float[8000 * 601]);
        Assert.Equal("it's longer than 10 minutes", Assert.Throws<SongReadException>(() => SongReader.Read(longOne, Token)).Message);
    }

    // ───────────── The copies ─────────────

    private static byte[] Picture => Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    [Fact]
    public void A_copy_is_saved_beside_the_song_with_its_tags_and_undone()
    {
        string song = Worn("Jump/01 Caldonia.wav");
        using (var file = TagLib.File.Create(song))
        {
            TagWriter.Apply(file, new Dictionary<string, string?>
            {
                [SongFields.Title] = "Caldonia", [SongFields.Artist] = "Louis Jordan", [SongFields.Year] = "1945",
                [SongFields.Track] = "1", [SongFields.ForTag("Composer")] = "Fleecie Moore",
            });
            SongCovers.Put(file, Picture);
            file.Save();
        }
        byte[] before = File.ReadAllBytes(song);
        Scanned();

        var job = CopyJob.Run(_database, [new CleanOrder(song, 0.5)], stop: Token);
        string copy = Path.Combine(_music, "Jump", "01 Caldonia (cleaned).flac");
        Assert.Empty(job.Failed);
        Assert.Equal([copy], job.Made);
        Assert.Equal(before, File.ReadAllBytes(song));
        var track = _database.FindTrack(copy)!;
        Assert.Equal(("Caldonia (cleaned)", "Louis Jordan", 1945, 1), (track.Title, track.Artist, track.Year, track.TrackNumber));
        Assert.Equal("Fleecie Moore", track.Tag("composer"));
        Assert.Equal(SongVersions.Key("Caldonia", "Louis Jordan"), SongVersions.Key(track.Title, track.Artist));   // GZJam's versions (#9)
        using (var file = TagLib.File.Create(copy))
        {
            Assert.Equal(Picture, SongCovers.Pictures(file)[0].Data.Data);
            Assert.Equal((Rate, 1, 16), (file.Properties.AudioSampleRate, file.Properties.AudioChannels, file.Properties.BitsPerSample));
        }
        // What's in the file is what the cleaner made, to within 16 bits.
        var made = SongCleaner.Listen(SongReader.Read(song, Token), Token).Clean(0.5, Token).Channels[0];
        Assert.True(Off(SongReader.Read(copy, Token).Channels[0], made) < -55);

        // Again: a copy of its own, never over the first.
        Assert.Equal([Path.Combine(_music, "Jump", "01 Caldonia (cleaned 2).flac")], CopyJob.Run(_database, [new CleanOrder(song, 1)], stop: Token).Made);

        Assert.Empty(job.Undo());
        Assert.False(File.Exists(copy));
        Assert.Null(_database.FindTrack(copy));
        Assert.Equal(before, File.ReadAllBytes(song));
    }

    [Fact]
    public void Undo_leaves_a_copy_changed_since()
    {
        string song = Worn("Caldonia.wav", 4);
        Scanned();
        var job = CopyJob.Run(_database, [new CleanOrder(song, 0.5)], stop: Token);
        File.AppendAllText(job.Made[0], "x");
        Assert.Equal([(job.Made[0], "it changed since")], job.Undo());
        Assert.True(File.Exists(job.Made[0]));
        Assert.NotNull(_database.FindTrack(job.Made[0]));
    }

    [Fact]
    public void A_song_that_cant_be_cleaned_is_said_and_the_rest_go_on_until_stopped()
    {
        string broken = Path.Combine(_music, "broken.mp3"), song = Worn("Caldonia.wav", 4);
        File.WriteAllText(broken, "no music here");
        var job = CopyJob.Run(_database, [new CleanOrder(broken, 0.5), new CleanOrder(song, 0.5)], stop: Token);
        Assert.Equal(broken, Assert.Single(job.Failed).Path);
        Assert.Single(job.Made);

        using var stop = new CancellationTokenSource();
        stop.Cancel();
        var stopped = CopyJob.Run(_database, [new CleanOrder(song, 0.5)], stop: stop.Token);
        Assert.True(stopped.Stopped);
        Assert.Empty(stopped.Made);
        Assert.Empty(Directory.EnumerateFiles(_music, "*.partial"));
    }

    [Fact]
    public void A_copy_made_as_GZJam_opens_is_left_for_GZJam_to_find()
    {
        string song = Worn("Caldonia.wav", 4);
        Scanned();
        var job = CopyJob.Run(_database, [new CleanOrder(song, 0.5)], stop: Token, mayAdd: () => false);
        Assert.True(File.Exists(Assert.Single(job.Made)));
        Assert.Null(_database.FindTrack(job.Made[0]));
    }

    // ───────────── Listening ─────────────

    [Fact]
    public void Comparing_fades_from_one_to_the_other_at_the_same_moment()
    {
        var one = new Recording([Enumerable.Repeat(0.5f, Rate).ToArray()], Rate);
        var other = new Recording([Enumerable.Repeat(-0.5f, Rate).ToArray(), Enumerable.Repeat(-0.25f, Rate).ToArray()], Rate);
        var mix = new CompareMix(Rate) { Wanted = one };
        var heard = new float[Rate / 5 * 2];
        Assert.Equal(Rate / 5, mix.Fill(heard));
        Assert.InRange(heard[0], 0, 0.01f);       // from silence
        Assert.Equal((0.5f, 0.5f), (heard[^2], heard[^1]));

        mix.Wanted = other;
        Assert.Equal(Rate / 5, mix.Fill(heard));
        Assert.Equal((-0.5f, -0.25f), (heard[^2], heard[^1]));
        for (int i = 2; i < heard.Length; i += 2)
            Assert.True(Math.Abs(heard[i] - heard[i - 2]) < 0.01, "a jump: heard as a click");
        Assert.Equal(Rate * 2 / 5, mix.At);

        Assert.Equal(Rate * 3 / 5, mix.Fill(new float[Rate * 2]));   // to the end, and no further
        Assert.Equal(0, mix.Fill(heard));
    }

    [Fact]
    public void The_headphones_are_those_chosen_in_GZJam()
    {
        string settings = Path.Combine(_folder, "settings.json");
        Assert.Null(PlayOutput.Chosen(settings, "CueDevice"));
        File.WriteAllText(settings, "{ \"CueDevice\": null }");
        Assert.Null(PlayOutput.Chosen(settings, "CueDevice"));
        File.WriteAllText(settings, "{ \"MainDevice\": { \"Name\": \"Speakers\", \"Driver\": \"a\" }, \"CueDevice\": { \"Name\": \"Headphones\", \"Driver\": \"b\" } }");
        Assert.Equal(new GZJam.Audio.AudioDevicePreference("Headphones", "b"), PlayOutput.Chosen(settings, "CueDevice"));

        using var player = new ComparePlayer(() => PlayOutput.Find(settings, phones: true));
        player.Load(new Recording([new float[Rate]], Rate));
        Assert.Equal("The headphones chosen in GZJam (Headphones) aren't plugged in.", player.Play());   // never the speakers instead
        Assert.False(player.Playing);
    }

    /// <summary>A player that makes no sound, and says what it was asked.</summary>
    internal sealed class QuietPlayer : IComparePlayer
    {
        public Recording? Sound { get; private set; }
        public bool Playing { get; private set; }
        public bool Released { get; private set; }
        public bool Gone { get; private set; }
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
        public void Dispose() => Gone = true;
    }

    [AvaloniaFact]
    public async Task The_window_compares_before_and_after_at_the_strength_chosen()
    {
        Worn("A Caldonia.wav");
        Worn("B Choo Choo.wav");
        File.WriteAllText(Path.Combine(_music, "C broken.mp3"), "no music here");
        var player = new QuietPlayer();
        bool gzjam = false;
        var window = new CleanWindow(Scanned(), player, () => gzjam);
        window.Show();
        await window.Loaded;
        Assert.Matches("clicks a second", window.WearText.Text);
        Assert.Single(player.Sound!.Channels);   // the cleaned one, mono
        var usual = player.Sound;

        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Assert.True(player.Playing);
        window.KeyPressQwerty(PhysicalKey.C, RawInputModifiers.None);
        Assert.Equal(2, player.Sound.Channels.Length);   // the original
        Assert.True(player.Playing);
        window.KeyPressQwerty(PhysicalKey.C, RawInputModifiers.None);
        Assert.Same(usual, player.Sound);

        window.StrengthSlider.Value = 100;
        await window.Cleaned;
        Assert.NotSame(usual, player.Sound);
        Assert.True(Level(player.Sound.Channels[0]) < Level(usual.Channels[0]));
        Assert.Contains("20 dB", window.StrengthText.Text);

        window.SongList.SelectedIndex = 1;
        await window.Loaded;
        Assert.False(player.Playing);
        Assert.Equal(50, window.StrengthSlider.Value);
        window.SongList.SelectedIndex = 2;
        await window.Loaded;
        Assert.Contains("can't be cleaned", window.ProblemText.Text);
        Assert.False(window.Songs[2].Wanted);
        Assert.Equal("2 cleaned copies will be saved", window.SummaryText.Text);

        // GZJam opens: silent at once, and nothing to save.
        window.SongList.SelectedIndex = 0;
        await window.Loaded;
        window.PlayOrStop();
        Assert.True(player.Playing);
        gzjam = true;
        window.Tick();
        Assert.True(player is { Playing: false, Released: true });
        window.PlayOrStop();
        Assert.False(player.Playing);
        Assert.False(window.SaveButton.IsEnabled);
        window.Save();
        Assert.Null(window.Result);

        gzjam = false;
        window.Tick();
        window.Save();
        Assert.Equal([1.0, 0.5], window.Result!.Select(o => o.Strength));
        Assert.True(player.Gone);
    }

    [AvaloniaFact]
    public async Task The_main_window_saves_the_copies_shows_them_and_undoes_them()
    {
        string song = Worn("Jump/01 Caldonia.wav");
        Scanned();
        bool gzjam = false;
        var window = new MainWindow(LibraryStatus.Of(_database.DatabasePath), () => gzjam) { NewPlayer = () => new QuietPlayer() };
        window.Show();
        await window.AlbumsLoaded;
        window.Open(window.AllAlbums[0]);
        window.ShowClean = clean =>
        {
            clean.Save();
            return Task.FromResult(clean.Result);
        };
        await window.CleanUpAsync();
        Assert.Equal("Saved “01 Caldonia (cleaned).flac” beside the song.", window.StatusText.Text);
        Assert.Equal(["01 Caldonia (cleaned).flac", "01 Caldonia.wav"], window.Songs.Select(s => s.FileName).Order(StringComparer.Ordinal));

        await window.UndoAsync();
        Assert.Equal("Took away 1 cleaned copy.", window.StatusText.Text);
        Assert.Equal([song], window.Songs.Select(s => s.Path));

        gzjam = true;
        window.Tick();
        window.ShowClean = _ => throw new InvalidOperationException("shown while GZJam is open");
        await window.CleanUpAsync();
        Assert.StartsWith("Close GZJam to clean up recordings", window.StatusText.Text);
        window.Close();
    }
}
