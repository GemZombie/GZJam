using GZJam.Testing;
using Microsoft.Data.Sqlite;

namespace GZJam.Library.Tests;

/// <summary>Versions of the same song (#9): matched by title and artist, loosely, or as the DJ chooses.</summary>
public sealed class SongVersionsTests : IDisposable
{
    private readonly TempLibrary _lib = new();

    public void Dispose() => _lib.Dispose();

    [Theory]
    // Real pairs from a swing DJ's library.
    [InlineData("Stealin' Apples", "Benny Goodman", "Stealin Apples", "Benny Goodman")]
    [InlineData("After You've Gone", "Sidney Bechet", "After You Ve Gone", "Sidney Bechet")]
    [InlineData("The Dirty Boogie", "The Brian Setzer Orchestra", "Dirty Boogie", "Brian Setzer Orchestra")]
    [InlineData("Boogie Woogie", "Tommy Dorsey And His Orchestra", "Boogie Woogie", "Tommy Dorsey")]
    [InlineData("Drum Boogie", "Jonathan Stout And His Campus Five", "Drum Boogie", "Jonathan Stout Orchestra")]
    [InlineData("Pasadena Rhumboogie (unreleased ver)", "Joe Lutcher", "Pasadena Rhumboogie", "Joe Lutcher")]
    [InlineData("Sing, Sing, Sing (With a Swing)", "Benny Goodman", "Sing Sing Sing", "Benny Goodman")]
    [InlineData("Jumpin' at the Woodside [Remastered 2009]", "Count Basie", "Jumpin' At The Woodside", "count basie & his orchestra")]
    [InlineData("Tuxedo Junction - Live at the Savoy", "Erskine Hawkins", "Tuxedo Junction", "Erskine Hawkins")]
    [InlineData("Me & You", "Café Society", "Me and You", "Cafe Society")]
    [InlineData("Flying Home", "Lionel Hampton feat. Illinois Jacquet", "Flying Home", "Lionel Hampton")]
    public void Versions_match_with_case_accents_punctuation_and_notes_aside(string title1, string artist1, string title2, string artist2)
    {
        string? one = SongVersions.Key(title1, artist1), two = SongVersions.Key(title2, artist2);
        Assert.NotNull(one);
        Assert.Equal(one, two);
    }

    [Theory]
    [InlineData("Flying Home", "Lionel Hampton", "Flying Home", "Benny Goodman")]        // a cover
    [InlineData("Blues (Part 1)", "Count Basie", "Blues (Part 2)", "Count Basie")]       // another piece
    [InlineData("Blues", "Count Basie", "Blues in Hoss' Flat", "Count Basie")]
    [InlineData("C-Jam Blues", "Duke Ellington", "C Jam", "Duke Ellington")]
    public void Covers_parts_and_other_songs_are_not_versions(string title1, string artist1, string title2, string artist2) =>
        Assert.NotEqual(SongVersions.Key(title1, artist1), SongVersions.Key(title2, artist2));

    [Fact]
    public void A_song_with_no_title_or_artist_has_no_versions_unless_its_file_name_says()
    {
        Assert.Null(SongVersions.Key("Blues", null));
        Assert.Null(SongVersions.Key(null, "Count Basie"));
        Assert.Null(SongVersions.Key("   ", "Count Basie"));
        Assert.Equal(SongVersions.Key("Shiny Stockings", "Count Basie"),
            SongVersions.Key(null, null, "Count Basie - Shiny Stockings.mp3"));
        Assert.NotNull(SongVersions.Key("The Weight", "The Band"));   // a band named Band keeps its name
    }

    private (string A, string B, string C, string Cover) FourSongs()
    {
        string a = _lib.AddMp3("Swing/Basie 1937/Shiny Stockings.mp3", new TestMp3.Tags(Title: "Shiny Stockings", Artist: "Count Basie"));
        string b = _lib.AddMp3("Swing/Basie Live/Shiny Stockings (Live).mp3", new TestMp3.Tags(Title: "Shiny Stockings (Live)", Artist: "Count Basie and His Orchestra"));
        string c = _lib.AddMp3("Swing/Basie Best/Shiny Stockngs.mp3", new TestMp3.Tags(Title: "Shiny Stockngs", Artist: "Count Basie"));   // misspelled
        string cover = _lib.AddMp3("Swing/Ella/Shiny Stockings.mp3", new TestMp3.Tags(Title: "Shiny Stockings", Artist: "Ella Fitzgerald"));
        _lib.AddRootAndScan();
        return (a, b, c, cover);
    }

    private Track Find(string path) => _lib.Database.FindTrack(path)!;

    [Fact]
    public void A_scan_groups_versions_and_leaves_covers_and_misspellings_out()
    {
        var (a, b, c, cover) = FourSongs();

        string key = Find(a).VersionKey!;
        Assert.Equal(key, Find(b).VersionKey);
        Assert.NotEqual(key, Find(c).VersionKey);
        Assert.NotEqual(key, Find(cover).VersionKey);
        Assert.Equal([a, b], _lib.Database.VersionsOf(key).Select(t => t.Path).Order());
        Assert.Equal(key, Assert.Single(_lib.Database.Search("stockings live")).VersionKey);   // searched songs carry it
    }

    [Fact]
    public void The_DJ_joins_a_misspelling_splits_a_version_off_and_undoes_either()
    {
        var (a, b, c, _) = FourSongs();
        var db = _lib.Database;
        string key = Find(a).VersionKey!;

        Assert.Null(db.JoinVersion(c, a));
        Assert.Equal(key, Find(c).VersionKey);
        Assert.Equal(3, db.VersionsOf(key).Count);

        Assert.Null(db.SplitVersion(b));   // it matched: nothing was chosen before
        Assert.DoesNotContain(db.VersionsOf(key), t => t.Path == b);
        Assert.Equal(b, Assert.Single(db.VersionsOf(Find(b).VersionKey!)).Path);

        db.SetVersionChoice(b, null);   // Undo the split
        Assert.Equal(key, Find(b).VersionKey);
        db.SetVersionChoice(c, null);   // Undo the join
        Assert.NotEqual(key, Find(c).VersionKey);
        Assert.Null(db.VersionChoiceOf(c));
    }

    [Fact]
    public void One_version_is_first_and_choices_last_through_tag_edits_scans_and_moves()
    {
        var (a, b, c, _) = FourSongs();
        var db = _lib.Database;
        string key = Find(a).VersionKey!;
        db.JoinVersion(c, a);

        db.SetFirstVersion(b);
        Assert.Equal(b, db.VersionsOf(key)[0].Path);
        db.SetFirstVersion(a);
        Assert.Equal(a, db.VersionsOf(key)[0].Path);
        Assert.False(db.VersionChoiceOf(b)?.First ?? false);   // only one first

        // A tag edit regroups by the new title; a join stays a join.
        db.EditTags([b], new Dictionary<string, string?> { [SongFields.Title] = "Li'l Darlin'" });
        Assert.NotEqual(key, Find(b).VersionKey);
        db.EditTags([c], new Dictionary<string, string?> { [SongFields.Album] = "Best of" });
        Assert.Equal(key, Find(c).VersionKey);

        _lib.Scanner.Scan(db.GetRoots()[0], readAllTags: true);
        Assert.Equal(key, Find(c).VersionKey);
        Assert.Equal(a, db.VersionsOf(key)[0].Path);
    }

    [Fact]
    public void Opening_the_library_fixes_keys_an_older_GZJam_left_behind()
    {
        var (a, b, _, _) = FourSongs();
        string key = Find(a).VersionKey!;
        Execute(_lib.Database.DatabasePath, $"UPDATE tracks SET version_key = NULL; UPDATE tracks SET title = 'Corner Pocket' WHERE path = '{b.Replace("'", "''")}';");

        Assert.Equal(4, _lib.Database.RefreshVersionKeys());
        Assert.Equal(key, Find(a).VersionKey);
        Assert.NotEqual(key, Find(b).VersionKey);
        Assert.Equal(0, _lib.Database.RefreshVersionKeys());
    }

    [Fact]
    public void The_upgrade_gives_every_song_its_key_and_keeps_the_rest()
    {
        string path = Path.Combine(_lib.Directory, "from-1.10.db");
        LibraryDatabase.CreateAsOf(path, upgrades: 37);
        Execute(path, """
            INSERT INTO roots (id, path) VALUES (1, 'C:/music');
            INSERT INTO tracks (root_id, path, folder, file_name, file_size, modified_utc, title, artist)
            VALUES (1, 'C:/music/a.mp3', '', 'a.mp3', 1, 1, 'Shiny Stockings', 'Count Basie'),
                   (1, 'C:/music/b.mp3', '', 'b.mp3', 1, 1, 'Shiny Stockings (Live)', 'Count Basie Orchestra'),
                   (1, 'C:/music/Ella Fitzgerald - Shiny Stockings.mp3', '', 'Ella Fitzgerald - Shiny Stockings.mp3', 1, 1, NULL, NULL);
            INSERT INTO marks (path, rating) VALUES ('C:/music/a.mp3', 1);
            """);
        SqliteConnection.ClearAllPools();

        var db = new LibraryDatabase(path);

        Track a = db.FindTrack("C:/music/a.mp3")!;
        Assert.Equal(Rating.Loved, a.Rating);
        Assert.Equal(2, db.VersionsOf(a.VersionKey!).Count);
        Assert.Equal(SongVersions.Key("Shiny Stockings", "Ella Fitzgerald"),
            db.FindTrack("C:/music/Ella Fitzgerald - Shiny Stockings.mp3")!.VersionKey);
    }

    private static void Execute(string path, string sql)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
