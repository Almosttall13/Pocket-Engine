using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace PocketEngine.Client.Avalonia;

/// <summary>What was healed, in a soft light with sparkles and stars around it. In card motion more of them fly off the card.</summary>
public sealed class HealBurst : Decorator
{
    /// <summary>The sparkles around the number: the place, as shares of the light's half, and the size, as a share of the number's.</summary>
    private static readonly (double X, double Y, double Size, bool Star)[] Around =
        [(-.8, -.42, .6, false), (-.36, -.82, .4, true), (.24, -.86, .5, false), (.74, -.5, .42, true), (.9, .16, .5, false), (.56, .74, .38, true), (-.06, .86, .44, false), (-.6, .7, .42, true), (-.95, .22, .34, false)];
    private readonly double _size;
    private readonly IBrush _light;
    private readonly IBrush[] _fills;
    private readonly IPen _line;

    /// <param name="number">What it says.</param>
    /// <param name="size">The font size of the number.</param>
    public HealBurst(Control number, double size)
    {
        _size = size; Child = number;
        Padding = new Thickness(size * .8, size * .55);
        var heal = ClientTheme.ColorOf("heal");
        _light = new RadialGradientBrush { GradientStops = { new GradientStop(Color.FromArgb(235, 255, 255, 255), 0), new GradientStop(Color.FromArgb(190, 200, 255, 214), .45), new GradientStop(Color.FromArgb(0, heal.R, heal.G, heal.B), 1) } };
        _fills = [ClientTheme.Brush("healSpark"), ClientTheme.Brush("healStar")];
        _line = new Pen(ClientTheme.Brush("heal"), Math.Max(.75, size * .045), lineJoin: PenLineJoin.Round);
    }

    public override void Render(DrawingContext context)
    {
        var box = new Rect(Bounds.Size);
        context.DrawEllipse(_light, null, box.Center, box.Width / 2 * 1.1, box.Height / 2 * 1.15);
        foreach (var (x, y, size, star) in Around)
            context.DrawGeometry(_fills[star ? 1 : 0], _line, Shape(star, box.Center + new Point(x * box.Width / 2, y * box.Height / 2), size * _size / 2));
    }

    /// <summary>A star with five points, or a sparkle: four long points with sides that curve in.</summary>
    public static Geometry Shape(bool star, Point centre, double radius)
    {
        var shape = new StreamGeometry(); using var draw = shape.Open();
        Point At(double turn, double far) => centre + new Point(radius * far * Math.Sin(turn), -radius * far * Math.Cos(turn));
        draw.BeginFigure(At(0, 1), true);
        if (star) for (int i = 1; i < 10; i++) draw.LineTo(At(i * Math.PI / 5, i % 2 == 0 ? 1 : .5));
        else for (int i = 1; i <= 4; i++) draw.QuadraticBezierTo(At((i - .5) * Math.PI / 2, .16), At(i * Math.PI / 2, 1));
        draw.EndFigure(true);
        return shape;
    }
}
