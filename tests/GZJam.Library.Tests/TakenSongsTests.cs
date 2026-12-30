using GZJam.Testing;
using Microsoft.Data.Sqlite;

namespace GZJam.Library.Tests;

/// <summary>Deleted songs out of the library with all they had, and back (#570).</summary>
public sealed class TakenSongsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzjam-taken-").FullName;
    private readonly LibraryDatabase _database;
    private readonly LibraryRoot _root;
    private readonly string _a, _b;

    public TakenSongsTests()
    {
        _database = new LibraryDatabase(Path.Combine(_folder, "library.db"));
        string music = Directory.CreateDirectory(Path.Combine(_folder, "Music")).FullName;
        _a = Path.Combine(music, "a.mp3");
        _b = Path.Combine(music, "b.mp3");
        TestMp3.Write(_a, new(Title: "Caldonia"));
        TestMp3.Write(_b, new(Title: "Choo Choo"));
        _root = _database.AddRoot(music);
        new LibraryScanner(_database).Scan(_root, cancellationToken: TestContext.Current.CancellationToken);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private List<string> Found(string words) => _database.Search(words, cancellationToken: TestContext.Current.CancellationToken).Select(t => t.Path).ToList();

    [Fact]
    public void Everything_goes_and_everything_comes_back()
    {
        _database.SetRating([_a], Rating.Loved);
        _database.AddLabel([_a], "Lindy");
        _database.SetCues(_a, [new SongCue(1, TimeSpan.FromSeconds(3)), new SongCue(2, TimeSpan.FromSeconds(9))]);
        long list = _database.CreatePlaylist("Slow").Id, gone = _database.CreatePlaylist("Old").Id;
        _database.AddToPlaylist(list, [_b, _a, _b]);
        _database.AddToPlaylist(gone, [_a]);
        Assert.Equal(new GivenToSongs(1, 2, 1, 2), _database.GivenTo([_a, _b]));

        var taken = _database.TakeOut([_a]);
        Assert.Null(_database.FindTrack(_a));
        Assert.Empty(Found("caldonia"));
        Assert.Equal([_b, _b], _database.GetPlaylistEntries(list).Select(e => e.Path));
        Assert.Equal(default, _database.GivenTo([_a]));

        _database.DeletePlaylist(gone);   // meanwhile
        _database.PutBack(taken);
        Assert.Equal([_a], Found("caldonia"));
        Assert.Equal((Rating.Loved, "Caldonia"), (_database.FindTrack(_a)!.Rating, _database.FindTrack(_a)!.Title));
        Assert.Equal(2, _database.GetCues(_a).Count);
        Assert.Equal([_a], Found("label:lindy"));
        Assert.Equal([_b, _a, _b], _database.GetPlaylistEntries(list).Select(e => e.Path));
    }

    [Fact]
    public void What_the_song_was_given_since_is_kept_and_one_still_gone_isn_t_listed()
    {
        _database.SetRating([_a, _b], Rating.Loved);
        var taken = _database.TakeOut([_a, _b]);
        _database.SetRating([_a], Rating.Rejected);
        _database.PutBack(taken, new HashSet<string> { _b });
        Assert.Equal(Rating.Rejected, _database.FindTrack(_a)!.Rating);
        Assert.Null(_database.FindTrack(_b));
        Assert.Equal(1, _database.GivenTo([_b]).Hearts);
    }
}
