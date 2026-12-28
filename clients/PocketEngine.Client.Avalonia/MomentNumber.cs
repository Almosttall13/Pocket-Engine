using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace PocketEngine.Client.Avalonia;

/// <summary>The number of a hit or a heal: from a light color at the top softly to nearly white at the bottom, with a dark outline that keeps it readable on any card.</summary>
/// <param name="ink">The theme color it starts with; the one it ends with has the same name and "Light".</param>
public sealed class MomentNumber(string text, double size, string ink) : Control
{
    private const double Outline = .11;
    private readonly FormattedText _text = new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(ClientFonts.Numbers, FontStyle.Normal, ClientFonts.NumbersWeight), size, Brushes.Black);
    private readonly IBrush _line = ClientTheme.Brush("momentLine"), _ink = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(.5, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(.5, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(ClientTheme.ColorOf(ink), 0), new GradientStop(ClientTheme.ColorOf(ink + "Light"), 1) },
    };

    public string Text => text;

    protected override Size MeasureOverride(Size availableSize) => new(_text.WidthIncludingTrailingWhitespace + 2 * size * Outline, _text.Height);

    public override void Render(DrawingContext context)
    {
        if (_text.BuildGeometry(new Point((Bounds.Width - _text.WidthIncludingTrailingWhitespace) / 2, (Bounds.Height - _text.Height) / 2)) is not { } digits) return;
        context.DrawGeometry(null, new Pen(_line, size * Outline * 2, lineJoin: PenLineJoin.Round), digits);
        context.DrawGeometry(_ink, null, digits);
    }
}
