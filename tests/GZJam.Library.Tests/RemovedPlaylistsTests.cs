using GZJam.Testing;

namespace GZJam.Library.Tests;

/// <summary>Playlists and their folders deleted and put back as they were (#596).</summary>
public sealed class RemovedPlaylistsTests : IDisposable
{
    private readonly TempLibrary _lib = new();

    public void Dispose() => _lib.Dispose();

    private LibraryDatabase Db => _lib.Database;

    private List<string> Songs(long id) => Db.GetPlaylistEntries(id).Select(e => e.Path).ToList();

    private string Path(long? folder) => string.Join(" › ", Db.PlaylistFolderPath(folder));

    [Fact]
    public void A_folder_comes_back_with_its_folders_playlists_searches_and_servers()
    {
        var server = Db.AddServer("synology", "http://synology:4533", "gzjam");
        var setlists = Db.CreatePlaylistFolder("Setlists");
        var year = Db.CreatePlaylistFolder("2026", setlists.Id);
        var friday = Db.CreatePlaylist("Friday", year.Id);
        Db.AddToPlaylist(friday.Id, ["b.mp3", "a.mp3", "b.mp3"]);
        Db.SaveSentPlaylist(friday.Id, server.Id, "r-1");
        var kept = Db.CreatePlaylist("Theirs", setlists.Id);
        Db.SetServerChoices(server.Id, [new ServerChoice(ServerChoiceKind.Playlist, "p-1", "Theirs")]);
        Db.SetServerChoiceSynced(server.Id, Db.GetServerChoices(server.Id).Single(), kept.Id, DateTime.UtcNow);
        var smart = Db.CreateSmartPlaylist("Blues", "genre:blues", "C:/Music/Blues", year.Id);
        var (playlists, folders) = (Db.GetPlaylists(), Db.GetPlaylistFolders());
        Assert.Equal("synology", Db.GetPlaylist(kept.Id)!.FollowsServer);

        var removed = Db.RemovePlaylistFolder(setlists.Id);
        Assert.Equal(new[] { friday.Id, kept.Id, smart.Id }.Order(), removed.Ids.Order());
        Assert.Empty(Db.GetPlaylists());
        Assert.Empty(Db.GetPlaylistFolders());

        Db.PutBack(removed);
        Assert.Equal(playlists, Db.GetPlaylists());
        Assert.Equal(folders, Db.GetPlaylistFolders());
        Assert.Equal(["b.mp3", "a.mp3", "b.mp3"], Songs(friday.Id));
        Assert.Equal("r-1", Db.GetSentPlaylist(friday.Id, server.Id));
    }

    [Fact]
    public void What_was_taken_since_stays_and_it_comes_back_beside_it()
    {
        var folder = Db.CreatePlaylistFolder("Setlists");
        var friday = Db.CreatePlaylist("Friday", folder.Id);
        Db.AddToPlaylist(friday.Id, ["a.mp3"]);
        var playlist = Db.RemovePlaylist(friday.Id);
        var gone = Db.RemovePlaylistFolder(folder.Id);
        var other = Db.CreatePlaylist("Friday");   // at the top, with the number the other had
        Assert.Equal(friday.Id, other.Id);

        Db.PutBack(playlist);   // its folder is gone: at the top
        var back = Db.GetPlaylists().Single(p => p.Id != other.Id);
        Assert.Equal(("Friday 2", null), (back.Name, back.FolderId));
        Assert.Equal(["a.mp3"], Songs(back.Id));
        Assert.Empty(Songs(other.Id));

        Db.PutBack(gone);
        Assert.Equal("Setlists", Path(Db.GetPlaylistFolders().Single().Id));
    }

    [Fact]
    public void Entries_are_put_in_an_order_and_those_not_named_follow()
    {
        var friday = Db.CreatePlaylist("Friday");
        Db.AddToPlaylist(friday.Id, ["a.mp3", "b.mp3", "c.mp3", "d.mp3"]);
        var ids = Db.GetPlaylistEntries(friday.Id).Select(e => e.EntryId).ToList();
        Db.OrderPlaylist(friday.Id, [ids[2], ids[0], 999]);
        Assert.Equal(["c.mp3", "a.mp3", "b.mp3", "d.mp3"], Songs(friday.Id));
    }
}
