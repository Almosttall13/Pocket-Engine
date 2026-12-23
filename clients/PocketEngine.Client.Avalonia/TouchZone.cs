using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace PocketEngine.Client.Avalonia;

/// <summary>A button drawn smaller than a fingertip in an area that takes the touch, so a tap just beside it presses it too: the board's menu button, the discard piles and the edge tabs.</summary>
internal sealed class TouchZone : Panel
{
    private readonly Button _button;
    private readonly Func<Size, Rect> _drawn;

    /// <param name="drawn">Where the button is drawn in an area of this size.</param>
    public TouchZone(Button button, Func<Size, Rect> drawn)
    {
        _button = button; _drawn = drawn;
        Background = Brushes.Transparent; Children.Add(button);
        Tapped += (_, e) =>
        {
            if (e.Source is Visual source && (source == button || button.IsVisualAncestorOf(source))) return;
            e.Handled = true; button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
    }

    /// <summary>A round button in the middle, this share of the area's width across.</summary>
    public static Rect Round(Size zone, double share)
    {
        double d = Math.Min(zone.Height, zone.Width * share);
        return new((zone.Width - d) / 2, (zone.Height - d) / 2, d, d);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (double.IsFinite(availableSize.Width) && double.IsFinite(availableSize.Height)) _button.Measure(_drawn(availableSize).Size);
        return default;
    }
    protected override Size ArrangeOverride(Size finalSize)
    {
        _button.Arrange(_drawn(finalSize));
        return finalSize;
    }
}
