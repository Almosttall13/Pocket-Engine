using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// How effect lists behave when results, pauses and Knockouts meet (Milestone 3, plan step 2.2). Every scenario here was probed first (plan section 7) and found to be correct; these tests pin the
/// behaviour so it cannot change unnoticed, and docs/authoring-cards-and-effects.md ("Reading a stale or skipped result") states it in words.
/// </summary>
public static class CompositionInteractionTests
{
    private const string BenchChoose1 = """{ "query": { "entity": "pokemon", "zone": { "location": "bench" }, "owner": "self" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller" } }""";

    private static string CardJson(string effects) => $$"""
        { "setId": "q", "setVersion": 1, "cards": [ { "id": "PROBE", "name": "Probe", "cardType": "trainer", "trainer": { "kind": "item", "effects": [ {{effects}} ], "text": {} } } ] }
        """;

    private static World Table(string effects)
    {
        var path = Path.GetTempFileName(); File.WriteAllText(path, CardJson(effects));
        try { return new World(db => db.LoadSetFile(path)); } finally { File.Delete(path); }
    }

    private static string? Rejection(string effects)
    {
        var path = Path.GetTempFileName(); File.WriteAllText(path, CardJson(effects));
        try { new CardDatabase().LoadSetFile(path); return null; } catch (Exception ex) { return ex.Message.Replace("\n", " | "); } finally { File.Delete(path); }
    }

    private static PlayerAction Play(World w)
    {
        var c = new CardInstance(w.Db.All().First(d => d.Name == "Probe").Key, "p1");
        w.P1.Hand.Add(c); w.Engine.RebaselineInvariants();
        return new PlayTrainerAction("p1", c.InstanceId);
    }

    private static PlayerAction Pick(World w, CardInstance pick) => new SubmitChoiceAction(w.S.PendingChoice!.PlayerId, new ChoiceResponse
    { ContextId = w.S.PendingChoice.ContextId, Selected = new List<Candidate> { new(CandidateIds.Pokemon(pick.InstanceId)) } });

    // ---- (a) a list that Knocks Out the opponent's Active, pauses for the promotion, and then reads the id ----
    private const string KnockOutThenRead = """
        { "type": "Damage", "id": "d", "amount": 500, "target": "activeOpponent" },
        { "type": "Damage", "amount": 10, "target": "activeSelf", "condition": [ { "check": "ran", "ref": "d" } ] },
        { "type": "Damage", "amount": 20, "target": "activeSelf", "condition": [ { "check": "selected", "ref": "d" } ] },
        { "type": "Damage", "amount": 30, "target": { "ref": "d", "of": "target" } }
        """;

    private static (World W, CardInstance Me) KnockOutBoard(string effects)
    {
        var w = Table(effects);
        var me = w.Put("p1", "Big", "active"); w.Put("p2", "Fire", "active"); w.Put("p2", "Water", "bench"); w.Put("p2", "Grass", "bench");
        return (w, me);
    }

    // ---- (b) a producer that is skipped by its own condition, read by every kind of reader ----
    private sealed record Reader(string Name, string Effect, int ExpectedFoeDamage, int ExpectedBenchDamage = 0);

    private static readonly string Skipped = $$"""{ "type": "Heal", "id": "p", "amount": 0, "target": {{BenchChoose1}}, "condition": [ { "subject": "activeSelf", "check": "energyAttached", "operator": ">=", "value": 5 } ] }""";

    private static readonly Reader[] Readers =
    {
        new("`ran` is false", """{ "type": "Damage", "amount": 10, "target": "activeOpponent", "condition": [ { "check": "ran", "ref": "p" } ] }""", 0),
        new("`ran` with value false holds", """{ "type": "Damage", "amount": 10, "target": "activeOpponent", "condition": [ { "check": "ran", "ref": "p", "value": false } ] }""", 10),
        new("`selected` is false", """{ "type": "Damage", "amount": 10, "target": "activeOpponent", "condition": [ { "check": "selected", "ref": "p" } ] }""", 0),
        new("`selected` with value false holds", """{ "type": "Damage", "amount": 10, "target": "activeOpponent", "condition": [ { "check": "selected", "ref": "p", "value": false } ] }""", 10),
        new("a `subject` reference is empty, so even quantifier `none` is false", """{ "type": "Damage", "amount": 10, "target": "activeOpponent", "condition": [ { "subject": { "ref": "p" }, "check": "damage", "operator": ">=", "value": 0, "quantifier": "none" } ] }""", 0),
        new("`of: count` reads 0", """{ "type": "Damage", "amount": 10, "target": "activeOpponent", "condition": [ { "subject": "activeSelf", "check": "energyAttached", "operator": "==", "value": { "ref": "p", "of": "count" } } ] }""", 10),
        new("a `target` reference is an empty set: the effect does nothing", """{ "type": "Damage", "amount": 10, "target": { "ref": "p", "of": "target" } }""", 0),
    };

    public static void RegisterAll()
    {
        Test("composition: a Knockout that pauses for the promotion - later effects read the id: `ran` is true, `selected`, `target` and `subject` read the Knocked Out Pokemon as nothing, and no fault", () =>
        {
            var (w, me) = KnockOutBoard(KnockOutThenRead);
            w.Engine.Act(Play(w));
            Assert.Equal("p2", w.S.PendingChoice!.PlayerId, "the opponent chooses a new Active");
            Assert.Equal(0, me.Damage, "the list is paused: nothing after the Knockout has run yet");
            var promoted = w.P2.Bench.First();
            w.Engine.Act(Pick(w, promoted));
            Assert.Equal(10, me.Damage, "`ran` held (10); `selected` did not (the 20 is absent)");
            Assert.Equal(0, promoted.Damage, "a reference to the Knocked Out Pokemon does not fall through onto the Pokemon that replaced it");
            Assert.True(w.S.PendingChoice == null && w.S.Status == GameStatus.InProgress, "nothing left to ask, and the game goes on");
        });

        Test("composition: the same, saved and loaded while the promotion is pending", () =>
        {
            var (w, _) = KnockOutBoard(KnockOutThenRead);
            w.Engine.Act(Play(w));
            var (loaded, loadedMe) = KnockOutBoard(KnockOutThenRead);
            loaded.Engine.Load(w.Engine.Save());
            Assert.Equal("p2", loaded.S.PendingChoice!.PlayerId, "still asking the opponent");
            var promoted = loaded.P2.Bench.First();
            loaded.Engine.Act(Pick(loaded, promoted));
            var me = loaded.P1.Active!;
            Assert.Equal(10, me.Damage, "the same as in the game that was not saved");
            Assert.Equal(0, promoted.Damage, "and the same for the new Active");
        });

        foreach (var reader in Readers)
            Test($"composition: a producer skipped by its own condition - {reader.Name}", () =>
            {
                var fx = Skipped + ", " + reader.Effect;
                var w = Table(fx);
                w.Put("p1", "Fire", "active"); var bench = w.Put("p1", "Water", "bench"); w.Put("p2", "Big", "active");
                w.Engine.Act(Play(w));
                Assert.True(w.S.PendingChoice == null, "the skipped producer asks nothing (its choice was never reached)");
                Assert.Equal(reader.ExpectedFoeDamage, w.P2.Active!.Damage, "damage dealt to the opponent's Active");
                Assert.Equal(reader.ExpectedBenchDamage, bench.Damage, "damage dealt to the Benched Pokemon");
            });

        Test("composition: an id produced inside a branch is readable by later effects of the SAME branch (and, outside it, refused at load: unsupported-patterns U07)", () =>
        {
            const string inBranch = """{ "type": "FlipCoins", "coins": 1, "onHeads": [ { "type": "Damage", "id": "t", "amount": 10, "target": "activeOpponent" }, { "type": "Damage", "amount": 5, "target": { "ref": "t", "of": "target" } } ] }""";
            var w = Table(inBranch);
            w.Put("p1", "Fire", "active"); w.Put("p2", "Big", "active");
            w.Rng.Coins.Enqueue(true);
            w.Engine.Act(Play(w));
            Assert.Equal(15, w.P2.Active!.Damage, "the second Damage hit the Pokemon the first one did");
            var outside = Rejection(inBranch + """, { "type": "Damage", "amount": 5, "target": { "ref": "t", "of": "target" } }""");
            Assert.True(outside != null && outside.Contains("not defined earlier in scope"), "read after the branch: " + outside);
        });

        Test("composition: both Active Pokemon Knocked Out by one list, two Benched each - both players are asked (the active player first) and the effects after them run once both have promoted", () =>
        {
            const string fx = """
                { "type": "Damage", "amount": 500, "target": "activeSelf" },
                { "type": "Damage", "id": "d", "amount": 500, "target": "activeOpponent" },
                { "type": "Damage", "amount": 10, "target": "activeSelf", "condition": [ { "check": "ran", "ref": "d" } ] }
                """;
            var w = Table(fx);
            w.Put("p1", "Fire", "active"); w.Put("p1", "Water", "bench"); w.Put("p1", "Grass", "bench");
            w.Put("p2", "Fire", "active"); w.Put("p2", "Water", "bench"); w.Put("p2", "Grass", "bench");
            w.Engine.Act(Play(w));
            Assert.Equal("p1", w.S.PendingChoice!.PlayerId, "the player whose turn it is promotes first");
            w.Engine.Act(Pick(w, w.P1.Bench.First()));
            Assert.Equal("p2", w.S.PendingChoice!.PlayerId, "then the opponent");
            w.Engine.Act(Pick(w, w.P2.Bench.First()));
            Assert.True(w.S.PendingChoice == null && w.S.Status == GameStatus.InProgress, "no more questions");
            Assert.Equal(10, w.P1.Active!.Damage, "the effect after both promotions ran, on the new Active");
            Assert.Equal(0, w.P2.Active!.Damage, "and only there");
        });

        Test("composition: a Knockout with one Benched Pokemon promotes it without asking, and the list goes on", () =>
        {
            const string fx = """
                { "type": "Damage", "id": "d", "amount": 500, "target": "activeOpponent" },
                { "type": "Damage", "amount": 10, "target": "activeSelf", "condition": [ { "check": "ran", "ref": "d" } ] }
                """;
            var w = Table(fx);
            var me = w.Put("p1", "Big", "active"); w.Put("p2", "Fire", "active"); var only = w.Put("p2", "Water", "bench");
            w.Engine.Act(Play(w));
            Assert.True(w.S.PendingChoice == null, "nothing to decide");
            Assert.Equal(only.InstanceId, w.P2.Active!.InstanceId, "the only Benched Pokemon is the new Active");
            Assert.Equal(10, me.Damage, "the list finished");
        });

        Test("composition (rule, unsupported-patterns U20): the game does not end the moment the opponent's last Pokemon is Knocked Out - the rest of the list still runs, then the game ends", () =>
        {
            const string fx = """
                { "type": "Damage", "id": "d", "amount": 500, "target": "activeOpponent" },
                { "type": "Damage", "amount": 20, "target": "activeSelf" },
                { "type": "Damage", "amount": 5, "target": { "ref": "d", "of": "target" } }
                """;
            var w = Table(fx);
            var me = w.Put("p1", "Big", "active"); w.Put("p2", "Fire", "active");
            w.Engine.Act(Play(w));
            Assert.Equal(20, me.Damage, "an effect after the Knockout ran");
            Assert.True(w.S.Status == GameStatus.Finished && w.S.WinnerId == "p1", $"and then the game ended: {w.S.Status}, winner {w.S.WinnerId}");
        });

        Test("composition (rule, U20): a later effect that asks a question is still asked, the game is decided when the list is finished, and the result stands even if the same list Knocks Out the winner's own Active", () =>
        {
            var fx = $$"""
                { "type": "Damage", "amount": 500, "target": "activeOpponent" },
                { "type": "Heal", "id": "p", "amount": 0, "target": {{BenchChoose1}} },
                { "type": "Damage", "amount": 500, "target": "activeSelf" }
                """;
            var w = Table(fx);
            w.Put("p1", "Fire", "active"); var b1 = w.Put("p1", "Water", "bench"); w.Put("p1", "Grass", "bench"); w.Put("p2", "Fire", "active");
            w.Engine.Act(Play(w));
            Assert.True(w.S.Status == GameStatus.InProgress && w.S.PendingChoice?.PlayerId == "p1", "the question is asked while the game is not yet settled");
            w.Engine.Act(Pick(w, b1));
            Assert.True(w.S.Status == GameStatus.Finished && w.S.WinnerId == "p1", $"settled when the list finished: {w.S.Status}, winner {w.S.WinnerId}");
        });
    }
}
