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

    private string SettingsFile => Path.Combine(_folder, "rename.json");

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
        Assert.True(rename.Along.TookCover);
        Assert.Equal(0, rename.CoversCopied);
        Assert.True(File.Exists(Path.Combine(album, "folder.jpg")));
        Assert.False(Directory.Exists(Path.Combine(_music, "Downloads")));   // nothing left in it
        Assert.Equal("Count Basie/The Atomic Mr. Basie", _database.FindTrack(Path.Combine(album, "01 - Atomic.mp3"))!.Folder);

        Assert.Empty(rename.Undo());
        Assert.True(File.Exists(Path.Combine(_music, "Downloads", "x1.mp3")));
        Assert.True(File.Exists(Path.Combine(_music, "Downloads", "folder.jpg")));
        Assert.False(Directory.Exists(Path.Combine(_music, "Count Basie")));   // made by the rename, gone with it
        Assert.True(Directory.Exists(_music));
    }

    private const string Filed = "%albumartist%/%album%/%track% - %title%";

    private string At(params string[] parts) => Path.Combine([_music, .. parts]);

    /// <summary>Every song's path in the library, and as a scan finds it: the same, with nothing to read again.</summary>
    private void AssertAsAScanFindsThem()
    {
        foreach (var root in _database.GetRoots())
        {
            var scan = new LibraryScanner(_database).Scan(root, cancellationToken: Token);
            Assert.Equal((0, 0, 0, 0), (scan.Added, scan.Updated, scan.Removed, scan.Moved));
        }
    }

    [Fact]
    public void Songs_are_filed_into_another_music_folder_with_all_that_goes_along_and_Undo_puts_them_back()
    {
        string old = Mp3("New/a.mp3", new(Title: "Atomic", Artist: "Count Basie", Album: "Basie", Track: 1));
        File.WriteAllText(At("New", "a.lrc"), "words");
        File.WriteAllBytes(At("New", "cover.jpg"), [1]);
        var songs = Scanned();
        _database.SetRating([old], Rating.Loved);
        var playlist = _database.CreatePlaylist("Saturday");
        _database.AddToPlaylist(playlist.Id, [old]);
        string archive = Directory.CreateDirectory(Path.Combine(_folder, "Archive")).FullName;
        var other = _database.AddRoot(archive);
        var roots = _database.GetRoots();

        var steps = FileRename.Plan(Filed, songs, roots, archive);
        Assert.Equal(Path.Combine("New", "a.mp3"), steps[0].Before);
        Assert.Equal(Path.Combine("Count Basie", "Basie", "01 - Atomic.mp3"), steps[0].Shown);
        var rename = FileRename.Run(_database, steps, roots, stop: Token);
        Assert.Empty(rename.NotRenamed);

        string album = Path.Combine(archive, "Count Basie", "Basie"), now = Path.Combine(album, "01 - Atomic.mp3");
        Assert.Equal(["01 - Atomic.lrc", "01 - Atomic.mp3", "cover.jpg"], Directory.GetFiles(album).Select(Path.GetFileName).Order());
        Assert.False(Directory.Exists(At("New")));
        Assert.True(Directory.Exists(_music));   // a music folder stays, empty or not
        var track = _database.FindTrack(now)!;
        Assert.Equal((other.Id, "Count Basie/Basie", Rating.Loved), (track.RootId, track.Folder, track.Rating));
        Assert.Equal(now, Assert.Single(_database.GetPlaylistEntries(playlist.Id)).Path);
        AssertAsAScanFindsThem();

        Assert.Empty(rename.Undo());
        Assert.Equal(["a.lrc", "a.mp3", "cover.jpg"], Directory.GetFiles(At("New")).Select(Path.GetFileName).Order());
        Assert.Empty(Directory.EnumerateFileSystemEntries(archive));
        Assert.Equal((_root.Id, Rating.Loved), (_database.FindTrack(old)!.RootId, _database.FindTrack(old)!.Rating));
        AssertAsAScanFindsThem();
    }

    [Fact]
    public void A_folder_that_differs_only_by_capitals_is_the_one_that_s_there()
    {
        Mp3("count basie/basie/01 - Atomic.mp3", new(Title: "Atomic", Artist: "Count Basie", Album: "Basie", Track: 1));
        Mp3("New/x.mp3", new(Title: "Splanky", Artist: "Count Basie", Album: "Basie", Track: 2));
        Mp3("New/y.mp3", new(Title: "Undecided", Artist: "Ella Fitzgerald", Album: "Ella", Track: 1));
        Mp3("New/z.mp3", new(Title: "Smooth Sailing", Artist: "ella fitzgerald", Album: "ELLA", Track: 2));
        var songs = Scanned().OrderBy(s => s.FileName).ToList();
        var rename = FileRename.Run(_database, FileRename.Plan(Filed, songs, _database.GetRoots()), _database.GetRoots(), stop: Token);
        Assert.Empty(rename.NotRenamed);
        if (!OperatingSystem.IsLinux())
        {
            Assert.DoesNotContain(rename.Done, d => d.To.EndsWith("Atomic.mp3", StringComparison.Ordinal));
            Assert.True(_database.FindTrack(At("count basie", "basie", "02 - Splanky.mp3")) is not null);
            Assert.True(_database.FindTrack(At("Ella Fitzgerald", "Ella", "02 - Smooth Sailing.mp3")) is not null);
        }
        AssertAsAScanFindsThem();
    }

    [Fact]
    public void An_album_split_by_artist_is_warned_about_and_its_cover_goes_to_every_part()
    {
        Mp3("Jump/1.mp3", new(Title: "Caldonia", Artist: "Louis Jordan", Album: "Jumpin'", Track: 1));
        Mp3("Jump/2.mp3", new(Title: "Good Rockin' Tonight", Artist: "Wynonie Harris", Album: "Jumpin'", Track: 2));
        File.WriteAllBytes(At("Jump", "cover.jpg"), [1]);
        Mp3("Singles/a.mp3", new(Title: "Undecided", Artist: "Ella Fitzgerald", Album: "Ella", Track: 3));
        Mp3("Singles/b.mp3", new(Title: "Atomic", Artist: "Count Basie", Album: "Basie", Track: 4));
        File.WriteAllBytes(At("Singles", "cover.jpg"), [2]);
        var steps = FileRename.Plan(Filed, Scanned(), _database.GetRoots());
        Assert.Equal(["Jumpin'"], FileRename.SplitAlbums(steps));
        Assert.Empty(FileRename.SplitAlbums(FileRename.Plan("%album%/%track% - %title%", Scanned(), _database.GetRoots())));

        var rename = FileRename.Run(_database, steps, _database.GetRoots(), stop: Token);
        Assert.True(File.Exists(At("Louis Jordan", "Jumpin'", "cover.jpg")));
        Assert.True(File.Exists(At("Wynonie Harris", "Jumpin'", "cover.jpg")));
        Assert.Equal(1, rename.CoversCopied);   // the singles' cover isn't given to both their albums

        Assert.Empty(rename.Undo());
        Assert.Equal(["Jump", "Singles"], Directory.GetDirectories(_music).Select(Path.GetFileName).Order());
        Assert.Equal(3, Directory.GetFiles(At("Jump")).Length);
        Assert.Equal(3, Directory.GetFiles(At("Singles")).Length);
    }

    [Fact]
    public void An_album_partly_filed_keeps_its_cover_and_the_songs_that_went_have_a_copy()
    {
        Mp3("New/a.mp3", new(Title: "Atomic", Artist: "Count Basie", Album: "Basie", Track: 1));
        Mp3("New/b.mp3", new(Title: "Splanky", Artist: "Count Basie", Album: "Basie", Track: 2));
        File.WriteAllBytes(At("New", "cover.jpg"), [1]);
        var rename = FileRename.Run(_database, FileRename.Plan(Filed, Scanned().Take(1).ToList(), _database.GetRoots()), _database.GetRoots(), stop: Token);
        Assert.Equal(1, rename.CoversCopied);
        Assert.True(File.Exists(At("New", "cover.jpg")));
        Assert.True(File.Exists(At("Count Basie", "Basie", "cover.jpg")));
        Assert.Empty(rename.Undo());
        Assert.False(Directory.Exists(At("Count Basie")));
        Assert.True(File.Exists(At("New", "cover.jpg")));
    }

    [Fact]
    public void A_server_s_songs_don_t_leave_the_downloads_folder()
    {
        string song = Mp3("Server/a.mp3", new(Title: "Atomic", Artist: "Count Basie", Album: "Basie", Track: 1));
        string archive = Directory.CreateDirectory(Path.Combine(_folder, "Archive")).FullName;
        var songs = Scanned();
        _database.AddRoot(archive);
        var downloads = new HashSet<string> { song };
        Assert.Equal("Stays: from your server, so GZJam looks after it", FileRename.Plan(Filed, songs, _database.GetRoots(), archive, downloads)[0].Shown);
        Assert.True(FileRename.Plan("%track% - %title%", songs, _database.GetRoots(), archive, downloads)[0].Moves);
    }

    [Fact]
    public void A_song_belongs_to_the_inner_of_two_music_folders_and_none_outside_them()
    {
        string old = Mp3("New/a.mp3", new(Title: "Atomic"));
        Scanned();
        string outside = Path.Combine(_folder, "Elsewhere", "a.mp3");
        Assert.Equal(0, _database.RenameSongFiles([(old, outside)]));
        Assert.NotNull(_database.FindTrack(old));

        var inner = _database.AddRoot(Directory.CreateDirectory(At("Swing")).FullName);
        Assert.Equal(1, _database.RenameSongFiles([(old, At("Swing", "Basie", "a.mp3"))]));
        var track = _database.FindTrack(At("Swing", "Basie", "a.mp3"))!;
        Assert.Equal((inner.Id, "Basie"), (track.RootId, track.Folder));
    }

    [AvaloniaFact]
    public async Task The_whole_collection_is_filed_at_once_and_the_window_says_what_went_along()
    {
        Mp3("New 1/a.mp3", new(Title: "Atomic", Artist: "Count Basie", Album: "Basie", Track: 1));
        Mp3("New 2/b.mp3", new(Title: "Undecided", Artist: "Ella Fitzgerald", Album: "Ella", Track: 1));
        File.WriteAllBytes(At("New 1", "cover.jpg"), [1]);
        File.WriteAllText(At("New 2", "b.lrc"), "words");
        Scanned();
        SqliteConnection.ClearAllPools();
        var window = new MainWindow(LibraryStatus.Of(_databasePath), () => false) { RenameSettingsFile = SettingsFile };
        window.ShowRename = rename =>
        {
            rename.FindControl<TextBox>("PatternBox")!.Text = Filed;
            rename.ShowPlan();
            rename.Use();
            return Task.FromResult(rename.Result);
        };
        window.Show();
        await window.AlbumsLoaded;
        window.OpenWhole();

        await window.RenameAsync();
        Assert.Equal("Renamed 2 files. 1 cover and 1 lyrics or cue file went along. Removed 2 empty folders.", window.FindControl<TextBlock>("StatusText")!.Text);
        Assert.Equal(["Count Basie", "Ella Fitzgerald"], Directory.GetDirectories(_music).Select(Path.GetFileName).Order());
        Assert.True(window.WholeOpen);

        await window.UndoAsync();
        Assert.Equal("Put back 2 files.", window.FindControl<TextBlock>("StatusText")!.Text);
        Assert.Equal(["New 1", "New 2"], Directory.GetDirectories(_music).Select(Path.GetFileName).Order());
        Assert.True(File.Exists(At("New 2", "b.lrc")));
        window.Close();
    }

    [AvaloniaFact]
    public void The_window_remembers_the_pattern_and_where_the_songs_went()
    {
        Mp3("New/a.mp3", new(Title: "Atomic", Artist: "Count Basie", Album: "Basie", Track: 1));
        Mp3("New/b.mp3", new(Title: "Caldonia", Artist: "Louis Jordan", Album: "Basie", Track: 2));
        string archive = Directory.CreateDirectory(Path.Combine(_folder, "Archive")).FullName;
        string swing = Directory.CreateDirectory(Path.Combine(archive, "Swing")).FullName;
        var songs = Scanned();

        var alone = new RenameWindow(songs, _database.GetRoots(), SettingsFile);
        var into = alone.FindControl<ComboBox>("IntoBox")!;
        Assert.False(into.IsVisible);   // the usual pattern makes no folders
        Assert.Equal([_music], into.Items.Select(i => i!.ToString()));

        _database.AddRoot(archive);
        var window = new RenameWindow(songs, _database.GetRoots(), SettingsFile);
        window.FindControl<TextBox>("PatternBox")!.Text = Filed;
        window.ShowPlan();
        into = window.FindControl<ComboBox>("IntoBox")!;
        Assert.True(into.IsVisible);
        Assert.Null(window.Into);
        Assert.Equal("“Basie” will be split up: it has several artists and no album artist. To keep an album together, fill in its album artist first (Various Artists, say).",
            window.FindControl<TextBlock>("SplitText")!.Text);

        window.Choose(_folder);   // not music
        Assert.StartsWith("That folder isn't in your music folders", window.FindControl<TextBlock>("SummaryText")!.Text);
        Assert.False(window.FindControl<Button>("RenameButton")!.IsEnabled);
        window.Choose(swing);
        Assert.Equal(swing, window.Into);
        Assert.StartsWith(swing, window.Plan[0].To);
        window.FindControl<TextBox>("PatternBox")!.Text = "%title%/%title%";
        window.Use();
        Assert.Null(window.Result);   // that pattern hasn't been seen: shown first
        Assert.EndsWith(Path.Combine("Atomic", "Atomic.mp3"), window.Plan[0].To);
        window.FindControl<TextBox>("PatternBox")!.Text = Filed;
        window.ShowPlan();
        window.Use();
        Assert.NotNull(window.Result);

        var again = new RenameWindow(songs, _database.GetRoots(), SettingsFile);
        Assert.Equal(Filed, again.FindControl<TextBox>("PatternBox")!.Text);
        Assert.Equal(swing, again.Into);

        Directory.Delete(swing);   // gone since: where they are
        Assert.Null(new RenameWindow(songs, _database.GetRoots(), SettingsFile).Into);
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
        var window = new MainWindow(LibraryStatus.Of(_databasePath), () => gzjamOpen) { RenameSettingsFile = SettingsFile };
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
