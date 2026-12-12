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

    private static void PlayAfterRequirement(World w, CardInstance card, Action meetRequirement)
    {
        var play = new PlayTrainerAction("p1", card.InstanceId);
        Assert.False(w.Engine.GenerateLegalActions("p1").OfType<PlayTrainerAction>().Any(a => a.HandCardInstanceId == card.InstanceId));
        Check.Throws<RuleViolation>(() => w.Engine.Act(play));
        Assert.True(w.P1.Hand.Contains(card));
        meetRequirement();
        w.Engine.RebaselineInvariants();
        w.Engine.Act(play);
    }

    public static void RegisterAll()
    {
        Test("C1 Lapras and Dewgong damage only the selected opposing Pokémon", () =>
        {
            foreach (bool two in new[] { false, true })
            {
                var (w, source, active) = Setup(two ? 33 : 37, E("water", two ? 3 : 1), foeBench: 2, ownBench: 1);
                var selected = w.P2.Bench[1];
                Attack(w, two ? "dual-blizzard" : "ice-blade");
                Assert.Equal("p1", w.S.PendingChoice!.PlayerId);
                var answer = two
                    ? ChoiceResponse.ForInstances(w.S.PendingChoice.ContextId, new[] { active.InstanceId, selected.InstanceId })
                    : ForInstance(w, selected);
                w.Engine.Act(new SubmitChoiceAction("p1", answer));
                Assert.Equal(two ? 60 : 20, selected.Damage);
                Assert.Equal(two ? 60 : 0, active.Damage);
                Assert.Equal(0, w.P2.Bench[0].Damage);
                Assert.Equal(0, w.P1.Bench[0].Damage);
                Assert.Equal(1, source.AttachedEnergy.Count);
            }
        });
        Test("C1 Zoroark copies the chosen attack, including after saving the choice", () =>
        {
            string Run(bool restore)
            {
                var (w, _, _) = Setup(88, new[] { "fire", "water" });
                var defender = Real(w, "p2", K(25), "active");
                w.Engine.RebaselineInvariants();
                Attack(w, "foul-play");
                Assert.Equal("p1", w.S.PendingChoice!.PlayerId);
                Assert.Equal(0, defender.Damage);
                Check.Seq(new[] { "bite", "feisty-flames" }, w.S.PendingChoice.Options);
                if (restore) w.Engine.Load(w.Engine.Save());
                var context = w.S.PendingChoice!.ContextId;
                Check.Throws<RuleViolation>(() => w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(context, "foul-play"))));
                w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(context, "feisty-flames")));
                Assert.Equal(50, w.P2.Active!.Damage);
                Assert.Equal("p2", w.S.ActivePlayerId);
                return w.Engine.Save();
            }
            Assert.Equal(Run(false), Run(true));
        });
        // Reported on device: Foul Play did nothing. Foul Play (like Mew ex's Genome Hacking) does not ask for the copied attack's Energy - only its own [C][C] -
        // so Zoroark with its own Darkness Energy can use Fuecoco ex's Fire attacks. It used to offer only the attacks it could pay for, and with none it silently did nothing.
        Test("C1 Zoroark copies an attack it has no Energy for (Foul Play asks only its own cost)", () =>
        {
            var (w, _, _) = Setup(88, E("darkness", 2));
            var defender = Real(w, "p2", K(25), "active");
            w.Engine.RebaselineInvariants();
            Attack(w, "foul-play");
            Assert.True(w.S.PendingChoice != null, "a choice among the Defending Pokémon's attacks");
            Check.Seq(new[] { "bite", "feisty-flames" }, w.S.PendingChoice!.Options);
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice.ContextId, "feisty-flames")));
            Assert.Equal(50, defender.Damage);
        });
        Test("Mew ex copies an attack it has no Energy for (Genome Hacking asks only its own cost)", () =>
        {
            var w = Table();
            Real(w, "p1", "A1a:A1a-032", "active", E("darkness", 3));
            var defender = Real(w, "p2", K(25), "active");
            w.Engine.RebaselineInvariants();
            Attack(w, "genome-hacking");
            Assert.True(w.S.PendingChoice != null, "a choice among the Defending Pokémon's attacks");
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, "feisty-flames")));
            Assert.Equal(50, defender.Damage);
        });
        Test("C1 Lorelei adds 30 to eligible attacks this turn only", () =>
        {
            foreach (var (card, attack, baseDamage, eligible) in new[]
            {
                (35, "blizzard", 60, true), (38, "spacial-rend", 70, false)
            })
            {
                var (w, _, foe) = Setup(card, new[] { "water", "water", "fire" });
                var lorelei = Real(w, "p1", K(125), "hand");
                w.Engine.RebaselineInvariants();
                w.Engine.Act(new PlayTrainerAction("p1", lorelei.InstanceId));
                Attack(w, attack);
                Assert.Equal(baseDamage + (eligible ? 30 : 0), foe.Damage);
                w.Engine.Act(new EndTurnAction("p2"));
                Attack(w, attack);
                Assert.Equal(baseDamage * 2 + (eligible ? 30 : 0), foe.Damage);
            }
        });
        Test("C1 Lorelei boosts every opposing Pokémon hit by Lapras, Dewgong, and Cloyster", () =>
        {
            foreach (bool hitActive in new[] { false, true })
            {
                var (w, _, active) = Setup(37, E("water", 1), foeBench: 2, ownBench: 1);
                var bench = w.P2.Bench[0];
                PlayLorelei(w);
                Attack(w, "ice-blade");
                w.Engine.Load(w.Engine.Save());
                var target = hitActive ? active : bench;
                w.Engine.Act(new SubmitChoiceAction("p1", ForInstance(w, target)));
                Assert.Equal(hitActive ? 50 : 0, w.P2.Active!.Damage);
                Assert.Equal(hitActive ? 0 : 50, w.P2.Bench[0].Damage);
                Assert.Equal(0, w.P2.Bench[1].Damage);
                Assert.Equal(0, w.P1.Bench[0].Damage);
            }
            foreach (bool hitActive in new[] { false, true })
            {
                var (w, _, active) = Setup(33, E("water", 3), foeBench: 3);
                var bench = w.P2.Bench;
                PlayLorelei(w);
                Attack(w, "dual-blizzard");
                var chosen = hitActive ? active : bench[1];
                w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstances(w.S.PendingChoice!.ContextId,
                    new[] { bench[0].InstanceId, chosen.InstanceId })));
                Assert.Equal(hitActive ? 90 : 0, active.Damage);
                Check.Seq(new[] { 90, hitActive ? 0 : 90, 0 }, bench.Select(c => c.Damage));
            }
            {
                var (w, _, active) = Setup(35, E("water", 3), foeBench: 3, ownBench: 1);
                PlayLorelei(w);
                Attack(w, "blizzard");
                Assert.Equal(90, active.Damage);
                Check.Seq(new[] { 50, 50, 50 }, w.P2.Bench.Select(c => c.Damage));
                Assert.Equal(0, w.P1.Bench[0].Damage);
                w.Engine.Act(new EndTurnAction("p2"));
                Attack(w, "blizzard");
                Assert.Equal(150, active.Damage);
                Check.Seq(new[] { 70, 70, 70 }, w.P2.Bench.Select(c => c.Damage));
            }
        });
        Test("Review searches return exactly one eligible card to the attacker's hand", () =>
        {
            foreach (var (key, attack, cost, hit) in new[]
            {
                ("B1a:B1a-030", "lead", "psychic", "C1:C1-128"),
                (K(102), "find-a-friend", "water", K(105)),
                (K(107), "signs-of-evolution", "water", K(60))
            })
            {
                foreach (bool eligible in new[] { false, true })
                {
                    var w = Table();
                    Real(w, "p1", key, "active", cost);
                    w.Put("p2", "Big", "active");
                    w.P1.Deck.Clear();
                    var decoy = Real(w, "p1", K(16), "deck");
                    var wanted = eligible ? Real(w, "p1", hit, "deck") : null;
                    w.Engine.RebaselineInvariants();
                    Attack(w, attack);
                    Assert.Equal(eligible ? 1 : 0, w.P1.Hand.Count);
                    if (eligible) Assert.Equal(wanted!.InstanceId, w.P1.Hand.Single().InstanceId);
                    Assert.Equal(decoy.InstanceId, w.P1.Deck.Single().InstanceId);
                }
            }
        });
        Test("C1 Amoonguss reveals only the card it shuffles back", () =>
        {
            var (w, _, foe) = Setup(12, new[] { "grass", "fire" });
            var first = Real(w, "p2", K(16), "hand");
            var second = Real(w, "p2", K(18), "hand");
            var own = Real(w, "p1", K(29), "hand");
            w.Engine.RebaselineInvariants();
            Attack(w, "astonish");
            Assert.Equal(50, foe.Damage);
            var revealed = new[] { first, second }.Single(c => w.P2.Deck.Contains(c));
            var untouched = new[] { first, second }.Single(c => c != revealed);
            Assert.True(w.P2.Hand.Contains(untouched));
            Assert.True(w.P1.Hand.Contains(own));
            foreach (string player in new[] { "p1", "p2" })
            {
                var shown = w.Events.GetLogFor(player).Single(e => e.Type == "CardsShuffledIntoDeck");
                var serialized = System.Text.Json.JsonSerializer.Serialize(shown.Payload);
                Assert.True(serialized.Contains(revealed.InstanceId, StringComparison.Ordinal));
                Assert.False(serialized.Contains(untouched.DefinitionKey, StringComparison.Ordinal));
            }
        });
        Test("C1 Palkia discards only the opponent's Stadium", () =>
        {
            foreach (string? owner in new[] { null, "p1", "p2" })
            {
                var (w, _, foe) = Setup(38, new[] { "water", "water", "fire" });
                var stadium = owner == null ? null : Real(w, owner, K(131), "hand");
                if (stadium != null)
                {
                    w.S.ActivePlayerId = owner;
                    w.Engine.Act(new PlayTrainerAction(owner!, stadium.InstanceId));
                }
                Attack(w, "spacial-rend");
                Assert.Equal(70, foe.Damage);
                Assert.True(w.S.PendingChoice == null);
                Assert.Equal(owner == "p1" ? stadium?.InstanceId : null, w.S.StadiumInPlay?.InstanceId);
                Assert.Equal(owner == "p2", w.P2.Discard.Any(c => c.InstanceId == stadium?.InstanceId));
            }
        });
        Test("C1 Max Repel lets the opponent choose the replacement", () =>
        {
            foreach (bool stage2 in new[] { false, true })
            {
                var w = Table();
                w.Put("p1", "Big", "active");
                var old = Real(w, "p2", K(stage2 ? 3 : 2), "active");
                var first = w.Put("p2", "Water", "bench");
                var second = w.Put("p2", "Fire", "bench");
                var item = Real(w, "p1", K(121), "hand");
                w.Engine.RebaselineInvariants();
                try { w.Engine.Act(new PlayTrainerAction("p1", item.InstanceId)); }
                catch (RuleViolation) when (!stage2)
                {
                    Assert.True(w.P1.Hand.Contains(item));
                }
                if (stage2)
                {
                    Assert.Equal("p2", w.S.PendingChoice!.PlayerId);
                    Check.Throws<RuleViolation>(() => w.Engine.Act(new SubmitChoiceAction("p1", ForInstance(w, second))));
                    w.Engine.Act(new SubmitChoiceAction("p2", ForInstance(w, second)));
                    Assert.Equal(second.InstanceId, w.P2.Active!.InstanceId);
                    Assert.True(w.P2.Bench.Contains(old) && w.P2.Bench.Contains(first));
                }
                else
                {
                    Assert.True(w.S.PendingChoice == null);
                    Assert.Equal(old.InstanceId, w.P2.Active!.InstanceId);
                    Assert.True(w.P1.Hand.Contains(item));
                }
            }
        });
        Test("C1 Blue's Provocation requires a named Pokémon and lets its player choose", () =>
        {
            var w = Table();
            w.Put("p1", "Big", "active");
            var old = w.Put("p2", "Water", "active");
            w.Put("p2", "Water", "bench");
            var chosen = w.Put("p2", "Fire", "bench");
            var supporter = Real(w, "p1", K(126), "hand");
            w.Engine.RebaselineInvariants();
            PlayAfterRequirement(w, supporter, () => Real(w, "p1", K(18), "bench"));
            Assert.Equal("p1", w.S.PendingChoice!.PlayerId);
            w.Engine.Act(new SubmitChoiceAction("p1", ForInstance(w, chosen)));
            Assert.Equal(chosen.InstanceId, w.P2.Active!.InstanceId);
            Assert.True(w.P2.Bench.Contains(old));
        });
        Test("C1 Poké Mart Guy draws only the listed Items", () =>
        {
            foreach (bool hasEnough in new[] { false, true })
            {
                var w = Table();
                w.Put("p1", "Big", "active");
                w.Put("p2", "Big", "active");
                w.P1.Deck.Clear();
                var decoy = Real(w, "p1", K(16), "deck");
                var eligible = new List<CardInstance> { Real(w, "p1", K(120), "deck") };
                if (hasEnough) { eligible.Add(Real(w, "p1", K(121), "deck")); eligible.Add(Real(w, "p1", K(122), "deck")); }
                var supporter = Real(w, "p1", K(129), "hand");
                w.Engine.RebaselineInvariants();
                w.Engine.Act(new PlayTrainerAction("p1", supporter.InstanceId));
                Assert.Equal(hasEnough ? 2 : 1, w.P1.Hand.Count);
                Assert.True(w.P1.Hand.All(eligible.Contains));
                Assert.True(w.P1.Deck.Contains(decoy));
            }
        });
        Test("C1 Rising Star checks three types and lets its player choose", () =>
        {
            var w = Table();
            var old = w.Put("p1", "Water", "active");
            var chosen = w.Put("p1", "Fire", "bench");
            w.Put("p2", "Grass", "active");
            var supporter = Real(w, "p1", K(130), "hand");
            w.Engine.RebaselineInvariants();
            PlayAfterRequirement(w, supporter, () => w.Put("p1", "Grass", "bench"));
            Assert.Equal("p1", w.S.PendingChoice!.PlayerId);
            w.Engine.Act(new SubmitChoiceAction("p1", ForInstance(w, chosen)));
            Assert.Equal(chosen.InstanceId, w.P1.Active!.InstanceId);
            Assert.True(w.P1.Bench.Contains(old));
        });
        Test("C1 Abandoned Station gives each player one coin flip on their turn", () =>
        {
            var w = Table();
            w.Put("p1", "Big", "active");
            w.Put("p2", "Big", "active");
            var stadium = Real(w, "p1", K(131), "hand");
            w.Engine.RebaselineInvariants();
            w.Engine.Act(new PlayTrainerAction("p1", stadium.InstanceId));
            Assert.Equal(stadium.InstanceId, w.S.StadiumInPlay!.InstanceId);
            foreach (var (player, heads) in new[] { ("p1", true), ("p2", false) })
            {
                var use = new UseAbilityAction(player, stadium.InstanceId, "abandoned-station");
                int before = w.S.Player(player).Hand.Count;
                w.Rng.Coins.Enqueue(heads);
                w.Engine.Act(use);
                Assert.Equal(before + (heads ? 1 : 0), w.S.Player(player).Hand.Count);
                Check.Throws<RuleViolation>(() => w.Engine.Act(use));
                if (player == "p1") w.Engine.Act(new EndTurnAction(player));
            }
        });
        Test("C1 Melmetal reduces attack damage on friendly Metal Pokémon and does not stack", () =>
        {
            foreach (var (metal, copies, damage) in new[] { (true, 0, 50), (true, 1, 30), (true, 2, 30), (false, 2, 50) })
            {
                var w = NewWorld(db => db.Add(World.Mon("MetalTarget", "metal", 200)));
                w.Put("p1", "Striker", "active");
                var defender = w.Put("p2", metal ? "MetalTarget" : "Big", "active");
                for (int i = 0; i < copies; i++) Real(w, "p2", K(97), "bench");
                w.Engine.RebaselineInvariants();
                P1Attacks(w, "hit");
                Assert.Equal(damage, defender.Damage);
            }
        });
        Test("C1 Zangoose blocks multiple Special Conditions without preventing attack damage", () =>
        {
            var w = Table();
            Real(w, "p1", K(83), "active", "darkness");
            var zangoose = Real(w, "p2", K(112), "active");
            w.Engine.RebaselineInvariants();
            Attack(w, "twilight-poison");
            Assert.Equal(50, zangoose.Damage);
            Assert.Equal(0, zangoose.StatusConditions.Count);
        });
        Test("C1 Super Potion discards Energy only when it heals damage", () =>
        {
            foreach (int damage in new[] { 0, 20, 60 })
            {
                var w = Table();
                var mon = Real(w, "p1", "t:Dummy", "active", "fire", "water");
                Real(w, "p2", "t:Dummy", "active");
                mon.Damage = damage;
                var potion = Real(w, "p1", K(120), "hand");
                w.Engine.RebaselineInvariants();
                try { w.Engine.Act(new PlayTrainerAction("p1", potion.InstanceId)); }
                catch (RuleViolation) when (damage == 0) { }
                Assert.Equal(Math.Max(0, damage - 40), mon.Damage);
                Assert.Equal(damage > 0 ? 1 : 2, mon.AttachedEnergy.Count);
                Assert.Equal(damage > 0 ? 1 : 0, w.P1.EnergyDiscard.Count);
            }
        });
        Test("C1 Full Heal removes every Special Condition from the Active only", () =>
        {
            var w = Table();
            var active = Real(w, "p1", "t:Dummy", "active");
            var opponent = Real(w, "p2", "t:Dummy", "active");
            active.StatusConditions.Add(StatusCondition.Poisoned);
            active.StatusConditions.Add(StatusCondition.Asleep);
            opponent.StatusConditions.Add(StatusCondition.Poisoned);
            var heal = Real(w, "p1", K(122), "hand");
            w.Engine.RebaselineInvariants();
            w.Engine.Act(new PlayTrainerAction("p1", heal.InstanceId));
            Assert.Equal(0, active.StatusConditions.Count);
            Assert.True(opponent.StatusConditions.Contains(StatusCondition.Poisoned));
            Assert.True(w.P1.Discard.Any(c => c.InstanceId == heal.InstanceId));
        });
        Test("Rika attaches two Fighting Energy to the chosen Whiscash or Paldean Clodsire", () =>
        {
            var w = Table();
            var whiscash = Real(w, "p1", K(78), "active");
            var clodsire = Real(w, "p1", K(74), "bench");
            var other = w.Put("p1", "Fire", "bench");
            w.Put("p2", "Fire", "active");
            var rika = Real(w, "p1", K(128), "hand");
            w.Engine.RebaselineInvariants();

            w.Engine.Act(new PlayTrainerAction("p1", rika.InstanceId));
            Assert.Equal("p1", w.S.PendingChoice!.PlayerId);
            Check.Throws<RuleViolation>(() => w.Engine.Act(new SubmitChoiceAction("p1", ForInstance(w, other))));
            w.Engine.Act(new SubmitChoiceAction("p1", ForInstance(w, clodsire)));
            Check.Seq(new[] { "fighting", "fighting" }, clodsire.AttachedEnergy);
            Assert.Equal(0, whiscash.AttachedEnergy.Count);
            Assert.Equal(0, other.AttachedEnergy.Count);
            Assert.True(w.Log("EnergyAttached").Count(e => e.Data is PocketEngine.Events.EnergyAttached a
                && a.InstanceId == clodsire.InstanceId && a.Source == "energyZone") == 2);
        });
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

    private static void PlayLorelei(World w)
    {
        var card = Real(w, "p1", K(125), "hand");
        w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
    }
}
