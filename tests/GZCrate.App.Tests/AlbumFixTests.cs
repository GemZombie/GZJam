using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using GZJam.Library;
using GZJam.Testing;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>Fixing one album (#76, step 3): GZCrate's proposal, what saving writes into the files, and Undo.</summary>
public sealed class AlbumFixTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-fix-").FullName;
    private readonly LibraryDatabase _database;
    private readonly LibraryRoot _root;

    public AlbumFixTests()
    {
        _database = new LibraryDatabase(Path.Combine(_folder, "library.db"));
        Directory.CreateDirectory(Path.Combine(_folder, "Music"));
        _root = _database.AddRoot(Path.Combine(_folder, "Music"));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private string Mp3(string relative, TestMp3.Tags tags)
    {
        string path = Path.Combine(_folder, "Music", relative);
        TestMp3.Write(path, tags);
        return path;
    }

    private Album Scanned()
    {
        new LibraryScanner(_database).Scan(_root, cancellationToken: TestContext.Current.CancellationToken);
        return Assert.Single(Album.FromSongs(_database.Search(null, cancellationToken: TestContext.Current.CancellationToken)));
    }

    private static TagLib.Tag TagsOf(string path)
    {
        using var file = TagLib.File.Create(path);
        return file.Tag;
    }

    /// <summary>A compilation ripped with its names in the file names and nothing else agreed on.</summary>
    private Album Messy()
    {
        Mp3("Jump/01 - Louis Jordan - Caldonia.mp3", new(Title: "Caldonia", Artist: "Louis Jordan", Album: "Jumpin' Like Mad"));
        Mp3("Jump/02 - Wynonie Harris - Good Rockin' Tonight.mp3", new(Title: "Good Rockin' Tonight", Artist: "Wynonie Harris", Album: "Jumpin Like Mad", Track: 7));
        Mp3("Jump/03 - Roy Brown - Butcher Pete.mp3", new(Title: "Butcher Pete", Artist: "Roy Brown", Album: "Jumpin' Like Mad"));
        return Scanned();
    }

    [Fact]
    public void It_proposes_the_common_name_various_artists_and_the_file_names_numbers()
    {
        var fix = new AlbumFix(Messy());
        Assert.Equal("Jumpin' Like Mad", fix.Fields[0].Value);
        Assert.Equal("Jumpin' Like Mad on 2 songs, Jumpin Like Mad on 1 song", fix.Fields[0].Now);
        Assert.Equal("Various Artists", fix.Fields[1].Value);
        Assert.Equal("None yet", fix.Fields[2].Now);
        Assert.Equal(["1", "2", "3"], fix.Songs.Select(s => s.Number));
        Assert.Equal(["–", "7", "–"], fix.Songs.Select(s => s.Now));
        Assert.Null(fix.Problem);
    }

    [Fact]
    public void Changes_are_only_what_differs_and_empty_leaves_each_song_s_own()
    {
        var fix = new AlbumFix(Messy());
        fix.Fields[1].Value = "";   // album artist: leave
        var changes = fix.Changes();
        Assert.Equal(3, changes.Count);
        var second = changes.Single(c => c.Key.Contains("02 - ")).Value;
        Assert.Equal("Jumpin' Like Mad", second[SongFields.Album]);
        Assert.Equal("2", second[SongFields.Track]);
        var first = changes.Single(c => c.Key.Contains("01 - ")).Value;
        Assert.False(first.ContainsKey(SongFields.Album));   // it already says so
        Assert.False(first.ContainsKey(SongFields.AlbumArtist));
    }

    [Fact]
    public void A_year_or_number_that_isn_t_one_can_t_be_saved()
    {
        var fix = new AlbumFix(Messy());
        fix.Fields[2].Value = "the forties";
        Assert.Equal("The year must be a number, like 1957", fix.Problem);
        fix.Fields[2].Value = "1946";
        Assert.Null(fix.Problem);
        fix.Songs[0].Number = "one";
        Assert.Equal("\"one\" isn't a track number", fix.Problem);
    }

    [Fact]
    public void Good_numbers_are_kept_and_none_are_made_up()
    {
        Mp3("A/b.mp3", new(Title: "B", Album: "X", Track: 4));
        Mp3("A/a.mp3", new(Title: "A", Album: "X", Track: 9));
        Assert.Equal(["9", "4"], new AlbumFix(Scanned()).Songs.Select(s => s.Number));

        Mp3("B/Avalon.mp3", new(Title: "Avalon", Album: "Y"));
        Mp3("B/China Boy.mp3", new(Title: "China Boy", Album: "Y", Track: 3));
        new LibraryScanner(_database).Scan(_root, cancellationToken: TestContext.Current.CancellationToken);
        var fix = new AlbumFix(Album.FromSongs(_database.Search(null, cancellationToken: TestContext.Current.CancellationToken)).Single(a => a.Name == "Y"));
        Assert.Equal(["", "3"], fix.Songs.Select(s => s.Number));   // A-Z isn't the record's order
        Assert.DoesNotContain(fix.Changes(), c => c.Value.ContainsKey(SongFields.Track));
    }

    [Fact]
    public void Saving_writes_the_files_and_the_library_and_Undo_puts_both_back()
    {
        var album = Messy();
        string second = album.Songs.Single(s => s.FileName.StartsWith("02")).Path;
        _database.EditTags([second], new Dictionary<string, string?> { [SongFields.Album] = "Kept in GZJam" });
        var fix = new AlbumFix(Assert.Single(Album.FromSongs(_database.Search(null, cancellationToken: TestContext.Current.CancellationToken))));
        fix.Fields[0].Value = "Jumpin' Like Mad";
        fix.Fields[2].Value = "1946";

        var save = TagSave.Write(_database, fix.Changes());
        Assert.Equal(3, save.Written);
        Assert.Empty(save.NotWritten);
        var tags = TagsOf(second);
        Assert.Equal("Jumpin' Like Mad", tags.Album);
        Assert.Equal("Various Artists", tags.FirstAlbumArtist);
        Assert.Equal(1946u, tags.Year);
        Assert.Equal(2u, tags.Track);
        var song = _database.FindTrack(second)!;
        Assert.Equal("Jumpin' Like Mad", song.Album);   // the file says it now; GZJam's edit is let go
        Assert.Equal(2, song.TrackNumber);
        Assert.Empty(_database.GetTagEdits(second));

        Assert.Empty(save.Undo());
        tags = TagsOf(second);
        Assert.Equal("Jumpin Like Mad", tags.Album);
        Assert.Null(tags.FirstAlbumArtist);
        Assert.Equal(0u, tags.Year);
        Assert.Equal(7u, tags.Track);
        Assert.Equal("Kept in GZJam", _database.FindTrack(second)!.Album);   // the edit is back over it
    }

    [AvaloniaFact]
    public async Task The_album_screen_saves_only_while_GZJam_is_closed_and_offers_Undo()
    {
        var album = Messy();
        bool gzjamOpen = true;
        var view = new AlbumView(new AlbumFix(album), _database, () => gzjamOpen);
        var window = new Window { Content = view };
        window.Show();
        var save = view.FindControl<Button>("SaveButton")!;
        var said = view.FindControl<TextBlock>("SaveText")!;
        Assert.False(save.IsEnabled);
        Assert.StartsWith("Close GZJam to save", said.Text);

        gzjamOpen = false;
        view.Fix!.Fields[2].Value = "1946";   // any change looks again
        Assert.True(save.IsEnabled);
        Assert.Equal("Save 3 files", save.Content);

        save.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await view.Working;
        Assert.Equal("Saved 3 files.", said.Text);
        Assert.True(view.FindControl<Button>("UndoButton")!.IsVisible);
        Assert.Equal(1946u, TagsOf(album.Songs[0].Path).Year);

        view.FindControl<Button>("UndoButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await view.Working;
        Assert.Equal("Put back 3 files.", said.Text);
        Assert.Equal(0u, TagsOf(album.Songs[0].Path).Year);
        window.Close();
    }
}

/// <summary>GZCrate sees whether GZJam is open on a data folder by its lock, without taking it.</summary>
public sealed class GZJamOpenTests
{
    [Fact]
    public void A_GZJam_holding_the_folder_s_lock_is_open()
    {
        string folder = Path.Combine(Path.GetTempPath(), "gzcrate-open-" + Guid.NewGuid().ToString("N"));
        Assert.False(GZJamPipe.IsRunning(folder));
        using (var held = new Mutex(initiallyOwned: true, GZJamPipe.LockName(GZJamPipe.NameFor(folder))))
            Assert.True(GZJamPipe.IsRunning(folder));
        Assert.False(GZJamPipe.IsRunning(folder));
    }
}
