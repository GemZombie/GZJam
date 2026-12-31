using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace GZCrate.App;

/// <summary>
/// A recording drawn (#523), with a line for each mark: its start, each split, numbered with the
/// song after it, and its end. All of it, or a few seconds of it to put a split just right, where
/// each song's own start and end have a grip at the bottom too (#526). A mark or a grip is dragged
/// by the mouse or a finger; anywhere else moves the place to play from. A song to trim has only its
/// START and END, as handles with their names on (#589), and its cues.
/// </summary>
internal sealed class SplitWave : Control
{
    /// <summary>How near a mark is taken hold of, in pixels: a finger is wide.</summary>
    private const double Near = 12;

    /// <summary>The strip above the wave, with the marks' numbers, or a song's START and END, as tall as a finger needs.</summary>
    private double Flag => HasHandles ? 26 : 15;

    private readonly Lazy<Cursor> _moves = new(() => new Cursor(StandardCursorType.SizeWestEast));
    /// <summary>The grips on a song's start and end: into the song, so those of two songs that touch are side by side.</summary>
    private const double GripWide = 11, GripTall = 18;

    private int _dragged = -1;
    private SongEdge? _draggedEdge;
    private double _grabbedAt;

    public SplitWave()
    {
        ClipToBounds = true;
        Focusable = true;
        AutomationProperties.SetName(this, "The recording");
    }

    public SoundPicture? Sound { get; set; }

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

    /// <summary>The splits are drawn, and can be taken hold of: not when it's one song.</summary>
    public bool HasMarks { get; set; } = true;

    /// <summary>The song's cues: where, and their numbers.</summary>
    public IReadOnlyList<(double Frame, int Number)> Cues { get; set; } = [];

    /// <summary>Each song's start and end can be taken hold of: in the closer look.</summary>
    public bool HasEdges { get; set; }

    /// <summary>It's one song to trim: its start and end are handles over the wave, START and END.</summary>
    public bool HasHandles { get; set; }

    /// <summary>The song's start or end chosen; null for none.</summary>
    public SongEdge? ChosenEdge { get; set; }

    /// <summary>A mark was taken hold of.</summary>
    public event Action<int>? MarkChosen;

    /// <summary>A mark is dragged to a frame.</summary>
    public event Action<int, int>? MarkMoved;

    /// <summary>A song's start or end was taken hold of.</summary>
    public event Action<SongEdge>? EdgeChosen;

    /// <summary>A song's start or end is dragged to a frame.</summary>
    public event Action<SongEdge, int>? EdgeMoved;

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
            double fade = 1;
            if (Splits is { } splits)
            {
                while (song < splits.Songs.Count && splits.Songs[song].End <= frame)
                    song++;
                saved = song < splits.Songs.Count && splits.Songs[song].Start <= frame && !IsLeftOut(song);
                if (saved)
                {
                    var (start, end) = splits.Songs[song];
                    var (fadeIn, fadeOut) = splits.Fades[song];
                    fade = SongFade.At(frame - start, end - start, fadeIn, fadeOut);
                }
            }
            double half = Math.Max(0.5, peaks[x] / top * tall);
            if (!saved || fade < 1)
                context.FillRectangle(left, new Rect(x, middle - half, 1, half * 2));   // under a fade: what it takes away
            if (saved)
                context.FillRectangle(kept, new Rect(x, middle - Math.Max(0.5, half * fade), 1, Math.Max(1, half * fade * 2)));
        }

        if (Splits is not { } marks)
            return;
        double at = XOf(At);
        context.FillRectangle(text, new Rect(Math.Round(at) - 0.5, Flag, 1, Bounds.Height - Flag));
        foreach (var (frame, number) in Cues)
        {
            var (first, last) = marks.Songs[0];
            var color = frame >= first && frame < last ? text : left;   // one cut off is drawn as what's around it
            double x = Math.Round(XOf(frame));
            context.FillRectangle(color, new Rect(x, HasHandles ? Flag : 0, 1, Bounds.Height));
            DrawFlag(context, number.ToString(CultureInfo.CurrentCulture), x, color, toLeft: false, HasHandles ? Bounds.Height - 14 : 0);
        }
        for (int i = 0; HasMarks && i < marks.Marks.Count; i++)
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
            DrawFlag(context, label, x, line, toLeft: end);
        }
        if (HasHandles)
        {
            foreach (bool isEnd in (bool[])[false, true])
            {
                var handle = HandleOf(isEnd);
                double x = Math.Round(XOf(marks.PlaceOf(new SongEdge(0, isEnd))));
                x = Math.Clamp(x, x < -2 || x > Bounds.Width + 2 ? double.MinValue : 1, x < -2 || x > Bounds.Width + 2 ? double.MaxValue : Bounds.Width - 1);   // at the song's very end: seen as wide as elsewhere
                context.FillRectangle(changed, new Rect(x - 1, 0, 2, Bounds.Height));
                context.DrawRectangle(changed, null, new RoundedRect(handle, 3));
                var name = HandleName(isEnd);
                context.DrawText(name, new Point(handle.X + (handle.Width - name.Width) / 2, handle.Y + (handle.Height - name.Height) / 2));
            }
            return;
        }
        if (!HasEdges)
            return;
        for (int i = 0; i < marks.Songs.Count; i++)
        {
            if (IsLeftOut(i))
                continue;
            foreach (bool isEnd in (bool[])[false, true])
            {
                var edge = new SongEdge(i, isEnd);
                var grip = GripOf(edge);
                if (grip.Right < 0 || grip.X > Bounds.Width)
                    continue;
                var color = edge == ChosenEdge ? changed : text;
                double wide = edge == ChosenEdge ? 2 : 1;
                context.FillRectangle(color, new Rect(isEnd ? grip.Right - wide : grip.X, Flag, wide, Bounds.Height - Flag));
                context.FillRectangle(color, grip);
                foreach (double line in (double[])[4, 7])   // ridges, as on a thing to pull
                    context.FillRectangle(Brush("FieldBrush"), new Rect(grip.X + line - (isEnd ? 0.5 : 0), grip.Y + 5, 1, GripTall - 10));
            }
        }
    }

    /// <summary>A mark's number, in the strip above the wave.</summary>
    private void DrawFlag(DrawingContext context, string label, double x, IBrush color, bool toLeft, double y = 0)
    {
        var words = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, weight: FontWeight.SemiBold), 10.5, Brush("FieldBrush"));
        double wide = words.Width + 8;
        var flag = new Rect(toLeft ? x - wide : x, y, wide, 14);
        context.FillRectangle(color, flag);
        context.DrawText(words, new Point(flag.X + 4, y + (14 - words.Height) / 2));
    }

    private FormattedText HandleName(bool isEnd) => new(isEnd ? "END" : "START", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
        new Typeface(FontFamily.Default, weight: FontWeight.Bold), 11, Brush("FieldBrush"));

    /// <summary>The START or END handle: on the side that's cut, or on the other where that has no room for it.</summary>
    internal Rect HandleOf(bool isEnd)
    {
        double x = XOf(Splits!.PlaceOf(new SongEdge(0, isEnd))), wide = HandleName(isEnd).Width + 18;
        bool left = isEnd ? x + wide > Bounds.Width : x - wide >= 0;
        return new Rect(left ? x - wide : x, 0, wide, Flag - 3);
    }

    /// <summary>Where a song's start or end is taken hold of.</summary>
    internal Rect GripOf(SongEdge edge)
    {
        double x = Math.Round(XOf(Splits!.PlaceOf(edge)));
        return new Rect(edge.IsEnd ? x - GripWide : x, Bounds.Height - GripTall, GripWide, GripTall);
    }

    /// <summary>
    /// The song's start or end within reach of a place, the nearest; null for none. Its grip counts
    /// before a split, and its line above that only where no split is as near.
    /// </summary>
    internal SongEdge? EdgeAt(Point point)
    {
        if (HasHandles && Splits is { } song)
        {
            // The handle itself, or its line anywhere down the wave; the nearer line where both are.
            var near = ((bool[])[false, true]).Select(isEnd => (IsEnd: isEnd, On: HandleOf(isEnd).Contains(point), Away: Math.Abs(point.X - XOf(song.PlaceOf(new SongEdge(0, isEnd))))))
                .Where(e => e.On || e.Away < Near).OrderByDescending(e => e.On).ThenBy(e => e.Away).ToList();
            return near.Count > 0 ? new SongEdge(0, near[0].IsEnd) : null;
        }
        if (!HasEdges || Splits is not { } splits || point.Y < Flag)
            return null;
        bool low = point.Y >= Bounds.Height - GripTall - 6;
        SongEdge? nearest = null;
        double best = low ? Near : Near / 2;
        for (int i = 0; i < splits.Songs.Count; i++)
        {
            if (IsLeftOut(i))
                continue;
            foreach (bool isEnd in (bool[])[false, true])
            {
                var edge = new SongEdge(i, isEnd);
                var grip = GripOf(edge);
                double away = low ? Math.Max(0, Math.Max(grip.X - point.X, point.X - grip.Right)) : Math.Abs(point.X - XOf(splits.PlaceOf(edge)));
                if (away < best)
                    (nearest, best) = (edge, away);
            }
        }
        return nearest is null || low || MarkAt(point) is not (>= 0 and var mark) || Math.Abs(point.X - XOf(splits.Marks[mark])) > best ? nearest : null;
    }

    /// <summary>The mark within reach of a place, the nearest; -1 for none. Its number counts as it.</summary>
    internal int MarkAt(Point point)
    {
        if (!HasMarks || Splits is not { } splits)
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
        if (EdgeAt(point) is { } edge)
        {
            _draggedEdge = edge;
            _grabbedAt = point.X - XOf(Splits.PlaceOf(edge));
            EdgeChosen?.Invoke(edge);
        }
        else if (mark >= 0)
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
        if (_draggedEdge is { } edge && e.Pointer.Captured == this)
        {
            double x = point.X - _grabbedAt;
            if (Splits is { } splits && edge.Song < splits.Songs.Count && Math.Abs(x - XOf(splits.PlaceOf(edge))) >= 1)
                EdgeMoved?.Invoke(edge, (int)Math.Round(FrameOf(x)));
            return;
        }
        Cursor = MarkAt(point) >= 0 || EdgeAt(point) is not null ? _moves.Value : null;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_dragged < 0 && _draggedEdge is null)
            return;
        (_dragged, _draggedEdge) = (-1, null);
        Dropped?.Invoke();
    }
}
