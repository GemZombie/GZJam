using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using GZJam.Library;
using GZJam.Testing;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>
/// GZCrate's tag editor (#76): the selected songs' tags in the panel ("&lt; keep &gt;" where they
/// differ), changes waiting until Save writes them into the files, Undo, and the tools.
/// </summary>
public sealed class EditorTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-editor-").FullName;
    private readonly string _databasePath;
    private readonly LibraryDatabase _database;
    private readonly LibraryRoot _root;

    public EditorTests()
    {
        _databasePath = Path.Combine(_folder, "library.db");
        _database = new LibraryDatabase(_databasePath);
        Directory.CreateDirectory(Path.Combine(_folder, "Music"));
        _root = _database.AddRoot(Path.Combine(_folder, "Music"));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Mp3(string relative, TestMp3.Tags tags)
    {
        string path = Path.Combine(_folder, "Music", relative);
        TestMp3.Write(path, tags);
        return path;
    }

    private void Scan() => new LibraryScanner(_database).Scan(_root, cancellationToken: Token);

    private static TagLib.Tag TagsOf(string path)
    {
        using var file = TagLib.File.Create(path);
        return file.Tag;
    }

    /// <summary>A compilation ripped with its numbers in the file names and little else agreed on.</summary>
    private List<SongRow> Messy()
    {
        Mp3("Jump/01 - Louis Jordan - Caldonia.mp3", new(Title: "Caldonia", Artist: "Louis Jordan", Album: "Jumpin' Like Mad"));
        Mp3("Jump/02 - Wynonie Harris - Good Rockin' Tonight.mp3", new(Title: "Good Rockin' Tonight", Artist: "Wynonie Harris", Album: "Jumpin Like Mad", Track: 7));
        Mp3("Jump/03 - Roy Brown - Butcher Pete.mp3", new(Title: "Butcher Pete", Artist: "Roy Brown", Album: "Jumpin' Like Mad"));
        Scan();
        return _database.Search(null, cancellationToken: Token).OrderBy(t => t.FileName).Select(t => new SongRow(t)).ToList();
    }

    [Fact]
    public void The_panel_shows_what_the_songs_share_and_keep_where_they_differ()
    {
        var rows = Messy();
        Assert.Equal(SongTools.Keep, SongTools.Common(rows, SongFields.Album));
        Assert.Equal(SongTools.Keep, SongTools.Common(rows, SongFields.Artist));
        Assert.Equal("", SongTools.Common(rows, SongFields.Year));
        Assert.Equal("Caldonia", SongTools.Common(rows[..1], SongFields.Title));
    }

    [Fact]
    public void Typing_changes_every_selected_song_and_keep_changes_nothing()
    {
        var rows = Messy();
        var album = TagField.All().Single(f => f.Field == SongFields.Album);
        var artist = TagField.All().Single(f => f.Field == SongFields.Artist);
        album.Show(rows);
        artist.Show(rows);
        Assert.True(album.IsKeep);

        album.Text = "Jumpin' Like Mad";
        Assert.All(rows, r => Assert.Equal("Jumpin' Like Mad", r.Album));
        Assert.Equal([false, true, false], rows.Select(r => r.IsChanged));   // only the one that said otherwise
        Assert.True(album.IsChanged);
        Assert.False(artist.IsChanged);   // "< keep >" left alone

        album.Text = "Jumpin Like Mad";   // as the second song says: no longer a change for it
        Assert.Equal([true, false, true], rows.Select(r => r.IsChanged));
    }

    [Fact]
    public void A_year_or_track_that_isn_t_a_number_isn_t_taken()
    {
        var rows = Messy();
        var year = TagField.All().Single(f => f.Field == SongFields.Year);
        year.Show(rows);
        year.Text = "the forties";
        Assert.Equal("The year must be a number, like 1957", year.Problem);
        Assert.All(rows, r => Assert.False(r.IsChanged));
        year.Text = "1946";
        Assert.Null(year.Problem);
        Assert.All(rows, r => Assert.Equal("1946", r.Year));
    }

    [Fact]
    public void Tracks_are_numbered_in_order_or_from_the_file_names()
    {
        var rows = Messy();
        Assert.Equal(3, TrackNumberJob.Take(rows, TrackNumberJob.FromNames(rows)));
        Assert.Equal(["1", "2", "3"], rows.Select(r => r.TrackNumber));
        TrackNumberJob.Take(rows, TrackNumberJob.InOrder([rows[2], rows[0]]));
        Assert.Equal(["2", "2", "1"], rows.Select(r => r.TrackNumber));
    }

    [Fact]
    public void Saving_writes_the_files_and_the_library_and_Undo_puts_both_back()
    {
        var rows = Messy();
        string second = rows[1].Path;
        _database.EditTags([second], new Dictionary<string, string?> { [SongFields.Album] = "Kept in GZJam" });
        rows = _database.Search(null, cancellationToken: Token).OrderBy(t => t.FileName).Select(t => new SongRow(t)).ToList();
        foreach (var row in rows)
        {
            row.Set(SongFields.Album, "Jumpin' Like Mad");
            row.Set(SongFields.AlbumArtist, "Various Artists");
            row.Set(SongFields.Year, "1946");
        }
        TrackNumberJob.Take(rows, TrackNumberJob.FromNames(rows));

        var save = TagSave.Write(_database, rows.ToDictionary(r => r.Path, r => r.Pending), stop: Token);
        Assert.Equal(3, save.Written);
        Assert.Empty(save.NotWritten);
        var tags = TagsOf(second);
        Assert.Equal("Jumpin' Like Mad", tags.Album);
        Assert.Equal("Various Artists", tags.FirstAlbumArtist);
        Assert.Equal(1946u, tags.Year);
        Assert.Equal(2u, tags.Track);
        Assert.Equal("Jumpin' Like Mad", _database.FindTrack(second)!.Album);   // the file says it now; GZJam's edit is let go
        Assert.Empty(_database.GetTagEdits(second));

        Assert.Empty(save.Undo());
        tags = TagsOf(second);
        Assert.Equal("Jumpin Like Mad", tags.Album);
        Assert.Null(tags.FirstAlbumArtist);
        Assert.Equal(0u, tags.Year);
        Assert.Equal(7u, tags.Track);
        Assert.Equal("Kept in GZJam", _database.FindTrack(second)!.Album);   // the edit is back over it
    }

    private MainWindow Window(Func<bool> gzjamOpen, MusicBrainz? musicBrainz = null)
    {
        SqliteConnection.ClearAllPools();
        var window = new MainWindow(LibraryStatus.Of(_databasePath), gzjamOpen, musicBrainz);
        window.Show();
        return window;
    }

    [AvaloniaFact]
    public async Task The_window_lists_albums_filters_them_and_opens_one_with_all_its_songs_selected()
    {
        Messy();
        Mp3("Tidy/01 Atomic.mp3", new(Title: "Atomic", Artist: "Count Basie", Album: "Atomic", Track: 1, Year: 1958));
        Mp3("Tidy/02 Kid From Red Bank.mp3", new(Title: "The Kid From Red Bank", Artist: "Count Basie", Album: "Atomic", Track: 2, Year: 1958));
        Scan();
        var window = Window(() => false);
        await window.AlbumsLoaded;
        var albums = window.FindControl<ListBox>("AlbumList")!;
        Assert.Equal(2, albums.ItemCount);
        Assert.Equal("2 albums, 1 to fix", window.FindControl<TextBlock>("AlbumCount")!.Text);

        window.FindControl<Avalonia.Controls.Primitives.ToggleButton>("OnlyToFix")!.IsChecked = true;
        Assert.Equal(1, albums.ItemCount);
        window.FindControl<Avalonia.Controls.Primitives.ToggleButton>("OnlyToFix")!.IsChecked = false;
        window.FindControl<TextBox>("AlbumFilter")!.Text = "atom";
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal("Atomic", Assert.Single(albums.Items.Cast<Album>()).Name);

        albums.SelectedIndex = 0;
        Assert.Equal(2, window.Songs.Count);
        Assert.Equal(2, window.FindControl<DataGrid>("SongGrid")!.SelectedItems.Count);
        Assert.Equal("Atomic", window.Fields.Single(f => f.Field == SongFields.Album).Text);
        Assert.Equal("2 songs, 2 selected", window.FindControl<TextBlock>("SummaryText")!.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Save_waits_for_GZJam_to_close_writes_the_changes_and_Undo_puts_them_back()
    {
        var rows = Messy();
        bool gzjamOpen = true;
        var window = Window(() => gzjamOpen);
        await window.AlbumsLoaded;
        window.FindControl<ListBox>("AlbumList")!.SelectedIndex = 0;
        window.Fields.Single(f => f.Field == SongFields.Year).Text = "1946";
        var save = window.FindControl<Button>("SaveButton")!;
        Assert.False(save.IsEnabled);
        Assert.Equal("3 songs, 3 selected", window.FindControl<TextBlock>("SummaryText")!.Text);
        Assert.Equal("3 songs changed, not saved", window.FindControl<TextBlock>("PendingText")!.Text);
        await window.SaveAsync();
        Assert.Equal("Close GZJam to save: GZCrate never changes a file GZJam might be playing.", window.FindControl<TextBlock>("StatusText")!.Text);

        gzjamOpen = false;
        window.Fields.Single(f => f.Field == SongFields.Genre).Text = "Jump blues";   // any change looks again
        Assert.True(save.IsEnabled);
        await window.SaveAsync();
        Assert.Equal("Saved 3 files.", window.FindControl<TextBlock>("StatusText")!.Text);
        Assert.Equal(1946u, TagsOf(rows[0].Path).Year);
        Assert.Equal("Jump blues", TagsOf(rows[0].Path).FirstGenre);
        Assert.All(window.Songs, r => Assert.False(r.IsChanged));
        Assert.Equal("1946", window.Songs[0].Year);   // as the library has it now

        await window.UndoAsync();
        Assert.Equal("Put back 3 files.", window.FindControl<TextBlock>("StatusText")!.Text);
        Assert.Equal(0u, TagsOf(rows[0].Path).Year);
        Assert.Null(window.Songs[0].Year);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Revert_asks_and_forgets_the_changes_and_numbering_follows_the_table()
    {
        Messy();
        var window = Window(() => false);
        await window.AlbumsLoaded;
        window.FindControl<ListBox>("AlbumList")!.SelectedIndex = 0;
        window.ShowTrackNumbers = tracks =>
        {
            tracks.Way = NumberWay.InOrder;
            tracks.Use();
            return Task.FromResult(tracks.Result);
        };
        var revert = window.FindControl<Button>("RevertButton")!;
        Assert.False(revert.IsEnabled);
        await window.TrackNumbersAsync();
        Assert.Equal("Numbered 3 songs as listed. Not saved yet.", window.FindControl<TextBlock>("StatusText")!.Text);
        Assert.Equal(["1", "2", "3"], window.Songs.Select(r => r.TrackNumber));
        Assert.True(window.Songs[0].IsChanged && revert.IsEnabled);
        string? asked = null;
        bool yes = false;
        window.Ask = (_, question, _) => Task.FromResult((asked = question) is not null && yes);
        await window.AskRevertAsync();
        Assert.Equal("Forget the changes to 3 songs? They aren't saved, and can't be brought back.", asked);
        Assert.True(window.Songs[0].IsChanged);
        yes = true;
        await window.AskRevertAsync();
        Assert.False(revert.IsEnabled);
        Assert.Equal([null, "7", null], window.Songs.Select(r => r.TrackNumber));
        Assert.All(window.Songs, r => Assert.False(r.IsChanged));
        window.Close();
    }
}
