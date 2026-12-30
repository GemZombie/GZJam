using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.GestureRecognizers;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace GZJam.UI;

/// <summary>
/// Watches presses on one list (GZJam's library, queue and history; GZCrate's songs and folders) and
/// starts a drag when a press turns into one:
/// <list type="bullet">
/// <item>A mouse drags as soon as it moves a few pixels.</item>
/// <item>A finger or pen drags on a mostly sideways swipe (toward the queue and decks), or from a
/// drag handle; an up-and-down swipe scrolls the list.</item>
/// <item>A finger held still for a moment picks the song up: it then drags in any direction (up
/// to a deck, say). Lifted without moving, it opens the list's menu instead, as a right-click
/// would.</item>
/// </list>
/// Found by driving GZJam with real Windows touch input: the list's own touch scrolling took the
/// finger after 5 px, before a drag could be recognized (see <see cref="LetDragsDecideFirst"/>),
/// and a finger's press didn't always select its row, so the drag now carries the row under the
/// finger (with the rest of the selection if that row is selected).
/// </summary>
public sealed class DragStarter
{
    /// <summary>How long a finger stays still to pick a song up.</summary>
    public static readonly TimeSpan HoldTime = TimeSpan.FromMilliseconds(350);

    /// <summary>How far (px) a finger may wander and still count as held still.</summary>
    public const double HoldTolerance = 10;

    private readonly Control _list;
    private readonly Func<bool> _isDragging;
    private readonly Action<object, IPointer?, Point, bool> _start;
    private CancellationTokenSource? _hold;

    private IPointer? _pointer;
    private object? _item;
    private Point _pressedAt;
    private bool _fromHandle;

    /// <param name="isDragging">Whether the window is dragging something already.</param>
    /// <param name="start">Starts dragging the item pressed: its pointer, where it is in the window, and
    /// whether a held finger picked it up (let go without moving, it opens the list's menu instead).</param>
    public DragStarter(Control list, Func<bool> isDragging, Action<object, IPointer?, Point, bool> start)
    {
        _list = list;
        _isDragging = isDragging;
        _start = start;
        list.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        list.AddHandler(InputElement.PointerReleasedEvent, (_, _) => Reset(), RoutingStrategies.Tunnel, handledEventsToo: true);
        // Once the list scrolls under the finger it keeps the finger's moves to itself: the press
        // is a scroll now, not a drag or a pick-up.
        list.AddHandler(InputElement.ScrollGestureEvent, (_, _) => Reset(), RoutingStrategies.Bubble, handledEventsToo: true);
        // A long press would open the menu while the finger is still down, ending the drag before
        // it starts; the menu opens when a held finger lifts instead (see the drag in MainWindow).
        list.AddHandler(Control.ContextRequestedEvent, (_, e) =>
        {
            if ((_pointer is { Type: not PointerType.Mouse }) || _isDragging())
                e.Handled = true;
        }, RoutingStrategies.Tunnel);
    }

    /// <summary>A left press (or a finger) on <paramref name="item"/>: maybe the start of a drag.</summary>
    public void Pressed(PointerPressedEventArgs e, object item, bool fromHandle = false)
    {
        _pointer = e.Pointer;
        _item = item;
        _pressedAt = e.GetPosition(_list);
        _fromHandle = fromHandle;
        if (e.Pointer.Type != PointerType.Mouse)
        {
            LetDragsDecideFirst(e.Source as Visual);
            var hold = _hold = new CancellationTokenSource();
            Task.Delay(HoldTime, hold.Token).ContinueWith(_ => Dispatcher.UIThread.Post(() =>
            {
                if (!hold.IsCancellationRequested)
                    OnHeld();
            }), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
        }
    }

    /// <summary>
    /// The list's touch scrolling starts after 5 px of movement, either way, and from then on keeps
    /// the finger's moves to itself: a drag could never be recognized (it takes 14 px). So the
    /// list's scrolling waits a little longer than the drag decision does: a sideways swipe becomes
    /// a drag first, and an up-and-down one is handed to the list to scroll.
    /// </summary>
    private void LetDragsDecideFirst(Visual? pressed)
    {
        for (Visual? v = pressed; v is not null && v != _list.GetVisualParent(); v = v.GetVisualParent())
        {
            if (v is not InputElement element)
                continue;
            foreach (var scroller in element.GestureRecognizers.OfType<ScrollGestureRecognizer>())
                scroller.ScrollStartDistance = ScrollStartDistance;
        }
    }

    /// <summary>How far a finger moves before the list scrolls: just past the drag decision.</summary>
    private const int ScrollStartDistance = (int)DragIntent.TouchThreshold + 4;

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_pointer is null || e.Pointer != _pointer || _isDragging())
            return;
        var point = e.GetCurrentPoint(_list);
        if (!point.Properties.IsLeftButtonPressed)
        {
            Reset();
            return;
        }
        Vector moved = point.Position - _pressedAt;
        if (moved.Length > HoldTolerance)
            CancelHold();
        switch (DragIntent.Evaluate(e.Pointer.Type, moved, _fromHandle))
        {
            case DragIntent.Decision.Wait:
                return;
            case DragIntent.Decision.Cancel:
                Reset();   // a scroll: the list's own touch scrolling takes over from here
                return;
        }
        Start(e.GetPosition(TopLevel.GetTopLevel(_list)), held: false);
    }

    private void OnHeld()
    {
        _hold = null;
        if (_pointer is not null && TopLevel.GetTopLevel(_list) is { } window && _list.TranslatePoint(_pressedAt, window) is { } at)
            Start(at, held: true);
    }

    private void Start(Point at, bool held)
    {
        IPointer? pointer = _pointer;
        object? item = _item;
        Reset();
        if (item is not null)
            _start(item, pointer, at, held);
    }

    private void CancelHold()
    {
        _hold?.Cancel();
        _hold = null;
    }

    private void Reset()
    {
        CancelHold();
        _pointer = null;
        _item = null;
    }
}
