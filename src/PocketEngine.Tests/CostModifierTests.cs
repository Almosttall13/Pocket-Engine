using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Attack and retreat costs that change (docs/examples/cost-modifiers.json): passive ("1 less [G] with a Tool", Iron Valiant, Goomy), timed (Barry, Oranguru, Leaf), alternative ("can be used
/// for 1 [L] if it has damage" - Boltund, Veluza) and subject-filtered passives (Shaymin, a Fighting boost). Every one is checked through the real attack and retreat admission.
/// </summary>
public static class CostModifierTests
{
    private static World Table() => new(db => db.LoadSetFile(Path.Combine(World.RepoRoot(), "docs", "cards", "examples", "cost-modifiers.json")));
    private static CardInstance Make(World w, string owner, string name) => new(w.Db.All().First(d => d.Name == name).Key, owner);
    private static CardInstance Place(World w, string owner, string name, string zone, params string[] energy)
    {
        var c = Make(w, owner, name); c.AttachedEnergy.AddRange(energy);
        var p = w.S.Player(owner);
        switch (zone) { case "active": p.Active = c; break; case "bench": p.Bench.Add(c); break; case "hand": p.Hand.Add(c); break; default: p.Deck.Add(c); break; }
        w.Engine.RebaselineInvariants();
        return c;
    }
    private static bool CanAttack(World w, string attack, string player = "p1") => w.Engine.GenerateLegalActions(player).OfType<AttackAction>().Any(a => a.AttackId == attack);
    private static bool CanRetreat(World w, string player = "p1") => w.Engine.GenerateLegalActions(player).OfType<RetreatAction>().Any();
    private static void Attach(World w, CardInstance to, string tool) { var t = Make(w, to.OwnerId, tool); to.AttachTool(t.DefinitionKey, t.InstanceId); w.Engine.RebaselineInvariants(); }
    private static string TryLoad(string abilityOrAttack)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "q", "setVersion": 1, "cards": [ { "id": "Q", "name": "Q", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 60, "types": ["fire"], "weakness": "water", "retreatCost": 1, {{abilityOrAttack}} } } ] }""");
        try { new CardDatabase().LoadSetFile(path); return ""; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
    }
    private static string PassiveCard(string effect) => $$"""
        "attacks": [], "abilities": [ { "id": "go", "name": { "en": "Go" }, "usage": "passive", "effects": [ {{effect}} ], "text": { "en": "x" } } ]
        """;
    private static (World, CardInstance) Duel(string mine, params string[] energy)
    {
        var w = Table();
        var me = Place(w, "p1", mine, "active", energy);
        Place(w, "p2", "Water Pup", "active");
        return (w, me);
    }

    public static void RegisterAll()
    {
        Test("cost modifiers: the example file loads", () => { Table(); });

        Test("cost modifiers: with none in play an attack costs what is printed", () =>
        {
            var (w, _) = Duel("Heavy Hitter", "fire", "water");
            Assert.True(!CanAttack(w, "big"), "fire + water is one Energy short");
            var (w2, _) = Duel("Heavy Hitter", "fire", "water", "water");
            Assert.True(CanAttack(w2, "big"));
        });

        // ------------------------------------------------------------------ passive, on itself
        Test("passive attack cost (Cherubi): 1 less [G] while a Tool is attached, and not otherwise", () =>
        {
            var (w, me) = Duel("Cherubi Tool", "water");
            Assert.True(!CanAttack(w, "bite"), "grass + colorless: a lone Water Energy pays neither");
            Attach(w, me, "Light Cape");
            Assert.True(CanAttack(w, "bite"), "with a Tool the grass is not asked for: one Energy of any kind pays the rest");
            var (w2, _) = Duel("Cherubi Tool", "grass");
            Assert.True(!CanAttack(w2, "bite"), "no Tool: two Energy are needed");
        });

        // ------------------------------------------------------------------ passive that reaches the opponent
        Test("passive attack cost (Goomy): the opponent's Active attacks cost 1 [C] more, only while Goomy is in the Active Spot", () =>
        {
            var w = Table();
            Place(w, "p1", "Heavy Hitter", "active", "fire", "water", "water");
            var goomy = Place(w, "p2", "Goomy Gum", "active");
            Assert.True(!CanAttack(w, "big"), "now fire + 3 colorless: three Energy is one short");
            Assert.True(CanAttack(w, "small"), "[C] became [C][C]: three Energy pay it");
            w.P1.Active!.AttachedEnergy.RemoveAt(2);
            Assert.True(CanAttack(w, "small"), "two Energy pay [C][C]");
            w.P1.Active!.AttachedEnergy.RemoveAt(1);
            Assert.True(!CanAttack(w, "small"), "one Energy no longer pays the small attack");

            var w2 = Table();
            Place(w2, "p1", "Heavy Hitter", "active", "fire");
            Place(w2, "p2", "Water Pup", "active"); Place(w2, "p2", "Goomy Gum", "bench");
            Assert.True(CanAttack(w2, "small"), "Goomy on the Bench does nothing");
        });

        Test("passive attack cost (Goomy): it raises the opponent's cost only while Goomy is Active (checked from the other side)", () =>
        {
            var w = Table();
            Place(w, "p1", "Goomy Gum", "active"); Place(w, "p1", "Heavy Hitter", "bench");
            Place(w, "p2", "Heavy Hitter", "active", "fire", "water", "water");
            Assert.True(!CanAttack(w, "big", "p2"), "the opponent's attack costs one more");
            var base1 = Table();
            Place(base1, "p1", "Heavy Hitter", "active", "fire", "water", "water"); Place(base1, "p2", "Water Pup", "active");
            Assert.True(CanAttack(base1, "big"), "baseline: with no Goomy the same attack is payable with three Energy");
        });

        // ------------------------------------------------------------------ passive that reaches the team, filtered by what the Pokemon is
        Test("passive attack cost (Iron Valiant): only the owner's Future Pokemon, 1 less [C]", () =>
        {
            var w = Table();
            Place(w, "p1", "Future Runner", "active", "lightning"); Place(w, "p2", "Water Pup", "active");
            Assert.True(!CanAttack(w, "dash"), "lightning + colorless needs two Energy");
            Place(w, "p1", "Iron Valiant", "bench");
            Assert.True(CanAttack(w, "dash"), "with Iron Valiant in play: the colorless slot is gone");
            var w2 = Table();
            Place(w2, "p1", "Heavy Hitter", "active", "fire", "water"); Place(w2, "p2", "Water Pup", "active");
            Place(w2, "p1", "Iron Valiant", "bench");
            Assert.True(!CanAttack(w2, "big"), "a Pokemon that is not a Future Pokemon is not helped");
            var w3 = Table();
            Place(w3, "p1", "Future Runner", "active", "lightning");
            Place(w3, "p2", "Iron Valiant", "active");
            Assert.True(!CanAttack(w3, "dash"), "the opponent's Iron Valiant helps the opponent's Pokemon, not mine");
        });

        // ------------------------------------------------------------------ alternative costs
        Test("alternative cost (Boltund): 1 [L] suffices while it has damage on it", () =>
        {
            var (w, me) = Duel("Boltund Spark", "lightning");
            Assert.True(!CanAttack(w, "charge"), "undamaged: the printed cost");
            me.Damage = 10;
            Assert.True(CanAttack(w, "charge"), "damaged: one Lightning Energy");
            var (w2, me2) = Duel("Boltund Spark", "water"); me2.Damage = 10;
            Assert.True(!CanAttack(w2, "charge"), "the alternative still wants Lightning");
        });

        Test("alternative cost (Veluza): 1 [W] suffices when the deck is empty", () =>
        {
            var (w, _) = Duel("Veluza Slice", "water");
            Assert.True(!CanAttack(w, "slice"));
            w.P1.Deck.Clear(); w.Engine.RebaselineInvariants();
            Assert.True(CanAttack(w, "slice"), "no cards in the deck");
        });

        // ------------------------------------------------------------------ timed: on the defender, on the team
        Test("timed attack cost (Oranguru): the Defending Pokemon's attacks cost 1 more during the opponent's next turn", () =>
        {
            var w = Table();
            Place(w, "p1", "Oranguru Slow", "active", "colorless");
            Place(w, "p2", "Heavy Hitter", "active", "fire", "water", "water");
            w.Engine.Act(new AttackAction("p1", "slow"));
            Assert.True(!CanAttack(w, "big", "p2"), "after: fire + 3 colorless");
            Assert.True(CanAttack(w, "small", "p2"), "[C][C] with three Energy");
        });

        Test("timed retreat cost (Oranguru): the Defending Pokemon's retreat cost is 1 more", () =>
        {
            var w = Table();
            Place(w, "p1", "Oranguru Slow", "active", "colorless");
            Place(w, "p2", "Heavy Hitter", "active", "water"); Place(w, "p2", "Water Pup", "bench");
            w.Engine.Act(new AttackAction("p1", "slow"));
            Assert.True(!CanRetreat(w, "p2"), "cost 2 with one Energy");
        });

        Test("timed attack cost (Oranguru): a game saved while it is in force keeps it, and it is over on the following turn", () =>
        {
            var w = Table();
            Place(w, "p1", "Oranguru Slow", "active", "colorless");
            Place(w, "p2", "Heavy Hitter", "active", "fire", "water", "water");
            w.Engine.Act(new AttackAction("p1", "slow"));
            var w2 = Table(); w2.Engine.Load(w.Engine.Save());
            Assert.True(!CanAttack(w2, "big", "p2"), "still one more after Load");
            Assert.Equal(1, w2.P2.Active!.AttackCostModifiers.Count, "the tag is on the Defending Pokemon");
            w2.S.TurnNumber += 2;
            Assert.True(!w2.P2.Active!.AttackCostModifiers[0].IsValidNow(w2.S.TurnNumber), "expired");
        });

        Test("timed attack cost (Barry): the named Pokemon's attacks cost 2 less [C] this turn; others are not helped", () =>
        {
            var w = Table();
            Place(w, "p2", "Water Pup", "active");
            var me = Place(w, "p1", "Heavy Hitter", "active", "fire");
            var barry = Place(w, "p1", "Barry Rush", "hand");
            Assert.True(!CanAttack(w, "big"), "fire alone does not pay fire + 2 colorless");
            w.Engine.Act(new PlayTrainerAction("p1", barry.InstanceId));
            Assert.True(CanAttack(w, "big"), "fire + 2 colorless - 2 colorless = fire");
            Assert.True(w.P1.TeamAttackCostModifiers.Count == 1, "left on the team");
            var w2 = Table();
            Place(w2, "p2", "Water Pup", "active");
            Place(w2, "p1", "Cherubi Tool", "active", "grass");
            var b2 = Place(w2, "p1", "Barry Rush", "hand");
            w2.Engine.Act(new PlayTrainerAction("p1", b2.InstanceId));
            Assert.True(!CanAttack(w2, "bite"), "Cherubi is not on Barry's list");
        });

        // ------------------------------------------------------------------ retreat cost
        Test("retreat cost (Beldum): 2 less while another Beldum is in play", () =>
        {
            var w = Table();
            Place(w, "p1", "Beldum Pair", "active", "metal"); Place(w, "p1", "Water Pup", "bench"); Place(w, "p2", "Water Pup", "active");
            Assert.True(!CanRetreat(w), "cost 3 with one Energy");
            var w2 = Table();
            Place(w2, "p1", "Beldum Pair", "active", "metal"); Place(w2, "p1", "Beldum Pair", "bench"); Place(w2, "p2", "Water Pup", "active");
            Assert.True(CanRetreat(w2), "cost 1 with one Energy");
        });

        Test("retreat cost (Shaymin): the Active Basic Pokemon's retreat cost is 1 less while Shaymin is on the Bench", () =>
        {
            var w = Table();
            Place(w, "p1", "Heavy Hitter", "active"); Place(w, "p1", "Water Pup", "bench"); Place(w, "p2", "Water Pup", "active");
            Assert.True(!CanRetreat(w), "cost 1, no Energy");
            var w2 = Table();
            Place(w2, "p1", "Heavy Hitter", "active"); Place(w2, "p1", "Shaymin Breeze", "bench"); Place(w2, "p2", "Water Pup", "active");
            Assert.True(CanRetreat(w2), "cost 0");
            var w3 = Table();
            Place(w3, "p1", "Shaymin Breeze", "active"); Place(w3, "p1", "Water Pup", "bench"); Place(w3, "p2", "Water Pup", "active");
            Assert.True(!CanRetreat(w3), "on the Active Spot it does not help (Shaymin itself costs 1)");
        });

        Test("retreat cost (Leaf Run): 2 less this turn", () =>
        {
            var w = Table();
            Place(w, "p1", "Beldum Pair", "active", "metal"); Place(w, "p1", "Water Pup", "bench"); Place(w, "p2", "Water Pup", "active");
            var leaf = Place(w, "p1", "Leaf Run", "hand");
            Assert.True(!CanRetreat(w));
            w.Engine.Act(new PlayTrainerAction("p1", leaf.InstanceId));
            Assert.True(CanRetreat(w), "3 - 2 = 1, and one Energy is attached");
        });

        // ------------------------------------------------------------------ a subject-filtered passive on another channel
        Test("passive damage (Lucario): +20 for the owner's Fighting Pokemon only", () =>
        {
            var w = Table();
            var pup = Place(w, "p1", "Fighter Pup", "active"); Place(w, "p1", "Lucario Boost", "bench");
            var foe = Place(w, "p2", "Heavy Hitter", "active");
            w.Engine.Act(new AttackAction("p1", "hit"));
            Assert.Equal(30, foe.Damage, "10 + 20");
            var w2 = Table();
            Place(w2, "p1", "Water Pup", "active"); Place(w2, "p1", "Lucario Boost", "bench");
            var foe2 = Place(w2, "p2", "Heavy Hitter", "active");
            w2.Engine.Act(new AttackAction("p1", "hit"));
            Assert.Equal(30, foe2.Damage, "a Water Pokemon is not helped: 10, doubled-up by the defender's Water weakness (+20), without the +20 boost");
        });

        // ------------------------------------------------------------------ loader
        Test("loader: cost forms that would silently do nothing are refused", () =>
        {
            Assert.Equal("", TryLoad(PassiveCard("""{ "type": "CostModifier", "costType": "attack", "amount": -1, "energyType": "grass" }""")));
            Assert.True(TryLoad(PassiveCard("""{ "type": "CostModifier", "costType": "attack", "amount": -1, "energyType": "any" }""")).Contains("one Energy type"), "a keyword names no type");
            Assert.True(TryLoad(PassiveCard("""{ "type": "CostModifier", "costType": "retreat", "amount": -1, "energyType": "grass" }""")).Contains("only goes with"), "energyType on a retreat cost");
            Assert.True(TryLoad(PassiveCard("""{ "type": "CostModifier", "costType": "retreat", "amount": -1, "attackId": "a" }""")).Contains("attackId"), "attackId on a retreat cost");
            Assert.True(TryLoad(PassiveCard("""{ "type": "Heal", "amount": 10, "target": "self", "appliesWhen": [ { "subject": "self", "check": "zone", "value": "active" } ] }""")) != "", "a passive Heal is not a channel");
            Assert.True(TryLoad("""
                "attacks": [ { "id": "a", "name": { "en": "A" }, "cost": ["fire"], "effects": [ { "type": "Heal", "amount": 10, "target": "self", "appliesWhen": [ { "subject": "self", "check": "zone", "value": "active" } ] } ], "text": { "en": "x" } } ], "abilities": []
                """).Contains("appliesWhen"), "appliesWhen outside a passive or a timed tag");
            Assert.True(TryLoad("""
                "attacks": [ { "id": "a", "name": { "en": "A" }, "cost": ["fire", "fire"], "alternateCosts": [ { "cost": ["fire"] } ], "effects": [], "text": { "en": "x" } } ], "abilities": []
                """).Contains("needs a `condition`"), "an alternative with no condition");
            Assert.True(TryLoad("""
                "attacks": [ { "id": "a", "name": { "en": "A" }, "cost": ["fire", "fire"], "alternateCosts": [ { "cost": ["flame"], "condition": [ { "subject": "self", "check": "damage", "operator": ">", "value": 0 } ] } ], "effects": [], "text": { "en": "x" } } ], "abilities": []
                """).Contains("unknown Energy type"), "an alternative of a type that does not exist");
        });
    }
}
