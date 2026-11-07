using System.Text.Json.Nodes;
using PocketEngine.Ai;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Tests;

/// <summary>DeckRules.Scenario is a test/tool facility: off unless the engine opts in, marked in the game, its events and its saves, and unable to launder a real game.</summary>
public static class ScenarioTests
{
    private static readonly Lazy<CardDatabase> Db = new(() => TestData.All);
    private static readonly Lazy<DeckList> Deck = new(() => DeckList.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "decks", "pikachu-ex.json")));

    private static List<PlayerSetup> Players() => new() { new("A", Deck.Value.EnergyTypes, Deck.Value.Resolve(Db.Value)), new("B", Deck.Value.EnergyTypes, Deck.Value.Resolve(Db.Value)) };
    private static (RulesEngine Engine, EventBus Events, Rng Rng) Engine(bool allow, long seed = 1)
    {
        var events = new EventBus(); var rng = new Rng(seed);
        return (new RulesEngine(World.LoadRuleset(), Db.Value, events, rng) { VerifyInvariants = true, AllowScenarios = allow }, events, rng);
    }
    private static JsonNode Pick(JsonNode n, string name) => n.AsObject().First(kv => string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)).Value!;

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Scenario: an engine started the default way refuses a scenario game, before it emits an event or draws a random number", () =>
        {
            var (engine, events, rng) = Engine(allow: false); var rngBefore = rng.Snapshot();
            Check.False(engine.AllowScenarios, "off by default");
            var fresh = new RulesEngine(World.LoadRuleset(), Db.Value, new EventBus(), new Rng(1));
            Check.False(fresh.AllowScenarios, "a new engine does not allow scenarios");
            var ex = Check.Throws<RuleViolation>(() => engine.StartGameState("g", Players(), 1, DeckRules.Scenario));
            Check.Eq("SCENARIO_NOT_ALLOWED", ex.Code);
            Check.Eq(0, events.Count);
            Check.Eq(rngBefore, rng.Snapshot());
            engine.StartGameState("g", Players(), 1); // a real game starts fine on the same engine
        });

        yield return ("Scenario: the game, its start event and its save say so; a real game says nothing", () =>
        {
            var (real, realEvents, _) = Engine(false); var rs = real.StartGameState("g", Players(), 1);
            var (sc, scEvents, _) = Engine(true); var ss = sc.StartGameState("g", Players(), 1, DeckRules.Scenario);
            Check.False(rs.Scenario); Check.True(ss.Scenario);
            Check.False(realEvents.GetLog().First(e => e.Type == "GameStarted").Payload.ContainsKey("scenario"), "a real game's log is unmarked: no key at all, not even null");
            Check.True(Equals(true, scEvents.GetLog().First(e => e.Type == "GameStarted").Payload["scenario"]), "a scenario's log is marked");
            Check.False(SaveHeader.Read(real.Save()).Scenario);
            Check.True(SaveHeader.Read(sc.Save()).Scenario);
        });

        yield return ("Scenario: a scenario save is refused by an engine that does not allow scenarios, and that engine's own game is untouched", () =>
        {
            var (sc, _, _) = Engine(true); sc.StartGameState("g", Players(), 1, DeckRules.Scenario);
            var save = sc.Save();
            var (strict, _, _) = Engine(false); strict.StartGameState("real", Players(), 2);
            var before = strict.Save();
            var ex = Check.Throws<SaveIncompatibleException>(() => strict.Load(save));
            Check.True(ex.Differences.Any(d => d.Contains("scenario")), ex.Message);
            Check.Eq(before, strict.Save());
            var (permissive, _, _) = Engine(true); permissive.Load(save); // ... while one that opted in loads it, and it is still a scenario
            Check.True(permissive.State.Scenario);
        });

        yield return ("Scenario: only a scenario may re-read its card register from the table - RebaselineInvariants on a real game is refused", () =>
        {
            var (engine, _, _) = Engine(true); var state = engine.StartGameState("g", Players(), 1); // an engine that ALLOWS scenarios still cannot launder a real game
            Check.Throws<InvalidOperationException>(() => engine.RebaselineInvariants());
            var card = state.Player("A").Hand[0]; state.Player("A").Hand.Remove(card);        // a card quietly lost from a real game...
            var ex = Check.Throws<InvariantViolation>(() => engine.PerformAction(new PocketEngine.Actions.EndTurnAction("A")));
            Check.True(ex.Problems.Any(p => p.Contains("a card is lost")), ex.Message);       // ... is a violation, not a new baseline
        });

        yield return ("Scenario: a scenario save cannot be passed off as a real game - clearing its flag does not make an illegal deck legal", () =>
        {
            var (sc, _, _) = Engine(true);
            var illegal = Deck.Value.Resolve(Db.Value).Select(e => e).ToList();
            var mon = Db.Value.All().First(c => c.Pokemon?.Stage == PokemonStage.Basic).Key;
            sc.StartGameState("g", new() { new("A", new() { "fire" }, new() { new(mon, 20) }), new("B", new() { "fire" }, new() { new(mon, 20) }) }, 1, DeckRules.Scenario);
            var node = JsonNode.Parse(sc.Save())!;
            Pick(Pick(node, "State"), "Scenario").ReplaceWith(JsonValue.Create(false));
            var (strict, _, _) = Engine(false);
            var ex = Check.Throws<InvariantViolation>(() => strict.Load(node.ToJsonString()));
            Check.True(ex.Problems.Count > 0, "the register of a real game must be a legal deck");
        });

        yield return ("Scenario: a scenario's hand-made edits are adopted only when its author declares them (RebaselineInvariants) - not by an action, a refusal or Save", () =>
        {
            (RulesEngine Engine, GameState State) Build()
            {
                var (engine, _, rng) = Engine(true, 3);
                var state = engine.StartGameState("g", Players(), 3, DeckRules.Scenario);
                var agents = new[] { "A", "B" }.ToDictionary(id => id, id => new HeuristicAgent(id, Db.Value, rng, engine));
                foreach (var id in agents.Keys) engine.PerformAction(agents[id].DecideSetup(state));
                state.Player("A").Hand.Add(new CardInstance(state.Player("A").Deck[0].DefinitionKey, "A")); // conjured
                return (engine, state);
            }
            // The engine does not adopt a hand-made edit on its own: neither an action nor Save quietly rewrites the register...
            var (e1, s1) = Build();
            var saved = e1.Save();
            Check.Eq(saved, e1.Save(), "Save is a pure read");
            var ex = Check.Throws<InvariantViolation>(() => e1.PerformAction(new PocketEngine.Actions.EndTurnAction(s1.ActivePlayerId!)));
            Check.True(ex.Problems.Any(p => p.Contains("appeared from nowhere")), ex.Message);
            Check.True(e1.IsFaulted, "an unsound game faults the engine");
            // ... the scenario's author declares it, and from then on it is the scenario's card
            var (e2, s2) = Build();
            e2.RebaselineInvariants();
            e2.PerformAction(new PocketEngine.Actions.EndTurnAction(s2.ActivePlayerId!));
            var copy = Engine(true, 3).Engine; copy.Load(e2.Save());
            Check.Eq(e2.Save(), copy.Save());
        });
    }
}
