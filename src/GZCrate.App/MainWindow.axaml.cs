using Avalonia.Controls;
using Avalonia.Threading;
using GZJam.Library;
using GZJam.UI;
using GZJam.UI.Controls;

namespace GZCrate.App;

public partial class MainWindow : Window
{
    private IReadOnlyList<Album> _albums = [];
    private AlbumArtCache? _art;

    /// <summary>For the visual designer.</summary>
    public MainWindow() => InitializeComponent();

    internal MainWindow(LibraryStatus status) : this()
    {
        Status = status;
        Headline.Text = status.Headline;
        Detail.Text = status.Detail;
        OnlyToFix.IsCheckedChanged += (_, _) => ShowAlbums();

        if (status.Database is { } database)
        {
            Detail.Text = $"{status.Detail}. Finding your albums…";
            _art = new AlbumArtCache(database, Path.Combine(Path.GetDirectoryName(Path.GetFullPath(database.DatabasePath))!, "art"));
            AlbumArt.SetCache(this, _art);
            AlbumsLoaded = LoadAsync(database, status.Detail);
        }
    }

    internal LibraryStatus? Status { get; }

    /// <summary>Done when the albums are on screen (tests wait on it).</summary>
    internal Task AlbumsLoaded { get; } = Task.CompletedTask;

    internal IReadOnlyList<Album> AllAlbums => _albums;

    private async Task LoadAsync(LibraryDatabase database, string detail)
    {
        try
        {
            Show(await Task.Run(() => Album.FromSongs(database.Search(null))));
        }
        catch (Exception e)
        {
            Detail.Text = $"{detail}, but GZCrate couldn't read them: {e.Message}";
        }
    }

    private void Show(IReadOnlyList<Album> albums)
    {
        _albums = albums;
        Message.IsVisible = false;
        Albums.IsVisible = true;
        ShowAlbums();
    }

    private void ShowAlbums()
    {
        int toFix = _albums.Count(a => a.HasProblems);
        int albums = _albums.Count(a => !a.IsMixed);
        AlbumCount.Text = $"{Count(albums, "album")}, {toFix:N0} to fix" +
            (albums < _albums.Count ? $" · {Count(_albums.Count - albums, "mixed folder")}" : "");
        AlbumList.ItemsSource = OnlyToFix.IsChecked == true ? _albums.Where(a => a.HasProblems).ToList() : _albums;
    }

    private static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n:N0} {what}s";

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _art?.Dispose();
    }
}
