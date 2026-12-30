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
        Assert.True(album.IsCollection);
        Assert.Equal("Collection · 2 artists", album.NoteText);
    }

    [Fact]
    public void Many_artists_on_one_album_are_a_collection_not_a_problem()
    {
        // #573: no artist on half the songs, which is just what a collection is.
        var album = One(
            Song("C", "Jumpin' Like Mad", artist: "Louis Jordan", track: 1),
            Song("C", "Jumpin' Like Mad", artist: "Roy Brown", track: 2),
            Song("C", "Jumpin' Like Mad", artist: "Wynonie Harris", track: 3),
            Song("C", "Jumpin' Like Mad", artist: "Louis Jordan", track: 4),
            Song("C", "Jumpin' Like Mad", artist: "Big Joe Turner", track: 5, year: 1950));
        Assert.True(album.IsCollection);
        Assert.False(album.HasProblems);
        Assert.Equal("Various artists", album.Artist);
        Assert.Equal("Collection · 4 artists · 2 years", album.NoteText);

        // What else is wrong with it is still said.
        var unnumbered = One(Song("D", "Mad", artist: "A"), Song("D", "Mad", artist: "B"), Song("D", "Mad", artist: "C"));
        Assert.Equal(["No track numbers"], unnumbered.Problems);
        Assert.Equal(" · Collection · 3 artists", unnumbered.NoteText);
    }

    [Fact]
    public void A_bands_album_with_guests_still_needs_its_album_artist()
    {
        // Basie is on most songs, though most of them name a guest too.
        Track[] songs =
        [
            Song("B", "Basie Jam", artist: "Count Basie", track: 1),
            Song("B", "Basie Jam", artist: "Count Basie", track: 2),
            Song("B", "Basie Jam", artist: "Count Basie & Joe Williams", track: 3),
            Song("B", "Basie Jam", artist: "Tony Bennett with Count Basie", track: 4),
            Song("B", "Basie Jam", artist: "Joe Williams", track: 5),
        ];
        Assert.Equal(["4 artists and no album artist"], One(songs).Problems);
        Assert.False(One(songs).IsCollection);

        // Unless its files say it's a compilation; those of the other albums aren't asked.
        var album = Assert.Single(Album.FromSongs(songs, song => song.Album == "Basie Jam"));
        Assert.True(album.IsCollection);
        Assert.False(album.HasProblems);
        Assert.Single(Album.FromSongs([Song("T", "Tidy", track: 1), Song("T", "Tidy", track: 2)], _ => throw new InvalidOperationException("asked")));

        // "War" isn't named by "Warren".
        Assert.True(One(Song("W", "X", artist: "War", track: 1), Song("W", "X", artist: "Harry Warren", track: 2), Song("W", "X", artist: "Warne Marsh", track: 3)).IsCollection);
    }

    [Fact]
    public void Album_artists_that_disagree_are_a_problem_in_a_collection_too()
    {
        var album = One(
            Song("C", "Mad", artist: "Louis Jordan", albumArtist: "Various Artists", track: 1),
            Song("C", "Mad", artist: "Roy Brown", albumArtist: "Various", track: 2));
        Assert.Equal(["2 album artists"], album.Problems);
        Assert.True(album.IsCollection);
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

    [Fact]
    public void Singles_with_no_album_names_are_a_mixed_folder_too()
    {
        // #516: a "Lindy 140-160" folder downloaded years ago, never tagged with albums.
        var album = One(
            Song("Lindy 140", null, artist: "Louis Jordan"),
            Song("Lindy 140", null, artist: "Roy Brown", track: 1),
            Song("Lindy 140", null, artist: "Wynonie Harris", track: 1));
        Assert.True(album.IsMixed);
        Assert.False(album.HasProblems);
        Assert.Equal("Lindy 140", album.Name);
        Assert.Equal("Various artists", album.Artist);
        Assert.Equal("Mixed folder: songs with no album names", album.NoteText);

        // One artist's singles too.
        var jordan = One(Song("Jordan singles", null, artist: "Louis Jordan"), Song("Jordan singles", null, artist: "Louis Jordan"));
        Assert.True(jordan.IsMixed);
        Assert.Equal("Louis Jordan", jordan.Artist);
    }

    [Fact]
    public void Singles_where_a_few_name_their_album_are_a_mixed_folder()
    {
        var album = One(
            Song("Lindy 140", "The Best of Louis Jordan", artist: "Louis Jordan", track: 4),
            Song("Lindy 140", null, artist: "Roy Brown"),
            Song("Lindy 140", null, artist: "Wynonie Harris"));
        Assert.True(album.IsMixed);
        Assert.Equal("Mixed folder: songs from 1 album and 2 without one", album.NoteText);
    }

    [Fact]
    public void Songs_numbered_like_one_record_are_an_album_missing_its_name()
    {
        // An untagged rip: the numbers say it's one record, so the missing names are worth fixing.
        var rip = One(
            Song("Rip", null, artist: "Louis Jordan", track: 1),
            Song("Rip", null, artist: "Roy Brown", track: 2),
            Song("Rip", null, artist: "Wynonie Harris", track: 3));
        Assert.False(rip.IsMixed);
        Assert.Equal(["No album name"], rip.Problems);

        // Most songs naming the album and a few without it: still an album with a problem.
        var album = One(Song("A", "X", track: 1), Song("A", "X", track: 2), Song("A", null, track: 3));
        Assert.False(album.IsMixed);
        Assert.Equal(["1 song without the album name"], album.Problems);
    }

}
