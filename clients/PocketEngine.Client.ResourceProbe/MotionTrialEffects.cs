using System.Collections.Immutable;
using System.Diagnostics;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using PocketEngine.Client.Avalonia;
using PocketEngine.Presentation;

namespace PocketEngine.Client.ResourceProbe;

/// <summary>
/// The Milestone 9 E0 trial: the owner's energy effects (docs/client/roadmap/milestone-7-animation-spec.md), drawn either way of <see cref="EffectMethod"/>.
/// By hand they play with the moves they belong to. Asked with "measure-effects" each repeats while a card crosses the table; with "measure-effect-moves" the
/// moves are measured with their effects.
/// </summary>
public sealed partial class MotionTrialHost
{
    /// <summary>The effects by the move they belong to. A Trainer's burst stands for a Stadium's and a Tool's, which differ in color only.</summary>
    public static IReadOnlyList<string> Effects { get; } = ["Evolve", "Trainer", "Attack", "Knock Out"];
    /// <summary>How many times the designed number of streaks is measured: as designed, and what is left to spare.</summary>
    public static readonly int[] Amounts = [1, 3];
    private const string CardAlone = "Card alone";
    /// <summary>How long the repeated effects are apart at least, so that nothing flashes more than twice a second.</summary>
    private const double Apart = 500;
    private static readonly Color Evolving = Color.FromRgb(48, 140, 255), Bursting = Color.FromRgb(255, 200, 40), Knocked = Color.FromRgb(255, 120, 60);
    private EffectMethod? _effects;
    /// <summary>How a move's energy effect is drawn when it is played by hand; none when null.</summary>
    public EffectMethod? Drawn { get => _effects; set { _effects = value; if (Ready && !_busy) ShowControls(); } }

    // ----- What each effect is made of. Times are milliseconds from its start. -----

    private static Point Away(Point from, double angle, double distance) => from + new Point(Math.Cos(angle * Math.PI / 180) * distance, Math.Sin(angle * Math.PI / 180) * distance);
    private static EffectPiece Streak(Color color, double from, double time, Point start, Point end, double length, double thick, IEasing easing, double grows = 1) =>
        new(PieceShape.Streak, color, from, from + time, start, end, new(length, thick), new(length * grows, thick * grows), Math.Atan2(end.Y - start.Y, end.X - start.X) * 180 / Math.PI, easing);
    private static EffectPiece Glow(Color color, double from, double time, Point at, double size, double becomes, double strength = 1) =>
        new(PieceShape.Glow, color, from, from + time, at, at, new(size, size), new(becomes, becomes), 0, new CubicEaseOut(), strength);

    /// <summary>Streaks rush toward a card from all around.</summary>
    private static ImmutableArray<EffectPiece> Rush(Point to, double time, int amount)
    {
        var random = new Random(9); int count = 22 * amount;
        return [.. Enumerable.Range(0, count).Select(i =>
        {
            double angle = 360.0 * i / count + random.NextDouble() * 12, far = 170 + random.NextDouble() * 80;
            return Streak(Evolving, random.NextDouble() * time * .55, time * .45, Away(to, angle, far), Away(to, angle, 30), 70 + random.NextDouble() * 40, 9, new CubicEaseIn(), .6);
        })];
    }
    /// <summary>Streaks shoot out of a card that has landed, upward for the most part, and grow as they come toward the camera.</summary>
    private static ImmutableArray<EffectPiece> ShootUp(Rect card, double time, int amount)
    {
        var random = new Random(4); int count = 18 * amount;
        return [Glow(Evolving, 0, time, card.Center, card.Width, card.Width * 2.8, .8), .. Enumerable.Range(0, count).Select(i =>
        {
            double angle = -165 + 150.0 * i / Math.Max(1, count - 1) + random.NextDouble() * 8;
            var start = Away(card.Center, angle, card.Width * .4);
            return Streak(Evolving, random.NextDouble() * time * .25, time * .75, start, Away(start, angle, 150 + random.NextDouble() * 110), 45, 8, new CubicEaseOut(), 2.4);
        })];
    }
    /// <summary>A card explodes: a glow as wide as the table, and streaks to all sides.</summary>
    private static ImmutableArray<EffectPiece> Burst(Point at, double wide, double time, Color color, int amount)
    {
        var random = new Random(7); int count = 28 * amount;
        return [Glow(color, 0, time * .8, at, wide * .5, wide * 1.5), .. Enumerable.Range(0, count).Select(i =>
        {
            double angle = 360.0 * i / count + random.NextDouble() * 10;
            return Streak(color, random.NextDouble() * time * .15, time * (.6 + random.NextDouble() * .25), Away(at, angle, 40), Away(at, angle, wide * (.5 + random.NextDouble() * .35)), 60 + random.NextDouble() * 40, 11, new CubicEaseOut(), 1.8);
        })];
    }
    /// <summary>Energy shoots from both sides of an attacker as it lands.</summary>
    private static ImmutableArray<EffectPiece> FromSides(Rect card, double time, Color color, int amount)
    {
        var random = new Random(5); int count = 10 * amount;
        return [.. new[] { -1, 1 }.SelectMany(side =>
        {
            var edge = card.Center + new Point(side * card.Width * .5, card.Height * .15);
            return Enumerable.Range(0, count).Select(i =>
            {
                double tilt = -38 + 60.0 * i / Math.Max(1, count - 1) + random.NextDouble() * 6, angle = side > 0 ? tilt : 180 - tilt;
                return Streak(color, random.NextDouble() * time * .2, time * .8, edge, Away(edge, angle, 70 + random.NextDouble() * 70), 45, 10, new CubicEaseOut(), 1.7);
            }).Prepend(Glow(color, 0, time * .8, edge, 30, 110));
        })];
    }
    /// <summary>A beam from a Knocked Out card to its pile, with sparks along it and a glow where it ends.</summary>
    private static ImmutableArray<EffectPiece> Beam(Point from, Point to, double time, int amount)
    {
        var random = new Random(3); var way = to - from; double length = Math.Sqrt(way.X * way.X + way.Y * way.Y), angle = Math.Atan2(way.Y, way.X) * 180 / Math.PI;
        var middle = from + way * .5;
        EffectPiece Bar(double thick, double strength) => new(PieceShape.Streak, Knocked, 0, time, from, middle, new(20, thick), new(length * 1.25, thick), angle, new CubicEaseOut(), strength);
        return [Bar(56, .6), Bar(22, 1), Glow(Knocked, 0, time * .6, from, 40, 120), Glow(Knocked, time * .3, time * .7, to, 20, 110), .. Enumerable.Range(0, 12 * amount).Select(i =>
        {
            var aside = Away(default, angle + 90, (random.NextDouble() - .5) * 30);
            return Streak(Knocked, random.NextDouble() * time * .4, time * .6, from + aside, to + aside, 36, 6, new CubicEaseInOut());
        })];
    }

    /// <summary>The color of an attack's burst: the first typed Energy in its cost, or else the Pokémon's own type.</summary>
    private static Color AttackColor(CardPresentation attacker)
    {
        var typed = attacker.Face?.Attacks.FirstOrDefault()?.Cost.Where(e => e != EnergyType.Colorless).ToArray() ?? [];
        var type = typed.Length > 0 ? typed[0] : attacker.Face?.Types.FirstOrDefault() ?? EnergyType.Colorless;
        // Colorless Energy is as light as the table: nothing of it would be seen.
        return type == EnergyType.Colorless ? Color.FromRgb(128, 124, 136) : Color.Parse(ClientContent.EnergyTypes[type].Fill);
    }

    /// <summary>Gets an effect ready on the layer: laid out, and its pictures drawn once.</summary>
    private async Task<EnergyEffect> EffectAsync(EffectMethod method, ImmutableArray<EffectPiece> pieces)
    {
        var effect = new EnergyEffect(_layer, method, pieces);
        await UntilAsync(() => effect.Ready);
        effect.Rehearse();
        return effect;
    }
    /// <summary>The effect of a move as it is played now, or nothing when effects are off.</summary>
    private async Task<Action> WithEffectAsync(Func<ImmutableArray<EffectPiece>> pieces)
    {
        if (_effects is not { } method) return () => { };
        var effect = await EffectAsync(method, pieces()); return effect.Start;
    }

    // ----- Measuring -----

    /// <summary>
    /// Each effect over and over while a card crosses the table, drawn both ways and with each amount, and the card alone to compare with.
    /// </summary>
    public async Task MeasureEffectsAsync()
    {
        if (_busy || !Ready) { Log(new { Event = "not-ready" }); return; }
        _busy = true; _runs.Clear(); _controls.IsVisible = false;
        try
        {
            await Task.Delay(_rest * 2);
            for (int round = 1; round <= _rounds; round++)
            {
                await RunAsync(CardAlone, null, 0);
                foreach (string name in Effects)
                    foreach (int amount in Amounts)
                        foreach (var method in Enum.GetValues<EffectMethod>()) await RunAsync(name, method, amount);
                async Task RunAsync(string name, EffectMethod? method, int amount) { var run = await RepeatAsync(round, name, method, amount); _runs.Add(run); Log(new { Event = "run", Run = run }); }
            }
            Log(new { Event = "done", Runs = _runs.Count });
        }
        catch (Exception error) { Fail(error); }
        finally { _layer.Children.Clear(); _controls.IsVisible = true; _busy = false; }
    }

    private async Task<MotionRun> RepeatAsync(int round, string name, EffectMethod? method, int amount)
    {
        var hand = _view!.Hand!.CardSize; var watch = Stopwatch.StartNew();
        var card = await MoverAsync(Cards(1)[0], true, hand, MotionMethod.Control);
        if (name == "Evolve") card.WithEnergy(Evolving);
        var parts = method is { } chosen ? await PartsAsync(chosen) : [];
        double prepared = watch.Elapsed.TotalMilliseconds;
        double width = _layer.Bounds.Width - hand.Width, height = _layer.Bounds.Height - hand.Height;
        var from = new Point(0, height * .95);
        card.Place(from);
        await Task.Delay(_rest);
        double cpu = Cpu(); long start = Now(); watch.Restart();
        card.Shuttle(new Point(width, height * .05) - from, TimeSpan.FromSeconds(.5));
        while (watch.Elapsed < _length)
        {
            foreach (var part in parts) part.Start();
            if (name == "Evolve") card.Whiten(TimeSpan.FromMilliseconds(Apart * .5), TimeSpan.FromMilliseconds(Apart * .4));
            await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(Apart, Math.Max(1, (_length - watch.Elapsed).TotalMilliseconds))));
        }
        long end = Now(); cpu = Cpu() - cpu;
        _layer.Children.Clear();
        await Task.Delay(_rest);
        return new(round, method == null ? name : $"{name}, {method}{(amount > 1 ? ", " + amount + " times" : "")}", parts.Sum(p => p.Count), start, end, Math.Round(prepared, 1), TopLevel.GetTopLevel(this)?.RenderScaling ?? 1) { CpuMs = Math.Round(cpu, 1) };

        async Task<EnergyEffect[]> PartsAsync(EffectMethod how)
        {
            string you = _view!.Presentation!.Player.PlayerId, they = _view.Presentation.Opponent.PlayerId; Rect mine = Spot(you + ":active"), theirs = Spot(they + ":active");
            var middle = new Point(_layer.Bounds.Width / 2, _layer.Bounds.Height / 2); const double Time = Apart * .9;
            // Rushing in and shooting out follow each other in a match; here they overlap, which is the most an evolution can ask for.
            ImmutableArray<EffectPiece>[] all = name switch
            {
                "Evolve" => [Rush(mine.Center, Time, amount), ShootUp(mine, Time, amount)], "Trainer" => [Burst(middle, _layer.Bounds.Width, Time, Bursting, amount)],
                "Attack" => [FromSides(mine, Time, AttackColor(_view.Presentation.Player.Active.Pokemon!), amount)], "Knock Out" => [Beam(theirs.Center, Spot(they + ":discard").Center, Time, amount)],
                _ => throw new ArgumentException("No such effect: " + name),
            };
            var made = new List<EnergyEffect>();
            foreach (var pieces in all) made.Add(await EffectAsync(how, pieces));
            return [.. made];
        }
    }
}
