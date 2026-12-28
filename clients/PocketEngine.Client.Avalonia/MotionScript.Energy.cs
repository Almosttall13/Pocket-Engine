using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using PocketEngine.Client.Core;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The energy effects (Milestone 9 E1), as the owner approved them on the trial table: streaks rush to a card that evolves and shoot out of it as it lands, a Trainer
/// bursts, energy shoots from the sides of an attacker, and a beam goes from a Knocked Out card to its pile. Colors, amounts and times come from
/// <see cref="EnergyEffects"/>. With reduced motion there is none of it. The random numbers are seeded, so an effect always looks the same.
/// </summary>
internal sealed partial class MotionScript
{
    /// <summary>The size of a Pokémon in the Active Spot, and how wide the table is, on the phone the effects were tuned on: they grow with both, in dp.</summary>
    private const double TunedCard = 94, TunedTable = 360;
    /// <summary>An effect with less time than this, in milliseconds, would be nothing but a flash.</summary>
    private const double ShortestEffect = 100;

    private readonly List<EnergyStreak> _streaks = [];
    /// <summary>The streaks and glows of the energy effects, over the cards.</summary>
    public IReadOnlyList<EnergyStreak> Streaks => _streaks;

    private EnergyEffects Power => _styles.Effects.Energy;

    /// <summary>How long an effect may be seen that begins at <paramref name="at"/>: it is over when the published board is drawn. 0 when it is not worth beginning.</summary>
    private double Lasts(double at, double time) => Math.Min(time, Length - at) is var left && left >= ShortestEffect ? left : 0;

    private void Streak(Color color, double from, double time, Point start, Point end, double length, double thick, IEasing easing, double grows = 1, int over = 2) =>
        Shine(new(StreakShape.Streak, color, from, from + time, start, end, new(length, thick), new(length * grows, thick * grows), Math.Atan2(end.Y - start.Y, end.X - start.X) * 180 / Math.PI, easing), over);
    private void Light(Color color, double from, double time, Point at, double size, double becomes, double strength = 1, int over = 2) =>
        Shine(new(StreakShape.Glow, color, from, from + time, at, at, new(size, size), new(becomes, becomes), 0, new CubicEaseOut(), strength), over);
    private void Shine(StreakPath path, int over) => _streaks.Add(new EnergyStreak(path) { ZIndex = over });
    private static Point Away(Point from, double angle, double distance) => from + new Point(Math.Cos(angle * Math.PI / 180) * distance, Math.Sin(angle * Math.PI / 180) * distance);

    /// <summary>Streaks rush toward a card from all around.</summary>
    private void Rush(Point to, double size, double at, double time)
    {
        var effect = Power.Rush; var color = Color.Parse(effect.Color); var random = new Random(9);
        for (int i = 0; i < effect.Count; i++)
        {
            double angle = 360.0 * i / effect.Count + random.NextDouble() * 12, far = 170 + random.NextDouble() * 80;
            Streak(color, at + random.NextDouble() * time * .55, time * .45, Away(to, angle, far * size), Away(to, angle, 30 * size), (70 + random.NextDouble() * 40) * size, 9 * size, new CubicEaseIn(), .6);
        }
    }

    /// <summary>Streaks shoot out of a card that has landed, upward for the most part, and grow as they come toward the camera.</summary>
    private void ShootUp(Rect card, double at, double time)
    {
        time = Lasts(at, time); if (time == 0) return;
        var effect = Power.Land; var color = Color.Parse(effect.Color); var random = new Random(4); double size = card.Width / TunedCard;
        Light(color, at, time, card.Center, card.Width, card.Width * 2.8, .8);
        for (int i = 0; i < effect.Count; i++)
        {
            double angle = -165 + 150.0 * i / Math.Max(1, effect.Count - 1) + random.NextDouble() * 8;
            var start = Away(card.Center, angle, card.Width * .4);
            Streak(color, at + random.NextDouble() * time * .25, time * .75, start, Away(start, angle, (80 + random.NextDouble() * 55) * size), 32 * size, 6 * size, new CubicEaseOut(), 1.6);
        }
    }

    /// <summary>The card in the middle explodes: a glow as wide as the table, and streaks to all sides.</summary>
    private void Burst(MotionKind kind, double at, double time)
    {
        time = Lasts(at, time); if (time == 0) return;
        var effect = Power.Burst; var random = new Random(7); double wide = Math.Min(Middle.X * 2, Middle.Y * 1.2), size = wide / TunedTable;
        var color = Color.Parse(kind switch { MotionKind.Stadium => Power.Stadium, MotionKind.Tool => Power.Tool, _ => effect.Color });
        Light(color, at, time * .8, Middle, wide * .5, wide * 1.5, over: Near);
        for (int i = 0; i < effect.Count; i++)
        {
            double angle = 360.0 * i / effect.Count + random.NextDouble() * 10;
            Streak(color, at + random.NextDouble() * time * .15, time * (.6 + random.NextDouble() * .25), Away(Middle, angle, 40 * size), Away(Middle, angle, wide * (.5 + random.NextDouble() * .35)),
                (60 + random.NextDouble() * 40) * size, 11 * size, new CubicEaseOut(), 1.8, Near);
        }
    }

    /// <summary>Energy shoots from both sides of an attacker as it lands.</summary>
    private void FromSides(Rect card, Color color, double at, double time)
    {
        time = Lasts(at, time); if (time == 0) return;
        int count = Power.Attack.Count; var random = new Random(5); double size = card.Width / TunedCard;
        foreach (int side in new[] { -1, 1 })
        {
            var edge = card.Center + new Point(side * card.Width * .5, card.Height * .15);
            Light(color, at, time * .8, edge, 24 * size, 76 * size);
            for (int i = 0; i < count; i++)
            {
                double tilt = -38 + 60.0 * i / Math.Max(1, count - 1) + random.NextDouble() * 6, angle = side > 0 ? tilt : 180 - tilt;
                Streak(color, at + random.NextDouble() * time * .2, time * .8, edge, Away(edge, angle, (38 + random.NextDouble() * 36) * size), 30 * size, 7 * size, new CubicEaseOut(), 1.4);
            }
        }
    }
    /// <summary>The color of an attack's energy: that of the first typed Energy in its cost, or else of the Pokémon's own type.</summary>
    internal static Color ColorOf(CardRowPresentation? attack, CardPresentation attacker, EnergyEffects energy)
    {
        var type = attack?.Cost.Cast<EnergyType?>().FirstOrDefault(e => e != EnergyType.Colorless) ?? AttackBanner.TypeOf(attacker);
        return Color.Parse(type == EnergyType.Colorless ? energy.Attack.Color : ClientContent.EnergyTypes[type].Fill);
    }

    /// <summary>A beam from a Knocked Out card to where it goes, with sparks along it and a glow where it ends.</summary>
    private void Beam(Rect card, Point to, double at, double time)
    {
        time = Lasts(at, time); if (time == 0) return;
        var effect = Power.Beam; var color = Color.Parse(effect.Color); var random = new Random(3); var from = card.Center; double size = card.Width / TunedCard;
        var way = to - from; double length = Math.Sqrt(way.X * way.X + way.Y * way.Y), angle = Math.Atan2(way.Y, way.X) * 180 / Math.PI;
        foreach (var (thick, strength) in new[] { (56 * size, .6), (22 * size, 1) })
            Shine(new(StreakShape.Streak, color, at, at + time, from, from + way * .5, new(20 * size, thick), new(length * 1.25, thick), angle, new CubicEaseOut(), strength), 2);
        Light(color, at, time * .6, from, 40 * size, 120 * size); Light(color, at + time * .3, time * .7, to, 20 * size, 110 * size);
        for (int i = 0; i < effect.Count; i++)
        {
            var aside = Away(default, angle + 90, (random.NextDouble() - .5) * 30 * size);
            Streak(color, at + random.NextDouble() * time * .4, time * .6, from + aside, to + aside, 36 * size, 6 * size, new CubicEaseInOut());
        }
    }
}
