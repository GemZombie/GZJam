using Avalonia.Controls;

namespace GZCrate.App;

/// <summary>What the DJ chose in <see cref="LookupWindow"/>: the release, its songs, and its cover if wanted and found.</summary>
internal sealed record LookupChoice(Release Release, IReadOnlyList<ReleaseTrack> Tracks, string? FirstReleaseDate, byte[]? Cover, bool SongYears = true);

/// <summary>
/// Looks the selected songs' album up on MusicBrainz (#76): search by album and artist, pick the
/// release, and its songs (and cover) are read before the window closes with them.
/// </summary>
public partial class LookupWindow : Window
{
    // Kept while GZCrate is open, offered again next time.
    private static bool s_songYears = true;

    private readonly MusicBrainz? _musicBrainz;
    private readonly bool _wantsCover;

    /// <summary>For the visual designer.</summary>
    public LookupWindow() => InitializeComponent();

    internal LookupWindow(MusicBrainz musicBrainz, string album, string? artist, bool albumHasCover) : this()
    {
        _musicBrainz = musicBrainz;
        _wantsCover = !albumHasCover;
        AlbumBox.Text = MusicBrainz.WithoutDisc(album);
        ArtistBox.Text = artist is null || MusicBrainz.IsVarious(artist) ? "" : artist;
        CoverCheck.IsVisible = _wantsCover;
        SongYearsCheck.IsChecked = s_songYears;
        SearchButton.Click += async (_, _) => await SearchAsync();
        UseButton.Click += async (_, _) => await UseAsync();
        CancelButton.Click += (_, _) => Close(null);
        ReleaseList.SelectionChanged += (_, _) => UseButton.IsEnabled = ReleaseList.SelectedItem is Release;
        ReleaseList.DoubleTapped += async (_, _) => await UseAsync();
        Opened += async (_, _) => await SearchAsync();
    }

    /// <summary>Done when the last search or reading is (tests wait on it).</summary>
    internal Task Working { get; private set; } = Task.CompletedTask;

    /// <summary>The release chosen, once Use has read it; null until then.</summary>
    internal LookupChoice? Result { get; private set; }

    internal Task SearchAsync()
    {
        if (_musicBrainz is not { } musicBrainz || string.IsNullOrWhiteSpace(AlbumBox.Text))
            return Task.CompletedTask;
        string album = AlbumBox.Text.Trim();
        string? artist = string.IsNullOrWhiteSpace(ArtistBox.Text) ? null : ArtistBox.Text.Trim();
        return Working = Busy(async () =>
        {
            LookupText.Text = "Looking it up…";
            ReleaseList.ItemsSource = null;
            try
            {
                var releases = await musicBrainz.SearchAsync(album, artist);
                ReleaseList.ItemsSource = releases;
                LookupText.Text = releases.Count > 0
                    ? "Pick the record these songs came from."
                    : "MusicBrainz doesn't know this album. Change its name or artist, then search again.";
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                LookupText.Text = Busy(e) ? "MusicBrainz is busy. Search again in a minute."
                    : $"Couldn't reach MusicBrainz ({e.Message}). Check the internet connection and search again.";
            }
        });
    }

    internal Task UseAsync()
    {
        if (_musicBrainz is not { } musicBrainz || ReleaseList.SelectedItem is not Release release)
            return Task.CompletedTask;
        return Working = Busy(async () =>
        {
            LookupText.Text = $"Reading \"{release.Title}\"…";
            try
            {
                var (tracks, first) = await musicBrainz.TracksAsync(release.Id);
                byte[]? cover = _wantsCover && CoverCheck.IsChecked == true ? await musicBrainz.FrontCoverAsync(release.Id) : null;
                s_songYears = SongYearsCheck.IsChecked == true;
                Close(Result = new LookupChoice(release, tracks, first, cover, s_songYears));
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                LookupText.Text = Busy(e) ? "MusicBrainz is busy. Try again in a minute."
                    : $"Couldn't read it from MusicBrainz ({e.Message}). Try again.";
            }
        });
    }

    private static bool Busy(Exception e) => e is HttpRequestException { StatusCode: System.Net.HttpStatusCode.ServiceUnavailable };

    private async Task Busy(Func<Task> work)
    {
        SearchButton.IsEnabled = UseButton.IsEnabled = false;
        try
        {
            await work();
        }
        finally
        {
            SearchButton.IsEnabled = true;
            UseButton.IsEnabled = ReleaseList.SelectedItem is Release;
        }
    }
}
