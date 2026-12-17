using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using GZJam.Library;
using GZJam.Testing;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>
/// BPM and hearts into the files (#76): GZJam's BPM and hearts written into the songs' tags for
/// other players to see, every file shown first, a file that already says the same left alone,
/// and Undo putting the files back.
/// </summary>
public sealed class GZJamDataTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-data-").FullName;
    private readonly string _music;
    private readonly string _databasePath;
    private readonly LibraryDatabase _database;
    private readonly LibraryRoot _root;

    public GZJamDataTests()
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

    private string Mp3(string relative, string? bpm = null)
    {
        string path = Path.Combine(_music, relative.Replace('/', Path.DirectorySeparatorChar));
        TestMp3.Write(path, new TestMp3.Tags(Title: Path.GetFileNameWithoutExtension(path), Bpm: bpm));
        return path;
    }

    private string Flac(string relative)
    {
        string path = Path.Combine(_music, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Formats", "tone.flac"), path);
        return path;
    }

    private void Scan() => new LibraryScanner(_database).Scan(_root, cancellationToken: Token);

    private Track Song(string path) => _database.FindTrack(path)!;

    private static (double? Bpm, int? Stars) InFile(string path)
    {
        using var file = TagLib.File.Create(path);
        return (TagWriter.Bpm(file), FileRatings.Stars(file));
    }

    [Fact]
    public void The_plan_says_what_each_file_will_say_and_what_stays()
    {
        string loved = Mp3("Jump/01 Caldonia.mp3", bpm: "120"), rejected = Mp3("Jump/02 Choo Choo.mp3"),
            plain = Mp3("Jump/03 Saturday Night.mp3"), same = Mp3("Jump/04 Let the Good Times Roll.mp3", bpm: "138"),
            flac = Flac("Jump/05 Ain't Nobody Here.flac");
        Scan();
        _database.SetManualBpm([loved], 156.5);
        _database.SetRating([loved, same, flac], Rating.Loved);
        _database.SetRating([rejected], Rating.Rejected);
        _database.SetManualBpm([flac], 131.6);
        using (var file = TagLib.File.Create(same))
        {
            FileRatings.Write(file, 4);   // 4 stars is ♥ already
            file.Save();
        }

        var plan = GZJamDataJob.Plan([Song(loved), Song(rejected), Song(plain), Song(same), Song(flac)], bpm: true, hearts: true);

        Assert.Equal(new DataStep(loved, StepOutcome.Changes, "BPM 120 · No rating", "BPM 156.5 · 5 stars", 156.5, 5), plan[0]);
        Assert.Equal(new DataStep(rejected, StepOutcome.Changes, "No BPM · No rating", "No BPM · 1 star", null, 1), plan[1]);
        Assert.Equal(new DataStep(plain, StepOutcome.Stays, "No BPM · No rating", "Stays: no BPM in GZJam yet, no heart in GZJam"), plan[2]);
        Assert.Equal(new DataStep(same, StepOutcome.AlreadyRight, "BPM 138 · 4 stars", "Already right"), plan[3]);
        Assert.Equal(new DataStep(flac, StepOutcome.Changes, "No BPM · No rating", "BPM 132 · 5 stars", 131.6, 5), plan[4]);   // FLAC keeps whole BPMs

        var hearts = GZJamDataJob.Plan([Song(loved)], bpm: false, hearts: true);
        Assert.Equal(new DataStep(loved, StepOutcome.Changes, "No rating", "5 stars", null, 5), hearts[0]);
    }

    [Fact]
    public void Writing_changes_only_the_tags_and_Undo_puts_them_back()
    {
        string loved = Mp3("Jump/01 Caldonia.mp3", bpm: "120"), flac = Flac("Jump/02 Choo Choo.flac");
        Scan();
        _database.SetManualBpm([loved], 156.5);
        _database.SetRating([loved], Rating.Loved);
        _database.SetRating([flac], Rating.Rejected);
        byte[] before = File.ReadAllBytes(loved), flacBefore = File.ReadAllBytes(flac);

        var job = GZJamDataJob.Run(_database, GZJamDataJob.Plan([Song(loved), Song(flac)], bpm: true, hearts: true), stop: Token);

        Assert.Equal(2, job.Changed);
        Assert.Empty(job.NotChanged);
        Assert.Equal((156.5, 5), InFile(loved));
        Assert.Equal((null, 1), InFile(flac));
        Assert.Equal(156.5, Song(loved).TagBpm);   // the library read the file again
        Assert.Equal(new FileInfo(loved).Length, Song(loved).FileSize);

        Assert.Empty(job.Undo());
        Assert.Equal(before, File.ReadAllBytes(loved));
        Assert.Equal(flacBefore, File.ReadAllBytes(flac));
        Assert.Equal(120, Song(loved).TagBpm);
    }

    [AvaloniaFact]
    public async Task The_window_shows_the_plan_and_Undo_puts_the_files_back()
    {
        string one = Mp3("Jump/01 Caldonia.mp3"), two = Mp3("Jump/02 Choo Choo.mp3"), three = Mp3("Jump/03 Saturday Night.mp3");
        Scan();
        _database.SetRating([one, two], Rating.Loved);
        _database.SetManualBpm([one], 145);
        byte[] oneBefore = File.ReadAllBytes(one);
        SqliteConnection.ClearAllPools();

        bool gzjamOpen = true;
        string? summary = null, title = null;
        var window = new MainWindow(LibraryStatus.Of(_databasePath), () => gzjamOpen);
        window.ShowGZJamData = data =>
        {
            title = data.Title;
            data.FindControl<CheckBox>("BpmBox")!.IsChecked = false;
            Assert.Equal("2 files will change · 1 stay (no heart in GZJam)", data.FindControl<TextBlock>("SummaryText")!.Text);
            data.FindControl<CheckBox>("BpmBox")!.IsChecked = true;
            summary = data.FindControl<TextBlock>("SummaryText")!.Text;
            data.Use();
            return Task.FromResult(data.Result);
        };
        window.Show();
        await window.AlbumsLoaded;
        window.FindControl<ListBox>("AlbumList")!.SelectedIndex = 0;

        await window.GZJamDataIntoFilesAsync();
        Assert.Equal("Close GZJam to write into the files: GZCrate never changes a file GZJam might be playing.", window.FindControl<TextBlock>("StatusText")!.Text);
        gzjamOpen = false;
        window.Fields.Single(f => f.Field == SongFields.Year).Text = "1946";   // looks at GZJam again
        window.Revert();

        await window.GZJamDataIntoFilesAsync();
        Assert.Equal("BPM and hearts into 3 files", title);
        Assert.Equal("2 files will change · 1 stay (no BPM in GZJam yet, no heart in GZJam)", summary);
        Assert.Equal("Wrote GZJam's BPM and hearts into 2 files.", window.FindControl<TextBlock>("StatusText")!.Text);
        Assert.Equal((145, 5), InFile(one));
        Assert.Equal((null, 5), InFile(two));
        Assert.Equal((null, null), InFile(three));

        await window.UndoAsync();
        Assert.Equal("Put back the tags of 2 files.", window.FindControl<TextBlock>("StatusText")!.Text);
        Assert.Equal(oneBefore, File.ReadAllBytes(one));
        window.Close();
    }
}
