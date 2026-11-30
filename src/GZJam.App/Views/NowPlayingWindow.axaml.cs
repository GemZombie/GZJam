using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using GZJam.App.ViewModels;
using GZJam.Library;

namespace GZJam.App.Views;

/// <summary>
/// The now-playing screen (#464): its own window, full screen on a second monitor (placed by
/// <see cref="MainWindow"/>). The song's full picture is read and decoded off the UI thread, at
/// the size it's shown; till then, or with none, the small one GZJam already keeps.
/// </summary>
public partial class NowPlayingWindow : Window
{
    /// <summary>The picture's size, decoded: its place on a 1920 x 1080 screen, and a little over.</summary>
    internal const int ArtWidth = 720;

    private int _artWanted;
    private string? _artFor;

    public NowPlayingWindow()
    {
        InitializeComponent();
        Cursor = new Cursor(StandardCursorType.None);   // no pointer over the dancers' screen
        DataContextChanged += (_, _) =>
        {
            if (DataContext is NowPlayingViewModel vm)
            {
                vm.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(NowPlayingViewModel.ArtPath))
                        ShowArt(vm.ArtPath);
                };
                ShowArt(vm.ArtPath);
            }
        };
    }

    /// <summary>Escape closes it (and turns it off), for a DJ who's ended up looking at it.</summary>
    public event Action? ClosedByKey;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            ClosedByKey?.Invoke();
            return;
        }
        base.OnKeyDown(e);
    }

    private async void ShowArt(string? path)
    {
        if (path == _artFor)
            return;
        _artFor = path;
        int wanted = ++_artWanted;
        Bitmap? art = path is null ? null : await Task.Run(() => ReadArt(path));
        if (wanted != _artWanted)
        {
            art?.Dispose();   // another song came meanwhile
            return;
        }
        var old = BigArt.Source as Bitmap;
        BigArt.Source = art;
        old?.Dispose();
    }

    /// <summary>The song's picture, decoded at <see cref="ArtWidth"/>; null with none (or a server's song: the small one serves).</summary>
    internal static Bitmap? ReadArt(string path)
    {
        try
        {
            if (!File.Exists(path) || AlbumArtFinder.Find(path) is not { } source)
                return null;
            using var stream = new MemoryStream(source.Data);
            return Bitmap.DecodeToWidth(stream, ArtWidth, BitmapInterpolationMode.HighQuality);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException
                                       or NotSupportedException)
        {
            Log.Info($"Now-playing screen: no picture from {path} ({ex.Message})");
            return null;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _artWanted++;
        (BigArt.Source as Bitmap)?.Dispose();
        BigArt.Source = null;
        base.OnClosed(e);
    }
}
