using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// Holds the text of a plate, a zone or a button on the board: as large as the table lets it grow (<see cref="GrowthProperty"/>, layout rule 6),
/// smaller where it would not fit. The growth is inherited, so a resize scales the text that is there and draws nothing again.
/// </summary>
internal sealed class PlateBox : Decorator
{
    /// <summary>How much larger than on a phone the board's text is: the table's <see cref="TableGeometry.PlateGrowth"/>.</summary>
    public static readonly AttachedProperty<double> GrowthProperty = AvaloniaProperty.RegisterAttached<PlateBox, Control, double>("Growth", 1, inherits: true);
    static PlateBox() => AffectsMeasure<PlateBox>(GrowthProperty);
    public static void SetGrowth(Control control, double growth) => control.SetValue(GrowthProperty, growth);

    private double ScaleFor(Size room)
    {
        var content = Child!.DesiredSize;
        double scale = GetValue(GrowthProperty);
        if (content.Width > 0) scale = Math.Min(scale, room.Width / content.Width);
        if (content.Height > 0) scale = Math.Min(scale, room.Height / content.Height);
        return Math.Max(0, scale);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Child == null) return default;
        Child.Measure(Size.Infinity);
        return Child.DesiredSize * ScaleFor(availableSize);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Child == null) return finalSize;
        double scale = ScaleFor(finalSize);
        var content = Child.DesiredSize;
        Child.RenderTransformOrigin = RelativePoint.TopLeft;
        Child.RenderTransform = scale == 1 ? null : new ScaleTransform(scale, scale);
        Child.Arrange(new Rect(new Point((finalSize.Width - content.Width * scale) / 2, (finalSize.Height - content.Height * scale) / 2), content));
        return finalSize;
    }
}
