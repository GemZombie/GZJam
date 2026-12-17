using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using GZJam.Library;
using GZJam.Testing;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>
/// Remove junk (#76): what downloads, rippers and other apps leave in tags taken out, only the
/// kinds and tags chosen, every change shown first, then taken as changes not saved yet.
/// </summary>
public sealed class JunkTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-junk-").FullName;
    private readonly string _music;
    private readonly string _databasePath;
    private readonly LibraryDatabase _database;
    private readonly LibraryRoot _root;

    public JunkTests()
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

    private static string? Clean(string value, string field, Junk junk = Junk.Usual) => JunkTools.Clean(value, field, junk);

    [Theory]
    [InlineData("Caldonia - www.mp3site.com", "Caldonia")]
    [InlineData("Caldonia [www.mp3site.com]", "Caldonia")]
    [InlineData("Caldonia (Downloaded from mp3site.ru)", "Caldonia")]
    [InlineData("http://swingmusic.net/free | Jump", "Jump")]
    [InlineData("Louis Jordan || bestmp3.tk", "Louis Jordan")]
    [InlineData("St. Louis Blues", "St. Louis Blues")]
    [InlineData("Vol.1: Jump", "Vol.1: Jump")]
    [InlineData("Mr.Jones", "Mr.Jones")]
    [InlineData("Count Basie & His Orchestra", "Count Basie & His Orchestra")]
    [InlineData("Jumpin' at the Woodside (Live)", "Jumpin' at the Woodside (Live)")]
    [InlineData("Caldonia  (Live)", "Caldonia (Live)")]
    [InlineData(" Caldonia ", "Caldonia")]
    public void Web_addresses_and_notes_come_out_of_titles_and_the_rest_stays(string now, string willBe) =>
        Assert.Equal(willBe, Clean(now, SongFields.Title));

    [Theory]
    [InlineData("Downloaded from www.mp3site.com", null)]
    [InlineData("Ripped by SwingFan2004", null)]
    [InlineData("Amazon.com Song ID: 203451123", null)]
    [InlineData("LAME 3.99.5", null)]
    [InlineData("Exact Audio Copy (Secure mode)", null)]
    [InlineData(" 00000A1B 00000B2C 00004E21 00005D3A 0001E8F2 ", null)]
    [InlineData("Write to me: someone@example.com", "Write to me")]
    [InlineData("Recorded live at the Savoy, 1946. Visit www.savoyballroom.org", "Recorded live at the Savoy, 1946.")]
    [InlineData("Lindy hop, 172 BPM", "Lindy hop, 172 BPM")]
    [InlineData("Great for the late set", "Great for the late set")]
    public void Comments_lose_their_junk_and_keep_what_a_DJ_wrote(string now, string? willBe) =>
        Assert.Equal(willBe, Clean(now, SongFields.Comment));

    [Theory]
    [InlineData("Track 01", SongFields.Title, null)]
    [InlineData("Audio Track 7", SongFields.Title, null)]
    [InlineData("Unknown Artist", SongFields.Artist, null)]
    [InlineData("Unknown Album", SongFields.Album, null)]
    [InlineData("Track 01", SongFields.Album, "Track 01")]   // an album might be called that
    [InlineData("Unknown Pleasures", SongFields.Album, "Unknown Pleasures")]
    public void Rippers_stand_ins_are_taken_off(string now, string field, string? willBe) =>
        Assert.Equal(willBe, Clean(now, field));

    [Fact]
    public void Only_the_kinds_ticked_come_out()
    {
        string lyrics = string.Join("\n", Enumerable.Repeat("Caldonia, Caldonia, what makes your big head so hard?", 6));
        Assert.Equal(lyrics, Clean(lyrics, SongFields.Comment));   // long comments aren't ticked at first
        Assert.Null(Clean(lyrics, SongFields.Comment, Junk.LongComments));
        Assert.Equal("Caldonia - www.mp3site.com", Clean("Caldonia - www.mp3site.com", SongFields.Title, Junk.Placeholders | Junk.Spaces));
        Assert.Equal("Unknown Artist", Clean("Unknown Artist", SongFields.Artist, Junk.WebAddresses));
        Assert.Equal("Caldonia  - Live", Clean("Caldonia  - Live", SongFields.Title, Junk.WebAddresses));
    }

    [AvaloniaFact]
    public async Task The_window_shows_every_change_and_takes_them_as_changes_not_saved()
    {
        TestMp3.Write(Path.Combine(_music, "Jump", "01.mp3"),
            new(Title: "Caldonia [www.mp3site.com]", Artist: "Louis Jordan", Album: "Jump", Comment: "Downloaded from www.mp3site.com"));
        TestMp3.Write(Path.Combine(_music, "Jump", "02.mp3"), new(Title: "Track 02", Artist: "Unknown Artist", Album: "Jump"));
        TestMp3.Write(Path.Combine(_music, "Jump", "03.mp3"), new(Title: "Saturday Night Fish Fry", Artist: "Louis Jordan", Album: "Jump"));
        new LibraryScanner(_database).Scan(_root, cancellationToken: Token);
        SqliteConnection.ClearAllPools();

        var window = new MainWindow(LibraryStatus.Of(_databasePath), () => false);
        string? title = null, summary = null, untickedSummary = null;
        IReadOnlyList<string>? shown = null;
        window.ShowChanges = shown1 =>
        {
            var junk = Assert.IsType<JunkWindow>(shown1);
            title = junk.Title;
            summary = junk.FindControl<TextBlock>("SummaryText")!.Text;
            shown = junk.Changes.Select(c => $"{c.Tag}: {c.Now} → {c.WillBeShown}").ToList();
            var boxes = junk.FindControl<ItemsControl>("KindBoxes")!.ItemsSource!.Cast<CheckBox>().ToList();
            boxes[3].IsChecked = false;   // keep "Track 02" and "Unknown Artist"
            untickedSummary = junk.FindControl<TextBlock>("SummaryText")!.Text;
            boxes[3].IsChecked = true;
            var changes = junk.Changes;
            junk.Use();
            return Task.FromResult<IReadOnlyList<TagChange>?>(changes);
        };
        window.Show();
        await window.AlbumsLoaded;
        window.FindControl<ListBox>("AlbumList")!.SelectedIndex = 0;
        window.FindControl<DataGrid>("SongGrid")!.SelectAll();

        await window.RemoveJunkAsync();
        Assert.Equal("Remove junk from 3 songs' tags", title);
        Assert.Equal(
            [
                "Title: Caldonia [www.mp3site.com] → Caldonia",
                "Comment: Downloaded from www.mp3site.com → (taken off)",
                "Title: Track 02 → (taken off)",
                "Artist: Unknown Artist → (taken off)",
            ],
            shown);
        Assert.Equal("4 tags in 2 songs will change · 1 song stays as it is", summary);
        Assert.Equal("2 tags in 1 song will change · 2 songs stay as they are", untickedSummary);
        Assert.Equal("Took out junk: 4 tags in 2 songs changed. Not saved yet.", window.FindControl<TextBlock>("StatusText")!.Text);
        var songs = window.Songs.OrderBy(s => s.FileName).ToList();
        Assert.Equal(["Caldonia", null, "Saturday Night Fish Fry"], songs.Select(s => s.Title));
        Assert.Equal([null, null, null], songs.Select(s => s.Comment));
        Assert.Equal([true, true, false], songs.Select(s => s.IsChanged));
        window.Close();
    }
}
