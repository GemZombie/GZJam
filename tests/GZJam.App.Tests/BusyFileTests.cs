using GZJam.Library;
using GZJam.Testing;

namespace GZJam.App.Tests;

/// <summary>
/// A song file another program has open for a moment (the antivirus scanning it, say) is moved
/// once it lets go, rather than the move failing (#346: reading songs ahead made this likelier).
/// Its tags are written the same way (#504): Write into the files, and GZCrate's saves and jobs.
/// </summary>
public sealed class BusyFileTests
{
    [Fact]
    public void A_file_open_elsewhere_for_a_moment_is_moved_once_it_lets_go()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows stops a move while a file is open.");
        string dir = Directory.CreateTempSubdirectory("gzjam-busy-").FullName;
        string from = Path.Combine(dir, "song.mp3"), to = Path.Combine(dir, "Lindy", "song.mp3");
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.WriteAllBytes(from, new byte[1000]);

        // Open as a scanner might: others may read it, but not move or delete it.
        var held = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read);
        Assert.Throws<IOException>(() => File.Move(from, to));   // as it was
        var letGo = LetGo(held);

        BusyFile.Move(from, to);
        letGo.Join();
        Assert.True(File.Exists(to));
        Assert.False(File.Exists(from));
        Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public void A_file_held_too_long_still_fails_with_why()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows stops a move while a file is open.");
        string dir = Directory.CreateTempSubdirectory("gzjam-busy-").FullName;
        string from = Path.Combine(dir, "song.mp3");
        File.WriteAllBytes(from, new byte[1000]);
        using (new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var e = Assert.Throws<IOException>(() => BusyFile.Delete(from));
            Assert.True(BusyFile.InUse(e));
        }
        Directory.Delete(dir, recursive: true);
    }

    /// <summary>
    /// Lets go of <paramref name="held"/> after half a second, on a thread of its own: a busy test
    /// run can keep a pool thread waiting longer than the two seconds a write waits.
    /// </summary>
    private static Thread LetGo(FileStream held)
    {
        var thread = new Thread(() =>
        {
            Thread.Sleep(500);
            held.Dispose();
        }) { IsBackground = true };
        thread.Start();
        return thread;
    }

    /// <summary>A song held open as a scanner might for half a second, let go on another thread.</summary>
    private static (string Path, Thread LetGo) Held(string name)
    {
        string path = Path.Combine(Directory.CreateTempSubdirectory("gzjam-busy-").FullName, name);
        TestMp3.Write(path, new(Title: "Caldonia"));
        var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        Assert.Throws<IOException>(() => new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read).Dispose());   // as it was
        return (path, LetGo(held));
    }

    [Fact]
    public void A_songs_tags_are_written_once_another_program_lets_go()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows stops a write while a file is open.");
        var (path, letGo) = Held("song.mp3");

        Assert.Null(TagWriter.Write(path, new Dictionary<string, string?> { [SongFields.Title] = "Caldonia (Live)" }));
        letGo.Join();
        Assert.Equal("Caldonia (Live)", TagWriter.ReadFields(path, [SongFields.Title])![SongFields.Title]);
        Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
    }

    [Fact]
    public void GZCrates_careful_write_waits_too()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows stops a write while a file is open.");
        var (path, letGo) = Held("song.mp3");

        var (backup, why) = SafeTagWrite.Make(path, file =>
        {
            file.Tag.Title = "Caldonia (Live)";
            return true;
        });
        letGo.Join();
        Assert.Null(why);
        Assert.NotNull(backup);
        Assert.Equal("Caldonia (Live)", TagWriter.ReadFields(path, [SongFields.Title])![SongFields.Title]);
        Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
    }

    [Fact]
    public void A_song_held_too_long_says_why_its_tags_werent_written()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows stops a write while a file is open.");
        string path = Path.Combine(Directory.CreateTempSubdirectory("gzjam-busy-").FullName, "song.mp3");
        TestMp3.Write(path, new(Title: "Caldonia"));
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Equal("the file couldn't be written (another program may have it open, or its drive can't be written to)",
                TagWriter.Write(path, new Dictionary<string, string?> { [SongFields.Title] = "Caldonia (Live)" }));
        Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
    }
}
