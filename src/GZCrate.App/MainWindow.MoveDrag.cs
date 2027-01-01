using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GZJam.UI;

namespace GZCrate.App;

/// <summary>
/// Dragging songs or a folder onto a folder in Files (#564), and in Library songs onto a playlist, to
/// another place in theirs, and playlists into folders (#596). By mouse or finger, moved by GZCrate itself
/// as in GZJam: a tag says what goes where, the line under it is outlined, a folder that's closed
/// opens when rested on, and the list scrolls near its top and bottom. A finger held still
/// picks a song up in any list; let go without moving, it opens the menu.
/// </summary>
public partial class MainWindow
{
    /// <param name="Onto">The list it can be dropped on; null: nowhere, and only the menu opens.</param>
    /// <param name="Target">What it would go into, let go on a line of that list; null: nothing.</param>
    /// <param name="WhyNot">Why it can't go in there; null: it can.</param>
    private sealed record MoveDrag(string What, ListBox? Onto, Func<object, object?> Target, Func<object, string?> WhyNot, Func<object, string> Where, Func<object, Task> Drop)
    {
        /// <summary>Songs of the playlist that's open, to put somewhere else in it.</summary>
        public IReadOnlyList<SongRow>? Order { get; init; }
    }

    private const double EdgeZone = 30, EdgeStep = 12;

    /// <summary>How long a drag rests on a closed folder before it opens.</summary>
    private static readonly TimeSpan RestTime = TimeSpan.FromMilliseconds(700);

    private MoveDrag? _drag;
    private IPointer? _dragPointer;
    private Point _dragStart, _dragAt;
    private bool _dragByFinger;
    private (ContextMenu Menu, Control Target)? _dragMenu;   // for a finger held, and let go without moving
    private Border? _dragTag;
    private TextBlock? _dragWhere, _dragWhy;
    private ListBoxItem? _dropLine;
    private object? _dropOn, _restingOn;
    private (SongRow Beside, bool After)? _dropAt;
    private CancellationTokenSource? _rest;
    private readonly DispatcherTimer _treeScroll = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private double _treeScrollStep;
    private IReadOnlyList<SongRow> _pressedSongs = [];
    private SongRow? _pressedInSelection;   // pressed among several selected: it alone is, once let go, unless they were dragged

    internal bool IsDragging => _drag is not null;

    private void SetUpDragging()
    {
        var songs = new DragStarter(SongGrid, () => IsDragging, (_, pointer, at, held) =>
        {
            if (_busy || _pressedSongs.Count == 0)
                return;
            _pressedInSelection = null;
            if (!_pressedSongs.All(_selected.Contains) && _pressedSongs.Count <= MostChosenAgain)
                SelectSongs(_pressedSongs.Select(s => s.Path).ToHashSet(StringComparer.Ordinal));
            StartDrag(_files ? IntoFolder(_pressedSongs) : IntoPlaylist(_pressedSongs), pointer, at, held ? (SongMenu, SongGrid) : null);
        });
        SongGrid.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if ((e.Source as Visual)?.FindAncestorOfType<DataGridRow>(includeSelf: true) is not { DataContext: SongRow song } || _busy)
                return;
            var buttons = e.GetCurrentPoint(SongGrid).Properties;
            if (buttons.IsRightButtonPressed && !SongGrid.SelectedItems.Contains(song))
                SongGrid.SelectedItem = song;   // the menu is for the song under the pointer
            if (!buttons.IsLeftButtonPressed || e.KeyModifiers != KeyModifiers.None)
                return;
            bool among = _selected.Contains(song);
            _pressedSongs = among ? Picked() : [song];
            songs.Pressed(e, song);
            _pressedInSelection = null;
            if (among && _selected.Count > 1 && e.Pointer.Type == PointerType.Mouse && e.ClickCount == 1)
            {
                // The press would leave this song alone selected, and it may be the start of dragging them all.
                _pressedInSelection = song;
                SongGrid.Focus();
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        SongGrid.AddHandler(PointerReleasedEvent, (_, _) =>
        {
            if (_pressedInSelection is { } song && !IsDragging)
                SongGrid.SelectedItem = song;
            _pressedInSelection = null;
        }, RoutingStrategies.Tunnel, handledEventsToo: true);

        var folders = new DragStarter(FolderList, () => IsDragging, (item, pointer, at, held) =>
        {
            if (_busy || item is not FilesItem folder || folder.Kind != FilesItemKind.Folder && !held)
                return;
            var whyNot = WhyNotFolder(folder.Path);
            StartDrag(new MoveDrag(folder.Name, folder.Kind == FilesItemKind.Folder ? FolderList : null, Folder, into => whyNot(((FilesItem)into).Path), FolderShown,
                into => MoveFolderAsync(folder.Path, ((FilesItem)into).Path)), pointer, at, held ? (FolderMenu, FolderList) : null);
        });
        FolderList.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not { DataContext: FilesItem { IsFolder: true } item }
                || (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null)
                return;
            _menuFolder = item;
            var buttons = e.GetCurrentPoint(FolderList).Properties;
            if (buttons.IsRightButtonPressed)
                e.Handled = true;   // its menu, without listing it
            else if (buttons.IsLeftButtonPressed)
                folders.Pressed(e, item);
        }, RoutingStrategies.Tunnel, handledEventsToo: true);

        var playlists = new DragStarter(LibraryList, () => IsDragging, (item, pointer, at, held) =>
        {
            if (!_busy && item is LibraryItem playlist)
                StartDrag(IntoPlaylistFolder(playlist), pointer, at, held ? (PlaylistMenu, LibraryList) : null);
        });
        LibraryList.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not { DataContext: LibraryItem item }
                || (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null)
                return;
            _menuItem = item;
            var buttons = e.GetCurrentPoint(LibraryList).Properties;
            if (buttons.IsRightButtonPressed)
                e.Handled = true;   // its menu, without opening it
            else if (buttons.IsLeftButtonPressed && item.Kind is LibraryItemKind.Folder or LibraryItemKind.Playlist or LibraryItemKind.Playlists)
                playlists.Pressed(e, item);
        }, RoutingStrategies.Tunnel, handledEventsToo: true);

        AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (_drag is null)
                return;
            UpdateDrag(e.GetPosition(this));
            e.Handled = true;
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, OnDropped, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerCaptureLostEvent, (_, e) =>
        {
            if (_drag is not null && e.Pointer == _dragPointer)
                EndDrag();
        });
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (_drag is null || e.Key != Key.Escape)
                return;
            EndDrag();
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        _treeScroll.Tick += (_, _) => ScrollList();
        Closed += (_, _) => EndDrag();
    }

    private static object? Folder(object line) => line is FilesItem { IsFolder: true } ? line : null;

    private string FolderShown(object into) => FolderNames.Shown(((FilesItem)into).Path, _musicFolders);

    private MoveDrag IntoFolder(IReadOnlyList<SongRow> songs)
    {
        var whyNot = WhyNotSongs(songs);
        return new MoveDrag(These(songs), FolderList, Folder, into => whyNot(((FilesItem)into).Path), FolderShown, into => MoveSongsAsync(songs, ((FilesItem)into).Path));
    }

    private MoveDrag IntoPlaylist(IReadOnlyList<SongRow> songs)
    {
        string? held = WhyNotMark(songs);
        return new MoveDrag(These(songs), LibraryList, line => line is LibraryItem { Kind: LibraryItemKind.Playlist } ? line : null,
            into => ((LibraryItem)into).Playlist switch
            {
                { IsSmart: true } smart => $"{smart.Name} fills itself: it's a smart playlist.",
                { Follows: { } follows } theirs => $"{theirs.Name} comes from {follows}: add songs there.",
                _ => held,
            },
            into => ((LibraryItem)into).Name,
            into =>
            {
                PutIn(songs, ((LibraryItem)into).Playlist!, on: true);
                return Marking;
            }) { Order = _at.Playlist is not null ? songs : null };
    }

    /// <summary>A playlist or a folder of them goes into a folder, by it or by what's in it, or onto the heading for the top.</summary>
    private MoveDrag IntoPlaylistFolder(LibraryItem item)
    {
        string? held = WhyNotPlaylists();
        var within = item.Kind == LibraryItemKind.Folder ? FoldersWithin(item.Id) : [];
        long? now = FolderHolding(item);
        static long? IdOf(object into) => into is LibraryItem { Kind: LibraryItemKind.Folder } folder ? folder.Id : null;
        return new MoveDrag(item.Name, item.Kind == LibraryItemKind.Playlists ? null : LibraryList,
            line => line switch
            {
                LibraryItem { Kind: LibraryItemKind.Playlists or LibraryItemKind.Folder } => line,
                LibraryItem { Playlist.FolderId: { } f } => LibraryItems.FirstOrDefault(i => i.Kind == LibraryItemKind.Folder && i.Id == f),
                LibraryItem { Kind: LibraryItemKind.Playlist } => _playlistsItem,
                _ => null,
            },
            into => IdOf(into) is { } f && within.Contains(f) ? $"{item.Name} can't go inside itself." : IdOf(into) == now ? $"It's in {FolderPath(now)} already." : held,
            into => FolderPath(IdOf(into)),
            into =>
            {
                MovePlaylistTo(item, IdOf(into));
                return Marking;
            });
    }

    private void StartDrag(MoveDrag drag, IPointer? pointer, Point at, (ContextMenu, Control)? menu)
    {
        EndDrag();
        (_drag, _dragPointer, _dragStart, _dragMenu) = (drag, pointer, at, menu);
        _dragByFinger = pointer is { Type: not PointerType.Mouse };
        pointer?.Capture(this);
        if (drag.Onto is not null && OverlayLayer.GetOverlayLayer(this) is { } layer)
        {
            _dragWhere = new TextBlock { FontWeight = FontWeight.SemiBold, MaxWidth = 340, TextTrimming = TextTrimming.CharacterEllipsis };
            _dragWhy = new TextBlock { Classes = { "muted" }, FontSize = 11.5, MaxWidth = 340, TextWrapping = TextWrapping.Wrap, IsVisible = false };
            _dragTag = new Border { Classes = { "drag-tag" }, IsHitTestVisible = false, Child = new StackPanel { Spacing = 2, Children = { _dragWhere, _dragWhy } } };
            layer.Children.Add(_dragTag);
        }
        UpdateDrag(at);
    }

    /// <summary>The drag is over (dropped, Escape, or the pointer taken away): nothing is outlined.</summary>
    private void EndDrag()
    {
        if (_drag is null)
            return;
        var pointer = _dragPointer;
        (_drag, _dragPointer, _dragMenu) = (null, null, null);
        if (pointer?.Captured == this)
            pointer.Capture(null);
        if (_dragTag is { } tag)
            (tag.Parent as Panel)?.Children.Remove(tag);
        (_dragTag, _dragWhere, _dragWhy) = (null, null, null);
        Outline(null);
        OrderLine.IsVisible = false;
        (_dropOn, _dropAt) = (null, null);
        Rest(null);
        _treeScroll.Stop();
    }

    private void UpdateDrag(Point at)
    {
        if (_drag is not { Onto: { } list } drag)
            return;
        _dragAt = at;
        var over = list.IsEffectivelyVisible && IsOver(list, at) ? list.GetRealizedContainers().OfType<ListBoxItem>().FirstOrDefault(c => IsOver(c, at))?.DataContext : null;
        object? target = over is null ? null : drag.Target(over);
        string? why = target is null ? null : drag.WhyNot(target);
        _dropOn = why is null ? target : null;
        Outline(_dropOn is null ? null : list.ContainerFromItem(_dropOn) as ListBoxItem);
        Rest(over);
        var place = drag.Order is null ? null : PlaceAt(at);
        if (place is not null)
            why = WhyNotOrder();
        _dropAt = place is { } there && why is null ? (there.Beside, there.After) : null;
        OrderLine.IsVisible = _dropAt is not null;
        if (_dropAt is not null)
            OrderLine.Margin = new Thickness(0, Math.Max(0, place!.Value.Y - 1.5), 0, 0);
        if (_dragWhere is { } where && _dragWhy is { } reason && _dragTag is { } tag)
        {
            where.Text = _dropOn is null ? drag.What : $"{drag.What} → {drag.Where(_dropOn)}";
            (reason.Text, reason.IsVisible) = (why, why is not null);
            // Above a finger, so it isn't hidden; beside a mouse pointer.
            tag.Measure(Size.Infinity);
            var size = tag.DesiredSize;
            Canvas.SetLeft(tag, Math.Clamp(_dragByFinger ? at.X - size.Width / 2 : at.X + 16, 0, Math.Max(0, Bounds.Width - size.Width)));
            Canvas.SetTop(tag, Math.Clamp(_dragByFinger ? at.Y - size.Height - 34 : at.Y + 14, 0, Math.Max(0, Bounds.Height - size.Height)));
        }
        Control scrolls = drag.Order is not null && IsOver(SongGrid, at) ? SongGrid : list;
        double y = this.TranslatePoint(at, scrolls)?.Y ?? 0;
        _treeScrollStep = !IsOver(scrolls, at) ? 0 : y < EdgeZone ? -EdgeStep : y > scrolls.Bounds.Height - EdgeZone ? EdgeStep : 0;
        _treeScroll.IsEnabled = _treeScrollStep != 0;
    }

    private bool IsOver(Control control, Point at) => this.TranslatePoint(at, control) is { } p && new Rect(control.Bounds.Size).Contains(p);

    private void Outline(ListBoxItem? line)
    {
        if (_dropLine != line)
            _dropLine?.Classes.Remove("drop");
        _dropLine = line;
        line?.Classes.Set("drop", true);
    }

    /// <summary>A closed folder opens when it's rested on, to reach those in it.</summary>
    private void Rest(object? on)
    {
        if (ReferenceEquals(on, _restingOn))
            return;
        _rest?.Cancel();
        (_rest, _restingOn) = (null, on);
        if (on is not (FilesItem { CanOpen: true, IsExpanded: false } or LibraryItem { Folds: true, IsExpanded: false }))
            return;
        var rest = _rest = new CancellationTokenSource();
        Task.Delay(RestTime, rest.Token).ContinueWith(_ => Dispatcher.UIThread.Post(async () =>
        {
            if (rest.IsCancellationRequested || _drag is null)
                return;
            if (on is FilesItem folder)
                await FoldAsync(folder, open: true);
            else if (on is LibraryItem item)
                Fold(item, open: true);
            UpdateDrag(_dragAt);
        }), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
    }

    private void ScrollList()
    {
        if (_drag is not { Onto: { } list } drag)
            return;
        if (drag.Order is not null && IsOver(SongGrid, _dragAt))
        {
            // A song further each time.
            var (all, shown) = (Songs.ToList(), ShownRows());
            if (shown.Count == 0)
                return;
            int next = _treeScrollStep < 0 ? shown[0].Index - 1 : shown[^1].Index + 1;
            SongGrid.ScrollIntoView(all[Math.Clamp(next, 0, all.Count - 1)], null);
            UpdateDrag(_dragAt);
            return;
        }
        if (list.FindDescendantOfType<ScrollViewer>() is not { } scroller)
            return;
        scroller.Offset = new Vector(scroller.Offset.X, Math.Clamp(scroller.Offset.Y + _treeScrollStep, 0, Math.Max(0, scroller.Extent.Height - scroller.Viewport.Height)));
        UpdateDrag(_dragAt);   // another folder is under the pointer now
    }

    private async void OnDropped(object? sender, PointerReleasedEventArgs e)
    {
        if (_drag is not { } drag)
            return;
        e.Handled = true;
        var at = e.GetPosition(this);
        UpdateDrag(at);
        var (into, place, menu) = (_dropOn, _dropAt, _dragMenu);
        string? why = into is null && place is null ? _dragWhy?.Text : null;
        EndDrag();
        if (menu is { } held && ((Vector)(at - _dragStart)).Length <= DragStarter.HoldTolerance)
        {
            held.Menu.Open(held.Target);
            return;
        }
        if (into is not null)
            await drag.Drop(into);
        else if (place is { } there)
            Reorder(drag.Order!, there.Beside, there.After);
        else if (why is not null)
            StatusText.Text = why;
    }
}
