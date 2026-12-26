using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;

namespace GZCrate.App;

/// <summary>
/// How loud a source is (#523): a row of LEDs for each side, from -48 dB to the top, green, amber
/// for the last 9 dB and red for the last 2. The loudest stays lit for a moment.
/// </summary>
internal sealed class LevelMeter : Control
{
    private const double Lowest = -48, Amber = -9, Red = -2;
    private const double FallsDbASecond = 24;
    private const long HoldsMs = 1200;

    private static readonly IBrush Green = new SolidColorBrush(Color.Parse("#35A853")), Yellow = new SolidColorBrush(Color.Parse("#E8A317")), Top = new SolidColorBrush(Color.Parse("#E5392E"));

    private readonly double[] _level = [Lowest, Lowest], _held = [Lowest, Lowest];
    private readonly long[] _heldAt = [0, 0];
    private long _shownAt;

    public LevelMeter() => AutomationProperties.SetName(this, "Level");

    /// <summary>The loudest sample of each side since the last time, 0 to 1.</summary>
    public void Show(float left, float right)
    {
        long now = Environment.TickCount64;
        double fall = Math.Min(1, (now - _shownAt) / 1000.0) * FallsDbASecond;
        _shownAt = now;
        for (int side = 0; side < 2; side++)
        {
            double db = 20 * Math.Log10(Math.Max(side == 0 ? left : right, 1e-6));
            _level[side] = Math.Max(Lowest, Math.Max(db, _level[side] - fall));
            if (db >= _held[side] || now - _heldAt[side] > HoldsMs)
                (_held[side], _heldAt[side]) = (Math.Max(Lowest, db), now);
        }
        InvalidateVisual();
    }

    /// <summary>Dark again: nothing is listened to.</summary>
    public void Clear()
    {
        Array.Fill(_level, Lowest);
        Array.Fill(_held, Lowest);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        const double Each = 6, Space = 2;
        var off = this.TryFindResource("LineBrush", ActualThemeVariant, out var found) ? found as IBrush : Brushes.Gray;
        int leds = Math.Max(1, (int)((Bounds.Width + Space) / (Each + Space)));
        double height = Math.Floor((Bounds.Height - 3) / 2);
        for (int side = 0; side < 2; side++)
        {
            for (int i = 0; i < leds; i++)
            {
                double db = Lowest * (1 - (i + 1.0) / leds), under = Lowest * (1 - (double)i / leds);   // lit once the level is past its start
                bool lit = _level[side] > under || _held[side] > under && _held[side] <= db;
                context.FillRectangle(!lit ? off! : db > Red ? Top : db > Amber ? Yellow : Green, new Rect(i * (Each + Space), side * (height + 3), Each, height));
            }
        }
    }
}
