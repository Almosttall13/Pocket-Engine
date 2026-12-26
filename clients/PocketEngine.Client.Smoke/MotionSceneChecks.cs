using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;
using PocketEngine.Client.Core;
using PocketEngine.Presentation;
using PocketEngine.Tests;

namespace PocketEngine.Client.Smoke;

/// <summary>
/// Whole attacks on the drawn table (Milestone 7 A3): Weakness, Bench damage, a double Knock Out, coins, Poison and recovery coins at Checkup and the last point, as each player sees
/// them. At every moment each card shows the damage it had then, the score and the result wait for their turn, and nothing is told twice. A tap at any point of
/// one leaves the published board. With reduced motion the same is told in the same order, and nothing travels.
/// </summary>
public static partial class MotionChecks
{
    private static void Prepared(PreparedScenes scenes, bool frames, string? only = null)
    {
        var (cards, rules) = scenes.Catalog!.Content;
        using var table = new Table(scenes, 1, pace: 0, moments: true);
        table.Start(() => table.Session.StartAsync("01-card-energy"));
        int number = 0;
        foreach (string name in MotionScenes.Names.Where(n => only == null || n == only))
            foreach (string viewer in new[] { "A", "B" })
            {
                // A session of its own each time, as every match has.
                int match = 1000 + ++number;
                var scene = MotionScenes.Play(name, viewer, cards, rules);
                BattlefieldPresentation before = scene.Before with { SessionId = new(match) }, after = scene.After with { SessionId = new(match) };
                string what = $"{name} as {viewer} sees it";
                Begin(before, after, frames ? 1 : .6, what);
                // On a phone the table's own pictures take a moment, and the cards of the motion lie over it until then.
                bool held = name == "weakness"; if (held) table.View.Motion.MayRest = () => false;
                if (frames) table.Film("scene-" + name + "-" + viewer); else Follow(before, after, what);
                table.Until(() => !table.Moving, what: what);
                if (held)
                {
                    for (int looks = 0; table.View.Motion.Layer.Children.Count > 0; looks++)
                    {
                        Require(Marked() > 300, $"The damage goes out when the cards come to rest, at look {looks} ({Marked()} pixels): {what}");
                        Table.Wait(15);
                    }
                    Require(Marked() > 300, "The board does not go on with the damage: " + what);
                    table.View.Motion.MayRest = () => true;
                }
                Require(table.View.Motion.Count.Ended == number * 2 - 1, "It did not play to its end: " + what);
                Require(table.View.MomentsShown.All(m => m.Moment.Kind != CardMomentKind.Knockout), "A Knock Out is shown again over the board: " + what);
                Rested(after, what);

                table.View.SetMotion(ClientSettings.ReducedMotion); Table.Wait(1);
                before = before with { SessionId = new(match + 250) }; after = after with { SessionId = new(match + 250) };
                Begin(before, after, 1, what + ", reduced");
                Require(table.View.Motion.Script!.Movers.All(m => m.First == m.Last.Centre), "Something travels with reduced motion: " + what);
                if (frames) table.Film("scene-reduced-" + name + "-" + viewer); else Follow(before, after, what + ", reduced");
                table.Until(() => !table.Moving, what: what);
                Require(table.View.Motion.Count.Ended == number * 2, "It did not play to its end, reduced: " + what);
                Rested(after, what + ", reduced");
                table.View.SetMotion(ClientSettings.FullMotion); Table.Wait(1);

                // The same again, cut short somewhere else each time.
                before = before with { SessionId = new(match + 500) }; after = after with { SessionId = new(match + 500) };
                Begin(before, after, .6, what);
                double cut = table.View.Motion.Length * (.08 + .42 * number / MotionScenes.Names.Count);
                table.Until(() => !table.Moving || table.View.Motion.Elapsed >= cut, what: what);
                Require(table.Moving, "It was over before it was cut short: " + what);
                table.Tap(table.View.Stage!.EndTurnButton);
                table.Until(() => !table.Moving, 2000, "the end after a tap: " + what);
                // What the tap put on the cards goes on over the board. Popping in there, it would be gone for a moment. (One that is nearly over fades out.)
                bool fades = table.View.Stage!.GetVisualDescendants().OfType<Grid>().Any(g => g.Name == "card_moment" && g.Children[^1].RenderTransform != null);
                Require(!fades, "What is said on a card fades in again after a tap: " + what);
                Rested(after, what + ", cut short at " + (int)cut);
                Require(table.View.Motion.Count.Started == number * 3, "Something else moved: " + what);
            }

        // The longest words, large, on the narrowest and the widest tables.
        if (frames)
            foreach (var (width, height) in new[] { (360, 640), (599, 1064), (1080, 1440) })
                foreach (string name in MotionScenes.Names.Where(n => only == null || n == only))
                {
                    table.Window.Width = width; table.Window.Height = height; Table.Wait(30);
                    table.View.SetLanguage(true); table.View.SetTextScale(1.5);
                    int match = 3000 + ++number; string viewer = number % 2 == 0 ? "A" : "B";
                    var scene = MotionScenes.Play(name, viewer, cards, rules, "es");
                    Begin(scene.Before with { SessionId = new(match) }, scene.After with { SessionId = new(match) }, 1, name);
                    table.Film($"large-{width}-{name}-{viewer}");
                }

        void Begin(BattlefieldPresentation before, BattlefieldPresentation after, double pace, string what)
        {
            table.Host.MotionPace = 0;
            table.View.ShowPreview(before); Table.Wait(50);
            table.Host.MotionPace = pace;
            table.View.ShowPreview(after);
            table.Until(() => table.View.Motion.Synchronized || !table.View.Moving, what: what);
            Require(table.View.Motion.Synchronized, "It does not play: " + what);
        }

        void Follow(BattlefieldPresentation before, BattlefieldPresentation after, string what)
        {
            var view = table.View; var script = view.Motion.Script!; var plan = script.Plan;
            var start = MotionBoard.Of(before); var seen = new HashSet<int>();
            for (; table.Moving; Table.Wait(12))
            {
                double now = view.Motion.Elapsed;
                int at = -1; while (at + 1 < plan.Steps.Length && plan.Steps[at + 1].Start <= now - 25) at++;
                // Near the change from one step to the next, either may be on screen.
                if (!table.Moving || at < 0 || at + 1 < plan.Steps.Length && plan.Steps[at + 1].Start < now + 25 || now > script.Length - 40) continue;
                seen.Add(at);
                var step = plan.Steps[at]; var was = at == 0 ? start : plan.Steps[at - 1].After;
                foreach (var side in step.After.Sides)
                    foreach (var pokemon in side.Spots.OfType<MotionPokemon>())
                    {
                        var shown = script.MoverOf(pokemon.Id, now) is { } mover ? mover.Shows(now).GetSelfAndVisualDescendants().OfType<CardTile>().FirstOrDefault()?.Card : view.Stage!.TileOf(pokemon.Id)?.Card;
                        // What an attack did shows with the hit itself; what a step brings to a card shows when it has arrived.
                        bool atOnce = step.Kind is MotionKind.Hit or MotionKind.Heal or MotionKind.Status;
                        var expected = atOnce ? pokemon : was.Sides.SelectMany(s => s.Spots).FirstOrDefault(p => p?.Id == pokemon.Id) ?? pokemon;
                        Require(shown?.Damage == expected.Damage, $"{pokemon.DefinitionKey} shows {shown?.Damage} damage instead of {expected.Damage} during step {at}, {step.Kind}: {what}");
                    }
                foreach (var side in was.Sides) Require(Points(side.PlayerId) == side.Points, $"The score is {Points(side.PlayerId)} instead of {side.Points} during step {at}, {step.Kind}: {what}");
                foreach (var side in was.Sides)
                {
                    int deck = table.Deck(side.PlayerId), left = step.After.Side(side.PlayerId)!.DeckCount;
                    Require(deck <= Math.Max(side.DeckCount, left) && deck >= Math.Min(side.DeckCount, left), $"The deck of {side.PlayerId} shows {deck} instead of {side.DeckCount} to {left} during step {at}, {step.Kind}: {what}");
                }
                Require(!view.ResultShown, "The result covers the attack: " + what);
            }
            Require(Enumerable.Range(0, plan.Steps.Length).Where(i => plan.Steps[i].Time > 250).All(seen.Contains), $"Only steps {string.Join(", ", seen)} were seen: {what}");
        }

        // How much of the damage marker's red is on the table.
        int Marked()
        {
            using var frame = table.Window.CaptureRenderedFrame()!; using var pixels = frame.Lock();
            var now = new byte[pixels.RowBytes * pixels.Size.Height];
            System.Runtime.InteropServices.Marshal.Copy(pixels.Address, now, 0, now.Length);
            var red = ((global::Avalonia.Media.ISolidColorBrush)ClientTheme.Brush("hit")).Color; int count = 0;
            bool rgba = pixels.Format == global::Avalonia.Platform.PixelFormat.Rgba8888;
            for (int i = 0; i + 3 < now.Length; i += 4)
                if (Math.Abs(now[i + (rgba ? 0 : 2)] - red.R) < 8 && Math.Abs(now[i + 1] - red.G) < 8 && Math.Abs(now[i + (rgba ? 2 : 0)] - red.B) < 8) count++;
            return count;
        }

        // "You, Player 1, Points 1 / 3"
        int Points(string player) => table.View.GetVisualDescendants().OfType<Border>().Where(b => b.Name == "hud_bar").Select(b => AutomationProperties.GetName(b)!.Split(", "))
            .Where(said => said[1] == player).Select(said => int.Parse(said[2].Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture)).Single();

        void Rested(BattlefieldPresentation after, string what)
        {
            Require(ReferenceEquals(table.View.Presentation, after), "The published board is not on the table: " + what);
            table.Until(() => table.View.MomentsShown.Count == 0 && (after.Result == null || table.View.ResultShown), what: what);
            table.RequireBoard(what, live: false);
        }
    }
}
