using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using GZJam.Library;
using GZJam.Testing;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>Missing files (#490): songs GZJam has marks or playlist entries for and no file, found again and pointed there.</summary>
public sealed class MissingTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-missing-").FullName;
    private readonly string _music, _other;
    private readonly LibraryDatabase _database;
    private bool _gzjamOpen;

    public MissingTests()
    {
        _database = new LibraryDatabase(Path.Combine(_folder, "library.db"));
        _music = Directory.CreateDirectory(Path.Combine(_folder, "Music")).FullName;
        _other = Directory.CreateDirectory(Path.Combine(_folder, "Old drive")).FullName;
        _database.AddRoot(_music);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string In(string folder, string relative) => Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar));

    private static string Mp3(string folder, string relative, string title, string artist = "Count Basie")
    {
        string path = In(folder, relative);
        TestMp3.Write(path, new(Title: title, Artist: artist));
        return path;
    }

    private static MissingSong Lost(string path, string? title = null, string? artist = "Count Basie", double seconds = 0, FileVersion? version = null) =>
        new(new LostSong { Path = path, Title = title, Artist = artist, Length = TimeSpan.FromSeconds(seconds), Version = version });

    private static Track At(string path, string title, double seconds = 180, long size = 1000, long modified = 1) => new()
    {
        Path = path,
        Folder = "",
        FileName = path.Split('/')[^1],
        Title = title,
        Artist = "Count Basie",
        Duration = TimeSpan.FromSeconds(seconds),
        FileSize = size,
        ModifiedUtc = new DateTime(modified, DateTimeKind.Utc),
    };

    private static (string? Now, string Why, bool Sure) Find(MissingSong song, params Track[] among)
    {
        MissingFiles.Match([song], among);
        return (song.Now, song.Why, song.Sure);
    }

    [Fact]
    public void The_same_file_is_sure_wherever_it_is_and_the_copy_in_a_folder_like_its_own_is_the_one() =>
        Assert.Equal(("/m/Jump/01.mp3", "The same file", true), Find(Lost("/old/Jump/01.mp3", version: new FileVersion(500, 7)),
            At("/m/Backup/01.mp3", "A", size: 500, modified: 7), At("/m/Jump/01.mp3", "A", size: 500, modified: 7), At("/m/x.mp3", "B")));

    [Fact]
    public void A_file_renamed_or_with_its_tags_changed_is_known_by_the_rest()
    {
        Assert.Equal(("/m/09 Splanky.mp3", "The same file, renamed", true),
            Find(Lost("/m/splanky.mp3", "Splanky", seconds: 180, version: new FileVersion(500, 7)), At("/m/09 Splanky.mp3", "Splanky", size: 500, modified: 8)));
        Assert.Equal(("/m/B/splanky.mp3", "The same name and length", true),
            Find(Lost("/m/A/splanky.mp3", "Splanky", seconds: 180, version: new FileVersion(500, 7)), At("/m/B/splanky.mp3", "Splanky", seconds: 181, size: 620)));
    }

    [Fact]
    public void A_song_in_another_format_is_shown_but_not_sure_and_another_version_isn_t_offered()
    {
        Assert.Equal(("/m/Splanky.flac", "The same song and length", false),
            Find(Lost("/m/old/09.mp3", "Splanky", seconds: 215), At("/m/Splanky.flac", "Splanky", 216), At("/m/Splanky live.mp3", "Splanky (Live)", 301)));
        Assert.Null(Find(Lost("/m/old/09.mp3", "Splanky", seconds: 215), At("/m/Splanky live.mp3", "Splanky (Live)", 301)).Now);
    }

    [Fact]
    public void A_name_many_albums_have_isn_t_taken_for_the_song()
    {
        Assert.Null(Find(Lost("/old/A/Track 1.mp3", artist: null), At("/m/B/Track 1.mp3", "X"), At("/m/C/Track 1.mp3", "Y")).Now);
        Assert.Equal(("/m/B/Track 1.mp3", "The same name", false), Find(Lost("/old/A/Track 1.mp3", artist: null), At("/m/B/Track 1.mp3", "X")));
        Assert.Null(Find(Lost("/old/A/Track 1.mp3", artist: null, seconds: 60), At("/m/A/Track 1.mp3", "X", 180)).Now);   // not that long
    }

    // ───────────── In the window ─────────────

    private async Task<MainWindow> WindowAsync()
    {
        new LibraryScanner(_database).Scan(_database.GetRoots()[0], cancellationToken: Token);
        var window = new MainWindow(LibraryStatus.Of(_database.DatabasePath), () => _gzjamOpen);
        window.Show();
        await window.AlbumsLoaded;
        return window;
    }

    private static string Status(MainWindow window) => window.FindControl<TextBlock>("StatusText")!.Text ?? "";
    private static string Summary(MissingWindow window) => window.FindControl<TextBlock>("SummaryText")!.Text ?? "";

    /// <summary>One song retagged and moved while GZJam didn't look, one on another drive, one gone.</summary>
    private (string Moved, string Drive, string Gone) Lose()
    {
        Mp3(_music, "Basie/splanky.mp3", "Splanky");
        string moved = In(_music, "Old/splanky.mp3"), drive = In(_music, "Jump/caldonia.mp3"), gone = In(_music, "gone.mp3");
        Mp3(_other, "Jump/caldonia.mp3", "Caldonia", "Louis Jordan");
        _database.SetRating([moved, drive, gone], Rating.Loved);
        _database.AddToPlaylist(_database.CreatePlaylist("Friday").Id, [moved, gone]);
        return (moved, drive, gone);
    }

    [AvaloniaFact]
    public async Task What_GZJam_keeps_goes_to_the_files_found_and_Undo_puts_it_back()
    {
        var (moved, drive, gone) = Lose();
        var window = await WindowAsync();
        string now = In(_music, "Basie/splanky.mp3"), there = In(_other, "Jump/caldonia.mp3");
        window.ShowMissing = async missing =>
        {
            Assert.Equal(3, missing.Shown.Count);
            Assert.Equal(moved, missing.Shown[0].Song.Path);
            Assert.False(missing.Shown[0].Use);   // only its name says so
            Assert.Equal("0 ticked · 1 to look over · 2 not found", Summary(missing));
            missing.Shown[0].Use = true;
            await missing.LookInAsync(_other);
            Assert.StartsWith("Found 1 there.", Summary(missing));
            missing.Shown.Single(m => m.Song.Path == drive).Use = true;
            Assert.Equal("♥ · 1 playlist", missing.Shown.Single(m => m.Song.Path == gone).Keeps);
            Assert.Equal("Point 2 songs there", missing.FindControl<Button>("PointButton")!.Content);
            missing.Use();
            return missing.Result;
        };
        await window.FindMissingAsync();
        Assert.Equal("Pointed 2 songs to their files.", Status(window));
        Assert.Equal(Rating.Loved, _database.GetMarks(now).Rating);
        Assert.Equal(Rating.Loved, _database.GetMarks(there).Rating);
        Assert.Equal([now, gone], _database.GetPlaylistEntries(_database.GetPlaylists().Single().Id).Select(t => t.Path));
        Assert.Equal(gone, Assert.Single(_database.GetSongsNotInLibrary(), s => !File.Exists(s.Path)).Path);

        await window.UndoAsync();
        Assert.Equal("Put back 2 songs as they were.", Status(window));
        Assert.Equal(Rating.Unrated, _database.GetMarks(now).Rating);
        Assert.Equal(Rating.Loved, _database.GetMarks(moved).Rating);
        Assert.Equal([moved, gone], _database.GetPlaylistEntries(_database.GetPlaylists().Single().Id).Select(t => t.Path));
        window.Close();
    }

    [AvaloniaFact]
    public async Task It_waits_for_GZJam_and_a_folder_not_connected_is_nothing_missing()
    {
        Mp3(_music, "Basie/splanky.mp3", "Splanky");
        string stick = Path.Combine(_folder, "Stick");
        _database.AddRoot(stick);
        _database.SetRating([In(stick, "a.mp3")], Rating.Loved);
        string files = Mp3(_other, "x.mp3", "Played from Files");
        _database.SetRating([files], Rating.Loved);   // there, just not in the music
        _gzjamOpen = true;
        var window = await WindowAsync();
        window.ShowMissing = _ => throw new InvalidOperationException("shown");
        await window.FindMissingAsync();
        Assert.StartsWith("Close GZJam to find missing files", Status(window));
        _gzjamOpen = false;
        window.Tick();
        await window.FindMissingAsync();
        Assert.Equal("No files are missing. 1 song in a music folder that isn't connected wasn't looked for.", Status(window));
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public async Task The_window_shows_what_was_found_and_why(string theme)
    {
        Application.Current!.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        List<MissingSong> songs =
        [
            new(new LostSong { Path = @"D:\Music\Swing\Count Basie\09 Splanky.mp3", Rating = Rating.Loved, Playlists = 2, Plays = 14 }),
            new(new LostSong { Path = @"D:\Music\Swing\Louis Jordan\Caldonia.mp3", Playlists = 1, Plays = 1 }),
            new(new LostSong { Path = @"D:\Music\Blues\Good Rockin' Tonight.mp3", HasMore = true }),
            new(new LostSong { Path = @"D:\Music\old.mp3", Plays = 3 }),
        ];
        songs[0].Found(@"C:\Music\Swing\Count Basie\09 Splanky.mp3", "The same file", true);
        songs[1].Found(@"C:\Music\Louis Jordan\1945 - Caldonia.flac", "The same song and length", false);
        var window = new MissingWindow(songs, away: 12);
        window.Show();
        await Task.Yield();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(3, window.Shown.Count);   // the one only in History waits to be asked for
        Assert.Equal("1 ticked · 1 to look over · 1 not found · 12 more in a music folder that isn't connected", Summary(window));
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "gzjam-screenshots")).FullName, $"missing-{theme}.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        window.Choose(window.Shown[2], @"C:\Music\x.mp3");
        Assert.Equal("Point 2 songs there", window.FindControl<Button>("PointButton")!.Content);
        window.Close();
    }
}
