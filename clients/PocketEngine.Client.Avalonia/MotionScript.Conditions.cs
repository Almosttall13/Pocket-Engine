using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using PocketEngine.Client.Core;
using PocketEngine.Presentation;
using ShapePath = Avalonia.Controls.Shapes.Path;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// Special Conditions (Milestone 9 E2): the card is tinted for a moment while its marker comes in and Zs, electricity, bubbles, spirals or flames come off it.
/// Each of those is a small picture that the compositor moves. Nothing is random, so a condition always looks the same. With reduced motion only the tint and
/// the marker fade.
/// </summary>
internal sealed partial class MotionScript
{
    /// <summary>The share of the step in which the marker comes in.</summary>
    private const double MarkerShare = .25;
    /// <summary>The markers of conditions that come in, and when.</summary>
    private readonly List<(Control Marker, MarkerEntrance Enter, double From, double Until)> _entering = [];

    /// <summary>The conditions a Pokémon gets in a step.</summary>
    private void GetsConditions(MotionStep step, MotionPokemon was, MotionPokemon now, CardFace? face)
    {
        if (step.Kind != MotionKind.Status || step.Time <= 0) return;
        StatusCondition[] gained = [.. now.Statuses.Except(was.Statuses)];
        foreach (var condition in gained)
        {
            var effect = _styles.Effects.Conditions[condition];
            if (PlaceOf(step.After, now.Id) is { } place)
            {
                var slot = Spot(place);
                Tint(slot, effect, effect.Tint / gained.Length, step.Start, step.End);
                Glow(slot, effect.Color, step.Start, step.End);
                if (!_reduced) Parts(slot, effect, step.Start, step.Time);
            }
            if (face?.ConditionMarker(condition) is not { } marker) continue;
            marker.Opacity = MotionMover.Unseen;
            _entering.Add((marker, effect.Enter, step.Start, step.Start + step.Time * MarkerShare));
        }
    }
    /// <summary>The markers of conditions that end fade on the picture on the table now.</summary>
    /// <returns>When the next picture may take its place; null when no condition ends, or another one comes in its place.</returns>
    private double? EndsConditions(MotionStep step, MotionPokemon was, MotionPokemon now, int index)
    {
        if (step.Kind is not (MotionKind.Status or MotionKind.Cure) || step.Time <= 0 || now.Statuses.Except(was.Statuses).Any()) return null;
        double until = step.Start + Clear(step, index);
        var face = _cards.TryGetValue(now.Id, out var mover) ? FaceOf(mover.Shows(step.Start)) : _table.Table.Stage?.TileOf(now.Id)?.Face;
        foreach (var condition in was.Statuses.Except(now.Statuses))
            if (face?.ConditionMarker(condition) is { } marker) _fading.Add((marker, step.Start, until));
        return until;
    }
    private void MoveMarkers(double time)
    {
        for (int i = _entering.Count - 1; i >= 0; i--)
        {
            var (marker, enter, from, until) = _entering[i];
            if (time < from) continue;
            double share = Math.Clamp((time - from) / (until - from), 0, 1), left = 1 - share;
            marker.Opacity = Math.Min(1, share * 3);
            if (share >= 1) { marker.RenderTransform = null; _entering.RemoveAt(i); continue; }
            if (_reduced) continue;
            double size = Math.Max(1, marker.Bounds.Width), grown = new BackEaseOut().Ease(share), wave = Math.Sin(share * Math.PI * 4) * left;
            marker.RenderTransform = new MatrixTransform(enter switch
            {
                MarkerEntrance.Flicker => Matrix.CreateScale(grown, grown * (1 + .5 * wave)),
                MarkerEntrance.Rise => Matrix.CreateScale(grown, grown) * Matrix.CreateTranslation(0, size * left),
                MarkerEntrance.Jolt => Matrix.CreateScale(grown, grown) * Matrix.CreateTranslation(size * .4 * wave, 0),
                MarkerEntrance.Spin => Matrix.CreateRotation(-2 * Math.PI * left) * Matrix.CreateScale(grown, grown),
                _ => Matrix.CreateScale(1 + 1.2 * left, 1 + 1.2 * left),
            });
        }
    }

    /// <summary>The card takes on the condition's color, and then its own again.</summary>
    private void Tint(Rect slot, ConditionEffect effect, double strength, double at, double until)
    {
        double time = until - at;
        Add(new(new Border { Name = "condition_tint", CornerRadius = new CornerRadius(7), Background = new SolidColorBrush(Color.Parse(effect.Color)) }, slot.Size))
            .Appear(at, slot.Center, slot.Width, 0).Fade(at, at + time * .18, strength).Fade(at + time * .6, until, 0);
    }

    private void Parts(Rect slot, ConditionEffect effect, double at, double time)
    {
        var color = Color.Parse(effect.Color);
        for (int i = 0; i < effect.Count; i++)
        {
            double share = effect.Count == 1 ? 0 : i / (effect.Count - 1.0);
            switch (effect.Parts)
            {
                case ConditionParts.Zs: Z(slot, color, i, share, at, time); break;
                case ConditionParts.Arcs: Arc(slot, color, i, share, at, time); break;
                case ConditionParts.Bubbles: Bubble(slot, color, i, share, at, time); break;
                case ConditionParts.Spirals: Spiral(slot, color, i, effect.Count, share, at, time); break;
                case ConditionParts.Flames: Flame(slot, color, i, share, at, time); break;
            }
        }
    }

    // ----- What comes off the card. Places and sizes are shares of the card's, times shares of the step's. -----

    /// <summary>Numbers from 0 to 1 that are spread evenly but have no order one could see.</summary>
    private static double Spread(int i, double from = 0) => (from + i * .618034) % 1;
    private static Color Mix(Color a, Color b, double share)
    {
        byte Part(byte from, byte to) => (byte)Math.Round(from + (to - from) * share);
        return Color.FromRgb(Part(a.R, b.R), Part(a.G, b.G), Part(a.B, b.B));
    }
    private MotionMover Part(Size size, params Control[] shapes)
    {
        var picture = new Canvas { Name = "condition_part" }; picture.Children.AddRange(shapes);
        var mover = Add(new(picture, size)); mover.Root.ZIndex = 2;
        return mover;
    }
    private static ShapePath Shape(string data, Color? fill, Color? line = null, double thickness = 0) => new()
    {
        Data = StreamGeometry.Parse(data), Fill = fill is { } f ? new SolidColorBrush(f) : null, Stroke = line is { } l ? new SolidColorBrush(l) : null,
        StrokeThickness = thickness, StrokeJoin = PenLineJoin.Round, StrokeLineCap = PenLineCap.Round,
    };

    /// <summary>A Z floats up from the corner of the card, swaying and growing.</summary>
    private void Z(Rect slot, Color color, int i, double share, double at, double time)
    {
        const string letter = "M6,6 H26 L6,26 H26";
        var z = Part(new Size(32, 32), Shape(letter, null, Mix(color, Colors.Black, .45), 9), Shape(letter, null, Mix(color, Colors.White, .85), 5));
        double from = at + time * .5 * share, life = time * .48, side = i % 2 == 0 ? 1 : -1, wide = slot.Width * (.24 + .1 * Spread(i));
        var start = new Point(slot.X + slot.Width * (.45 + .3 * Spread(i, .3)), slot.Y + slot.Height * .3);
        Point Up(double x, double y) => start + new Point(slot.Width * x, -slot.Height * y);
        z.Appear(from, start, wide * .4, 0, -14 * side).Fade(from, from + life * .15, 1)
            .To(from + life * .33, Up(.16 * side + .06, .22), wide * .75, new SineEaseInOut(), 12 * side)
            .To(from + life * .66, Up(-.06 * side + .16, .45), wide, new SineEaseInOut(), -10 * side)
            .To(from + life, Up(.16 * side + .28, .72), wide * 1.15, new SineEaseInOut(), 12 * side)
            .Fade(from + life * .65, from + life, 0);
    }

    /// <summary>The shapes of the arcs, in a box of 100 by 44.</summary>
    private static readonly string[] Jagged =
    [
        "M4,24 L20,10 L30,28 L46,14 L56,34 L72,16 L80,28 L96,18 M46,14 L54,4 L62,8",
        "M4,16 L18,30 L34,12 L44,26 L60,8 L70,30 L84,20 L96,30 M44,26 L40,38 L50,41",
        "M4,28 L16,14 L28,20 L40,6 L54,30 L64,18 L78,36 L96,14 M64,18 L74,6 L84,8",
    ];
    /// <summary>An arc of electricity flashes twice on the card or its edge, the second time a little further.</summary>
    private void Arc(Rect slot, Color color, int i, double share, double at, double time)
    {
        string jagged = Jagged[i % Jagged.Length]; var glow = Shape(jagged, null, color, 10); glow.Opacity = .4;
        var arc = Part(new Size(100, 44), glow, Shape(jagged, null, Mix(color, Color.FromRgb(190, 95, 0), .6), 6), Shape(jagged, null, Mix(color, Colors.White, .8), 2.6));
        double from = at + time * .8 * share, life = time * .17, wide = slot.Width * (.6 + .35 * Spread(i, .2)), angle = 180 * Spread(i, .1) - 90;
        // Every third is on the card itself, the others on its left and right edges.
        var centre = new Point(slot.X + slot.Width * (i % 3) switch { 0 => .5, 1 => .04, _ => .96 }, slot.Y + slot.Height * (.08 + .84 * Spread(i, .45)));
        var next = centre + new Point(slot.Width * .07 * (i % 2 == 0 ? 1 : -1), slot.Height * .06);
        arc.Appear(from, centre, wide, 0, angle).Fade(from, from + life * .08, 1).Fade(from + life * .35, from + life * .45, .1)
            .Stay(from + life * .45).To(from + life * .5, next, wide * 1.12, MotionMover.Linear, angle + 14)
            .Fade(from + life * .5, from + life * .58, 1).Stay(from + life).Fade(from + life * .8, from + life, 0);
    }

    /// <summary>A bubble rises through the card, wobbling, and pops above it.</summary>
    private void Bubble(Rect slot, Color color, int i, double share, double at, double time)
    {
        var skin = new Ellipse
        {
            Width = 32, Height = 32, Stroke = new SolidColorBrush(Mix(color, Colors.White, .55)), StrokeThickness = 1.6,
            Fill = new RadialGradientBrush { GradientStops = { new GradientStop(Mix(color, Colors.White, .6), 0), new GradientStop(Mix(color, Colors.White, .15), .6), new GradientStop(Mix(color, Colors.Black, .25), 1) } },
        };
        var shine = new Ellipse { Width = 8, Height = 6, Fill = Brushes.White, Opacity = .9 };
        Canvas.SetLeft(shine, 8); Canvas.SetTop(shine, 6);
        var bubble = Part(new Size(32, 32), skin, shine);
        double from = at + time * .32 * share, life = time * (.45 + .08 * Spread(i, .7)), pops = from + life, wide = slot.Width * (.13 + .14 * Spread(i, .15)), side = i % 2 == 0 ? 1 : -1;
        double x = slot.X + slot.Width * (.12 + .76 * Spread(i, .5)), low = slot.Y + slot.Height * (.6 + .35 * Spread(i, .9)), high = slot.Y - slot.Height * (.06 + .16 * Spread(i, .35)), sway = slot.Width * .06 * side;
        Point At(double up, double by) => new(x + by, low + (high - low) * up);
        bubble.Appear(from, At(0, 0), wide * .3, 0).Fade(from, from + life * .15, 1)
            .To(from + life * .3, At(.22, sway), wide * .8, new SineEaseInOut()).To(from + life * .65, At(.6, -sway), wide, new SineEaseInOut()).To(pops, At(1, sway), wide, new SineEaseInOut())
            .To(pops + time * .03, At(1, sway), wide * 1.35, new CubicEaseOut()).Fade(pops, pops + time * .03, 0);
        // What is left of it: drops that fly apart.
        var ink = new SolidColorBrush(Mix(color, Colors.White, .3)); var drops = new Control[7];
        for (int d = 0; d < drops.Length; d++)
        {
            double turn = 2 * Math.PI * d / drops.Length; var drop = drops[d] = new Ellipse { Width = 7, Height = 7, Fill = ink };
            Canvas.SetLeft(drop, 24 - 3.5 + 19 * Math.Cos(turn)); Canvas.SetTop(drop, 24 - 3.5 + 19 * Math.Sin(turn));
        }
        double gone = Math.Min(at + time, pops + time * .15);
        Part(new Size(48, 48), drops).Appear(pops, At(1, sway), wide * .8, 0).Fade(pops, pops + time * .02, 1).To(gone, At(1, sway), wide * 2.2, new CubicEaseOut()).Fade(pops + time * .06, gone, 0);
    }

    /// <summary>A spiral of two and a half turns in a box of 40 by 40.</summary>
    private static readonly string Coil = "M20,20 L" + string.Join(" L", Enumerable.Range(1, 50).Select(p => FormattableString.Invariant($"{20 + .34 * p * Math.Cos(p * Math.PI / 10):0.##},{20 + .34 * p * Math.Sin(p * Math.PI / 10):0.##}")));
    /// <summary>A spiral turns about itself and circles away from the middle of the card.</summary>
    private void Spiral(Rect slot, Color color, int i, int count, double share, double at, double time)
    {
        var spiral = Part(new Size(40, 40), Shape(Coil, null, Mix(color, Colors.Black, .5), 5.5), Shape(Coil, null, Mix(color, Colors.White, .45), 2.8));
        double from = at + time * .3 * share, life = time * .68, wide = slot.Width * .4, starts = 2 * Math.PI * i / count;
        const int steps = 12;
        for (int s = 0; s <= steps; s++)
        {
            double done = s / (double)steps, turn = starts + done * Math.PI * 1.1, far = slot.Width * (.08 + .85 * done);
            var centre = slot.Center + new Point(far * Math.Cos(turn), far * Math.Sin(turn) * 1.1);
            if (s == 0) spiral.Appear(from, centre, wide * .35, 0); else spiral.To(from + life * done, centre, wide * (.35 + .65 * Math.Sqrt(done)), MotionMover.Linear, 540 * done);
        }
        spiral.Fade(from, from + life * .15, 1).Fade(from + life * .65, from + life, 0);
    }

    /// <summary>A flame climbs from the foot of the card and flickers there; those higher up catch later and are behind. Every other one throws a spark.</summary>
    private void Flame(Rect slot, Color color, int i, double share, double at, double time)
    {
        const double tall = 1.45;
        Color orange = Mix(color, Color.FromRgb(255, 176, 0), .6), yellow = Color.FromRgb(255, 236, 130);
        var flame = Part(new Size(40, 58),
            Shape("M20,1 C23,14 38,22 38,39 C38,51 30,57 20,57 C10,57 2,51 2,39 C2,29 9,25 11,14 C15,17 17,20 17,24 C20,18 21,10 20,1 Z", color),
            Shape("M21,18 C23,27 32,31 32,42 C32,51 27,56 20,56 C13,56 8,51 8,42 C8,35 13,32 14,26 C17,28 18,30 18,33 C21,29 22,24 21,18 Z", orange),
            Shape("M20,34 C22,39 27,41 27,47 C27,53 24,56 20,56 C16,56 13,53 13,47 C13,42 18,40 20,34 Z", yellow));
        double height = (1 - share) * .52, from = at + time * .3 * (1 - share), until = at + time * (.86 + .14 * Spread(i, .2));
        double wide = slot.Width * (.27 + .15 * Spread(i, .6)), x = slot.X + slot.Width * (.08 + .84 * Spread(i, .1)), foot = slot.Bottom + slot.Height * (.03 - height);
        // It grows and shrinks from its foot.
        Point Standing(double width) => new(x, foot - width * tall / 2);
        flame.Appear(from, Standing(wide * .2), wide * .2, 0).Fade(from, from + time * .06, .95);
        double lick = time * .065; int licks = Math.Max(2, (int)((until - from) / lick));
        for (int l = 1; l <= licks; l++)
        {
            double size = wide * (l == 1 ? .8 : (l + i) % 2 == 0 ? 1.12 - .1 * Spread(l + i) : .88 + .1 * Spread(l + i));
            flame.To(from + (until - from) * l / licks, Standing(size), size, new SineEaseInOut(), 6 * ((l + i) % 4 < 2 ? 1 : -1) * Spread(l, .5));
        }
        flame.Fade(until - time * .24, until, 0);
        if (i % 2 != 0) return;
        double flies = at + time * (.12 + .4 * Spread(i, .4)), burnt = flies + time * .4, side = i % 4 == 0 ? 1 : -1;
        Part(new Size(8, 8), new Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(yellow), Stroke = new SolidColorBrush(orange), StrokeThickness = 1.5 })
            .Appear(flies, new Point(x, foot - slot.Height * .2), slot.Width * .07, 0).Fade(flies, flies + time * .04, 1)
            .To(flies + time * .2, new Point(x + slot.Width * .1 * side, foot - slot.Height * .55), slot.Width * .06, new SineEaseInOut())
            .To(burnt, new Point(x - slot.Width * .04 * side, foot - slot.Height * .95), slot.Width * .025, new SineEaseInOut()).Fade(burnt - time * .15, burnt, 0);
    }
}
