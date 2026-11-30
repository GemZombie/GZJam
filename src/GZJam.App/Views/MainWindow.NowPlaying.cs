using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using GZJam.App.Controls;
using GZJam.App.ViewModels;

namespace GZJam.App.Views;

/// <summary>
/// The now-playing screen (#464): full screen on a second monitor, the one GZJam's window isn't
/// on, while it's turned on (Settings › Screen, or its key). It never goes on the DJ's screen:
/// with one screen it waits, and if its screen is unplugged mid-night it closes quietly, coming
/// back when one is plugged in again.
/// </summary>
public partial class MainWindow
{
    private NowPlayingWindow? _nowPlaying;
    private Screen? _nowPlayingOn;

    private void InitializeNowPlaying()
    {
        Screens.Changed += (_, _) => Dispatcher.UIThread.Post(ApplyNowPlaying);
        Closed += (_, _) => CloseNowPlaying();
        Opened += (_, _) => ApplyNowPlaying();
    }

    /// <summary>Opens, moves or closes the screen to match the setting and the screens plugged in.</summary>
    internal void ApplyNowPlaying()
    {
        if (DataContext is not MainWindowViewModel vm)
            return;
        Screen? target = vm.Settings.NowPlayingScreen ? NowPlayingTarget() : null;
        if (target is null)
        {
            CloseNowPlaying();
            return;
        }
        if (_nowPlaying is not null && Equals(_nowPlayingOn, target))
            return;
        CloseNowPlaying();
        var window = new NowPlayingWindow { DataContext = vm.NowPlaying, Position = target.Bounds.Position };
        window.SetValue(AlbumArt.CacheProperty, vm.Art);
        window.ClosedByKey += () => vm.Settings.NowPlayingScreen = false;
        window.Opened += (_, _) => window.WindowState = WindowState.FullScreen;
        _nowPlaying = window;
        _nowPlayingOn = target;
        vm.NowPlaying.IsShown = true;
        vm.NowPlaying.Refresh();
        window.Show();
        Log.Info($"Now-playing screen: on {target.DisplayName ?? "the other screen"} ({target.Bounds})");
    }

    private void CloseNowPlaying()
    {
        if (_nowPlaying is not { } window)
            return;
        _nowPlaying = null;
        _nowPlayingOn = null;
        if (DataContext is MainWindowViewModel vm)
            vm.NowPlaying.IsShown = false;
        window.Close();
        Log.Info("Now-playing screen: closed");
    }

    /// <summary>The screen for it: the biggest one GZJam's window isn't on; null with one screen.</summary>
    private Screen? NowPlayingTarget()
    {
        var screens = Screens.All;
        PixelRect mine = new(Position, PixelSize.FromSize(Bounds.Size, DesktopScaling));
        int at = ChooseNowPlayingScreen([.. screens.Select(s => s.Bounds)], mine);
        return at < 0 ? null : screens[at];
    }

    /// <summary>
    /// Which of <paramref name="screens"/> the now-playing screen goes on: the biggest one that
    /// <paramref name="window"/> (GZJam's own) isn't mostly on; -1 if there's none.
    /// </summary>
    internal static int ChooseNowPlayingScreen(IReadOnlyList<PixelRect> screens, PixelRect window)
    {
        int mine = -1;
        long most = 0;
        for (int i = 0; i < screens.Count; i++)
        {
            PixelRect shared = screens[i].Intersect(window);
            long area = (long)shared.Width * shared.Height;
            if (area > most)
                (mine, most) = (i, area);
        }
        if (mine < 0)
            mine = 0;   // off every screen (it's being moved): never on the first, the DJ's likeliest
        int best = -1;
        long biggest = -1;
        for (int i = 0; i < screens.Count; i++)
        {
            long area = (long)screens[i].Width * screens[i].Height;
            if (i != mine && area > biggest)
                (best, biggest) = (i, area);
        }
        return best;
    }
}
