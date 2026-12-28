using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The HP left of a Pokémon on the board: the number with a light outline on a glow of the shape of a pill, and below it a bar, as wide as the glow, that is filled
/// by the share of its maximum HP that is left. The maximum is the one in play, with what Tools and effects add.
/// </summary>
/// <param name="glow">The color of the Pokémon's type.</param>
/// <param name="ink">The color of the number.</param>
public sealed class HpBadge(Color glow, Color ink, CardTemplates templates) : Control
{
    /// <summary>Sizes as shares of the number's font size: its outline, the room beside the number, the bar, and
    /// the empty part of a line of text above and below the digits, which the glow and the bar do without.</summary>
    private const double Outline = .085, Side = .06, Bar = .24, Low = .14;
    /// <summary>The glow is strongest this far inside its pill and gone this far outside it.</summary>
    private const double Inside = .42, Outside = .42;
    /// <summary>The bar is never thinner than this, in dp.</summary>
    private const double ThinnestBar = 3;
    private const int GlowLayers = 16;

    private readonly IBrush _ink = new SolidColorBrush(ink), _outline = new SolidColorBrush(templates.Color("hpOutline")), _track = new SolidColorBrush(templates.Color("hpTrack"));
    /// <summary>Each layer adds as much to those below it as makes the glow fade evenly, without an edge.</summary>
    private readonly IBrush[] _layers = [.. Enumerable.Range(1, GlowLayers).Select(i => new SolidColorBrush(glow, 1 - (1 - Strength(i)) / (1 - Strength(i - 1))))];
    private static double Strength(int layer) => .97 * Math.Pow(layer / (double)GlowLayers, 1.25);
    private double _fontSize = 12;
    private int _remaining, _most;
    private FormattedText? _number;

    public double FontSize
    {
        get => _fontSize;
        set { if (Math.Abs(_fontSize - value) < .01) return; _fontSize = value; _number = null; InvalidateMeasure(); InvalidateVisual(); }
    }
    public int Remaining => _remaining;
    public string Text => _remaining.ToString(CultureInfo.InvariantCulture);
    /// <summary>How much of the bar is filled, from 0 to 1.</summary>
    public double Share => _most <= 0 ? 0 : Math.Clamp(_remaining / (double)_most, 0, 1);

    public void Show(int remaining, int most)
    {
        if (remaining == _remaining && most == _most) return;
        _remaining = remaining; _most = most; _number = null;
        InvalidateMeasure(); InvalidateVisual();
    }

    private FormattedText Number => _number ??= new(Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
        new Typeface(ClientFonts.Numbers, FontStyle.Normal, ClientFonts.NumbersWeight), _fontSize, _ink);
    private double BarHeight => Math.Max(ThinnestBar, _fontSize * Bar);
    /// <summary>The pill that glows, and the bar, in a badge of this size.</summary>
    private (Rect Pill, Rect Bar) Parts(Size size) =>
        (new(0, 0, size.Width, Math.Max(0, size.Height - BarHeight - _fontSize * .06)), new(0, size.Height - BarHeight, size.Width, BarHeight));
    /// <summary>Where the bar is on the badge; for checks.</summary>
    public Rect BarBounds => Parts(Bounds.Size).Bar;

    protected override Size MeasureOverride(Size availableSize) =>
        new(Number.WidthIncludingTrailingWhitespace + 2 * _fontSize * (Outline + Side), _fontSize * (1.06 - 2 * Low + 2 * Outline) + BarHeight);

    public override void Render(DrawingContext context)
    {
        var (pill, bar) = Parts(Bounds.Size);
        // Pills over each other, each a little smaller than the one before.
        for (int i = 0; i < GlowLayers; i++)
        {
            var layer = pill.Inflate(_fontSize * (Outside - (Outside + Inside) * i / (GlowLayers - 1)));
            if (layer.Width > 0 && layer.Height > 0) context.DrawRectangle(_layers[i], null, layer, layer.Height / 2, layer.Height / 2);
        }
        double line = Math.Max(.75, _fontSize * .05), round = bar.Height / 2;
        context.DrawRectangle(_outline, null, bar.Inflate(line), round + line, round + line);
        context.DrawRectangle(_track, null, bar, round, round);
        if (Share > 0)
            using (context.PushClip(new RoundedRect(bar, round)))
                context.DrawRectangle(new SolidColorBrush(templates.Color(Share > .5 ? "hpHigh" : Share > .2 ? "hpMiddle" : "hpLow")), null, bar.WithWidth(bar.Width * Share));
        var number = Number;
        if (number.BuildGeometry(new Point(pill.Center.X - number.WidthIncludingTrailingWhitespace / 2, pill.Center.Y - number.Height / 2)) is not { } digits) return;
        context.DrawGeometry(null, new Pen(_outline, _fontSize * Outline * 2, lineJoin: PenLineJoin.Round), digits);
        context.DrawGeometry(_ink, null, digits);
    }
}
