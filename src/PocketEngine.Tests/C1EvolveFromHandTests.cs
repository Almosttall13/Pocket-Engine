using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// The cards the C1 pre-constructed decks need that came from other sets (Phase 1b), played as the real files in data/cards/review-needed: Rare Candy, Quick-Grow Extract, Lisia, May,
/// Ditto (B1a), Wynaut, Lillie, Wally, Suicune ex, Flutter Mane, Arena of Antiquity - and the engine features behind them (`EvolveFromHand`, `hpAtMost`, `ownBench`, a cardinality from a result).
/// </summary>
public static class C1EvolveFromHandTests
{
    private static World Table() => NewWorld(db => db.Add(World.Mon("Dummy", "colorless", 2000)));
    private static string Key(World w, string name, string setId) => w.Db.All().First(d => d.Name == name && d.SetId == setId).Key;
    private static CardInstance Put(World w, string player, string key, string zone, params string[] energy)
    {
        var c = Real(w, player, key, zone, energy); w.Engine.RebaselineInvariants(); return c;
    }
    private static void Act(World w, PlayerAction a) { w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action; w.Engine.Act(a); }
    private static void Play(World w, CardInstance card) => Act(w, new PlayTrainerAction("p1", card.InstanceId));
    private static string NameOf(World w, CardInstance c) => w.Db.Get(c.DefinitionKey).Name;

    public static void RegisterAll()
    {
        Test("the keys these tests play are the cards they say they are (Phase 1b cards by name)", () =>
        {
            var db = TestData.All;
            foreach (var (key, name) in new[] { ("A2:A2-147", "Giant Cape"), ("A3:A3-144", "Rare Candy"), ("B1a:B1a-067", "Quick-Grow Extract"), ("B1:B1-226", "Lisia"), ("B1:B1-223", "May"), ("B1a:B1a-055", "Ditto"),
                ("B4:B4-074", "Wynaut"), ("A3:A3-155", "Lillie"), ("B4:B4-153", "Wally"), ("A4a:A4a-020", "Suicune ex"), ("B3B:B3B-035", "Flutter Mane"), ("B3:B3-154", "Arena of Antiquity") })
                Assert.Equal(name, db.Get(key).Name, key);
        });

        // ---------------------------------------------------------------- Giant Cape
        Test("Giant Cape: the Pokemon it is attached to has +20 HP, so a hit that would knock it out leaves it standing", () =>
        {
            int Points(bool cape)
            {
                var w = Table(); Put(w, "p1", "C1:C1-043", "active", "lightning"); var foe = Put(w, "p2", "C1:C1-001", "active"); Put(w, "p2", "C1:C1-001", "bench");
                foe.Damage = w.Db.Get(foe.DefinitionKey).Pokemon!.Hp - 30; // exactly enough for Pika Punch (30) to knock it out
                if (cape) { var t = Put(w, "p2", "A2:A2-147", "hand"); w.S.Player("p2").Hand.Remove(t); foe.AttachedTools.Add(new CardRef(t.InstanceId, t.DefinitionKey)); w.Engine.RebaselineInvariants(); }
                Act(w, new AttackAction("p1", "pika-punch")); return w.S.Player("p1").Points;
            }
            Assert.Equal(1, Points(false), "without the cape the Pokemon is knocked out");
            Assert.Equal(0, Points(true), "with the cape (+20 HP) it survives");
        });

        // ---------------------------------------------------------------- Rare Candy
        Test("Rare Candy: puts a Stage 2 card from the hand onto a Basic Pokemon (skipping the Stage 1), keeping its damage and Energy", () =>
        {
            var w = Table(); var bulb = Put(w, "p1", "C1:C1-001", "active", "grass", "grass"); bulb.Damage = 20; Put(w, "p2", "t:Dummy", "active");
            var venusaur = Put(w, "p1", "C1:C1-003", "hand"); var candy = Put(w, "p1", "A3:A3-144", "hand");
            Play(w, candy);
            Assert.Equal("Venusaur", NameOf(w, bulb), "the Basic is now a Venusaur"); Assert.Equal(20, bulb.Damage, "damage kept"); Assert.Equal(2, bulb.AttachedEnergy.Count, "Energy kept");
            Assert.True(!w.S.Player("p1").Hand.Contains(venusaur), "the Stage 2 card left the hand");
        });
        Test("Rare Candy: not on your first turn, and not on a Basic put into play this turn", () =>
        {
            var w1 = Table(); var b1 = Put(w1, "p1", "C1:C1-001", "active"); Put(w1, "p2", "t:Dummy", "active"); Put(w1, "p1", "C1:C1-003", "hand"); var candy1 = Put(w1, "p1", "A3:A3-144", "hand");
            w1.S.Player("p1").TurnsTaken = 1; try { Play(w1, candy1); } catch (RuleViolation) { }
            Assert.Equal("Bulbasaur", NameOf(w1, b1), "first turn: nothing evolves");
            var w2 = Table(); var b2 = Put(w2, "p1", "C1:C1-001", "active"); Put(w2, "p2", "t:Dummy", "active"); Put(w2, "p1", "C1:C1-003", "hand"); var candy2 = Put(w2, "p1", "A3:A3-144", "hand");
            b2.TurnPlayed = w2.S.TurnNumber; try { Play(w2, candy2); } catch (RuleViolation) { }
            Assert.Equal("Bulbasaur", NameOf(w2, b2), "put into play this turn: nothing evolves");
        });
        Test("Rare Candy: only a Basic with a Stage 2 card in the hand that evolves from it is on offer; with two, the player chooses", () =>
        {
            var w = Table(); var bulb = Put(w, "p1", "C1:C1-001", "active"); var charm = Put(w, "p1", "C1:C1-016", "bench"); Put(w, "p2", "t:Dummy", "active");
            Put(w, "p1", "C1:C1-003", "hand"); Put(w, "p1", "C1:C1-018", "hand"); var candy = Put(w, "p1", "A3:A3-144", "hand");
            Play(w, candy);
            Assert.True(w.S.PendingChoice != null, "two Basics could evolve: the player is asked");
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, charm.InstanceId)));
            Assert.Equal("Charizard", NameOf(w, charm), "the chosen one evolved"); Assert.Equal("Bulbasaur", NameOf(w, bulb), "the other did not");
        });
        // Found playing the client: Froakie with Greninja and Mega Greninja ex in the hand evolved into whichever card had been in the hand longest, without asking.
        Test("Rare Candy: when different Stage 2 cards in the hand fit the Basic (Greninja, Mega Greninja ex), the player chooses which; two copies of one card are not a choice", () =>
        {
            foreach (var pickMega in new[] { true, false })
            {
                var w = Table(); var froakie = Put(w, "p1", "A1:A1-087", "active"); Put(w, "p2", "t:Dummy", "active");
                var greninja = Put(w, "p1", "A1:A1-089", "hand"); Put(w, "p1", "A1:A1-089", "hand"); var mega = Put(w, "p1", "C1:C1-042", "hand"); var candy = Put(w, "p1", "A3:A3-144", "hand");
                Play(w, candy);
                var choice = w.S.PendingChoice;
                Assert.True(choice != null, "two different cards fit Froakie: the player is asked");
                Assert.Equal(2, choice!.Options.Count, "one Greninja (of the two copies) and the Mega Greninja ex");
                Assert.True(choice.Options.Contains(mega.InstanceId) && choice.Options.Contains(greninja.InstanceId), "the cards on offer are the hand's own cards");
                w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(choice.ContextId, pickMega ? mega.InstanceId : greninja.InstanceId)));
                Assert.True(w.S.PendingChoice == null, "nothing else is asked");
                Assert.Equal(pickMega ? "Mega Greninja ex" : "Greninja", NameOf(w, froakie), "Froakie evolved into the chosen card");
                Assert.Equal(pickMega ? 2 : 1, w.S.Player("p1").Hand.Count(c => c.DefinitionKey == greninja.DefinitionKey), "the other cards stay in the hand");
            }
        });
        Test("Rare Candy: two Basics that can evolve and two different cards for the chosen one: the Pokemon is asked first, then the card, and each is asked once (also through a save and load)", () =>
        {
            foreach (var reload in new[] { false, true })
            {
                var w = Table(); var bulb = Put(w, "p1", "C1:C1-001", "active"); var froakie = Put(w, "p1", "A1:A1-087", "bench"); Put(w, "p2", "t:Dummy", "active");
                Put(w, "p1", "C1:C1-003", "hand"); Put(w, "p1", "A1:A1-089", "hand"); var mega = Put(w, "p1", "C1:C1-042", "hand"); var candy = Put(w, "p1", "A3:A3-144", "hand");
                Play(w, candy);
                Assert.True(w.S.PendingChoice != null && w.S.PendingChoice.Options.Contains(froakie.InstanceId), "first: which Pokemon");
                w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, froakie.InstanceId)));
                Assert.True(w.S.PendingChoice != null && w.S.PendingChoice.Options.Contains(mega.InstanceId), "then: which card");
                if (reload) w.S.Continuations = PocketEngine.Continuations.ContinuationJson.Deserialize(PocketEngine.Continuations.ContinuationJson.Serialize(w.S.Continuations)); // the paused Rare Candy as saved data
                w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, mega.InstanceId)));
                Assert.True(w.S.PendingChoice == null, "the Pokemon is not asked again");
                var evolved = w.S.Player("p1").AllBoardPokemon().First(p => p.InstanceId == froakie.InstanceId);
                Assert.Equal("Mega Greninja ex", NameOf(w, evolved), "Froakie became the chosen card");
                Assert.Equal("Bulbasaur", NameOf(w, w.S.Player("p1").Active!), "Bulbasaur did not evolve");
            }
        });
        Test("Rare Candy: a Stage 2 card in the hand that does not evolve from the Basic is not used", () =>
        {
            var w = Table(); var bulb = Put(w, "p1", "C1:C1-001", "active"); Put(w, "p2", "t:Dummy", "active"); Put(w, "p1", "C1:C1-018", "hand"); var candy = Put(w, "p1", "A3:A3-144", "hand");
            try { Play(w, candy); } catch (RuleViolation) { }
            Assert.Equal("Bulbasaur", NameOf(w, bulb), "Charizard does not come from Bulbasaur");
        });

        // ---------------------------------------------------------------- Quick-Grow Extract
        Test("Quick-Grow Extract: a Grass Pokemon evolves into a random Grass card from the deck that evolves from it; not on your first turn or a Pokemon put into play this turn", () =>
        {
            var w = Table(); var cut = Put(w, "p1", "C1:C1-014", "active"); Put(w, "p2", "t:Dummy", "active"); Put(w, "p1", "C1:C1-015", "deck"); var qg = Put(w, "p1", "B1a:B1a-067", "hand");
            Play(w, qg); Assert.Equal("Ribombee", NameOf(w, cut), "Cutiefly became Ribombee");
            var w2 = Table(); var cut2 = Put(w2, "p1", "C1:C1-014", "active"); Put(w2, "p2", "t:Dummy", "active"); Put(w2, "p1", "C1:C1-015", "deck"); var qg2 = Put(w2, "p1", "B1a:B1a-067", "hand");
            w2.S.Player("p1").TurnsTaken = 1; try { Play(w2, qg2); } catch (RuleViolation) { }
            Assert.Equal("Cutiefly", NameOf(w2, cut2), "first turn: nothing");
            var w3 = Table(); var cut3 = Put(w3, "p1", "C1:C1-014", "active"); Put(w3, "p2", "t:Dummy", "active"); Put(w3, "p1", "C1:C1-015", "deck"); var qg3 = Put(w3, "p1", "B1a:B1a-067", "hand");
            cut3.TurnPlayed = w3.S.TurnNumber; try { Play(w3, qg3); } catch (RuleViolation) { }
            Assert.Equal("Cutiefly", NameOf(w3, cut3), "put into play this turn: nothing");
        });

        // ---------------------------------------------------------------- searches
        Test("Lisia: 2 random Basic Pokemon with 50 HP or less from the deck (not bigger Basics, not Evolutions)", () =>
        {
            var w = Table(); Put(w, "p1", "t:Dummy", "active"); Put(w, "p2", "t:Dummy", "active");
            foreach (var key in new[] { "C1:C1-014", "C1:C1-007", "B4:B4-074", "C1:C1-058", "C1:C1-015", "C1:C1-119" }) Put(w, "p1", key, "deck"); // 30, 50, 30 HP; Marill 60 HP; Ribombee Stage 1; Sweet Honey
            var lisia = Put(w, "p1", "B1:B1-226", "hand"); Play(w, lisia);
            var names = w.S.Player("p1").Hand.Select(c => NameOf(w, c)).OrderBy(n => n).ToList();
            Assert.Equal(2, names.Count, "two cards"); Assert.True(names.All(n => n is "Cutiefly" or "Combee" or "Wynaut"), string.Join(",", names));
        });
        Test("May: puts 2 random Pokemon from the deck into the hand, then the player shuffles back one Pokemon from the hand for each", () =>
        {
            var w = Table(); Put(w, "p1", "t:Dummy", "active"); Put(w, "p2", "t:Dummy", "active");
            foreach (var key in new[] { "C1:C1-014", "C1:C1-007", "C1:C1-058" }) Put(w, "p1", key, "deck");
            Put(w, "p1", "C1:C1-001", "hand"); var may = Put(w, "p1", "B1:B1-223", "hand"); int deck = w.S.Player("p1").Deck.Count;
            Play(w, may);
            Assert.True(w.S.PendingChoice != null, "the player chooses what to shuffle back");
            var pending = w.S.PendingChoice!;
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForSelected(pending.ContextId, pending.Candidates.Take(2).Select(c => new Candidate(c.Id)))));
            Assert.Equal(1 + 2 - 2, w.S.Player("p1").Hand.Count(c => w.Db.Get(c.DefinitionKey).CardType == CardType.Pokemon), "1 in hand + 2 found - 2 shuffled back");
            Assert.Equal(deck - 2 + 2, w.S.Player("p1").Deck.Count, "2 left the deck, 2 came back");
        });

        // ---------------------------------------------------------------- trainers
        Test("Lillie heals 60 from a Stage 2 Pokemon only; Wally attaches a real Colorless Energy to a Stage 2 Pokemon", () =>
        {
            var w = Table(); var venu = Put(w, "p1", "C1:C1-003", "active"); venu.Damage = 90; var ivy = Put(w, "p1", "C1:C1-002", "bench"); ivy.Damage = 60; Put(w, "p2", "t:Dummy", "active");
            Play(w, Put(w, "p1", "A3:A3-155", "hand")); Assert.Equal(30, venu.Damage, "Stage 2 healed 60"); Assert.Equal(60, ivy.Damage, "Stage 1 untouched");
            var w2 = Table(); var v2 = Put(w2, "p1", "C1:C1-003", "active"); var b2 = Put(w2, "p1", "C1:C1-001", "bench"); Put(w2, "p2", "t:Dummy", "active");
            Play(w2, Put(w2, "p1", "B4:B4-153", "hand"));
            Assert.Equal(1, v2.AttachedEnergy.Count(e => e == "colorless"), "Wally's Energy is Colorless"); Assert.Equal(0, b2.AttachedEnergy.Count, "not on a Basic");
        });

        // ---------------------------------------------------------------- Pokemon
        Test("Ditto (B1a) Copy a Friend: uses an attack of a Benched Pokemon (not an ex), and does nothing if the Energy is missing", () =>
        {
            var w = Table(); var ditto = Put(w, "p1", "B1a:B1a-055", "active", "colorless"); Put(w, "p1", "C1:C1-113", "bench"); var foe = Put(w, "p2", "t:Dummy", "active");
            Act(w, new AttackAction("p1", "copy-a-friend")); Assert.Equal(20, foe.Damage, "Bidoof's Gnaw");
            var w2 = Table(); Put(w2, "p1", "B1a:B1a-055", "active", "colorless"); Put(w2, "p1", "C1:C1-043", "bench"); var foe2 = Put(w2, "p2", "t:Dummy", "active");
            Act(w2, new AttackAction("p1", "copy-a-friend")); Assert.Equal(0, foe2.Damage, "only a Pokemon ex on the Bench: nothing to copy");
            var w3 = Table(); Put(w3, "p1", "B1a:B1a-055", "active", "colorless"); Put(w3, "p1", "C1:C1-014", "bench"); var foe3 = Put(w3, "p2", "t:Dummy", "active");
            Act(w3, new AttackAction("p1", "copy-a-friend")); Assert.Equal(0, foe3.Damage, "Cutiefly's attack needs [G]: Ditto cannot pay it, so nothing happens");
        });
        Test("Wynaut Stompy Jammer: 10 damage, and the Defending Pokemon's attacks cost 1 [C] more next turn", () =>
        {
            var w = Table(); Put(w, "p1", "B4:B4-074", "active"); var foe = Put(w, "p2", "C1:C1-113", "active", "colorless"); // Bidoof: Gnaw [C]
            Act(w, new AttackAction("p1", "stompy-jammer")); Assert.Equal(10, foe.Damage, "damage");
            Assert.Equal(0, w.Engine.GenerateLegalActions(w.S, "p2").OfType<AttackAction>().Count(), "p2's Gnaw now costs [C][C] and it has one Energy");
            var w2 = Table(); Put(w2, "p1", "t:Dummy", "active"); Put(w2, "p2", "C1:C1-113", "active", "colorless"); w2.S.ActivePlayerId = "p2"; w2.S.Phase = TurnPhase.Action;
            Assert.Equal(1, w2.Engine.GenerateLegalActions(w2.S, "p2").OfType<AttackAction>().Count(), "control: without Wynaut the same Bidoof can attack");
        });
        Test("Suicune ex: Crystal Waltz does 20 for each Benched Pokemon on both sides; Legendary Pulse draws a card at the end of your turn while it is Active", () =>
        {
            var w = Table(); Put(w, "p1", "A4a:A4a-020", "active", "water", "water"); Put(w, "p1", "t:Dummy", "bench"); var foe = Put(w, "p2", "t:Dummy", "active"); Put(w, "p2", "t:Dummy", "bench"); Put(w, "p2", "t:Dummy", "bench");
            int hand = w.S.Player("p1").Hand.Count; Act(w, new AttackAction("p1", "crystal-waltz"));
            Assert.Equal(60, foe.Damage, "20 x (1 + 2) Benched Pokemon"); Assert.Equal(hand + 1, w.S.Player("p1").Hand.Count, "Legendary Pulse drew a card at the end of the turn");
        });
        Test("Flutter Mane Hexing Flight: 90 only if it moved from the Bench to the Active Spot this turn", () =>
        {
            var w = Table(); var fm = Put(w, "p1", "B3B:B3B-035", "active", "psychic", "colorless"); var foe = Put(w, "p2", "t:Dummy", "active");
            Act(w, new AttackAction("p1", "hexing-flight")); Assert.Equal(0, foe.Damage, "did not move this turn: nothing");
            var w2 = Table(); var fm2 = Put(w2, "p1", "B3B:B3B-035", "active", "psychic", "colorless"); fm2.MovedToActiveOnTurn = w2.S.TurnNumber; var foe2 = Put(w2, "p2", "t:Dummy", "active");
            Act(w2, new AttackAction("p1", "hexing-flight")); Assert.Equal(90, foe2.Damage, "moved up this turn: 90");
        });
        Test("Arena of Antiquity: +20 to the opponent's Active Pokemon ex for each [F] Pokemon's attack, yours and theirs; not against a non-ex", () =>
        {
            int Hit(string foeKey)
            {
                var w = Table(); Put(w, "p1", "C1:C1-069", "active", "fighting"); var foe = Put(w, "p2", foeKey, "active"); // Rhyhorn: Lunge Out [F] 20
                Play(w, Put(w, "p1", "B3:B3-154", "hand")); Act(w, new AttackAction("p1", "lunge-out")); return foe.Damage;
            }
            Assert.Equal(40, Hit("C1:C1-091"), "Mega Skarmory ex: 20 + 20");
            Assert.Equal(20, Hit("t:Dummy"), "a non-ex Pokemon: 20");
        });
    }
}
