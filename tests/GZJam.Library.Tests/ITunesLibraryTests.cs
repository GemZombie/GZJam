using GZJam.Testing;
using Microsoft.Data.Sqlite;

namespace GZJam.Library.Tests;

/// <summary>An iTunes or Music library as a source (#97): its XML file read, and kept in step with GZJam's library.</summary>
public sealed class ITunesLibraryTests : IDisposable
{
    private readonly TempLibrary _lib = new();

    public void Dispose() => _lib.Dispose();

    private Track Find(string path) => _lib.Database.Search(null).Single(t => t.Path == path);

    private ITunesSync Sync(FakeITunes itunes) => _lib.Database.SyncITunes(itunes.Read(), itunes.Save(_lib.Directory), DateTime.UtcNow);

    [Fact]
    public void Its_songs_and_playlists_are_read_but_not_streams_or_iTunes_own_lists()
    {
        var itunes = new FakeITunes { MusicFolder = Path.Combine(_lib.Directory, "iTunes Media") };
        string woodside = Path.Combine(_lib.MusicPath, "Basie", "Jumpin' at the Woodside & more.mp3");
        int w = itunes.Song(woodside, rating: 100, plays: 12, last: new DateTime(2026, 11, 20, 21, 30, 0, DateTimeKind.Utc), bpm: 236);
        int album = itunes.Song(Path.Combine(_lib.MusicPath, "album rated.mp3"), rating: 80, computed: true);
        int stream = itunes.Song("", type: "Remote");
        int old = itunes.Song(Path.Combine(_lib.MusicPath, "old purchase.m4p"), isProtected: true);
        itunes.Playlist("LIB", "Library", extra: "<key>Master</key><true/><key>Visible</key><false/>", songs: [w, album, stream, old]);
        itunes.Playlist("MUSIC", "Music", extra: "<key>Distinguished Kind</key><integer>4</integer>", songs: [w]);
        itunes.Playlist("F1", "Lindy", folder: true);
        itunes.Playlist("P1", "Friday warm-up", parent: "F1", songs: [w, stream, album]);
        itunes.Playlist("S1", "Top rated", smart: true, songs: [w]);

        ITunesLibrary library = itunes.Read();

        Assert.Equal(Path.Combine(_lib.Directory, "iTunes Media"), library.MusicFolder);
        Assert.Equal(3, library.Songs.Count);   // not the stream
        ITunesSong song = library.Songs.Single(s => s.Id == w);
        Assert.Equal(woodside, song.Path);
        Assert.Equal((5, 12, 236), (song.Stars!.Value, song.PlayCount, song.Bpm!.Value));
        Assert.Equal(new DateTime(2026, 11, 20, 21, 30, 0, DateTimeKind.Utc), song.LastPlayedUtc);
        Assert.Equal(DateTimeKind.Utc, song.LastPlayedUtc!.Value.Kind);
        Assert.Null(library.Songs.Single(s => s.Id == album).Stars);   // worked out from the album's: not the DJ's
        Assert.True(library.Songs.Single(s => s.Id == old).Protected);

        Assert.Equal(["Lindy", "Friday warm-up", "Top rated"], library.Playlists.Select(p => p.Name));
        Assert.Equal(ITunesPlaylistKind.Folder, library.Playlists[0].Kind);
        Assert.Equal(("F1", ITunesPlaylistKind.Playlist), (library.Playlists[1].ParentId!, library.Playlists[1].Kind));
        Assert.Equal([w, stream, album], library.Playlists[1].SongIds);
        Assert.Equal(ITunesPlaylistKind.Smart, library.Playlists[2].Kind);
    }

    [Fact]
    public void A_file_with_no_tags_takes_iTunes_names_which_follow_iTunes_and_go_when_its_off()
    {
        string bare = _lib.AddMp3("Swing/4 - Electronic Design.mp3");
        string titled = _lib.AddMp3("Swing/titled.mp3", new TestMp3.Tags(Title: "My Own Title"));
        _lib.AddRootAndScan();
        var itunes = new FakeITunes();
        itunes.Song(bare, name: "Electronic Design", artist: "Basie", album: "Live", genre: "Swing", year: 1957);
        itunes.Song(titled, name: "iTunes' Title", artist: "Webb");
        Sync(itunes);

        Track song = Find(bare);
        Assert.Equal(("Electronic Design", "Basie", "Live", "Swing", 1957), (song.Title, song.Artist, song.Album, song.Genre, song.Year!.Value));
        Assert.False(song.IsTitleFromName);   // not the file name's guess, in italics
        Assert.Equal(("My Own Title", "Webb"), (Find(titled).Title, Find(titled).Artist));   // the file's own tag wins, field by field
        Assert.Single(_lib.Database.Search("basie electronic"), t => t.Path == bare);
        Assert.Single(_lib.Database.Search("artist:basie"), t => t.Path == bare);

        // Changed in iTunes: it follows.
        itunes = new FakeITunes();
        itunes.Song(bare, name: "Electronic Design", artist: "Count Basie");
        itunes.Song(titled, name: "iTunes' Title", artist: "Webb");
        Sync(itunes);
        Assert.Equal(("Count Basie", null), (Find(bare).Artist, Find(bare).Album));

        // The file given a tag of its own, and read again: its own stands.
        TestMp3.Write(bare, new TestMp3.Tags(Title: "Tagged Now"));
        File.SetLastWriteTimeUtc(bare, DateTime.UtcNow.AddMinutes(1));
        _lib.Scanner.Scan(_lib.Database.GetRoots().Single());
        Assert.Equal(("Tagged Now", "Count Basie"), (Find(bare).Title, Find(bare).Artist));
        Sync(itunes);
        Assert.Equal("Tagged Now", Find(bare).Title);

        // Off: its names go, the files' own stay.
        _lib.Database.ForgetITunes();
        Assert.Equal(("Tagged Now", null), (Find(bare).Title, Find(bare).Artist));
        Assert.Equal(("My Own Title", null), (Find(titled).Title, Find(titled).Artist));
    }

    [Fact]
    public void Its_Grouping_and_Comments_fill_in_where_the_file_has_none()
    {
        string bare = _lib.AddMp3("Swing/bare.mp3");
        string commented = _lib.AddMp3("Swing/commented.mp3", new TestMp3.Tags(Title: "Mine", Comment: "my own note"));
        string junk = _lib.AddMp3("Swing/junk.mp3");
        _lib.AddRootAndScan();
        var itunes = new FakeITunes();
        itunes.Song(bare, grouping: "Balboa & Shag", comments: "smooth, 1930s");
        itunes.Song(commented, grouping: "Lindy", comments: "iTunes' note");
        itunes.Song(junk, comments: "iTunPGAP 0");
        Sync(itunes);

        Assert.Equal(("Balboa & Shag", "smooth, 1930s"), (Find(bare).Grouping, Find(bare).Comment));
        Assert.Equal(("Lindy", "my own note"), (Find(commented).Grouping, Find(commented).Comment));   // the file's own wins, field by field
        Assert.Null(Find(junk).Comment);
        Assert.Single(_lib.Database.Search("grouping:balboa"), t => t.Path == bare);
        Assert.Single(_lib.Database.Search("comment:smooth"), t => t.Path == bare);

        // Changed in iTunes: they follow, and one taken out there goes.
        itunes = new FakeITunes();
        itunes.Song(bare, grouping: "Slow Balboa");
        itunes.Song(commented, grouping: "Lindy");
        Sync(itunes);
        Assert.Equal(("Slow Balboa", null), (Find(bare).Grouping, Find(bare).Comment));

        _lib.Database.ForgetITunes();
        Assert.Null(Find(bare).Grouping);
        Assert.Equal((null, "my own note"), (Find(commented).Grouping, Find(commented).Comment));
        Assert.Empty(_lib.Database.Search("grouping:balboa"));
    }

    [Fact]
    public void Saving_a_tag_keeps_what_iTunes_gave_the_others_and_one_the_DJ_emptied_stays_empty()
    {
        string a = _lib.AddMp3("Swing/a.mp3");
        string b = _lib.AddMp3("Swing/b.mp3");
        _lib.AddRootAndScan();
        var itunes = new FakeITunes();
        itunes.Song(a, artist: "Basie", grouping: "Balboa", comments: "smooth");
        itunes.Song(b, grouping: "Shag", comments: "fast");
        Sync(itunes);

        // Written into the file, which is read again.
        var genre = new Dictionary<string, string?> { [SongFields.Genre] = "Swing", [SongFields.Comment] = null };
        Assert.Null(TagWriter.Write(a, genre));
        _lib.Database.EditsWritten(a, genre);
        Assert.Equal(("Swing", "Basie", "Balboa", null), (Find(a).Genre, Find(a).Artist, Find(a).Grouping, Find(a).Comment));
        Assert.Equal([SongFields.Comment], _lib.Database.GetTagEdits(a).Keys);   // or iTunes' would come back
        Assert.Empty(_lib.Database.GetEditsForFile(a));

        // Kept in GZJam's library.
        _lib.Database.EditTags([b], new Dictionary<string, string?> { [SongFields.Comment] = null, [SongFields.Grouping] = "Shag" });

        itunes = new FakeITunes();
        itunes.Song(a, artist: "Basie", grouping: "Balboa", comments: "smooth, 1937");
        itunes.Song(b, grouping: "Collegiate Shag", comments: "fast");
        Sync(itunes);
        Assert.Null(Find(a).Comment);
        Assert.Equal(("Shag", null), (Find(b).Grouping, Find(b).Comment));   // the DJ's, though iTunes said the same before

        // The DJ's edits taken off: iTunes' again.
        _lib.Database.ClearTagEdits([a, b]);
        Assert.Equal("smooth, 1937", Find(a).Comment);
        Assert.Equal(("Collegiate Shag", "fast"), (Find(b).Grouping, Find(b).Comment));
    }

    [Fact]
    public void A_comment_the_file_has_too_stays_when_iTunes_is_turned_off()
    {
        string a = _lib.AddMp3("Swing/a.mp3");
        _lib.AddRootAndScan();
        var itunes = new FakeITunes();
        itunes.Song(a, comments: "smooth");
        Sync(itunes);

        // iTunes writes it into the file as well, and the file is read again.
        TestMp3.Write(a, new TestMp3.Tags(Comment: "smooth"));
        File.SetLastWriteTimeUtc(a, DateTime.UtcNow.AddMinutes(1));
        _lib.Scanner.Scan(_lib.Database.GetRoots().Single());
        Sync(itunes);
        _lib.Database.ForgetITunes();

        Assert.Equal("smooth", Find(a).Comment);
    }

    [Fact]
    public void A_file_that_isnt_an_iTunes_library_says_so()
    {
        Assert.Throws<FormatException>(() => ITunesLibrary.Read(new MemoryStream("<html><body/></html>"u8.ToArray())));
        Assert.Throws<FormatException>(() => ITunesLibrary.Read(new MemoryStream("not xml at all"u8.ToArray())));
    }

    [Theory]
    [InlineData("file://localhost/C:/Users/Sam/Music/iTunes/iTunes%20Media/Music/Count%20Basie/Song%20%231.mp3", @"C:\Users\Sam\Music\iTunes\iTunes Media\Music\Count Basie\Song #1.mp3")]
    [InlineData("file://localhost/D:/Musik/Caf%C3%A9.m4a", @"D:\Musik\Café.m4a")]
    [InlineData("file://nas/music/Swing/a.mp3", @"\\nas\music\Swing\a.mp3")]
    [InlineData("https://example.com/a.mp3", null)]
    public void Addresses_become_paths(string location, string? expected) =>
        Assert.Equal(expected, ITunesLibrary.FilePath(location));

    [Fact]
    public void A_Mac_address_is_a_path_on_the_Mac_only()
    {
        string? path = ITunesLibrary.FilePath("file:///Users/omar/Music/Music/Media.localized/Music/Ella/A%20Tisket.m4a");
        Assert.Equal(OperatingSystem.IsWindows() ? null : "/Users/omar/Music/Music/Media.localized/Music/Ella/A Tisket.m4a", path);
    }

    [Fact]
    public void Stars_give_hearts_and_the_DJs_own_heart_stands()
    {
        string five = _lib.AddMp3("Swing/five.mp3");
        string four = _lib.AddMp3("Swing/four.mp3");
        string three = _lib.AddMp3("Swing/three.mp3");
        string one = _lib.AddMp3("Swing/one.mp3");
        string mine = _lib.AddMp3("Swing/mine.mp3");
        _lib.AddRootAndScan();
        _lib.Database.SetRating([mine], Rating.Rejected);

        var itunes = new FakeITunes();
        itunes.Song(five, rating: 100);
        itunes.Song(four, rating: 80);
        itunes.Song(three, rating: 60);
        itunes.Song(one, rating: 20);
        itunes.Song(mine, rating: 100);
        ITunesSync sync = Sync(itunes);

        Assert.Equal((5, 5, 3), (sync.Songs, sync.InLibrary, sync.Hearts));
        Assert.Equal(Rating.Loved, Find(five).Rating);
        Assert.Equal(Rating.Loved, Find(four).Rating);
        Assert.Equal(Rating.Unrated, Find(three).Rating);
        Assert.Equal(Rating.Rejected, Find(one).Rating);
        Assert.Equal(Rating.Rejected, Find(mine).Rating);   // the DJ's own
        Assert.Single(_lib.Database.Search("rating:yes"), t => t.Path == five);
    }

    [Fact]
    public void Changed_stars_follow_until_the_DJ_changes_the_heart_in_GZJam()
    {
        string a = _lib.AddMp3("Swing/a.mp3");
        string b = _lib.AddMp3("Swing/b.mp3");
        _lib.AddRootAndScan();

        var before = new FakeITunes();
        before.Song(a, rating: 100);
        before.Song(b, rating: 100);
        Sync(before);
        _lib.Database.SetRating([b], Rating.Unrated);   // the DJ takes the heart off

        var after = new FakeITunes();
        after.Song(a, rating: 20);
        after.Song(b, rating: 80);
        Sync(after);

        Assert.Equal(Rating.Rejected, Find(a).Rating);   // followed iTunes
        Assert.Equal(Rating.Unrated, Find(b).Rating);    // the DJ's choice stands
    }

    [Fact]
    public void A_typed_BPM_becomes_the_songs_own_unless_it_has_one()
    {
        string typed = _lib.AddMp3("Swing/typed.mp3");
        string mine = _lib.AddMp3("Swing/mine.mp3");
        _lib.AddRootAndScan();
        _lib.Database.SetManualBpm([mine], 150);

        var itunes = new FakeITunes();
        itunes.Song(typed, bpm: 236);
        itunes.Song(mine, bpm: 140);
        Assert.Equal(1, Sync(itunes).Bpms);
        Assert.Equal((236.0, 150.0), (Find(typed).ManualBpm, Find(mine).ManualBpm));

        var changed = new FakeITunes();
        changed.Song(typed);   // the BPM taken out in iTunes: back to the tag and detection
        changed.Song(mine);
        Sync(changed);
        Assert.Equal((null, 150.0), (Find(typed).ManualBpm, Find(mine).ManualBpm));
    }

    [Fact]
    public void Its_plays_are_added_to_GZJams_but_not_to_History()
    {
        string a = _lib.AddMp3("Swing/a.mp3");
        string b = _lib.AddMp3("Swing/b.mp3");
        string never = _lib.AddMp3("Swing/never.mp3");
        _lib.AddRootAndScan();
        DateTime tonight = DateTime.UtcNow.AddHours(-1);
        DateTime longAgo = DateTime.UtcNow.AddDays(-200);
        PlaySession session = _lib.Database.StartOrContinueSession(tonight, TimeSpan.FromHours(3));
        _lib.Database.AddPlay(session.Id, Find(a), tonight, "1", 0);

        var itunes = new FakeITunes();
        itunes.Song(a, plays: 7, last: longAgo);
        itunes.Song(b, plays: 3, last: DateTime.UtcNow.AddDays(-2));
        itunes.Song(never);
        Sync(itunes);

        Track ta = Find(a), tb = Find(b);
        Assert.Equal(8, ta.PlayCount);
        Assert.Equal(tonight, ta.LastPlayedUtc!.Value, TimeSpan.FromSeconds(1));   // the more recent
        Assert.Equal(3, tb.PlayCount);
        Assert.Null(tb.HistoryLastPlayedUtc);   // "played tonight" goes by History alone
        Assert.Equal(tonight, ta.HistoryLastPlayedUtc!.Value, TimeSpan.FromSeconds(1));
        Assert.Equal((8, 3), (_lib.Database.FindTrack(a)!.PlayCount, _lib.Database.FindTrack(b)!.PlayCount));   // looked up alone too
        Assert.Null(Find(never).LastPlayedUtc);
        Assert.Equal([a, b], _lib.Database.Search("played:7").Select(t => t.Path).Order());
        Assert.Equal([never], _lib.Database.Search("played:never").Select(t => t.Path));
        Assert.Single(_lib.Database.GetPlays(session.Id));
    }

    [Fact]
    public void Its_playlists_become_playlists_in_an_iTunes_folder_and_follow_it()
    {
        string a = _lib.AddMp3("Swing/a.mp3");
        string b = _lib.AddMp3("Swing/b.mp3");
        _lib.AddRootAndScan();
        var db = _lib.Database;
        var itunes = new FakeITunes();
        int sa = itunes.Song(a), sb = itunes.Song(b);
        int stream = itunes.Song("", type: "Remote");
        itunes.Playlist("F", "Lindy", folder: true);
        itunes.Playlist("P", "Friday", parent: "F", songs: [sb, stream, sa]);
        itunes.Playlist("S", "Top rated", smart: true, songs: [sa]);
        Assert.Equal(2, Sync(itunes).Playlists);

        PlaylistFolder top = Assert.Single(db.GetPlaylistFolders(), f => f.ParentId is null);
        Assert.Equal(("iTunes", top.Id), (top.Name, db.GetITunesFolder()!.Value));
        PlaylistFolder lindy = Assert.Single(db.GetPlaylistFolders(), f => f.ParentId == top.Id);
        Assert.Equal("Lindy", lindy.Name);
        PlaylistInfo friday = Assert.Single(db.GetPlaylists(), p => p.Name == "Friday");
        Assert.Equal((lindy.Id, true, "iTunes"), (friday.FolderId!.Value, friday.FollowsITunes, friday.Follows!));
        Assert.Equal([b, a], db.GetPlaylistEntries(friday.Id).Select(e => e.Path));   // the stream can't be played
        Assert.Equal(top.Id, db.GetPlaylists().Single(p => p.Name == "Top rated").FolderId);

        // Renamed, moved out of its folder and changed in iTunes: the same playlist in GZJam.
        var later = new FakeITunes();
        int la = later.Song(a), lb = later.Song(b);
        later.Playlist("P", "Friday night", songs: [la, lb, la]);
        later.Playlist("Q", "Saturday", songs: [lb]);
        Sync(later);

        Assert.Equal(["Friday night", "Saturday"], db.GetPlaylists().Select(p => p.Name));
        PlaylistInfo renamed = db.GetPlaylists().Single(p => p.Name == "Friday night");
        Assert.Equal((friday.Id, top.Id), (renamed.Id, renamed.FolderId!.Value));
        Assert.Equal([a, b, a], db.GetPlaylistEntries(friday.Id).Select(e => e.Path));
        Assert.Equal(["iTunes"], db.GetPlaylistFolders().Select(f => f.Name));   // Lindy went with its last playlist
    }

    [Fact]
    public void An_unchanged_playlist_keeps_its_entries_and_a_DJs_own_playlist_in_its_folder_stays()
    {
        string a = _lib.AddMp3("Swing/a.mp3");
        _lib.AddRootAndScan();
        var db = _lib.Database;
        var itunes = new FakeITunes();
        int sa = itunes.Song(a);
        itunes.Playlist("F", "Lindy", folder: true);
        itunes.Playlist("P", "Friday", parent: "F", songs: [sa]);
        Sync(itunes);
        PlaylistInfo friday = db.GetPlaylists().Single();
        long entry = db.GetPlaylistEntries(friday.Id).Single().EntryId;
        long lindy = friday.FolderId!.Value;
        PlaylistInfo mine = db.CreatePlaylist("My own", lindy);

        Sync(itunes);
        Assert.Equal(entry, db.GetPlaylistEntries(friday.Id).Single().EntryId);

        var gone = new FakeITunes();
        gone.Song(a);
        Sync(gone);
        Assert.Equal(["My own"], db.GetPlaylists().Select(p => p.Name));
        Assert.Equal(lindy, db.GetPlaylists().Single().FolderId);   // its folder stays, now the DJ's
        Assert.False(db.GetPlaylists().Single().FollowsITunes);
        Assert.Equal(mine.Id, db.GetPlaylists().Single().Id);
    }

    [Fact]
    public void Two_playlists_of_the_same_name_both_come_and_the_iTunes_folder_comes_back_if_deleted()
    {
        string a = _lib.AddMp3("Swing/a.mp3");
        _lib.AddRootAndScan();
        var db = _lib.Database;
        db.CreatePlaylistFolder("iTunes");   // the DJ's own folder of that name
        var itunes = new FakeITunes();
        int sa = itunes.Song(a);
        itunes.Playlist("P1", "Friday", songs: [sa]);
        itunes.Playlist("P2", "Friday", songs: [sa, sa]);
        Sync(itunes);

        long folder = db.GetITunesFolder()!.Value;
        Assert.Equal("iTunes 2", db.GetPlaylistFolders().Single(f => f.Id == folder).Name);
        Assert.Equal(["Friday", "Friday 2"], db.GetPlaylists().Where(p => p.FolderId == folder).Select(p => p.Name));

        db.DeletePlaylistFolder(folder);
        Sync(itunes);
        Assert.Equal(2, db.GetPlaylists().Count(p => p.FollowsITunes && p.FolderId == db.GetITunesFolder()));
    }

    [Fact]
    public void Songs_outside_the_music_folders_are_found_by_folder()
    {
        string inside = _lib.AddMp3("Swing/a.mp3");
        _lib.AddRootAndScan();
        string media = Path.Combine(_lib.Directory, "iTunes Media");
        string elsewhere = Path.Combine(_lib.Directory, "Downloads");
        var itunes = new FakeITunes { MusicFolder = media };
        itunes.Song(inside);
        itunes.Song(Path.Combine(media, "Music", "Basie", "Album 1", "a.m4a"));
        itunes.Song(Path.Combine(media, "Music", "Ella", "Album 2", "b.m4a"));
        itunes.Song(Path.Combine(media, "Music", "Ella", "Album 2", "c.m4a"));
        itunes.Song(Path.Combine(elsewhere, "Some Band", "Live", "d.mp3"));
        itunes.Song(Path.Combine(media, "Music", "old.m4p"), isProtected: true);

        ITunesSync sync = Sync(itunes);

        Assert.Equal((6, 1, 1), (sync.Songs, sync.InLibrary, sync.Protected));
        Assert.Equal([Path.Combine(media, "Music"), Path.Combine(elsewhere, "Some Band")], sync.OutsideFolders);
        Assert.True(_lib.Database.IsITunesProtected(Path.Combine(media, "Music", "old.m4p")));
    }

    [Fact]
    public void A_path_spelled_with_other_capitals_is_the_same_song_on_Windows()
    {
        if (!OperatingSystem.IsWindows())
            return;
        string a = _lib.AddMp3("Swing/a.mp3");
        _lib.AddRootAndScan();
        var itunes = new FakeITunes();
        itunes.Song(a.ToUpperInvariant(), rating: 100, plays: 2);

        Assert.Equal(1, Sync(itunes).InLibrary);
        Assert.Equal((Rating.Loved, 2), (Find(a).Rating, Find(a).PlayCount));
    }

    [Fact]
    public void An_accent_spelled_as_a_letter_and_a_mark_is_the_same_song()
    {
        // The Mac may keep "Café" as "Cafe" and a combining accent, while iTunes writes "é".
        string a = _lib.AddMp3("Swing/Café.mp3");
        _lib.AddRootAndScan();
        var itunes = new FakeITunes();
        itunes.Song(a.Normalize(System.Text.NormalizationForm.FormC), rating: 100, plays: 2);

        Assert.Equal(1, Sync(itunes).InLibrary);
        Assert.Equal((Rating.Loved, 2), (Find(a).Rating, Find(a).PlayCount));
    }

    private static MusicAppItem Item(ulong id, string? path, long kind = 2, long location = 1, long rating = 0, bool computed = false,
        long plays = 0, DateTime? last = null, long bpm = 0, bool drm = false, string? title = null, string? artist = null, long year = 0,
        string? grouping = null, string? comments = null) =>
        new(id, location, kind, path, rating, computed, plays, last, bpm, drm, title, artist, Year: year, Grouping: grouping, Comments: comments);

    private static MusicAppPlaylist List(ulong id, string name, ulong? parent = null, long kind = 0, long distinguished = 0,
        bool visible = true, bool master = false, params ulong[] items) =>
        new(id, parent, name, kind, distinguished, visible, master, items);

    [Fact]
    public void The_Music_apps_library_reads_as_its_file_would()
    {
        var played = new DateTime(2026, 11, 20, 21, 30, 0, DateTimeKind.Utc);
        ITunesLibrary library = ITunesLibrary.FromMusicApp("/Users/dj/Music/Music/Media.localized/",
        [
            Item(0xA1, "/Users/dj/Swing/a.mp3", rating: 80, plays: 3, last: played, bpm: 128, title: "Spherical", artist: "Basie", year: 1957,
                grouping: "Balboa", comments: "smooth, late night"),
            Item(0xA2, "/Users/dj/Swing/b.m4a", rating: 40, computed: true),
            Item(0xA3, null, location: 3),                          // Apple Music, not downloaded
            Item(0xA4, "/Users/dj/Movies/film.m4v", kind: 3),       // a movie
            Item(0xA5, "/Users/dj/Old/c.m4p", rating: 20),
        ],
        [
            List(0x1, "Library", master: true, items: [0xA1, 0xA2]),
            List(0x2, "Music", distinguished: 4, items: [0xA1]),
            List(0x3, "Lindy", kind: 3),
            List(0x4, " Friday ", parent: 0x3, items: [0xA2, 0xA3, 0xA1]),
            List(0x5, "Top rated", kind: 1, items: [0xA1]),
            List(0x6, "Hidden", kind: 3, visible: false),
            List(0x7, "Under hidden", parent: 0x6, items: [0xA5]),
        ]);

        Assert.Equal("/Users/dj/Music/Music/Media.localized", library.MusicFolder);
        Assert.Equal(
        [
            new ITunesSong(1, "/Users/dj/Swing/a.mp3", 4, 3, played, 128, false, new ITunesNames("Spherical", "Basie", null, null, 1957, "Balboa", "smooth, late night")),
            new ITunesSong(2, "/Users/dj/Swing/b.m4a", null, 0, null, null, false, new ITunesNames(null, null, null, null, null)),
            new ITunesSong(3, "/Users/dj/Old/c.m4p", 1, 0, null, null, true, new ITunesNames(null, null, null, null, null)),
        ], library.Songs);
        Assert.Equal(["0000000000000003", "0000000000000004", "0000000000000005", "0000000000000007"], library.Playlists.Select(p => p.Id));
        ITunesPlaylist friday = library.Playlists[1];
        Assert.Equal(("Friday", "0000000000000003", ITunesPlaylistKind.Playlist), (friday.Name, friday.ParentId, friday.Kind));
        Assert.Equal([2, 1], friday.SongIds);   // the stream has no file
        Assert.Equal(ITunesPlaylistKind.Folder, library.Playlists[0].Kind);
        Assert.Equal(ITunesPlaylistKind.Smart, library.Playlists[2].Kind);
        Assert.Null(library.Playlists[3].ParentId);   // its folder is hidden: at the top
    }

    [Fact]
    public void A_playlist_read_from_the_file_and_then_from_the_Music_app_stays_the_same_playlist()
    {
        string a = _lib.AddMp3("Swing/a.mp3");
        string b = _lib.AddMp3("Swing/b.mp3");
        _lib.AddRootAndScan();
        var db = _lib.Database;
        var itunes = new FakeITunes();
        int sa = itunes.Song(a), sb = itunes.Song(b);
        itunes.Playlist("00000000000000AB", "Friday", songs: [sa]);
        Sync(itunes);
        PlaylistInfo friday = Assert.Single(db.GetPlaylists());

        ITunesLibrary music = ITunesLibrary.FromMusicApp(null, [Item(1, a), Item(2, b, rating: 100)], [List(0xAB, "Friday", items: [1, 2])]);
        db.SyncITunes(music, "music-app:", 10, DateTime.UtcNow, DateTime.UtcNow);

        PlaylistInfo after = Assert.Single(db.GetPlaylists());
        Assert.Equal(friday.Id, after.Id);
        Assert.Equal([a, b], db.GetPlaylistEntries(after.Id).Select(e => e.Path));
        Assert.Equal(Rating.Loved, Find(b).Rating);
        Assert.Equal("music-app:", db.GetITunesStamp()!.File);
    }

    [Fact]
    public void On_a_Mac_the_framework_has_all_that_GZJam_reads()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        Assert.Empty(MusicApp.MissingSelectors());
    }

    [Fact]
    public void The_Music_app_isnt_there_off_a_Mac()
    {
        if (OperatingSystem.IsMacOS())
            return;
        Assert.False(MusicApp.IsAvailable);
        using var music = new MusicApp();
        Assert.Throws<InvalidOperationException>(music.Read);
    }

    [Fact]
    public void Songs_in_the_Media_folders_Music_folder_offer_that_folder_and_its_name_drops_localized()
    {
        string media = Path.Combine("x", "Music", "Media.localized");
        string song = Path.Combine(media, "Music", "Unknown Artist", "Unknown Album", "a.wav");
        string podcast = Path.Combine(media, "Podcasts", "Show", "b.mp3");

        Assert.Equal([Path.Combine(media, "Music")], LibraryDatabase.OutermostFolders([song, song], media, StringComparer.Ordinal));
        Assert.Equal([media], LibraryDatabase.OutermostFolders([song, podcast], media, StringComparer.Ordinal));   // a podcast too: all of it
        Assert.Equal("Media", FolderTree.Shown("Media.localized"));
        Assert.Equal("Media", new LibraryRoot(1, media).Name);
        Assert.Equal(".localized", FolderTree.Shown(".localized"));
    }

    [Fact]
    public void Turning_it_off_keeps_the_hearts_and_BPMs_it_gave()
    {
        string a = _lib.AddMp3("Swing/a.mp3");
        _lib.AddRootAndScan();
        var itunes = new FakeITunes();
        int id = itunes.Song(a, rating: 100, plays: 4, bpm: 180);
        itunes.Playlist("F", "Lindy", folder: true);
        itunes.Playlist("P", "Friday", parent: "F", songs: [id]);
        Sync(itunes);
        Assert.NotNull(_lib.Database.GetITunesStamp());
        PlaylistInfo mine = _lib.Database.CreatePlaylist("My own");

        _lib.Database.ForgetITunes();

        Track t = Find(a);
        Assert.Equal((Rating.Loved, 180.0, 0), (t.Rating, t.ManualBpm, t.PlayCount));
        Assert.Equal([mine.Id], _lib.Database.GetPlaylists().Select(p => p.Id));
        Assert.Empty(_lib.Database.GetPlaylistFolders());
        Assert.Null(_lib.Database.GetITunesStamp());
        Assert.Null(_lib.Database.GetITunesFolder());
    }

    [Fact]
    public void The_file_read_is_remembered_to_tell_when_it_changes()
    {
        var itunes = new FakeITunes();
        FileInfo file = itunes.Save(_lib.Directory);
        DateTime now = new(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);
        _lib.Database.SyncITunes(itunes.Read(), file, now);

        ITunesLibraryStamp stamp = _lib.Database.GetITunesStamp()!;
        Assert.Equal((file.FullName, file.Length, file.LastWriteTimeUtc, now), (stamp.File, stamp.FileSize, stamp.ModifiedUtc, stamp.ReadUtc));
    }

    [Fact]
    public void A_library_from_before_reads_and_takes_an_iTunes_library()
    {
        string path = Path.Combine(_lib.Directory, "from-1.11.db");
        LibraryDatabase.CreateAsOf(path, upgrades: 38);
        SqliteConnection.ClearAllPools();

        var db = new LibraryDatabase(path);

        Assert.Null(db.GetITunesFolder());
        Assert.Null(db.GetITunesStamp());
    }

    [Fact]
    public void An_iTunes_library_read_before_Grouping_and_Comments_were_kept_is_read_again()
    {
        string path = Path.Combine(_lib.Directory, "from-beta.3.db");
        LibraryDatabase.CreateAsOf(path, upgrades: 41);
        var read = new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc);
        using (var c = new SqliteConnection($"Data Source={path}"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"INSERT INTO itunes_library (id, file, file_size, modified_utc, read_utc) VALUES (1, 'x.xml', 10, {read.Ticks}, {read.Ticks});";
            cmd.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();

        ITunesLibraryStamp stamp = new LibraryDatabase(path).GetITunesStamp()!;

        Assert.Equal(("x.xml", 10, read), (stamp.File, stamp.FileSize, stamp.ReadUtc));
        Assert.NotEqual(read, stamp.ModifiedUtc);   // so it looks changed at the next start
    }
}
