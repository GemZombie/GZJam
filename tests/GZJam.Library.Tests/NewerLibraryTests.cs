using Microsoft.Data.Sqlite;

namespace GZJam.Library.Tests;

/// <summary>A library a newer GZJam has upgraded: opened if it says this one can read it, else refused, untouched.</summary>
public sealed class NewerLibraryTests : IDisposable
{
    private readonly TempLibrary _lib = new();

    public void Dispose() => _lib.Dispose();

    /// <summary>A library as a newer GZJam would leave it: upgrade <paramref name="version"/>, readable from <paramref name="oldestReader"/>.</summary>
    private string NewerLibrary(long version, long? oldestReader)
    {
        string path = Path.Combine(_lib.Directory, $"newer-{version}-{oldestReader}.db");
        _ = new LibraryDatabase(path);   // as this GZJam makes it
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = oldestReader is { } oldest
                ? $"PRAGMA user_version = {version}; UPDATE schema_compat SET oldest_reader = {oldest}; CREATE TABLE from_the_future (x);"
                : $"PRAGMA user_version = {version}; DROP TABLE schema_compat;";
            cmd.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();
        return path;
    }

    private static long UserVersion(string path)
    {
        using var c = new SqliteConnection($"Data Source={path};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA user_version;";
        return (long)cmd.ExecuteScalar()!;
    }

    [Fact]
    public void Writes_dont_wait_for_the_disk_and_the_journal_keeps_the_library_whole()
    {
        // #362: WAL with synchronous NORMAL (1), not FULL (2): a write no longer waits for a flush.
        Assert.Equal("wal", _lib.Database.Pragma("journal_mode"));
        Assert.Equal(1L, _lib.Database.Pragma("synchronous"));
    }

    [Fact]
    public void One_whose_newer_upgrades_only_added_things_opens_as_it_is()
    {
        string path = NewerLibrary(version: 999, oldestReader: 19);
        Assert.Null(LibraryDatabase.CheckCanOpen(path));

        var db = new LibraryDatabase(path);
        db.AddRoot(_lib.MusicPath);
        Assert.Single(db.GetRoots());           // and it works
        SqliteConnection.ClearAllPools();
        Assert.Equal(999, UserVersion(path));   // not "upgraded" back down
    }

    [Theory]
    [InlineData(1000L)]  // the newer GZJam said only it, or newer, can read it (far ahead: never this version)
    [InlineData(null)]   // or said nothing
    public void One_this_version_cant_read_is_refused_and_left_alone(long? oldestReader)
    {
        string path = NewerLibrary(version: 1000, oldestReader);
        byte[] before = File.ReadAllBytes(path);

        var reason = LibraryDatabase.CheckCanOpen(path);
        Assert.NotNull(reason);
        Assert.Equal(1000, reason.Version);
        var thrown = Assert.Throws<LibraryTooNewException>(() => new LibraryDatabase(path));
        Assert.Equal(reason.Known, thrown.Known);
        SqliteConnection.ClearAllPools();
        Assert.Equal(1000, UserVersion(path));
    }

    [Fact]
    public void A_library_that_isnt_there_yet_or_is_current_can_be_opened()
    {
        Assert.Null(LibraryDatabase.CheckCanOpen(Path.Combine(_lib.Directory, "none.db")));
        Assert.Null(LibraryDatabase.CheckCanOpen(_lib.Database.DatabasePath));
    }

    [Fact]
    public void GZCrate_works_only_on_a_library_at_exactly_this_version()
    {
        // #76: a newer library is never GZCrate's, even one GZJam itself could still read, and an
        // older one is GZJam's to upgrade first.
        Assert.Equal(LibraryVersionMatch.Missing, LibraryDatabase.CompareVersion(Path.Combine(_lib.Directory, "none.db")));
        Assert.Equal(LibraryVersionMatch.Same, LibraryDatabase.CompareVersion(_lib.Database.DatabasePath));
        Assert.Equal(LibraryVersionMatch.Newer, LibraryDatabase.CompareVersion(NewerLibrary(version: 1000, oldestReader: 19)));

        string older = Path.Combine(_lib.Directory, "older.db");
        LibraryDatabase.CreateAsOf(older, 30);
        SqliteConnection.ClearAllPools();
        Assert.Equal(LibraryVersionMatch.Older, LibraryDatabase.CompareVersion(older));
        SqliteConnection.ClearAllPools();
        Assert.Equal(30, UserVersion(older));   // looked at, not upgraded
    }
}
