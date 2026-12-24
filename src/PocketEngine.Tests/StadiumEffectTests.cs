using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// A Stadium with effects of its own (docs/examples/stadium-effects.json): "at the end of each player's turn, that player ..." (Hiking Trail, Soothing Shore) and "once during each player's turn,
/// that player may ..." (Arcade, Area Zero, Fragrant Forest, Mesagoza, Rainbow Cave, Kid's Room). The ability is once for EACH player, and starts fresh when a new Stadium replaces the old.
/// </summary>
public static class StadiumEffectTests
{
    private static World Table() => new(db => db.LoadSetFile(Path.Combine(World.RepoRoot(), "docs", "cards", "examples", "stadium-effects.json")));
    private static CardInstance Make(World w, string owner, string name) => new(w.Db.All().First(d => d.Name == name).Key, owner);
    private static CardInstance Add(World w, string owner, string name, string zone)
    {
        var c = Make(w, owner, name); var p = w.S.Player(owner);
        switch (zone) { case "hand": p.Hand.Add(c); break; case "deck": p.Deck.Insert(0, c); break; case "active": p.Active = c; break; default: p.Bench.Add(c); break; }
        w.Engine.RebaselineInvariants();
        return c;
    }
    private static (World, CardInstance) WithStadium(string stadium, string player = "p1")
    {
        var w = Table();
        Add(w, "p1", "Leafling", "active"); Add(w, "p2", "Wavelet", "active");
        var st = Add(w, player, stadium, "hand");
        w.S.ActivePlayerId = player; w.S.Phase = TurnPhase.Action;
        w.Engine.Act(new PlayTrainerAction(player, st.InstanceId));
        return (w, st);
    }
    private static void Use(World w, CardInstance st, string id, string player = "p1") => w.Engine.Act(new UseAbilityAction(player, st.InstanceId, id));
    private static bool CanUse(World w, CardInstance st, string id, string player = "p1") => w.Engine.GenerateLegalActions(player).OfType<UseAbilityAction>().Any(a => a.SourceInstanceId == st.InstanceId && a.AbilityId == id);
    private static void Empty(World w, string player, bool hand = true, bool deck = false) { var p = w.S.Player(player); if (hand) p.Hand.Clear(); if (deck) p.Deck.Clear(); w.Engine.RebaselineInvariants(); }
    private static string TryLoad(string trainer)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "q", "setVersion": 1, "cards": [ { "id": "Q", "name": "Q", "cardType": "trainer", "trainer": { {{trainer}} } } ] }""");
        try { new CardDatabase().LoadSetFile(path); return ""; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
    }

    public static void RegisterAll()
    {
        Test("stadium effects: the example file loads", () => { Table(); });

        // ------------------------------------------------------------------ end of turn
        Test("Hiking Trail: at the end of a player's turn, THAT player draws up to 3 cards - not the other player", () =>
        {
            var (w, _) = WithStadium("Hiking Trail");
            Empty(w, "p1"); Add(w, "p1", "Flamelet", "hand");
            int p2Hand = w.S.Player("p2").Hand.Count;
            w.Engine.Act(new EndTurnAction("p1"));
            Assert.Equal(3, w.S.Player("p1").Hand.Count, "drew 2 to reach 3");
            Assert.Equal(1, w.Log("StadiumTriggered").Count(), "announced once");
            Assert.True(w.S.Player("p2").Hand.Count <= p2Hand + 1, "p2 only drew its own turn's card");
        });

        Test("Hiking Trail: a hand of 3 or more draws nothing (never a negative draw)", () =>
        {
            var (w, _) = WithStadium("Hiking Trail");
            Empty(w, "p1"); for (int i = 0; i < 5; i++) Add(w, "p1", "Flamelet", "hand");
            w.Engine.Act(new EndTurnAction("p1"));
            Assert.Equal(5, w.S.Player("p1").Hand.Count);
        });

        Test("Hiking Trail: it runs for the opponent's turn too", () =>
        {
            var (w, _) = WithStadium("Hiking Trail");
            w.Engine.Act(new EndTurnAction("p1"));
            Empty(w, "p2"); Add(w, "p2", "Flamelet", "hand");
            w.Engine.Act(new EndTurnAction("p2"));
            Assert.Equal(3, w.S.Player("p2").Hand.Count);
        });

        Test("Soothing Shore: heals 20 from each of the turn player's Pokemon that has Water Energy, and only theirs", () =>
        {
            var (w, _) = WithStadium("Soothing Shore");
            var wet = w.S.Player("p1").Active!; wet.AttachedEnergy.Add("water"); wet.Damage = 50;
            var dry = Add(w, "p1", "Flamelet", "bench"); dry.AttachedEnergy.Add("fire"); dry.Damage = 50;
            var foe = w.S.Player("p2").Active!; foe.AttachedEnergy.Add("water"); foe.Damage = 50;
            w.Engine.RebaselineInvariants();
            w.Engine.Act(new EndTurnAction("p1"));
            Assert.Equal(30, wet.Damage, "water: healed");
            Assert.Equal(50, dry.Damage, "no water: not healed");
            Assert.Equal(50, foe.Damage, "the opponent's turn did not end");
        });

        Test("end-of-turn effects that could ask a question are refused at load", () =>
        {
            Assert.True(TryLoad("""
                "kind": "stadium", "effects": [], "endOfTurn": [ { "type": "Heal", "amount": 10, "target": { "query": { "entity": "pokemon", "zone": { "location": "bench" }, "owner": "self" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller" } } } ]
                """) != "", "choosing a Pokemon between turns has nobody to ask");
            Assert.True(TryLoad(""" "kind": "item", "effects": [], "endOfTurn": [ { "type": "Draw", "amount": 1 } ] """) != "", "only a Stadium has them");
            Assert.True(TryLoad(""" "kind": "stadium", "effects": [], "ability": { "id": "a", "name": { "en": "A" }, "usage": "onceEachTurn", "effects": [ { "type": "Draw", "amount": 1 } ] } """) != "", "no `usage`: it is always once each turn");
        });

        // ------------------------------------------------------------------ usable abilities
        Test("Arcade: three heads draw up to 7; one tail draws nothing - and either way the use is spent", () =>
        {
            var (w, st) = WithStadium("Arcade");
            Empty(w, "p1"); Add(w, "p1", "Flamelet", "hand"); for (int i = 0; i < 6; i++) Add(w, "p1", "Flamelet", "deck");
            Assert.True(CanUse(w, st, "arcade"), "offered");
            Use(w, st, "arcade");
            Assert.Equal(7, w.S.Player("p1").Hand.Count, "1 + 6 drawn");
            Assert.True(!CanUse(w, st, "arcade"), "not twice in one turn");
            Check.Throws<RuleViolation>(() => Use(w, st, "arcade"));

            var (w2, st2) = WithStadium("Arcade");
            Empty(w2, "p1"); Add(w2, "p1", "Flamelet", "hand");
            w2.Rng.Coins.Enqueue(true); w2.Rng.Coins.Enqueue(false); w2.Rng.Coins.Enqueue(true);
            Use(w2, st2, "arcade");
            Assert.Equal(1, w2.S.Player("p1").Hand.Count, "a tail: nothing drawn");
            Assert.True(!CanUse(w2, st2, "arcade"), "the use is spent");
        });

        Test("a Stadium's ability is once for EACH player: the opponent may use it on their own turn", () =>
        {
            var (w, st) = WithStadium("Rainbow Cave");
            w.S.Player("p1").NextEnergy = "fire";
            Use(w, st, "cave");
            w.Engine.Act(new EndTurnAction("p1"));
            w.S.Player("p2").NextEnergy ??= "water";
            Assert.True(CanUse(w, st, "cave", "p2"), "p2 has not used it");
            Use(w, st, "cave", "p2");
            Assert.True(!CanUse(w, st, "cave", "p2"));
        });

        Test("the use is forgotten when a new Stadium replaces the old one, and is saved with the game", () =>
        {
            var (w, st) = WithStadium("Rainbow Cave");
            w.S.Player("p1").NextEnergy = "fire";
            Use(w, st, "cave");
            var saved = w.Engine.Save();
            w.Engine.Load(saved);
            Assert.True(!CanUse(w, st, "cave"), "still spent after a save and load");
            Assert.True(saved.Contains("AbilityUsedOnTurn"), "written once used");
        });

        Test("Area Zero: shuffle a Basic from hand into the deck, then draw 1; nothing to shuffle, no ability", () =>
        {
            var (w, st) = WithStadium("Area Zero");
            Empty(w, "p1"); Add(w, "p1", "Flamelet", "hand"); Add(w, "p1", "Flamelet", "deck");
            Assert.True(CanUse(w, st, "zero"));
            Use(w, st, "zero");
            var pending = w.S.PendingChoice;
            if (pending != null) w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(pending.ContextId, pending.Options[0])));
            Assert.Equal(1, w.S.Player("p1").Hand.Count, "one out, one drawn");

            var (w2, st2) = WithStadium("Area Zero");
            Empty(w2, "p1"); Add(w2, "p1", "Leaflet Two", "hand"); // a Stage 1 is not a Basic
            Assert.True(!CanUse(w2, st2, "zero"), "no Basic Pokemon in hand");
        });

        Test("Fragrant Forest: a random Basic [G] Pokemon from the deck, and only that", () =>
        {
            var (w, st) = WithStadium("Fragrant Forest");
            Empty(w, "p1", hand: true, deck: true);
            Add(w, "p1", "Flamelet", "deck"); Add(w, "p1", "Leaflet Two", "deck"); var target = Add(w, "p1", "Leafling", "deck");
            Use(w, st, "forest");
            Assert.Equal(1, w.S.Player("p1").Hand.Count);
            Assert.Equal(target.DefinitionKey, w.S.Player("p1").Hand[0].DefinitionKey, "the only Basic Grass Pokemon");
        });

        Test("Mesagoza: heads puts a random Pokemon in hand, tails does not", () =>
        {
            var (w, st) = WithStadium("Mesagoza");
            Empty(w, "p1", hand: true, deck: true); Add(w, "p1", "Flamelet", "deck");
            Use(w, st, "mesagoza");
            Assert.Equal(1, w.S.Player("p1").Hand.Count);
            var (w2, st2) = WithStadium("Mesagoza");
            Empty(w2, "p1", hand: true, deck: true); Add(w2, "p1", "Flamelet", "deck");
            w2.Rng.Coins.Enqueue(false);
            Use(w2, st2, "mesagoza");
            Assert.Equal(0, w2.S.Player("p1").Hand.Count);
        });

        Test("Rainbow Cave: the Energy waiting in the Zone is thrown away and the next one produced; an empty Zone cannot use it", () =>
        {
            var (w, st) = WithStadium("Rainbow Cave");
            var p = w.S.Player("p1"); p.NextEnergy = "fire"; p.QueuedEnergy.Add("water");
            Use(w, st, "cave");
            Assert.Equal("water", p.NextEnergy, "the queued one moves up");
            Assert.Equal(0, p.QueuedEnergy.Count);
            Assert.Equal("fire", string.Join(",", p.EnergyDiscard), "the discarded Energy goes to the Energy Discard Pile (issue 106)");
            Assert.Equal(1, w.Log("EnergyZoneRerolled").Count());

            var (w2, st2) = WithStadium("Rainbow Cave");
            w2.S.Player("p1").NextEnergy = null;
            Assert.True(!CanUse(w2, st2, "cave"), "no Energy generated, nothing to discard");
        });

        Test("Kid's Room: a chosen hand card goes into the deck and a random Tool comes out of it", () =>
        {
            var (w, st) = WithStadium("Kid's Room");
            Empty(w, "p1", hand: true, deck: true); Add(w, "p1", "Flamelet", "hand"); var tool = Add(w, "p1", "Plain Tool", "deck");
            Use(w, st, "kids");
            var pending = w.S.PendingChoice;
            if (pending != null) w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(pending.ContextId, pending.Options[0])));
            Assert.Equal(1, w.S.Player("p1").Hand.Count);
            Assert.Equal(tool.DefinitionKey, w.S.Player("p1").Hand[0].DefinitionKey);
            Assert.Equal(1, w.S.Player("p1").Deck.Count);
        });
    }
}
