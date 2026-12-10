using System.Globalization;
using PocketEngine.Actions;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Tests;

/// <summary>The start of a match in the Battle Log: who goes first, and a player redrawing an opening hand with no Basic Pokémon.</summary>
public static class MatchStartHistoryTests
{
    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Battle Log: a mulligan reads as a new opening hand, for either player, and the start names who goes first", () =>
        {
            var cards = new CardDatabase().Add(World.Mon("Visible", "fire", 80));
            var view = new GameView("history", "A", GameStatus.Setup, TurnPhase.Action, 0, null, null, null, ["A", "B"], null,
                new Dictionary<string, PlayerView>
                {
                    ["A"] = new("A", [EnergyType.Fire], 0, null, [], [], 5, 15, [], [], null, false, []),
                    ["B"] = new("B", [EnergyType.Water], 0, null, [], [], 5, 15, [], [], null, false, []),
                }, null);
            var bus = new EventBus();
            bus.Emit(new Mulligan("B", 1));
            bus.Emit(new GameStarted("history", ["A", "B"], "B"));
            var history = new MatchHistory(cards, CultureInfo.GetCultureInfo("en"));
            history.Add(new SeatUpdate(view, bus.GetLogFor("A"), bus.Count, null), 1);
            var rows = history.Snapshot().Rows;
            Check.Seq(["history.mulligan", "history.started"], rows.Select(r => r.Message.Key));
            Check.Eq("B had no Basic Pokémon and drew a new opening hand.", rows[0].Text);
            Check.Eq("Match started. B goes first.", rows[1].Text);
        });

        yield return ("Battle Log: a real deal that mulligans shows the line to both seats", () =>
        {
            // A deck with one Basic among twenty cards misses it in most five-card hands, so a mulligan comes within a few seeds.
            string root = World.RepoRoot();
            var cards = CardDatabase.FromDirectory(Path.Combine(root, "data/cards"));
            var rules = Ruleset.LoadFromFile(Path.Combine(root, "data/rulesets/pocket-v4.json"));
            var deck = DeckList.LoadFromFile(Path.Combine(root, "data/decks/pikachu-ex.json")).Resolve(cards);
            var basic = deck.First(e => cards.Get(e.Key).Pokemon?.Stage == PokemonStage.Basic);
            // One Basic and nineteen Item cards (two of each of ten names, one dropped): legal, and most opening hands miss the Basic.
            var items = cards.All().Where(c => c.Trainer != null && c.Pokemon == null).GroupBy(c => c.Name, StringComparer.Ordinal)
                .Select(g => g.OrderBy(c => c.Key, StringComparer.Ordinal).First()).OrderBy(c => c.Key, StringComparer.Ordinal).Take(10).ToList();
            List<DeckListEntry> sparse = [new(basic.Key, 1), .. items.Select((c, i) => new DeckListEntry(c.Key, i == 0 ? 1 : 2))];
            Check.Eq(20, sparse.Sum(e => e.Count));
            for (long seed = 1; seed <= 20; seed++)
            {
                var bus = new EventBus();
                var engine = new RulesEngine(rules, cards, bus, new Rng(seed));
                engine.StartGame("mulligan-" + seed, [new("A", ["lightning"], sparse), new("B", ["lightning"], deck)], seed);
                if (!bus.GetLogFor("A").Any(e => e.Data is Mulligan)) continue;
                foreach (string seat in new[] { "A", "B" })
                {
                    var history = new MatchHistory(cards, CultureInfo.GetCultureInfo("en"));
                    history.Add(new SeatUpdate(engine.ViewFor(seat), bus.GetLogFor(seat), bus.Count, null), 1);
                    Check.True(history.Snapshot().Rows.Any(r => r.Message.Key == "history.mulligan" && r.Text.StartsWith("A ", StringComparison.Ordinal)), seat + " sees A's mulligan");
                }
                return;
            }
            throw new Exception("No mulligan in 20 seeds");
        });

        yield return ("Opening board: a player who placed shows the other seat a face-down count, from the public hand count, and nothing before Ready", () =>
        {
            string root = World.RepoRoot();
            var cards = CardDatabase.FromDirectory(Path.Combine(root, "data/cards"));
            var rules = Ruleset.LoadFromFile(Path.Combine(root, "data/rulesets/pocket-v4.json"));
            var deck = DeckList.LoadFromFile(Path.Combine(root, "data/decks/pikachu-ex.json")).Resolve(cards);
            var projector = new BattlefieldProjector(cards, rules);
            for (long seed = 1; seed <= 20; seed++)
            {
                var engine = new RulesEngine(rules, cards, new EventBus(), new Rng(seed));
                engine.StartGame("hidden-" + seed, [new("A", ["lightning"], deck), new("B", ["lightning"], deck)], seed);
                var before = projector.Project(new SeatUpdate(engine.ViewFor("A"), [], 0, null)).Opponent;
                Check.True(before.OpeningHidden && !before.SetupReady && before.HiddenOpeningCount == 0, "nothing shows before B places");
                var basics = engine.ViewFor("B").Players["B"].Hand.Where(c => cards.Get(c.DefinitionKey).Pokemon?.Stage == PokemonStage.Basic).Select(c => c.InstanceId).ToList();
                if (basics.Count < 3) continue;
                engine.Act(new SetupPlacementAction("B", basics[0], [basics[1], basics[2]]));
                var after = projector.Project(new SeatUpdate(engine.ViewFor("A"), [], 0, null)).Opponent;
                Check.True(after.OpeningHidden && after.SetupReady && after.Active.Pokemon == null, "B's board stays hidden from A");
                Check.Eq(3, after.HiddenOpeningCount);
                Check.Eq(0, projector.Project(new SeatUpdate(engine.ViewFor("B"), [], 0, null)).Player.HiddenOpeningCount);
                return;
            }
            throw new Exception("No hand with three Basics in 20 seeds");
        });
    }
}
