using Avalonia;
using Avalonia.Controls;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// Holds one overlay control in the middle across; at the height of an anchor point when there is one (the Active card that enlarges in place,
/// whose spot is a little off the middle to make room for End Turn) or in the middle down otherwise, always kept inside the panel's margin. Empty space is not hit-testable, so a tap there reaches the backdrop behind.
/// </summary>
public sealed class AnchorPanel : Panel
{
    private static readonly double Edge = OverlaySurface.Inspection.Margin;
    private readonly Control _child;
    private readonly Func<Point?>? _anchor;
    public AnchorPanel(Control child, Func<Point?>? anchor)
    {
        _child = child; _anchor = anchor;
        Children.Add(child);
    }
    protected override Size MeasureOverride(Size availableSize)
    {
        _child.Measure(new Size(Math.Max(0, availableSize.Width - Edge * 2), Math.Max(0, availableSize.Height - Edge * 2)));
        return availableSize;
    }
    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = _child.DesiredSize;
        double middle = _anchor?.Invoke()?.Y ?? finalSize.Height / 2;
        double x = Math.Clamp((finalSize.Width - size.Width) / 2, Edge, Math.Max(Edge, finalSize.Width - Edge - size.Width));
        double y = Math.Clamp(middle - size.Height / 2, Edge, Math.Max(Edge, finalSize.Height - Edge - size.Height));
        _child.Arrange(new Rect(x, y, size.Width, size.Height));
        return finalSize;
    }
}
