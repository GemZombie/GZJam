using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using GZJam.Library;
using GZJam.Testing;
using Microsoft.Data.Sqlite;
using SkiaSharp;

namespace GZCrate.App.Tests;

/// <summary>
/// Covers (#76): the folder's picture put into each song, a song's cover saved as the folder's
/// picture, and big covers made smaller; every file shown first, only the pictures changed, and
/// Undo putting everything back.
/// </summary>
public sealed class CoverTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-covers-").FullName;
    private readonly string _music;
    private readonly string _databasePath;
    private readonly LibraryDatabase _database;
    private readonly LibraryRoot _root;

    public CoverTests()
    {
        _databasePath = Path.Combine(_folder, "library.db");
        _database = new LibraryDatabase(_databasePath);
        _music = Path.Combine(_folder, "Music");
        Directory.CreateDirectory(_music);
        _root = _database.AddRoot(_music);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>A real JPEG of this size: a gradient, so it doesn't shrink to nothing.</summary>
    private static byte[] Jpeg(int width, int height)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        using var paint = new SKPaint
        {
            Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(width, height), [SKColors.DarkRed, SKColors.Gold], SKShaderTileMode.Clamp),
        };
        surface.Canvas.DrawRect(0, 0, width, height, paint);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 95);
        return data.ToArray();
    }

    private string Mp3(string relative, byte[]? cover = null)
    {
        string path = Path.Combine(_music, relative.Replace('/', Path.DirectorySeparatorChar));
        TestMp3.Write(path, new TestMp3.Tags(Title: Path.GetFileNameWithoutExtension(path)));
        if (cover is not null)
        {
            using var file = TagLib.File.Create(path);
            SongCovers.Put(file, cover);
            file.Save();
        }
        return path;
    }

    private static IReadOnlyList<byte[]> Pictures(string path)
    {
        using var file = TagLib.File.Create(path);
        return SongCovers.Pictures(file).Select(p => p.Data.Data).ToList();
    }

    private List<SongRow> Scanned()
    {
        new LibraryScanner(_database).Scan(_root, cancellationToken: Token);
        return _database.Search(null, cancellationToken: Token).OrderBy(t => t.Path).Select(t => new SongRow(t)).ToList();
    }

    [Fact]
    public void Pictures_are_measured_and_big_ones_made_smaller()
    {
        byte[] big = Jpeg(3000, 2000);
        Assert.Equal((3000, 2000), CoverImages.Size(big));
        byte[] smaller = CoverImages.Shrink(big, 1000)!;
        Assert.Equal((1000, 667), CoverImages.Size(smaller));
        Assert.True(smaller.Length < big.Length);
        Assert.Null(CoverImages.Shrink(smaller, 1000));   // small enough already
        Assert.Null(CoverImages.Size([1, 2, 3]));
        Assert.Null(CoverImages.Shrink([1, 2, 3], 500));
        Assert.Equal("84 KB", CoverImages.Bytes(86_000));
        Assert.Equal("5.1 MB", CoverImages.Bytes(5_350_000));
    }

    [Fact]
    public void The_folders_picture_goes_into_the_songs_without_one_and_comes_out_again()
    {
        byte[] folderPicture = Jpeg(600, 600), own = Jpeg(300, 300);
        string bare = Mp3("Jump/01 Caldonia.mp3"), covered = Mp3("Jump/02 Choo Choo.mp3", own);
        File.WriteAllBytes(Path.Combine(_music, "Jump", "folder.jpg"), folderPicture);
        Mp3("Swing/01 Sing Sing Sing.mp3");   // no picture in its folder
        byte[] bareBefore = File.ReadAllBytes(bare);
        var paths = Scanned().Select(r => r.Path).ToList();

        var plan = CoverJob.Plan(paths, CoverTask.IntoSongs, replace: false, 1000);
        Assert.Equal(
            [
                (CoverOutcome.Changes, "No cover", $"folder.jpg, 600×600, {CoverImages.Bytes(folderPicture.Length)}"),
                (CoverOutcome.AlreadyRight, $"300×300, {CoverImages.Bytes(own.Length)}", "Keeps the cover it has"),
                (CoverOutcome.Stays, "No cover", "Stays: no picture in its folder"),
            ],
            plan.Select(s => (s.Outcome, s.Now, s.WillBe)));
        Assert.Equal(CoverOutcome.Changes, CoverJob.Plan(paths, CoverTask.IntoSongs, replace: true, 1000)[1].Outcome);

        var job = CoverJob.Run(_database, CoverTask.IntoSongs, 1000, plan, stop: Token);
        Assert.Equal(1, job.Changed);
        Assert.Equal([folderPicture], Pictures(bare));
        Assert.Equal([own], Pictures(covered));
        Assert.Equal(CoverOutcome.AlreadyRight, CoverJob.Plan([bare], CoverTask.IntoSongs, replace: true, 1000)[0].Outcome);

        Assert.Empty(job.Undo());
        Assert.Equal(bareBefore, File.ReadAllBytes(bare));
    }

    [Fact]
    public void A_songs_cover_is_saved_as_the_folders_picture_where_there_is_none()
    {
        byte[] cover = Jpeg(500, 500);
        Mp3("Jump/01 Caldonia.mp3");
        Mp3("Jump/02 Choo Choo.mp3", cover);
        Mp3("Swing/01 Sing Sing Sing.mp3", cover);
        File.WriteAllBytes(Path.Combine(_music, "Swing", "cover.jpg"), cover);
        Mp3("Blues/01 Empty Bed.mp3");
        var paths = Scanned().Select(r => r.Path).ToList();

        var plan = CoverJob.Plan(paths, CoverTask.ToFolder, replace: false, 1000);
        Assert.Equal(
            [
                ("folder.jpg", CoverOutcome.Stays, "Stays: no song here has a cover"),
                ("folder.jpg", CoverOutcome.Changes, $"The cover of 02 Choo Choo.mp3, 500×500, {CoverImages.Bytes(cover.Length)}"),
                ("cover.jpg", CoverOutcome.AlreadyRight, "The folder has a picture already"),
            ],
            plan.Select(s => (s.Name, s.Outcome, s.WillBe)));

        var job = CoverJob.Run(_database, CoverTask.ToFolder, 1000, plan, stop: Token);
        string saved = Path.Combine(_music, "Jump", "folder.jpg");
        Assert.Equal(cover, File.ReadAllBytes(saved));
        Assert.Empty(job.Paths);   // no song changed

        Assert.Empty(job.Undo());
        Assert.False(File.Exists(saved));
    }

    [AvaloniaFact]
    public async Task Big_covers_are_made_smaller_through_the_window_and_Undo_puts_them_back()
    {
        byte[] big = Jpeg(2400, 2400), small = Jpeg(400, 400);
        string one = Mp3("Jump/01 Caldonia.mp3", big), two = Mp3("Jump/02 Choo Choo.mp3", big), three = Mp3("Jump/03 Saturday Night.mp3", small);
        byte[] oneBefore = File.ReadAllBytes(one);
        Scanned();
        SqliteConnection.ClearAllPools();

        bool gzjamOpen = true;
        string? summary = null;
        IReadOnlyList<CoverStep>? plan = null;
        var window = new MainWindow(LibraryStatus.Of(_databasePath), () => gzjamOpen);
        window.ShowCovers = covers =>
        {
            Assert.Equal("Covers of 3 songs", covers.Title);
            covers.FindControl<ComboBox>("TaskBox")!.SelectedIndex = (int)CoverTask.Shrink;
            covers.FindControl<ComboBox>("SizeBox")!.SelectedIndex = CoverImages.Sizes.ToList().IndexOf(800);
            summary = covers.FindControl<TextBlock>("SummaryText")!.Text;
            plan = covers.Plan;
            Assert.True(covers.FindControl<StackPanel>("SizeRow")!.IsVisible);
            Assert.False(covers.FindControl<CheckBox>("ReplaceCovers")!.IsVisible);
            covers.Use();
            return Task.FromResult(covers.Result);
        };
        window.Show();
        await window.AlbumsLoaded;
        window.FindControl<ListBox>("AlbumList")!.SelectedIndex = 0;

        await window.CoversAsync();
        Assert.Equal("Close GZJam to change the covers: GZCrate never changes a file GZJam might be playing.", window.FindControl<TextBlock>("StatusText")!.Text);
        gzjamOpen = false;
        window.Fields.Single(f => f.Field == SongFields.Year).Text = "1946";   // looks at GZJam again
        window.Revert();

        await window.CoversAsync();
        Assert.Equal("2 files will change · 1 already right", summary);
        Assert.StartsWith("800×800, ", plan![0].WillBe);
        Assert.Equal("Small enough: 800 pixels or less", plan[2].WillBe);
        Assert.Equal("Made the covers smaller in 2 files.", window.FindControl<TextBlock>("StatusText")!.Text);
        Assert.Equal((800, 800), CoverImages.Size(Pictures(one)[0]));
        Assert.Equal(Pictures(one)[0], Pictures(two)[0]);
        Assert.Equal([small], Pictures(three));
        Assert.True(new FileInfo(one).Length < oneBefore.Length);
        Assert.Equal(new FileInfo(one).Length, _database.FindTrack(one)!.FileSize);   // the library read it again

        await window.UndoAsync();
        Assert.Equal("Put back the covers of 2 files.", window.FindControl<TextBlock>("StatusText")!.Text);
        Assert.Equal(oneBefore, File.ReadAllBytes(one));
        window.Close();
    }
}
