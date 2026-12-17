using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using GZJam.Library;
using GZJam.Testing;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>
/// Renaming files from their tags (#332): the pattern, names that work everywhere, every new
/// name worked out first, then the files with GZJam's library following them, and Undo.
/// </summary>
public sealed class RenameTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-rename-").FullName;
    private readonly string _music;
    private readonly string _databasePath;
    private readonly LibraryDatabase _database;
    private readonly LibraryRoot _root;

    public RenameTests()
    {
        _databasePath = Path.Combine(_folder, "library.db");
        _database = new LibraryDatabase(_databasePath);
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

    private string Mp3(string relative, TestMp3.Tags tags)
    {
        string path = Path.Combine(_music, relative.Replace('/', Path.DirectorySeparatorChar));
        TestMp3.Write(path, tags);
        return path;
    }

    private List<SongRow> Scanned()
    {
        new LibraryScanner(_database).Scan(_root, cancellationToken: Token);
        return _database.Search(null, cancellationToken: Token).OrderBy(t => t.Path).Select(t => new SongRow(t)).ToList();
    }

    [Theory]
    [InlineData("AC/DC", "AC-DC")]
    [InlineData("Swing: Vol 1", "Swing - Vol 1")]
    [InlineData("Ain't She \"Sweet\"?", "Ain't She 'Sweet'")]
    [InlineData("Mood <Indigo> | Live*", "Mood Indigo - Live")]
    [InlineData("  Jumpin'   Jive.. ", "Jumpin' Jive")]
    [InlineData("CON", "CON_")]
    [InlineData("nul.txt", "nul.txt_")]
    public void Names_are_made_to_work_on_every_system(string text, string name) =>
        Assert.Equal(name, FileNamePattern.Name(text));

    [Theory]
    [InlineData("", "Type a pattern")]
    [InlineData("song", "needs at least one tag")]
    [InlineData("%title% - %bpm%", "%bpm% isn't a tag")]
    [InlineData("%artist%/song", "needs a tag in it")]
    [InlineData("C:/%title%", "leave out drive letters")]
    [InlineData("/%title%", "leave out drive letters")]
    public void A_pattern_that_can_t_work_says_why(string pattern, string why) =>
        Assert.Contains(why, FileNamePattern.Problem(pattern));

    [Fact]
    public void A_name_takes_the_tags_two_digit_tracks_and_the_artist_for_a_missing_album_artist()
    {
        var song = Assert.Single(SongsOf(Mp3("Jump/03.mp3", new(Title: "Caldonia", Artist: "Louis Jordan", Album: "Jump: Vol 1", Track: 3, Year: 1945))));
        Assert.Equal(Path.Combine(_music, "Jump", "03 - Caldonia.mp3"), FileNamePattern.PathFor("%track% - %title%", song, _music).Path);
        Assert.Equal(Path.Combine(_music, "Louis Jordan", "1945 - Jump - Vol 1", "03 - Caldonia.mp3"),
            FileNamePattern.PathFor("%albumartist%/%year% - %album%/%track% - %title%", song, _music).Path);
        Assert.Equal((null, "no genre"), FileNamePattern.PathFor("%genre% - %title%", song, _music));
    }

    private List<SongRow> SongsOf(params string[] paths)
    {
        var rows = Scanned();
        return rows.Where(r => paths.Contains(r.Path)).ToList();
    }

    [Fact]
    public void The_plan_shows_every_name_numbers_clashes_and_keeps_songs_missing_a_tag()
    {
        Mp3("Basie/a.mp3", new(Title: "Shiny Stockings", Artist: "Count Basie", Track: 1));
        Mp3("Basie/b.mp3", new(Title: "Shiny Stockings", Artist: "Count Basie", Track: 1));   // the same tags: a clash
        Mp3("Basie/01 - Splanky.mp3", new(Title: "Splanky", Artist: "Count Basie", Track: 1));   // already right
        Mp3("Basie/c.mp3", new(Artist: "Count Basie", Track: 4));   // no title
        var steps = FileRename.Plan("%track% - %title%", Scanned(), _database.GetRoots());

        Assert.Equal(
            ["01 - Splanky.mp3", "01 - Shiny Stockings.mp3", "01 - Shiny Stockings (2).mp3", "Stays: no title"],
            steps.Select(s => s.Shown));
        Assert.Equal([false, true, true, false], steps.Select(s => s.Moves));
        Assert.True(steps[0].AlreadyRight);
    }

    [Fact]
    public void Renaming_takes_hearts_playlists_and_GZJam_s_edits_along_and_Undo_puts_them_back()
    {
        string old = Mp3("Jump/track03.mp3", new(Title: "Caldonia", Artist: "Louis Jordan", Track: 3));
        var songs = Scanned();
        _database.SetRating([old], Rating.Loved);
        var playlist = _database.CreatePlaylist("Saturday");
        _database.AddToPlaylist(playlist.Id, [old]);
        _database.EditTags([old], new Dictionary<string, string?> { [SongFields.Genre] = "Jump blues" });

        var steps = FileRename.Plan("%track% - %artist% - %title%", songs, _database.GetRoots());
        var rename = FileRename.Run(_database, steps, _database.GetRoots(), stop: Token);
        string now = Path.Combine(_music, "Jump", "03 - Louis Jordan - Caldonia.mp3");
        Assert.Equal([(old, now)], rename.Done);
        Assert.True(File.Exists(now));
        Assert.False(File.Exists(old));
        var track = _database.FindTrack(now)!;
        Assert.Equal("03 - Louis Jordan - Caldonia.mp3", track.FileName);
        Assert.Equal("Jump", track.Folder);
        Assert.Equal("Jump blues", track.Genre);
        Assert.Equal(Rating.Loved, _database.GetMarks(now).Rating);
        Assert.Equal(now, Assert.Single(_database.GetPlaylistEntries(playlist.Id)).Path);
        Assert.Null(_database.FindTrack(old));

        Assert.Empty(rename.Undo());
        Assert.True(File.Exists(old));
        Assert.False(File.Exists(now));
        Assert.Equal(Rating.Loved, _database.GetMarks(old).Rating);
        Assert.Equal(old, Assert.Single(_database.GetPlaylistEntries(playlist.Id)).Path);
        Assert.Equal("Jump blues", _database.FindTrack(old)!.Genre);
    }

    [Fact]
    public void A_pattern_with_folders_files_the_songs_takes_the_cover_along_and_leaves_no_empty_folder()
    {
        Mp3("Downloads/x1.mp3", new(Title: "Atomic", Artist: "Count Basie", Album: "The Atomic Mr. Basie", Track: 1));
        Mp3("Downloads/x2.mp3", new(Title: "Splanky", Artist: "Count Basie", Album: "The Atomic Mr. Basie", Track: 9));
        File.WriteAllBytes(Path.Combine(_music, "Downloads", "folder.jpg"), [0xFF, 0xD8, 0xFF]);
        Mp3("Kept/k.mp3", new(Title: "Undecided", Artist: "Ella Fitzgerald"));
        var songs = Scanned().Where(s => s.Path.Contains("Downloads")).ToList();
        var steps = FileRename.Plan("%albumartist%/%album%/%track% - %title%", songs, _database.GetRoots());
        Assert.Equal(Path.Combine("Count Basie", "The Atomic Mr. Basie", "01 - Atomic.mp3"), steps[0].Shown);
        Assert.Equal(Path.Combine("Downloads", "x1.mp3"), steps[0].Before);

        var rename = FileRename.Run(_database, steps, _database.GetRoots(), stop: Token);
        string album = Path.Combine(_music, "Count Basie", "The Atomic Mr. Basie");
        Assert.True(File.Exists(Path.Combine(album, "09 - Splanky.mp3")));
        Assert.Equal(1, rename.CoversCopied);
        Assert.True(File.Exists(Path.Combine(album, "folder.jpg")));
        Assert.True(File.Exists(Path.Combine(_music, "Downloads", "folder.jpg")));   // copied, the old folder keeps its own
        Assert.Equal("Count Basie/The Atomic Mr. Basie", _database.FindTrack(Path.Combine(album, "01 - Atomic.mp3"))!.Folder);

        Assert.Empty(rename.Undo());
        Assert.True(File.Exists(Path.Combine(_music, "Downloads", "x1.mp3")));
        Assert.False(Directory.Exists(Path.Combine(_music, "Count Basie")));   // made by the rename, gone with it
        Assert.True(Directory.Exists(_music));
    }

    [Fact]
    public void Two_songs_can_swap_names()
    {
        string a = Mp3("Swap/01 - Duet.mp3", new(Title: "Fantail", Track: 2));
        string b = Mp3("Swap/02 - Fantail.mp3", new(Title: "Duet", Track: 1));
        var steps = FileRename.Plan("%track% - %title%", Scanned(), _database.GetRoots());
        Assert.Equal(["02 - Fantail.mp3", "01 - Duet.mp3"], steps.Select(s => s.Shown));

        var rename = FileRename.Run(_database, steps, _database.GetRoots(), stop: Token);
        Assert.Empty(rename.NotRenamed);
        Assert.Equal("Fantail", _database.FindTrack(b)!.Title);
        Assert.Equal("Duet", _database.FindTrack(a)!.Title);
        Assert.Equal(2, Directory.GetFiles(Path.Combine(_music, "Swap")).Length);
    }

    [AvaloniaFact]
    public async Task The_window_renames_the_selected_songs_waits_for_GZJam_and_Undo_puts_them_back()
    {
        string old = Mp3("Jump/track03.mp3", new(Title: "Caldonia", Artist: "Louis Jordan", Album: "Jump", Track: 3));
        Mp3("Jump/track04.mp3", new(Title: "Choo Choo Ch'Boogie", Artist: "Louis Jordan", Album: "Jump", Track: 4));
        Scanned();
        SqliteConnection.ClearAllPools();
        bool gzjamOpen = true;
        string? shownTitle = null;
        var window = new MainWindow(LibraryStatus.Of(_databasePath), () => gzjamOpen);
        window.ShowRename = rename =>
        {
            shownTitle = rename.Title;
            rename.FindControl<TextBox>("PatternBox")!.Text = "%track% - %title%";
            rename.ShowPlan();
            Assert.Equal("2 will be renamed", rename.FindControl<TextBlock>("SummaryText")!.Text);
            rename.Use();
            return Task.FromResult(rename.Result);
        };
        window.Show();
        await window.AlbumsLoaded;
        window.FindControl<ListBox>("AlbumList")!.SelectedIndex = 0;

        await window.RenameAsync();
        Assert.Equal("Close GZJam to rename files: GZCrate never changes a file GZJam might be playing.", window.FindControl<TextBlock>("StatusText")!.Text);
        gzjamOpen = false;
        window.Fields.Single(f => f.Field == SongFields.Year).Text = "1946";   // looks at GZJam again, and leaves a change
        await window.RenameAsync();
        Assert.Equal("Save or revert the changes first: the names come from the tags in the files.", window.FindControl<TextBlock>("StatusText")!.Text);
        window.Revert();

        await window.RenameAsync();
        Assert.Equal("Rename 2 files from their tags", shownTitle);
        Assert.Equal("Renamed 2 files.", window.FindControl<TextBlock>("StatusText")!.Text);
        Assert.Equal(["03 - Caldonia.mp3", "04 - Choo Choo Ch'Boogie.mp3"], window.Songs.Select(s => s.FileName));

        await window.UndoAsync();
        Assert.Equal("Put back 2 files.", window.FindControl<TextBlock>("StatusText")!.Text);
        Assert.True(File.Exists(old));
        Assert.Equal(["track03.mp3", "track04.mp3"], window.Songs.Select(s => s.FileName));
        window.Close();
    }
}
