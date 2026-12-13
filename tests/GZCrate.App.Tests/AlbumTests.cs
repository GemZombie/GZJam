using Avalonia.Controls;
using ToggleButton = Avalonia.Controls.Primitives.ToggleButton;
using Avalonia.Headless.XUnit;
using GZJam.Library;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>The album list (#76, step 3): one card per folder, and what's wrong with its tags in plain words.</summary>
public sealed class AlbumTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-albums-").FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static int _id;

    private static Track Song(string folder, string? album, string? artist = "Count Basie", int? track = null,
        string? albumArtist = null, int? year = 1957, long rootId = 1)
    {
        int n = Interlocked.Increment(ref _id);
        return new()
        {
        RootId = rootId,
        Path = System.IO.Path.Combine(folder, $"{n}.mp3"),
        Folder = folder,
        FileName = $"{n}.mp3",
        Album = album,
        Artist = artist,
        AlbumArtist = albumArtist,
        TrackNumber = track,
        Year = year,
        };
    }

    private static Album One(params Track[] songs) => Assert.Single(Album.FromSongs(songs));

    [Fact]
    public void A_tidy_album_has_nothing_to_fix()
    {
        var album = One(Song("Basie/Atomic", "The Atomic Mr. Basie", track: 1), Song("Basie/Atomic", "The Atomic Mr. Basie", track: 2));
        Assert.Equal("The Atomic Mr. Basie", album.Name);
        Assert.Equal("Count Basie · 1957 · 2 songs", album.Summary);
        Assert.False(album.HasProblems);
        Assert.False(album.HasNote);
    }

    [Fact]
    public void Each_folder_is_one_album_in_the_order_the_songs_came()
    {
        var albums = Album.FromSongs([Song("B", "Two", track: 1), Song("A", "One", track: 1), Song("B", "Two", track: 2)]);
        Assert.Equal(["Two", "One"], albums.Select(a => a.Name));
        Assert.Equal(2, albums[0].Songs.Count);
    }

    [Fact]
    public void The_same_folder_name_in_two_music_folders_is_two_albums()
    {
        var songs = new[]
        {
            new Track { RootId = 1, Path = Path.Combine("C:", "Music", "Count Basie", "1.mp3"), Folder = "Count Basie", FileName = "1.mp3", Album = "Atomic" },
            new Track { RootId = 2, Path = Path.Combine("D:", "Swing", "Count Basie", "1.mp3"), Folder = "Count Basie", FileName = "1.mp3", Album = "Chairman" },
        };
        Assert.Equal(["Atomic", "Chairman"], Album.FromSongs(songs).Select(album => album.Name));
    }

    [Fact]
    public void Problems_are_said_in_plain_words()
    {
        var album = One(
            Song("Mix", "Jump", artist: "Louis Jordan", track: 1),
            Song("Mix", "Jump!", artist: "Louis Jordan", track: 1),
            Song("Mix", "Jump", artist: "Wynonie Harris", track: null));
        Assert.Equal("Jump", album.Name);   // the most common name
        Assert.Equal("Various artists", album.Artist);
        Assert.Equal(["2 album names", "2 artists and no album artist", "1 song without a track number"], album.Problems);
        Assert.Equal("2 album names · 2 artists and no album artist · 1 song without a track number", album.ProblemText);
    }

    [Fact]
    public void A_folder_without_album_names_is_named_after_the_folder()
    {
        var album = One(Song("Swing/[orphans]/Slim Gaillard", null, track: 1), Song("Swing/[orphans]/Slim Gaillard", null, track: 2));
        Assert.Equal("Slim Gaillard", album.Name);
        Assert.Equal(["No album name"], album.Problems);
    }

    [Fact]
    public void Repeated_or_missing_track_numbers_are_problems()
    {
        Assert.Equal(["Track numbers repeat"], One(Song("A", "X", track: 1), Song("A", "X", track: 1)).Problems);
        Assert.Equal(["No track numbers"], One(Song("A", "X"), Song("A", "X")).Problems);
        Assert.Empty(One(Song("A", "X")).Problems);   // one song needs no number
    }

    [Fact]
    public void A_compilation_with_an_album_artist_is_fine()
    {
        var album = One(
            Song("C", "Jumpin' Like Mad", artist: "Louis Jordan", albumArtist: "Various Artists", track: 1),
            Song("C", "Jumpin' Like Mad", artist: "Roy Brown", albumArtist: "Various Artists", track: 2));
        Assert.Equal("Various Artists", album.Artist);
        Assert.False(album.HasProblems);
    }

    [Fact]
    public void No_year_is_a_note_not_a_problem()
    {
        var album = One(Song("A", "X", track: 1, year: null), Song("A", "X", track: 2, year: null));
        Assert.False(album.HasProblems);
        Assert.True(album.HasNote);
        Assert.Equal("No year", album.NoteText);

        var both = One(Song("B", null, track: 1, year: null));
        Assert.Equal(" · No year", both.NoteText);   // after the problems
    }

    [Fact]
    public void A_folder_of_singles_is_mixed_never_flagged()
    {
        var album = One(Song("Lindy 140", "A", track: 1), Song("Lindy 140", "B", track: 1), Song("Lindy 140", "C"));
        Assert.True(album.IsMixed);
        Assert.False(album.HasProblems);
        Assert.Equal("Lindy 140", album.Name);
        Assert.Equal("Mixed folder: songs from 3 albums", album.NoteText);
    }

    [AvaloniaFact]
    public async Task The_window_lists_the_library_s_albums_and_can_show_only_those_to_fix()
    {
        string path = Path.Combine(_folder, "library.db");
        var database = new LibraryDatabase(path);
        var root = database.AddRoot(_folder);
        string tidy = Path.Combine(_folder, "Tidy"), messy = Path.Combine(_folder, "Messy");
        database.UpsertTracks([
            Song(tidy, "Tidy", track: 1, rootId: root.Id),
            Song(tidy, "Tidy", track: 2, rootId: root.Id),
            Song(messy, null, rootId: root.Id),
            Song(messy, null, rootId: root.Id),
        ]);

        var window = new MainWindow(LibraryStatus.Of(path));
        window.Show();
        await window.AlbumsLoaded;
        var list = window.FindControl<ListBox>("AlbumList")!;
        Assert.Equal(2, list.ItemCount);
        Assert.Equal("2 albums, 1 to fix", window.FindControl<TextBlock>("AlbumCount")!.Text);

        window.FindControl<ToggleButton>("OnlyToFix")!.IsChecked = true;
        Assert.Equal("Messy", Assert.Single(list.Items.Cast<Album>()).Name);
        window.Close();
    }
}
