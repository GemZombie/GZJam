using Avalonia;
using Avalonia.Controls;
using DataGridColumnHeadersPresenter = Avalonia.Controls.Primitives.DataGridColumnHeadersPresenter;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using GZJam.App.ViewModels;
using GZJam.Library;

namespace GZJam.App.Views;

/// <summary>
/// Playlists: listed under the folder tree; one opens in the song list in its own order (numbered,
/// with a bar above to add it to the queue). Songs are added by dragging them onto a playlist's
/// name or from the songs' menu, and reordered by dragging rows within an open playlist.
/// </summary>
public partial class MainWindow
{
    private void InitializePlaylists() => InitializePlaylistFolderDrags();

    private void OnNewPlaylistClick(object? sender, RoutedEventArgs e) => _ = Vm.CreatePlaylistAsync();

    /// <summary>The search kept as a smart playlist (#455). With none yet, the search box is ready for one.</summary>
    private void OnNewSmartPlaylistClick(object? sender, RoutedEventArgs e)
    {
        bool searched = Vm.Library.SearchToSave is not null;
        _ = Vm.SaveSmartPlaylistAsync();
        if (!searched)
            Avalonia.Threading.Dispatcher.UIThread.Post(() => SearchBox.Focus());   // once the menu has closed
    }

    private void OnChangeOpenSearchClick(object? sender, RoutedEventArgs e)
    {
        if (Vm.Library.SelectedPlaylist is { } playlist)
            _ = Vm.ChangePlaylistSearchAsync(playlist);
    }

    private void OnChangePlaylistSearchClick(object? sender, RoutedEventArgs e)
    {
        if (PlaylistOf(sender) is { } playlist)
            _ = Vm.ChangePlaylistSearchAsync(playlist);
    }

    private void OnPlaylistToQueueClick(object? sender, RoutedEventArgs e)
    {
        if (Vm.Library.SelectedPlaylist is { } playlist)
            Vm.AddPlaylistToQueue(playlist);
    }

    private void OnPlaylistToQueueShuffledClick(object? sender, RoutedEventArgs e)
    {
        if (Vm.Library.SelectedPlaylist is { } playlist)
            Vm.AddPlaylistToQueue(playlist, shuffled: true);
    }

    private void OnPlaylistPlayClick(object? sender, RoutedEventArgs e)
    {
        if (Vm.Library.SelectedPlaylist is { } playlist)
            Vm.PlayPlaylist(playlist);
    }

    private void OnPlaylistPlayShuffledClick(object? sender, RoutedEventArgs e)
    {
        if (Vm.Library.SelectedPlaylist is { } playlist)
            Vm.PlayPlaylist(playlist, shuffled: true);
    }

    private void OnRenameOpenPlaylistClick(object? sender, RoutedEventArgs e)
    {
        if (Vm.Library.SelectedPlaylist is { } playlist)
            _ = Vm.RenamePlaylistAsync(playlist);
    }

    private void OnDeleteOpenPlaylistClick(object? sender, RoutedEventArgs e)
    {
        if (Vm.Library.SelectedPlaylist is { } playlist)
            _ = Vm.DeletePlaylistAsync(playlist);
    }

    private static PlaylistInfo? PlaylistOf(object? sender) => (sender as Control)?.DataContext as PlaylistInfo;

    /// <summary>
    /// A playlist's menu, about to open: Send to, and Share a link, for the servers there are (#303).
    /// One the server made follows it, so it isn't sent back.
    /// </summary>
    private void OnPlaylistRowMenuRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Control { ContextMenu: { } menu, DataContext: PlaylistInfo playlist })
            return;
        FillPlaylistMoveTo(menu, playlist);
        var servers = playlist.IsFromServer ? [] : Vm.Servers.Items.ToList();
        foreach (MenuItem item in menu.Items.OfType<MenuItem>())
        {
            if (item.Tag is "send")
                FillServerItem(item, servers, s => $"Send to {s.Name}", "Send to", s => Vm.Servers.SendPlaylistAsync(s, playlist));
            else if (item.Tag is "share")
                FillServerItem(item, servers, _ => "Share a link…", "Share a link on", s => Vm.Servers.SharePlaylistAsync(s, playlist));
        }
    }

    /// <summary>The one server's action, or a submenu with an item for each.</summary>
    private static void FillServerItem(MenuItem item, List<ServerItemViewModel> servers, Func<ServerItemViewModel, string> single, string several, Func<ServerItemViewModel, Task> act)
    {
        item.Items.Clear();
        item.Command = null;
        item.IsVisible = servers.Count > 0;
        if (servers.Count == 1)
        {
            item.Header = single(servers[0]);
            item.Command = new RelayCommand(() => _ = act(servers[0]));
            return;
        }
        item.Header = several;
        foreach (ServerItemViewModel server in servers)
            item.Items.Add(new MenuItem { Header = server.Name, Command = new RelayCommand(() => _ = act(server)) });
    }

    private void OnPlaylistItemToQueueClick(object? sender, RoutedEventArgs e)
    {
        if (PlaylistOf(sender) is { } playlist)
            Vm.AddPlaylistToQueue(playlist);
    }

    private void OnPlaylistItemToQueueShuffledClick(object? sender, RoutedEventArgs e)
    {
        if (PlaylistOf(sender) is { } playlist)
            Vm.AddPlaylistToQueue(playlist, shuffled: true);
    }

    private void OnPlaylistItemPlayClick(object? sender, RoutedEventArgs e)
    {
        if (PlaylistOf(sender) is { } playlist)
            Vm.PlayPlaylist(playlist);
    }

    private void OnPlaylistItemPlayShuffledClick(object? sender, RoutedEventArgs e)
    {
        if (PlaylistOf(sender) is { } playlist)
            Vm.PlayPlaylist(playlist, shuffled: true);
    }

    private void OnRenamePlaylistItemClick(object? sender, RoutedEventArgs e)
    {
        if (PlaylistOf(sender) is { } playlist)
            _ = Vm.RenamePlaylistAsync(playlist);
    }

    private void OnStopFollowingServerClick(object? sender, RoutedEventArgs e)
    {
        if (PlaylistOf(sender) is { } playlist)
            Vm.Servers.StopFollowing(playlist);
    }

    private void OnDeletePlaylistItemClick(object? sender, RoutedEventArgs e)
    {
        if (PlaylistOf(sender) is { } playlist)
            _ = Vm.DeletePlaylistAsync(playlist);
    }

    private void OnPlaylistFromHereClick(object? sender, RoutedEventArgs e)
    {
        if (Vm.Library.SelectedPlaylist is { } playlist && SelectedTracks().MinBy(t => t.PlaylistNumber) is { } from)
            Vm.AddPlaylistToQueue(playlist, from);
    }

    private void OnRemoveFromPlaylistClick(object? sender, RoutedEventArgs e) => Vm.RemoveFromPlaylist(SelectedTracks());

    private void OnQueueToPlaylistClick(object? sender, RoutedEventArgs e) => _ = Vm.SaveQueueAsPlaylistAsync();

    private void OnSessionToPlaylistClick(object? sender, RoutedEventArgs e) => _ = Vm.SaveSessionAsPlaylistAsync();

    /// <summary>The songs' menu: "Add to playlist" › each playlist, and "New playlist…"; the open playlist's own items.</summary>
    private void FillPlaylistItems(IReadOnlyList<Track> tracks)
    {
        bool open = Vm.Library.IsSongPlaylistOpen;
        TrackFromHereMenuItem.IsVisible = open;
        RemoveFromPlaylistMenuItem.IsVisible = open;
        TrackFromHereMenuItem.IsEnabled = RemoveFromPlaylistMenuItem.IsEnabled = tracks.Count > 0;
        PlaylistsMenu.Fill(TrackPlaylistsMenu, Vm, tracks, except: Vm.Library.SelectedPlaylist?.Id);
    }

    // ───────────── Dragging onto playlists, and within one ─────────────

    /// <summary>The playlist row under <paramref name="at"/> (window coordinates), if any.</summary>
    private ListBoxItem? PlaylistItemAt(Point at)
    {
        if (!PlaylistList.IsEffectivelyVisible || !IsOver(PlaylistList, at))
            return null;
        return PlaylistList.GetVisualDescendants().OfType<ListBoxItem>().FirstOrDefault(item => IsOver(item, at));
    }

    /// <summary>
    /// Where songs dropped at <paramref name="at"/> would go in the open playlist: before the
    /// entry with this index (from 0), and the line's height in the song list. Null if the
    /// playlist can't be reordered (it's filtered by a search) or the point isn't over the list.
    /// </summary>
    private (int Index, double LineY)? PlaylistDropAt(Point at)
    {
        if (!Vm.Library.CanReorderPlaylist || !IsOver(TrackGrid, at))
            return null;
        var rows = TrackGrid.GetVisualDescendants().OfType<DataGridRow>()
            .Where(r => r.IsVisible && r.DataContext is Track { PlaylistNumber: not null })
            .Select(r => (Row: r, Top: r.TranslatePoint(default, TrackGrid)?.Y ?? double.NaN))
            .Where(r => !double.IsNaN(r.Top))
            .OrderBy(r => r.Top)
            .ToList();
        double y = this.TranslatePoint(at, TrackGrid)?.Y ?? 0;
        // From the top of the songs' row of the panel, where the line itself is placed (#425): not
        // from the panel's top, which put it below by the search bar's and playlist bar's height.
        var panel = (Grid)PlaylistDropLine.Parent!;
        int lineRow = Grid.GetRow(PlaylistDropLine);
        double rowTop = panel.RowDefinitions.Take(lineRow).Sum(r => r.ActualHeight);
        double gridTop = (TrackGrid.TranslatePoint(default, panel)?.Y ?? 0) - rowTop;
        foreach (var (row, top) in rows)
        {
            if (y < top + row.Bounds.Height / 2)
                return (((Track)row.DataContext!).PlaylistNumber!.Value - 1, gridTop + top);
        }
        if (rows.Count == 0)
            return (0, gridTop + (TrackGrid.Bounds.Height > 40 ? 34 : 0));
        var (last, lastTop) = rows[^1];
        return (((Track)last.DataContext!).PlaylistNumber!.Value, gridTop + lastTop + last.Bounds.Height);
    }

    /// <summary>Shows where a drag over the playlists or an open playlist would put the songs.</summary>
    private void UpdatePlaylistDrop(Point at)
    {
        _playlistDropAt = at;
        UpdateSpringOpen(at);   // held over the Playlists source, it opens (#423)
        ListBoxItem? over = PlaylistItemAt(at);
        foreach (ListBoxItem item in PlaylistList.GetVisualDescendants().OfType<ListBoxItem>())
            item.Classes.Set("drop-target", item == over && item.DataContext is not PlaylistInfo { IsSmart: true });
        if (PlaylistDropAt(at) is { } drop)
        {
            PlaylistDropLine.Margin = new Thickness(8, drop.LineY - 1, 8, 0);
            PlaylistDropLine.IsVisible = true;
            // Near the song list's top or bottom edge, it scrolls, as the queue does (#425).
            double y = this.TranslatePoint(at, TrackGrid)?.Y ?? 0;
            double top = TrackGrid.FindDescendantOfType<DataGridColumnHeadersPresenter>()?.Bounds.Height ?? 0;
            SetSongListScroll(y < top + EdgeZone ? -1 : y > TrackGrid.Bounds.Height - EdgeZone ? 1 : 0);
        }
        else
        {
            PlaylistDropLine.IsVisible = false;
            SetSongListScroll(0);
        }
    }

    // ───────────── Scrolling the open playlist under a drag (#425) ─────────────

    private Point _playlistDropAt;
    private int _songListScrollDirection;
    private CancellationTokenSource? _songListScroll;

    /// <summary>A row at a time, about ten a second, while a drag is held at the edge: as the queue scrolls.</summary>
    private static readonly TimeSpan SongListScrollStep = TimeSpan.FromMilliseconds(90);

    private void SetSongListScroll(int direction)
    {
        _songListScrollDirection = direction;
        if (direction == 0)
        {
            _songListScroll?.Cancel();
            _songListScroll = null;
        }
        else if (_songListScroll is null)
        {
            var scrolling = _songListScroll = new CancellationTokenSource();
            _ = ScrollSongListAsync(scrolling.Token);
        }
    }

    private async Task ScrollSongListAsync(CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                await Task.Delay(SongListScrollStep, stop);
                ScrollSongListStep();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>The row before the first in view, or after the last, scrolled into view; the line follows.</summary>
    private void ScrollSongListStep()
    {
        if (_songListScrollDirection == 0 || Vm.Library.Results is not { Count: > 0 } results)
            return;
        double top = TrackGrid.FindDescendantOfType<DataGridColumnHeadersPresenter>()?.Bounds.Height ?? 0;
        var inView = TrackGrid.GetVisualDescendants().OfType<DataGridRow>()
            .Where(r => r.IsVisible && r.DataContext is Track)
            .Select(r => (Track: (Track)r.DataContext!, Top: r.TranslatePoint(default, TrackGrid)?.Y ?? double.NaN, r.Bounds.Height))
            .Where(r => r.Top >= top - 1 && r.Top + r.Height <= TrackGrid.Bounds.Height + 1)
            .OrderBy(r => r.Top)
            .ToList();
        if (inView.Count == 0)
            return;
        Track edge = _songListScrollDirection < 0 ? inView[0].Track : inView[^1].Track;
        int index = IndexIn(results, edge) + _songListScrollDirection;
        if (index < 0 || index >= results.Count)
            return;
        TrackGrid.ScrollIntoView(results[index], null);
        UpdatePlaylistDrop(_playlistDropAt);   // the line follows the songs moving under a still pointer
    }

    private static int IndexIn(IReadOnlyList<Track> list, Track track)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (ReferenceEquals(list[i], track))
                return i;
        }
        return -1;
    }

    private void EndPlaylistDrop()
    {
        StopSpringOpen();
        SetSongListScroll(0);
        foreach (ListBoxItem item in PlaylistList.GetVisualDescendants().OfType<ListBoxItem>())
            item.Classes.Set("drop-target", false);
        PlaylistDropLine.IsVisible = false;
    }

    /// <summary>
    /// The playlist songs dropped at <paramref name="at"/> would go into: one whose name is there
    /// (at its end, Index null), or the open playlist, before entry Index. Null for neither.
    /// </summary>
    private (PlaylistInfo Playlist, int? Index)? PlaylistTargetAt(Point at)
    {
        if (PlaylistItemAt(at)?.DataContext is PlaylistInfo playlist)
            return playlist.IsSmart ? null : (playlist, null);
        if (PlaylistDropAt(at) is { } drop && Vm.Library.SelectedPlaylist is { } open)
            return (open, drop.Index);
        return null;
    }

    private static string PlaylistPlace((PlaylistInfo Playlist, int? Index) target) => target.Index is { } index
        ? $"position {index + 1} in playlist \"{target.Playlist.Name}\""
        : $"playlist \"{target.Playlist.Name}\"";

    /// <summary>
    /// Drops songs on a playlist's name (added at its end) or into the open playlist (moved, if
    /// they're its own rows; else added there). True if it was a playlist drop.
    /// </summary>
    private bool DropOnPlaylist(TrackDrag drag, Point at, out string where)
    {
        if (PlaylistItemAt(at)?.DataContext is PlaylistInfo { IsSmart: true } smart)
        {
            where = $"smart playlist \"{smart.Name}\", which takes none";
            Vm.AddToPlaylist(smart, drag.Tracks);   // says why
            return true;
        }
        if (PlaylistTargetAt(at) is not { } target)
        {
            where = "";
            return false;
        }
        where = PlaylistPlace(target);
        if (target.Index is { } index && drag.Tracks.All(t => t.PlaylistEntryId is not null) && drag.FromQueue is null)
            Vm.MoveInPlaylist(drag.Tracks, index);
        else
            Vm.AddToPlaylist(target.Playlist, drag.Tracks, target.Index);
        return true;
    }
}
