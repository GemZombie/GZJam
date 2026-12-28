namespace GZJam.Library.Tests;

/// <summary>What goes with songs moved or copied, and which folders are removed after (#333).</summary>
public sealed class GoingAlongTests : IDisposable
{
    private readonly string _top = Path.Combine(Path.GetTempPath(), "gzjam-along-" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, string> _albums = [];   // by the song's name; the others don't say

    public GoingAlongTests()
    {
        Directory.CreateDirectory(Path.Combine(_top, "Music"));
        Directory.CreateDirectory(Path.Combine(_top, "To"));
    }

    public void Dispose() => Directory.Delete(_top, recursive: true);

    private string At(string path) => Path.Combine(_top, path.Replace('/', Path.DirectorySeparatorChar));

    private void Put(params string[] paths)
    {
        foreach (string path in paths)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(At(path))!);
            File.WriteAllText(At(path), path);
        }
    }

    /// <summary>Every file and empty folder, from the top.</summary>
    private string Everything(string folder) => string.Join("|", Directory.EnumerateFileSystemEntries(At(folder), "*", SearchOption.AllDirectories)
        .Where(p => File.Exists(p) || !Directory.EnumerateFileSystemEntries(p).Any())
        .Select(p => Path.GetRelativePath(At(folder), p).Replace(Path.DirectorySeparatorChar, '/')).Order(StringComparer.Ordinal));

    private GoingAlong Send(bool move, params (string From, string To)[] songs)
    {
        var steps = songs.Select(s => (At(s.From), At(s.To))).ToList();
        foreach (var (from, to) in steps)
            Transfer(from, to, move);
        return GoingAlong.After(steps, move, (from, to) => Transfer(from, to, move), [At("Music")],
            paths => paths.Select(p => _albums.GetValueOrDefault(Path.GetFileName(p))).ToList());
    }

    private static void Transfer(string from, string to, bool move)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        if (move)
            File.Move(from, to);
        else
            File.Copy(from, to);
    }

    [Fact]
    public void The_last_song_takes_the_covers_and_the_empty_folders_go()
    {
        Put("Music/Basie/April/a.mp3", "Music/Basie/April/Folder.JPG", "Music/Basie/April/cover.png",
            "Music/Basie/April/AlbumArtSmall.jpg", "Music/Basie/April/Thumbs.db", "Music/Basie/April/desktop.ini", "Music/Basie/April/.DS_Store");

        var along = Send(move: true, ("Music/Basie/April/a.mp3", "To/a.mp3"));

        Assert.Equal("AlbumArtSmall.jpg|Folder.JPG|a.mp3|cover.png", Everything("To"));
        Assert.Equal([At("Music/Basie/April"), At("Music/Basie")], along.RemovedFolders);
        Assert.True(along.TookCover);
        Assert.True(Directory.Exists(At("Music")));   // a music folder is never removed, though it's empty now
    }

    [Theory]
    [InlineData("notes.txt")]
    [InlineData("back.jpg")]
    [InlineData("holiday.jpg")]
    [InlineData("setlist.pdf")]
    public void A_file_it_doesnt_recognize_stays_with_its_folder(string file)
    {
        Put("Music/April/a.mp3", "Music/April/cover.jpg", "Music/April/" + file);

        var along = Send(move: true, ("Music/April/a.mp3", "To/a.mp3"));

        Assert.Equal("April/" + file, Everything("Music"));
        Assert.Equal("a.mp3|cover.jpg", Everything("To"));
        Assert.Empty(along.RemovedFolders);
    }

    [Fact]
    public void A_folder_in_it_keeps_a_folder()
    {
        Put("Music/April/a.mp3", "Music/April/Live/b.mp3");
        Send(move: true, ("Music/April/a.mp3", "To/a.mp3"));
        Assert.Equal("April/Live/b.mp3", Everything("Music"));
    }

    [Fact]
    public void Part_of_a_folder_takes_only_whats_named_after_its_songs()
    {
        Put("Music/April/a.mp3", "Music/April/a.lrc", "Music/April/a.mp3.cue", "Music/April/a.jpg", "Music/April/b.mp3", "Music/April/b.lrc", "Music/April/cover.jpg");

        Send(move: true, ("Music/April/a.mp3", "To/a (2).mp3"));

        Assert.Equal("a (2).jpg|a (2).lrc|a (2).mp3|a (2).mp3.cue", Everything("To"));   // numbered with their song
        Assert.Equal("April/b.lrc|April/b.mp3|April/cover.jpg", Everything("Music"));
    }

    [Fact]
    public void Lyrics_stay_for_another_song_of_that_name()
    {
        Put("Music/April/a.mp3", "Music/April/a.flac", "Music/April/a.lrc");
        Send(move: true, ("Music/April/a.mp3", "To/a.mp3"));
        Assert.Equal("April/a.flac|April/a.lrc", Everything("Music"));
    }

    [Fact]
    public void Nothing_there_is_replaced()
    {
        Put("Music/April/a.mp3", "Music/April/cover.jpg", "To/cover.jpg");

        var along = Send(move: true, ("Music/April/a.mp3", "To/a.mp3"));

        Assert.Equal("To/cover.jpg", File.ReadAllText(At("To/cover.jpg")));
        Assert.Equal("April/cover.jpg", Everything("Music"));
        Assert.Empty(along.Files);
    }

    [Theory]
    [InlineData("April", true)]    // the rest of the album, moved earlier
    [InlineData("Other", false)]
    [InlineData(null, false)]      // it doesn't say
    public void A_cover_goes_only_where_it_would_show_on_its_own_album(string? there, bool goes)
    {
        Put("Music/April/a.mp3", "Music/April/cover.jpg", "To/x.mp3");
        _albums["a.mp3"] = "April";
        if (there is not null)
            _albums["x.mp3"] = there;

        var along = Send(move: true, ("Music/April/a.mp3", "To/a.mp3"));

        Assert.Equal(goes, File.Exists(At("To/cover.jpg")));
        Assert.Equal(goes, !Directory.Exists(At("Music/April")));
        Assert.Equal(goes ? [] : [At("Music/April/cover.jpg")], along.CoversLeft);
    }

    [Fact]
    public void A_copy_of_every_song_brings_the_cover_and_removes_nothing()
    {
        Put("Music/April/a.mp3", "Music/April/b.mp3", "Music/April/cover.jpg");

        Send(move: false, ("Music/April/a.mp3", "To/a.mp3"));
        Assert.Equal("a.mp3", Everything("To"));

        File.Delete(At("To/a.mp3"));
        var along = Send(move: false, ("Music/April/a.mp3", "To/a.mp3"), ("Music/April/b.mp3", "To/b.mp3"));
        Assert.Equal("a.mp3|b.mp3|cover.jpg", Everything("To"));
        Assert.Equal("April/a.mp3|April/b.mp3|April/cover.jpg", Everything("Music"));
        Assert.Empty(along.RemovedFolders);
    }

    [Fact]
    public void Undo_puts_back_what_went_with_the_songs_that_came_back()
    {
        Put("Music/April/a.mp3", "Music/April/a.lrc", "Music/April/b.mp3", "Music/April/b.lrc", "Music/April/cover.jpg");
        var along = Send(move: true, ("Music/April/a.mp3", "To/a.mp3"), ("Music/April/b.mp3", "To/b.mp3"));
        Assert.Equal("", Everything("Music"));

        Transfer(At("To/a.mp3"), At("Music/April/a.mp3"), move: true);   // b can't go back
        Assert.Empty(along.Undo((from, to) => Transfer(from, to, move: true)));

        Assert.Equal("April/a.lrc|April/a.mp3|April/cover.jpg", Everything("Music"));
        Assert.Equal("b.lrc|b.mp3", Everything("To"));
    }

    [Fact]
    public void Songs_that_swapped_names_are_still_there_so_the_cover_stays()
    {
        Put("Music/April/a.mp3", "Music/April/b.mp3", "Music/April/c.mp3", "Music/April/cover.jpg");
        Transfer(At("Music/April/c.mp3"), At("To/c.mp3"), move: true);

        var along = GoingAlong.After([(At("Music/April/a.mp3"), At("Music/April/b.mp3")), (At("Music/April/b.mp3"), At("Music/April/a.mp3")),
            (At("Music/April/c.mp3"), At("To/c.mp3"))], true, (from, to) => Transfer(from, to, move: true), [At("Music")], p => p.Select(_ => (string?)null).ToList());

        Assert.Empty(along.Files);
        Assert.Equal("April/a.mp3|April/b.mp3|April/cover.jpg", Everything("Music"));
    }

    [Fact]
    public void A_cover_that_cant_go_stays_and_so_does_its_folder()
    {
        Put("Music/April/a.mp3", "Music/April/cover.jpg");
        Transfer(At("Music/April/a.mp3"), At("To/a.mp3"), move: true);

        var along = GoingAlong.After([(At("Music/April/a.mp3"), At("To/a.mp3"))], true, (_, _) => throw new IOException("in use"), [At("Music")], p => p.Select(_ => (string?)null).ToList());

        Assert.Equal([At("Music/April/cover.jpg")], along.Failed);
        Assert.Equal("April/cover.jpg", Everything("Music"));
    }
}
