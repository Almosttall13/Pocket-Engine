using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// The eleven cards written for the QR decks that wait in tools/deck-codes/pending-decks.md, played as the REAL files in data/cards/review-needed.
/// Each test is written from the printed text and names the card it covers (the review gate looks for a test file that names a card before it will
/// promote it). Foe is "Dummy": 2000 HP, no weakness, so printed numbers read straight off.
/// </summary>
public static class QrDeckCardPlayTests
{
    private const string Pichu = "A4:A4-066", Grunt = "A2B:A2B-072", Rattata = "B4A:B4A-058", Raticate = "B4A:B4A-059", Magearna = "A3:A3-123",
        Eiscue = "B1:B1-080", Torkoal = "A3B:A3B-010", Tynamo = "A4a:A4a-026", Keldeo = "B1:B1-070", Gimmighoul = "A2b:A2b-036", Gholdengo = "B4A:B4A-051",
        Exeggcute = "A1a:A1a-001", Dratini = "B4:B4-116", Dragonair = "B4:B4-117", Drampa = "B4:B4-124", Indeedee = "B1:B1-121";

    private static World Table() => NewWorld(db =>
    {
        db.Add(World.Mon("Dummy", "colorless", 2000));
        db.Add(World.Mon("Hitter", "fire", 500, new() { Hit("h50", 50), Hit("h100", 100),
            Hit("venom", 30, World.E("ApplyStatus", "activeOpponent", status: "poisoned")), Hit("hex", 0, World.E("ApplyStatus", "activeOpponent", status: "paralyzed")) }));
    });

    /// <summary>p1's Active is `key` with `energy`, p2's Active a Dummy, a Dummy on each Bench and a few cards in each deck; p1 to act.</summary>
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
    private static void Attack(World w, string id, string player = "p1") { w.S.ActivePlayerId = player; w.S.Phase = TurnPhase.Action; w.Engine.Act(new AttackAction(player, id)); }
    private static void Settle(World w) { for (int i = 0; i < 20 && w.S.PendingChoice != null; i++) w.Engine.Act(w.Engine.GenerateLegalActions(w.S.PendingChoice!.PlayerId).OfType<SubmitChoiceAction>().First()); }
    private static void Confirm(World w, string player, bool yes) =>
        w.Engine.Act(new SubmitChoiceAction(player, ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, yes ? RulesEngine.ConfirmYes : RulesEngine.ConfirmNo)));

    public static void RegisterAll()
    {
        Test("QR decks: Pichu (A4-066) Crackly Toss attaches a [L] Energy from the Energy Zone to 1 of your Benched Basic Pokemon, never to a Benched Stage 1", () =>
        {
            var (w, me, foe) = Setup(Pichu);
            var benched = w.S.Player("p1").Bench[0];
            Attack(w, "crackly-toss"); Settle(w);
            Assert.Equal(1, benched.AttachedEnergy.Count, "the Benched Basic got one Energy");
            Assert.Equal("lightning", benched.AttachedEnergy[0], "a [L] Energy");
            Assert.Equal(0, me.AttachedEnergy.Count, "not Pichu itself");
            Assert.Equal(0, foe.Damage, "Crackly Toss does no damage");

            var (w2, _, _) = Setup(Pichu);
            w2.S.Player("p1").Bench.Clear();
            var gloom = Real(w2, "p1", "C2:C2-002", "bench");
            Ready(w2);
            Attack(w2, "crackly-toss"); Settle(w2);
            Assert.Equal(0, gloom.AttachedEnergy.Count, "a Stage 1 on the Bench is not a Basic: nothing attached");
        });

        Test("QR decks: Team Rocket Grunt (A2B-072, already released; the Gholdengo deck uses it) flips until tails and discards a random Energy from the opponent's Active for each heads", () =>
        {
            foreach (var (coins, discarded) in new[] { (new[] { true, true, false }, 2), (new[] { false }, 0) })
            {
                var (w, _, foe) = Setup("t:Dummy");
                foe.AttachedEnergy.AddRange(new[] { "fire", "water", "grass" });
                var grunt = Real(w, "p1", Grunt, "hand");
                foreach (var c in coins) w.Rng.Coins.Enqueue(c);
                Ready(w);
                w.Engine.Act(new PlayTrainerAction("p1", grunt.InstanceId)); Settle(w);
                Assert.Equal(3 - discarded, foe.AttachedEnergy.Count, $"{coins.Count(c => c)} heads: {discarded} Energy discarded");
            }
        });

        Test("QR decks: Team Rocket's Rattata (B4A-058) Ambush does 20, or 40 on heads", () =>
        {
            foreach (var (heads, damage) in new[] { (true, 40), (false, 20) })
            {
                var (w, _, foe) = Setup(Rattata, "colorless");
                w.Rng.Coins.Enqueue(heads);
                Attack(w, "ambush");
                Assert.Equal(damage, foe.Damage, heads ? "heads: 20 more" : "tails: 20");
            }
        });

        Test("QR decks: Team Rocket's Raticate ex (B4A-059) Thieving Incisors, when evolving from the hand, may move a random Energy from the opponent's Active to it; Boost Dash does 70", () =>
        {
            foreach (var yes in new[] { true, false })
            {
                var (w, me, foe) = Setup(Rattata);
                foe.AttachedEnergy.AddRange(new[] { "fire", "water" });
                me.TurnPlayed = 1; w.S.TurnNumber = 3;
                var evolution = Real(w, "p1", Raticate, "hand");
                Ready(w);
                w.Engine.Act(new EvolvePokemonAction("p1", me.InstanceId, evolution.InstanceId));
                Assert.True(w.S.PendingChoice != null, "the player is offered the Ability (\"you may\")");
                Confirm(w, "p1", yes); Settle(w);
                Assert.Equal("Team Rocket's Raticate ex", w.Db.Get(me.DefinitionKey).Name, "it evolved");
                Assert.Equal(yes ? 1 : 2, foe.AttachedEnergy.Count, yes ? "one Energy left the opponent's Active" : "declined: nothing moved");
                Assert.Equal(yes ? 1 : 0, me.AttachedEnergy.Count, yes ? "and is now on Raticate ex" : "declined: nothing gained");
            }

            var (w2, _, foe2) = Setup(Raticate, "colorless", "colorless");
            Attack(w2, "boost-dash");
            Assert.Equal(70, foe2.Damage, "Boost Dash: 70");
        });

        Test("QR decks: Team Rocket's Raticate ex (B4A-059) Thieving Incisors moves the very Energy the random draw picks, of the type it is", () =>
        {
            var energy = new[] { "fire", "water", "lightning" };
            for (int pick = 0; pick < energy.Length; pick++)
            {
                var (w, me, foe) = Setup(Rattata);
                foe.AttachedEnergy.AddRange(energy);
                me.TurnPlayed = 1; w.S.TurnNumber = 3;
                var evolution = Real(w, "p1", Raticate, "hand");
                Ready(w);
                w.Engine.Act(new EvolvePokemonAction("p1", me.InstanceId, evolution.InstanceId));
                w.Rng.Picks.Enqueue(pick);
                Confirm(w, "p1", true); Settle(w);
                var left = energy.Where((_, i) => i != pick).ToList();
                Assert.Equal(string.Join(",", left), string.Join(",", foe.AttachedEnergy), $"draw {pick}: the {energy[pick]} Energy left the opponent's Active, the others stayed");
                Assert.Equal(energy[pick], string.Join(",", me.AttachedEnergy), $"draw {pick}: and the same {energy[pick]} Energy is on Raticate ex");
            }
        });

        Test("QR decks: Team Rocket's Raticate ex (B4A-059) Thieving Incisors is not offered when the opponent's Active has no Energy", () =>
        {
            var (w, me, foe) = Setup(Rattata);
            me.TurnPlayed = 1; w.S.TurnNumber = 3;
            var evolution = Real(w, "p1", Raticate, "hand");
            Ready(w);
            w.Engine.Act(new EvolvePokemonAction("p1", me.InstanceId, evolution.InstanceId));
            Assert.Equal("Team Rocket's Raticate ex", w.Db.Get(me.DefinitionKey).Name, "it evolved");
            Assert.True(w.S.PendingChoice == null, "nothing to take: no question is asked");
            Assert.Equal(0, me.AttachedEnergy.Count); Assert.Equal(0, foe.AttachedEnergy.Count);
        });

        Test("QR decks: Magearna (A3-123) Silver Cannon does 40, or 80 when the opponent's Active Pokemon has an Ability", () =>
        {
            var (w, _, foe) = Setup(Magearna, "metal", "metal");
            Attack(w, "silver-cannon");
            Assert.Equal(40, foe.Damage, "no Ability: 40");

            var (w2, _, _) = Setup(Magearna, "metal", "metal");
            var holder = Real(w2, "p2", Gholdengo, "active"); // 100 HP, the Luxury Coin Ability
            Ready(w2);
            Attack(w2, "silver-cannon");
            Assert.Equal(80, holder.Damage, "Gholdengo has an Ability: 40 more");
        });

        Test("QR decks: Eiscue (B1-080) Ice Face takes 40 less from an attack while at full HP, the full amount once damaged; Ram does 50", () =>
        {
            var w = Table();
            var eiscue = Real(w, "p1", Eiscue, "active");
            Real(w, "p2", "t:Hitter", "active");
            Real(w, "p1", "t:Dummy", "bench"); Real(w, "p2", "t:Dummy", "bench");
            for (int i = 0; i < 4; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
            Ready(w, "p2");
            var turn = w.S.TurnNumber;
            Attack(w, "h50", "p2");
            Assert.Equal(10, eiscue.Damage, "full HP: 50 - 40");
            w.S.TurnNumber = turn;
            Attack(w, "h50", "p2");
            Assert.Equal(10 + 50, eiscue.Damage, "already damaged: the full 50");

            var (w2, _, foe2) = Setup(Eiscue, "water", "water");
            Attack(w2, "ram");
            Assert.Equal(50, foe2.Damage, "Ram: 50");
        });

        Test("QR decks: Torkoal (A3B-010) Flamethrower does 70 and discards one [R] Energy from Torkoal", () =>
        {
            var (w, me, foe) = Setup(Torkoal, "fire", "fire", "fire");
            Attack(w, "flamethrower");
            Assert.Equal(70, foe.Damage, "70");
            Assert.Equal(2, me.AttachedEnergy.Count(e => e == "fire"), "one [R] Energy discarded");
        });

        Test("QR decks: Tynamo (A4a-026) Tiny Bolt does 10", () =>
        {
            var (w, _, foe) = Setup(Tynamo, "colorless");
            Attack(w, "tiny-bolt");
            Assert.Equal(10, foe.Damage, "10");
        });

        Test("QR decks: Keldeo (B1-070) Sacred Sword does 110 and can't be used again during your next turn, but can the turn after", () =>
        {
            var (w, _, foe) = Setup(Keldeo, "water", "water", "colorless");
            var turn = w.S.TurnNumber;
            Attack(w, "sacred-sword");
            Assert.Equal(110, foe.Damage, "110");
            bool Offered() => w.Engine.GenerateLegalActions("p1").OfType<AttackAction>().Any(a => a.AttackId == "sacred-sword");
            w.S.TurnNumber = turn + 2; Ready(w);
            Assert.False(Offered(), "your next turn: Sacred Sword is not offered");
            w.S.TurnNumber = turn + 4; Ready(w);
            Assert.True(Offered(), "the turn after: offered again");
        });

        Test("QR decks: Gimmighoul (A2b-036) Chest-ouflage on heads prevents all damage from the opponent's next attack; on tails it does not", () =>
        {
            foreach (var heads in new[] { true, false })
            {
                var w = Table();
                var me = Real(w, "p1", Gimmighoul, "active", "colorless");
                Real(w, "p2", "t:Hitter", "active");
                Real(w, "p1", "t:Dummy", "bench"); Real(w, "p2", "t:Dummy", "bench");
                for (int i = 0; i < 4; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
                Ready(w);
                w.Rng.Coins.Enqueue(heads);
                Attack(w, "chest-ouflage"); Settle(w);
                Attack(w, "h50", "p2"); Settle(w);
                Assert.Equal(heads ? 0 : 50, me.Damage, heads ? "heads: no damage" : "tails: 50");
            }
        });

        Test("QR decks: Gimmighoul (A2b-036) Chest-ouflage on heads also prevents the effects of the next attack (a status condition, with or without damage); on tails they land", () =>
        {
            foreach (var attack in new[] { "venom", "hex" })
            foreach (var heads in new[] { true, false })
            {
                var w = Table();
                var me = Real(w, "p1", Gimmighoul, "active", "colorless");
                Real(w, "p2", "t:Hitter", "active");
                Real(w, "p1", "t:Dummy", "bench"); Real(w, "p2", "t:Dummy", "bench");
                for (int i = 0; i < 4; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
                Ready(w);
                w.Rng.Coins.Enqueue(heads);
                Attack(w, "chest-ouflage"); Settle(w);
                Attack(w, attack, "p2"); Settle(w);
                int damage = attack == "venom" ? 30 + 10 : 0; // tails: 30, then 10 from Poison at the Pokemon Checkup that ends the turn
                Assert.Equal(heads ? 0 : damage, me.Damage, $"{attack}, {(heads ? "heads" : "tails")}: damage");
                Assert.Equal(heads ? 0 : 1, me.StatusConditions.Count, $"{attack}, {(heads ? "heads: no status condition" : "tails: the status condition lands")}");
            }
        });

        Test("QR decks: Gholdengo (B4A-051) Luxury Coin lets you flip a Trainer's coins again once each turn; without it nothing is asked; Power Gem does 50", () =>
        {
            foreach (var again in new[] { true, false })
            {
                var (w, _, foe) = Setup("t:Dummy");
                Real(w, "p1", Gholdengo, "bench");
                foe.AttachedEnergy.Add("fire");
                var hammer = Real(w, "p1", "B1:B1-215", "hand");
                foreach (var c in new[] { false, false, true, true }) w.Rng.Coins.Enqueue(c);
                Ready(w);
                w.Engine.Act(new PlayTrainerAction("p1", hammer.InstanceId));
                Assert.True(w.S.PendingChoice != null, "Hitting Hammer's two tails: Luxury Coin offers a new flip");
                Confirm(w, "p1", again); Settle(w);
                Assert.Equal(again ? 0 : 1, foe.AttachedEnergy.Count, again ? "flipped again: two heads, an Energy is discarded" : "kept the two tails: nothing");
            }

            var (w2, _, foe2) = Setup("t:Dummy");
            foe2.AttachedEnergy.Add("fire");
            var hammer2 = Real(w2, "p1", "B1:B1-215", "hand");
            foreach (var c in new[] { false, false }) w2.Rng.Coins.Enqueue(c);
            Ready(w2);
            w2.Engine.Act(new PlayTrainerAction("p1", hammer2.InstanceId));
            Assert.True(w2.S.PendingChoice == null, "no Gholdengo: nothing is asked");

            var (w3, _, foe3) = Setup(Gholdengo, "colorless", "colorless", "colorless");
            Attack(w3, "power-gem");
            Assert.Equal(50, foe3.Damage, "Power Gem: 50");
        });

        // ------------------------------------------------------------------ the Alolan Exeggutor ex and Giratina ex decks
        Test("QR decks: Exeggcute (A1a-001) Growth Spurt takes a [G] Energy from the Energy Zone and attaches it to itself, and does no damage", () =>
        {
            var (w, me, foe) = Setup(Exeggcute, "colorless");
            Attack(w, "growth-spurt"); Settle(w);
            Assert.Equal("colorless,grass", string.Join(",", me.AttachedEnergy), "a [G] Energy was added to Exeggcute");
            Assert.Equal(0, foe.Damage);
        });

        Test("QR decks: Dratini (B4-116) Slam flips 2 coins and does 20 for each heads", () =>
        {
            foreach (var (coins, damage) in new[] { (new[] { true, true }, 40), (new[] { true, false }, 20), (new[] { false, false }, 0) })
            {
                var (w, _, foe) = Setup(Dratini, "colorless");
                foreach (var c in coins) w.Rng.Coins.Enqueue(c);
                Attack(w, "slam"); Settle(w);
                Assert.Equal(damage, foe.Damage, $"{coins.Count(c => c)} heads");
            }
        });

        Test("QR decks: Dragonair (B4-117) Dragon's Blessing, from the Bench, attaches an Energy of the player's choice from the discard pile to the Active [N] Pokemon", () =>
        {
            foreach (bool last in new[] { false, true })
            {
                var (w, active, _) = Setup(Drampa);
                var dragonair = Real(w, "p1", Dragonair, "bench");
                var pile = w.S.Player("p1").EnergyDiscard; pile.AddRange(new[] { "fire", "water" });
                Ready(w);
                w.Engine.Act(new UseAbilityAction("p1", dragonair.InstanceId, "dragons-blessing"));
                Assert.True(w.S.PendingChoice != null, "the player chooses which Energy");
                var answers = w.Engine.GenerateLegalActions("p1").OfType<SubmitChoiceAction>().ToList();
                w.Engine.Act(last ? answers.Last() : answers.First()); Settle(w);
                Assert.Equal(1, active.AttachedEnergy.Count, "one Energy came back");
                Assert.Equal(1, pile.Count, "and left the discard pile");
                Assert.True(!pile.Contains(active.AttachedEnergy[0]), "the Energy on the Active is the one that left the pile");
                Assert.Throws<RuleViolation>(() => w.Engine.Act(new UseAbilityAction("p1", dragonair.InstanceId, "dragons-blessing")), "once during your turn");
                if (last) Assert.Equal("water", active.AttachedEnergy[0], "the player's choice decides the type");
                else Assert.Equal("fire", active.AttachedEnergy[0], "the player's choice decides the type");
            }

            var (w2, _, _) = Setup(Dragonair);
            w2.S.Player("p1").EnergyDiscard.Add("fire"); Ready(w2);
            Assert.Throws<RuleViolation>(() => w2.Engine.Act(new UseAbilityAction("p1", w2.S.Player("p1").Active!.InstanceId, "dragons-blessing")), "not from the Active Spot");

            var (w3, _, _) = Setup(Exeggcute);
            var benched = Real(w3, "p1", Dragonair, "bench"); w3.S.Player("p1").EnergyDiscard.Add("fire"); Ready(w3);
            bool offered = w3.Engine.GenerateLegalActions("p1").OfType<UseAbilityAction>().Any(a => a.SourceInstanceId == benched.InstanceId);
            Assert.False(offered, "not offered when the Active is not a [N] Pokemon");

            var (w4, _, _) = Setup(Drampa);
            var empty = Real(w4, "p1", Dragonair, "bench"); Ready(w4);
            Assert.False(w4.Engine.GenerateLegalActions("p1").OfType<UseAbilityAction>().Any(a => a.SourceInstanceId == empty.InstanceId), "not offered with no Energy in the discard pile");
        });

        Test("QR decks: Drampa (B4-124) Power Blast does 70 and discards a random Energy from Drampa", () =>
        {
            var (w, me, foe) = Setup(Drampa, "fire", "water");
            Attack(w, "power-blast"); Settle(w);
            Assert.Equal(70, foe.Damage);
            Assert.Equal(1, me.AttachedEnergy.Count, "one Energy discarded");
            Assert.Equal(1, w.S.Player("p1").EnergyDiscard.Count, "into the discard pile");
        });

        Test("QR decks: Indeedee ex (B1-121) Watch Over heals 20 from your Active once a turn; Psychic does 30 more for each Energy on the opponent's Active", () =>
        {
            var (w, me, foe) = Setup("t:Dummy");
            me.Damage = 50;
            var indeedee = Real(w, "p1", Indeedee, "bench"); Ready(w);
            w.Engine.Act(new UseAbilityAction("p1", indeedee.InstanceId, "watch-over")); Settle(w);
            Assert.Equal(30, me.Damage, "healed 20 from the Active");
            Assert.Throws<RuleViolation>(() => w.Engine.Act(new UseAbilityAction("p1", indeedee.InstanceId, "watch-over")), "once during your turn");

            foreach (int energy in new[] { 0, 2 })
            {
                var (w2, _, foe2) = Setup(Indeedee, "psychic", "psychic");
                for (int i = 0; i < energy; i++) foe2.AttachedEnergy.Add("fire");
                Ready(w2);
                Attack(w2, "psychic"); Settle(w2);
                Assert.Equal(30 + 30 * energy, foe2.Damage, $"{energy} Energy on the opponent's Active");
            }
        });
    }
}
