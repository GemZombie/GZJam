using Avalonia;
using Avalonia.Controls;

namespace GZCrate.App.Look;

/// <summary>The tag panel's fields (#550), one under another; two short ones in a row (year and track) share a line.</summary>
public sealed class FieldPanel : Panel
{
    private const double Gap = 10;

    protected override Size MeasureOverride(Size availableSize)
    {
        double height = 0;
        foreach (var (left, right) in Lines())
        {
            var each = right is null ? availableSize : availableSize.WithWidth(Half(availableSize.Width));
            left.Measure(each);
            right?.Measure(each);
            height += Math.Max(left.DesiredSize.Height, right?.DesiredSize.Height ?? 0);
        }
        return new Size(double.IsInfinity(availableSize.Width) ? Children.Select(c => c.DesiredSize.Width).DefaultIfEmpty().Max() : availableSize.Width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double y = 0;
        foreach (var (left, right) in Lines())
        {
            double height = Math.Max(left.DesiredSize.Height, right?.DesiredSize.Height ?? 0);
            double width = right is null ? finalSize.Width : Half(finalSize.Width);
            left.Arrange(new Rect(0, y, width, height));
            right?.Arrange(new Rect(width + Gap, y, width, height));
            y += height;
        }
        return finalSize;
    }

    private static double Half(double width) => Math.Max(0, (width - Gap) / 2);

    private static bool IsShort(Control child) => child.DataContext is TagField { IsShort: true };

    private IEnumerable<(Control Left, Control? Right)> Lines()
    {
        for (int i = 0; i < Children.Count; i++)
        {
            if (i + 1 < Children.Count && IsShort(Children[i]) && IsShort(Children[i + 1]))
                yield return (Children[i], Children[++i]);
            else
                yield return (Children[i], null);
        }
    }
}
