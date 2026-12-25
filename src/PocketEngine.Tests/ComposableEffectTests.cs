using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Composable effects, played through the real engine from real JSON cards: results an effect leaves (a selection, a number, a coin-flip verdict), later effects and conditions
/// that read them, what happens when the thing referred to is no longer a legal target, a game saved and loaded while paused in the middle of a sequence - and, on the loading
/// side, every way of getting a reference wrong being refused when the card database loads, not when the card is played.
/// </summary>
public static class ComposableEffectTests
{
    private const string BenchChoose1 = """{ "query": { "entity": "pokemon", "zone": { "location": "bench" }, "owner": "self" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller" } }""";

    /// <summary>A selection-only step: choose a Benched Pokemon and remember it as `id` (a Heal of 0 changes nothing).</summary>
    private static string Pick(string id) => $$"""{ "type": "Heal", "id": "{{id}}", "amount": 0, "target": {{BenchChoose1}} }""";

    private static string CardJson(string effects) => $$"""
        { "setId": "q", "setVersion": 1, "cards": [ { "id": "PROBE", "name": "Probe", "cardType": "trainer", "trainer": { "kind": "item", "effects": [ {{effects}} ], "text": {} } } ] }
        """;

    private static string WithTempFile(string text, Func<string, string?> use)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, text);
        try { return use(path)!; } finally { File.Delete(path); }
    }

    /// <summary>Loads the card; the rejection message, or null when it was accepted.</summary>
    private static string? Rejection(string effects) =>
        WithTempFile(CardJson(effects), path => { try { new CardDatabase().LoadSetFile(path); return null; } catch (Exception ex) { return ex.Message.Replace("\n", " | "); } });

    private static void Loads(string effects) => Assert.True(Rejection(effects) == null, "should load: " + Rejection(effects));

    private static void Refuses(string effects, params string[] mentions)
    {
        var message = Rejection(effects);
        Assert.True(message != null, "should have been refused at load: " + effects);
        foreach (var m in mentions) Assert.True(message!.Contains(m), $"expected the message to mention '{m}': {message}");
    }

    private static World Table(string effects) => new(db => WithTempFile(CardJson(effects), path => { db.LoadSetFile(path); return null; }));

    private static CardInstance Hand(World w)
    {
        var c = new CardInstance(w.Db.All().First(d => d.Name == "Probe").Key, "p1");
        w.P1.Hand.Add(c); w.Engine.RebaselineInvariants();
        return c;
    }

    private static PlayerAction Play(CardInstance card) => new PlayTrainerAction("p1", card.InstanceId);

    private static PlayerAction PickPokemon(World w, params CardInstance[] picks) => new SubmitChoiceAction("p1", new ChoiceResponse
    {
        ContextId = w.S.PendingChoice!.ContextId, Selected = picks.Select(p => new Candidate(CandidateIds.Pokemon(p.InstanceId))).ToList(),
    });

    private static PlayerAction PickFirstOption(World w) => new SubmitChoiceAction("p1", new ChoiceResponse
    {
        ContextId = w.S.PendingChoice!.ContextId, Selected = w.S.PendingChoice.Candidates!.Take(1).ToList(),
    });

    /// <summary>The same game in a brand-new engine: saved from `w` while paused, loaded into a fresh table built with the same cards.</summary>
    private static World Reload(World w, string effects)
    {
        var fresh = Table(effects);
        fresh.Engine.Load(w.Engine.Save());
        return fresh;
    }

    private static CardInstance On(World w, CardInstance original) => w.P1.AllBoardPokemon().First(c => c.InstanceId == original.InstanceId);

    private static bool OnBoard(World w, CardInstance original) => w.P1.AllBoardPokemon().Any(c => c.InstanceId == original.InstanceId);

    /// <summary>The table most scenarios use: Fire Active (with `activeEnergy`), a Water bench Pokemon (`water`, damaged by `waterDamage`) and a Grass one; Big Active opposite.</summary>
    private static (World W, CardInstance Active, CardInstance Water, CardInstance Grass, CardInstance Foe) Setup(string effects, string[]? activeEnergy = null, string[]? waterEnergy = null, int waterDamage = 0)
    {
        var w = Table(effects);
        var active = w.Put("p1", "Fire", "active", activeEnergy ?? Array.Empty<string>());
        var water = w.Put("p1", "Water", "bench", waterEnergy ?? Array.Empty<string>()); water.Damage = waterDamage;
        var grass = w.Put("p1", "Grass", "bench");
        var foe = w.Put("p2", "Big", "active");
        return (w, active, water, grass, foe);
    }

    /// <summary>Plays `Damage 20 if <condition>` on a table (Active with `activeEnergy` Fire Energy, a Bench Pokemon with `benchDamage`, the foe already carrying `foeDamage`) and says whether the condition held.</summary>
    private static bool Holds(string condition, int activeEnergy = 0, int foeDamage = 0, int benchDamage = 0)
    {
        var (w, _, _, _, foe) = Setup($$"""{ "type": "Damage", "amount": 20, "target": "activeOpponent", "condition": [ {{condition}} ] }""", activeEnergy: Enumerable.Repeat("fire", activeEnergy).ToArray(), waterDamage: benchDamage);
        foe.Damage = foeDamage;
        w.Engine.Act(Play(Hand(w)));
        return foe.Damage == foeDamage + 20;
    }

    public static void RegisterAll()
    {
        // ======================================================================== A. sequences and conditions
        const string Sequence = $$"""
            { "type": "Heal", "id": "healed", "amount": 30, "target": {{BenchChoose1}} },
            { "type": "Damage", "amount": 20, "target": "activeOpponent", "condition": [ { "subject": "benchSelf", "check": "damage", "operator": "==", "value": 0, "quantifier": "all" } ] }
            """;

        Test("composable A: choose -> heal -> a later effect runs only if the resulting board satisfies its condition", () =>
        {
            foreach (var (pickWater, expected) in new[] { (true, 20), (false, 0) })
            {
                var (w, _, water, grass, foe) = Setup(Sequence, waterDamage: 30);
                w.Engine.Act(Play(Hand(w)));
                Assert.True(w.S.PendingChoice != null, "the choice is asked");
                w.Engine.Act(PickPokemon(w, pickWater ? water : grass));
                Assert.Equal(expected, foe.Damage, pickWater ? "healed the damaged one: the whole Bench is undamaged now" : "healed the undamaged one: Water is still damaged");
            }
        });

        Test("composable A: a game saved while paused mid-sequence and loaded elsewhere finishes the sequence identically", () =>
        {
            var (w, _, water, _, _) = Setup(Sequence, waterDamage: 30);
            w.Engine.Act(Play(Hand(w)));
            var loaded = Reload(w, Sequence);
            Assert.True(loaded.S.PendingChoice != null, "still paused after Load");
            loaded.Engine.Act(PickPokemon(loaded, On(loaded, water)));
            Assert.Equal(20, loaded.P2.Active!.Damage);
            Assert.Equal(0, On(loaded, water).Damage);
        });

        const string SubjectIsChoice = $$"""
            { "type": "Heal", "id": "p", "amount": 0, "target": {{BenchChoose1}} },
            { "type": "Damage", "amount": 20, "target": "activeOpponent", "condition": [ { "subject": { "ref": "p" }, "check": "damage", "operator": ">", "value": 0 } ] }
            """;

        Test("composable A: a condition can be about the Pokemon an earlier effect chose, and sees it as it is NOW", () =>
        {
            foreach (var (pickDamaged, expected) in new[] { (true, 20), (false, 0) })
            {
                var (w, _, water, grass, foe) = Setup(SubjectIsChoice, waterDamage: 30);
                w.Engine.Act(Play(Hand(w)));
                w.Engine.Act(PickPokemon(w, pickDamaged ? water : grass));
                Assert.Equal(expected, foe.Damage);
            }
        });

        Test("composable A: a condition about a chosen Pokemon that is no longer a legal target is false - even with quantifier \"none\"", () =>
        {
            // The chosen Pokemon is Knocked Out by the second effect; "none of them is damaged" must not turn true just because nothing is left to be damaged.
            const string fx = $$"""
                { "type": "Heal", "id": "p", "amount": 0, "target": {{BenchChoose1}} },
                { "type": "Damage", "amount": 500, "target": { "ref": "p", "of": "target" } },
                { "type": "Damage", "amount": 20, "target": "activeOpponent", "condition": [ { "subject": { "ref": "p" }, "check": "damage", "operator": ">", "value": 0, "quantifier": "none" } ] },
                { "type": "Damage", "amount": 30, "target": "activeOpponent", "condition": [ { "subject": { "ref": "p" }, "check": "damage", "operator": ">=", "value": 0, "quantifier": "all" } ] }
                """;
            var (w, _, water, _, foe) = Setup(fx);
            w.Engine.Act(Play(Hand(w)));
            w.Engine.Act(PickPokemon(w, water));
            Assert.False(OnBoard(w, water), "Knocked Out");
            Assert.Equal(0, foe.Damage, "neither condition holds for a Pokemon that is gone");
            Assert.True(w.S.Status == GameStatus.InProgress, "and nothing faulted");
        });

        Test("composable A: a condition can compare with a number an earlier effect produced", () =>
        {
            const string fx = """
                { "type": "Draw", "id": "drawn", "amount": 2 },
                { "type": "Damage", "amount": 20, "target": "activeOpponent", "condition": [ { "subject": "activeSelf", "check": "energyAttached", "operator": ">=", "value": { "ref": "drawn", "of": "count" } } ] }
                """;
            foreach (var (energy, expected) in new[] { (2, 20), (1, 0) })
            {
                var w = Table(fx);
                w.Put("p1", "Fire", "active", Enumerable.Repeat("fire", energy).ToArray()); w.Put("p1", "Fire", "deck"); w.Put("p1", "Fire", "deck"); var foe = w.Put("p2", "Big", "active");
                w.Engine.Act(Play(Hand(w)));
                Assert.Equal(expected, foe.Damage, $"{energy} Energy against 2 cards drawn");
            }
        });

        Test("composable A: `triggered` reads a coin flip's verdict (any heads, or every coin with mode \"all\"); `value: false` asks for the opposite", () =>
        {
            const string any = """
                { "type": "FlipCoins", "id": "f", "coins": 2 },
                { "type": "Damage", "amount": 20, "target": "activeOpponent", "condition": [ { "check": "triggered", "ref": "f" } ] },
                { "type": "Damage", "amount": 10, "target": "activeOpponent", "condition": [ { "check": "triggered", "ref": "f", "value": false } ] }
                """;
            string all = any.Replace("\"coins\": 2 }", "\"coins\": 2, \"mode\": \"all\" }");
            foreach (var (fx, coins, expected) in new[]
            {
                (any, new[] { true, false }, 20),   // one heads is enough
                (any, new[] { false, false }, 10),  // no heads: not triggered
                (all, new[] { true, false }, 10),   // mode "all": one tails spoils it
                (all, new[] { true, true }, 20),
            })
            {
                var w = Table(fx);
                w.Put("p1", "Fire", "active"); var foe = w.Put("p2", "Big", "active");
                foreach (var c in coins) w.Rng.Coins.Enqueue(c);
                w.Engine.Act(Play(Hand(w)));
                Assert.Equal(expected, foe.Damage, string.Join(",", coins) + (fx == all ? " (mode all)" : " (any)"));
            }
        });

        // ======================================================================== B. results, references, and what a reference means
        const string MoveInto = $$"""
            { "type": "Heal", "id": "dest", "amount": 0, "target": {{BenchChoose1}} },
            { "type": "MoveEnergy", "id": "moved", "source": "activeSelf", "destination": { "ref": "dest", "of": "target" }, "energyType": "all", "amount": 1 },
            { "type": "Damage", "amount": 20, "target": { "ref": "dest", "of": "target" } },
            { "type": "Heal", "amount": 10, "target": { "ref": "dest", "of": "target" } }
            """;

        Test("composable B: choose a Pokemon, move Energy INTO it, then act on that same Pokemon through the reference - across a save and load", () =>
        {
            var (w, active, water, _, _) = Setup(MoveInto, activeEnergy: new[] { "fire", "fire" });
            w.Engine.Act(Play(Hand(w)));
            var loaded = Reload(w, MoveInto);
            loaded.Engine.Act(PickPokemon(loaded, On(loaded, water)));
            Assert.Equal(1, On(loaded, water).AttachedEnergy.Count, "arrived");
            Assert.Equal(1, loaded.P1.Active!.AttachedEnergy.Count, "left");
            Assert.Equal(10, On(loaded, water).Damage, "hit for 20 through the reference, healed 10 through it again");
        });

        const string MoveFrom = $$"""
            { "type": "Heal", "id": "src", "amount": 0, "target": {{BenchChoose1}} },
            { "type": "MoveEnergy", "source": { "ref": "src", "of": "target" }, "destination": "activeSelf", "energyType": "all", "amount": "all" }
            """;

        Test("composable B: MoveEnergy can take its Energy FROM a Pokemon an earlier effect chose (reference source), across a save and load", () =>
        {
            var (w, active, water, grass, _) = Setup(MoveFrom, waterEnergy: new[] { "fire", "water" });
            w.Engine.Act(Play(Hand(w)));
            var loaded = Reload(w, MoveFrom);
            loaded.Engine.Act(PickPokemon(loaded, On(loaded, water)));
            Assert.Equal(0, On(loaded, water).AttachedEnergy.Count, "the chosen Pokemon gave up its Energy");
            Assert.Equal(2, loaded.P1.Active!.AttachedEnergy.Count, "the Active received it");
        });

        Test("composable B: a card whose MoveEnergy source is a reference is playable whatever the board (legality cannot ask about a Pokemon not yet chosen)", () =>
        {
            // No Pokemon holds any Energy anywhere: a keyword source would make the card unplayable; a reference source must not.
            var (w, _, water, _, _) = Setup(MoveFrom);
            var card = Hand(w);
            Assert.True(w.Engine.GenerateLegalActions(w.S, "p1").OfType<PlayTrainerAction>().Any(a => a.HandCardInstanceId == card.InstanceId), "offered");
            w.Engine.Act(Play(card));
            w.Engine.Act(PickPokemon(w, water));
            Assert.Equal(0, w.P1.Active!.AttachedEnergy.Count, "it simply moved nothing");
            Assert.True(w.S.Status == GameStatus.InProgress, "and nothing faulted");
        });

        Test("composable B: a reference source honours the effect's `filter`", () =>
        {
            string fx = MoveFrom.Replace("\"amount\": \"all\" }", "\"amount\": \"all\", \"filter\": { \"type\": \"grass\" } }");
            var (w, _, water, grass, _) = Setup(fx, waterEnergy: new[] { "water" });
            w.Engine.Act(Play(Hand(w)));
            w.Engine.Act(PickPokemon(w, water));
            Assert.Equal(1, water.AttachedEnergy.Count, "a Water Pokemon is not a Grass Pokemon: nothing moved");
        });

        Test("composable B: a reference whose Pokemon is no longer where it was chosen from is dropped on use (moved out of the Bench)", () =>
        {
            const string fx = $$"""
                { "type": "Heal", "id": "p", "amount": 0, "target": {{BenchChoose1}} },
                { "type": "Switch", "target": "self" },
                { "type": "Damage", "amount": 20, "target": { "ref": "p", "of": "target" } },
                { "type": "MoveEnergy", "source": { "ref": "p", "of": "target" }, "destination": "benchSelf", "energyType": "all", "amount": "all" }
                """;
            var w = Table(fx);
            var active = w.Put("p1", "Fire", "active", "fire"); var only = w.Put("p1", "Water", "bench", "water"); w.Put("p2", "Big", "active");
            w.Engine.Act(Play(Hand(w)));
            if (w.S.PendingChoice != null) w.Engine.Act(PickPokemon(w, only));
            Assert.True(w.P1.Active!.InstanceId == only.InstanceId, "it was switched into the Active spot");
            Assert.Equal(0, only.Damage, "it was chosen as a BENCHED Pokemon, so the reference no longer names a legal target");
            Assert.Equal(1, only.AttachedEnergy.Count, "and its Energy was not moved");
        });

        Test("composable B: a reference to a Pokemon Knocked Out by an earlier step resolves to nothing, without a fault", () =>
        {
            const string fx = $$"""
                { "type": "Heal", "id": "p", "amount": 0, "target": {{BenchChoose1}} },
                { "type": "Damage", "amount": 500, "target": { "ref": "p", "of": "target" } },
                { "type": "Damage", "amount": 20, "target": { "ref": "p", "of": "target" } },
                { "type": "MoveEnergy", "source": { "ref": "p", "of": "target" }, "destination": "activeSelf", "energyType": "all", "amount": "all" }
                """;
            var (w, _, water, _, _) = Setup(fx, waterEnergy: new[] { "water" });
            w.Engine.Act(Play(Hand(w)));
            w.Engine.Act(PickPokemon(w, water));
            Assert.False(OnBoard(w, water));
            Assert.True(w.S.Status == GameStatus.InProgress);
        });

        // ======================================================================== C. chains of decisions
        const string Chain = $$"""
            { "type": "Heal", "id": "a", "amount": 0, "target": {{BenchChoose1}} },
            { "type": "Heal", "id": "b", "amount": 0, "target": {{BenchChoose1}} },
            { "type": "EnergyDiscard", "id": "gone", "target": { "ref": "a", "of": "target" }, "energyType": "any", "amount": 1 },
            { "type": "Damage", "amount": 30, "target": { "ref": "b", "of": "target" } }
            """;

        Test("composable C: three decisions in a row (Pokemon, Pokemon, which Energy), saved and loaded at every pause; results from the first survive to the end", () =>
        {
            var w = Table(Chain);
            w.Put("p1", "Fire", "active"); var a = w.Put("p1", "Water", "bench", "fire", "water"); var b = w.Put("p1", "Grass", "bench"); w.Put("p1", "Big", "bench"); w.Put("p2", "Big", "active");
            w.Engine.Act(Play(Hand(w)));
            var kinds = new List<string>(); var cur = w;
            while (cur.S.PendingChoice is { } pending)
            {
                kinds.Add(pending.Kind); Assert.True(kinds.Count < 6, "runaway");
                cur = Reload(cur, Chain);
                cur.Engine.Act(kinds.Count switch { 1 => PickPokemon(cur, On(cur, a)), 2 => PickPokemon(cur, On(cur, b)), _ => PickFirstOption(cur) });
            }
            Assert.Equal(3, kinds.Count, "three separate questions: " + string.Join(",", kinds));
            Assert.Equal(1, On(cur, a).AttachedEnergy.Count, "one Energy left the first choice");
            Assert.Equal(30, On(cur, b).Damage, "30 damage reached the second choice");
        });

        // ======================================================================== D. load-time validation
        Test("composable D: a reference's `of` must match what the referenced effect produces", () =>
        {
            Refuses("""{ "type": "Heal", "id": "x", "amount": 0, "target": "self" }, { "type": "Draw", "amount": { "ref": "x", "of": "bogus" } }""", "unknown `of` 'bogus'");
            Refuses("""{ "type": "RemoveStatus", "id": "x", "target": "self" }, { "type": "Draw", "amount": { "ref": "x", "of": "count" } }""", "'x'", "(RemoveStatus)", "produces a selection");
            Refuses("""{ "type": "Heal", "id": "x", "amount": 0, "target": "self" }, { "type": "Draw", "amount": { "ref": "x", "of": "triggered" } }""", "coin-flip verdict");
            Refuses("""{ "type": "Draw", "id": "d", "amount": 1 }, { "type": "Heal", "amount": 10, "target": { "ref": "d", "of": "target" } }""", "'d'", "(Draw)", "produces a number");
            Refuses("""{ "type": "Draw", "id": "d", "amount": 1 }, { "type": "Heal", "amount": 10, "target": { "ref": "d", "of": "count" } }""", "`of` must be 'target'");
            Refuses("""{ "type": "Draw", "id": "d", "amount": 1 }, { "type": "Draw", "amount": { "ref": "d", "of": "target" } }""", "(Draw)");
            Refuses("""{ "type": "Draw", "id": "d", "amount": 1 }, { "type": "VariableDamage", "per": { "ref": "d", "of": "triggered" } }""", "(Draw)");
            Refuses("""{ "type": "Draw", "amount": { "ref": "nope", "of": "count" } }""", "'nope'", "not defined earlier");
            // a `pool` that is a reference used to be unchecked altogether
            Refuses("""{ "type": "AttachEnergy", "target": "benchSelf", "distribution": "playerChoice", "pool": { "ref": "nope", "of": "count" }, "energyType": "fire" }""", "'nope'");
        });

        Test("composable D: what loads - every valid way of reading a result", () =>
        {
            Loads("""{ "type": "FlipCoins", "id": "f", "coins": 2 }, { "type": "Draw", "amount": { "ref": "f", "of": "count" } }, { "type": "Draw", "amount": { "ref": "f", "of": "triggered" } }""");
            Loads($$"""{{Pick("p")}}, { "type": "Draw", "amount": { "ref": "p", "of": "target" } }, { "type": "Heal", "amount": 10, "target": { "ref": "p", "of": "target" } }""");
            Loads("""{ "type": "Draw", "id": "d", "amount": 1 }, { "type": "Draw", "amount": { "ref": "d", "of": "count" } }""");
            Loads($$"""{{Pick("p")}}, { "type": "Damage", "amount": 10, "target": "activeOpponent", "condition": [ { "subject": { "ref": "p" }, "check": "damage", "operator": ">", "value": 0 } ] }""");
            Loads($$"""{{Pick("p")}}, { "type": "MoveEnergy", "source": { "ref": "p", "of": "target" }, "destination": "activeSelf", "energyType": "all", "amount": "all" }""");
            Loads("""{ "type": "FlipCoins", "id": "f", "coins": "untilTails" }, { "type": "Damage", "amount": 10, "target": "activeOpponent", "condition": [ { "check": "triggered", "ref": "f", "value": false } ] }""");
        });

        Test("composable D: a condition's references are checked at load", () =>
        {
            Refuses($$"""{{Pick("p")}}, { "type": "Damage", "amount": 1, "target": "activeOpponent", "condition": [ { "subject": { "ref": "q" }, "check": "damage", "value": 0 } ] }""", "condition[0].subject", "'q'", "not defined earlier");
            Refuses("""{ "type": "Draw", "id": "d", "amount": 1 }, { "type": "Damage", "amount": 1, "target": "activeOpponent", "condition": [ { "subject": { "ref": "d" }, "check": "damage", "value": 0 } ] }""", "condition[0].subject", "(Draw)");
            Refuses("""{ "type": "Damage", "amount": 1, "target": "activeOpponent", "condition": [ { "check": "triggered" } ] }""", "needs a `ref`");
            Refuses("""{ "type": "Heal", "id": "h", "amount": 0, "target": "self" }, { "type": "Damage", "amount": 1, "target": "activeOpponent", "condition": [ { "check": "triggered", "ref": "h" } ] }""", "(Heal)", "coin-flip verdict");
            Refuses("""{ "type": "FlipCoins", "id": "f", "coins": 1 }, { "type": "Damage", "amount": 1, "target": "activeOpponent", "condition": [ { "check": "triggered", "ref": "f", "subject": "self" } ] }""", "`ref`, not `subject`");
            Refuses("""{ "type": "FlipCoins", "id": "f", "coins": 1 }, { "type": "Damage", "amount": 1, "target": "activeOpponent", "condition": [ { "check": "triggered", "ref": "f", "value": "yes" } ] }""", "yes/no");
            Refuses("""{ "type": "FlipCoins", "id": "f", "coins": 1 }, { "type": "Damage", "amount": 1, "target": "activeOpponent", "condition": [ { "subject": "self", "check": "damage", "value": 0, "ref": "f" } ] }""", "`ref` only applies");
            Refuses("""{ "type": "RemoveStatus", "id": "h", "target": "self" }, { "type": "Damage", "amount": 1, "target": "activeOpponent", "condition": [ { "subject": "self", "check": "damage", "operator": ">", "value": { "ref": "h", "of": "count" } } ] }""", "condition[0].value", "(RemoveStatus)");
            // an effect cannot read its own result in its own condition (the condition is decided before it runs)
            Refuses("""{ "type": "FlipCoins", "id": "f", "coins": 1, "condition": [ { "check": "triggered", "ref": "f" } ] }""", "'f'", "not defined earlier");
            // a filter has no results to read
            Refuses("""{ "type": "Draw", "id": "d", "amount": 1 }, { "type": "Heal", "amount": 1, "target": { "query": { "entity": "pokemon", "zone": { "location": "bench" }, "owner": "self", "filters": [ { "check": "damage", "operator": ">", "value": { "ref": "d", "of": "count" } } ] }, "selection": { "cardinality": { "mode": "all" } } } }""", "filter cannot compare");
        });

        Test("composable D: a reference `source` is MoveEnergy's alone, and must be defined earlier and select Pokemon", () =>
        {
            Refuses("""{ "type": "MoveEnergy", "source": { "ref": "nope", "of": "target" }, "destination": "activeSelf", "energyType": "all", "amount": "all" }""", "source", "'nope'");
            Refuses("""{ "type": "Draw", "id": "d", "amount": 1 }, { "type": "MoveEnergy", "source": { "ref": "d", "of": "target" }, "destination": "activeSelf", "energyType": "all", "amount": "all" }""", "source", "(Draw)");
            Refuses($$"""{{Pick("p")}}, { "type": "AttachEnergy", "source": { "ref": "p", "of": "target" }, "target": "self", "energyType": "fire" }""", "only MoveEnergy");
            Refuses($$"""{{Pick("p")}}, { "type": "MoveEnergy", "source": { "ref": "p", "of": "count" }, "destination": "activeSelf", "energyType": "all", "amount": "all" }""", "Only \"of\": \"target\"");
            // a string that merely looks like a reference is not one
            Refuses($$"""{{Pick("p")}}, { "type": "MoveEnergy", "source": "ref:p", "destination": "activeSelf", "energyType": "all", "amount": "all" }""", "write a reference");
            Refuses($$"""{{Pick("p")}}, { "type": "Damage", "amount": 1, "target": "activeOpponent", "condition": [ { "subject": "ref:p", "check": "damage", "value": 0 } ] }""", "write a reference");
        });

        Test("composable D: a reference cannot be used where its results no longer exist (a Reaction's own condition, a passive ability, `appliesWhen`)", () =>
        {
            Refuses("""{ "type": "FlipCoins", "id": "f", "coins": 1 }, { "type": "Reaction", "on": "damaged", "duration": "permanent", "condition": [ { "check": "triggered", "ref": "f" } ], "then": [ { "type": "Damage", "amount": 10, "target": "activeOpponent" } ] }""", "cannot be used here");
        });

        Test("composable D: required fields - Heal needs an amount, AttachEnergy an energyType, FlipCoins its coins", () =>
        {
            Refuses("""{ "type": "Heal", "target": "self" }""", "Heal needs an `amount`");
            Refuses("""{ "type": "Heal", "target": "self", "amount": "all" }""", "Heal needs an `amount`");
            Refuses("""{ "type": "AttachEnergy", "target": "self", "amount": 1 }""", "AttachEnergy needs an `energyType`");
            Refuses("""{ "type": "FlipCoins", "onHeads": [ { "type": "Damage", "amount": 10, "target": "activeOpponent" } ] }""", "FlipCoins needs `coins`");
            Refuses("""{ "type": "FlipCoins", "coins": "twice" }""", "unknown keyword 'twice'");
            Loads("""{ "type": "Heal", "target": "self", "amount": 0 }, { "type": "Heal", "target": "self", "amount": 30 }""");
            Loads("""{ "type": "Draw", "id": "d", "amount": 1 }, { "type": "Heal", "target": "self", "amount": { "ref": "d", "of": "count" } }""");
            Loads("""{ "type": "AttachEnergy", "target": "self", "energyType": "any" }, { "type": "AttachEnergy", "target": "self", "energyType": "fire" }""");
            Loads("""{ "type": "FlipCoins", "coins": 1 }, { "type": "FlipCoins", "coins": "untilTails" }""");
        });

        Test("composable A: an attack's damage bonus whose CONDITION reads a coin flip pulls that flip in front of the damage", () =>
        {
            var reg = new Registries();
            var flip = new EffectData { Type = "FlipCoins", Id = "f", Coins = NumberOrKeyword.OfNumber(1) };
            var bonus = new EffectData
            {
                Type = "VariableDamage", Per = new EffectPer { Subject = "activeSelf", Count = "energyAttached" },
                Condition = new() { new EffectCondition { Check = "triggered", Ref = "f" } },
            };
            var plan = AttackPlan.Build(reg, new[] { flip, bonus });
            Assert.True(plan.BeforeDamage.Contains(flip), "the flip must have happened by the time the bonus is computed");
            Assert.True(plan.DamageBonuses.Contains(bonus));
        });

        // ======================================================================== A+. "did it happen", "was anything chosen", and condition logic
        Test("composable A+: `ran` asks whether an earlier effect actually ran (it was not skipped by its own condition)", () =>
        {
            const string fx = """
                { "type": "FlipCoins", "id": "f", "coins": 1 },
                { "type": "Damage", "id": "hit", "amount": 20, "target": "activeOpponent", "condition": [ { "check": "triggered", "ref": "f" } ] },
                { "type": "Damage", "amount": 10, "target": "activeOpponent", "condition": [ { "check": "ran", "ref": "hit" } ] },
                { "type": "Damage", "amount": 5, "target": "activeOpponent", "condition": [ { "check": "ran", "ref": "hit", "value": false } ] }
                """;
            foreach (var (heads, expected) in new[] { (true, 30), (false, 5) })
            {
                var w = Table(fx); w.Put("p1", "Fire", "active"); var foe = w.Put("p2", "Big", "active");
                w.Rng.Coins.Enqueue(heads);
                w.Engine.Act(Play(Hand(w)));
                Assert.Equal(expected, foe.Damage, heads ? "heads: the hit ran" : "tails: the hit was skipped");
            }
        });

        Test("composable A+: `selected` asks whether an earlier selection has a member - none to choose from, or one that is gone now, is no", () =>
        {
            string fx = $$"""
                {{Pick("p")}},
                { "type": "Damage", "amount": 20, "target": "activeOpponent", "condition": [ { "check": "selected", "ref": "p" } ] },
                { "type": "Damage", "amount": 5, "target": "activeOpponent", "condition": [ { "check": "selected", "ref": "p", "value": false } ] }
                """;
            var noBench = Table(fx); noBench.Put("p1", "Fire", "active"); var foe0 = noBench.Put("p2", "Big", "active");
            noBench.Engine.Act(Play(Hand(noBench)));
            Assert.Equal(5, foe0.Damage, "nothing to choose from: not selected");

            var (w, _, water, _, foe) = Setup(fx);
            w.Engine.Act(Play(Hand(w))); w.Engine.Act(PickPokemon(w, water));
            Assert.Equal(20, foe.Damage, "a Pokemon was chosen");

            string gone = $$"""
                {{Pick("p")}},
                { "type": "Damage", "amount": 500, "target": { "ref": "p", "of": "target" } },
                { "type": "Damage", "amount": 20, "target": "activeOpponent", "condition": [ { "check": "selected", "ref": "p" } ] }
                """;
            var (w2, _, water2, _, foe2) = Setup(gone);
            w2.Engine.Act(Play(Hand(w2))); w2.Engine.Act(PickPokemon(w2, water2));
            Assert.Equal(0, foe2.Damage, "it was chosen, but it was Knocked Out since");
        });

        Test("composable A+: `resultCount` compares what an earlier effect produced with a number", () =>
        {
            const string fx = """
                { "type": "EnergyDiscard", "id": "gone", "target": "activeSelf", "energyType": "fire", "amount": 2 },
                { "type": "Damage", "amount": 20, "target": "activeOpponent", "condition": [ { "check": "resultCount", "ref": "gone", "operator": ">=", "value": 1 } ] },
                { "type": "Damage", "amount": 40, "target": "activeOpponent", "condition": [ { "check": "resultCount", "ref": "gone", "operator": "==", "value": 2 } ] }
                """;
            foreach (var (energy, expected) in new[] { (2, 60), (1, 20), (0, 0) })
            {
                var w = Table(fx); w.Put("p1", "Fire", "active", Enumerable.Repeat("fire", energy).ToArray()); var foe = w.Put("p2", "Big", "active");
                w.Engine.Act(Play(Hand(w)));
                Assert.Equal(expected, foe.Damage, $"{energy} Fire Energy against an amount of 2");
            }
        });

        Test("composable A+: `negate`, `anyOf` and `allOf` make conditions about \"not\" and \"or\"", () =>
        {
            const string rich = """{ "subject": "activeSelf", "check": "energyAttached", "operator": ">=", "value": 3 }""";   // Active has 3+ Energy
            const string foeHurt = """{ "subject": "activeOpponent", "check": "damage", "operator": ">", "value": 0 }""";    // the foe is damaged
            const string benchHurt = """{ "subject": "benchSelf", "check": "damage", "operator": ">", "value": 0 }""";       // some Benched Pokemon is damaged
            // not
            Assert.True(Holds(benchHurt.Replace("}", ", \"negate\": true }")), "no damage on the Bench: the negation holds");
            Assert.False(Holds(benchHurt.Replace("}", ", \"negate\": true }"), benchDamage: 10));
            // or
            string either = $$"""{ "anyOf": [ {{rich}}, {{foeHurt}} ] }""";
            Assert.False(Holds(either), "neither");
            Assert.True(Holds(either, activeEnergy: 3), "the first");
            Assert.True(Holds(either, foeDamage: 10), "the second");
            Assert.True(Holds(either, activeEnergy: 3, foeDamage: 10), "both");
            // not (a or b) - and a group inside a group
            string neither = $$"""{ "anyOf": [ {{rich}}, {{foeHurt}} ], "negate": true }""";
            Assert.True(Holds(neither)); Assert.False(Holds(neither, foeDamage: 10));
            string nested = $$"""{ "anyOf": [ { "allOf": [ {{rich}}, {{foeHurt}} ] }, {{benchHurt}} ] }""";
            Assert.False(Holds(nested, activeEnergy: 3), "rich alone is not enough");
            Assert.True(Holds(nested, activeEnergy: 3, foeDamage: 10), "rich AND hurt");
            Assert.True(Holds(nested, benchDamage: 10), "or the bench");
            // the entries of a list are still ANDed with a group
            var (w, _, _, _, foe) = Setup($$"""{ "type": "Damage", "amount": 20, "target": "activeOpponent", "condition": [ {{either}}, {{benchHurt}} ] }""", activeEnergy: new[] { "fire", "fire", "fire" });
            w.Engine.Act(Play(Hand(w)));
            Assert.Equal(0, foe.Damage, "the group holds but the bench is not damaged");
        });

        Test("composable A+: a `negate` on a condition about a chosen Pokemon that is gone holds (the plain check was false); `selected` is how to say \"it is there and ...\"", () =>
        {
            string fx = $$"""
                {{Pick("p")}},
                { "type": "Damage", "amount": 500, "target": { "ref": "p", "of": "target" } },
                { "type": "Damage", "amount": 20, "target": "activeOpponent", "condition": [ { "subject": { "ref": "p" }, "check": "damage", "operator": ">", "value": 0, "negate": true } ] },
                { "type": "Damage", "amount": 40, "target": "activeOpponent", "condition": [ { "check": "selected", "ref": "p" }, { "subject": { "ref": "p" }, "check": "damage", "operator": ">", "value": 0, "negate": true } ] }
                """;
            var (w, _, water, _, foe) = Setup(fx);
            w.Engine.Act(Play(Hand(w))); w.Engine.Act(PickPokemon(w, water));
            Assert.Equal(20, foe.Damage, "only the bare negation held; the one that also asks `selected` did not");
        });

        Test("composable D+: conditions - groups, `ran`, `selected`, `resultCount` are checked at load", () =>
        {
            Refuses("""{ "type": "Damage", "amount": 1, "target": "activeOpponent", "condition": [ { "anyOf": [] } ] }""", "at least one condition");
            Refuses("""{ "type": "Damage", "amount": 1, "target": "activeOpponent", "condition": [ { "check": "damage", "subject": "self", "value": 0, "anyOf": [ { "check": "isEx", "subject": "self" } ] } ] }""", "not a mix");
            Refuses("""{ "type": "Damage", "amount": 1, "target": "activeOpponent", "condition": [ { "subject": "self", "anyOf": [ { "check": "isEx", "subject": "self" } ] } ] }""", "may carry `negate`, and nothing else");
            Refuses("""{ "type": "Damage", "amount": 1, "target": "activeOpponent", "condition": [ { "operator": ">" } ] }""", "needs a `check`");
            Refuses("""{ "type": "Damage", "amount": 1, "target": "activeOpponent", "condition": [ { "anyOf": [ { "check": "isEx", "subject": "nobody" } ] } ] }""", "anyOf[0]", "`subject`");
            Refuses("""{ "type": "Damage", "amount": 1, "target": "activeOpponent", "condition": [ { "allOf": [ { "check": "ran", "ref": "nope" } ] } ] }""", "allOf[0].ref", "'nope'");
            Refuses("""{ "type": "Damage", "amount": 1, "target": "activeOpponent", "condition": [ { "check": "ran" } ] }""", "needs a `ref`");
            Refuses("""{ "type": "Draw", "id": "d", "amount": 1 }, { "type": "Damage", "amount": 1, "target": "activeOpponent", "condition": [ { "check": "selected", "ref": "d" } ] }""", "(Draw)", "produces a number");
            Refuses("""{ "type": "RemoveStatus", "id": "h", "target": "self" }, { "type": "Damage", "amount": 1, "target": "activeOpponent", "condition": [ { "check": "resultCount", "ref": "h", "operator": ">", "value": 0 } ] }""", "(RemoveStatus)", "produces a selection");
            Refuses("""{ "type": "Draw", "id": "d", "amount": 1 }, { "type": "Damage", "amount": 1, "target": "activeOpponent", "condition": [ { "check": "resultCount", "ref": "d" } ] }""", "numeric `value`");
            Refuses("""{ "type": "Draw", "id": "d", "amount": 1 }, { "type": "Damage", "amount": 1, "target": "activeOpponent", "condition": [ { "check": "ran", "ref": "d", "operator": ">" } ] }""", "takes no `operator`");
            Loads("""{ "type": "Draw", "id": "d", "amount": 1 }, { "type": "Damage", "amount": 1, "target": "activeOpponent", "condition": [ { "anyOf": [ { "check": "ran", "ref": "d" }, { "allOf": [ { "check": "resultCount", "ref": "d", "operator": ">", "value": 0 }, { "check": "isEx", "subject": "self", "negate": true } ] } ], "negate": true } ] }""");
        });

        // ======================================================================== E. arithmetic: sums, products, min/max, differences, measures
        const string ActiveEnergy = """{ "subject": "activeSelf", "count": "energyAttached" }""";

        /// <summary>Heals the Active (damaged by `damage`) by the computed `amount` and says how much damage is left.</summary>
        int LeftAfterHeal(string amount, int damage = 90, int energy = 3, bool flipFirst = false, bool[]? coins = null)
        {
            var fx = (flipFirst ? """{ "type": "FlipCoins", "id": "f", "coins": 3 },""" : "") + $$"""{ "type": "Heal", "amount": {{amount}}, "target": "activeSelf" }""";
            var (w, active, _, _, _) = Setup(fx, activeEnergy: Enumerable.Repeat("fire", energy).ToArray());
            active.Damage = damage;
            foreach (var c in coins ?? Array.Empty<bool>()) w.Rng.Coins.Enqueue(c);
            w.Engine.Act(Play(Hand(w)));
            return active.Damage;
        }

        Test("composable E: N per X for a non-damage amount (heal 10 for each Energy on the Active)", () =>
        {
            Assert.Equal(60, LeftAfterHeal($$"""{ "op": "product", "args": [ 10, {{ActiveEnergy}} ] }"""), "3 Energy: 30 healed");
            Assert.Equal(90, LeftAfterHeal($$"""{ "op": "product", "args": [ 10, {{ActiveEnergy}} ] }""", energy: 0), "0 Energy: nothing healed");
        });

        Test("composable E: sum, min, max and difference", () =>
        {
            Assert.Equal(50, LeftAfterHeal("""{ "op": "sum", "args": [ 10, 20, 10 ] }"""), "sum 40");
            Assert.Equal(70, LeftAfterHeal("""{ "op": "min", "args": [ 20, 50 ] }"""), "min 20");
            Assert.Equal(40, LeftAfterHeal("""{ "op": "max", "args": [ 20, 50 ] }"""), "max 50");
            Assert.Equal(60, LeftAfterHeal("""{ "op": "difference", "args": [ 50, 20 ] }"""), "50 - 20");
            Assert.Equal(90, LeftAfterHeal("""{ "op": "difference", "args": [ 20, 50 ] }"""), "a negative amount heals nothing");
        });

        Test("composable E: expressions nest, and 'at most 40, 10 per Energy' is a min of a product", () =>
        {
            var capped = $$"""{ "op": "min", "args": [ 40, { "op": "product", "args": [ 10, {{ActiveEnergy}} ] } ] }""";
            Assert.Equal(60, LeftAfterHeal(capped, energy: 3), "30 < 40");
            Assert.Equal(50, LeftAfterHeal(capped, energy: 6), "60 capped at 40");
        });

        Test("composable E: an operand can be an earlier result (heal 10 per heads, plus 5)", () =>
        {
            var amount = """{ "op": "sum", "args": [ 5, { "op": "product", "args": [ 10, { "ref": "f", "of": "count" } ] } ] }""";
            Assert.Equal(65, LeftAfterHeal(amount, flipFirst: true, coins: new[] { true, true, false }), "two heads: 25 healed");
            Assert.Equal(85, LeftAfterHeal(amount, flipFirst: true, coins: new[] { false, false, false }), "no heads: 5 healed");
        });

        Test("composable E: a huge product is clamped, not wrapped around", () =>
        {
            Assert.Equal(0, LeftAfterHeal("""{ "op": "product", "args": [ 100000, 100000, 100000 ] }"""), "heals everything, never a negative number");
        });

        Test("composable E: a computed amount survives a pause and a save/load, and reads the board when it runs", () =>
        {
            string fx = $$"""
                {{Pick("p")}},
                { "type": "Heal", "amount": { "op": "product", "args": [ 10, {{ActiveEnergy}} ] }, "target": "activeSelf" }
                """;
            var (w, active, water, _, _) = Setup(fx, activeEnergy: new[] { "fire", "fire" });
            active.Damage = 50;
            w.Engine.Act(Play(Hand(w)));
            var loaded = Reload(w, fx);
            loaded.Engine.Act(PickPokemon(loaded, On(loaded, water)));
            Assert.Equal(30, On(loaded, active).Damage, "2 Energy x 10 healed from 50");
        });

        Test("composable E: a bad expression is refused when the card loads", () =>
        {
            string Amount(string a) => $$"""{ "type": "Heal", "amount": {{a}}, "target": "activeSelf" }""";
            Loads(Amount("""{ "op": "sum", "args": [ 10, 5 ] }"""));
            Refuses(Amount("""{ "op": "power", "args": [ 10, 5 ] }"""), "unknown operator", "power");
            Refuses(Amount("""{ "op": "sum", "args": [ ] }"""), "at least one");
            Refuses(Amount("""{ "op": "difference", "args": [ 10, 5, 1 ] }"""), "exactly 2");
            Refuses(Amount("""{ "op": "sum", "args": [ 10, "all" ] }"""), "not the word");
            Refuses(Amount("""{ "op": "sum", "args": [ 10, { "ref": "later", "of": "count" } ] }"""), "later");
            Refuses(Amount("""{ "op": "sum", "args": [ 10, { "subject": "activeSelf", "count": "luck" } ] }"""), "unknown count", "luck");
            Refuses($$"""{ "type": "RemoveStatus", "id": "h", "target": "activeSelf" }, { "type": "Heal", "amount": { "op": "sum", "args": [ 1, { "ref": "h", "of": "count" } ] }, "target": "activeSelf" }""", "h");
        });

        Test("composable E: `per` beside a computed amount is refused (use a product), and a computed amount where only a literal makes sense is refused", () =>
        {
            Refuses($$"""{ "type": "Draw", "amount": { "op": "sum", "args": [ 1, 1 ] }, "per": {{ActiveEnergy}} }""", "per");
            Refuses($$"""{ "type": "Damage", "amount": { "op": "sum", "args": [ 10, 10 ] }, "target": "activeOpponent" }""", "numeric");
            Refuses("""{ "type": "Damage", "amount": 10, "target": "activeOpponent", "per": { "subject": "activeOpponent", "count": "energyAttached" } }""", "counts something on the Pokemon it hits");
            Refuses("""{ "type": "Draw", "amount": 1, "target": "self", "per": { "subject": "target", "count": "energyAttached" } }""", "only a Damage can count on it");
        });

        Test("composable E: an expression is written back out as the same JSON", () =>
        {
            var json = WithTempFile(CardJson($$"""{ "type": "Heal", "amount": { "op": "min", "args": [ 40, {{ActiveEnergy}} ] }, "target": "activeSelf" }"""),
                path => { var d = new CardDatabase(); d.LoadSetFile(path); return JsonSerializer.Serialize(d.All().First(c => c.Name == "Probe")); });
            Assert.True(json.Contains("\"op\":\"min\"") && json.Contains("\"args\":[40,"), json);
            Assert.True(json.Contains("\"subject\":\"activeSelf\""), json);
        });

        Test("composable: Heal reports the damage it actually healed, so \"if you healed any damage in this way\" can be written (Diantha, Lucky Ice Pop)", () =>
        {
            string fx = $$"""
                { "type": "Heal", "id": "h", "amount": 90, "target": "activeSelf" },
                { "type": "Draw", "amount": 1, "condition": [ { "check": "resultCount", "ref": "h", "operator": ">=", "value": 1 } ] }
                """;
            foreach (var (damage, drawn) in new[] { (30, 1), (0, 0) })
            {
                var (w, active, _, _, _) = Setup(fx);
                active.Damage = damage;
                for (var i = 0; i < 2; i++) w.P1.Deck.Add(new CardInstance(w.Db.All().First(d => d.Name == "Fire").Key, "p1"));
                w.Engine.RebaselineInvariants();
                var card = Hand(w);
                var before = w.P1.Hand.Count;
                w.Engine.Act(Play(card));
                Assert.Equal(before - 1 + drawn, w.P1.Hand.Count, $"damage {damage}: a Heal that healed nothing does not count as 'healed'");
            }
        });

        // ======================================================================== the worked examples in docs/examples
        string ExamplePath() => Path.Combine(World.RepoRoot(), "docs", "cards", "examples", "composed-effects.json");

        World ExampleTable() => new(db => db.LoadSetFile(ExamplePath()));

        CardInstance ExampleHand(World w, string name)
        {
            var c = new CardInstance(w.Db.All().First(d => d.Name == name).Key, "p1");
            w.P1.Hand.Add(c); w.Engine.RebaselineInvariants();
            return c;
        }

        void Stock(World w, int cards) { for (var i = 0; i < cards; i++) w.P1.Deck.Add(new CardInstance(w.Db.All().First(d => d.Name == "Fire").Key, "p1")); w.Engine.RebaselineInvariants(); }

        Test("composable examples: the example file loads", () =>
        {
            var db = new CardDatabase().LoadSetFile(ExamplePath());
            foreach (var name in new[] { "Field Medic", "Energy Courier", "Lucky Charm" })
                Assert.True(db.All().Any(c => c.Name == name), name + " is in the file");
        });

        Test("composable examples: Field Medic draws only when the healed Pokemon ends with no damage", () =>
        {
            foreach (var (damage, drawn) in new[] { (30, 1), (50, 0) })
            {
                var w = ExampleTable();
                w.Put("p1", "Fire", "active"); var water = w.Put("p1", "Water", "bench"); water.Damage = damage; w.Put("p1", "Grass", "bench"); w.Put("p2", "Big", "active");
                Stock(w, 3);
                var card = ExampleHand(w, "Field Medic");
                var before = w.P1.Hand.Count;
                w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
                w.Engine.Act(PickPokemon(w, water));
                Assert.Equal(damage - 30, water.Damage, "healed 30");
                Assert.Equal(before - 1 + drawn, w.P1.Hand.Count, $"damage {damage}: drew {drawn}");
            }
        });

        Test("composable examples: Field Medic with an empty Bench does nothing and draws nothing", () =>
        {
            var w = ExampleTable();
            w.Put("p1", "Fire", "active"); w.Put("p2", "Big", "active"); Stock(w, 3);
            var card = ExampleHand(w, "Field Medic");
            var before = w.P1.Hand.Count;
            w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
            Assert.Equal(before - 1, w.P1.Hand.Count, "nothing selected, so the draw is skipped");
        });

        Test("composable examples: Energy Courier moves the donor's Energy and heals only if some moved", () =>
        {
            foreach (var (energy, healed) in new[] { (new[] { "water", "water" }, 20), (Array.Empty<string>(), 0) })
            {
                var w = ExampleTable();
                var active = w.Put("p1", "Fire", "active"); active.Damage = 40;
                var water = w.Put("p1", "Water", "bench", energy); w.Put("p1", "Grass", "bench"); w.Put("p2", "Big", "active");
                var card = ExampleHand(w, "Energy Courier");
                w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
                w.Engine.Act(PickPokemon(w, water));
                Assert.Equal(energy.Length, active.AttachedEnergy.Count, "all the donor's Energy moved");
                Assert.Equal(40 - healed, active.Damage, $"{energy.Length} Energy moved");
            }
        });

        Test("composable examples: Lucky Charm heals on any heads and draws on double tails or an undamaged Active", () =>
        {
            foreach (var (coins, activeDamage, expectedDamage, drawn) in new[]
            {
                (new[] { true, false }, 50, 20, 0),   // healed, still damaged: no draw
                (new[] { true, false }, 30, 0, 1),    // healed to zero: draw
                (new[] { false, false }, 50, 50, 1),  // both tails: no heal, draw
            })
            {
                var w = ExampleTable();
                var active = w.Put("p1", "Fire", "active"); active.Damage = activeDamage; w.Put("p2", "Big", "active");
                Stock(w, 3);
                foreach (var c in coins) w.Rng.Coins.Enqueue(c);
                var card = ExampleHand(w, "Lucky Charm");
                var before = w.P1.Hand.Count;
                w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
                Assert.Equal(expectedDamage, active.Damage, string.Join(",", coins) + $" on {activeDamage}");
                Assert.Equal(before - 1 + drawn, w.P1.Hand.Count, string.Join(",", coins) + $" on {activeDamage}: cards drawn");
            }
        });

        // ======================================================================== the declarations the loader relies on
        Test("composable: every built-in primitive declares what it produces, and Search-like and standing primitives are not claimed to produce selections", () =>
        {
            var registry = new Registries().Effects;
            foreach (var type in registry.Types)
                Assert.True(registry.Get(type).Produces != null, $"'{type}' must declare Produces (BuiltInPrimitives)");
            Assert.True(registry.Get("Draw").Produces == ResultKinds.Count);
            Assert.True(registry.Get("Heal").Produces == (ResultKinds.Targets | ResultKinds.Count));
            Assert.True(registry.Get("FlipCoins").Produces!.Value.HasFlag(ResultKinds.Verdict));
            Assert.True(registry.Get("MoveEnergy").SourceMayBeReference);
            Assert.False(registry.Get("AttachEnergy").SourceMayBeReference);
        });

        Test("composable: a reference `subject` and `source` survive being written back out as JSON (card identity hashes the written form)", () =>
        {
            string fx = $$"""
                {{Pick("p")}},
                { "type": "MoveEnergy", "source": { "ref": "p", "of": "target" }, "destination": "activeSelf", "energyType": "all", "amount": "all" },
                { "type": "FlipCoins", "id": "f", "coins": 1 },
                { "type": "Damage", "amount": 10, "target": "activeOpponent", "condition": [ { "subject": { "ref": "p" }, "check": "damage", "value": 0 }, { "check": "triggered", "ref": "f", "value": false } ] }
                """;
            var db = WithTempFile(CardJson(fx), path => { var d = new CardDatabase(); d.LoadSetFile(path); return JsonSerializer.Serialize(d.All().First(c => c.Name == "Probe")); });
            Assert.True(db.Contains("\"Source\":{\"ref\":\"p\",\"of\":\"target\"}"), db);
            Assert.True(db.Contains("\"Subject\":{\"ref\":\"p\"}"), db);
            Assert.True(db.Contains("\"Ref\":\"f\""), db);
            Assert.False(db.Contains("ref:p"), "the in-memory encoding never leaks into the written form");
        });
    }
}
