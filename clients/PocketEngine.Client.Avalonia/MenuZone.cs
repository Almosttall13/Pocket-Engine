using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace PocketEngine.Client.Avalonia;

/// <summary>The menu button's zone: a round button smaller than a fingertip in the middle of an area that takes the touch, so a tap just beside it opens the menu too.</summary>
internal sealed class MenuZone : Panel
{
    private readonly Button _button;
    private readonly double _share;

    /// <param name="share">The button's diameter as a share of the zone's width.</param>
    public MenuZone(Button button, double share)
    {
        _button = button; _share = share;
        Background = Brushes.Transparent; Children.Add(button);
        Tapped += (_, e) =>
        {
            if (e.Source is Visual source && (source == button || button.IsVisualAncestorOf(source))) return;
            e.Handled = true; button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
    }

    private double Diameter(Size zone) => Math.Min(zone.Height, zone.Width * _share);
    protected override Size MeasureOverride(Size availableSize)
    {
        double d = Diameter(availableSize);
        if (double.IsFinite(d)) _button.Measure(new Size(d, d));
        return default;
    }
    protected override Size ArrangeOverride(Size finalSize)
    {
        double d = Diameter(finalSize);
        _button.Arrange(new Rect((finalSize.Width - d) / 2, (finalSize.Height - d) / 2, d, d));
        return finalSize;
    }
}
