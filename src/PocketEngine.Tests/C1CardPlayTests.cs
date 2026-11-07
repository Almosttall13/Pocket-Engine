using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// The C1 (Dual Fusion) cards in data/cards/review-needed played as the REAL card files through the real engine: one test per family of mechanics, naming the cards it
/// covers (the review gate looks for a test file that names a card before it will promote it). Foe is "Dummy": 400 HP, no weakness, so printed numbers read straight off.
/// </summary>
public static class C1CardPlayTests
{
    private static string K(int n) => $"C1:C1-{n:000}";
    private static World Table() => NewWorld(db => db.Add(World.Mon("Dummy", "colorless", 2000)));

    /// <summary>p1's Active is C1 card `n` with `energy`; p2's Active is a Dummy (plus `foeBench` Dummies on its bench). Returns the world, the attacker and the foe.</summary>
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
    private static int Foe(World w) => w.S.Player("p2").Active!.Damage;
    private static void Tool(CardInstance on, string key, string owner) { var t = new CardInstance(key, owner); on.AttachedTools.Add(new CardRef(t.InstanceId, t.DefinitionKey)); }
    private static string[] E(string t, int n) => Enumerable.Repeat(t, n).ToArray();

    public static void RegisterAll()
    {
        Test("C1 Pikachu ex Thundertail: 130 damage, then 2 [L] Energy are discarded from it", () =>
        {
            var (w, me, _) = Setup(43, E("lightning", 4));
            Attack(w, "thundertail");
            Assert.Equal(130, Foe(w), "damage"); Assert.Equal(2, me.AttachedEnergy.Count, "two of four Energy discarded");
        });
        Test("C1 Mega Dragonite ex Draconic Meteor: 250 damage to exactly 1 of the opponent's Pokemon, chosen at random", () =>
        {
            var (w, _, _) = Setup(100, new[] { "water", "lightning", "colorless", "colorless", "colorless" }, foeBench: 2);
            Attack(w, "draconic-meteor");
            var hit = new[] { w.S.Player("p2").Active! }.Concat(w.S.Player("p2").Bench).Where(c => c.Damage > 0).ToList();
            Assert.Equal(1, hit.Count, "one Pokemon hit"); Assert.Equal(250, hit[0].Damage, "for 250");
        });
        Test("C1 Mega Tyranitar ex Crushing Rampage: 180 damage, then the top 2 cards of your own deck are discarded", () =>
        {
            var (w, _, _) = Setup(85, new[] { "darkness", "darkness", "colorless", "colorless" });
            int deck = w.S.Player("p1").Deck.Count, discard = w.S.Player("p1").Discard.Count;
            Attack(w, "crushing-rampage");
            Assert.Equal(180, Foe(w), "damage"); Assert.Equal(deck - 2, w.S.Player("p1").Deck.Count, "deck"); Assert.Equal(discard + 2, w.S.Player("p1").Discard.Count, "discard");
        });
        Test("C1 Dialga Roar of Time: 70 damage, then the top card of the OPPONENT's deck is discarded", () =>
        {
            var (w, _, _) = Setup(92, new[] { "metal", "metal", "colorless" });
            int theirs = w.S.Player("p2").Discard.Count, mine = w.S.Player("p1").Discard.Count;
            Attack(w, "roar-of-time");
            Assert.Equal(70, Foe(w), "damage"); Assert.Equal(theirs + 1, w.S.Player("p2").Discard.Count, "one card from THEIR deck went to their discard pile"); Assert.Equal(mine, w.S.Player("p1").Discard.Count, "mine untouched");
        });
        Test("C1 Solgaleo Claws of the Sunne: 90 plus 30 for each point you have gotten", () =>
        {
            var (w, _, _) = Setup(95, E("metal", 3));
            w.S.Player("p1").Points = 2;
            Attack(w, "claws-of-the-sunne");
            Assert.Equal(150, Foe(w));
        });
        Test("C1 Pupitar Amass: takes 2 [F] Energy from the Energy Zone and attaches them to itself", () =>
        {
            var (w, me, _) = Setup(76, E("colorless", 1));
            Attack(w, "amass");
            Assert.Equal(3, me.AttachedEnergy.Count, "1 paid-for + 2 new: " + string.Join(",", me.AttachedEnergy) + " / " + string.Join(";", w.Events.GetLog().Select(e => e.Type))); Assert.Equal(2, me.AttachedEnergy.Count(e => e == "fighting"), "two fighting");
        });
        Test("C1 Whiscash Power Press: 40, +60 with at least 3 extra [F] Energy", () =>
        {
            var (w1, _, _) = Setup(78, E("fighting", 3)); Attack(w1, "power-press"); Assert.Equal(40, Foe(w1), "2 extra: no bonus");
            var (w2, _, _) = Setup(78, E("fighting", 4)); Attack(w2, "power-press"); Assert.Equal(100, Foe(w2), "3 extra: +60");
        });
        Test("C1 Mimikyu Dress Up: 20, +30 with a Pokemon Tool attached", () =>
        {
            var (w1, _, _) = Setup(63, E("psychic", 1)); Attack(w1, "dress-up"); Assert.Equal(20, Foe(w1), "no tool");
            var (w2, me, _) = Setup(63, E("psychic", 1)); Tool(me, K(123), "p1"); w2.Engine.RebaselineInvariants(); Attack(w2, "dress-up"); Assert.Equal(50, Foe(w2), "tool attached");
        });
        Test("C1 Umbreon Moonlit Raid / Pidgeot Clean Hit: bonus damage by the Defending Pokemon's stage", () =>
        {
            var (w1, _, _) = Setup(84, E("darkness", 1)); Attack(w1, "moonlit-raid"); Assert.Equal(80, Foe(w1), "Umbreon vs a Basic: 30 + 50");
                        var w3 = Table(); Real(w3, "p1", K(104), "active", "colorless"); var evo = Real(w3, "p2", K(85), "active"); w3.Engine.RebaselineInvariants();
            Attack(w3, "clean-hit"); Assert.Equal(120, evo.Damage, "Pidgeot vs an Evolution: 40 + 80");
            var (w4, _, _) = Setup(104, E("colorless", 1)); Attack(w4, "clean-hit"); Assert.Equal(40, Foe(w4), "Pidgeot vs a Basic");
        });
        Test("C1 Alakazam Mind Jack / Wigglytuff Do the Wave: damage per Benched Pokemon", () =>
        {
            var (w1, _, _) = Setup(55, E("psychic", 2), foeBench: 2); Attack(w1, "mind-jack"); Assert.Equal(110, Foe(w1), "50 + 30 x 2 of the OPPONENT's Bench");
            var (w2, _, _) = Setup(52, E("psychic", 2), foeBench: 3, ownBench: 2); Attack(w2, "do-the-wave"); Assert.Equal(60, Foe(w2), "30 x 2 of YOUR Bench");
        });
        Test("C1 Giratina ex Dragon Impact: 140, then 2 random Energy are discarded from it", () =>
        {
            var (w, me, _) = Setup(101, new[] { "grass", "psychic", "colorless", "colorless" });
            Attack(w, "dragon-impact");
            Assert.Equal(140, Foe(w), "damage"); Assert.Equal(2, me.AttachedEnergy.Count, "4 - 2");
        });
        Test("C1 Porygon Powered Ball: 30, then a random Energy is discarded from it", () =>
        {
            var (w, me, _) = Setup(108, E("colorless", 2));
            Attack(w, "powered-ball");
            Assert.Equal(30, Foe(w)); Assert.Equal(1, me.AttachedEnergy.Count);
        });
        Test("C1 Alolan Exeggutor ex Long-Neck Hammering: 100 to the Active, and 50 to exactly 1 random Benched Pokemon", () =>
        {
            var (w, _, _) = Setup(5, E("grass", 3), foeBench: 3);
            Attack(w, "long-neck-hammering");
            Assert.Equal(100, Foe(w), "Active"); var hit = w.S.Player("p2").Bench.Where(c => c.Damage > 0).ToList();
            Assert.Equal(1, hit.Count, "one benched"); Assert.Equal(50, hit[0].Damage);
        });
        Test("C1 Cloyster Blizzard / Paldean Clodsire Earthquake: 20 to each Benched Pokemon of the opponent / of your own", () =>
        {
            var (w1, _, _) = Setup(35, new[] { "water", "water", "colorless" }, foeBench: 2);
            Attack(w1, "blizzard"); Assert.Equal(60, Foe(w1), "Active"); Assert.True(w1.S.Player("p2").Bench.All(c => c.Damage == 20), "each foe Bench Pokemon 20");
            var (w2, _, _) = Setup(74, E("fighting", 3), foeBench: 1, ownBench: 2);
            Attack(w2, "earthquake"); Assert.Equal(130, Foe(w2), "Active"); Assert.True(w2.S.Player("p1").Bench.All(c => c.Damage == 20), "each of YOUR Bench Pokemon 20"); Assert.Equal(0, w2.S.Player("p2").Bench[0].Damage, "theirs untouched");
        });
        Test("C1 Electrode Self-Destruct / Cinderace Spinning Kick: the attacker also damages itself", () =>
        {
            var (w1, me1, _) = Setup(45, E("colorless", 2)); Attack(w1, "self-destruct"); Assert.Equal(90, Foe(w1)); Assert.True(w1.S.Player("p1").Active != me1 && w1.S.Player("p2").Points == 1, "Electrode's 90 to itself Knocked it Out (90 HP): the opponent scored");
            var (w2, me2, _) = Setup(24, E("fire", 2)); Attack(w2, "spinning-kick"); Assert.Equal(100, Foe(w2)); Assert.Equal(20, me2.Damage, "Cinderace 20 to itself");
        });
        Test("C1 Gastly / Gengar: poison; Gengar poisons AND puts the Defending Pokemon to sleep", () =>
        {
            var (w1, _, foe1) = Setup(81, E("darkness", 1)); Attack(w1, "severe-gas"); Assert.True(foe1.StatusConditions.Contains(StatusCondition.Poisoned), "Gastly poisons");
            var (w2, _, foe2) = Setup(83, E("darkness", 1)); Attack(w2, "twilight-poison");
            Assert.True(foe2.StatusConditions.Contains(StatusCondition.Poisoned), "Gengar: poisoned"); Assert.Equal(2, w2.Log("StatusApplied").Count(), "Gengar applied two Special Conditions (the Checkup may then wake it)");
        });
        Test("C1 Zangoose Immunity: an attack that poisons it does nothing to its condition", () =>
        {
            var w = Table(); Real(w, "p1", K(81), "active", "darkness"); var zan = Real(w, "p2", K(112), "active"); w.Engine.RebaselineInvariants();
            Attack(w, "severe-gas");
            Assert.Equal(0, zan.StatusConditions.Count, "no Special Condition");
        });
        Test("C1 Megahorn / Skarmory / Hyper Lariat / Volcanion / Scorbunny / Dugtrio: coin attacks read the flips (scripted: true = heads)", () =>
        {
            int Run(int n, string[] energy, string attack, params bool[] flips)
            {
                var (w, _, _) = Setup(n, energy); foreach (var f in flips) w.Rng.Coins.Enqueue(f); Attack(w, attack);
                return w.S.Player("p2").Active?.Damage ?? -1;
            }
            Assert.Equal(100, Run(70, E("fighting", 2), "megahorn", true), "Rhydon heads: 100");
            Assert.Equal(0, Run(70, E("fighting", 2), "megahorn", false), "Rhydon tails: the attack does nothing");
            Assert.Equal(110, Run(19, new[] { "fire", "fire", "fire", "colorless" }, "dynamite-steam", true, false), "Volcanion: 1 heads of 2 = 110");
            Assert.Equal(220, Run(19, new[] { "fire", "fire", "fire", "colorless" }, "dynamite-steam", true, true), "Volcanion: 2 heads = 220");
            Assert.Equal(0, Run(19, new[] { "fire", "fire", "fire", "colorless" }, "dynamite-steam", false, false), "Volcanion: no heads = nothing");
            Assert.Equal(200, Run(118, E("colorless", 3), "hyper-lariat", true, true), "Bewear ex: both heads = 100 + 100");
            Assert.Equal(100, Run(118, E("colorless", 3), "hyper-lariat", true, false), "Bewear ex: one heads = 100");
            Assert.Equal(190, Run(91, new[] { "metal", "metal", "colorless" }, "shredding-claw", true, true, false), "Skarmory: 90 + 50 per heads before the first tails (2 heads)");
            Assert.Equal(90, Run(91, new[] { "metal", "metal", "colorless" }, "shredding-claw", false), "Skarmory: tails at once = 90");
            Assert.Equal(60, Run(68, E("fighting", 1), "triple-smash", true, false, true), "Dugtrio: 2 heads of 3 = 60");
            Assert.Equal(40, Run(22, E("colorless", 1), "rabbit-jumping", true, true), "Scorbunny: 2 heads of 2 = 40");
        });
        Test("C1 Lorelei / Eviolite / Light Ball: the Trainer modifiers change the damage a player sees", () =>
        {
            // Eviolite on a Basic: -20
            var (w1, _, _) = Setup(43, E("lightning", 1)); var foe1 = w1.S.Player("p2").Active!; Tool(foe1, K(123), "p2"); w1.Engine.RebaselineInvariants();
            Attack(w1, "pika-punch"); Assert.Equal(10, foe1.Damage, "Pika Punch 30 - 20 (Eviolite on a Basic)");
            // Light Ball on Pikachu ex: +30
            var (w2, me2, _) = Setup(43, E("lightning", 1)); Tool(me2, K(124), "p1"); w2.Engine.RebaselineInvariants();
            Attack(w2, "pika-punch"); Assert.Equal(60, Foe(w2), "30 + 30 (Light Ball)");
        });
        Test("C1 Lorelei: this turn Cloyster's attack does +30 to the opponent's Pokemon", () =>
        {
            var w = Table(); Real(w, "p1", K(35), "active", "water", "water", "colorless"); var foe = Real(w, "p2", "t:Dummy", "active"); var lorelei = Real(w, "p1", K(125), "hand"); w.Engine.RebaselineInvariants();
            w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action; w.Engine.Act(new PlayTrainerAction("p1", lorelei.InstanceId));
            Attack(w, "blizzard"); Assert.Equal(90, foe.Damage, "Blizzard 60 + 30");
        });
        Test("C1 Poke Mart Guy: puts 2 random cards from among Super Potion, Max Repel and Full Heal from the deck into the hand", () =>
        {
            var w = Table(); Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active");
            foreach (var n in new[] { 120, 121, 122 }) Real(w, "p1", K(n), "deck");
            var guy = Real(w, "p1", K(129), "hand"); w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
            w.Engine.Act(new PlayTrainerAction("p1", guy.InstanceId));
            var names = w.S.Player("p1").Hand.Select(c => w.Db.Get(c.DefinitionKey).Name).ToList();
            Assert.Equal(2, names.Count, "two cards"); Assert.True(names.All(x => x is "Super Potion" or "Max Repel" or "Full Heal"), string.Join(",", names));
        });
        Test("C1 Full Heal / Rika / Poke Mart Guy / Super Potion: the Trainer cards do what they say", () =>
        {
            // Full Heal
            var w = Table(); var act = Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active");
            act.StatusConditions.Add(StatusCondition.Poisoned); act.StatusConditions.Add(StatusCondition.Asleep);
            var heal = Real(w, "p1", K(122), "hand"); w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
            w.Engine.Act(new PlayTrainerAction("p1", heal.InstanceId)); Assert.Equal(0, act.StatusConditions.Count, "Full Heal cures every Special Condition");
            // Rika: 2 [F] Energy from the Zone onto a Whiscash
            var wr = Table(); var wh = Real(wr, "p1", K(78), "active"); Real(wr, "p2", "t:Dummy", "active"); var rika = Real(wr, "p1", K(128), "hand"); wr.Engine.RebaselineInvariants(); wr.S.ActivePlayerId = "p1"; wr.S.Phase = TurnPhase.Action;
            wr.Engine.Act(new PlayTrainerAction("p1", rika.InstanceId));
            if (wr.S.PendingChoice != null) wr.Engine.Act(new SubmitChoiceAction("p1", ForInstance(wr, wh)));
            Assert.Equal(2, wh.AttachedEnergy.Count(e => e == "fighting"), "Rika attaches 2 Energy, not 1");
            // Super Potion: heals 40 and discards a random Energy when it healed
            var w2 = Table(); var mon = Real(w2, "p1", "t:Dummy", "active", "fire", "fire"); Real(w2, "p2", "t:Dummy", "active"); mon.Damage = 60;
            var sp = Real(w2, "p1", K(120), "hand"); w2.Engine.RebaselineInvariants(); w2.S.ActivePlayerId = "p1"; w2.S.Phase = TurnPhase.Action;
            w2.Engine.Act(new PlayTrainerAction("p1", sp.InstanceId));
            if (w2.S.PendingChoice != null) w2.Engine.Act(new SubmitChoiceAction("p1", ForInstance(w2, mon)));
            Assert.Equal(20, mon.Damage, "healed 40"); Assert.Equal(1, mon.AttachedEnergy.Count, "a random Energy was discarded");
        });
    }
}
