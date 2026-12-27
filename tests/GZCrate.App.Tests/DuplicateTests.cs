using System.Buffers.Binary;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using GZJam.Library;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>Duplicates (#490): the same recording saved more than once, known by its sound, and the copies put aside.</summary>
public sealed class DuplicateTests : IDisposable
{
    private const int Seconds = 24;

    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-duplicates-").FullName;
    private readonly string _music;
    private readonly LibraryDatabase _database;
    private readonly FakePlayer _player = new();
    private bool _gzjamOpen;

    public DuplicateTests()
    {
        _database = new LibraryDatabase(Path.Combine(_folder, "library.db"));
        _music = Directory.CreateDirectory(Path.Combine(_folder, "Music")).FullName;
        _database.AddRoot(_music);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // ───────────── The sound ─────────────

    /// <summary>A tune of its own for each <paramref name="song"/>: two notes at a time, with their overtones.</summary>
    private static float[] Tune(int song, int rate, float gain = 0.2f, double late = 0, double singerFrom = double.MaxValue)
    {
        var notes = new Random(song);
        var pitch = Enumerable.Range(0, Seconds * 4 * 2).Select(_ => 220 * Math.Pow(2, notes.Next(0, 30) / 12.0)).ToArray();
        var sound = new float[(int)((Seconds + late) * rate)];
        for (int i = (int)(late * rate); i < sound.Length; i++)
        {
            double t = i / (double)rate - late;
            int beat = Math.Min((int)(t * 4), Seconds * 4 - 1);
            double fade = 1 - (t * 4 - beat) * 0.7, sum = 0;
            for (int voice = 0; voice < 2; voice++)
                for (int h = 1; h <= 4; h++)
                    sum += Math.Sin(2 * Math.PI * pitch[beat * 2 + voice] * h * t) / h * fade;
            if (t > singerFrom)
                sum += 2 * Math.Sin(2 * Math.PI * (500 + 120 * Math.Sin(t * 3)) * t) + Math.Sin(2 * Math.PI * (1100 + 200 * Math.Sin(t * 2)) * t);
            sound[i] = (float)(sum * gain / 2);
        }
        return sound;
    }

    private static readonly SoundPrint s_tune = SoundPrint.Of(Tune(1, 44100), 44100);

    [Fact]
    public void The_same_recording_at_another_rate_and_starting_later_is_the_same() =>
        Assert.True(s_tune.Compare(SoundPrint.Of(Tune(1, 48000, late: 1.3), 48000)) is { IsSame: true } match, $"{s_tune.Compare(SoundPrint.Of(Tune(1, 48000, late: 1.3), 48000))}");

    [Fact]
    public void Another_tune_a_singer_who_comes_in_later_and_a_louder_remaster_are_not()
    {
        Assert.False(s_tune.Compare(SoundPrint.Of(Tune(2, 44100), 44100)).IsSame);
        Assert.False(s_tune.Compare(SoundPrint.Of(Tune(1, 44100, singerFrom: 14), 44100)).IsSame);
        var louder = s_tune.Compare(SoundPrint.Of(Tune(1, 44100, gain: 0.3f), 44100));
        Assert.False(louder.IsSame);
        Assert.InRange(louder.Level, 3, 4);
        Assert.False(s_tune.Compare(SoundPrint.Of(new float[44100 * Seconds], 44100)).IsSame);   // silence is no copy
        Assert.False(SoundPrint.Of([], 44100).Compare(SoundPrint.Of([], 44100)).IsSame);
    }

    // ───────────── What to compare ─────────────

    private static Track Song(string path, string? title, double seconds, long size = 0, string? artist = "Count Basie") => new()
    {
        Path = path,
        Folder = "",
        FileName = path.Split('/')[^1],
        Title = title,
        Artist = artist,
        Duration = TimeSpan.FromSeconds(seconds),
        FileSize = size,
    };

    [Fact]
    public void Only_songs_with_something_in_common_and_as_long_are_compared()
    {
        var groups = Duplicates.Candidates(
        [
            Song("/a/1.mp3", "Splanky", 215), Song("/b/2.flac", "Splanky", 216.5), Song("/c/3.mp3", "Splanky (Live)", 301),
            Song("/a/x.mp3", null, 100, 777, null), Song("/b/y.mp3", null, 100, 777, null), Song("/b/z.mp3", null, 100, 778, null),
            Song("/a/same.mp3", "One", 60), Song("/b/same.wav", "Another", 61),
            Song("/a/none.mp3", "No length", 0), Song("/b/none.mp3", "No length", 0),
        ]);
        Assert.Equal(["/a/1.mp3 /b/2.flac", "/a/same.mp3 /b/same.wav", "/a/x.mp3 /b/y.mp3"], groups.Select(g => string.Join(" ", g.Select(t => t.Path).Order())).Order());
    }

    [Fact]
    public void The_better_sound_is_kept_then_the_one_GZJam_knows_and_never_none()
    {
        Track mp3 = Song("/a/s.mp3", "Splanky", 200, 200 * 40_000), low = Song("/b/s.mp3", "Splanky", 200, 200 * 16_000), flac = Song("/longer/folder/s.flac", "Splanky", 200, 200 * 90_000);
        low.Rating = Rating.Loved;
        Assert.Equal(flac, new SongCopies([mp3, low, flac]).Songs[0].Track);
        Assert.Equal(mp3, new SongCopies([low, mp3]).Songs[0].Track);
        var loved = Song("/z/longer/s.mp3", "Splanky", 200, 200 * 40_000);
        loved.Rating = Rating.Loved;
        var two = new SongCopies([mp3, loved]);
        Assert.Equal(loved, two.Songs[0].Track);
        Assert.Equal([true, false], two.Songs.Select(s => s.Keep));
        two.Songs[0].Keep = false;
        Assert.True(two.Songs[0].Keep);   // the last one stays
        two.Songs[1].Keep = true;
        two.Songs[0].Keep = false;
        Assert.Equal([false, true], two.Songs.Select(s => s.Keep));
    }

    [Fact]
    public void A_song_stays_on_every_album_it_s_on_unless_the_DJ_says_one_is_enough()
    {
        Track On(string path, string? album, int kbps)
        {
            var song = Song(path, "Red Cross", 200, 200 * kbps * 125);
            song.Album = album;
            return song;
        }
        var copies = new SongCopies([On("/a.mp3", "Flying Home", 320), On("/b.mp3", "flying home", 192), On("/c.mp3", "Priceless Jazz", 128), On("/d.mp3", null, 128), On("/e.mp3", "Priceless Jazz", 96)]);
        string Kept() => string.Join(" ", copies.Songs.Where(s => s.Keep).Select(s => s.Path));
        Assert.Equal("/a.mp3 /c.mp3", Kept());
        copies.Suggest(wholeAlbums: false);
        Assert.Equal("/a.mp3", Kept());
        copies.Songs[1].Keep = true;
        copies.Songs[0].Keep = false;
        copies.Suggest(wholeAlbums: false);
        Assert.Equal("/a.mp3", Kept());
    }

    // ───────────── The files ─────────────

    private string Wav(string relative, float[] sound, int rate = 22050)
    {
        string path = Path.Combine(_music, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var file = new byte[44 + sound.Length * 2];
        "RIFF"u8.CopyTo(file);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(4), file.Length - 8);
        "WAVEfmt "u8.CopyTo(file.AsSpan(8));
        foreach (var (at, value) in (ReadOnlySpan<(int, int)>)[(16, 16), (24, rate), (28, rate * 2), (40, sound.Length * 2)])
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(at), value);
        foreach (var (at, value) in (ReadOnlySpan<(int, short)>)[(20, 1), (22, 1), (32, 2), (34, 16)])
            BinaryPrimitives.WriteInt16LittleEndian(file.AsSpan(at), value);
        "data"u8.CopyTo(file.AsSpan(36));
        for (int i = 0; i < sound.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(file.AsSpan(44 + i * 2), (short)(sound[i] * 32767));
        File.WriteAllBytes(path, file);
        return path;
    }

    private async Task<MainWindow> WindowAsync()
    {
        new LibraryScanner(_database).Scan(_database.GetRoots()[0], cancellationToken: Token);
        var window = new MainWindow(LibraryStatus.Of(_database.DatabasePath), () => _gzjamOpen, soundPlayer: _player);
        window.Show();
        await window.AlbumsLoaded;
        return window;
    }

    private static string Status(MainWindow window) => window.FindControl<TextBlock>("StatusText")!.Text ?? "";
    private static string Summary(DuplicatesWindow window) => window.FindControl<TextBlock>("SummaryText")!.Text ?? "";

    [AvaloniaFact]
    public async Task Copies_go_aside_their_hearts_and_playlists_stay_with_the_one_kept_and_Undo_puts_all_back()
    {
        var tune = Tune(1, 22050);
        string best = Wav("Basie/Splanky.wav", Tune(1, 32000), 32000), copy = Wav("From the stick/Splanky.wav", tune), again = Wav("Old/Splanky.wav", tune);
        string other = Wav("Other band/Splanky.wav", Tune(2, 22050));
        _database.SetRating([copy], Rating.Loved);
        var list = _database.CreatePlaylist("Friday");
        _database.AddToPlaylist(list.Id, [copy, other]);
        string aside = Path.Combine(_folder, "Duplicates from GZCrate");

        var window = await WindowAsync();
        window.ShowDuplicates = found =>
        {
            Assert.StartsWith("1 song has copies · 2 to put aside", Summary(found));
            Assert.Equal(aside, found.Folder);
            var copies = ((System.Collections.IEnumerable)found.FindControl<DataGrid>("Preview")!.ItemsSource!).Cast<SongCopy>().ToList();
            Assert.Equal(copy, copies.Single(c => c.Keep).Path);   // as good as the others, and GZJam knows it
            copies.Single(c => c.Path == best).Keep = true;        // the DJ prefers this one
            copies.Single(c => c.Path == copy).Keep = false;
            found.Choose(Path.Combine(_music, "Basie"));
            Assert.Equal(aside, found.Folder);
            Assert.Contains("is in your music", Summary(found));
            found.Use();
            return Task.FromResult(found.Result);
        };
        await window.FindDuplicatesAsync();
        Assert.Equal($"Put 2 copies aside in {aside}.", Status(window));
        Assert.True(File.Exists(best));
        Assert.True(File.Exists(other));
        Assert.True(File.Exists(Path.Combine(aside, "Music", "From the stick", "Splanky.wav")));
        Assert.True(File.Exists(Path.Combine(aside, "Music", "Old", "Splanky.wav")));
        Assert.False(File.Exists(copy));
        Assert.Equal(2, _database.GetTrackCount());
        Assert.Equal(Rating.Loved, _database.GetMarks(best).Rating);
        Assert.Equal([best, other], _database.GetPlaylistEntries(list.Id).Select(t => t.Path));

        await window.UndoAsync();
        Assert.Equal("Put back 2 copies.", Status(window));
        Assert.True(File.Exists(copy) && File.Exists(again));
        Assert.False(Directory.Exists(aside));
        Assert.Equal(4, _database.GetTrackCount());
        Assert.Equal((Rating.Unrated, Rating.Loved), (_database.GetMarks(best).Rating, _database.GetMarks(copy).Rating));
        Assert.Equal([copy, other], _database.GetPlaylistEntries(list.Id).Select(t => t.Path));

        window.ShowDuplicates = _ => Task.FromResult<AsideChoice?>(null);
        _gzjamOpen = true;
        await window.FindDuplicatesAsync();
        Assert.StartsWith("Close GZJam to find duplicates", Status(window));
        window.Close();
    }

    [Fact]
    public void A_copy_stays_when_the_one_to_keep_has_gone()
    {
        var tune = Tune(1, 22050);
        string kept = Wav("a.wav", tune), copy = Wav("b.wav", tune);
        new LibraryScanner(_database).Scan(_database.GetRoots()[0], cancellationToken: Token);
        File.Delete(kept);
        var job = DuplicateJob.Run(_database, [(copy, kept)], Path.Combine(_folder, "Aside"), stop: Token);
        Assert.Empty(job.Done);
        Assert.Equal("the copy to keep isn't there", Assert.Single(job.NotMoved).Why);
        Assert.True(File.Exists(copy));
        Assert.False(Directory.Exists(Path.Combine(_folder, "Aside")));
    }

    [AvaloniaTheory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void The_window_shows_each_song_s_copies_and_plays_them_at_the_same_moment(string theme)
    {
        Application.Current!.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        string file = Wav("x.wav", new float[100]);
        Track At(string path, string title, string artist, double seconds, int kbps) => Song(path, title, seconds, (long)(seconds * kbps * 125), artist);
        var a = At(@"C:\Music\Swing\Count Basie\09 Splanky.flac", "Splanky", "Count Basie", 216, 850);
        var b = At(@"C:\Music\From Sam's stick\splanky.mp3", "Splanky", "Count Basie", 216, 192);
        (b.Rating, b.PlayCount) = (Rating.Loved, 14);
        var c = At(@"C:\Music\Jump\Caldonia.mp3", "Caldonia", "Louis Jordan", 161, 320);
        var d = At(@"C:\Music\Jump\Copy\Caldonia.mp3", "Caldonia", "Louis Jordan", 161, 320);
        (a.Album, b.Album, c.Album, d.Album) = ("The Atomic Mr. Basie", null, "Jump", "Swing Hits");
        SongCopies[] songs = [new([a, b]), new([c, d]), new([Song(file, "Same", 1), Song(file, "Same", 1)])];
        var window = new DuplicatesWindow(songs, [new LibraryRoot(1, @"C:\Music")], _player, () => _gzjamOpen);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.StartsWith("3 songs have copies · 2 to put aside", Summary(window));   // Caldonia is on two albums
        using (var frame = window.CaptureRenderedFrame())
            frame?.Save(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "gzjam-screenshots")).FullName, $"duplicates-{theme}.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());

        window.FindControl<CheckBox>("AlbumsCheck")!.IsChecked = false;
        Assert.StartsWith("3 songs have copies · 3 to put aside", Summary(window));
        var grid = window.FindControl<DataGrid>("Preview")!;
        grid.SelectedItem = songs[2].Songs[0];
        window.PlayOrStop();
        Assert.True(_player.Playing);
        _player.Position = TimeSpan.FromSeconds(30);
        grid.SelectedItem = songs[2].Songs[1];
        Assert.Equal(TimeSpan.FromSeconds(30), _player.Position);   // the same moment of the other copy
        _gzjamOpen = true;
        window.Tick();
        Assert.False(_player.Playing);
        window.PlayOrStop();
        Assert.StartsWith("Close GZJam to listen", Summary(window));
        window.Close();
    }
}
