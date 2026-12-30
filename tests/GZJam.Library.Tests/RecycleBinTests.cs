using GZJam.Testing;

namespace GZJam.Library.Tests;

/// <summary>The computer's Recycle Bin, for songs deleted from Files (#385).</summary>
public sealed class RecycleBinTests : IDisposable
{
    private readonly string _work = Directory.CreateTempSubdirectory("gzjam-recycle-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_work, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void A_file_goes_to_the_real_bin_and_is_gone_from_its_folder()
    {
        // Only on CI's throwaway machines: here it would fill the DJ's own Recycle Bin.
        Assert.SkipUnless(TestMachine.IsCi, "Puts a file in the computer's real Recycle Bin: CI only.");
        string song = Path.Combine(_work, $"Reject {Guid.NewGuid():N}.mp3");
        File.WriteAllBytes(song, new byte[4096]);
        Assert.True(RecycleBin.CanRecycle(song));

        var recycled = RecycleBin.Recycle(song);

        Assert.False(File.Exists(song));
        Assert.Equal(song, recycled.From);
    }

    [Fact]
    public void A_file_and_a_folder_come_back_out_of_the_real_bin()
    {
        Assert.SkipUnless(TestMachine.IsCi, "Puts files in the computer's real Recycle Bin: CI only.");
        string song = Path.Combine(_work, $"Reject {Guid.NewGuid():N}.mp3"), folder = Path.Combine(_work, $"Album {Guid.NewGuid():N}"), inside = Path.Combine(folder, "in", "a.mp3");
        File.WriteAllBytes(song, new byte[4096]);
        Directory.CreateDirectory(Path.GetDirectoryName(inside)!);
        File.WriteAllText(inside, "a");
        foreach (string path in new[] { song, folder })
        {
            var recycled = RecycleBin.Recycle(path);
            Assert.False(Path.Exists(path));
            RecycleBin.Restore(recycled);
            Assert.True(Path.Exists(path));
            Assert.False(Path.Exists(recycled.Place));
            Assert.False(recycled.Note is { } note && File.Exists(note));
        }
        Assert.Equal(4096, new FileInfo(song).Length);
        Assert.Equal("a", File.ReadAllText(inside));
    }

    [Fact]
    public void The_trash_takes_a_folder_whole_and_gives_it_back_but_never_over_another()
    {
        string trash = Path.Combine(_work, "Trash"), folder = Path.Combine(_work, "Album"), song = Path.Combine(folder, "a.mp3");
        Directory.CreateDirectory(folder);
        File.WriteAllText(song, "a");
        var recycled = RecycleBin.Freedesktop.Recycle(folder, trash, folder);
        Assert.False(Directory.Exists(folder));

        Directory.CreateDirectory(folder);
        Assert.Throws<IOException>(() => RecycleBin.Restore(recycled));
        Directory.Delete(folder);
        RecycleBin.Restore(recycled);
        Assert.Equal("a", File.ReadAllText(song));
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(trash, "info")));
        Assert.Throws<IOException>(() => RecycleBin.Restore(recycled));   // it's back already
    }

    [Fact]
    public void A_file_and_a_folder_in_use_for_a_moment_go_to_the_real_bin_once_they_re_let_go()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows stops a move while a file is open.");
        Assert.SkipUnless(TestMachine.IsCi, "Puts files in the computer's real Recycle Bin: CI only.");
        string song = Path.Combine(_work, $"Reject {Guid.NewGuid():N}.mp3"), folder = Path.Combine(_work, $"Album {Guid.NewGuid():N}"), inside = Path.Combine(folder, "a.mp3");
        File.WriteAllText(song, "a");
        Directory.CreateDirectory(folder);
        File.WriteAllText(inside, "a");
        foreach (var (path, file) in new[] { (song, song), (folder, inside) })
        {
            var letGo = LetGo(file);
            RecycleBin.Recycle(path);
            letGo.Join();
            Assert.False(Path.Exists(path));
        }
    }

    [Fact]
    public void One_in_use_for_a_moment_goes_to_the_trash_and_back_once_it_s_let_go()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows stops a move while a file is open.");
        string trash = Path.Combine(_work, "Trash"), song = Path.Combine(_work, "a.mp3");
        File.WriteAllText(song, "a");
        var letGo = LetGo(song);
        var recycled = RecycleBin.Freedesktop.Recycle(song, trash, song);
        letGo.Join();
        Assert.False(File.Exists(song));
        letGo = LetGo(recycled.Place!);
        RecycleBin.Restore(recycled);
        letGo.Join();
        Assert.Equal("a", File.ReadAllText(song));
    }

    /// <summary>Opens a file as a scanner might, and lets go of it after half a second, on a thread of its own.</summary>
    private static Thread LetGo(string path)
    {
        var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var thread = new Thread(() =>
        {
            Thread.Sleep(500);
            held.Dispose();
        }) { IsBackground = true };
        thread.Start();
        return thread;
    }

    [Fact]
    public void A_file_that_isnt_there_is_said_so()
    {
        Assert.Throws<FileNotFoundException>(() => RecycleBin.Recycle(Path.Combine(_work, "gone.mp3")));
    }

    [Fact]
    public void On_Linux_the_trash_keeps_where_it_was_and_when_so_it_can_be_put_back()
    {
        string trash = Path.Combine(_work, "Trash");
        string folder = Path.Combine(_work, "New music");
        Directory.CreateDirectory(folder);
        string first = Path.Combine(folder, "Sing, Sing, Sing #2.mp3");
        File.WriteAllText(first, "one");

        RecycleBin.Freedesktop.Recycle(first, trash, first.Replace('\\', '/'));

        Assert.False(File.Exists(first));
        Assert.Equal("one", File.ReadAllText(Path.Combine(trash, "files", "Sing, Sing, Sing #2.mp3")));
        string info = File.ReadAllText(Path.Combine(trash, "info", "Sing, Sing, Sing #2.mp3.trashinfo"));
        Assert.StartsWith("[Trash Info]\nPath=", info);
        Assert.Contains("Sing%2C%20Sing%2C%20Sing%20%232.mp3\n", info);   // escaped, its slashes kept
        Assert.Matches(@"DeletionDate=\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\n", info);

        // Another of that name: a name of its own in the trash, the first one kept.
        File.WriteAllText(first, "two");
        RecycleBin.Freedesktop.Recycle(first, trash, first.Replace('\\', '/'));
        Assert.Equal("one", File.ReadAllText(Path.Combine(trash, "files", "Sing, Sing, Sing #2.mp3")));
        Assert.Equal("two", File.ReadAllText(Path.Combine(trash, "files", "Sing, Sing, Sing #2.2.mp3")));
        Assert.True(File.Exists(Path.Combine(trash, "info", "Sing, Sing, Sing #2.2.mp3.trashinfo")));
    }
}
