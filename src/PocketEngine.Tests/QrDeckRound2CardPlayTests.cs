using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// The 38 cards written for the nine QR decks added on 2026-12-25 (Hariyama and Hala, Hitmonchan ex, Jolteon ex, Mega Absol ex, Mega Altaria ex, Mega Blaziken ex, Mega Gyarados ex,
/// Mega Pinsir ex, Melmetal ex), played as the REAL card files. Each test is written from the printed text and names the card it covers (the review gate looks for a test file that names
/// a card before it will promote it). Foe is "Dummy": 2000 HP, no weakness, so printed numbers read straight off.
/// </summary>
public static class QrDeckRound2CardPlayTests
{
    private const string Dummy = "t:Dummy", Supporter = "B1:B1-223", Tool = "B1:B1-219", OtherTool = "A4:A4-153", Item = "A1:A1-218";

    private static World Table() => NewWorld(db =>
    {
        db.Add(World.Mon("Dummy", "colorless", 2000));
        db.Add(World.Mon("Hitter", "fire", 500, new() { Hit("h50", 50), Hit("h100", 100) }));
        db.Add(World.Mon("Grassy", "grass", 100));
        db.Add(World.Mon("Fighter", "fighting", 100, new() { Hit("h50", 50) }));
        db.Add(World.Mon("Small", "colorless", 60));
    });

    /// <summary>p1's Active is `key` with `energy`, p2's Active a Dummy, a Dummy on each Bench and a few cards in each deck; p1 to act on turn 3.</summary>
    private static (World w, CardInstance me, CardInstance foe) Setup(string key, params string[] energy)
    {
        var w = Table();
        var me = Real(w, "p1", key, "active", energy);
        var foe = Real(w, "p2", Dummy, "active");
        Real(w, "p1", Dummy, "bench"); Real(w, "p2", Dummy, "bench");
        for (int i = 0; i < 4; i++) { Real(w, "p1", Dummy, "deck"); Real(w, "p2", Dummy, "deck"); }
        w.S.TurnNumber = 3; w.P1.TurnsTaken = 2; w.P2.TurnsTaken = 1;
        Ready(w);
        return (w, me, foe);
    }
    private static void Ready(World w, string player = "p1") { w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = player; w.S.Phase = TurnPhase.Action; }
    private static void Attack(World w, string id, string player = "p1") { w.S.ActivePlayerId = player; w.S.Phase = TurnPhase.Action; w.Engine.Act(new AttackAction(player, id)); }
    private static List<SubmitChoiceAction> Answers(World w) => w.Engine.GenerateLegalActions(w.S.PendingChoice!.PlayerId).OfType<SubmitChoiceAction>().ToList();
    private static bool Names(SubmitChoiceAction answer, CardInstance card) => answer.Response.InstanceIds?.Contains(card.InstanceId) == true;
    /// <summary>Answers the question on the table with `card`, which must be on offer.</summary>
    private static void Choose(World w, CardInstance card) => w.Engine.Act(Answers(w).First(a => Names(a, card)));
    private static bool Offered(World w, CardInstance card) => w.S.PendingChoice != null && Answers(w).Any(a => Names(a, card));
    private static void Settle(World w) { for (int i = 0; i < 20 && w.S.PendingChoice != null; i++) w.Engine.Act(Answers(w).First()); }
    private static void Confirm(World w, string player, bool yes) =>
        w.Engine.Act(new SubmitChoiceAction(player, ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, yes ? RulesEngine.ConfirmYes : RulesEngine.ConfirmNo)));
    private static string Energy(CardInstance c) => string.Join(",", c.AttachedEnergy);
    private static bool CanEvolve(World w, CardInstance target, CardInstance evolution) =>
        w.Engine.WouldAdmit(new EvolvePokemonAction("p1", target.InstanceId, evolution.InstanceId), out _);
    /// <summary>Plays `evolution` from the hand onto a Pokemon that has been in play since turn 1.</summary>
    private static void Evolve(World w, CardInstance target, string evolution)
    {
        target.TurnPlayed = 1;
        var card = Real(w, "p1", evolution, "hand");
        Ready(w);
        w.Engine.Act(new EvolvePokemonAction("p1", target.InstanceId, card.InstanceId));
    }

    public static void RegisterAll()
    {
        // ------------------------------------------------------------------ attacks that only do damage
        foreach (var (key, attack, energy, damage) in new[]
        {
            ("B1:B1-194", "cat-kick", "colorless,colorless", 40),        // Delcatty
            ("B2:B2-110", "slash", "metal", 20),                         // Galarian Meowth
            ("B2:B2-111", "metal-claw", "metal,metal", 70),              // Galarian Perrserker
            ("A3:A3-090", "slap-push", "fighting", 20),                  // Makuhita
            ("A2:A2-091", "jab", "fighting", 20),                        // Riolu
            ("B1:B1-184", "stampede", "colorless", 10),                  // Eevee
            ("B1:B1-081", "mach-bolt", "lightning,lightning", 80),       // Jolteon ex
            ("B1:B1-155", "headbutt", "darkness", 20),                   // Deino
            ("B1:B1-156", "darkness-fang", "darkness,darkness", 40),     // Zweilous
            ("B1:B1-033", "peck", "fire", 20),                           // Torchic
            ("B1:B1-034", "high-jump-kick", "fire,fire", 50),            // Combusken
            ("B1:B1-068", "water-gun", "water", 20),                     // Frillish
            ("B1:B1-069", "surf", "water,water", 60),                    // Jellicent
            ("B1:B1-017", "flop", "colorless", 10),                      // Petilil
            ("B1:B1-018", "smack", "grass,colorless", 50),               // Lilligant
            ("A2a:A2a-010", "solar-beam", "grass,colorless,colorless", 70), // Leafeon ex
            ("A2:A2-119", "heavy-impact", "metal,metal,colorless,colorless", 100), // Dialga ex
            ("B1:B1-174", "headbutt", "metal,metal,colorless", 80),      // Melmetal ex
        })
            Test($"QR decks 2: {key} {attack} does {damage} for exactly its printed Energy", () =>
            {
                var cost = energy.Split(',');
                var (w, _, foe) = Setup(key, cost);
                Attack(w, attack);
                Assert.Equal(damage, foe.Damage);
                Assert.Equal(null, w.S.PendingChoice, "nothing to choose");

                var (short1, _, _) = Setup(key, cost.Skip(1).ToArray());
                Assert.False(short1.Engine.WouldAdmit(new AttackAction("p1", attack), out _), "one Energy fewer does not pay for it");
            });

        // ------------------------------------------------------------------ Hariyama & Hala
        Test("QR decks 2: Skitty (P-B-084) Whimsy Tackle, for one Energy, does 40 on heads and nothing on tails", () =>
        {
            foreach (var (heads, damage) in new[] { (true, 40), (false, 0) })
            {
                var (w, _, foe) = Setup("P-B:P-B-084", "colorless");
                w.Rng.Coins.Enqueue(heads);
                Attack(w, "whimsy-tackle");
                Assert.Equal(damage, foe.Damage, heads ? "heads" : "tails");
            }
        });

        Test("QR decks 2: Delcatty (B1-194) Search for Friends, on evolving, may put a Supporter from the discard pile into the hand, and only a Supporter", () =>
        {
            foreach (var yes in new[] { true, false })
            {
                var (w, me, _) = Setup("P-B:P-B-084");
                var supporter = Real(w, "p1", Supporter, "discard"); var item = Real(w, "p1", Item, "discard");
                Evolve(w, me, "B1:B1-194");
                Assert.True(w.S.PendingChoice != null, "the player is offered the Ability (\"you may\")");
                Confirm(w, "p1", yes); Settle(w);
                Assert.Equal(yes, w.P1.Hand.Any(c => c.InstanceId == supporter.InstanceId), yes ? "the Supporter is in the hand" : "declined: it stays in the discard pile");
                Assert.True(w.P1.Discard.Any(c => c.InstanceId == item.InstanceId), "the Item is not a Supporter");
            }
        });

        Test("QR decks 2: Galarian Perrserker (B2-111) Dig Up, on evolving, may put 2 random Pokemon Tools from the discard pile into the hand", () =>
        {
            foreach (var (tools, yes, got) in new[] { (3, true, 2), (1, true, 1), (3, false, 0) })
            {
                var (w, me, _) = Setup("B2:B2-110");
                for (int i = 0; i < tools; i++) Real(w, "p1", i == 1 ? OtherTool : Tool, "discard");
                Real(w, "p1", Supporter, "discard"); Real(w, "p1", Item, "discard");
                Evolve(w, me, "B2:B2-111");
                Confirm(w, "p1", yes); Settle(w);
                Assert.Equal(got, w.P1.Hand.Count, $"{tools} Tools in the discard pile, {(yes ? "used" : "declined")}");
                Assert.True(w.P1.Hand.All(c => w.Db.Get(c.DefinitionKey).Trainer?.Kind == TrainerKind.Tool), "only Tools");
                Assert.Equal(tools - got + 2, w.P1.Discard.Count, "the rest stayed");
            }
        });

        Test("QR decks 2: Hariyama (B4-080) Pivot Throw does 120, and Hariyama takes 50 more from attacks during the opponent's next turn only", () =>
        {
            var (w, me, foe) = Setup("B4:B4-080", "fighting", "fighting", "colorless");
            w.P2.Active = null; var hitter = Real(w, "p2", "t:Hitter", "active");
            Ready(w);
            Attack(w, "pivot-throw");
            Assert.Equal(120, hitter.Damage);
            Attack(w, "h50", "p2");
            Assert.Equal(100, me.Damage, "50 + 50");
            me.Damage = 0; w.Engine.RebaselineInvariants();
            w.Engine.Act(new EndTurnAction("p1"));
            Attack(w, "h50", "p2");
            Assert.Equal(50, me.Damage, "a turn later it is gone");
        });

        Test("QR decks 2: Mantyke (A4a-023) Splashy Toss attaches a [W] Energy from the Energy Zone to 1 of your Benched Basic Pokemon, never to a Benched Stage 1", () =>
        {
            var (w, me, foe) = Setup("A4a:A4a-023");
            var basic = Real(w, "p1", "t:Small", "bench"); var stage1 = Real(w, "p1", "B1:B1-069", "bench");
            Ready(w);
            Attack(w, "splashy-toss");
            Assert.False(Offered(w, stage1), "a Stage 1 is not on offer"); Assert.False(Offered(w, me), "nor Mantyke itself");
            Choose(w, basic);
            Assert.Equal("water", Energy(basic));
            Assert.Equal(0, foe.Damage, "no damage");
        });

        // ------------------------------------------------------------------ Hitmonchan ex
        Test("QR decks 2: Phanpy (A4-099) Reckless Charge does 30 and 10 to itself", () =>
        {
            var (w, me, foe) = Setup("A4:A4-099", "fighting");
            Attack(w, "reckless-charge");
            Assert.Equal(30, foe.Damage); Assert.Equal(10, me.Damage);
        });

        Test("QR decks 2: Lucario (A2-092) Submarine Blow does 40, and Fighting Coach gives your [F] Pokemon's attacks +20 against the opponent's Active, from the Bench too, itself included, once for each Lucario", () =>
        {
            var (w, _, foe) = Setup("A2:A2-092", "fighting", "fighting");
            Attack(w, "submarine-blow");
            Assert.Equal(60, foe.Damage, "Lucario's own 40 + 20");

            foreach (var (attacker, lucarios, damage) in new[] { ("t:Fighter", 1, 70), ("t:Fighter", 2, 90), ("t:Hitter", 1, 50) })
            {
                var (b, _, target) = Setup(attacker);
                for (int i = 0; i < lucarios; i++) Real(b, "p1", "A2:A2-092", "bench");
                Ready(b);
                Attack(b, "h50");
                Assert.Equal(damage, target.Damage, $"{attacker} with {lucarios} Lucario on the Bench");
            }

            var (e, me, _) = Setup(Dummy);
            Real(e, "p1", "A2:A2-092", "bench"); e.P2.Active = null; Real(e, "p2", "t:Fighter", "active");
            Ready(e);
            Attack(e, "h50", "p2");
            Assert.Equal(50, me.Damage, "not for the opponent's [F] Pokemon");
        });

        Test("QR decks 2: Donphan ex (A4-100) Gigantic Press does 50, or 110 with at least 2 extra [F] Energy; Entei ex (A4a-010) Blazing Beatdown 60, or 120 with 2 extra [R]", () =>
        {
            foreach (var (key, attack, energy, damage) in new[]
            {
                ("A4:A4-100", "gigantic-press", "fighting", 50), ("A4:A4-100", "gigantic-press", "fighting,fighting", 50), ("A4:A4-100", "gigantic-press", "fighting,fighting,fighting", 110),
                ("A4:A4-100", "gigantic-press", "fighting,fire,fire", 50),
                ("A4a:A4a-010", "blazing-beatdown", "fire,fire,fire", 60), ("A4a:A4a-010", "blazing-beatdown", "fire,fire,fire,fire", 120), ("A4a:A4a-010", "blazing-beatdown", "fire,fire,water,water", 60),
            })
            {
                var (w, _, foe) = Setup(key, energy.Split(','));
                Attack(w, attack);
                Assert.Equal(damage, foe.Damage, $"{key} with {energy}");
            }
        });

        // ------------------------------------------------------------------ Eevee, Jolteon ex, Leafeon ex
        Test("QR decks 2: Eevee (B1-184) Boosted Evolution: in the Active Spot it evolves on your first turn and on the turn you play it; on the Bench it does not", () =>
        {
            foreach (var (firstTurn, playedNow) in new[] { (true, false), (true, true), (false, true) })
            {
                var (w, eevee, _) = Setup("B1:B1-184");
                w.P1.TurnsTaken = firstTurn ? 1 : 2;
                eevee.TurnPlayed = playedNow ? 3 : 0;
                var benched = Real(w, "p1", "B1:B1-184", "bench"); benched.TurnPlayed = eevee.TurnPlayed;
                var jolteon = Real(w, "p1", "B1:B1-081", "hand");
                Ready(w);
                string when = $"first turn {firstTurn}, played this turn {playedNow}";
                Assert.False(CanEvolve(w, benched, jolteon), "Benched: refused, " + when);
                Assert.True(CanEvolve(w, eevee, jolteon), "Active: allowed, " + when);
                Assert.True(w.Engine.GenerateLegalActions("p1").OfType<EvolvePokemonAction>().All(a => a.TargetInstanceId == eevee.InstanceId), "and what is offered says the same");
                w.Engine.Act(new EvolvePokemonAction("p1", eevee.InstanceId, jolteon.InstanceId));
                Assert.Equal("Jolteon ex", w.Db.Get(eevee.DefinitionKey).Name);
            }
        });

        Test("QR decks 2: Eevee (B1-184) Boosted Evolution is Eevee's alone: another Active Pokemon still waits a turn, and Eevee on the Bench does not help it", () =>
        {
            var (w, torchic, _) = Setup("B1:B1-033");
            Real(w, "p1", "B1:B1-184", "bench");
            torchic.TurnPlayed = 3;
            var combusken = Real(w, "p1", "B1:B1-034", "hand");
            Ready(w);
            Assert.False(CanEvolve(w, torchic, combusken));
            torchic.TurnPlayed = 1; w.Engine.RebaselineInvariants();
            Assert.True(CanEvolve(w, torchic, combusken), "a turn later it may");
        });

        Test("QR decks 2: Jolteon ex (B1-081) Electromagnetic Wall: while it is Active, a Pokemon the opponent attaches an Energy to from the Energy Zone takes 20, Active or Benched", () =>
        {
            foreach (var toBench in new[] { false, true })
            {
                var (w, jolteon, foe) = Setup("B1:B1-081");
                var target = toBench ? w.P2.Bench[0] : foe;
                w.P2.NextEnergy = "fire";
                Ready(w, "p2");
                w.Engine.Act(new AttachEnergyAction("p2", target.InstanceId));
                Assert.Equal("fire", Energy(target), "the Energy is attached");
                Assert.Equal(20, target.Damage, "and that Pokemon takes 20");
                Assert.Equal(20, foe.Damage + w.P2.Bench[0].Damage, "no other does");
                Assert.Equal(0, jolteon.Damage);
            }
        });

        Test("QR decks 2: Jolteon ex (B1-081) Electromagnetic Wall does nothing from the Bench, nor to your own Pokemon", () =>
        {
            var (w, _, foe) = Setup(Dummy);
            Real(w, "p1", "B1:B1-081", "bench"); w.P2.NextEnergy = "fire";
            Ready(w, "p2");
            w.Engine.Act(new AttachEnergyAction("p2", foe.InstanceId));
            Assert.Equal(0, foe.Damage, "Benched Jolteon ex");

            var (own, jolteon, _) = Setup("B1:B1-081");
            own.P1.NextEnergy = "lightning";
            Ready(own);
            own.Engine.Act(new AttachEnergyAction("p1", jolteon.InstanceId));
            Assert.Equal(0, jolteon.Damage, "your own attachment");
        });

        Test("QR decks 2: Jolteon ex (B1-081) Electromagnetic Wall also answers an attack that attaches from the Energy Zone, and its 20 can Knock Out for a point", () =>
        {
            var (w, _, _) = Setup("B1:B1-081");
            w.P2.Active = null; Real(w, "p2", "A4a:A4a-023", "active");
            var target = Real(w, "p2", "t:Small", "bench"); target.Damage = 40;
            Ready(w, "p2");
            Attack(w, "splashy-toss", "p2");
            Choose(w, target);
            Assert.False(w.P2.Bench.Any(c => c.InstanceId == target.InstanceId), "60 HP - 40 - 20: Knocked Out");
            Assert.Equal(1, w.P1.Points);

            var (a, _, _) = Setup("B1:B1-081");
            a.P2.Active = null; var active = Real(a, "p2", "t:Small", "active"); active.Damage = 40; a.P2.NextEnergy = "fire";
            Ready(a, "p2");
            a.Engine.Act(new AttachEnergyAction("p2", active.InstanceId));
            Assert.Equal(1, a.P1.Points, "the Active Pokemon is Knocked Out by it");
            Settle(a);
            Assert.True(a.P2.Active != null && a.P2.Bench.Count == 0, "and the opponent promotes");
            Assert.Equal("p2", a.S.ActivePlayerId, "still the opponent's turn");
        });

        Test("QR decks 2: Leafeon ex (A2a-010) Forest Breath: once a turn and only from the Active Spot, attach a [G] Energy to 1 of your [G] Pokemon", () =>
        {
            var (w, leafeon, _) = Setup("A2a:A2a-010");
            var grassy = Real(w, "p1", "t:Grassy", "bench"); var other = w.P1.Bench[0];
            Ready(w);
            w.Engine.Act(new UseAbilityAction("p1", leafeon.InstanceId, "forest-breath"));
            Assert.True(Offered(w, leafeon) && Offered(w, grassy), "both [G] Pokemon are on offer"); Assert.False(Offered(w, other), "a Colorless one is not");
            Choose(w, grassy);
            Assert.Equal("grass", Energy(grassy));
            Assert.False(w.Engine.WouldAdmit(new UseAbilityAction("p1", leafeon.InstanceId, "forest-breath"), out _), "once a turn");

            var (b, _, _) = Setup(Dummy);
            var benched = Real(b, "p1", "A2a:A2a-010", "bench");
            Ready(b);
            Assert.False(b.Engine.WouldAdmit(new UseAbilityAction("p1", benched.InstanceId, "forest-breath"), out _), "not from the Bench");
        });

        Test("QR decks 2: Pikachu ex (A2b-022) Thunderbolt does 150 and Hydreigon (B1-157) Hyper Ray 130, and each discards all its Energy", () =>
        {
            foreach (var (key, attack, type, damage) in new[] { ("A2b:A2b-022", "thunderbolt", "lightning", 150), ("B1:B1-157", "hyper-ray", "darkness", 130) })
            {
                var (w, me, foe) = Setup(key, type, type, type, "fire");
                Attack(w, attack);
                Assert.Equal(damage, foe.Damage); Assert.Equal(0, me.AttachedEnergy.Count, "all of it, the extra one too");
            }
        });

        // ------------------------------------------------------------------ Mega Absol ex
        Test("QR decks 2: Absol (A4-120) Leap Over does 30 to 1 of the opponent's Benched Pokemon, never the Active", () =>
        {
            var (w, _, foe) = Setup("A4:A4-120", "darkness");
            var target = Real(w, "p2", Dummy, "bench");
            Ready(w);
            Attack(w, "leap-over");
            Assert.False(Offered(w, foe));
            Choose(w, target);
            Assert.Equal(30, target.Damage); Assert.Equal(0, foe.Damage + w.P2.Bench[0].Damage);
        });

        Test("QR decks 2: Hydreigon (B1-157) Roar in Unison, once a turn, attaches 2 [D] Energy to itself and does 30 to itself", () =>
        {
            var (w, me, _) = Setup("B1:B1-157");
            w.Engine.Act(new UseAbilityAction("p1", me.InstanceId, "roar-in-unison")); Settle(w);
            Assert.Equal("darkness,darkness", Energy(me)); Assert.Equal(30, me.Damage);
            Assert.False(w.Engine.WouldAdmit(new UseAbilityAction("p1", me.InstanceId, "roar-in-unison"), out _), "once a turn");
        });

        Test("QR decks 2: Mega Absol ex (B1-151) Darkness Claw does 80, shows the opponent's hand and discards the Supporter you choose; with none there it only does the damage", () =>
        {
            var (w, _, foe) = Setup("B1:B1-151", "darkness", "darkness");
            var first = Real(w, "p2", Supporter, "hand"); var second = Real(w, "p2", "A4:A4-158", "hand"); var item = Real(w, "p2", Item, "hand");
            Ready(w);
            Attack(w, "darkness-claw");
            Assert.Equal("p1", w.S.PendingChoice?.PlayerId, "the attacker chooses");
            Assert.False(Offered(w, item), "an Item is not on offer");
            Choose(w, second);
            Assert.Equal(80, foe.Damage);
            Assert.True(w.P2.Discard.Any(c => c.InstanceId == second.InstanceId), "the chosen Supporter is discarded");
            Assert.True(w.P2.Hand.Any(c => c.InstanceId == first.InstanceId) && w.P2.Hand.Any(c => c.InstanceId == item.InstanceId), "the others stay");

            var (none, _, target) = Setup("B1:B1-151", "darkness", "darkness");
            Real(none, "p2", Item, "hand"); Ready(none);
            Attack(none, "darkness-claw");
            Assert.Equal(80, target.Damage); Assert.Equal(0, none.P2.Discard.Count);
        });

        // ------------------------------------------------------------------ Mega Altaria ex
        Test("QR decks 2: Swablu (B1-196) Sing puts the opponent's Active Pokemon to Sleep and does no damage", () =>
        {
            var (w, _, foe) = Setup("B1:B1-196", "colorless");
            w.Rng.Coins.Enqueue(false); // the Sleep check between the turns
            Attack(w, "sing");
            Assert.True(foe.StatusConditions.Contains(StatusCondition.Asleep)); Assert.Equal(0, foe.Damage);
        });

        Test("QR decks 2: Jirachi (B1-106) Star Drop does 30 to 1 of the opponent's Pokemon, Active or Benched", () =>
        {
            foreach (var benched in new[] { true, false })
            {
                var (w, _, foe) = Setup("B1:B1-106", "psychic");
                var target = benched ? w.P2.Bench[0] : foe;
                Attack(w, "star-drop"); Choose(w, target);
                Assert.Equal(30, target.Damage); Assert.Equal(30, foe.Damage + w.P2.Bench[0].Damage);
            }
        });

        Test("QR decks 2: Carbink (B1-119) Guard Press does 30, and Carbink takes 30 less from attacks during the opponent's next turn", () =>
        {
            var (w, me, _) = Setup("B1:B1-119", "psychic");
            w.P2.Active = null; var hitter = Real(w, "p2", "t:Hitter", "active");
            Ready(w);
            Attack(w, "guard-press");
            Assert.Equal(30, hitter.Damage);
            Attack(w, "h50", "p2");
            Assert.Equal(20, me.Damage, "50 - 30");
        });

        Test("QR decks 2: Tapu Lele (A3-084) Energy Arrow does 20 to 1 of the opponent's Pokemon for each Energy on THAT Pokemon", () =>
        {
            foreach (var (benched, own, other) in new[] { (true, 3, 1), (true, 0, 4), (false, 2, 5), (false, 0, 2) })
            {
                var (w, _, foe) = Setup("A3:A3-084", "psychic");
                var bench = w.P2.Bench[0]; var (target, untouched) = benched ? (bench, foe) : (foe, bench);
                for (int i = 0; i < own; i++) target.AttachedEnergy.Add(i == 0 ? "fire" : "water");
                for (int i = 0; i < other; i++) untouched.AttachedEnergy.Add("grass");
                Ready(w);
                Attack(w, "energy-arrow"); Choose(w, target);
                Assert.Equal(20 * own, target.Damage, $"{own} Energy on the {(benched ? "Benched" : "Active")} Pokemon chosen, {other} on the other");
                Assert.Equal(0, untouched.Damage);
            }
        });

        Test("QR decks 2: Tapu Lele (A3-084) Energy Arrow: a bonus and Weakness are added once to an Active target with Energy, and nothing is added when it has none", () =>
        {
            foreach (var (energy, damage) in new[] { (2, 60), (0, 0) })
            {
                var w = NewWorld(db => db.Add(new CardDefinition
                {
                    Id = "WeakToPsychic", Name = "WeakToPsychic", CardType = CardType.Pokemon,
                    Pokemon = new PokemonDefinition { Hp = 200, Stage = PokemonStage.Basic, Types = new() { "fire" }, Weakness = "psychic" },
                }));
                Real(w, "p1", "A3:A3-084", "active", "psychic"); var foe = Real(w, "p2", "t:WeakToPsychic", "active", Enumerable.Repeat("fire", energy).ToArray());
                for (int i = 0; i < 2; i++) { Real(w, "p1", "t:Fire", "deck"); Real(w, "p2", "t:Fire", "deck"); }
                Ready(w);
                Attack(w, "energy-arrow"); Settle(w);
                Assert.Equal(damage, foe.Damage, $"{energy} Energy: {energy} x 20{(energy > 0 ? " + 20 for Weakness" : "")}");
            }
        });

        Test("QR decks 2: Mega Altaria ex (B1-102) Mega Harmony does 40 and 30 more for each of your Benched Pokemon", () =>
        {
            foreach (var bench in new[] { 0, 1, 3 })
            {
                var (w, _, foe) = Setup("B1:B1-102", "psychic", "psychic");
                w.P1.Bench.Clear(); for (int i = 0; i < bench; i++) Real(w, "p1", Dummy, "bench");
                Real(w, "p2", Dummy, "bench");
                Ready(w);
                Attack(w, "mega-harmony");
                Assert.Equal(40 + 30 * bench, foe.Damage, $"{bench} on the Bench");
            }
        });

        // ------------------------------------------------------------------ Mega Blaziken ex
        Test("QR decks 2: Entei ex (A4a-010) Legendary Pulse draws a card at the end of your turn while Active, not from the Bench and not at the end of the opponent's turn", () =>
        {
            foreach (var active in new[] { true, false })
            {
                var (w, _, _) = Setup(active ? "A4a:A4a-010" : Dummy);
                if (!active) { Real(w, "p1", "A4a:A4a-010", "bench"); Ready(w); }
                w.Engine.Act(new EndTurnAction("p1"));
                Assert.Equal(active ? 1 : 0, w.P1.Hand.Count, active ? "Active" : "Benched");
                if (!active) continue;
                w.S.ActivePlayerId = "p2"; w.S.Phase = TurnPhase.Action;
                w.Engine.Act(new EndTurnAction("p2"));
                Assert.Equal(2, w.P1.Hand.Count, "only the ordinary draw of your next turn is added: the end of the opponent's turn draws nothing");
            }
        });

        Test("QR decks 2: Mega Blaziken ex (B1-036) Mega Burning does 120, discards one [R] Energy from itself and Burns the opponent's Active", () =>
        {
            var (w, me, foe) = Setup("B1:B1-036", "fire", "water", "fire");
            w.Rng.Coins.Enqueue(false); // the Burn check between the turns
            Attack(w, "mega-burning"); Settle(w);
            Assert.Equal("water,fire", string.Join(",", me.AttachedEnergy.OrderByDescending(e => e)), "one [R] discarded, the [W] stays");
            Assert.True(foe.StatusConditions.Contains(StatusCondition.Burned));
            Assert.Equal(140, foe.Damage, "120, and 20 from the Burn at the end of the turn");
        });

        // ------------------------------------------------------------------ Mega Gyarados ex
        Test("QR decks 2: Magikarp (B1-050) Waterfall Evolution evolves it with a random card from the deck that evolves from it, and does nothing when there is none", () =>
        {
            var (w, me, foe) = Setup("B1:B1-050", "water", "water", "colorless");
            Real(w, "p1", "B1:B1-052", "deck"); Real(w, "p1", "B1:B1-069", "deck");
            Ready(w);
            Attack(w, "waterfall-evolution"); Settle(w);
            Assert.Equal("Mega Gyarados ex", w.Db.Get(me.DefinitionKey).Name);
            Assert.Equal(3, me.AttachedEnergy.Count, "its Energy stays on it"); Assert.Equal(0, foe.Damage);

            var (none, karp, _) = Setup("B1:B1-050", "water", "water", "colorless");
            Attack(none, "waterfall-evolution"); Settle(none);
            Assert.Equal("Magikarp", none.Db.Get(karp.DefinitionKey).Name);
        });

        Test("QR decks 2: Mega Gyarados ex (B1-052) Mega Blaster does 140 and discards the top 3 cards of the opponent's deck, or as many as there are", () =>
        {
            foreach (var deck in new[] { 5, 2 })
            {
                var (w, _, foe) = Setup("B1:B1-052", "water", "water", "water", "colorless");
                w.P2.Deck.Clear(); for (int i = 0; i < deck; i++) Real(w, "p2", Dummy, "deck");
                Ready(w);
                var milled = w.P2.Deck.Take(3).Select(c => c.InstanceId).ToList();
                Attack(w, "mega-blaster");
                Assert.Equal(140, foe.Damage);
                Assert.True(milled.All(id => w.P2.Discard.Any(c => c.InstanceId == id)), "the top cards are in the discard pile");
                Assert.Equal(Math.Min(3, deck), w.P2.Discard.Count);
            }
        });

        Test("QR decks 2: Jellicent (B1-069) Bouncy Body: damaged by an attack in the Active Spot, its player chooses a Benched Pokemon for a [W] Energy, then the opponent's turn ends as usual", () =>
        {
            var (w, me, _) = Setup("B1:B1-069");
            var target = Real(w, "p1", "t:Small", "bench");
            w.P2.Active = null; Real(w, "p2", "t:Hitter", "active");
            Ready(w, "p2");
            Attack(w, "h50", "p2");
            Assert.Equal(50, me.Damage);
            Assert.Equal("p1", w.S.PendingChoice?.PlayerId, "Jellicent's player is asked, in the opponent's turn");
            Assert.False(Offered(w, me), "Jellicent itself is not Benched");
            Assert.Equal("p2", w.S.ActivePlayerId, "the turn waits for the answer");
            Choose(w, target);
            Assert.Equal("water", Energy(target)); Assert.Equal(0, w.P1.Bench[0].AttachedEnergy.Count);
            Assert.Equal("p1", w.S.ActivePlayerId, "then the attack ends the turn");
            Assert.Equal(null, w.S.PendingChoice);
        });

        Test("QR decks 2: Jellicent (B1-069) Bouncy Body still answers when the attack Knocks Jellicent Out: the Energy first, then the point and the promotion", () =>
        {
            var (w, me, _) = Setup("B1:B1-069");
            var target = Real(w, "p1", "t:Small", "bench"); me.Damage = 100;
            w.P2.Active = null; Real(w, "p2", "t:Hitter", "active");
            Ready(w, "p2");
            Attack(w, "h50", "p2");
            Assert.Equal(0, w.P2.Points, "no point before the answer");
            Assert.Equal(me, w.P1.Active, "Jellicent is still in play");
            Choose(w, target);
            Assert.Equal("water", Energy(target));
            Assert.Equal(1, w.P2.Points, "then the Knockout");
            Assert.True(Offered(w, target), "and a new Active Pokemon is chosen");
            Choose(w, target);
            Assert.Equal(target, w.P1.Active); Assert.Equal(null, w.S.PendingChoice);
            Assert.Equal("p1", w.S.ActivePlayerId, "the turn passes on");
        });

        Test("QR decks 2: Jellicent (B1-069) Bouncy Body does nothing with no Bench, on the Bench, for damage that is not an attack's, or for an attack that does no damage", () =>
        {
            var (w, me, _) = Setup("B1:B1-069");
            w.P1.Bench.Clear(); w.P2.Active = null; Real(w, "p2", "t:Hitter", "active");
            Ready(w, "p2");
            Attack(w, "h50", "p2");
            Assert.Equal(null, w.S.PendingChoice, "no Bench: nothing to ask"); Assert.Equal(50, me.Damage); Assert.Equal(0, me.AttachedEnergy.Count);

            var (b, _, _) = Setup(Dummy);
            var benched = Real(b, "p1", "B1:B1-069", "bench"); b.P2.Active = null; Real(b, "p2", "B1:B1-106", "active", "psychic");
            Ready(b, "p2");
            Attack(b, "star-drop", "p2"); Choose(b, benched);
            Assert.Equal(30, benched.Damage); Assert.Equal(null, b.S.PendingChoice, "a Benched Jellicent does not answer");
            Assert.Equal(0, b.P1.Bench.Sum(p => p.AttachedEnergy.Count));

            var (s, jelly, _) = Setup("B1:B1-069");
            s.P2.Active = null; Real(s, "p2", "B1:B1-196", "active", "colorless"); // Swablu's Sing: Asleep, no damage
            Ready(s, "p2");
            Attack(s, "sing", "p2");
            Assert.Equal(null, s.S.PendingChoice, "not damaged"); Assert.Equal(0, s.P1.Bench[0].AttachedEnergy.Count);

            var (p, poisoned, _) = Setup("B1:B1-069");
            poisoned.StatusConditions.Add(StatusCondition.Poisoned);
            Ready(p);
            p.Engine.Act(new EndTurnAction("p1"));
            Assert.Equal(10, poisoned.Damage, "Poison"); Assert.Equal(null, p.S.PendingChoice, "is not an attack");
        });

        // ------------------------------------------------------------------ Mega Pinsir ex
        Test("QR decks 2: Lilligant (B1-018) Toughness Aroma gives each of your [G] Pokemon +20 HP, not other types and not the opponent's", () =>
        {
            var (w, _, _) = Setup("t:Grassy");
            w.P2.Active = null; Real(w, "p2", "t:Hitter", "active"); Real(w, "p1", "B1:B1-018", "bench");
            Ready(w, "p2");
            Attack(w, "h100", "p2");
            Assert.Equal("Grassy", w.Db.Get(w.P1.Active!.DefinitionKey).Name, "100 HP + 20: survives 100 damage"); Assert.Equal(0, w.P2.Points);

            var (without, _, _) = Setup("t:Grassy");
            without.P2.Active = null; Real(without, "p2", "t:Hitter", "active"); Real(without, "p2", "B1:B1-018", "bench");
            Ready(without, "p2");
            Attack(without, "h100", "p2");
            Assert.Equal(1, without.P2.Points, "the opponent's Lilligant is no help");

            var (other, _, _) = Setup("t:Fighter");
            other.P2.Active = null; Real(other, "p2", "t:Hitter", "active"); Real(other, "p1", "B1:B1-018", "bench");
            Ready(other, "p2");
            Attack(other, "h100", "p2");
            Assert.Equal(1, other.P2.Points, "a [F] Pokemon gets none");
        });

        Test("QR decks 2: Lilligant (B1-018) leaves play and takes its +20 HP with it: a [G] Pokemon the bonus was keeping in play is Knocked Out, and is never offered as the new Active", () =>
        {
            // Knocked Out in the Active Spot, by an attack.
            var (w, lilligant, _) = Setup("B1:B1-018");
            w.P2.Active = null; Real(w, "p2", "t:Hitter", "active");
            var kept = Real(w, "p1", "t:Grassy", "bench"); var healthy = Real(w, "p1", "t:Grassy", "bench");
            kept.Damage = 110; healthy.Damage = 90;
            Ready(w, "p2");
            Attack(w, "h100", "p2");
            Assert.True(!w.P1.Bench.Contains(kept), "110 damage on 100 HP"); Assert.True(w.P1.Discard.Any(c => c.InstanceId == kept.InstanceId), "it is in the discard pile");
            Assert.Equal(2, w.P2.Points, "one point for each");
            Assert.True(Offered(w, healthy) && !Offered(w, kept), "only what is still on the Bench can be promoted");
            Choose(w, healthy);
            Assert.Equal(0, w.Engine.CheckInvariants().Count, string.Join(" | ", w.Engine.CheckInvariants()));

            // Knocked Out on the Bench, while the bonus keeps the Active Pokemon in play: that one goes too, and its owner promotes.
            var (b, active, _) = Setup("t:Grassy");
            active.Damage = 110;
            var benched = Real(b, "p1", "B1:B1-018", "bench"); benched.Damage = 100; // 80 HP + 20
            var second = Real(b, "p1", "B1:B1-018", "bench");
            Ready(b);
            ((IEffectHost)b.Engine).RecheckAllKnockouts();
            Assert.True(b.P1.Active == active && b.P1.Bench.Contains(benched), "a second Lilligant: +40 HP, everything stands");
            ((IEffectHost)b.Engine).ReturnPokemonFromBoard("p1", second.InstanceId, toDeck: false); // back to the hand: the first Lilligant now has 80 HP + 20 and 100 damage
            Assert.True(!b.P1.Bench.Contains(benched), "the other Lilligant is Knocked Out"); Assert.True(b.P1.Active != active, "and then the Active Pokemon");
            Assert.Equal(2, b.P2.Points);
            Settle(b);
            Assert.Equal(0, b.Engine.CheckInvariants().Count, string.Join(" | ", b.Engine.CheckInvariants()));
        });

        Test("QR decks 2: Mega Pinsir ex (B1-002) Critical Scissors does 80, or 150 on heads", () =>
        {
            foreach (var (heads, damage) in new[] { (true, 150), (false, 80) })
            {
                var (w, _, foe) = Setup("B1:B1-002", "grass", "grass", "colorless");
                w.Rng.Coins.Enqueue(heads);
                Attack(w, "critical-scissors");
                Assert.Equal(damage, foe.Damage);
            }
        });

        // ------------------------------------------------------------------ Melmetal ex
        Test("QR decks 2: Dialga ex (A2-119) Metallic Turbo does 30 and attaches 2 [M] Energy from the Energy Zone to 1 Benched Pokemon", () =>
        {
            var (w, me, foe) = Setup("A2:A2-119", "metal", "metal");
            var target = Real(w, "p1", Dummy, "bench");
            Ready(w);
            Attack(w, "metallic-turbo");
            Assert.False(Offered(w, me), "not Dialga ex itself");
            Choose(w, target);
            Assert.Equal(30, foe.Damage); Assert.Equal("metal,metal", Energy(target)); Assert.Equal(0, w.P1.Bench[0].AttachedEnergy.Count, "both on the one chosen");
        });

        Test("QR decks 2: Melmetal ex (B1-174) Metal Arms does 100, or 150 with a Pokemon Tool attached", () =>
        {
            foreach (var tool in new[] { true, false })
            {
                var (w, me, foe) = Setup("B1:B1-174", "metal", "metal", "metal", "colorless");
                if (tool) { var t = Real(w, "p1", Tool, "hand"); Ready(w); w.Engine.Act(new PlayTrainerAction("p1", t.InstanceId)); if (w.S.PendingChoice != null) Choose(w, me); }
                Attack(w, "metal-arms");
                Assert.Equal(tool ? 150 : 100, foe.Damage);
            }
        });

        // ------------------------------------------------------------------ two released cards corrected with this round
        Test("QR decks 2: Suicune ex (A4a-020) Legendary Pulse draws at the end of your turn only, not the opponent's", () =>
        {
            var (w, _, _) = Setup("A4a:A4a-020");
            w.Engine.Act(new EndTurnAction("p1"));
            Assert.Equal(1, w.P1.Hand.Count, "the end of your turn");
            w.Engine.Act(new EndTurnAction("p2"));
            Assert.Equal(2, w.P1.Hand.Count, "then only the ordinary draw of your next turn");
        });

        Test("QR decks 2: Zeraora (A3a-021) gets its [L] Energy once, at the end of your first turn, whether you go first or second", () =>
        {
            foreach (var goesFirst in new[] { true, false })
            {
                var (w, me, _) = Setup("A3a:A3a-021");
                w.S.TurnNumber = 1; w.P1.TurnsTaken = goesFirst ? 1 : 0; w.P2.TurnsTaken = goesFirst ? 0 : 1;
                Ready(w, goesFirst ? "p1" : "p2");
                if (!goesFirst) { w.Engine.Act(new EndTurnAction("p2")); Assert.Equal(0, me.AttachedEnergy.Count, "not at the end of the opponent's turn"); }
                w.Engine.Act(new EndTurnAction("p1"));
                Assert.Equal("lightning", Energy(me), "the end of your first turn");
                w.Engine.Act(new EndTurnAction("p2")); w.Engine.Act(new EndTurnAction("p1"));
                Assert.Equal("lightning", Energy(me), "never a second one");
            }
        });

        // ------------------------------------------------------------------ evolution lines and points
        Test("QR decks 2: the evolution lines, HP, Weakness, retreat and points are the printed ones", () =>
        {
            foreach (var (key, name, from, hp, weakness, retreat, points) in new (string, string, string?, int, string?, int, int)[]
            {
                ("P-B:P-B-084", "Skitty", null, 60, "fighting", 1, 1), ("B1:B1-194", "Delcatty", "Skitty", 80, "fighting", 1, 1),
                ("B2:B2-111", "Galarian Perrserker", "Galarian Meowth", 100, "fire", 2, 1), ("B4:B4-080", "Hariyama", "Makuhita", 120, "psychic", 3, 1),
                ("A4a:A4a-023", "Mantyke", null, 30, null, 0, 1), ("A2:A2-092", "Lucario", "Riolu", 100, "psychic", 2, 1), ("A4:A4-100", "Donphan ex", "Phanpy", 160, "grass", 3, 2),
                ("B1:B1-081", "Jolteon ex", "Eevee", 140, "fighting", 1, 2), ("B1:B1-157", "Hydreigon", "Zweilous", 150, "grass", 2, 1), ("B1:B1-151", "Mega Absol ex", null, 170, "grass", 1, 3),
                ("B1:B1-102", "Mega Altaria ex", "Swablu", 190, "metal", 1, 3), ("B1:B1-036", "Mega Blaziken ex", "Combusken", 210, "water", 1, 3),
                ("B1:B1-052", "Mega Gyarados ex", "Magikarp", 210, "lightning", 3, 3), ("B1:B1-069", "Jellicent", "Frillish", 120, "lightning", 2, 1),
                ("B1:B1-018", "Lilligant", "Petilil", 80, "fire", 1, 1), ("A2a:A2a-010", "Leafeon ex", "Eevee", 140, "fire", 1, 2), ("B1:B1-002", "Mega Pinsir ex", null, 170, "fire", 2, 3),
                ("A2:A2-119", "Dialga ex", null, 150, "fire", 2, 2), ("B1:B1-174", "Melmetal ex", "Meltan", 170, "fire", 3, 2), ("A4a:A4a-010", "Entei ex", null, 140, "water", 2, 2),
            })
            {
                var card = TestData.All.Get(key); var mon = card.Pokemon!;
                Assert.Equal(name, card.Name); Assert.Equal(from, mon.EvolvesFrom, name); Assert.Equal(hp, mon.Hp, name); Assert.Equal(weakness, mon.Weakness, name);
                Assert.Equal(retreat, mon.RetreatCost, name); Assert.Equal(points, mon.KnockoutPoints ?? 1, name);
            }
        });
    }
}
