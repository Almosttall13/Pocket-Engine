using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// The cards written for Legend of the Silver Ocean (C2) and its promos, played as the REAL files in data/cards/review-needed (docs/cards/coverage/c2-release-audit.md).
/// One test per family of mechanics, naming the cards it covers (the review gate looks for a test file that names a card before it will promote it).
/// Foe is "Dummy": 2000 HP, no weakness, so printed numbers read straight off. The owner's decisions D1 to D9 of the audit each have a test here.
/// </summary>
public static class C2CardPlayTests
{
    private static string C2(int n) => $"C2:C2-{n:000}";
    private static string PC(int n) => $"P-C:P-C-{n:000}";

    private static World Table() => NewWorld(db =>
    {
        db.Add(World.Mon("Dummy", "colorless", 2000));
        db.Add(World.Mon("Hitter", "fire", 500, new() { Hit("h110", 110), Hit("h120", 120), Hit("h100", 100) }));
        db.Add(new CardDefinition
        {
            Id = "FireWeakWall", Name = "FireWeakWall", CardType = CardType.Pokemon,
            Pokemon = new PokemonDefinition { Hp = 500, Stage = PokemonStage.Basic, Types = new() { "water" }, Weakness = "fire" },
        });
    });

    /// <summary>p1's Active is `key` with `energy`, p2's Active a Dummy, a Dummy on each Bench and a few cards in each deck; p1 to act. Returns the world, p1's Active and p2's Active.</summary>
    private static (World w, CardInstance me, CardInstance foe) Setup(string key, params string[] energy)
    {
        var w = Table();
        var me = Real(w, "p1", key, "active", energy);
        var foe = Real(w, "p2", "t:Dummy", "active");
        Real(w, "p1", "t:Dummy", "bench"); Real(w, "p2", "t:Dummy", "bench");
        for (int i = 0; i < 4; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
        Ready(w);
        return (w, me, foe);
    }
    private static void Ready(World w, string player = "p1") { w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = player; w.S.Phase = TurnPhase.Action; }
    private static void Attack(World w, string id, string player = "p1", ChoiceData? choice = null) { w.S.ActivePlayerId = player; w.S.Phase = TurnPhase.Action; w.Engine.Act(new AttackAction(player, id, choice)); }
    /// <summary>p1 attacks; attacking ends the turn, so the turn number is put back afterwards (the caller moves it on by hand).</summary>
    private static void AttackStay(World w, string id) { var turn = w.S.TurnNumber; Attack(w, id); w.S.TurnNumber = turn; }
    private static CardInstance Tool(World w, CardInstance on, string key)
    {
        var t = new CardInstance(w.Db.Get(key).Key, on.OwnerId);
        on.AttachedTools.Add(new CardRef(t.InstanceId, t.DefinitionKey));
        return t;
    }
    private static void Stadium(World w, string key, string owner = "p1") =>
        w.S.StadiumInPlay = new StadiumInPlay { InstanceId = "c2-stadium", OwnerId = owner, DefinitionKey = w.Db.Get(key).Key };
    private static bool CanPlay(World w, CardInstance card, string player = "p1") =>
        w.Engine.GenerateLegalActions(player).OfType<PlayTrainerAction>().Any(a => a.HandCardInstanceId == card.InstanceId);
    private static void Settle(World w) { for (int i = 0; i < 20 && w.S.PendingChoice != null; i++) w.Engine.Act(w.Engine.GenerateLegalActions(w.S.PendingChoice!.PlayerId).OfType<SubmitChoiceAction>().First()); }

    public static void RegisterAll()
    {
        // A3B-036 Milcery comes in with the C2 promos: P-C-011 Alcremie counts Sweets Relay uses, and Milcery is both what it evolves from and the Sweets Relay card it needs.
        Test("C2 Milcery (A3B-036, for P-C-011 Alcremie): Sweets Relay does 20 more only if Sweets Relay was used on your last turn; Alcremie counts every use", () =>
        {
            var (w, me, foe) = Setup("A3B:A3B-036", "colorless");
            AttackStay(w, "sweets-relay");
            Assert.Equal(10, foe.Damage, "no Sweets Relay last turn: 10");
            Assert.Equal(1, w.S.Player("p1").AttackUseTurns["sweets relay"].Count, "the use is recorded by name, for Alcremie's count");
            w.S.TurnNumber += 2; // your next turn
            AttackStay(w, "sweets-relay");
            Assert.Equal(10 + 30, foe.Damage, "Sweets Relay on your last turn: 10 + 20");

            var (w2, _, foe2) = Setup(PC(11), "colorless");
            w2.S.Player("p1").AttackUseTurns["sweets relay"] = new List<int> { 1, 3, 5 };
            Attack(w2, "sweets-overload");
            Assert.Equal(120, foe2.Damage, "P-C-011 Alcremie: 40 for each of 3 uses");
        });

        // G2: a card-type filter on a hand or discard count.
        Test("C2 Polteageist (C2-049) counts only the Trainer cards in the opponent's hand; Rotom (C2-033) and Rotom ex (B4-055) only the Item cards in your discard pile", () =>
        {
            var (w, _, foe) = Setup(C2(49), "psychic");
            Real(w, "p2", C2(85), "hand"); Real(w, "p2", C2(83), "hand"); Real(w, "p2", C2(84), "hand"); Real(w, "p2", C2(1), "hand");
            Ready(w);
            Attack(w, "poltergeist");
            Assert.Equal(120, foe.Damage, "3 Trainer cards (a Supporter, an Item, a Tool), not the Pokemon: 3 x 40");

            foreach (var (key, printed) in new[] { (C2(33), 10), ("B4:B4-055", 30) })
            {
                var (w2, _, foe2) = Setup(key, "lightning", "lightning");
                Real(w2, "p1", C2(83), "discard"); Real(w2, "p1", C2(83), "discard"); Real(w2, "p1", C2(85), "discard"); Real(w2, "p1", C2(1), "discard");
                Ready(w2);
                Attack(w2, "junk-spark");
                Assert.Equal(printed + 20, foe2.Damage, $"{key}: 2 Item cards (Silver Feather), not the Supporter or the Pokemon: +20");
            }
        });

        // G1 and D7: Giant Bomb counts the damage actually taken, after Weakness; it leaves at the end of the opponent's turn.
        Test("C2 Giant Bomb (C2-084): 80 back at an attacker that did 120 or more after Weakness, nothing under 120; discarded at the end of the opponent's turn, not its owner's", () =>
        {
            foreach (var (attack, wall, back) in new[] { ("h110", "t:Dummy", 0), ("h120", "t:Dummy", 80), ("h100", "t:FireWeakWall", 80) })
            {
                var w = Table();
                var hitter = Real(w, "p1", "t:Hitter", "active");
                var holder = Real(w, "p2", wall, "active");
                Real(w, "p1", "t:Dummy", "bench"); Real(w, "p2", "t:Dummy", "bench");
                for (int i = 0; i < 4; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
                Tool(w, holder, C2(84));
                Ready(w);
                Attack(w, attack);
                Assert.Equal(back, hitter.Damage, $"{attack} on {wall}: {(back > 0 ? "120 or more taken" : "under 120")}");
                Assert.Equal(0, holder.AttachedTools.Count, "the end of the holder's opponent's turn discards it");
            }

            var (w2, _, _) = Setup("t:Dummy");
            var mine = w2.S.Player("p1").Active!;
            Tool(w2, mine, C2(84));
            Ready(w2);
            w2.Engine.Act(new EndTurnAction("p1"));
            Assert.Equal(1, mine.AttachedTools.Count, "the end of its owner's own turn does not");
        });

        // G3 and D3: Sunken Temple protects both Benches from the opponent's attacks and Abilities. Venomoth (C2-005, and P-C-014) is the Ability it meets in this set.
        Test("C2 Sunken Temple (C2-088) stops Venomoth's Stinging Scales and Dragapult's Dragon Darts on Benched Pokemon, both sides; Venomoth hits each damaged Pokemon without it", () =>
        {
            foreach (var temple in new[] { false, true })
            foreach (var venomoth in new[] { C2(5), PC(14) })
            {
                var (w, me, foe) = Setup(venomoth);
                var bench = w.S.Player("p2").Bench[0];
                var clean = Real(w, "p2", "t:Dummy", "bench");
                foe.Damage = 10; bench.Damage = 10;
                if (temple) Stadium(w, C2(88), "p2");
                Ready(w);
                w.Engine.Act(new UseAbilityAction("p1", me.InstanceId, "stinging-scales"));
                Assert.Equal(20, foe.Damage, "the damaged Active takes 10 either way");
                Assert.Equal(temple ? 10 : 20, bench.Damage, temple ? "Sunken Temple: the damaged Benched Pokemon takes nothing" : "each damaged Pokemon, Benched too");
                Assert.Equal(0, clean.Damage, "a Pokemon with no damage is not hit");
            }

            foreach (var temple in new[] { false, true })
            {
                var (w, _, foe) = Setup(C2(75), "fire", "psychic", "colorless");
                var bench = w.S.Player("p2").Bench[0];
                if (temple) Stadium(w, C2(88));
                Ready(w);
                Attack(w, "dragon-darts");
                if (w.S.PendingChoice != null) w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstances(w.S.PendingChoice.ContextId, new[] { foe.InstanceId, bench.InstanceId })));
                Assert.Equal(60, foe.Damage, "the Active is not protected");
                Assert.Equal(temple ? 0 : 60, bench.Damage, temple ? "the Benched Pokemon is" : "60 to the Benched one");
            }
        });

        Test("C2 Venomoth (C2-005, P-C-014) Stinging Scales cannot be used, or used up, while none of the opponent's Pokemon has damage on it; with damage anywhere it can, once a turn", () =>
        {
            foreach (var key in new[] { C2(5), PC(14) })
            {
                var (w, me, foe) = Setup(key);
                var use = new UseAbilityAction("p1", me.InstanceId, "stinging-scales");
                me.Damage = 10; Ready(w);
                Assert.False(w.Engine.WouldAdmit(use, out _), "only its own side has damage");
                Assert.False(w.Engine.GenerateLegalActions("p1").OfType<UseAbilityAction>().Any(), "so it is not offered");
                var bench = w.S.Player("p2").Bench[0];
                bench.Damage = 10; Ready(w);
                w.Engine.Act(use);
                Assert.Equal(20, bench.Damage, "a damaged Benched Pokemon is enough"); Assert.Equal(0, foe.Damage);
                Assert.False(w.Engine.WouldAdmit(use, out _), "once a turn");
            }
        });

        // Review: Sunken Temple, whoever's Stadium it is, covers BOTH Benches against the other player's attacks and Abilities; never an Active, and never a player's own attack.
        Test("C2 Sunken Temple (C2-088): both players' Benches are safe from the other player's attacks and Abilities, Actives are not, and your own attack still hits your own Bench", () =>
        {
            // A table with `attacker` to act: its Active is `key`, each side has a Dummy Active (the defender's) or `key` (the attacker's) and one Benched Dummy; Sunken Temple belongs to `owner`.
            (World w, CardInstance atk, CardInstance defActive, CardInstance defBench, CardInstance ownBench) Duel(string key, string attacker, string owner, params string[] energy)
            {
                var w = Table();
                string defender = attacker == "p1" ? "p2" : "p1";
                var atk = Real(w, attacker, key, "active", energy);
                var defActive = Real(w, defender, "t:Dummy", "active");
                var ownBench = Real(w, attacker, "t:Dummy", "bench");
                var defBench = Real(w, defender, "t:Dummy", "bench");
                for (int i = 0; i < 4; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
                Stadium(w, C2(88), owner);
                Ready(w, attacker);
                return (w, atk, defActive, defBench, ownBench);
            }

            foreach (var attacker in new[] { "p1", "p2" })
            foreach (var owner in new[] { "p1", "p2" })
            {
                string where = $"{attacker} attacks, Sunken Temple is {owner}'s";

                // An attack: Dragapult's Dragon Darts, 60 to the Active and 60 to the Benched Pokemon.
                var (w, _, defActive, defBench, _) = Duel(C2(75), attacker, owner, "fire", "psychic", "colorless");
                Attack(w, "dragon-darts", attacker);
                if (w.S.PendingChoice != null) w.Engine.Act(new SubmitChoiceAction(attacker, ChoiceResponse.ForInstances(w.S.PendingChoice.ContextId, new[] { defActive.InstanceId, defBench.InstanceId })));
                Assert.Equal(60, defActive.Damage, where + ": the Active is not protected");
                Assert.Equal(0, defBench.Damage, where + ": the Benched Pokemon takes nothing from the attack");

                // An Ability: Venomoth's Stinging Scales, 10 to each of the other side's damaged Pokemon.
                var (w2, venomoth, active2, bench2, _) = Duel(C2(5), attacker, owner);
                active2.Damage = 10; bench2.Damage = 10;
                w2.Engine.Act(new UseAbilityAction(attacker, venomoth.InstanceId, "stinging-scales"));
                Assert.Equal(20, active2.Damage, where + ": the Active takes the Ability's 10");
                Assert.Equal(10, bench2.Damage, where + ": the Benched Pokemon takes nothing from the Ability");
            }

            // "By the opponent's attacks": Zapdos's Raging Thunder still does its 30 to one of your own Benched Pokemon.
            foreach (var owner in new[] { "p1", "p2" })
            {
                var (w, _, defActive, defBench, ownBench) = Duel("A1:A1-103", "p1", owner, "lightning", "lightning", "colorless");
                Attack(w, "raging-thunder");
                Settle(w);
                Assert.Equal(100, defActive.Damage, "Raging Thunder's 100 to the opponent's Active");
                Assert.Equal(30, ownBench.Damage, $"Sunken Temple is {owner}'s: your own attack still hits your own Bench");
                Assert.Equal(0, defBench.Damage, "the opponent's Bench is not touched");
            }
        });

        // The printed texts put no condition on using the attack: with nobody to choose on your own Bench it still does its damage, and the rest does nothing.
        foreach (var (key, attack, damage, energy, benched) in new[]
        {
            ("C2:C2-029", "volt-switch", 20, new[] { "lightning" }, "Grass"), // a Benched Pokemon, but not a [L] one
            ("C2:C2-029", "volt-switch", 20, new[] { "lightning" }, null),
            ("C2:C2-025", "bratty-bubble", 40, new[] { "water" }, null),
            ("A1:A1-103", "raging-thunder", 100, new[] { "lightning", "lightning", "colorless" }, null),
        })
            Test($"{key} {attack} can be used with {(benched == null ? "an empty Bench" : "no Benched Pokemon it can choose")}: {damage} damage, and nothing else", () =>
            {
                var w = NewWorld();
                var me = Real(w, "p1", key, "active", energy); if (benched != null) w.Put("p1", benched, "bench");
                var foe = w.Put("p2", "Big", "active"); Ready(w);
                Attack(w, attack); Settle(w);
                Assert.Equal(damage, foe.Damage, "damage");
                Assert.Equal(me.InstanceId, w.P1.Active!.InstanceId, "still Active");
                Check.Seq(energy, me.AttachedEnergy);
                foreach (var b in w.P1.Bench) { Assert.Equal(0, b.Damage); Assert.Equal(0, b.AttachedEnergy.Count); }
            });

        // G4 and D5: Noxious Acid's 30 Poison, and each Nihilego adds +10.
        Test("C2 promo Mega Victreebel ex (P-C-017): its Poison does 30 at the Checkup, 40 with one Nihilego and 50 with two; Poison from another card is back to 10", () =>
        {
            foreach (var nihilegos in new[] { 0, 1, 2 })
            {
                var (w, _, foe) = Setup(PC(17), "grass", "grass");
                for (int i = 0; i < nihilegos; i++) Real(w, "p1", "Nihilego", "bench");
                Ready(w);
                Attack(w, "noxious-acid");
                Assert.Equal(80 + 30 + 10 * nihilegos, foe.Damage, $"80, then Poison 30 + {10 * nihilegos} at the Checkup that ends the turn");
                Assert.Equal(30, foe.PoisonDamage, "kept on the Pokemon");
            }
            // Review fix: the 30 goes with the Poison. Poisoned by Noxious Acid, cured with Full Heal, then Poisoned again by an ordinary attack: 10 at the Checkup, not 30.
            var (w2, _, foe2) = Setup(PC(17), "grass", "grass");
            var fullHeal = Real(w2, "p2", "C1:C1-122", "hand");
            Ready(w2);
            Attack(w2, "noxious-acid");
            Assert.Equal(80 + 30, foe2.Damage, "Noxious Acid, then its own 30 at the Checkup");
            Assert.Equal("p2", w2.S.ActivePlayerId, "the opponent's turn");
            w2.Engine.Act(new PlayTrainerAction("p2", fullHeal.InstanceId));
            Settle(w2);
            Assert.False(foe2.StatusConditions.Contains(StatusCondition.Poisoned), "Full Heal cures the Poison");
            Assert.Equal(0, foe2.PoisonDamage, "and its 30 goes with it");
            w2.Engine.Act(new EndTurnAction("p2"));
            Assert.Equal(80 + 30, foe2.Damage, "no Poison at this Checkup");
            w2.S.Player("p1").Active = Real(w2, "p1", C2(67), "active", "darkness"); // Skrelp steps in for p1's next attack
            Ready(w2);
            Attack(w2, "spit-poison");
            Assert.True(foe2.StatusConditions.Contains(StatusCondition.Poisoned), "Poisoned again, by Skrelp's Spit Poison");
            Assert.Equal(80 + 30 + 10, foe2.Damage, "the ordinary 10 at the Checkup, not 30");
        });

        // D1: Jirachi's Doom Desire Knocks Out the Defending Pokemon only if it is still in the Active Spot at the end of the opponent's next turn.
        Test("C2 Jirachi (C2-072) Doom Desire: the Defending Pokemon is Knocked Out at the end of the opponent's turn if it is still Active, not if it retreated", () =>
        {
            foreach (var retreat in new[] { false, true })
            {
                var (w, me, foe) = Setup(C2(72), "metal", "colorless");
                Attack(w, "doom-desire");
                Assert.Equal(0, me.AttachedEnergy.Count, "all Energy discarded");
                Assert.Equal(0, foe.Damage, "no damage now");
                Assert.Equal("p2", w.S.ActivePlayerId, "the opponent's turn");
                if (retreat) w.Engine.Act(new RetreatAction("p2", w.S.Player("p2").Bench[0].InstanceId));
                w.Engine.Act(new EndTurnAction("p2"));
                Settle(w);
                bool gone = !w.S.Player("p2").Bench.Contains(foe) && w.S.Player("p2").Active != foe;
                Assert.Equal(!retreat, gone, retreat ? "it retreated: not Knocked Out" : "still Active: Knocked Out");
                Assert.Equal(retreat ? 0 : 1, w.S.Player("p1").Points, "the point is Jirachi's player's");
            }
        });

        // D2: Machamp's Goal-Saving Chop blocks every point the opponent would score in their next turn.
        Test("C2 Machamp (C2-052) Goal-Saving Chop: the opponent gets no point for Knocking Out your Pokemon during their next turn", () =>
        {
            foreach (var chop in new[] { true, false })
            {
                var w = Table();
                var me = Real(w, "p1", C2(52), "active", "fighting", "fighting", "fighting", "colorless");
                Real(w, "p2", "t:Hitter", "active"); // 500 HP, so Goal-Saving Chop does not Knock it Out
                Real(w, "p1", "t:Dummy", "bench"); Real(w, "p2", "t:Dummy", "bench");
                for (int i = 0; i < 4; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
                me.Damage = 140;
                Ready(w);
                if (chop) Attack(w, "goal-saving-chop"); else w.Engine.Act(new EndTurnAction("p1"));
                Settle(w);
                Attack(w, "h110", "p2");
                Settle(w);
                Assert.True(w.S.Player("p1").Active != me, "Machamp was Knocked Out");
                Assert.Equal(chop ? 0 : 1, w.S.Player("p2").Points, chop ? "no point after Goal-Saving Chop" : "control: a point");
            }
        });

        Test("C2 Togekiss (C2-041) Cheering Tailwind: your Basic Pokemon's attacks do +30 to the opponent's Active; a Stage 1's do not, nor the opponent's", () =>
        {
            var (w, _, foe) = Setup("t:Striker");
            Real(w, "p1", C2(41), "bench");
            Ready(w);
            Attack(w, "hit");
            Assert.Equal(50 + 30, foe.Damage, "Basic Striker: +30");

            var (w2, _, foe2) = Setup(C2(2), "grass");
            Real(w2, "p1", C2(41), "bench");
            Ready(w2);
            Attack(w2, "slap");
            Assert.Equal(40, foe2.Damage, "Stage 1 Gloom: no bonus");
        });

        Test("C2 Claydol (C2-056) Seal in Clay: neither player can attach a Pokemon Tool from their hand; Tools already attached stay", () =>
        {
            foreach (var claydol in new[] { false, true })
            {
                var (w, me, _) = Setup("t:Dummy");
                var bomb = Real(w, "p1", C2(84), "hand");
                var attached = Tool(w, me, C2(84));
                if (claydol) Real(w, "p2", C2(56), "bench");
                Ready(w);
                Assert.Equal(!claydol, CanPlay(w, bomb), claydol ? "Claydol in play (the opponent's): no Tool" : "control: the Tool can be attached");
                Assert.True(me.AttachedTools.Any(t => t.InstanceId == attached.InstanceId), "the Tool already attached stays");
            }
        });

        Test("C2 Braixen (C2-013) Alluring Fireball: the chosen Benched Pokemon becomes Active and takes 40; with an empty Bench nothing happens", () =>
        {
            var (w, _, foe) = Setup(C2(13), "fire", "fire");
            var bench = w.S.Player("p2").Bench[0];
            Attack(w, "alluring-fireball");
            if (w.S.PendingChoice != null) w.Engine.Act(new SubmitChoiceAction("p1", ForInstance(w, bench)));
            Assert.Equal(bench, w.S.Player("p2").Active, "switched in");
            Assert.Equal(40, bench.Damage, "40 to the new Active");
            Assert.Equal(0, foe.Damage, "the old Active takes nothing");

            var (w2, _, foe2) = Setup(C2(13), "fire", "fire");
            w2.S.Player("p2").Bench.Clear();
            Ready(w2);
            Attack(w2, "alluring-fireball");
            Assert.Equal(0, foe2.Damage, "no switch: no damage");
        });

        Test("C2 Silver Feather (C2-083) needs an Active Lugia ex and attaches 2 Water Energy from the discard pile to it; Lugia ex's Sea Guardian's Storm discards all its Energy", () =>
        {
            var (w, me, foe) = Setup(C2(79), "colorless", "colorless");
            var feather = Real(w, "p1", C2(83), "hand");
            w.S.Player("p1").EnergyDiscard.AddRange(new[] { "water", "water", "water" });
            Ready(w);
            Assert.True(CanPlay(w, feather), "an Active Lugia ex and Water Energy in the discard pile");
            w.Engine.Act(new PlayTrainerAction("p1", feather.InstanceId));
            Settle(w);
            Assert.Equal(2, me.AttachedEnergy.Count(e => e == "water"), "2 Water Energy attached");
            Attack(w, "sea-guardians-storm");
            Assert.Equal(200, foe.Damage, "200");
            Assert.Equal(0, me.AttachedEnergy.Count, "all Energy discarded");

            var (w2, _, _) = Setup("t:Striker");
            var feather2 = Real(w2, "p1", C2(83), "hand");
            w2.S.Player("p1").EnergyDiscard.AddRange(new[] { "water", "water" });
            Ready(w2);
            Assert.False(CanPlay(w2, feather2), "no Active Lugia ex: it cannot be played");
        });

        Test("C2 Canari (C2-085) puts 2 random Basic Lightning Pokemon from the deck into the hand, nothing else", () =>
        {
            var (w, _, _) = Setup("t:Dummy");
            var p1 = w.S.Player("p1"); p1.Deck.Clear();
            var pikachu = Real(w, "p1", C2(29), "deck"); var tynamo = Real(w, "p1", C2(34), "deck");
            Real(w, "p1", C2(35), "deck"); Real(w, "p1", C2(17), "deck"); Real(w, "p1", C2(85), "deck");
            var canari = Real(w, "p1", C2(85), "hand");
            Ready(w);
            w.Engine.Act(new PlayTrainerAction("p1", canari.InstanceId));
            Assert.True(p1.Hand.Contains(pikachu) && p1.Hand.Contains(tynamo), "the two Basic Lightning Pokemon");
            Assert.Equal(2, p1.Hand.Count, "nothing else (Eelektrik is Stage 1, Horsea is Water)");
        });

        Test("C2 Grimsley (C2-086): on heads, Liepard (C2-063) and Bisharp (C2-065) do +100 this turn; tails, nothing", () =>
        {
            foreach (var heads in new[] { true, false })
            {
                var (w, _, foe) = Setup(C2(63), "darkness");
                var grimsley = Real(w, "p1", C2(86), "hand");
                w.Rng.Coins.Enqueue(heads);
                Ready(w);
                w.Engine.Act(new PlayTrainerAction("p1", grimsley.InstanceId));
                Attack(w, "spike-draw");
                Assert.Equal(heads ? 130 : 30, foe.Damage, heads ? "heads: 30 + 100" : "tails: 30");
            }
            var (w2, _, foe2) = Setup("t:Striker");
            var g2 = Real(w2, "p1", C2(86), "hand");
            w2.Rng.Coins.Enqueue(true);
            Ready(w2);
            w2.Engine.Act(new PlayTrainerAction("p1", g2.InstanceId));
            Attack(w2, "hit");
            Assert.Equal(50, foe2.Damage, "another Pokemon: no bonus");
        });

        Test("C2 Young Expeditioner (C2-087): your Basic Pokemon take 20 less from attacks during the opponent's next turn; a Stage 1 does not", () =>
        {
            foreach (var (key, energy, reduced) in new[] { ("t:Dummy", "", true), (C2(35), "lightning", false) })
            {
                var w = Table();
                var mine = Real(w, "p1", key, "active");
                var striker = Real(w, "p2", "t:Striker", "active");
                Real(w, "p1", "t:Dummy", "bench"); Real(w, "p2", "t:Dummy", "bench");
                for (int i = 0; i < 4; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
                var card = Real(w, "p1", C2(87), "hand");
                Ready(w);
                w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
                w.Engine.Act(new EndTurnAction("p1"));
                Attack(w, "hit", "p2");
                Assert.Equal(reduced ? 30 : 50, mine.Damage, reduced ? "Basic: 50 - 20" : "Stage 1 Eelektrik: 50");
            }
        });

        Test("C2 promo Alder (P-C-023): this turn, Bouffalant (P-C-021) and Volcarona (P-C-019) attacks cost 2 less Colorless Energy", () =>
        {
            var (w, me, foe) = Setup(PC(21));
            var alder = Real(w, "p1", PC(23), "hand");
            w.Rng.Coins.Enqueue(false);
            Ready(w);
            Assert.False(w.Engine.GenerateLegalActions("p1").OfType<AttackAction>().Any(), "Rising Lunge costs 2 Colorless: no Energy, no attack");
            w.Engine.Act(new PlayTrainerAction("p1", alder.InstanceId));
            Assert.True(w.Engine.GenerateLegalActions("p1").OfType<AttackAction>().Any(a => a.AttackId == "rising-lunge"), "after Alder it costs nothing");
            Attack(w, "rising-lunge");
            Assert.Equal(40, foe.Damage, "tails: 40");
        });

        Test("C2 Energy counts: Kingdra (C2-019) 30 per Water Energy, Lanturn (C2-032) +60 with any Water, Xatu (C2-043) 10 + 40 per Energy on the opponent's Active (D6)", () =>
        {
            var (w, _, foe) = Setup(C2(19), "water", "water", "water", "fighting");
            Attack(w, "aqua-burst");
            Assert.Equal(90, foe.Damage, "3 Water: 90 (the Fighting Energy does not count)");

            foreach (var water in new[] { false, true })
            {
                var (w2, _, foe2) = Setup(C2(32), water ? new[] { "lightning", "water", "colorless" } : new[] { "lightning", "colorless", "colorless" });
                Attack(w2, "aqua-spark");
                Assert.Equal(water ? 120 : 60, foe2.Damage, water ? "Water attached: 60 + 60" : "no Water: 60");
            }

            var (w3, _, foe3) = Setup(C2(43), "psychic", "psychic");
            foe3.AttachedEnergy.AddRange(new[] { "fire", "fire" });
            Ready(w3);
            Attack(w3, "psychic");
            Assert.Equal(90, foe3.Damage, "2 Energy on the opponent's Active: 10 + 80");
        });
    }
}
