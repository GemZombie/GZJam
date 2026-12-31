using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using GZJam.Library;
using GZJam.Testing;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>
/// Track numbers in the files (#76): 1 written as 01, songs with none numbered from their file
/// names or their place among them, a number never given twice, every file shown first, and Undo
/// putting the files back.
/// </summary>
public sealed class TrackNumberTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-tracks-").FullName;
    private readonly string _music;
    private readonly string _databasePath;
    private readonly LibraryDatabase _database;
    private readonly LibraryRoot _root;

    public TrackNumberTests()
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

    /// <summary>An MP3 whose track number is this text, as another tagger wrote it ("1", "2/12"), or none.</summary>
    private string Mp3(string relative, string? track = null)
    {
        string path = Path.Combine(_music, relative.Replace('/', Path.DirectorySeparatorChar));
        TestMp3.Write(path, new TestMp3.Tags(Title: Path.GetFileNameWithoutExtension(path)));
        if (track is not null)
        {
            using var file = TagLib.File.Create(path);
            ((TagLib.Id3v2.Tag)file.GetTag(TagLib.TagTypes.Id3v2)).SetTextFrame("TRCK", track);
            file.Save();
        }
        return path;
    }

    private string Flac(string relative, string track)
    {
        string path = Path.Combine(_music, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Formats", "tone.flac"), path);
        using var file = TagLib.File.Create(path);
        ((TagLib.Ogg.XiphComment)file.GetTag(TagLib.TagTypes.Xiph, create: true)).SetField("TRACKNUMBER", track);
        file.Save();
        return path;
    }

    private static string? Trck(string path)
    {
        using var file = TagLib.File.Create(path);
        return ((TagLib.Id3v2.Tag)file.GetTag(TagLib.TagTypes.Id3v2)).GetFrames<TagLib.Id3v2.TextInformationFrame>("TRCK")
            .SelectMany(f => f.Text).FirstOrDefault();
    }

    [Fact]
    public void The_plan_pads_numbers_and_numbers_the_songs_without_one()
    {
        string one = Mp3("Jump/01 - Caldonia.mp3", "1"), two = Mp3("Jump/02 - Choo Choo.mp3", "2/12"),
            three = Mp3("Jump/03 - Beware.mp3", "03"), four = Mp3("Jump/04 - Run Joe.mp3"), bonus = Mp3("Jump/Bonus.mp3"),
            extra = Mp3("Jump/Extra.mp3"), last = Mp3("Jump/Zz Last.mp3", "6"), flac = Flac("Blues/Buzz Me.flac", "7");

        var plan = TrackNumberJob.Plan([one, two, three, four, bonus, extra, last, flac], twoDigits: true, fillIn: true);

        Assert.Equal(new TrackStep(one, StepOutcome.Changes, "1", "01", 1), plan[0]);
        Assert.Equal(new TrackStep(two, StepOutcome.Changes, "2/12", "02/12", 2), plan[1]);
        Assert.Equal(new TrackStep(three, StepOutcome.AlreadyRight, "03", "Already right"), plan[2]);
        Assert.Equal(new TrackStep(four, StepOutcome.Changes, "None", "04", 4), plan[3]);   // from its name
        Assert.Equal(new TrackStep(bonus, StepOutcome.Changes, "None", "05", 5), plan[4]);   // its place by name
        Assert.Equal(new TrackStep(extra, StepOutcome.Stays, "None", "Stays: Zz Last.mp3 is number 6"), plan[5]);
        Assert.Equal(new TrackStep(last, StepOutcome.Changes, "6", "06", 6), plan[6]);
        Assert.Equal(new TrackStep(flac, StepOutcome.Changes, "7", "07", 7), plan[7]);

        var padOnly = TrackNumberJob.Plan([one, bonus], twoDigits: true, fillIn: false);
        Assert.Equal(new TrackStep(bonus, StepOutcome.Stays, "None", "Stays: no number"), padOnly[1]);
        var fillOnly = TrackNumberJob.Plan([one, bonus], twoDigits: false, fillIn: true);
        Assert.Equal(new TrackStep(one, StepOutcome.AlreadyRight, "1", "Has a number"), fillOnly[0]);
        Assert.Equal(new TrackStep(bonus, StepOutcome.Changes, "None", "02", 2), fillOnly[1]);   // second by name of the two
    }

    /// <summary>Every way to number them, seen before it's done, and the files left alone until Save (#588).</summary>
    [AvaloniaFact]
    public void The_window_shows_what_each_way_does()
    {
        Mp3("Jump/03 - Caldonia.mp3", "9"); Mp3("Jump/05 - Beware.mp3", "2"); Mp3("Jump/Saturday Night.mp3"); Mp3("Blues/01 - Buzz Me.mp3", "1");
        new LibraryScanner(_database).Scan(_root, cancellationToken: Token);
        var songs = _database.Search(null, cancellationToken: Token).OrderByDescending(t => t.Path, StringComparer.Ordinal).Select(t => new SongRow(t)).ToList();
        var window = new TrackNumbersWindow(songs, whyNotWrite: "Close GZJam first.");
        string? Summary() => window.FindControl<TextBlock>("SummaryText")!.Text;
        var use = window.FindControl<Button>("WriteButton")!;

        Assert.Equal([("None", "1"), ("2", "Already right"), ("9", "3"), ("1", "Already right")], window.Plan.Select(s => (s.Now, s.WillBe)));   // each folder from 1
        Assert.Equal("2 songs get a new number · 2 already right", Summary());
        Assert.Equal(("Number them", false), (use.Content, window.FindControl<CheckBox>("FillInBox")!.IsVisible));

        window.Way = NumberWay.FromNames;
        Assert.Equal([("None", "Stays: no number in its file name"), ("2", "5"), ("9", "3"), ("1", "Already right")], window.Plan.Select(s => (s.Now, s.WillBe)));
        Assert.Equal("2 songs get a new number · 1 already right · 1 stay", Summary());

        window.Way = NumberWay.TwoDigits;   // into the files, which can't be now
        Assert.Equal(("Close GZJam first.", false, "Write"), (Summary(), use.IsEnabled, use.Content));
        Assert.Empty(window.Plan);
        window.Use();
        Assert.Null(window.Result);

        window.Way = NumberWay.FromNames;
        window.Use();
        Assert.Equal(2, TrackNumberJob.Take(songs, window.Result!.Plan));
        Assert.Equal([null, "5", "3", "1"], songs.Select(s => s.TrackNumber));
    }

    [AvaloniaFact]
    public async Task The_window_writes_the_numbers_and_Undo_puts_the_files_back()
    {
        string one = Mp3("Jump/01 - Caldonia.mp3", "1/3"), two = Mp3("Jump/02 - Choo Choo.mp3", "02/3"), three = Mp3("Jump/Saturday Night.mp3");
        new LibraryScanner(_database).Scan(_root, cancellationToken: Token);
        byte[] oneBefore = File.ReadAllBytes(one);
        SqliteConnection.ClearAllPools();

        bool gzjamOpen = true;
        string? summary = null, title = null;
        var window = new MainWindow(LibraryStatus.Of(_databasePath), () => gzjamOpen);
        window.ShowTrackNumbers = tracks =>
        {
            title = tracks.Title;
            tracks.Way = NumberWay.TwoDigits;
            summary = tracks.FindControl<TextBlock>("SummaryText")!.Text;
            tracks.Use();
            return Task.FromResult(tracks.Result);
        };
        window.Show();
        await window.AlbumsLoaded;
        window.FindControl<ListBox>("AlbumList")!.SelectedIndex = 0;

        // GZJam might be playing one, so the files wait; numbers to save later don't.
        await window.TrackNumbersAsync();
        Assert.Equal("Close GZJam to write into the files: GZCrate never changes a file GZJam might be playing.", summary);
        Assert.Equal(oneBefore, File.ReadAllBytes(one));
        gzjamOpen = false;
        window.Fields.Single(f => f.Field == SongFields.Year).Text = "1946";   // looks at GZJam again
        window.Revert();

        await window.TrackNumbersAsync();
        Assert.Equal("Track numbers of 3 songs", title);
        Assert.Equal("2 files will change · 1 already right", summary);
        Assert.Equal("Wrote the track numbers of 2 files.", window.FindControl<TextBlock>("StatusText")!.Text);
        Assert.Equal(("01/3", "02/3", "03"), (Trck(one), Trck(two), Trck(three)));
        Assert.Equal(3, _database.FindTrack(three)!.TrackNumber);   // the library read it again

        await window.UndoAsync();
        Assert.Equal("Put back the tags of 2 files.", window.FindControl<TextBlock>("StatusText")!.Text);
        Assert.Equal(oneBefore, File.ReadAllBytes(one));
        Assert.Null(Trck(three));
        window.Close();
    }
}
