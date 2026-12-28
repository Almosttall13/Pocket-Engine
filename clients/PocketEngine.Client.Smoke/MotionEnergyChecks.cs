using Avalonia.Headless;
using Avalonia.Media;
using PocketEngine.Client.Avalonia;
using PocketEngine.Client.Core;
using PocketEngine.Presentation;
using PocketEngine.Tests;

namespace PocketEngine.Client.Smoke;

/// <summary>
/// The energy effects (Milestone 9 E1), played by the real engine for both players: each has its color, is over when its board is drawn, and leaves nothing behind; a
/// tap ends it at once, and reduced motion has none.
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
                Begin(scene, 1, what);
                var script = view.Motion.Script!; var streaks = script.Streaks;
                Require(streaks.Select(s => s.Path.Color).Distinct().ToHashSet().SetEquals(colors.Select(Color.Parse)), $"The energy is {string.Join(", ", streaks.Select(s => s.Path.Color).Distinct())} instead of {string.Join(", ", colors)}: {what}");
                Require(streaks.All(s => s.Path.From >= 0 && s.Path.Until <= script.Length + .01 && s.Path.Until > s.Path.From), "An effect is cut off when the board is drawn: " + what);
                Require(name.StartsWith("evolve", StringComparison.Ordinal) == script.Movers.Any(m => m.Whitest.White == 1), "Only a card that evolves whites out: " + what);
                if (frames) table.Film("energy-" + name + "-" + viewer);
                Rested(scene, what);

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
    }
}
