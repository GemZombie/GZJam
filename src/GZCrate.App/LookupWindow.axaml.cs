using Avalonia.Controls;
using Avalonia.Media.Imaging;

namespace GZCrate.App;

/// <summary>What the DJ chose in <see cref="LookupWindow"/>: the release, its songs, and its cover if wanted and found.</summary>
internal sealed record LookupChoice(Release Release, IReadOnlyList<ReleaseTrack> Tracks, string? FirstReleaseDate, byte[]? Cover, bool SongYears = true);

/// <summary>
/// Looks the selected songs' album up on MusicBrainz (#76): search by album and artist, pick the
/// release, and its songs (and cover) are read before the window closes with them. The album's
/// cover shows beside the release's, with their sizes (#514): its cover goes into the songs (#568) where
/// the album has none, and in place of the album's only when the DJ ticks it.
/// </summary>
public partial class LookupWindow : Window
{
    // Kept while GZCrate is open, offered again next time.
    private static bool s_songYears = true;

    private readonly MusicBrainz? _musicBrainz;

    // Each release's cover, once read (null: it has none), made no bigger than covers are kept.
    private readonly Dictionary<string, Task<byte[]?>> _covers = new(StringComparer.Ordinal);

    /// <summary>For the visual designer.</summary>
    public LookupWindow() => InitializeComponent();

    internal LookupWindow(MusicBrainz musicBrainz, string album, string? artist, byte[]? albumCover) : this()
    {
        _musicBrainz = musicBrainz;
        AlbumBox.Text = MusicBrainz.WithoutDisc(album);
        ArtistBox.Text = artist is null || MusicBrainz.IsVarious(artist) ? "" : artist;
        // Replacing the album's cover is the DJ's choice; one with none takes the release's.
        CoverCheck.Content = albumCover is null ? "Take its cover too" : "Use its cover in place of the album's";
        CoverCheck.IsChecked = albumCover is null;
        AlbumCoverImage.Source = albumCover is null ? null : Picture(albumCover);
        AlbumCoverNone.IsVisible = AlbumCoverImage.Source is null;
        AlbumCoverText.Text = albumCover is null ? "" : CoverImages.Describe(albumCover);
        ShowReleaseCover(null, "");
        SongYearsCheck.IsChecked = s_songYears;
        SearchButton.Click += async (_, _) => await SearchAsync();
        UseButton.Click += async (_, _) => await UseAsync();
        CancelButton.Click += (_, _) => Close(null);
        ReleaseList.SelectionChanged += (_, _) =>
        {
            UseButton.IsEnabled = ReleaseList.SelectedItem is Release;
            CoverShown = ShowCoverOfAsync(ReleaseList.SelectedItem as Release);
        };
        ReleaseList.DoubleTapped += async (_, _) => await UseAsync();
        Opened += async (_, _) => await SearchAsync();
    }

    /// <summary>Done when the last search or reading is (tests wait on it).</summary>
    internal Task Working { get; private set; } = Task.CompletedTask;

    /// <summary>Done when the selected release's cover shows (tests wait on it).</summary>
    internal Task CoverShown { get; private set; } = Task.CompletedTask;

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
                byte[]? cover = CoverCheck.IsChecked == true ? await CoverOf(release) : null;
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

    /// <summary>The release's cover, read once, no bigger than covers are kept (<see cref="CoverImages.Limit"/>).</summary>
    private Task<byte[]?> CoverOf(Release release)
    {
        if (!_covers.TryGetValue(release.Id, out var cover) || cover.IsFaulted || cover.IsCanceled)
        {
            var musicBrainz = _musicBrainz!;
            int limit = CoverImages.Limit;
            _covers[release.Id] = cover = Task.Run(async () =>
                await musicBrainz.FrontCoverAsync(release.Id) is { } data ? CoverImages.Shrink(data, limit) ?? data : null);
        }
        return cover;
    }

    private async Task ShowCoverOfAsync(Release? release)
    {
        if (release is null || _musicBrainz is null)
        {
            ShowReleaseCover(null, "");
            return;
        }
        ShowReleaseCover(null, "Loading its cover…");
        string said;
        byte[]? cover = null;
        try
        {
            cover = await CoverOf(release);
            said = cover is null ? "MusicBrainz has no cover for it" : "";
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            said = "Couldn't load its cover";
        }
        if (ReferenceEquals(ReleaseList.SelectedItem, release))   // not another one picked meanwhile
            ShowReleaseCover(cover, said);
    }

    private void ShowReleaseCover(byte[]? cover, string said)
    {
        ReleaseCoverImage.Source = cover is null ? null : Picture(cover);
        ReleaseCoverNone.Text = said;
        ReleaseCoverNone.IsVisible = ReleaseCoverImage.Source is null;
        ReleaseCoverText.Text = cover is null ? "" : CoverImages.Describe(cover);
    }

    /// <summary>The picture to show, or null when it isn't one.</summary>
    private static Bitmap? Picture(byte[] data)
    {
        try
        {
            using var stream = new MemoryStream(data);
            return Bitmap.DecodeToWidth(stream, 320);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException or IOException)
        {
            return null;
        }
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
