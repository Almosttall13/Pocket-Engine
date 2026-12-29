using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// The 14 cards written for the six QR decks of 2026-12-28 that were waiting for them (Alolan Dugtrio ex, Fighting Lycanroc ex, Flutter Mane ex, Iron Bundle ex, Miraidon ex, Terapagos ex),
/// played as the REAL card files. Each test is written from the printed text. Foe is "Dummy": 2000 HP, no weakness, so printed numbers read straight off.
/// </summary>
public static class QrDeckRound3CardPlayTests
{
    private const string Dummy = "t:Dummy";

    private static World Table() => NewWorld(db =>
    {
        db.Add(World.Mon("Dummy", "colorless", 2000));
        db.Add(World.Mon("Hitter", "fire", 500, new() { Hit("h100", 100) }));
        db.Add(World.Mon("Watery", "water", 100));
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
    private static void Attack(World w, string id, string player = "p1") { Ready(w, player); w.Engine.Act(new AttackAction(player, id)); }
    private static List<SubmitChoiceAction> Answers(World w) => w.Engine.GenerateLegalActions(w.S.PendingChoice!.PlayerId).OfType<SubmitChoiceAction>().ToList();
    private static bool Names(SubmitChoiceAction answer, CardInstance card) => answer.Response.GetInstanceIds().Contains(card.InstanceId);
    private static void Choose(World w, CardInstance card) => w.Engine.Act(Answers(w).First(a => Names(a, card)));
    private static bool Offered(World w, CardInstance card) => w.S.PendingChoice != null && Answers(w).Any(a => Names(a, card));
    private static string Energy(CardInstance c) => string.Join(",", c.AttachedEnergy);
    private static bool CanUse(World w, CardInstance mon, string ability) => w.Engine.WouldAdmit(new UseAbilityAction("p1", mon.InstanceId, ability), out _);

    public static void RegisterAll()
    {
        // ------------------------------------------------------------------ attacks that only do damage
        foreach (var (key, attack, energy, damage) in new[]
        {
            ("A3:A3-117", "headbutt", "metal", 20),                       // Alolan Diglett
            ("A3:A3-093", "scratch", "colorless", 10),                    // Drilbur
            ("A3:A3-119", "slash", "metal", 50),                          // Excadrill
            ("A2b:A2b-042", "punch", "fighting,fighting", 40),            // Riolu
            ("A3:A3-104", "seismic-toss", "fighting,colorless", 60),      // Passimian ex
            ("B2a:B2a-034", "chilly", "water", 20),                       // Frigibax
            ("B2a:B2a-035", "frost-smash", "water,colorless", 50),        // Arctibax
            ("B2a:B2a-036", "buster-tail", "water,water,water", 90),      // Baxcalibur
        })
            Test($"QR decks 3: {key} {attack} does {damage} for exactly its printed Energy", () =>
            {
                var cost = energy.Split(',');
                var (w, _, foe) = Setup(key, cost);
                Attack(w, attack);
                Assert.Equal(damage, foe.Damage);
                Assert.Equal(null, w.S.PendingChoice, "nothing to choose");

                var (short1, _, _) = Setup(key, cost.Skip(1).ToArray());
                Assert.False(short1.Engine.WouldAdmit(new AttackAction("p1", attack), out _), "one Energy fewer does not pay for it");
            });

        // ------------------------------------------------------------------ attacks that do something else
        Test("QR decks 3: Ralts (B2-063) Confuse Ray confuses the opponent's Active and does no damage; Kirlia (B2-064) Psybeam does 20 and confuses it", () =>
        {
            foreach (var (key, attack, damage) in new[] { ("B2:B2-063", "confuse-ray", 0), ("B2:B2-064", "psybeam", 20) })
            {
                var (w, me, foe) = Setup(key, "psychic");
                Attack(w, attack);
                Assert.Equal(damage, foe.Damage, key);
                Assert.True(foe.StatusConditions.Contains(StatusCondition.Confused), key + ": Confused");
                Assert.False(me.StatusConditions.Contains(StatusCondition.Confused), key + ": not itself");
            }
        });

        Test("QR decks 3: Rockruff (A3-098) Signs of Evolution puts a card that evolves from Rockruff from the deck into the hand, whichever Lycanroc it is, and nothing else", () =>
        {
            foreach (var evolution in new[] { "A3:A3-100", "A3a:A3a-033" })
            {
                var (w, _, foe) = Setup("A3:A3-098", "fighting");
                var lycanroc = Real(w, "p1", evolution, "deck");
                Real(w, "p1", "A2:A2-092", "deck"); // Lucario evolves from another Pokemon
                int deck = w.P1.Deck.Count, hand = w.P1.Hand.Count;
                Attack(w, "signs-of-evolution");
                Assert.True(w.P1.Hand.Any(c => c.InstanceId == lycanroc.InstanceId), evolution + " is in the hand");
                Assert.Equal(hand + 1, w.P1.Hand.Count); Assert.Equal(deck - 1, w.P1.Deck.Count);
                Assert.Equal(0, foe.Damage);
            }
            var (none, _, _) = Setup("A3:A3-098", "fighting");
            Attack(none, "signs-of-evolution");
            Assert.Equal(0, none.P1.Hand.Count, "no such card in the deck: nothing is taken");
        });

        Test("QR decks 3: Magnezone ex (B3-054) Storm Blade does 130 and discards one Lightning Energy from itself, never another type", () =>
        {
            var (w, me, foe) = Setup("B3:B3-054", "lightning", "water", "lightning", "lightning");
            Attack(w, "storm-blade");
            Assert.Equal(130, foe.Damage);
            Assert.Equal("lightning,lightning,water", string.Join(",", me.AttachedEnergy.OrderBy(e => e, StringComparer.Ordinal)));
        });

        Test("QR decks 3: Giratina ex (A2b-035) Chaotic Impact does 130 and 20 to itself", () =>
        {
            var (w, me, foe) = Setup("A2b:A2b-035", "psychic", "psychic", "psychic", "colorless");
            Attack(w, "chaotic-impact");
            Assert.Equal(130, foe.Damage); Assert.Equal(20, me.Damage);
        });

        Test("QR decks 3: Ho-Oh ex (A4-034) Phoenix Turbo does 80 and gives one Fire, one Water and one Lightning Energy to Benched Basic Pokemon, each where the player wants", () =>
        {
            var (w, me, foe) = Setup("A4:A4-034", "fire", "water", "lightning");
            var first = w.P1.Bench[0]; var second = Real(w, "p1", Dummy, "bench"); var evolved = Real(w, "p1", "B2:B2-064", "bench");
            Attack(w, "phoenix-turbo");
            Assert.Equal(80, foe.Damage);
            Assert.True(Offered(w, first) && Offered(w, second), "the Benched Basic Pokemon are offered");
            Assert.False(Offered(w, evolved) || Offered(w, me), "a Stage 1 and the Active are not");
            Choose(w, second); Choose(w, first); Choose(w, second);
            Assert.Equal("water", Energy(first)); Assert.Equal("fire,lightning", Energy(second)); Assert.Equal("", Energy(evolved));
            Assert.Equal(3, me.AttachedEnergy.Count, "Ho-Oh ex keeps its own Energy");
            Assert.Equal(null, w.S.PendingChoice); Assert.Equal("p2", w.S.ActivePlayerId, "the attack ends the turn");

            // All three may go to one Pokemon, which is not asked about when it is the only one.
            var (one, _, _) = Setup("A4:A4-034", "fire", "water", "lightning");
            Attack(one, "phoenix-turbo");
            Assert.Equal("fire,water,lightning", Energy(one.P1.Bench[0]));
            // With no Benched Basic Pokemon the attack still does its damage.
            var (alone, _, target) = Setup("A4:A4-034", "fire", "water", "lightning");
            alone.P1.Bench.Clear();
            Attack(alone, "phoenix-turbo");
            Assert.Equal(80, target.Damage); Assert.Equal("p2", alone.S.ActivePlayerId);
        });

        // ------------------------------------------------------------------ Abilities
        Test("QR decks 3: Baxcalibur (B2a-036) Ice Maker, once a turn, from the Bench too, gives a Water Energy to the Active Pokemon only when that is a Water Pokemon", () =>
        {
            var (w, me, _) = Setup("B2a:B2a-036");
            w.Engine.Act(new UseAbilityAction("p1", me.InstanceId, "ice-maker"));
            Assert.Equal("water", Energy(me));
            Assert.False(CanUse(w, me, "ice-maker"), "once during your turn");
            Assert.Equal("p1", w.S.ActivePlayerId, "the turn goes on");

            var (bench, active, _) = Setup("t:Watery");
            var bax = Real(bench, "p1", "B2a:B2a-036", "bench"); Ready(bench);
            bench.Engine.Act(new UseAbilityAction("p1", bax.InstanceId, "ice-maker"));
            Assert.Equal("water", Energy(active)); Assert.Equal("", Energy(bax));

            var (dry, other, _) = Setup(Dummy);
            var idle = Real(dry, "p1", "B2a:B2a-036", "bench"); Ready(dry);
            if (CanUse(dry, idle, "ice-maker")) dry.Engine.Act(new UseAbilityAction("p1", idle.InstanceId, "ice-maker"));
            Assert.Equal("", Energy(other), "not a Water Pokemon: no Energy"); Assert.Equal("", Energy(idle));
        });

        Test("QR decks 3: Giratina ex (A2b-035) Broken-Space Bellow attaches a Psychic Energy to itself and ends the turn, from the Active Spot and from the Bench", () =>
        {
            var (w, me, foe) = Setup("A2b:A2b-035");
            w.Engine.Act(new UseAbilityAction("p1", me.InstanceId, "broken-space-bellow"));
            Assert.Equal("psychic", Energy(me)); Assert.Equal(0, foe.Damage);
            Assert.Equal("p2", w.S.ActivePlayerId, "the turn ended"); Assert.Equal(4, w.S.TurnNumber, "exactly one turn passed");
            w.Engine.Act(new EndTurnAction("p2"));
            Assert.True(CanUse(w, me, "broken-space-bellow"), "it can be used again on the next turn");

            var (bench, active, _) = Setup(Dummy);
            var giratina = Real(bench, "p1", "A2b:A2b-035", "bench"); Ready(bench);
            bench.Engine.Act(new UseAbilityAction("p1", giratina.InstanceId, "broken-space-bellow"));
            Assert.Equal("psychic", Energy(giratina)); Assert.Equal("", Energy(active)); Assert.Equal("p2", bench.S.ActivePlayerId);
        });

        Test("QR decks 3: Passimian ex (A3-104) Offload Pass, Knocked Out in the Active Spot by an opponent's attack, moves all its Fighting Energy, and only that, to one Benched Pokemon of the player's choice", () =>
        {
            (World w, CardInstance passimian, CardInstance first, CardInstance second) Board(string where, int damage)
            {
                var w = Table();
                var passimian = Real(w, "p1", "A3:A3-104", where, "fighting", "water", "fighting");
                if (where == "bench") Real(w, "p1", Dummy, "active");
                passimian.Damage = damage;
                var first = Real(w, "p1", Dummy, "bench"); var second = Real(w, "p1", Dummy, "bench");
                Real(w, "p2", "t:Hitter", "active", "colorless"); Real(w, "p2", Dummy, "bench");
                for (int i = 0; i < 4; i++) { Real(w, "p1", Dummy, "deck"); Real(w, "p2", Dummy, "deck"); }
                w.S.TurnNumber = 4; w.P1.TurnsTaken = 2; w.P2.TurnsTaken = 1;
                return (w, passimian, first, second);
            }
            var (w, _, first, second) = Board("active", 60);
            Attack(w, "h100", "p2");
            Assert.Equal("p1", w.S.PendingChoice?.PlayerId, "Passimian ex's player chooses");
            Assert.True(Offered(w, first) && Offered(w, second));
            Choose(w, second);
            Assert.Equal("fighting,fighting", Energy(second), "the Water Energy is lost with it"); Assert.Equal("", Energy(first));
            Assert.Equal(2, w.P2.Points, "an ex is worth 2 points");

            var (alive, passimian, a, b) = Board("active", 0);
            Attack(alive, "h100", "p2");
            Assert.Equal(3, passimian.AttachedEnergy.Count, "not Knocked Out: nothing moves"); Assert.Equal("", Energy(a) + Energy(b));

            // Poison Knocks it Out, not an attack.
            var (poisoned, sick, c, d) = Board("active", 120);
            sick.StatusConditions.Add(StatusCondition.Poisoned); Ready(poisoned, "p2");
            poisoned.Engine.Act(new EndTurnAction("p2"));
            Assert.False(poisoned.P1.AllBoardPokemon().Any(p => p.InstanceId == sick.InstanceId), "Poison Knocked it Out");
            Assert.Equal("", Energy(c) + Energy(d), "not by an attack: nothing moves");
        });

        // ------------------------------------------------------------------ the AI and an Ability that ends the turn
        Test("QR decks 3: the AI uses Giratina ex's Ability last: after attaching Energy, not instead of an attack it can make, and rather than ending the turn with nothing", () =>
        {
            var (w, me, _) = Setup("A2b:A2b-035");
            var scorer = new Ai.ActionScorer(w.Db);
            Ai.ScoredAction[] Scores() => scorer.Score(w.Engine.ViewFor("p1"), "p1", w.Engine.GenerateLegalActions("p1"));
            var ability = Scores().First(s => s.Action is UseAbilityAction);
            Assert.True(ability.InHeuristic && ability.Tier == Ai.ActionTier.TurnEndingAbility);
            Assert.True(ability.Score > (int)Ai.ActionTier.EndTurn && ability.Score < (int)Ai.ActionTier.Item);
            me.AttachedEnergy.AddRange(new[] { "psychic", "psychic", "psychic", "psychic" }); Ready(w);
            Assert.True(Scores().First(s => s.Action is AttackAction).Score > ability.Score, "an attack comes first");
        });
    }
}
