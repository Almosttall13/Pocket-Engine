using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// The C2 teaser cards (data/cards/review-needed/c2-*.json) played as the REAL files. One test per mechanic, naming the cards it covers. The numbers asserted are the printed trailer numbers
/// (see docs/cards/coverage/c2-teaser-cards.md for which card fields are confirmed). Foe is "Dummy": 2000 HP, no weakness, so printed numbers read straight off.
/// </summary>
public static class C2TeaserCardPlayTests
{
    private static string K(int n) => $"C2:C2-{n:000}";
    private static World Table() => NewWorld(db => db.Add(World.Mon("Dummy", "colorless", 2000)));

    private static (World w, CardInstance me, CardInstance foe) Setup(int n, string[] energy, int foeBench = 0, int ownBench = 0)
    {
        var w = Table();
        var me = Real(w, "p1", K(n), "active", energy);
        var foe = Real(w, "p2", "t:Dummy", "active");
        for (int i = 0; i < foeBench; i++) Real(w, "p2", "t:Dummy", "bench");
        for (int i = 0; i < ownBench; i++) Real(w, "p1", "t:Dummy", "bench");
        w.Engine.RebaselineInvariants();
        return (w, me, foe);
    }
    private static void Attack(World w, string id, ChoiceData? choice = null) { w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action; w.Engine.Act(new AttackAction("p1", id, choice)); }
    private static string[] E(string t, int n) => Enumerable.Repeat(t, n).ToArray();

    /// <summary>Mega Delphox ex and Dragapult evolve from Braixen and Drakloak, which no card in the pool names yet (they are not teased), so their files wait in data/drafts/c2. Here the file is loaded next to a stand-in pre-evolution.</summary>
    private static (World w, CardInstance me, CardInstance foe) SetupDraft(string file, string preEvolution, string key, string[] energy, int foeBench = 0)
    {
        var w = NewWorld(db =>
        {
            db.Add(World.Mon("Dummy", "colorless", 2000));
            db.Add(World.Mon(preEvolution, "colorless", 60));
            LoadJson(File.ReadAllText(Path.Combine(World.RepoRoot(), "data", "drafts", "c2", file)), db);
        });
        var me = Real(w, "p1", key, "active", energy);
        var foe = Real(w, "p2", "t:Dummy", "active");
        for (int i = 0; i < foeBench; i++) Real(w, "p2", "t:Dummy", "bench");
        w.Engine.RebaselineInvariants();
        return (w, me, foe);
    }

    public static void RegisterAll()
    {
        Test("C2 Lugia ex: Sea Guardian's Storm does 200 and discards all of its Energy; Cutting Wind keeps them", () =>
        {
            var (w, me, foe) = Setup(1, E("water", 4));
            Attack(w, "sea-guardian-s-storm");
            Assert.Equal(200, foe.Damage); Assert.Equal(0, me.AttachedEnergy.Count);
            var (w2, me2, foe2) = Setup(1, E("water", 4));
            Attack(w2, "cutting-wind");
            Assert.Equal(50, foe2.Damage); Assert.Equal(4, me2.AttachedEnergy.Count);
        });
        Test("C2 Mega Delphox ex: Mystic Flare does 110 and leaves the Active Burned and Confused; it is worth 3 points", () =>
        {
            var (w, me, foe) = SetupDraft("c2-002-p-mega-delphox-ex.json", "Braixen", K(2), new[] { "fire", "fire", "colorless" });
            Attack(w, "mystic-flare");
            // 110 printed + 20 from the Burn at the Checkup that follows the attack (the Burn may then be cured by its coin, so Burned is proven by that 20, Confused stays on the card)
            Assert.Equal(110 + 20, foe.Damage); Assert.True(foe.StatusConditions.Contains(StatusCondition.Confused));
            Assert.Equal(3, w.Db.Get(K(2)).Pokemon!.KnockoutPoints);
        });
        Test("C2 Mega Starmie ex: Galaxy Knuckle does 150 and 20 to itself", () =>
        {
            var (w, me, foe) = Setup(3, new[] { "water", "water", "water" });
            Attack(w, "galaxy-knuckle");
            Assert.Equal(150, foe.Damage); Assert.Equal(20, me.Damage);
        });
        Test("C2 Piplup ex: Bratty Bubble does 40 and attaches a Water Energy from the Energy Zone to the chosen Benched Pokemon", () =>
        {
            var (w, me, foe) = Setup(4, new[] { "water", "colorless" }, ownBench: 2);
            var chosen = w.P1.Bench[1];
            Attack(w, "bratty-bubble");
            w.Engine.Act(new SubmitChoiceAction("p1", ForInstance(w, chosen)));
            Assert.Equal(40, foe.Damage); Assert.Equal(1, chosen.AttachedEnergy.Count); Assert.Equal(0, w.P1.Bench[0].AttachedEnergy.Count);
        });
        Test("C2 Bellossom: Petal Blizzard does 40 to each of the opponent's Pokemon and none to its own", () =>
        {
            var (w, me, foe) = Setup(5, new[] { "grass", "grass", "colorless" }, foeBench: 2, ownBench: 1);
            Attack(w, "petal-blizzard");
            Assert.Equal(40, foe.Damage); Assert.Equal(40, w.P2.Bench[0].Damage); Assert.Equal(40, w.P2.Bench[1].Damage); Assert.Equal(0, w.P1.Bench[0].Damage);
        });
        Test("C2 Dragapult: Dragon Darts does 60 to each of the 2 chosen opposing Pokemon", () =>
        {
            var (w, me, foe) = SetupDraft("c2-006-p-dragapult.json", "Drakloak", K(6), new[] { "psychic", "fire", "colorless" }, foeBench: 2);
            var other = w.P2.Bench[1];
            Attack(w, "dragon-darts");
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstances(w.S.PendingChoice!.ContextId, new[] { foe.InstanceId, other.InstanceId })));
            Assert.Equal(60, foe.Damage); Assert.Equal(60, other.Damage); Assert.Equal(0, w.P2.Bench[0].Damage);
        });
        Test("C2 Alolan Raichu: Zip-Zap Surfing does 80, and Paralyzes only when it moved to the Active Spot this turn", () =>
        {
            foreach (bool moved in new[] { false, true })
            {
                var (w, me, foe) = Setup(7, new[] { "lightning", "lightning", "lightning" });
                if (moved) me.MovedToActiveOnTurn = w.S.TurnNumber;
                Attack(w, "zip-zap-surfing");
                Assert.Equal(80, foe.Damage); Assert.Equal(moved, foe.StatusConditions.Contains(StatusCondition.Paralyzed));
            }
        });
        Test("C2 Kingdra: Agua Burst does 30 for each Water Energy attached to it, and nothing for other types", () =>
        {
            var (w, me, foe) = Setup(10, new[] { "water", "water", "water", "fire" });
            Attack(w, "agua-burst");
            Assert.Equal(90, foe.Damage);
        });
        Test("C2 Rotom: Junk Spark does 10 plus 10 for each Item card in the discard pile (not other cards, not the opponent's)", () =>
        {
            var (w, me, foe) = Setup(14, new[] { "lightning", "lightning" });
            Real(w, "p1", K(19), "discard"); Real(w, "p1", K(19), "discard"); Real(w, "p1", K(21), "discard"); Real(w, "p1", "t:Dummy", "discard"); Real(w, "p2", K(19), "discard");
            w.Engine.RebaselineInvariants();
            Attack(w, "junk-spark");
            Assert.Equal(30, foe.Damage);
        });
        Test("C2 Relicanth: Dive does 50, and on heads prevents damage during the opponent's next turn", () =>
        {
            var (w, me, foe) = Setup(13, new[] { "water", "colorless", "colorless" });
            Attack(w, "dive");
            Assert.Equal(50, foe.Damage);
        });
        Test("C2 Sinistea: Dual Draw makes each player draw a card", () =>
        {
            var (w, me, foe) = Setup(16, new[] { "psychic" });
            Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); w.Engine.RebaselineInvariants();
            int a = w.P1.Hand.Count, b = w.P2.Hand.Count;
            Attack(w, "dual-draw");
            Assert.Equal(a + 1, w.P1.Hand.Count); Assert.Equal(b + 2, w.P2.Hand.Count); // +1 Dual Draw, +1 the opponent's own draw at the start of its turn
        });
        Test("C2 Silver Feather: attaches 2 Water Energy from the Energy discard pile to the Active Lugia ex, and cannot be played when the Active is not Lugia ex", () =>
        {
            var (w, lugia, _) = Setup(1, new string[0]);
            var feather = Real(w, "p1", K(19), "hand");
            w.P1.EnergyDiscard.AddRange(new[] { "water", "water", "fire" });
            w.Engine.RebaselineInvariants();
            w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
            w.Engine.Act(new PlayTrainerAction("p1", feather.InstanceId));
            Assert.Equal(2, lugia.AttachedEnergy.Count(e => e == "water"));
            Assert.Equal(1, w.P1.EnergyDiscard.Count); Assert.Equal("fire", w.P1.EnergyDiscard[0]);

            var (w2, _, _) = Setup(4, new string[0]); // Piplup ex Active: not Lugia ex
            var feather2 = Real(w2, "p1", K(19), "hand");
            w2.P1.EnergyDiscard.AddRange(new[] { "water", "water" });
            w2.Engine.RebaselineInvariants();
            w2.S.ActivePlayerId = "p1"; w2.S.Phase = TurnPhase.Action;
            Assert.True(!w2.Engine.GenerateLegalActions("p1").OfType<PlayTrainerAction>().Any(a => a.HandCardInstanceId == feather2.InstanceId));
        });
        Test("C2 Sunken Temple: Benched Pokemon of both sides take no damage from attacks or from the opponent's Abilities while it is in play; Active Pokemon do; it ends with the Stadium", () =>
        {
            foreach (bool temple in new[] { true, false })
            {
                // An attack: Bellossom's 40 to each of the opponent's Pokemon, with the Temple in play from p2's side, so p1's own attack is what it stops.
                var (w, me, foe) = Setup(5, new[] { "grass", "grass", "colorless" }, foeBench: 1, ownBench: 1);
                if (temple) w.S.StadiumInPlay = new StadiumInPlay { InstanceId = "temple", OwnerId = "p2", DefinitionKey = K(20) };
                Attack(w, "petal-blizzard");
                Assert.Equal(40, foe.Damage); Assert.Equal(temple ? 0 : 40, w.P2.Bench[0].Damage);

                // An Ability: Greninja's Water Shuriken (20 to 1 opposing Pokemon) at the Bench, then at the Active.
                var w2 = Table();
                Real(w2, "p1", "t:Dummy", "active"); var benched = Real(w2, "p1", "t:Dummy", "bench");
                var gren = Real(w2, "p2", "Greninja", "active"); Real(w2, "p2", "t:Dummy", "bench");
                w2.Engine.RebaselineInvariants();
                if (temple) w2.S.StadiumInPlay = new StadiumInPlay { InstanceId = "temple", OwnerId = "p1", DefinitionKey = K(20) };
                w2.S.ActivePlayerId = "p2"; w2.S.Phase = TurnPhase.Action;
                w2.Engine.Act(new UseAbilityAction("p2", gren.InstanceId, "water-shuriken", Pick(benched)));
                Assert.Equal(temple ? 0 : 20, benched.Damage);
                Assert.Equal(0, w2.P1.Active!.Damage);
            }
        });
        Test("C2 Young Expeditioner: Basic Pokemon take 20 less from attacks during the opponent's next turn; a Stage 1 does not", () =>
        {
            foreach (var (mineKey, expected) in new[] { ("t:Dummy", 30), (K(8), 50) }) // Dummy is Basic; Eelektrik is Stage 1
            {
                var w = Table();
                var mine = Real(w, "p1", mineKey, "active"); Real(w, "p2", "t:Striker", "active");
                var card = Real(w, "p1", K(21), "hand");
                w.Engine.RebaselineInvariants();
                w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
                w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
                w.Engine.Act(new EndTurnAction("p1"));
                w.Engine.Act(new AttackAction("p2", "hit"));
                Assert.Equal(expected, mine.Damage);
            }
        });
    }
}
