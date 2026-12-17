using System.Net;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using GZJam.Library;
using GZJam.Testing;
using Microsoft.Data.Sqlite;

namespace GZCrate.App.Tests;

/// <summary>MusicBrainz answers as its web service does, without the internet.</summary>
internal sealed class FakeMusicBrainz : HttpMessageHandler
{
    public List<string> Asked { get; } = [];
    public int BusyFirst { get; set; }

    public const string SearchJson = """
        {"created":"2026-12-13T00:00:00Z","count":2,"offset":0,"releases":[
          {"id":"rel-1","score":100,"title":"Jumpin' Like Mad","date":"1990-05","country":"GB",
           "artist-credit":[{"name":"Various Artists","artist":{"id":"va","name":"Various Artists"}}],
           "release-group":{"id":"rg-1","first-release-date":"1990-05"},
           "track-count":3,"media":[{"format":"CD","track-count":3}]},
          {"id":"rel-2","score":90,"title":"Jumpin' Like Mad","date":"2004","country":"US",
           "artist-credit":[{"name":"Various Artists"}],
           "track-count":40,"media":[{"format":"CD","track-count":20},{"format":"CD","track-count":20}]}
        ]}
        """;

    public const string ReleaseJson = """
        {"id":"rel-1","title":"Jumpin' Like Mad",
         "artist-credit":[{"name":"Various Artists","joinphrase":""}],
         "release-group":{"id":"rg-1","first-release-date":"1952"},
         "media":[{"position":1,"format":"CD","tracks":[
           {"position":1,"number":"1","title":"Good Rockin' Tonight","artist-credit":[{"name":"Wynonie Harris"}],
            "recording":{"id":"rec-1","title":"Good Rockin' Tonight","first-release-date":"1948-06"}},
           {"position":2,"number":"2","title":"Caldonia (Boogie Woogie)","artist-credit":[{"name":"Louis Jordan","joinphrase":" and His "},{"name":"Tympany Five"}],
            "recording":{"id":"rec-2","title":"Caldonia","first-release-date":"1945-04"}},
           {"position":3,"number":"3","title":"The Butcher Pete, Part 1","artist-credit":[{"name":"Roy Brown"}],
            "recording":{"id":"rec-3","title":"Butcher Pete, Part 1","first-release-date":"1952"}}
         ]}]}
        """;

    /// <summary>A real (tiny) JPEG, as the Cover Art Archive sends.</summary>
    public static readonly byte[] Cover = Jpeg();

    private static byte[] Jpeg()
    {
        using var bitmap = new SkiaSharp.SKBitmap(8, 8);
        bitmap.Erase(new SkiaSharp.SKColor(0xC0, 0x40, 0x20));
        using var data = SkiaSharp.SKImage.FromBitmap(bitmap).Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 80);
        return data.ToArray();
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string url = request.RequestUri!.ToString();
        Asked.Add(url);
        if (BusyFirst > 0)
        {
            BusyFirst--;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        }
        HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        return Task.FromResult(
            url.StartsWith(MusicBrainz.Api + "release?") ? Json(SearchJson)
            : url.StartsWith(MusicBrainz.Api + "release/rel-1") ? Json(ReleaseJson)
            : url == MusicBrainz.CoverArt + "rel-1/front-500" ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Cover) }
            : new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}

/// <summary>Looking an album up in MusicBrainz (#76): the releases, their songs matched by title, and the cover.</summary>
public sealed class MusicBrainzTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gzcrate-mb-").FullName;
    private readonly FakeMusicBrainz _web = new();
    private readonly MusicBrainz _musicBrainz;

    public MusicBrainzTests() => _musicBrainz = new MusicBrainz(new HttpClient(_web), TimeSpan.Zero);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private (string DatabasePath, Album Album) Library()
    {
        string databasePath = Path.Combine(_folder, "library.db");
        var database = new LibraryDatabase(databasePath);
        string music = Path.Combine(_folder, "Music");
        Directory.CreateDirectory(music);
        var root = database.AddRoot(music);
        TestMp3.Write(Path.Combine(music, "Jump", "Caldonia.mp3"), new(Title: "Caldonia", Artist: "Louis Jordan", Album: "Jumpin Like Mad"));
        TestMp3.Write(Path.Combine(music, "Jump", "Butcher Pete.mp3"), new(Title: "Butcher Pete, Part 1", Artist: "Roy Brown", Album: "Jumpin Like Mad"));
        TestMp3.Write(Path.Combine(music, "Jump", "Hey Pretty.mp3"), new(Title: "Hey Pretty Mama", Artist: "Roy Brown", Album: "Jumpin Like Mad"));
        new LibraryScanner(database).Scan(root, cancellationToken: Token);
        return (databasePath, Assert.Single(Album.FromSongs(database.Search(null, cancellationToken: Token))));
    }


    [Fact]
    public async Task A_search_finds_releases_told_apart_by_year_country_and_format()
    {
        var releases = await _musicBrainz.SearchAsync("Jumpin' Like Mad", "Louis Jordan", Token);
        Assert.Equal(2, releases.Count);
        Assert.Equal("Various Artists · 1990 · GB · CD · 3 songs", releases[0].Summary);
        Assert.Equal("Various Artists · 2004 · US · 2×CD · 40 songs", releases[1].Summary);
        Assert.Equal(1990, releases[0].Year);
        // The words are a phrase in MusicBrainz's query language, its own characters escaped.
        string query = Uri.UnescapeDataString(_web.Asked.Single().Split("query=")[1]);
        Assert.Equal("(release:\"Jumpin' Like Mad\"^4 OR release:(Jumpin' Like Mad)) AND artist:(Louis Jordan)", query);
    }

    [Fact]
    public async Task Various_artists_isn_t_searched_for_as_an_artist()
    {
        await _musicBrainz.SearchAsync("Swing: Vol 1/2", "Various Artists", Token);
        Assert.Equal(@"(release:""Swing: Vol 1/2""^4 OR release:(Swing\: Vol 1\/2))", Uri.UnescapeDataString(_web.Asked.Single().Split("query=")[1]));
    }

    [Fact]
    public async Task Busy_is_waited_out()
    {
        _web.BusyFirst = 2;
        Assert.Equal(2, (await _musicBrainz.SearchAsync("Jumpin' Like Mad", null, Token)).Count);
        Assert.Equal(3, _web.Asked.Count);
    }

    [Fact]
    public async Task A_release_s_songs_come_with_their_disc_number_and_credit()
    {
        var (tracks, first) = await _musicBrainz.TracksAsync("rel-1", Token);
        Assert.Equal("1952", first);
        Assert.Equal(new ReleaseTrack(1, 2, "Caldonia (Boogie Woogie)", "Louis Jordan and His Tympany Five", "1945-04"), tracks[1]);
        Assert.Equal(1945, tracks[1].Year);
        Assert.Equal(FakeMusicBrainz.Cover, await _musicBrainz.FrontCoverAsync("rel-1", Token));
        Assert.Null(await _musicBrainz.FrontCoverAsync("rel-2", Token));
    }

    [Theory]
    [InlineData("Born to Swing - Disc 2", "Born to Swing")]
    [InlineData("The Early Years, 1930-1934, Volume 1 (Disc 1)", "The Early Years, 1930-1934, Volume 1")]
    [InlineData("More Last Recordings Disk 1", "More Last Recordings")]
    [InlineData("Discography", "Discography")]
    public void Searches_name_the_set_not_the_disc(string album, string searched) =>
        Assert.Equal(searched, MusicBrainz.WithoutDisc(album));

    [Theory]
    [InlineData("Caldonia", "Caldonia (Boogie Woogie)")]
    [InlineData("The Butcher Pete Part 1", "Butcher Pete, Part 1")]
    [InlineData("Café & Cigarettes", "cafe and cigarettes [live]")]
    public void Titles_match_without_accents_case_punctuation_or_notes(string a, string b) =>
        Assert.Equal(SongTools.TitleKey(a), SongTools.TitleKey(b));


    [Fact]
    public async Task Taking_a_release_fills_the_album_and_numbers_the_songs_it_matches()
    {
        var (_, album) = Library();
        var rows = album.Songs.OrderBy(s => s.FileName).Select(s => new SongRow(s)).ToList();   // Butcher Pete, Caldonia, Hey Pretty
        var (tracks, first) = await _musicBrainz.TracksAsync("rel-1", Token);
        var release = (await _musicBrainz.SearchAsync("Jumpin' Like Mad", null, Token))[0];
        Assert.Equal((2, 1), SongTools.TakeRelease(rows, release, tracks, first));
        Assert.All(rows, r => Assert.Equal("Jumpin' Like Mad", r.Album));
        Assert.All(rows, r => Assert.Equal("Various Artists", r.AlbumArtist));
        Assert.Equal(["1952", "1945", "1952"], rows.Select(r => r.Year));   // the first release, not the reissue; Caldonia's own
        Assert.Equal(["3", "2", null], rows.Select(r => r.TrackNumber));   // Hey Pretty isn't on it

        foreach (var row in rows)
            row.Reset();
        Assert.Equal((2, 0), SongTools.TakeRelease(rows, release, tracks, first, songYears: false));
        Assert.All(rows, r => Assert.Equal("1952", r.Year));
    }

    [AvaloniaFact]
    public async Task Look_up_takes_a_release_Save_keeps_its_cover_in_the_folder_and_Undo_takes_it_away()
    {
        var (databasePath, album) = Library();
        SqliteConnection.ClearAllPools();
        var window = new MainWindow(LibraryStatus.Of(databasePath), () => false, _musicBrainz);
        string? said = null;
        window.ShowLookup = async lookup =>
        {
            lookup.Show();
            await lookup.SearchAsync();
            var releases = lookup.FindControl<ListBox>("ReleaseList")!;
            Assert.Equal(2, releases.ItemCount);
            said = lookup.FindControl<TextBlock>("LookupText")!.Text;
            releases.SelectedIndex = 0;
            await lookup.UseAsync();
            return lookup.Result;
        };
        window.Show();
        await window.AlbumsLoaded;
        window.FindControl<ListBox>("AlbumList")!.SelectedIndex = 0;

        await window.LookUpAsync();
        Assert.Equal("Pick the record these songs came from.", said);
        Assert.Equal("Took \"Jumpin' Like Mad\" from MusicBrainz: 2 of 3 songs matched by title (the others keep their numbers), 1 song with its own year. Check it, then Save.",
            window.FindControl<TextBlock>("StatusText")!.Text);
        Assert.All(window.Songs, r => Assert.True(r.IsChanged));
        Assert.True(window.FindControl<Avalonia.Controls.Image>("NewCover")!.IsVisible);

        await window.SaveAsync();
        string picture = Path.Combine(album.FullFolder, "folder.jpg");
        Assert.Equal(FakeMusicBrainz.Cover, File.ReadAllBytes(picture));
        Assert.Equal("Saved 3 files. 1 cover saved in its folder.", window.FindControl<TextBlock>("StatusText")!.Text);

        await window.UndoAsync();
        Assert.False(File.Exists(picture));
        window.Close();
    }
}
