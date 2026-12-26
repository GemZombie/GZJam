using System.Net;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using GZJam.Library;
using GZJam.Testing;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>Ripping a CD (#41): whole songs, named and tagged, or nothing; never over a file; and its place in the window.</summary>
public sealed class CdRipTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-rip-").FullName;
    private readonly string _music;
    private readonly LibraryDatabase _database;

    public CdRipTests()
    {
        _music = Directory.CreateDirectory(Path.Combine(_folder, "Music")).FullName;
        _database = new LibraryDatabase(Path.Combine(_folder, "library.db"));
        _database.AddRoot(_music);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>The MD5 of the sound a FLAC file was made from, which the file keeps in its header.</summary>
    private static string FlacMd5(string path) => Convert.ToHexString(File.ReadAllBytes(path).AsSpan(26, 16));

    private List<string> Files() => Directory.EnumerateFileSystemEntries(_music, "*", SearchOption.AllDirectories)
        .Select(f => Path.GetRelativePath(_music, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToList();

    private static CdAlbum Album(FakeCd cd, params string[] titles)
    {
        var album = new CdAlbum(cd, cd.Disc!) { Name = "Jumpin': Vol 1", Artist = "Various Artists", Year = "1990", Genre = "Swing" };
        for (int i = 0; i < titles.Length; i++)
            (album.Songs[i].Title, album.Songs[i].Artist) = (titles[i], $"Artist {i + 1}");
        return album;
    }

    private IReadOnlyList<RipStep> Plan(CdAlbum album, RipFormat format = RipFormat.Flac, string pattern = RipSettings.DefaultPattern) =>
        CdRip.Plan(album.Songs.Where(s => s.Rip).Select(s => (s.Track, album.TagsOf(s))).ToList(), _music, pattern, format);

    private CdRip Rip(FakeCd cd, CdAlbum album, RipFormat format = RipFormat.Flac, RipAlbum? files = null, CancellationToken? stop = null) =>
        CdRip.Run(cd, album.Contents, Plan(album, format), format, files ?? new RipAlbum(), stop: stop ?? Token);

    // ───────────── The files ─────────────

    [Fact]
    public void FLAC_is_exactly_what_the_CD_holds_named_and_tagged_with_its_cover()
    {
        var cd = new FakeCd(150, 100);
        var album = Album(cd, "Caldonia", "Café \"Noir\"");
        var rip = Rip(cd, album, files: new RipAlbum(FakeMusicBrainz.Cover, 2, 3));

        Assert.Empty(rip.Failed);
        Assert.Null(rip.GaveUp);
        Assert.Equal(["Various Artists", "Various Artists/Jumpin' - Vol 1", "Various Artists/Jumpin' - Vol 1/01 - Caldonia.flac",
            "Various Artists/Jumpin' - Vol 1/02 - Café 'Noir'.flac", "Various Artists/Jumpin' - Vol 1/folder.jpg"], Files());
        for (int i = 0; i < 2; i++)
            Assert.Equal(FakeCd.Md5Of(album.Songs[i].Track), FlacMd5(rip.Done[i]));
        using var file = TagLib.File.Create(rip.Done[1]);
        Assert.Equal(("Café \"Noir\"", "Artist 2", "Jumpin': Vol 1", "Various Artists", 1990u, 2u, "Swing"),
            (file.Tag.Title, file.Tag.FirstPerformer, file.Tag.Album, file.Tag.FirstAlbumArtist, file.Tag.Year, file.Tag.Track, file.Tag.FirstGenre));
        Assert.Equal((2u, 3u), (file.Tag.Disc, file.Tag.DiscCount));
        Assert.Equal(FakeMusicBrainz.Cover, Assert.Single(file.Tag.Pictures).Data.Data);
        Assert.Equal(100 / 75.0, file.Properties.Duration.TotalSeconds, 0.01);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MP3_has_one_ID3v23_tag_everything_reads(bool v0)
    {
        var format = v0 ? RipFormat.Mp3V0 : RipFormat.Mp3320;
        var cd = new FakeCd(300);
        var rip = Rip(cd, Album(cd, "Caldonia"), format);
        string path = Assert.Single(rip.Done);
        Assert.EndsWith("01 - Caldonia.mp3", path);
        using var file = TagLib.File.Create(path);
        Assert.Equal(TagLib.TagTypes.Id3v2, file.TagTypesOnDisk);
        Assert.Equal(3, ((TagLib.Id3v2.Tag)file.GetTag(TagLib.TagTypes.Id3v2)).Version);
        Assert.Equal("Caldonia", file.Tag.Title);
        Assert.Equal(4, file.Properties.Duration.TotalSeconds, 0.1);
        if (!v0)
            Assert.Equal(320, file.Properties.AudioBitrate);
    }

    [Fact]
    public void A_file_that_is_there_is_left_alone_and_its_song_not_ripped_again()
    {
        var cd = new FakeCd(20, 20);
        var album = Album(cd, "Caldonia", "Caldonia");
        string there = Path.Combine(_music, "01 - Caldonia.flac");
        File.WriteAllText(there, "the DJ's own");
        var plan = Plan(album, pattern: "%track% - %title%");
        Assert.Equal([true, false], plan.Select(p => p.IsThere));
        // One that turns up after the plan stops it too.
        string late = plan[1].To!;
        cd.Reading = (_, _) => File.WriteAllText(late, "just now");
        var rip = CdRip.Run(cd, album.Contents, plan, RipFormat.Flac, new RipAlbum(), stop: Token);
        Assert.Empty(rip.Done);
        Assert.Contains("is there now", rip.GaveUp);
        Assert.Equal(("the DJ's own", "just now"), (File.ReadAllText(there), File.ReadAllText(late)));
        Assert.Equal(2, Files().Count);

        // Two songs of one name, with no number in the pattern.
        Assert.Equal(["Caldonia.flac", "Caldonia (2).flac"], Plan(album, pattern: "%title%").Select(p => Path.GetFileName(p.To)));
    }

    [Fact]
    public void Stopping_leaves_the_songs_done_and_no_half_song_or_empty_folder()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var cd = new FakeCd(40, 200, 40) { Reading = (track, frame) => { if (track == 2 && frame > 0) stop.Cancel(); } };
        var album = Album(cd, "One", "Two", "Three");
        var rip = Rip(cd, album, stop: stop.Token);
        Assert.True(rip.Stopped);
        Assert.Equal("01 - One.flac", Path.GetFileName(Assert.Single(rip.Done)));
        Assert.DoesNotContain(Files(), f => f.EndsWith(".partial"));

        // Again: it goes on with the ones not done.
        cd.Reading = null;
        rip = Rip(cd, album);
        Assert.Equal(["02 - Two.flac", "03 - Three.flac"], rip.Done.Select(Path.GetFileName));

        // Stopped in the first song of a new folder: the folder goes too.
        using var atOnce = CancellationTokenSource.CreateLinkedTokenSource(Token);
        cd.Reading = (_, _) => atOnce.Cancel();
        album.Name = "Another";
        int before = Files().Count;
        Assert.True(Rip(cd, album, stop: atOnce.Token).Stopped);
        Assert.Equal(before, Files().Count);
    }

    [Fact]
    public void The_CD_taken_out_or_swapped_stops_it()
    {
        var cd = new FakeCd(40, 40, 40);
        cd.Reading = (track, _) => { if (track == 2) cd.Disc = null; };
        var album = Album(cd, "One", "Two", "Three");
        var rip = Rip(cd, album);
        Assert.Equal("the CD was taken out", rip.GaveUp);
        Assert.Single(rip.Done);
        Assert.Equal(2, Assert.Single(rip.Failed).Track);   // the third wasn't tried

        cd.Disc = new FakeCd(50, 50).Disc;
        Assert.Equal("another CD is in the drive now", Rip(cd, album).GaveUp);
        Assert.DoesNotContain(Files(), f => f.EndsWith(".partial"));
    }

    [Fact]
    public void A_scratch_is_told_and_a_song_that_is_mostly_scratch_is_not_kept()
    {
        var cd = new FakeCd(100, 100, 100, 100);
        cd.Scratches[1] = (3, 0);
        cd.Scratches[2] = (40, 0);
        cd.Scratches[3] = (0, 30);
        var rip = Rip(cd, Album(cd, "One", "Two", "Three", "Four"));
        Assert.Equal([1, 3, 4], rip.Done.Select(d => int.Parse(Path.GetFileName(d)[..2])));
        Assert.Equal([(1, "a moment couldn't be read, and is silent"), (3, "0.4 seconds was hard to read")], rip.Troubled);
        Assert.Equal(2, Assert.Single(rip.Failed).Track);
        Assert.Null(rip.GaveUp);
    }

    // ───────────── In the window ─────────────

    private async Task<MainWindow> WindowAsync(FakeCd? cd, Func<bool>? gzjamOpen = null, HttpMessageHandler? answers = null)
    {
        TestMp3.Write(Path.Combine(_music, "Basie", "01 - Splanky.mp3"), new(Title: "Splanky", Artist: "Count Basie", Album: "Atomic", Track: 1));
        new LibraryScanner(_database).Scan(_database.GetRoots()[0], cancellationToken: Token);
        var window = new MainWindow(LibraryStatus.Of(_database.DatabasePath), gzjamOpen ?? (() => false),
            new MusicBrainz(new HttpClient(answers ?? new Nothing()), TimeSpan.Zero), cd);
        window.FindControl<CdView>("CdPane")!.SettingsFile = Path.Combine(_folder, "rip.json");
        window.Show();
        await window.AlbumsLoaded;
        await window.CheckDrivesAsync();
        return window;
    }

    /// <summary>MusicBrainz knows nothing.</summary>
    private sealed class Nothing : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    /// <summary>MusicBrainz knows the disc: the first of a set of two.</summary>
    private sealed class Knows(string discId) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri!.ToString();
            Asked.Add(url);
            if (url.StartsWith(MusicBrainz.CoverArt))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(FakeMusicBrainz.Cover) });
            string near = """{"id":"near","title":"Not This One","artist-credit":[{"name":"X"}],"media":[{"position":1,"track-count":2,"tracks":[{"position":1,"title":"A"},{"position":2,"title":"B"}]}]}""";
            string json = $$$"""
                {"id":"{{{discId}}}","releases":[{{{near}}},{"id":"rel-9","title":"Jumpin' Like Mad","date":"1990","country":"GB",
                 "artist-credit":[{"name":"Various Artists"}],"release-group":{"first-release-date":"1990"},
                 "media":[
                  {"position":2,"format":"CD","track-count":2,"discs":[{"id":"{{{discId}}}"}],"tracks":[
                    {"position":1,"title":"Caldonia","artist-credit":[{"name":"Louis Jordan"}],"recording":{"first-release-date":"1945-04"}},
                    {"position":2,"title":"Butcher Pete","artist-credit":[{"name":"Roy Brown"}],"recording":{"first-release-date":"1999"}}]},
                  {"position":1,"format":"CD","track-count":2,"discs":[],"tracks":[]}]}]}
                """;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }

    private static CdView Pane(MainWindow window) => window.FindControl<CdView>("CdPane")!;

    [AvaloniaFact]
    public async Task A_CD_shows_above_the_albums_and_opens_when_clicked_with_its_names_looked_up()
    {
        var cd = new FakeCd(100, 100);
        var answers = new Knows(cd.Disc!.DiscId);
        var window = await WindowAsync(cd, answers: answers);
        Assert.True(window.FindControl<ListBox>("CdList")!.IsVisible);
        Assert.False(Pane(window).IsVisible);   // put in, it never opens by itself
        Assert.Empty(answers.Asked);            // nor asks anyone about it

        await window.OpenCdAsync();
        var pane = Pane(window);
        await pane.Working;
        Assert.True(pane.IsVisible);
        Assert.False(window.FindControl<DataGrid>("SongGrid")!.IsVisible);
        var album = pane.Album!;
        Assert.Equal(("Jumpin' Like Mad (Disc 2)", "Various Artists", "1990"), (album.Name, album.Artist, album.Year));
        Assert.Equal(["Caldonia", "Butcher Pete"], album.Songs.Select(s => s.Title));
        Assert.Equal(["Louis Jordan", "Roy Brown"], album.Songs.Select(s => s.Artist));
        Assert.Equal(["1945", "1990"], album.Songs.Select(s => s.Year));   // its own where it's older
        Assert.Equal(FakeMusicBrainz.Cover, album.Cover);
        Assert.Contains("discid/" + Uri.EscapeDataString(album.Contents.DiscId), answers.Asked[0]);
        album.SongYears = false;
        Assert.Equal(["1990", "1990"], album.Songs.Select(s => s.Year));

        // Looking at an album and coming back keeps what was typed.
        album.Songs[0].Title = "Caldonia!";
        window.OpenWhole();
        Assert.False(pane.IsVisible);
        Assert.True(window.FindControl<DataGrid>("SongGrid")!.IsVisible);
        await window.OpenCdAsync();
        Assert.Equal("Caldonia!", pane.Album!.Songs[0].Title);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Ripping_puts_the_album_in_the_library_and_ejects_and_opens_it()
    {
        var cd = new FakeCd(100, 100);
        var window = await WindowAsync(cd, answers: new Knows(cd.Disc!.DiscId));
        await window.OpenCdAsync();
        await Pane(window).Working;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Rip 2 songs", Pane(window).FindControl<Button>("RipButton")!.Content);
        Pane(window).Rip();
        await window.Working;

        Assert.True(cd.Ejected);
        var album = Assert.Single(window.AllAlbums, a => a.Name == "Jumpin' Like Mad (Disc 2)");
        Assert.Equal(2, album.Songs.Count);
        Assert.Empty(album.Problems);
        Assert.Contains("Ripped 2 songs into", window.FindControl<TextBlock>("StatusText")!.Text);
        await window.CheckDrivesAsync();   // the disc is out
        Assert.False(Pane(window).IsVisible);
        Assert.Equal(["Caldonia", "Butcher Pete"], window.Songs.Select(s => s.Title));
        Assert.Equal(RipSettings.DefaultPattern, RipSettings.Load(Path.Combine(_folder, "rip.json")).Pattern);
        window.Close();
    }

    [AvaloniaFact]
    public async Task How_CDs_were_ripped_last_time_is_remembered()
    {
        var window = await WindowAsync(new FakeCd(100));
        // Read when the first disc is shown, not only when a test points it at a file.
        new RipSettings { Folder = _folder, Pattern = "%artist%/%title%", Format = RipFormat.Mp3V0, Eject = false }.Save(Path.Combine(_folder, "rip.json"));
        await window.OpenCdAsync();
        var pane = Pane(window);
        await pane.Working;
        Assert.Equal(_folder, pane.FindControl<TextBox>("FolderBox")!.Text);
        Assert.Equal("%artist%/%title%", pane.FindControl<TextBox>("PatternBox")!.Text);
        Assert.Contains("V0", (string)pane.FindControl<ComboBox>("FormatBox")!.SelectedItem!);
        Assert.False(pane.FindControl<CheckBox>("EjectCheck")!.IsChecked);
        window.Close();
    }

    [AvaloniaFact]
    public async Task With_GZJam_open_it_waits_and_opening_GZJam_stops_it()
    {
        bool open = true;
        var cd = new FakeCd(100, 100);
        var window = await WindowAsync(cd, () => open, new Knows(cd.Disc!.DiscId));
        await window.OpenCdAsync();
        await Pane(window).Working;
        Dispatcher.UIThread.RunJobs();
        var rip = Pane(window).FindControl<Button>("RipButton")!;
        Assert.False(rip.IsEnabled);
        Assert.Contains("Close GZJam to rip", Pane(window).FindControl<TextBlock>("RipText")!.Text);

        open = false;
        window.Tick();
        Assert.True(rip.IsEnabled);
        cd.Reading = (track, _) =>
        {
            if (track != 2 || open)
                return;
            open = true;
            Dispatcher.UIThread.Invoke(window.Tick);
        };
        Pane(window).Rip();
        await window.Working;
        Assert.Contains("Stopped when GZJam opened", window.FindControl<TextBlock>("StatusText")!.Text);
        Assert.DoesNotContain(Files(), f => f.Contains("Butcher Pete"));
        Assert.Contains(Files(), f => f.EndsWith("01 - Caldonia.flac"));
        Assert.False(cd.Ejected);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_CD_nobody_knows_waits_for_its_titles()
    {
        var cd = new FakeCd(100, 100);
        var window = await WindowAsync(cd);
        await window.OpenCdAsync();
        var pane = Pane(window);
        await pane.Working;
        Dispatcher.UIThread.RunJobs();
        var rip = pane.FindControl<Button>("RipButton")!;
        Assert.False(rip.IsEnabled);
        Assert.Contains("doesn't know this CD", pane.FindControl<TextBlock>("LookupText")!.Text);
        Assert.Contains("can't be named", pane.FindControl<TextBlock>("RipText")!.Text);
        (pane.Album!.Name, pane.Album.Artist) = ("Atomic", "Count Basie");
        pane.Album.Songs[0].Title = "Splanky";
        pane.Album.Songs[1].Rip = false;
        Dispatcher.UIThread.RunJobs();
        Assert.True(rip.IsEnabled);
        Assert.Equal("Rip 1 song", rip.Content);
        Assert.True(pane.FindControl<TextBlock>("HaveText")!.IsVisible);   // Atomic is in the library
        pane.Album.Year = "fifties";
        Dispatcher.UIThread.RunJobs();
        Assert.False(rip.IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public async Task No_CD_says_so()
    {
        var cd = new FakeCd(100) { Disc = null };
        var window = await WindowAsync(cd);
        Assert.False(window.FindControl<ListBox>("CdList")!.IsVisible);
        await window.OpenCdAsync();
        Assert.Contains("No audio CD found", window.FindControl<TextBlock>("StatusText")!.Text);
        window.Close();
    }
}
