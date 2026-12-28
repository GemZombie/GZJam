using GZJam.Testing;
using Microsoft.Data.Sqlite;

namespace GZJam.Library.Tests;

/// <summary>
/// Smart playlists (#455): a search kept by name, whose songs are found again each time, where it
/// was told to look; and the upgrade that brings them.
/// </summary>
public sealed class SmartPlaylistTests : IDisposable
{
    private readonly TempLibrary _lib = new();
    private readonly LibraryRoot _root;
    private readonly string _jumpin, _topsy, _blues;

    public SmartPlaylistTests()
    {
        _jumpin = _lib.AddMp3("Swing/Basie/a.mp3", new TestMp3.Tags("Jumpin' at the Woodside", "Count Basie", Bpm: "236"));
        _topsy = _lib.AddMp3("Swing/Basie/b.mp3", new TestMp3.Tags("Topsy", "Count Basie", Bpm: "168"));
        _blues = _lib.AddMp3("Blues/c.mp3", new TestMp3.Tags("Hootie Blues", "Jay McShann", Bpm: "88"));
        _root = _lib.AddRootAndScan();
    }

    public void Dispose() => _lib.Dispose();

    private LibraryDatabase Db => _lib.Database;

    private List<string> Songs(PlaylistInfo playlist, string? text = null, IReadOnlyCollection<long>? notIn = null) =>
        Db.Search(text, playlist: playlist.Id, notInRoots: notIn).Select(t => t.Title!).Order().ToList();

    [Fact]
    public void Its_songs_change_as_the_library_and_History_do()
    {
        PlaylistInfo playlist = Db.CreateSmartPlaylist("Loved, not lately", "rating:yes -played:90");
        Assert.Empty(Songs(playlist));

        Db.SetRating([_jumpin, _topsy], Rating.Loved);
        Assert.Equal(["Jumpin' at the Woodside", "Topsy"], Songs(playlist));

        PlaySession night = Db.StartOrContinueSession(DateTime.UtcNow, TimeSpan.FromHours(3));
        Db.AddPlay(night.Id, Db.Search(null).Single(t => t.Path == _topsy), DateTime.UtcNow, "1", 0);
        Assert.Equal(["Jumpin' at the Woodside"], Songs(playlist));

        PlaylistInfo kept = Db.GetPlaylists().Single();
        Assert.Equal((true, "rating:yes -played:90", null, 0), (kept.IsSmart, kept.Search, kept.SearchIn, kept.Count));
        // Songs of a search, not of a list: no numbers, nothing to take out or move.
        Assert.All(Db.Search(null, playlist: playlist.Id), t => Assert.Null(t.PlaylistEntryId));
    }

    [Fact]
    public void A_search_in_it_must_match_as_well_as_its_own()
    {
        PlaylistInfo playlist = Db.CreateSmartPlaylist("Either", "basie OR hootie");
        Assert.Equal(["Hootie Blues", "Jumpin' at the Woodside", "Topsy"], Songs(playlist));
        Assert.Equal(["Topsy"], Songs(playlist, "topsy"));
        Assert.Equal(["Hootie Blues", "Topsy"], Songs(playlist, "topsy OR bpm:88"));
        Assert.Empty(Songs(playlist, "nothing-like-it"));
    }

    [Fact]
    public void It_looks_in_its_folder_even_once_the_music_folder_is_taken_out_and_added_again()
    {
        PlaylistInfo swing = Db.CreateSmartPlaylist("Swing", "bpm:80-240", Path.Combine(_lib.MusicPath, "Swing"));
        PlaylistInfo whole = Db.CreateSmartPlaylist("Whole folder", "bpm:80-240", _lib.MusicPath);
        Assert.Equal(["Jumpin' at the Woodside", "Topsy"], Songs(swing));
        Assert.Equal(3, Songs(whole).Count);

        Db.RemoveRoot(_root.Id);
        Assert.Empty(Songs(swing));   // not the whole library's
        _lib.AddRootAndScan();
        Assert.Equal(["Jumpin' at the Woodside", "Topsy"], Songs(swing));
    }

    /// <summary>All of My music leaves out the servers' downloads (#318); a folder, and a playlist of songs, take no notice.</summary>
    [Fact]
    public void Music_folders_left_out_of_My_music_are_left_out_of_a_smart_playlist_of_it_alone()
    {
        PlaylistInfo mine = Db.CreateSmartPlaylist("Mine", "basie");
        PlaylistInfo folder = Db.CreateSmartPlaylist("Folder", "basie", Path.Combine(_lib.MusicPath, "Swing"));
        PlaylistInfo songs = Db.CreatePlaylist("Songs");
        Db.AddToPlaylist(songs.Id, [_topsy]);

        Assert.Empty(Songs(mine, notIn: [_root.Id]));
        Assert.Equal(2, Songs(folder, notIn: [_root.Id]).Count);
        Assert.Equal(["Topsy"], Songs(songs, notIn: [_root.Id]));
    }

    [Theory]
    [InlineData("  basie   bpm:120-140 ", "basie bpm:120-140")]
    [InlineData("OR basie OR", "basie")]
    [InlineData("\"duke ellington", "\"duke ellington\"")]
    [InlineData("a OR b", "a OR b")]
    [InlineData("OR", "")]
    [InlineData(" ", "")]
    public void A_search_is_tidied_so_more_can_follow_it(string typed, string kept) =>
        Assert.Equal(kept, LibraryDatabase.TidySearch(typed));

    [Fact]
    public void Its_search_can_change_but_not_to_nothing_and_a_playlist_of_songs_never_becomes_one()
    {
        PlaylistInfo smart = Db.CreateSmartPlaylist("Smart", "basie");
        PlaylistInfo songs = Db.CreatePlaylist("Songs");
        Db.SetPlaylistSearch(smart.Id, "mcshann");
        Db.SetPlaylistSearch(smart.Id, "  ");
        Db.SetPlaylistSearch(songs.Id, "basie");
        Assert.Equal(["Hootie Blues"], Songs(smart));
        Assert.Equal(["mcshann", null], Db.GetPlaylists().Select(p => p.Search));
        Assert.Throws<ArgumentException>(() => Db.CreateSmartPlaylist("Nothing", " OR "));
        Assert.Equal(2, Db.GetPlaylists().Count);
    }

    [Fact]
    public void Renaming_a_label_is_followed_by_the_searches_for_it()
    {
        Db.AddLabel([_topsy], "Slow");
        PlaylistInfo with = Db.CreateSmartPlaylist("With", "label:slow basie");
        PlaylistInfo without = Db.CreateSmartPlaylist("Without", "-label:Slow");
        PlaylistInfo other = Db.CreateSmartPlaylist("Other", "slow label:slower");

        Db.RenameLabel("Slow", "Slow drag");
        Assert.Equal(2, Db.RenameLabelInSmartPlaylists("Slow", "Slow drag"));

        var searches = Db.GetPlaylists().ToDictionary(p => p.Id, p => p.Search);
        Assert.Equal("label:\"Slow drag\" basie", searches[with.Id]);
        Assert.Equal("-label:\"Slow drag\"", searches[without.Id]);
        Assert.Equal("slow label:slower", searches[other.Id]);
        Assert.Equal(["Topsy"], Songs(with));
    }

    [Fact]
    public void A_library_restored_where_the_music_is_elsewhere_takes_its_folder_along()
    {
        PlaylistInfo swing = Db.CreateSmartPlaylist("Swing", "bpm:80-240", Path.Combine(_lib.MusicPath, "Swing"));
        PlaylistInfo mine = Db.CreateSmartPlaylist("Mine", "bpm:80-240");
        string elsewhere = Path.Combine(_lib.Directory, "Elsewhere");

        LibraryDatabase.MoveMusicFolders(Db.DatabasePath, [(_lib.MusicPath, elsewhere)]);

        Assert.Equal(Path.Combine(elsewhere, "Swing"), Db.GetPlaylists().Single(p => p.Id == swing.Id).SearchIn);
        Assert.Null(Db.GetPlaylists().Single(p => p.Id == mine.Id).SearchIn);
        Assert.Equal(["Jumpin' at the Woodside", "Topsy"], Songs(swing));
    }

    [Fact]
    public void The_upgrade_leaves_every_playlist_one_of_songs()
    {
        string path = Path.Combine(_lib.Directory, "before.db");
        LibraryDatabase.CreateAsOf(path, upgrades: 42);
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "INSERT INTO playlists (id, name) VALUES (7, 'Friday'); INSERT INTO playlist_entries (playlist_id, position, path) VALUES (7, 0, 'a.mp3');";
            cmd.ExecuteNonQuery();
        }
        // A backup from before them, its music moved: nothing to follow, and no fault.
        LibraryDatabase.MoveMusicFolders(path, [("C:\\Music", "D:\\Music")]);

        var db = new LibraryDatabase(path);
        PlaylistInfo friday = db.GetPlaylists().Single();
        Assert.False(friday.IsSmart);
        Assert.Equal(["a.mp3"], db.GetPlaylistEntries(7).Select(e => e.Path));
    }
}
