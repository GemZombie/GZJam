using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using GZJam.Library;
using GZJam.Testing;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>
/// Tags from file names (#76): file and folder names read by a pattern into tags, every change
/// shown first, then taken as changes not saved yet.
/// </summary>
public sealed class TagsFromNamesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-names-").FullName;
    private readonly string _music;
    private readonly string _databasePath;
    private readonly LibraryDatabase _database;
    private readonly LibraryRoot _root;

    public TagsFromNamesTests()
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

    private void Mp3(string relative, TestMp3.Tags? tags = null) =>
        TestMp3.Write(Path.Combine(_music, relative.Replace('/', Path.DirectorySeparatorChar)), tags);

    private List<SongRow> Scanned()
    {
        new LibraryScanner(_database).Scan(_root, cancellationToken: Token);
        return _database.Search(null, cancellationToken: Token).OrderBy(t => t.Path).Select(t => new SongRow(t)).ToList();
    }

    private static string Said(string pattern, string path) =>
        TagsFromNames.Read(pattern, path) is { } said
            ? string.Join(" | ", SongRow.Fields.Where(said.ContainsKey).Select(f => $"{f}={said[f]}"))
            : "doesn't fit";

    [Theory]
    [InlineData("%track% - %artist% - %title%", "C:/Music/04 - Count Basie - Jumpin' at the Woodside.mp3",
        "title=Jumpin' at the Woodside | artist=Count Basie | track=4")]
    [InlineData("%track% - %title%", "/music/Jump/01_-_Caldonia.flac", "title=Caldonia | track=1")]
    [InlineData("%track% - %title%", "/music/01 – Caldonia (Live).mp3", "title=Caldonia (Live) | track=1")]
    [InlineData("%track% %title%", "/music/7 Come 11.mp3", "doesn't fit")]
    [InlineData("%track% %title%", "/music/07 Seven Come Eleven.mp3", "title=Seven Come Eleven | track=7")]
    [InlineData("%year% %artist% - %title%", "/m/1924 Ma Rainey - Lucky Rock Blues.mp3", "title=Lucky Rock Blues | artist=Ma Rainey | year=1924")]
    [InlineData("%year% %artist% - %title%", "/m/1066 Hastings - Arrow.mp3", "doesn't fit")]
    [InlineData("%track% - %title%", "/m/00 - Hidden.mp3", "doesn't fit")]
    [InlineData("%artist% - %title%", "/m/Caldonia.mp3", "doesn't fit")]
    [InlineData("%albumartist%/%album%/%track% - %title%", @"D:\Music\Louis Jordan\Jump\03 - Caldonia.mp3",
        "title=Caldonia | album=Jump | album_artist=Louis Jordan | track=3")]
    [InlineData("%artist%/%year% - %album%/%track% %skip% %title%", "/m/Ella Fitzgerald/1956 - Songbook/02 [remaster] Blue Skies.mp3",
        "title=Blue Skies | artist=Ella Fitzgerald | album=Songbook | year=1956 | track=2")]
    [InlineData("%album%/%album%/%title%", "/m/a/b/c.mp3", "doesn't fit")]
    public void A_pattern_reads_the_name_and_the_folders_above_it(string pattern, string path, string expected) =>
        Assert.Equal(expected, Said(pattern, path));

    [Theory]
    [InlineData("", "Type a pattern, like %track% - %title%.")]
    [InlineData("%track% - %name%", "%name% isn't a tag GZCrate knows.")]
    [InlineData("%title% - %title%", "%title% is in the pattern twice: each tag can be read once.")]
    [InlineData("%skip%", "The pattern needs at least one tag to read, like %title%.")]
    [InlineData("C:/%title%", "The pattern reads the end of each path: leave out drive letters and a leading /.")]
    [InlineData("%album%//%title%", "Each part between the / needs something in it.")]
    public void A_pattern_that_cant_be_used_says_why(string pattern, string why) =>
        Assert.StartsWith(why, TagsFromNames.Problem(pattern));

    [Fact]
    public void The_pattern_offered_is_the_one_most_names_fit()
    {
        string[] album = ["/m/01 - Louis Jordan - Caldonia.mp3", "/m/02 - Louis Jordan - Choo Choo Ch'Boogie.mp3", "/m/Bonus.mp3"];
        Assert.Equal("%track% - %artist% - %title%", TagsFromNames.Best(album, last: null));
        Assert.Equal("%track% - %title%", TagsFromNames.Best(["/m/01 - Caldonia.mp3", "/m/02 - Saturday Night Fish Fry.mp3"], null));
        Assert.Equal("%title%", TagsFromNames.Best(["/m/Caldonia.mp3"], null));
        // The last pattern used comes back if it fits any of them; not if it fits none.
        Assert.Equal("%track% - %title%", TagsFromNames.Best(album, "%track% - %title%"));
        Assert.Equal("%track% - %artist% - %title%", TagsFromNames.Best(album, "%year% %artist% - %title%"));
    }

    [Fact]
    public void Changes_fill_tags_and_keeping_tags_fills_only_the_empty_ones()
    {
        Mp3("Jump/01 - Louis Jordan - Caldonia.mp3", new(Title: "CALDONIA", Track: 1));
        Mp3("Jump/02 - Louis Jordan - Choo Choo Ch'Boogie.mp3");
        Mp3("Jump/Bonus.mp3");
        var rows = Scanned();

        var (changes, notFit) = TagsFromNames.Changes(rows, "%track% - %artist% - %title%", keepTags: false);
        Assert.Equal(
            [
                ("Title", "CALDONIA", "Caldonia"), ("Artist", null, "Louis Jordan"),
                ("Title", null, "Choo Choo Ch'Boogie"), ("Artist", null, "Louis Jordan"), ("Track", null, "2"),
            ],
            changes.Select(c => (c.Tag, c.Now, c.WillBe)));
        Assert.Equal("Bonus.mp3", Assert.Single(notFit).FileName);

        var (kept, _) = TagsFromNames.Changes(rows, "%track% - %artist% - %title%", keepTags: true);
        Assert.DoesNotContain(kept, c => c.Now is not null);
        Assert.Equal(4, kept.Count);
    }

    [AvaloniaFact]
    public async Task The_window_shows_every_change_and_takes_them_as_changes_not_saved()
    {
        Mp3("Louis Jordan/Jump/01 - Caldonia.mp3");
        Mp3("Louis Jordan/Jump/02 - Saturday Night Fish Fry.mp3");
        Mp3("Louis Jordan/Jump/Bonus.mp3");
        Scanned();
        SqliteConnection.ClearAllPools();
        var window = new MainWindow(LibraryStatus.Of(_databasePath), () => false);
        string? title = null, offered = null, summary = null;
        window.ShowChanges = shown =>
        {
            var names = Assert.IsType<NamesToTagsWindow>(shown);
            title = names.Title;
            var pattern = names.FindControl<TextBox>("PatternBox")!;
            offered = pattern.Text;
            pattern.Text = "%albumartist%/%album%/%track% - %title%";
            Dispatcher.UIThread.RunJobs();
            summary = names.FindControl<TextBlock>("SummaryText")!.Text;
            var changes = names.Changes;
            names.Use();
            return Task.FromResult<IReadOnlyList<TagChange>?>(changes);
        };
        window.Show();
        await window.AlbumsLoaded;
        window.FindControl<ListBox>("AlbumList")!.SelectedIndex = 0;
        window.FindControl<DataGrid>("SongGrid")!.SelectAll();
        Dispatcher.UIThread.RunJobs();

        await window.TagsFromNamesAsync();
        Assert.Equal("Tags from 3 songs' file names", title);
        Assert.Equal("%track% - %title%", offered);
        Assert.Equal("8 tags in 2 songs will change · 1 name doesn't fit the pattern, like \u201cBonus.mp3\u201d", summary);
        Assert.Equal("Read from the file names: 8 tags in 2 songs changed. Not saved yet.", window.FindControl<TextBlock>("StatusText")!.Text);
        var songs = window.Songs.OrderBy(s => s.FileName).ToList();
        Assert.Equal(["Caldonia", "Saturday Night Fish Fry", null], songs.Select(s => s.Title));
        Assert.Equal(["Louis Jordan", "Louis Jordan", null], songs.Select(s => s.AlbumArtist));
        Assert.Equal(["1", "2", null], songs.Select(s => s.TrackNumber));
        Assert.Equal([true, true, false], songs.Select(s => s.IsChanged));
        window.Close();
    }
}
