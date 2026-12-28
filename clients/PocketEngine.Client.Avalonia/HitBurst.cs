using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace PocketEngine.Client.Avalonia;

/// <summary>The damage of a hit on a star with uneven points, like an explosion in a comic. The star is as large as the number needs.</summary>
public sealed class HitBurst : Decorator
{
    private const int Points = 12;
    /// <summary>How far each point reaches, as a share of the star's half; between two points it goes in to <see cref="Inner"/>.</summary>
    private static readonly double[] Reach = [1, .84, .97, .8, 1, .86, .95, .82, 1, .84, .96, .8];
    private const double Inner = .7;
    private readonly double _size;
    private readonly IBrush _fill, _core, _line;

    /// <param name="number">What it says.</param>
    /// <param name="size">The font size of the number, which the star's edges follow.</param>
    public HitBurst(Control number, double size)
    {
        _size = size; Child = number;
        _fill = ClientTheme.Brush("hit"); _core = ClientTheme.Brush("hitCore"); _line = ClientTheme.Brush("hitLine");
        Padding = new Thickness(size * .8, size * .36);
        Margin = new Thickness(0, size * .5, 0, 0); // lower on the card, clear of the HP that is counted
    }

    public override void Render(DrawingContext context)
    {
        var box = new Rect(Bounds.Size).Deflate(_size * .1);
        using (context.PushTransform(Matrix.CreateTranslation(0, _size * .07))) context.DrawGeometry(new SolidColorBrush(Colors.Black, .3), null, Star(box.Inflate(_size * .08)));
        context.DrawGeometry(_fill, new Pen(_line, _size * .1, lineJoin: PenLineJoin.Round), Star(box));
        context.DrawGeometry(_core, null, Star(box.Deflate(new Thickness(box.Width * .1, box.Height * .1))));
    }

    private static StreamGeometry Star(Rect box)
    {
        var star = new StreamGeometry();
        using var draw = star.Open();
        for (int i = 0; i < Points * 2; i++)
        {
            double far = i % 2 == 0 ? Reach[i / 2] : Inner, turn = Math.PI * (i + .5) / Points - Math.PI / 2;
            var point = box.Center + new Point(box.Width / 2 * far * Math.Cos(turn), box.Height / 2 * far * Math.Sin(turn));
            if (i == 0) draw.BeginFigure(point, true); else draw.LineTo(point);
        }
        draw.EndFigure(true);
        return star;
    }
}
