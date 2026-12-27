using GZJam.Testing;

namespace GZJam.Library.Tests;

/// <summary>Songs whose files are gone, and what GZJam keeps for a song given to the file it is now (#490).</summary>
public sealed class JoinSongsTests : IDisposable
{
    private readonly TempLibrary _library = new();
    private LibraryDatabase Database => _library.Database;

    public void Dispose() => _library.Dispose();

    private void Play(string path, string title) =>
        Database.AddPlay(Database.StartOrContinueSession(DateTime.UtcNow, TimeSpan.FromHours(1)).Id,
            new Track { Path = path, Folder = "", FileName = Path.GetFileName(path), Title = title, Artist = "Count Basie" }, DateTime.UtcNow, "1", 0, TimeSpan.FromMinutes(3));

    [Fact]
    public void A_song_with_something_kept_and_not_in_the_library_is_listed_with_what_was_known_of_it()
    {
        string here = _library.AddMp3("here.mp3", new(Title: "Here"));
        _library.AddRootAndScan();
        string gone = Path.Combine(_library.MusicPath, "gone.mp3"), played = Path.Combine(_library.MusicPath, "played.mp3");
        Database.SetRating([here, gone], Rating.Loved);
        Database.SetCues(gone, [new SongCue(1, TimeSpan.FromSeconds(5))]);
        var a = Database.CreatePlaylist("Friday");
        var b = Database.CreatePlaylist("Saturday");
        Database.AddToPlaylist(a.Id, [gone, gone]);
        Database.AddToPlaylist(b.Id, [gone]);
        Play(gone, "Shiny Stockings");
        Play(played, "Splanky");

        var lost = Database.GetSongsNotInLibrary();
        Assert.Equal([gone, played], lost.Select(s => s.Path));
        Assert.Equal((Rating.Loved, true, 2, 1), (lost[0].Rating, lost[0].HasMore, lost[0].Playlists, lost[0].Plays));
        Assert.Equal(("Shiny Stockings", "Count Basie", TimeSpan.FromMinutes(3)), (lost[0].Title, lost[0].Artist, lost[0].Length));
        Assert.True(lost[0].IsMissed);
        Assert.False(lost[1].IsMissed);
    }

    [Fact]
    public void A_song_keeps_its_own_marks_and_takes_the_ones_it_hasn_t_got_and_parting_puts_all_back()
    {
        string keep = _library.AddMp3("keep.mp3", new(Title: "Keep")), copy = _library.AddMp3("copy.mp3", new(Title: "Copy"));
        _library.AddRootAndScan();
        Database.SetRating([keep], Rating.Loved);
        Database.SetRating([copy], Rating.Rejected);
        Database.SetEnergy([copy], Energy.High);
        Database.SetCues(keep, [new SongCue(1, TimeSpan.FromSeconds(1))]);
        Database.SetCues(copy, [new SongCue(1, TimeSpan.FromSeconds(9)), new SongCue(2, TimeSpan.FromSeconds(10))]);
        Database.AddLabel([keep], "Opener");
        Database.AddLabel([copy], "Opener");
        Database.AddLabel([copy], "Late");
        Database.EditTags([copy], new Dictionary<string, string?> { [SongFields.Genre] = "Swing" });
        var list = Database.CreatePlaylist("Friday");
        Database.AddToPlaylist(list.Id, [copy, keep]);
        Play(copy, "Copy");

        var joined = Database.JoinSongs([(copy, keep)]);
        Assert.Equal((Rating.Loved, Energy.High), Database.GetMarks(keep));
        Assert.Equal((Rating.Unrated, Energy.Unset), Database.GetMarks(copy));
        Assert.Equal(1, Assert.Single(Database.GetCues(keep)).Number);   // its own, none of the other's mixed in
        Assert.Equal(["Late", "Opener"], Database.FindTrack(keep)!.Labels.Order());
        Assert.Equal("Swing", Database.FindTrack(keep)!.Genre);
        Assert.Equal([keep, keep], Database.GetPlaylistEntries(list.Id).Select(t => t.Path));
        Assert.Equal(keep, Assert.Single(Database.GetPlays(Database.GetSessions()[0].Id)).Path);

        Play(keep, "Keep");   // since then: it stays
        Database.PartSongs(joined);
        Assert.Equal((Rating.Loved, Energy.Unset), Database.GetMarks(keep));
        Assert.Equal((Rating.Rejected, Energy.High), Database.GetMarks(copy));
        Assert.Equal(2, Database.GetCues(copy).Count);
        Assert.Equal(["Opener"], Database.FindTrack(keep)!.Labels);
        Assert.Equal(["Late", "Opener"], Database.FindTrack(copy)!.Labels.Order());
        Assert.NotEqual("Swing", Database.FindTrack(keep)!.Genre);
        Assert.Equal("Swing", Database.FindTrack(copy)!.Genre);
        Assert.Equal([copy, keep], Database.GetPlaylistEntries(list.Id).Select(t => t.Path));
        Assert.Equal([copy, keep], Database.GetPlays(Database.GetSessions()[0].Id).Select(p => p.Path).Order());
    }

    [Fact]
    public void Two_songs_joined_to_one_part_again()
    {
        string keep = _library.AddMp3("keep.mp3");
        _library.AddRootAndScan();
        string one = Path.Combine(_library.MusicPath, "one.mp3"), two = Path.Combine(_library.MusicPath, "two.mp3");
        Database.SetRating([one], Rating.Loved);
        Database.SetEnergy([two], Energy.Low);
        var joined = Database.JoinSongs([(one, keep), (two, keep)]);
        Assert.Equal((Rating.Loved, Energy.Low), Database.GetMarks(keep));
        Assert.Empty(Database.GetSongsNotInLibrary());
        Database.PartSongs(joined);
        Assert.Equal((Rating.Unrated, Energy.Unset), Database.GetMarks(keep));
        Assert.Equal((Rating.Loved, Energy.Unset), Database.GetMarks(one));
        Assert.Equal((Rating.Unrated, Energy.Low), Database.GetMarks(two));
    }
}
