namespace GZJam.Library.Tests;

/// <summary>What's in a folder, and what's on a drive (#557): a drive's own path ends in a slash, a folder's doesn't.</summary>
public sealed class FileSourcesTests
{
    /// <summary>"C:\" on Windows, "/" on a Mac and Linux.</summary>
    private static string Drive => Path.GetPathRoot(Path.GetTempPath())!;

    [Fact]
    public void A_drive_holds_everything_on_it()
    {
        string folder = Path.Combine(Drive, "Swing"), song = Path.Combine(folder, "a.mp3");
        Assert.True(FileSources.IsIn(song, Drive));
        Assert.True(FileSources.IsIn(folder, Drive));
        Assert.True(FileSources.IsIn(Drive, Drive));
        Assert.True(LibraryScanner.IsInside(song, Drive));
        Assert.False(LibraryScanner.IsInside(Drive, Drive));
        Assert.False(FileSources.IsIn(Drive, folder));
    }

    [Fact]
    public void A_folder_holds_what_s_in_it_with_or_without_a_slash_and_not_one_named_like_it()
    {
        string swing = Path.Combine(Drive, "Swing"), slashed = swing + Path.DirectorySeparatorChar;
        foreach (string folder in new[] { swing, slashed })
        {
            Assert.True(FileSources.IsIn(Path.Combine(swing, "a.mp3"), folder));
            Assert.True(FileSources.IsIn(slashed, folder));
            Assert.False(FileSources.IsIn(Path.Combine(Drive, "Swing 2", "a.mp3"), folder));
            Assert.False(LibraryScanner.IsInside(slashed, folder));
        }
    }
}
