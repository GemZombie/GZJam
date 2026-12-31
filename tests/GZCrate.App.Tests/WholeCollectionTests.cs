using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using GZJam.Library;
using GZJam.Testing;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>
/// The whole collection at once (#76): every album listed opens as one, the tag panel and the
/// tools work across them all (numbers counted per folder), previews are grouped by album and
/// worked out in the background when they're big, and a job says how far it got and stops
/// between files.
/// </summary>
public sealed class WholeCollectionTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-whole-").FullName;
    private readonly string _music;
    private readonly string _databasePath;
    private readonly LibraryDatabase _database;
    private readonly LibraryRoot _root;

    public WholeCollectionTests()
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

    private string Mp3(string relative, TestMp3.Tags tags)
    {
        string path = Path.Combine(_music, relative.Replace('/', Path.DirectorySeparatorChar));
        TestMp3.Write(path, tags);
        return path;
    }

    private void Scan() => new LibraryScanner(_database).Scan(_root, cancellationToken: Token);

    /// <summary>A compilation with no track numbers (to fix), and a tidy album.</summary>
    private void TwoAlbums()
    {
        Mp3("Jump/Caldonia.mp3", new(Title: "Caldonia", Artist: "Louis Jordan", Album: "Jumpin' Like Mad"));
        Mp3("Jump/Good Rockin' Tonight.mp3", new(Title: "Good Rockin' Tonight", Artist: "Wynonie Harris", Album: "Jumpin' Like Mad"));
        Mp3("Jump/Butcher Pete.mp3", new(Title: "Butcher Pete", Artist: "Roy Brown", Album: "Jumpin' Like Mad"));
        Mp3("Tidy/01 Atomic.mp3", new(Title: "Atomic", Artist: "Count Basie", Album: "Atomic", Track: 1, Year: 1958));
        Mp3("Tidy/02 Kid From Red Bank.mp3", new(Title: "The Kid From Red Bank", Artist: "Count Basie", Album: "Atomic", Track: 2, Year: 1958));
        Scan();
    }

    private MainWindow Window()
    {
        SqliteConnection.ClearAllPools();
        var window = new MainWindow(LibraryStatus.Of(_databasePath), () => false);
        window.Show();
        return window;
    }

    private static string? Text(Window window, string name) => window.FindControl<TextBlock>(name)!.Text;

    [AvaloniaFact]
    public async Task The_whole_collection_opens_every_album_listed_and_the_panel_changes_them_all()
    {
        TwoAlbums();
        var window = Window();
        await window.AlbumsLoaded;
        var whole = window.FindControl<ListBox>("WholeList")!;
        Assert.Equal(new WholeCollection("Whole collection", "2 albums · 5 songs"), Assert.Single(whole.Items));

        whole.SelectedIndex = 0;
        Assert.True(window.WholeOpen);
        Assert.Equal(5, window.Songs.Count);
        Assert.Equal("5 songs, 5 selected", Text(window, "SummaryText"));
        Assert.Equal(SongTools.Keep, window.Fields.Single(f => f.Field == SongFields.Album).Text);

        // What's listed is what's open: only the albums to fix, then all again.
        var onlyToFix = window.FindControl<Avalonia.Controls.Primitives.ToggleButton>("OnlyToFix")!;
        onlyToFix.IsChecked = true;
        Assert.Equal(new WholeCollection("All albums to fix", "1 album · 3 songs"), Assert.Single(whole.Items));
        Assert.Equal(3, window.Songs.Count);
        onlyToFix.IsChecked = false;
        Assert.Equal(5, window.Songs.Count);

        window.Fields.Single(f => f.Field == SongFields.Genre).Text = "Jump blues";
        Assert.All(window.Songs, r => Assert.Equal("Jump blues", r.Genre));
        Assert.Equal("5 songs, 5 selected", Text(window, "SummaryText"));
        Assert.Equal("5 songs changed, not saved", Text(window, "PendingText"));

        window.ShowTrackNumbers = tracks =>
        {
            tracks.Way = NumberWay.InOrder;
            tracks.Use();
            return Task.FromResult(tracks.Result);
        };
        await window.TrackNumbersAsync();
        Assert.Equal(["1", "2", "3", "1", "2"], window.Songs.Select(r => r.TrackNumber));   // each folder from 1
        Assert.Equal("Numbered 5 songs as listed. Not saved yet.", Text(window, "StatusText"));

        await window.SaveAsync();
        Assert.Equal("Saved 5 files.", Text(window, "StatusText"));
        Assert.True(window.WholeOpen);   // still open, the songs as the files say now
        Assert.All(window.Songs, r => Assert.False(r.IsChanged));
        Assert.Equal("Jump blues", _database.FindTrack(Path.Combine(_music, "Tidy", "01 Atomic.mp3"))!.Genre);
        Assert.DoesNotContain("track number", window.AllAlbums.Single(a => a.Name == "Jumpin' Like Mad").ProblemText);

        await window.UndoAsync();
        Assert.Equal("Put back 5 files.", Text(window, "StatusText"));
        Assert.All(window.Songs, r => Assert.Null(r.Genre));

        window.FindControl<ListBox>("AlbumList")!.SelectedIndex = 0;   // one album again
        Assert.False(window.WholeOpen);
        Assert.Null(whole.SelectedItem);
        Assert.Equal(3, window.Songs.Count);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_job_across_the_collection_shows_its_preview_by_album_and_writes_every_album()
    {
        TwoAlbums();
        var window = Window();
        await window.AlbumsLoaded;
        window.FindControl<ListBox>("WholeList")!.SelectedIndex = 0;
        IReadOnlyList<string>? groups = null;
        window.ShowTrackNumbers = tracks =>
        {
            tracks.Way = NumberWay.TwoDigits;
            tracks.FindControl<CheckBox>("OnlyChanges")!.IsChecked = false;   // the tidy album's are already right
            var view = Assert.IsType<DataGridCollectionView>(tracks.FindControl<DataGrid>("Preview")!.ItemsSource);
            groups = view.Groups!.Cast<DataGridCollectionViewGroup>().Select(g => (string)g.Key).ToList();
            tracks.Use();
            return Task.FromResult(tracks.Result);
        };

        await window.TrackNumbersAsync();
        Assert.Equal(["Music / Jump", "Music / Tidy"], groups);
        Assert.Equal("Wrote the track numbers of 3 files.", Text(window, "StatusText"));
        Assert.Equal([1, 2, 3], new[] { "Butcher Pete", "Caldonia", "Good Rockin' Tonight" }
            .Select(t => _database.FindTrack(Path.Combine(_music, "Jump", t + ".mp3"))!.TrackNumber));
        Assert.False(window.FindControl<Button>("StopButton")!.IsVisible);   // only while a job runs
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_big_preview_is_worked_out_in_the_background()
    {
        for (int i = 1; i <= 160; i++)
        {
            Mp3($"Lindy/Song {i}.mp3", new(Title: $"Song {i}"));
            Mp3($"Blues/Song {i}.mp3", new(Title: $"Song {i}"));
        }
        Scan();
        var songs = _database.Search(null, cancellationToken: Token).OrderBy(t => t.Path).Select(t => new SongRow(t)).ToList();
        Assert.True(songs.Count > PlanWork<TrackStep>.AtOnce);

        var window = new TrackNumbersWindow(songs);
        Assert.Equal("320 songs get a new number", Text(window, "SummaryText"));   // no file is read for these: at once
        window.Way = NumberWay.TwoDigits;
        Assert.Equal("Reading 320 files…", Text(window, "SummaryText"));
        Assert.False(window.FindControl<Button>("WriteButton")!.IsEnabled);
        window.Use();   // not yet
        Assert.Null(window.Result);

        await window.Planned;
        Assert.Equal("320 files will change", Text(window, "SummaryText"));
        Assert.True(window.FindControl<Button>("WriteButton")!.IsEnabled);
        Assert.Equal(Enumerable.Range(1, 160), window.Plan.Where(s => s.Path.Contains("Lindy")).Select(s => s.Number!.Value).Order());
    }

    [Fact]
    public void A_job_says_how_far_it_got_and_stops_between_files()
    {
        var paths = Enumerable.Range(1, 3).Select(i => Mp3($"Jump/Song {i}.mp3", new(Title: $"Song {i}"))).ToList();
        Scan();
        using var stop = new CancellationTokenSource();
        var seen = new List<int>();
        var progress = new ToldAtOnce(done =>
        {
            seen.Add(done);
            stop.Cancel();   // Stop pressed while the first file is written
        });

        using var job = TagJob.Run(_database, paths.Select(p => (p, (Func<TagLib.File, bool>)(file =>
        {
            file.Tag.Genres = ["Jump blues"];
            return true;
        }))), progress, stop.Token);

        Assert.True(job.Stopped);
        Assert.Equal([1], seen);
        Assert.Equal(1, job.Changed);
        Assert.Equal("Jump blues", _database.FindTrack(paths[0])!.Genre);
        Assert.Null(_database.FindTrack(paths[1])!.Genre);   // never reached

        Assert.Empty(job.Undo());
        Assert.Null(_database.FindTrack(paths[0])!.Genre);
    }

    [Fact]
    public void A_rename_stopped_before_it_starts_moves_nothing()
    {
        string path = Mp3("Jump/Track01.mp3", new(Title: "Caldonia", Artist: "Louis Jordan", Track: 1));
        Scan();
        var song = new SongRow(_database.FindTrack(path)!);
        var plan = FileRename.Plan("%track% - %title%", [song], _database.GetRoots());
        Assert.True(plan[0].Moves);

        var rename = FileRename.Run(_database, plan, _database.GetRoots(), stop: new CancellationToken(canceled: true));
        Assert.True(rename.Stopped);
        Assert.Empty(rename.Done);
        Assert.True(File.Exists(path));
    }

    /// <summary>Progress told at once, on the job's own thread.</summary>
    private sealed class ToldAtOnce(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }
}
