using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace GZCrate.App;

/// <summary>
/// A recording drawn (#523), with a line for each mark: its start, each split, numbered with the
/// song after it, and its end. All of it, or a few seconds of it to put a split just right. A mark
/// is dragged by the mouse or a finger; anywhere else moves the place to play from.
/// </summary>
internal sealed class SplitWave : Control
{
    /// <summary>How near a mark is taken hold of, in pixels: a finger is wide.</summary>
    private const double Near = 12;

    private const double Flag = 15;   // the strip above the wave, with the marks' numbers

    private readonly Lazy<Cursor> _moves = new(() => new Cursor(StandardCursorType.SizeWestEast));
    private int _dragged = -1;
    private double _grabbedAt;

    public SplitWave()
    {
        ClipToBounds = true;
        Focusable = true;
        AutomationProperties.SetName(this, "The recording");
    }

    public RecordedSound? Sound { get; set; }

    /// <summary>Its songs; null while it's being recorded.</summary>
    public SongSplits? Splits { get; set; }

    /// <summary>The songs left out, by their place: drawn as the silence is.</summary>
    public Func<int, bool> IsLeftOut { get; set; } = _ => false;

    /// <summary>What's drawn, in frames.</summary>
    public (double From, double To) View { get; set; }

    /// <summary>Where it plays from, or is playing, in frames.</summary>
    public double At { get; set; }

    /// <summary>The mark chosen; -1 for none.</summary>
    public int Chosen { get; set; } = -1;

    /// <summary>A mark was taken hold of.</summary>
    public event Action<int>? MarkChosen;

    /// <summary>A mark is dragged to a frame.</summary>
    public event Action<int, int>? MarkMoved;

    /// <summary>Somewhere else was clicked.</summary>
    public event Action<int>? PlaceChosen;

    /// <summary>A drag is over.</summary>
    public event Action? Dropped;

    internal double XOf(double frame) => (frame - View.From) / Math.Max(1, View.To - View.From) * Bounds.Width;

    private double FrameOf(double x) => View.From + x / Math.Max(1, Bounds.Width) * (View.To - View.From);

    private IBrush Brush(string key) => this.TryFindResource(key, ActualThemeVariant, out var brush) && brush is IBrush b ? b : Brushes.Gray;

    public override void Render(DrawingContext context)
    {
        var all = new Rect(Bounds.Size);
        context.FillRectangle(Brush("FieldBrush"), all);
        if (Sound is not { } sound || Bounds.Width < 1)
            return;

        IBrush kept = Brush("MutedBrush"), left = Brush("LineBrush"), text = Brush("TextBrush"), changed = Brush("ChangedBrush");
        double middle = Flag + (Bounds.Height - Flag) / 2, tall = (Bounds.Height - Flag) / 2 - 2;
        var peaks = new float[(int)Math.Ceiling(Bounds.Width)];
        double each = (View.To - View.From) / peaks.Length;
        sound.Peaks(View.From, View.To, peaks);
        float top = Math.Max(0.05f, sound.Peak);
        int song = 0;
        for (int x = 0; x < peaks.Length; x++)
        {
            double frame = View.From + (x + 0.5) * each;
            if (frame < 0 || frame > sound.Frames)
                continue;
            bool saved = true;
            if (Splits is { } splits)
            {
                while (song < splits.Songs.Count && splits.Songs[song].End <= frame)
                    song++;
                saved = song < splits.Songs.Count && splits.Songs[song].Start <= frame && !IsLeftOut(song);
            }
            double half = Math.Max(0.5, peaks[x] / top * tall);
            context.FillRectangle(saved ? kept : left, new Rect(x, middle - half, 1, half * 2));
        }

        if (Splits is not { } marks)
            return;
        double at = XOf(At);
        context.FillRectangle(text, new Rect(Math.Round(at) - 0.5, Flag, 1, Bounds.Height - Flag));
        for (int i = 0; i < marks.Marks.Count; i++)
        {
            double x = Math.Round(XOf(marks.Marks[i]));
            if (x < -30 || x > Bounds.Width + 30)
                continue;
            if (Math.Abs(x) < 1 || Math.Abs(x - Bounds.Width) < 1)
                x = Math.Clamp(x, 1, Bounds.Width - 1);   // the whole recording's start and end: a line as wide as the others
            bool chosen = i == Chosen;
            var line = chosen ? changed : Brush("DimBrush");
            context.FillRectangle(line, new Rect(x - 1, 0, 2, Bounds.Height));
            bool end = i == marks.Marks.Count - 1;
            string label = end ? "End" : (i + 1).ToString(CultureInfo.CurrentCulture);
            var words = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, weight: FontWeight.SemiBold), 10.5, Brush("FieldBrush"));
            double wide = words.Width + 8;
            var flag = new Rect(end ? x - wide : x, 0, wide, Flag - 1);
            context.FillRectangle(line, flag);
            context.DrawText(words, new Point(flag.X + 4, (Flag - 1 - words.Height) / 2));
        }
    }

    /// <summary>The mark within reach of a place, the nearest; -1 for none. Its number counts as it.</summary>
    internal int MarkAt(Point point)
    {
        if (Splits is not { } splits)
            return -1;
        int nearest = -1;
        double best = Near;
        for (int i = 0; i < splits.Marks.Count; i++)
        {
            double x = XOf(splits.Marks[i]), away = Math.Abs(point.X - x);
            if (point.Y < Flag && (i == splits.Marks.Count - 1 ? point.X < x && point.X > x - 30 : point.X > x && point.X < x + 18))
                away = Math.Min(away, 1);
            if (away < best || nearest < 0 && away <= best)
                (nearest, best) = (i, away);
        }
        return nearest;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Splits is null || Sound is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        Focus();
        var point = e.GetPosition(this);
        e.Pointer.Capture(this);
        e.Handled = true;
        int mark = MarkAt(point);
        if (mark >= 0)
        {
            _dragged = mark;
            _grabbedAt = point.X - XOf(Splits.Marks[mark]);   // it moves with the pointer, never to it
            MarkChosen?.Invoke(mark);
        }
        else
            PlaceChosen?.Invoke((int)Math.Clamp(FrameOf(point.X), 0, Sound.Frames));
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetPosition(this);
        if (_dragged >= 0 && e.Pointer.Captured == this)
        {
            double x = point.X - _grabbedAt;
            if (Splits is { } splits && Math.Abs(x - XOf(splits.Marks[_dragged])) >= 1)
                MarkMoved?.Invoke(_dragged, (int)Math.Round(FrameOf(x)));
            return;
        }
        Cursor = MarkAt(point) >= 0 ? _moves.Value : null;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_dragged < 0)
            return;
        _dragged = -1;
        Dropped?.Invoke();
    }
}
