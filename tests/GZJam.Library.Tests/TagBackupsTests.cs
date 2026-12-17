namespace GZJam.Library.Tests;

/// <summary>
/// The backups a GZCrate job keeps for Undo (#76): in memory for an album, on disk past a budget
/// for a whole collection, put back byte for byte either way, and gone with the job.
/// </summary>
public sealed class TagBackupsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzjam-backups-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static readonly byte[] Cover = [0xFF, 0xD8, 0xFF, 0xE0, .. new byte[20_000], 0xFF, 0xD9];

    private string Copy(string name)
    {
        string path = Path.Combine(_folder, name);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Formats", "tone.mp3"), path);
        SafeTagWrite.Make(path, file =>
        {
            SongCovers.Put(file, Cover);
            return true;
        });
        return path;
    }

    private static TagBackup Retitle(string path)
    {
        var (backup, why) = SafeTagWrite.Make(path, file =>
        {
            file.Tag.Title = "Caldonia";
            return true;
        });
        Assert.Null(why);
        return backup!;
    }

    [Fact]
    public void Backups_past_the_budget_go_to_disk_and_still_put_the_files_back()
    {
        string one = Copy("one.mp3"), two = Copy("two.mp3");
        byte[] oneBefore = File.ReadAllBytes(one), twoBefore = File.ReadAllBytes(two);

        using var backups = new TagBackups(inMemory: 30_000);   // room for one cover, not two
        backups.Add(Retitle(one));
        Assert.False(backups.OnDisk);
        backups.Add(Retitle(two));
        Assert.True(backups.OnDisk);
        Assert.Single(Directory.GetFiles(backups.Folder!));   // the second; the first stays in memory
        Assert.StartsWith(TagBackups.Root, backups.Folder);

        Assert.All(backups.All, b => Assert.Null(SafeTagWrite.Restore(b)));
        Assert.Equal(oneBefore, File.ReadAllBytes(one));
        Assert.Equal(twoBefore, File.ReadAllBytes(two));
    }

    [Fact]
    public void Disposed_backups_leave_no_files_and_say_why_they_can_t_put_a_file_back()
    {
        string one = Copy("one.mp3");
        var backups = new TagBackups(inMemory: 0);
        var backup = Retitle(one);
        backups.Add(backup);
        Assert.True(backups.OnDisk);
        string folder = backups.Folder!;

        backups.Dispose();
        Assert.False(Directory.Exists(folder));
        Assert.Equal("its old tags, kept among the temporary files, are gone", SafeTagWrite.Restore(backup));
    }
}
