using Avalonia.Headless;
using Avalonia.Media;
using PocketEngine.Client.Avalonia;
using PocketEngine.Client.Core;
using PocketEngine.Presentation;
using PocketEngine.Tests;

namespace PocketEngine.Client.Smoke;

/// <summary>
/// The energy effects (Milestone 9 E1), played by the real engine for both players: each has its color, is over when its board is drawn, and leaves nothing behind; a
/// tap ends it at once, and reduced motion has none. At the fastest Animation speed no prepared move flashes more than three times in a second, from its start to its end.
/// </summary>
public static partial class MotionChecks
{
    private static int Energy(PreparedScenes scenes, bool frames)
    {
        var (cards, rules) = scenes.Catalog!.Content;
        using var table = new Table(scenes, 1, pace: 0);
        table.Start(() => table.Session.StartAsync("01-card-energy"));
        var view = table.View; int match = 7000, played = 0; var energy = CardMotion.StylesFor(false, 1).Effects.Energy;
        string Fill(EnergyType type) => ClientContent.EnergyTypes[type].Fill;
        // Volcarona's attack costs only Colorless Energy, so its own type counts. Articuno ex Knocks Out two on the Bench.
        var expected = new (string Scene, string[] Colors)[]
        {
            ("evolve", [energy.Rush.Color]), ("evolve-bench", [energy.Rush.Color]), ("trainer", [energy.Burst.Color]), ("stadium", [energy.Stadium]), ("tool", [energy.Tool]),
            ("weakness", [Fill(EnergyType.Lightning)]), ("burn", [Fill(EnergyType.Fire)]), ("double-knockout", [Fill(EnergyType.Water), energy.Beam.Color]),
        };
        foreach (var (name, colors) in expected)
            foreach (string viewer in new[] { "A", "B" })
            {
                string what = $"{name} as {viewer} sees it"; var scene = MotionScenes.Play(name, viewer, cards, rules);
                if (!frames) view.SetAnimationPace(ClientSettings.FastPace);
                Begin(scene, frames ? 1 : Slower(name), what);
                var script = view.Motion.Script!; var streaks = script.Streaks;
                Require(streaks.Select(s => s.Path.Color).Distinct().ToHashSet().SetEquals(colors.Select(Color.Parse)), $"The energy is {string.Join(", ", streaks.Select(s => s.Path.Color).Distinct())} instead of {string.Join(", ", colors)}: {what}");
                Require(streaks.All(s => s.Path.From >= 0 && s.Path.Until <= script.Length + .01 && s.Path.Until > s.Path.From), "An effect is cut off when the board is drawn: " + what);
                Require(name.StartsWith("evolve", StringComparison.Ordinal) == script.Movers.Any(m => m.Whitest.White == 1), "Only a card that evolves whites out: " + what);
                if (frames) table.Film("energy-" + name + "-" + viewer); else Flashes(name, what);
                Rested(scene, what);
                view.SetAnimationPace(ClientSettings.NormalPace);

                if (!MotionScenes.Played.Contains(name)) continue; // the prepared attacks are cut short and reduced in a check of their own

                // Cut short while its energy is seen.
                Begin(scene, 1, what);
                double middle = view.Motion.Script!.Streaks.Average(s => (s.Path.From + s.Path.Until) / 2);
                table.Until(() => !view.Moving || view.Motion.Elapsed >= middle, what: what);
                Require(view.Moving, "It was over before it was cut short: " + what);
                table.Tap(view.Stage!.EndTurnButton);
                Rested(scene, what + ", cut short");

                view.SetMotion(ClientSettings.ReducedMotion); Table.Wait(1);
                Begin(scene, 1, what + ", reduced");
                Require(view.Motion.Script!.Streaks.Count == 0 && view.Motion.Script.Movers.All(m => m.Whitest.White == 0), "Energy is seen with reduced motion: " + what);
                table.Tap(view.Stage!.EndTurnButton);
                Rested(scene, what + ", reduced");
                view.SetMotion(ClientSettings.FullMotion); Table.Wait(1);
            }
        // The other prepared moves have no energy of their own to look at. A Trainer that draws comes closest to the limit, also at Normal speed.
        if (!frames)
            foreach (var (name, speed) in MotionScenes.Names.Except(expected.Select(e => e.Scene)).Select(n => (n, ClientSettings.FastPace)).Append(("trainer", ClientSettings.NormalPace)))
                foreach (string viewer in new[] { "A", "B" })
                {
                    string what = $"{name} as {viewer} sees it, at speed {speed}"; var scene = MotionScenes.Play(name, viewer, cards, rules);
                    view.SetAnimationPace(speed); Begin(scene, Slower(name), what); Flashes(name, what); Rested(scene, what);
                }
        view.SetAnimationPace(ClientSettings.NormalPace);
        Attacks();
        Require(EnergyStreak.HeldBytes > 0 && ResourceManager.Ledger.Held(ResourceOwner.Effects) == EnergyStreak.HeldBytes, "The energy's pictures are not in the ledger.");
        ResourceManager.ReleaseIdle();
        Require(EnergyStreak.HeldBytes == 0 && ResourceManager.Ledger.Held(ResourceOwner.Effects) == 0, "The energy's pictures are not given back.");
        return played;

        // Every attack of every released card has a color: of the first typed Energy it costs, or else of its Pokémon.
        void Attacks()
        {
            int checkedAttacks = 0;
            foreach (var card in scenes.Catalog!.LibraryAsync(System.Globalization.CultureInfo.GetCultureInfo("en")).GetAwaiter().GetResult().Select(c => c.Card).Where(c => c.Face?.Kind == CardFacets.Pokemon))
                foreach (var attack in card.Face!.Attacks)
                {
                    var typed = attack.Cost.Where(e => e != EnergyType.Colorless).ToArray(); var type = typed.Length > 0 ? typed[0] : card.Face.Types[0];
                    var color = MotionScript.ColorOf(attack, card, energy); checkedAttacks++;
                    Require(color == Color.Parse(type == EnergyType.Colorless ? energy.Attack.Color : Fill(type)), $"{card.Face.Name}'s {attack.Name} shoots {color}.");
                }
            Require(checkedAttacks > 700, $"Only {checkedAttacks} attacks were looked at.");
        }

        void Begin(MotionScenes.Scene scene, double pace, string what)
        {
            var id = new SessionId(++match); played++;
            table.Host.MotionPace = 0; view.ShowPreview(scene.Before with { SessionId = id }); Table.Wait(50);
            table.Host.MotionPace = pace; view.ShowPreview(scene.After with { SessionId = id });
            table.Until(() => view.Motion.Synchronized || !view.Moving, what: what);
            Require(view.Motion.Synchronized, "It does not play: " + what);
        }
        void Rested(MotionScenes.Scene scene, string what)
        {
            table.Until(() => !view.Moving, what: what);
            Require(!view.Motion.Layer.Children.OfType<EnergyStreak>().Any(), "Energy lies over the board: " + what);
            table.Until(() => view.MomentsShown.Count == 0, what: what);
            table.RequireBoard(what, live: false);
        }

        // It is played slower and judged at the speed the player has, so that enough frames are seen on a slow computer. A card as large as the table takes the longest to draw.
        static double Slower(string name) => MotionScenes.Played.Contains(name) ? 4 : 1.5;
        void Flashes(string name, string what)
        {
            var seen = new List<(double Time, double[] Light)>();
            for (; view.Moving; Table.Wait(1)) if (view.Motion.Synchronized) seen.Add((view.Motion.Elapsed / Slower(name), LightOf(table)));
            FewFlashes(seen, what);
        }
    }

    private const int Across = 12, Down = 20;
    /// <summary>
    /// By the general rule for flashes (WCAG 2.3.1): brighter and darker again by a tenth, where the darker is under .8, over an area. Here a twentieth of the table is
    /// an area: on a phone held close, that is about the area the rule allows.
    /// </summary>
    private static void FewFlashes(List<(double Time, double[] Light)> seen, string what)
    {
        Require(seen.Count > 20, $"Only {seen.Count} frames were seen: {what}");
        var ends = Ends(seen); int most = 0;
        foreach (var (from, _) in seen) most = Math.Max(most, ends.Count(e => e.Count(t => t >= from && t < from + 1000) > 6));
        Require(most < Across * Down / 20, $"{most} of {Across * Down} places flash more than three times in a second: {what}");
    }
    /// <summary>When the brightness of each place turned round, by a tenth or more.</summary>
    private static List<double>[] Ends(List<(double Time, double[] Light)> seen)
    {
        var ends = new List<double>[Across * Down];
        for (int cell = 0; cell < ends.Length; cell++)
        {
            ends[cell] = []; double low = seen[0].Light[cell], high = low; int way = 0;
            foreach (var (time, light) in seen)
            {
                double now = light[cell];
                if (way >= 0 && now > high) high = now; if (way <= 0 && now < low) low = now;
                // Each change of direction is half a flash.
                if (way <= 0 && now - low >= .1 && low < .8) { way = 1; high = now; ends[cell].Add(time); }
                else if (way >= 0 && high - now >= .1 && now < .8) { way = -1; low = now; ends[cell].Add(time); }
            }
        }
        return ends;
    }
    /// <summary>The brightness of the window as it is seen, place for place.</summary>
    private static double[] LightOf(Table table)
    {
        using var frame = table.Window.CaptureRenderedFrame()!; using var pixels = frame.Lock();
        var all = new byte[pixels.RowBytes * pixels.Size.Height]; System.Runtime.InteropServices.Marshal.Copy(pixels.Address, all, 0, all.Length);
        var light = new double[Across * Down]; var count = new int[light.Length]; bool rgba = pixels.Format == global::Avalonia.Platform.PixelFormat.Rgba8888;
        for (int y = 0; y < pixels.Size.Height; y += 4)
            for (int x = 0; x < pixels.Size.Width; x += 4)
            {
                int at = y * pixels.RowBytes + x * 4, cell = y * Down / pixels.Size.Height * Across + x * Across / pixels.Size.Width;
                light[cell] += .2126 * Linear(all[at + (rgba ? 0 : 2)]) + .7152 * Linear(all[at + 1]) + .0722 * Linear(all[at + (rgba ? 2 : 0)]); count[cell]++;
            }
        for (int i = 0; i < light.Length; i++) light[i] /= count[i];
        return light;
        static double Linear(byte value) => value / 255.0 is var v && v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4);
    }
}
