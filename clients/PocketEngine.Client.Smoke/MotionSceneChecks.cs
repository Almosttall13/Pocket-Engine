using Avalonia;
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
/// Whole attacks and Abilities on the drawn table (Milestone 7 A3, Milestone 9 E2): Weakness, Bench damage, a double Knock Out, coins, Poison and recovery coins at Checkup and the last point, as each player sees
/// them. At every moment each card shows the damage it had then, the score and the result wait for their turn, and nothing is told twice. Coins say nothing until they land,
/// HP is counted from the old number to the new one, a plaque names the Ability and a banner says whose turn it is. A tap at any point of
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
                        Require(Marked() < 50, $"The damage is still there when the cards come to rest, at look {looks} ({Marked()} pixels): {what}");
                        Table.Wait(15);
                    }
                    Require(Marked() < 50, "The board repeats the damage: " + what);
                    table.View.Motion.MayRest = () => true;
                }
                Require(table.View.Motion.Count.Ended == number * 2 - 1, "It did not play to its end: " + what);
                Require(table.View.MomentsShown.All(m => m.Moment.Kind == CardMomentKind.Coins), "A hit, a heal or a Knock Out is shown again over the board: " + what);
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
            var start = MotionBoard.Of(before); var seen = new HashSet<int>(); int told = 0; var counted = new Dictionary<(int, string), List<int>>();
            Moments(before, after, what);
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
                        bool atOnce = step.Kind is MotionKind.Hit or MotionKind.Heal or MotionKind.Status or MotionKind.Cure;
                        var expected = atOnce ? pokemon : was.Sides.SelectMany(s => s.Spots).FirstOrDefault(p => p?.Id == pokemon.Id) ?? pokemon;
                        if (script.MoverOf(pokemon.Id, now) is { } counts && counts.Shows(now).GetSelfAndVisualDescendants().OfType<CardTile>().FirstOrDefault()?.Face.ShownHp is { } hp && expected.MaxHp is { } max && was.Sides.SelectMany(s => s.Spots).FirstOrDefault(p => p?.Id == pokemon.Id) is { MaxHp: { } maxWas } old)
                        {
                            int goes = Math.Max(0, max - expected.Damage), from = Math.Max(0, maxWas - old.Damage);
                            if (!atOnce) Require(hp == goes, $"{pokemon.DefinitionKey} says {hp} HP instead of {goes} during step {at}, {step.Kind}: {what}");
                            else
                            {
                                // The HP waits until the number of the hit or the heal is gone.
                                if (step.Kind is MotionKind.Hit or MotionKind.Heal && from != goes && script.Movers.Any(m => m.LiesOnCard && m.SeenAt(now) && m.Content.GetVisualDescendants().Any(v => v.Name is "moment_hit" or "moment_heal")))
                                { told++; Require(hp == from, $"{pokemon.DefinitionKey} says {hp} HP instead of {from} while its number is up: {what}"); }
                                Require(hp >= Math.Min(from, goes) && hp <= Math.Max(from, goes), $"{pokemon.DefinitionKey} says {hp} HP between {from} and {goes}: {what}");
                                if (!counted.TryGetValue((at, pokemon.Id), out var numbers)) counted[(at, pokemon.Id)] = numbers = [];
                                Require(numbers.Count == 0 || Math.Sign(hp - numbers[^1]) is var way && (way == 0 || way == Math.Sign(goes - from)), $"HP goes back from {numbers.LastOrDefault()} to {hp}: {what}");
                                if (from != goes) numbers.Add(hp);
                            }
                        }
                        Require(shown?.Damage == expected.Damage, $"{pokemon.DefinitionKey} shows {shown?.Damage} damage instead of {expected.Damage} during step {at}, {step.Kind}: {what}");
                    }
                foreach (var side in was.Sides) Require(Points(side.PlayerId) == side.Points, $"The score is {Points(side.PlayerId)} instead of {side.Points} during step {at}, {step.Kind}: {what}");
                foreach (var side in was.Sides)
                {
                    int deck = table.Deck(side.PlayerId), left = step.After.Side(side.PlayerId)!.DeckCount;
                    Require(deck <= Math.Max(side.DeckCount, left) && deck >= Math.Min(side.DeckCount, left), $"The deck of {side.PlayerId} shows {deck} instead of {side.DeckCount} to {left} during step {at}, {step.Kind}: {what}");
                }
                Coins(now, what);
                Require(!view.ResultShown, "The result covers the attack: " + what);
            }
            Require(Enumerable.Range(0, plan.Steps.Length).Where(i => plan.Steps[i].Time > 250).All(seen.Contains), $"Only steps {string.Join(", ", seen)} were seen: {what}");
            Require(told > 0 || after.Events.Moments.All(m => m.Kind != CardMomentKind.Hit), "No hit was seen with its number: " + what);
            // The last step's numbers may still be on their way when the board is drawn.
            if (!script.Reduced && counted.Values.FirstOrDefault(n => n.Count > 0) is { } count) Require(count.Distinct().Count() > 2, $"HP is not counted ({string.Join(", ", count)}): {what}");
        }

        // The banners a plan needs are there with the right words, and every coin ends exactly where the marker has it.
        void Moments(BattlefieldPresentation before, BattlefieldPresentation after, string what)
        {
            var script = table.View.Motion.Script!; bool spanish = table.View.Settings.Spanish;
            var said = script.Movers.Where(m => m.Content.Name == "motion_banner").Select(m => string.Join("|", m.Content.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text))).ToArray();
            foreach (var step in script.Plan.Steps)
            {
                if (step.Kind == MotionKind.Turn) Require(said.Contains(SceneText.T(spanish, step.Player == after.ViewerId ? "turn-banner-you" : "turn-banner-opponent")), "No banner says whose turn it is: " + what);
                if (step.Kind == MotionKind.Status) Conditions(script, step, what);
                if (step.Kind != MotionKind.Ability) continue;
                var face = new[] { before.Player, before.Opponent }.Single(p => p.PlayerId == step.Player).Active.Pokemon!.Face!;
                var plaque = script.Movers.Where(m => m.Content.Name == "motion_plaque").Select(m => string.Join("|", m.Content.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text)));
                Require(plaque.Contains(SceneText.T(spanish, "ability") + "|" + face.Abilities.Single().Name), $"No plaque names {face.Abilities.Single().Name}: {what}");
                Require(script.Movers.Any(m => m.Content.GetVisualDescendants().Any(v => v.Name == "motion_glow")), "The Pokémon does not glow: " + what);
            }
            if (script.Reduced) { Require(!script.Movers.Any(m => m.Content.Name == "motion_coin"), "Coins fly with reduced motion: " + what); return; }
            var coins = script.Flipped.Select(f => f.Coin).ToArray();
            int flipped = after.Events.Moments.Sum(m => m.Coins.Length);
            Require(coins.Length == flipped, $"{coins.Length} coins fly instead of {flipped}: {what}");
            var spots = script.Movers.Where(m => m.LiesOnCard).SelectMany(m => m.Content.GetVisualDescendants().OfType<Control>().Where(c => c.Name is "coin_heads" or "coin_tails").Select(c =>
                (c.Name, At: m.Last.Centre + (c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), m.Root)!.Value - new Rect(m.Root.Bounds.Size).Center)))).ToArray();
            foreach (var (coin, spot) in coins.Zip(spots))
                Require(((Panel)coin.Content).Children[0].Name == spot.Name && Math.Abs(coin.Last.Centre.X - spot.At.X) < .6 && Math.Abs(coin.Last.Centre.Y - spot.At.Y) < .6, $"A coin lands at {coin.Last.Centre} and is then at {spot.At}: {what}");
        }

        // Each new condition tints its card and sends its parts off it, all gone when the step is over. With reduced motion there is only the tint.
        void Conditions(MotionScript script, MotionStep step, string what)
        {
            var during = script.Movers.Where(m => m.Span.From >= step.Start - 1 && m.Span.From < step.End).ToArray();
            var tints = during.Where(m => m.Content.Name == "condition_tint").ToArray(); var parts = during.Where(m => m.Content.Name == "condition_part").ToArray();
            Require(tints.Length > 0, "A Special Condition does not tint the card: " + what);
            Require(script.Reduced ? parts.Length == 0 : parts.Length >= 6, $"{parts.Length} parts come off a card with a new Special Condition: {what}");
            Require(tints.Concat(parts).All(m => !m.SeenAt(step.End + 1)), "What a Special Condition shows stays after its step: " + what);
        }

        // A coin shows its result only once it has landed, and the marker with the count comes after the last one.
        void Coins(double now, string what)
        {
            foreach (var (coin, lands) in table.View.Motion.Script!.Flipped)
            {
                var sides = ((Panel)coin.Content).Children; bool landed = sides[0].Opacity == 1;
                Require(landed ? sides[1].Opacity == 0 : sides[0].Opacity < .01 && sides[1].Opacity == 1, "A coin shows two sides: " + what);
                Require(!landed || now >= lands - 1, $"A coin shows its result at {now}, before it lands at {lands}: {what}");
                Require(landed || !coin.SeenAt(now) || now < lands + 60, $"A coin that landed at {lands} does not show its result at {now}: {what}");
            }
        }

        // How much of the damage star's inside is on the table.
        int Marked()
        {
            using var frame = table.Window.CaptureRenderedFrame()!; using var pixels = frame.Lock();
            var now = new byte[pixels.RowBytes * pixels.Size.Height];
            System.Runtime.InteropServices.Marshal.Copy(pixels.Address, now, 0, now.Length);
            var red = ((global::Avalonia.Media.ISolidColorBrush)ClientTheme.Brush("hitCore")).Color; int count = 0;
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
