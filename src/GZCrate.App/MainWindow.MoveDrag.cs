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
/// Dragging songs or a folder onto a folder in Files (#564), by mouse or finger, moved by GZCrate itself
/// as in GZJam: a tag says what goes where, the folder under it is outlined, one that's closed
/// opens when rested on, and the folders scroll near their top and bottom. A finger held still
/// picks a song up in any list; let go without moving, it opens the menu.
/// </summary>
public partial class MainWindow
{
    /// <param name="Goes">It can be dropped somewhere: Library has no folders to drop on.</param>
    private sealed record MoveDrag(string What, IReadOnlyList<SongRow> Songs, string? Folder, bool Goes, Func<string, string?> WhyNot);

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
    private FilesItem? _dropFolder, _restingOn;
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
            if (_busy || _pressedSongs.Count == 0 || !_files && !held)
                return;
            _pressedInSelection = null;
            if (!_pressedSongs.All(_selected.Contains) && _pressedSongs.Count <= MostChosenAgain)
                SelectSongs(_pressedSongs.Select(s => s.Path).ToHashSet(StringComparer.Ordinal));
            StartDrag(new MoveDrag(These(_pressedSongs), _pressedSongs, null, _files, WhyNotSongs(_pressedSongs)), pointer, at, held ? (SongMenu, SongGrid) : null);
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
            if (_files && among && _selected.Count > 1 && e.Pointer.Type == PointerType.Mouse && e.ClickCount == 1)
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
            StartDrag(new MoveDrag(folder.Name, [], folder.Path, folder.Kind == FilesItemKind.Folder, WhyNotFolder(folder.Path)), pointer, at, held ? (FolderMenu, FolderList) : null);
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
        _treeScroll.Tick += (_, _) => ScrollFolders();
        Closed += (_, _) => EndDrag();
    }

    private void StartDrag(MoveDrag drag, IPointer? pointer, Point at, (ContextMenu, Control)? menu)
    {
        EndDrag();
        (_drag, _dragPointer, _dragStart, _dragMenu) = (drag, pointer, at, menu);
        _dragByFinger = pointer is { Type: not PointerType.Mouse };
        pointer?.Capture(this);
        if (drag.Goes && OverlayLayer.GetOverlayLayer(this) is { } layer)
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
        _dropFolder = null;
        Rest(null);
        _treeScroll.Stop();
    }

    private void UpdateDrag(Point at)
    {
        if (_drag is not { Goes: true } drag)
            return;
        _dragAt = at;
        var line = FolderList.IsEffectivelyVisible && IsOver(FolderList, at)
            ? FolderList.GetRealizedContainers().OfType<ListBoxItem>().FirstOrDefault(c => c.DataContext is FilesItem { IsFolder: true } && IsOver(c, at)) : null;
        var folder = line?.DataContext as FilesItem;
        string? why = folder is null ? null : drag.WhyNot(folder.Path);
        _dropFolder = why is null ? folder : null;
        Outline(why is null ? line : null);
        Rest(folder);
        if (_dragWhere is { } where && _dragWhy is { } reason && _dragTag is { } tag)
        {
            where.Text = _dropFolder is null ? drag.What : $"{drag.What} → {FolderNames.Shown(_dropFolder.Path, _musicFolders)}";
            (reason.Text, reason.IsVisible) = (why, why is not null);
            // Above a finger, so it isn't hidden; beside a mouse pointer.
            tag.Measure(Size.Infinity);
            var size = tag.DesiredSize;
            Canvas.SetLeft(tag, Math.Clamp(_dragByFinger ? at.X - size.Width / 2 : at.X + 16, 0, Math.Max(0, Bounds.Width - size.Width)));
            Canvas.SetTop(tag, Math.Clamp(_dragByFinger ? at.Y - size.Height - 34 : at.Y + 14, 0, Math.Max(0, Bounds.Height - size.Height)));
        }
        double y = this.TranslatePoint(at, FolderList)?.Y ?? 0;
        _treeScrollStep = !IsOver(FolderList, at) ? 0 : y < EdgeZone ? -EdgeStep : y > FolderList.Bounds.Height - EdgeZone ? EdgeStep : 0;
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
    private void Rest(FilesItem? on)
    {
        if (ReferenceEquals(on, _restingOn))
            return;
        _rest?.Cancel();
        (_rest, _restingOn) = (null, on);
        if (on is not { CanOpen: true, IsExpanded: false })
            return;
        var rest = _rest = new CancellationTokenSource();
        Task.Delay(RestTime, rest.Token).ContinueWith(_ => Dispatcher.UIThread.Post(async () =>
        {
            if (rest.IsCancellationRequested || _drag is null)
                return;
            await FoldAsync(on, open: true);
            UpdateDrag(_dragAt);
        }), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
    }

    private void ScrollFolders()
    {
        if (_drag is null || FolderList.FindDescendantOfType<ScrollViewer>() is not { } scroller)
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
        var (into, menu) = (_dropFolder, _dragMenu);
        string? why = into is null ? _dragWhy?.Text : null;
        EndDrag();
        if (menu is { } held && ((Vector)(at - _dragStart)).Length <= DragStarter.HoldTolerance)
        {
            held.Menu.Open(held.Target);
            return;
        }
        if (into is null)
        {
            if (why is not null)
                StatusText.Text = why;
        }
        else if (drag.Folder is { } folder)
            await MoveFolderAsync(folder, into.Path);
        else
            await MoveSongsAsync(drag.Songs, into.Path);
    }
}
