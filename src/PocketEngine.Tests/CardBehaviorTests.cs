using PocketEngine.Actions;
using PocketEngine.Targeting;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// What every promoted card DOES, one row per attack, ability or Trainer (review plan, A10). A row plays the real card file against a fixed board and asserts what a player would see: the damage, the coins'
/// effect, the Energy that moved, the healing. It replaces "a test file mentions the card" as the evidence that a card was reviewed by playing it.
///
/// The rules of the table:
///  - every element of every card in <see cref="C1PromotedCardTests.Cards"/> has exactly one entry: a <see cref="Row"/> here, or an <see cref="Elsewhere"/> that names the dedicated test that covers it (and that test must exist);
///  - a row that makes no assertion fails (<see cref="Assert.Count"/>), so a row cannot be a placeholder;
///  - an element is an attack's or ability's id, or "play" for a Trainer.
/// `tools/ReviewCards promote` reads this file: a card with effects is promoted only when each of its elements has a `Row(` or `Elsewhere(` entry here (see docs/reviewing-cards.md).
/// </summary>
public static class CardBehaviorTests
{
    private sealed record Entry(string Card, string Element, string Says, Action? Run, string? Test);
    private static readonly List<Entry> Entries = new();
    private static Entry Row(string card, string element, string says, Action run) { var e = new Entry(card, element, says, run, null); Entries.Add(e); return e; }
    private static void Elsewhere(string card, string element, string testTitleFragment) => Entries.Add(new Entry(card, element, "", null, testTitleFragment));

    // ------------------------------------------------------------------ the board a row plays on

    /// <summary>`mon` (a real card) in the Active Spot with `energy` attached, against a 2000-HP Dummy with a Bench of two on each side; p1 to act in the Action phase. Coins are scripted by `coins` (true = heads).</summary>
    private sealed class Duel
    {
        public World W; public CardInstance Me, Foe;
        public Duel(string mon, string[]? energy, params bool[] coins)
        {
            W = NewWorld(db => db.Add(World.Mon("Dummy", "colorless", 2000)));
            Me = Real(W, "p1", KeyOf(mon), "active", energy ?? Array.Empty<string>());
            Real(W, "p1", "t:Dummy", "bench"); Real(W, "p1", "t:Dummy", "bench");
            Foe = Real(W, "p2", "t:Dummy", "active"); Real(W, "p2", "t:Dummy", "bench"); Real(W, "p2", "t:Dummy", "bench");
            for (int i = 0; i < 3; i++) { Real(W, "p1", "t:Dummy", "deck"); Real(W, "p2", "t:Dummy", "deck"); }
            foreach (var c in coins) W.Rng.Coins.Enqueue(c);
            W.Engine.RebaselineInvariants();
            W.S.ActivePlayerId = "p1"; W.S.Phase = TurnPhase.Action;
        }
        public Duel Attack(string id) { W.Engine.Act(new AttackAction("p1", id)); Settle(); return this; }
        public void Settle() { for (int i = 0; i < 20 && W.S.PendingChoice != null; i++) W.Engine.Act(W.Engine.GenerateLegalActions(W.S.PendingChoice!.PlayerId).OfType<SubmitChoiceAction>().First()); }
    }
    private static readonly string[] Plenty = { "grass", "grass", "grass", "grass", "grass" };
    /// <summary>The promoted print of a card (several sets print a card of the same name, with different attacks).</summary>
    /// <summary>A card is named in a row by its name, or by its id ("A3a-021") when another promoted card has the same name (Zeraora, Pawmi: the same name is printed in several sets). A name that two promoted cards share is refused, so a row can never silently play the wrong print.</summary>
    private static string KeyOf(string cardRef)
    {
        var byId = Promoted.Where(c => string.Equals(c.Key[(c.Key.IndexOf(':') + 1)..], cardRef, StringComparison.OrdinalIgnoreCase)).ToList();
        if (byId.Count == 1) return byId[0].Key;
        var byName = Promoted.Where(c => c.Name == cardRef).ToList();
        if (byName.Count > 1) throw new InvalidOperationException($"\"{cardRef}\" is the name of {byName.Count} promoted cards ({string.Join(", ", byName.Select(c => c.Key))}); name the card by its id in the row, e.g. \"{byName[0].Key[(byName[0].Key.IndexOf(':') + 1)..]}\"");
        if (byName.Count == 0) throw new InvalidOperationException($"\"{cardRef}\" is neither the name nor the id of a promoted card");
        return byName[0].Key;
    }
    /// <summary>Every promoted set, newest last, including the remaining Round 5 mechanic prints.</summary>
    private static IEnumerable<(string Key, string Name, bool Trainer)> Promoted => C1PromotedCardTests.Cards.Concat(Round3PromotedCardTests.Cards).Concat(Round4PromotedCardTests.Cards).Concat(Round5PromotedCardTests.Cards).Concat(Round6PromotedCardTests.Cards).Concat(Round7PromotedCardTests.Cards).Concat(Round8PromotedCardTests.Cards).Concat(Round9PromotedCardTests.Cards).Concat(Round10PromotedCardTests.Cards);
    /// <summary>Energy that pays for `attack` of `mon` exactly: its own types, and Grass for each Colorless.</summary>
    private static string[] Pay(string mon, string attack) => TestData.All.Get(KeyOf(mon)).Pokemon!.Attacks.First(a => a.Id == attack).Cost.Select(t => t == "colorless" ? "grass" : t).ToArray();
    /// <summary>`tool` (a real card) attached to the Active Pokemon of the duel, as if it had been played.</summary>
    private static void AttachTool(Duel d, string tool)
    {
        var t = Real(d.W, "p1", KeyOf(tool), "hand"); d.W.P1.Hand.Remove(t); d.Me.AttachedTools.Add(new CardRef(t.InstanceId, t.DefinitionKey)); d.W.Engine.RebaselineInvariants();
    }
    private static string[] Of(string type, int n = 5) => Enumerable.Repeat(type, n).ToArray();

    private static CardInstance PlayTool(Duel d, string key)
    {
        var card = Real(d.W, "p1", key, "hand");
        d.W.Engine.RebaselineInvariants();
        d.W.Engine.Act(new PlayTrainerAction("p1", card.InstanceId, Pick(d.Me)));
        return card;
    }

    private static Action ExtraEnergyDamage(string card, string attack, string type, int cost, int extra, int damage, int bonus) => () =>
    {
        var below = new Duel(card, Of(type, cost + extra - 1).Append("water").ToArray()).Attack(attack);
        Assert.Equal(damage, below.Foe.Damage, "one short, with an extra Energy of another type");
        var meets = new Duel(card, Of(type, cost + extra)).Attack(attack);
        Assert.Equal(damage + bonus, meets.Foe.Damage, "exactly enough matching Energy");
    };

    private static Action ChargeFromZone(string card, string attack, string payment, string type) => () =>
    {
        var d = new Duel(card, new[] { payment });
        d.W.P1.NextEnergy = "fire";
        d.W.P1.EnergyDiscard.Add(type);
        d.Attack(attack);
        Check.Seq(new[] { payment, type }, d.Me.AttachedEnergy);
        Check.Seq(new[] { type }, d.W.P1.EnergyDiscard);
        Assert.True(d.W.Log("EnergyAttached").Any(e => e.Data is PocketEngine.Events.EnergyAttached a
            && a.InstanceId == d.Me.InstanceId && a.EnergyType == type && a.Source == "energyZone"));
        Assert.Equal(0, d.Foe.Damage);
    };

    private static Action DiscardsOwnEnergy(string card, string attack, int damage, string[] energy, string[] discarded) => () =>
    {
        var d = new Duel(card, energy);
        d.Foe.AttachedEnergy.Add("water");
        d.Attack(attack);
        Assert.Equal(damage, d.Foe.Damage);
        Check.Seq(discarded.Order(), d.W.P1.EnergyDiscard.Order());
        Check.Seq(energy.Order(), d.Me.AttachedEnergy.Concat(d.W.P1.EnergyDiscard).Order());
        Check.Seq(new[] { "water" }, d.Foe.AttachedEnergy);
    };

    private static Action HealingAttack(string card, string attack, int damage, int healing, string[] energy) => () =>
    {
        foreach (int prior in new[] { 0, 5, 30 })
        {
            var d = new Duel(card, energy);
            d.Me.Damage = prior;
            var bench = d.W.P1.Bench[0];
            bench.Damage = 20;
            d.Attack(attack);
            Assert.Equal(damage, d.Foe.Damage);
            Assert.Equal(Math.Max(0, prior - healing), d.Me.Damage);
            Assert.Equal(20, bench.Damage);
        }
    };

    private static Action StatusAttack(string card, string attack, int damage, StatusCondition status, string[] energy) => () =>
    {
        var d = new Duel(card, energy);
        Assert.Equal(damage, DirectDamage(P1Attacks(d.W, attack), d.Me, d.Foe));
        Assert.True(d.Foe.StatusConditions.Contains(status));
        Assert.True(d.W.P2.Bench.All(p => p.StatusConditions.Count == 0));
    };

    private static int DirectDamage(StateTransition result, CardInstance source, CardInstance target) =>
        result.Events.Select(e => e.Data).OfType<PocketEngine.Events.DamageApplied>()
            .Where(e => e.SourceInstanceId == source.InstanceId && e.InstanceId == target.InstanceId).Sum(e => e.Amount);

    private static Action ParalysisCoin(string card, string attack, int damage, string[] energy) => () =>
    {
        foreach (bool heads in new[] { false, true })
        {
            var d = new Duel(card, energy, heads).Attack(attack);
            Assert.Equal(damage, d.Foe.Damage);
            Assert.Equal(heads, d.Foe.StatusConditions.Contains(StatusCondition.Paralyzed));
            d.W.Engine.Act(new EndTurnAction("p2"));
            Assert.False(d.Foe.StatusConditions.Contains(StatusCondition.Paralyzed));
        }
    };

    private static Action GuardNextTurn(string card, string attack, int damage, string[] energy) => () =>
    {
        var d = new Duel(card, energy);
        var striker = d.W.Put("p2", "Striker", "active");
        d.Attack(attack);
        Assert.Equal(damage, striker.Damage);
        Assert.Equal(20, DirectDamage(d.W.Engine.Act(new AttackAction("p2", "hit")), striker, d.Me));
        d.W.Engine.Act(new EndTurnAction("p1"));
        Assert.Equal(50, DirectDamage(d.W.Engine.Act(new AttackAction("p2", "hit")), striker, d.Me));
    };

    private static Action NextTurnDamage(string card, string[] energy, int damage) => () =>
    {
        var d = new Duel(card, energy);
        Assert.Equal(damage, DirectDamage(P1Attacks(d.W, "overdrive-smash"), d.Me, d.Foe));
        d.W.Engine.Act(new EndTurnAction("p2"));
        Assert.Equal(damage * 2, DirectDamage(P1Attacks(d.W, "overdrive-smash"), d.Me, d.Foe));
        d.W.Engine.Act(new EndTurnAction("p2"));
        d.W.Engine.Act(new EndTurnAction("p1"));
        d.W.Engine.Act(new EndTurnAction("p2"));
        Assert.Equal(damage, DirectDamage(P1Attacks(d.W, "overdrive-smash"), d.Me, d.Foe));
    };

    private static Action RetaliatingTool(string key, bool poison) => () =>
    {
        foreach (bool active in new[] { false, true })
        {
            var d = new Duel("A2-061", Array.Empty<string>());
            var tool = PlayTool(d, key);
            if (!active)
            {
                d.W.P1.Active = d.W.P1.Bench[0];
                d.W.P1.Bench[0] = d.Me;
            }
            var attacker = d.W.Put("p2", "Striker", "active");
            d.W.Engine.Act(new EndTurnAction("p1"));
            d.W.Engine.Act(new AttackAction("p2", "hit"));
            Assert.Equal(tool.InstanceId, d.Me.AttachedTools.Single().InstanceId);
            Assert.Equal(active && poison, attacker.StatusConditions.Contains(StatusCondition.Poisoned));
            Assert.Equal(!active ? 0 : poison ? 10 : 20, attacker.Damage);
        }
    };

    /// <summary>The attack does exactly `damage` to the Defending Pokemon (nothing else is checked).</summary>
    private static Action Hits(string mon, string attack, int damage, string[]? energy = null) => () =>
    {
        var d = new Duel(mon, energy ?? Pay(mon, attack)).Attack(attack);
        Assert.Equal(damage, d.Foe.Damage, $"{mon}: {attack}");
        Assert.Equal(0, d.Me.Damage + d.W.P1.Bench.Sum(b => b.Damage) + d.W.P2.Bench.Sum(b => b.Damage), "a plain attack hurts nobody else");
    };

    /// <summary>A "flip 2 coins, N damage for each heads" attack, for 2 heads, 1 head and none.</summary>
    private static Action PerHeads(string mon, string attack, int each) => () =>
    {
        foreach (var (coins, heads) in new[] { (new[] { true, true }, 2), (new[] { false, true }, 1), (new[] { false, false }, 0) })
        {
            var d = new Duel(mon, Pay(mon, attack), coins).Attack(attack);
            Assert.Equal(each * heads, d.Foe.Damage, $"{mon}: {attack} with {heads} heads");
            Assert.Equal(2, d.W.Log("CoinsFlipped").Sum(e => ((PocketEngine.Events.CoinsFlipped)e.Data!).Coins), "two coins");
        }
    };

    /// <summary>"Flip N coins, `each` damage for each heads": all heads, none, and one in between.</summary>
    private static Action CoinsEach(string mon, string attack, int each, int coins) => () =>
    {
        foreach (int heads in new[] { coins, 0, 1 })
        {
            var flips = Enumerable.Range(0, coins).Select(i => i < heads).ToArray();
            var d = new Duel(mon, Pay(mon, attack), flips).Attack(attack);
            Assert.Equal(each * heads, d.Foe.Damage, $"{mon}: {attack} with {heads} heads of {coins}");
        }
    };

    /// <summary>"`damage`, and `bonus` more on heads".</summary>
    private static Action HeadsBonus(string mon, string attack, int damage, int bonus) => () =>
    {
        foreach (bool heads in new[] { true, false })
        {
            var d = new Duel(mon, Pay(mon, attack), heads).Attack(attack);
            Assert.Equal(heads ? damage + bonus : damage, d.Foe.Damage, heads ? "heads" : "tails");
        }
    };

    /// <summary>"Flip a coin. If tails, this attack does nothing."</summary>
    private static Action NothingOnTails(string mon, string attack, int damage) => () =>
    {
        foreach (bool heads in new[] { true, false })
        {
            var d = new Duel(mon, Pay(mon, attack), heads).Attack(attack);
            Assert.Equal(heads ? damage : 0, d.Foe.Damage, heads ? "heads: the attack's damage" : "tails: nothing");
        }
    };

    /// <summary>"`damage`; during your opponent's next turn this Pokemon takes `less` less from attacks": the Striker's hit is `less` under what it does once that turn is over.</summary>
    private static Action TakesLessNextTurn(string card, string attack, int damage, int less) => () =>
    {
        var d = new Duel(card, Pay(card, attack));
        var striker = d.W.Put("p2", "Striker", "active");
        d.Attack(attack);
        Assert.Equal(damage, striker.Damage, "the attack's damage");
        int guarded = DirectDamage(d.W.Engine.Act(new AttackAction("p2", "hit")), striker, d.Me);
        d.W.Engine.Act(new EndTurnAction("p1"));
        int later = DirectDamage(d.W.Engine.Act(new AttackAction("p2", "hit")), striker, d.Me);
        Assert.Equal(later - less, guarded, $"{less} less during the opponent's next turn only");
    };

    /// <summary>"Flip a coin. If heads, during your opponent's next turn, prevent all damage from - and effects of - attacks done to this Pokemon" (Dive).</summary>
    private static Action Dive(string card, int damage) => () =>
    {
        foreach (bool heads in new[] { true, false })
        {
            var d = new Duel(card, Pay(card, "dive"), heads);
            var striker = d.W.Put("p2", "Striker", "active");
            d.Attack("dive");
            Assert.Equal(damage, striker.Damage, "the attack's damage");
            int taken = DirectDamage(d.W.Engine.Act(new AttackAction("p2", "hit")), striker, d.Me);
            Assert.Equal(heads, taken == 0, heads ? "heads: no damage next turn" : "tails: the hit lands");
        }
    };

    static CardBehaviorTests()
    {
        // Trainer coverage from the dedicated behavior suites.
        Elsewhere("A2B-069", "play", "Iono: each player shuffles their own hand into the deck and draws as many cards as they shuffled");
        Elsewhere("A3-150", "play", "Kiawe: attaches 2 Fire Energy to the chosen Marowak/Turtonator");
        Elsewhere("A3-152", "play", "Lana: needs Araquanid in play");
        Elsewhere("A3B-066", "play", "Eevee Bag, option 1: +10 damage this turn, only for Pokemon that evolve from Eevee");
        Elsewhere("A4-153", "play", "Steel Apron: the standing halves still hold");
        Elsewhere("A4-155", "play", "Rescue Scarf: Knocked Out by an attack, the Pokemon goes to the hand");
        Elsewhere("B1-218", "play", "Sitrus Berry: at the end of the turn, at half HP or less it heals 30 and is discarded");
        Elsewhere("B1-219", "play", "Heavy Helmet: -20 from attacks only while the holder's Retreat Cost is 3 or more");
        Elsewhere("B1a-069", "play", "Serena: puts a random Mega ex from the deck into the hand, and nothing else");
        Elsewhere("B2-145", "play", "Lucky Ice Pop: damage healed and heads: the card comes back to the hand");
        Elsewhere("B2-151", "play", "Juggler: needs 3 different TYPES OF ENERGY");
        Elsewhere("B2-152", "play", "Piers: needs Galarian Obstagoon in play");
        Elsewhere("B2A-088", "play", "Team Star Grunt: exactly ONE random Energy is discarded");
        Elsewhere("B2B-065", "play", "Nasty Notice: the opponent discards down to 4 cards, choosing which");
        Elsewhere("B2B-066", "play", "Maintenance: unplayable with fewer than 2 OTHER cards in hand");
        Elsewhere("B2b-068", "play", "Calem: draws one card per Mega ex in play, mine and theirs, on the Active Spot and the Bench");
        Elsewhere("B3-147", "play", "Field Blower: one question offers my Tool, their Tool and the Stadium");
        Elsewhere("B3b-066", "play", "Elesa: every Tool on every Pokemon of both players goes to its OWNER's hand");
        Elsewhere("B4-150", "play", "Psychic: needs the Active Pokemon to have an attack NAMED Psychic");
        Elsewhere("B4-151", "play", "Drayden: Draco Meteor chooses five times instead of four");
        Elsewhere("B4A-071", "play", "Team Rocket's Boss: shows their hand and puts the Basic Pokemon you pick from it onto THEIR Bench");

        // Deck, switching, and Stadium effects.
        Elsewhere("B1a-030", "lead", "Review searches return exactly one eligible card to the attacker's hand");
        Elsewhere("C1-012", "astonish", "C1 Amoonguss reveals only the card it shuffles back");
        Elsewhere("C1-038", "spacial-rend", "C1 Palkia discards only the opponent's Stadium");
        Elsewhere("C1-092", "roar-of-time", "C1 Dialga Roar of Time: 70 damage, then the top card of the OPPONENT's deck is discarded");
        Elsewhere("C1-102", "find-a-friend", "Review searches return exactly one eligible card to the attacker's hand");
        Elsewhere("C1-107", "signs-of-evolution", "Review searches return exactly one eligible card to the attacker's hand");
        Elsewhere("C1-121", "play", "C1 Max Repel lets the opponent choose the replacement");
        Elsewhere("C1-126", "play", "C1 Blue's Provocation requires a named Pokémon and lets its player choose");
        Elsewhere("C1-129", "play", "C1 Poké Mart Guy draws only the listed Items");
        Elsewhere("C1-130", "play", "C1 Rising Star checks three types and lets its player choose");
        Elsewhere("C1-131", "play", "C1 Abandoned Station gives each player one coin flip on their turn");

        // Combat interactions and turn timing.
        Elsewhere("A1a-056", "rough-skin", "Poliwrath / Druddigon: 20 damage to the Attacking Pokemon, only while in the Active Spot");
        Row("A1a-056", "dragon-claw", "90 damage", Hits("A1a-056", "dragon-claw", 90));
        Row("A2-065", "overdrive-smash", "60 damage and a one-turn 60 damage bonus to the same move",
            NextTurnDamage("A2-065", new[] { "psychic", "psychic" }, 60));
        Elsewhere("A2-089", "head-smash", "Rampardos: 50 damage to itself only if the Defending Pokemon is Knocked Out by the attack");
        Row("A2-148", "play", "attaches and deals 20 to the Pokémon that attacks and damages its Active holder",
            RetaliatingTool("A2:A2-148", poison: false));
        Elsewhere("A3-022", "first-impression", "Golisopod: +60 only the turn it moved from the Bench to the Active Spot");
        Elsewhere("A3-039", "spike-armor", "Alolan Sandslash: the reaction lasts only through the opponent's next turn");
        Elsewhere("A3-054", "innards-out", "Pyukumuku: when Knocked Out in the Active Spot by an attack, 50 damage to the attacker");
        Row("A3-054", "sprinkle-water", "20 damage", Hits("A3-054", "sprinkle-water", 20));
        Row("A3-146", "play", "attaches and Poisons the Pokémon that attacks and damages its Active holder",
            RetaliatingTool("A3:A3-146", poison: true));
        Elsewhere("C1-005", "long-neck-hammering", "C1 Alolan Exeggutor ex Long-Neck Hammering: 100 to the Active, and 50 to exactly 1 random Benched Pokemon");
        Elsewhere("C1-024", "spinning-kick", "C1 Electrode Self-Destruct / Cinderace Spinning Kick: the attacker also damages itself");
        Row("C1-028", "rally-back", "70 damage, plus 70 after an attack Knock Out on the last opposing turn", () =>
        {
            foreach (bool knockout in new[] { false, true })
            {
                var d = new Duel("C1-028", new[] { "fire", "fire", "water" });
                var victim = d.W.Put("p1", knockout ? "Frail" : "Big", "active");
                d.W.P1.Bench[0] = d.Me;
                var attacker = d.W.Put("p2", "Striker", "active");
                d.W.Engine.Act(new EndTurnAction("p1"));
                d.W.Engine.Act(new AttackAction("p2", "hit"));
                if (knockout)
                {
                    Assert.Equal("p1", d.W.S.PendingChoice!.PlayerId);
                    d.W.Engine.Act(new SubmitChoiceAction("p1", ForInstance(d.W, d.Me)));
                }
                else
                {
                    Assert.Equal(victim.InstanceId, d.W.P1.Active!.InstanceId);
                    d.W.Engine.Act(new RetreatAction("p1", d.Me.InstanceId));
                }
                Assert.Equal(knockout ? 140 : 70, DirectDamage(P1Attacks(d.W, "rally-back"), d.Me, attacker));
            }
        });
        Elsewhere("C1-033", "dual-blizzard", "C1 Lapras and Dewgong damage only the selected opposing Pokémon");
        Elsewhere("C1-035", "blizzard", "C1 Cloyster Blizzard / Paldean Clodsire Earthquake: 20 to each Benched Pokemon");
        Elsewhere("C1-037", "ice-blade", "C1 Lapras and Dewgong damage only the selected opposing Pokémon");
        Elsewhere("C1-045", "self-destruct", "C1 Electrode Self-Destruct / Cinderace Spinning Kick: the attacker also damages itself");
        Elsewhere("C1-074", "earthquake", "C1 Cloyster Blizzard / Paldean Clodsire Earthquake: 20 to each Benched Pokemon");
        Row("C1-080", "reflexive-retaliation", "30 damage to the attacker when Lycanroc ex is damaged as the Active", () =>
        {
            foreach (bool active in new[] { true, false })
            {
                var d = new Duel("C1-080", Array.Empty<string>());
                if (!active)
                {
                    d.W.P1.Active = d.W.P1.Bench[0];
                    d.W.P1.Bench[0] = d.Me;
                }
                var attacker = d.W.Put("p2", "Striker", "active");
                d.W.Engine.Act(new EndTurnAction("p1"));
                var hit = d.W.Engine.Act(new AttackAction("p2", "hit"));
                Assert.Equal(50, DirectDamage(hit, attacker, d.W.P1.Active!));
                Assert.Equal(active ? 30 : 0, attacker.Damage);
            }
        });
        Row("C1-080", "slashing-claw", "70 damage", Hits("C1-080", "slashing-claw", 70));
        Elsewhere("C1-088", "foul-play", "C1 Zoroark copies the chosen attack, including after saving the choice");
        Row("C1-100", "draconic-meteor", "deals 250 to exactly one randomly selected opposing Pokémon", () =>
        {
            var d = new Duel("C1-100", new[] { "water", "lightning", "fire", "fire", "fire" });
            var opposing = new[] { d.Foe }.Concat(d.W.P2.Bench).ToArray();
            d.Attack("draconic-meteor");
            Assert.Equal(1, opposing.Count(p => p.Damage == 250));
            Assert.Equal(250, opposing.Sum(p => p.Damage));
            Assert.Equal(0, d.W.P1.Bench.Sum(p => p.Damage) + d.Me.Damage);
        });
        Row("C1-110", "overdrive-smash", "50 damage and a one-turn 50 damage bonus to the same move",
            NextTurnDamage("C1-110", new[] { "water" }, 50));
        Elsewhere("C1-125", "play", "C1 Lorelei boosts every opposing Pokémon hit by Lapras, Dewgong, and Cloyster");

        // Healing, status, and prevention.
        Row("A1a-016", "poison-claws", "30 damage and Poisons the defender",
            StatusAttack("A1a-016", "poison-claws", 30, StatusCondition.Poisoned, new[] { "fire" }));
        Row("A4-104", "guard-press", "20 damage and reduces the next opposing turn's attack damage by 30",
            GuardNextTurn("A4-104", "guard-press", 20, new[] { "fire", "water" }));
        Row("C1-001", "leech-seed", "30 damage and heals up to 10 from Bulbasaur",
            HealingAttack("C1-001", "leech-seed", 30, 10, new[] { "grass", "water" }));
        Row("C1-002", "leaf-drain", "50 damage and heals up to 20 from Ivysaur",
            HealingAttack("C1-002", "leaf-drain", 50, 20, new[] { "grass", "water", "fire" }));
        Row("C1-003", "sunny-heal", "heals 30 from your Active once per turn, with Venusaur on the Bench", () =>
        {
            var d = new Duel("C1-003", Array.Empty<string>());
            var active = d.W.P1.Bench[0];
            d.W.P1.Bench[0] = d.Me;
            d.W.P1.Active = active;
            d.Me.Damage = 20;
            active.Damage = 60;
            var ability = new UseAbilityAction("p1", d.Me.InstanceId, "sunny-heal");
            d.W.Engine.Act(ability);
            Assert.Equal(30, active.Damage);
            Assert.Equal(20, d.Me.Damage);
            Check.Throws<RuleViolation>(() => d.W.Engine.Act(ability));
            d.W.Engine.Act(new EndTurnAction("p1"));
            d.W.Engine.Act(new EndTurnAction("p2"));
            d.W.Engine.Act(ability);
            Assert.Equal(0, active.Damage);
        });
        Row("C1-003", "solar-beam", "90 damage", Hits("C1-003", "solar-beam", 90));
        Row("C1-004", "nap", "heals up to 20 from Exeggcute and deals no damage",
            HealingAttack("C1-004", "nap", 0, 20, new[] { "water" }));
        Row("C1-013", "signal-beam", "60 damage and Confuses the defender",
            StatusAttack("C1-013", "signal-beam", 60, StatusCondition.Confused, new[] { "grass", "water", "water" }));
        Row("C1-027", "boundless-power", "130 damage and locks Armarouge's attack on its next turn", () =>
        {
            var d = new Duel("C1-027", Of("fire", 3)).Attack("boundless-power");
            Assert.Equal(130, d.Foe.Damage);
            d.W.Engine.Act(new EndTurnAction("p2"));
            Assert.False(d.W.Engine.GenerateLegalActions("p1").OfType<AttackAction>().Any());
            d.W.Engine.Act(new EndTurnAction("p1"));
            d.W.Engine.Act(new EndTurnAction("p2"));
            Assert.True(d.W.Engine.GenerateLegalActions("p1").OfType<AttackAction>().Any(a => a.AttackId == "boundless-power"));
        });
        Row("C1-029", "bubble", "10 damage and Paralysis only on heads", ParalysisCoin("C1-029", "bubble", 10, new[] { "water" }));
        Row("C1-039", "rock-head", "40 damage and reduces the next opposing turn's attack damage by 30",
            GuardNextTurn("C1-039", "rock-head", 40, new[] { "water", "fire" }));
        Row("C1-051", "soothing-lullaby", "30 damage and only two heads wake the defender at Checkup", () =>
        {
            foreach (var (coins, asleep) in new[] { (new[] { true, false }, true), (new[] { false, true }, true), (new[] { true, true }, false) })
            {
                var d = new Duel("C1-051", Of("psychic", 2), coins);
                d.Attack("soothing-lullaby");
                Assert.Equal(30, d.Foe.Damage);
                Assert.Equal(asleep, d.Foe.StatusConditions.Contains(StatusCondition.Asleep));
                Assert.True(d.W.Log("StatusApplied").Any(e => e.Data is PocketEngine.Events.StatusApplied));
            }
        });
        Row("C1-067", "dig", "10 damage; heads blocks damage and effects on the opponent's next turn", () =>
        {
            foreach (bool heads in new[] { false, true })
            {
                var d = new Duel("C1-067", new[] { "fighting" }, heads);
                var attacker = Real(d.W, "p2", "C1:C1-086", "active", "darkness", "darkness");
                d.W.Engine.RebaselineInvariants();
                d.Attack("dig");
                Assert.Equal(30, attacker.Damage, "Dig also applies Seviper's Fighting Weakness");
                var hit = d.W.Engine.Act(new AttackAction("p2", "venomous-fang"));
                Assert.Equal(heads ? 0 : 40, DirectDamage(hit, attacker, d.Me));
                Assert.Equal(!heads, hit.Events.Any(e => e.Data is PocketEngine.Events.StatusApplied status && status.InstanceId == d.Me.InstanceId));
                if (heads)
                {
                    d.W.Engine.Act(new EndTurnAction("p1"));
                    Assert.Equal(40, DirectDamage(d.W.Engine.Act(new AttackAction("p2", "venomous-fang")), attacker, d.Me));
                }
            }
        });
        Row("C1-081", "severe-gas", "Poisons the defender without direct damage",
            StatusAttack("C1-081", "severe-gas", 0, StatusCondition.Poisoned, new[] { "darkness" }));
        Row("C1-083", "twilight-poison", "50 damage and both Poison and Sleep", () =>
        {
            var d = new Duel("C1-083", new[] { "darkness" }, false);
            Assert.Equal(50, DirectDamage(P1Attacks(d.W, "twilight-poison"), d.Me, d.Foe));
            Assert.True(d.Foe.StatusConditions.Contains(StatusCondition.Poisoned));
            Assert.True(d.Foe.StatusConditions.Contains(StatusCondition.Asleep));
        });
        Row("C1-086", "venomous-fang", "40 damage and Poisons the defender",
            StatusAttack("C1-086", "venomous-fang", 40, StatusCondition.Poisoned, Of("darkness", 2)));
        Elsewhere("C1-097", "metal-scrum", "C1 Melmetal reduces attack damage on friendly Metal Pokémon and does not stack");
        Row("C1-097", "confront", "70 damage", Hits("C1-097", "confront", 70));
        Row("C1-111", "body-slam", "80 damage and Paralysis only on heads", ParalysisCoin("C1-111", "body-slam", 80, Of("water", 4)));
        Elsewhere("C1-112", "immunity", "C1 Zangoose blocks multiple Special Conditions without preventing attack damage");
        Row("C1-112", "claw-slash", "30 damage", Hits("C1-112", "claw-slash", 30));
        Elsewhere("C1-120", "play", "C1 Super Potion discards Energy only when it heals damage");
        Elsewhere("C1-122", "play", "C1 Full Heal removes every Special Condition from the Active only");

        // Damage and coin flips.
        Row("A1a-015", "venoshock", "40 extra damage only against a Poisoned defender", () =>
        {
            foreach (bool poisoned in new[] { false, true })
            {
                var d = new Duel("A1a-015", new[] { "fire" }, false);
                d.Foe.StatusConditions.Add(poisoned ? StatusCondition.Poisoned : StatusCondition.Asleep);
                Assert.Equal(poisoned ? 50 : 10, DirectDamage(P1Attacks(d.W, "venoshock"), d.Me, d.Foe));
                Assert.Equal(0, d.Me.Damage);
            }
        });
        Row("A2-098", "double-scratch", "20 damage per heads of two coins", PerHeads("A2-098", "double-scratch", 20));
        Row("A2-111", "metal-arms", "20 damage, plus 30 with a Tool", () =>
        {
            foreach (bool hasTool in new[] { false, true })
            {
                var d = new Duel("A2-111", new[] { "metal" });
                if (hasTool) PlayTool(d, "A2:A2-148");
                d.Attack("metal-arms");
                Assert.Equal(hasTool ? 50 : 20, d.Foe.Damage);
                Assert.Equal(hasTool ? 1 : 0, d.Me.AttachedTools.Count);
            }
        });
        Elsewhere("A2a-009", "power-link", "Carnivine: +30 damage while you have Arceus in play");
        Row("A2a-009", "vine-whip", "20 damage with no Arceus", Hits("A2a-009", "vine-whip", 20));
        Elsewhere("A3-112", "unseen-claw", "Muk / Salandit: bonus only against a Poisoned Pokemon; Absol: against any Special Condition");
        Row("B3-021", "knock-away", "20 damage, plus 30 on heads", () =>
        {
            foreach (bool heads in new[] { false, true })
            {
                var d = new Duel("B3-021", new[] { "fire", "water" }, heads);
                int before = d.W.Rng.ChanceCalls;
                d.Attack("knock-away");
                Assert.Equal(heads ? 50 : 20, d.Foe.Damage);
                Assert.Equal(1, d.W.Rng.ChanceCalls - before);
            }
        });
        Row("C1-019", "dynamite-steam", "110 damage per heads and applies Weakness to the total once", () =>
        {
            foreach (int heads in new[] { 0, 1, 2 })
            {
                var d = new Duel("C1-019", new[] { "fire", "fire", "fire", "water" }, Enumerable.Range(0, 2).Select(i => i < heads).ToArray());
                d.Attack("dynamite-steam");
                Assert.Equal(110 * heads, d.Foe.Damage);
            }
            var w = NewWorld(db => db.Add(new CardDefinition
            {
                Id = "FireWeak", Name = "FireWeak", CardType = CardType.Pokemon,
                Pokemon = new PokemonDefinition { Stage = PokemonStage.Basic, Hp = 500, Types = new() { "colorless" }, Weakness = "fire" }
            }));
            Real(w, "p1", "C1:C1-019", "active", "fire", "fire", "fire", "water");
            var foe = w.Put("p2", "FireWeak", "active");
            P1Attacks(w, "dynamite-steam");
            Assert.Equal(240, foe.Damage);
        });
        Row("C1-025", "bite", "30 damage", Hits("C1-025", "bite", 30));
        Row("C1-025", "feisty-flames", "50 damage, plus 70 if Fuecoco ex is damaged", () =>
        {
            foreach (int prior in new[] { 0, 10 })
            {
                var d = new Duel("C1-025", new[] { "fire", "water" });
                d.Me.Damage = prior;
                d.Attack("feisty-flames");
                Assert.Equal(prior > 0 ? 120 : 50, d.Foe.Damage);
                Assert.Equal(prior, d.Me.Damage);
            }
        });
        Elsewhere("C1-052", "do-the-wave", "C1 Alakazam Mind Jack / Wigglytuff Do the Wave: damage per Benched Pokemon");
        Elsewhere("C1-055", "mind-jack", "C1 Alakazam Mind Jack / Wigglytuff Do the Wave: damage per Benched Pokemon");
        Elsewhere("C1-063", "dress-up", "C1 Mimikyu Dress Up: 20, +30 with a Pokemon Tool attached");
        Row("C1-068", "triple-smash", "30 damage per heads of three coins", () =>
        {
            foreach (int heads in new[] { 0, 1, 2, 3 })
            {
                var d = new Duel("C1-068", new[] { "fighting" }, Enumerable.Range(0, 3).Select(i => i < heads).ToArray());
                int before = d.W.Rng.ChanceCalls;
                d.Attack("triple-smash");
                Assert.Equal(30 * heads, d.Foe.Damage);
                Assert.Equal(3, d.W.Rng.ChanceCalls - before);
            }
        });
        Elsewhere("C1-070", "megahorn", "C1 Megahorn / Skarmory / Hyper Lariat / Volcanion");
        Row("C1-084", "moonlit-raid", "30 damage, plus 50 against a Basic", () =>
        {
            var basic = new Duel("C1-084", new[] { "darkness" }).Attack("moonlit-raid");
            Assert.Equal(80, basic.Foe.Damage);
            var w = NewWorld();
            Real(w, "p1", "C1:C1-084", "active", "darkness");
            var evolved = Real(w, "p2", "C1:C1-082", "active");
            w.Engine.RebaselineInvariants();
            Assert.Equal(30, P1Attacks(w, "moonlit-raid").Dealt(evolved));
        });
        Elsewhere("C1-091", "shredding-claw", "C1 Megahorn / Skarmory / Hyper Lariat / Volcanion");
        Row("C1-095", "claws-of-the-sunne", "90 damage plus 30 per point you have scored", () =>
        {
            foreach (int points in new[] { 0, 1, 2 })
            {
                var d = new Duel("C1-095", Of("metal", 3));
                d.W.P1.Points = points;
                d.W.P2.Points = 2 - points;
                d.Attack("claws-of-the-sunne");
                Assert.Equal(90 + 30 * points, d.Foe.Damage);
                Assert.Equal(points, d.W.P1.Points);
            }
        });
        Elsewhere("C1-104", "clean-hit", "C1 Umbreon Moonlit Raid / Pidgeot Clean Hit: bonus damage by the Defending Pokemon's stage");
        Elsewhere("C1-118", "hyper-lariat", "C1 Megahorn / Skarmory / Hyper Lariat / Volcanion");

        // Energy and retreat.
        Elsewhere("A1a-006", "jungle-totem", "Serperior Jungle Totem doubles Grass Energy only for Grass Pokémon and does not stack");
        Row("A1a-006", "solar-beam", "70 damage", Hits("A1a-006", "solar-beam", 70));
        Row("A1a-009", "energy-whip", "20 damage, plus 70 with at least three extra Grass Energy",
            ExtraEnergyDamage("A1a-009", "energy-whip", "grass", 1, 3, 20, 70));
        Elsewhere("A2-053", "thunder-blast", "Yanmega ex and Magnezone discard Energy from themselves after the damage");
        Row("A2-056", "charge", "attaches one Lightning Energy from the Energy Zone",
            ChargeFromZone("A2-056", "charge", "lightning", "lightning"));
        Row("A2-057", "exciting-voltage", "40 damage, plus 80 with at least two extra Lightning Energy",
            ExtraEnergyDamage("A2-057", "exciting-voltage", "lightning", 2, 2, 40, 80));
        Elsewhere("A2-078", "levitate", "Giratina / Wimpod / Heatran: no Retreat Cost under their conditions");
        Row("A2-078", "spooky-shot", "70 damage", Hits("A2-078", "spooky-shot", 70));
        Elsewhere("A2-153", "play", "Volkner attaches 2 Lightning Energy from the Energy Discard Pile");
        Elsewhere("A2-154", "play", "Dawn moves 1 Energy from the Bench to the Active Pokemon");
        Elsewhere("A2a-013", "speed-link", "Giratina / Wimpod / Heatran: no Retreat Cost under their conditions");
        Row("A2a-013", "ragin-mad-strike", "40 damage, plus 40 if Heatran is damaged", () =>
        {
            foreach (int prior in new[] { 0, 10 })
            {
                var d = new Duel("A2a-013", new[] { "fire", "fire" });
                d.Me.Damage = prior;
                d.Attack("ragin-mad-strike");
                Assert.Equal(prior > 0 ? 80 : 40, d.Foe.Damage);
                Assert.Equal(prior, d.Me.Damage);
            }
        });
        Row("A2a-070", "power-blast", "100 damage and discards one random attached Energy",
            DiscardsOwnEnergy("A2a-070", "power-blast", 100, new[] { "fire", "water", "grass", "psychic" }, new[] { "grass" }));
        Elsewhere("A3-021", "wimp-out", "Giratina / Wimpod / Heatran: no Retreat Cost under their conditions");
        Row("A3-021", "gnaw", "30 damage", Hits("A3-021", "gnaw", 30));
        Elsewhere("A4-063", "feathery-cyclone", "Swanna: after the attack, moves its Energy to a chosen Benched Pokemon");
        Elsewhere("A4-151", "play", "Elemental Switch moves a Fire/Water/Lightning Energy from the Bench to the Active Pokemon");
        Row("A4-152", "play", "discards only Fire Energy from the opponent's Active", () =>
        {
            foreach (bool hasFire in new[] { false, true })
            {
                var d = new Duel("A2-061", new[] { "fire" });
                var card = Real(d.W, "p1", "A4:A4-152", "hand");
                d.Foe.AttachedEnergy.Add("water");
                if (hasFire) d.Foe.AttachedEnergy.Add("fire");
                d.W.P2.Bench[0].AttachedEnergy.Add("fire");
                d.W.Engine.RebaselineInvariants();
                d.W.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
                Check.Seq(new[] { "water" }, d.Foe.AttachedEnergy);
                Check.Seq(hasFire ? new[] { "fire" } : Array.Empty<string>(), d.W.P2.EnergyDiscard);
                Check.Seq(new[] { "fire" }, d.W.P2.Bench[0].AttachedEnergy);
                Check.Seq(new[] { "fire" }, d.Me.AttachedEnergy);
            }
        });
        Elsewhere("B1-217", "play", "Flame Patch attaches a Fire Energy from the Energy Discard Pile");
        Elsewhere("B3-022", "eruption", "Camerupt: flips 3 coins, discards that many Fire Energy from itself");
        Row("B3-097", "training", "attaches one Colorless Energy from the Energy Zone",
            ChargeFromZone("B3-097", "training", "water", "colorless"));
        Row("C1-010", "leaf-litter-tackle", "100 damage and discards one attached Grass Energy",
            DiscardsOwnEnergy("C1-010", "leaf-litter-tackle", 100, new[] { "water", "grass", "fire" }, new[] { "grass" }));
        Row("C1-016", "ember", "50 damage and discards one attached Fire Energy",
            DiscardsOwnEnergy("C1-016", "ember", 50, new[] { "water", "fire" }, new[] { "fire" }));
        Row("C1-018", "flame-aura", "30 damage only when Fire Energy from the Zone is attached to Charizard", () =>
        {
            foreach (var (energy, toCharizard, damage) in new[] { ("fire", true, 30), ("water", true, 0), ("fire", false, 0) })
            {
                var d = new Duel("C1-018", Array.Empty<string>());
                d.W.P1.NextEnergy = energy;
                var destination = toCharizard ? d.Me : d.W.P1.Bench[0];
                d.W.Engine.Act(new AttachEnergyAction("p1", destination.InstanceId));
                Check.Seq(new[] { energy }, destination.AttachedEnergy);
                Assert.Equal(damage, d.Foe.Damage);
            }
        });
        Row("C1-018", "fire-wing", "90 damage", Hits("C1-018", "fire-wing", 90));
        Row("C1-031", "aqua-charge", "attaches one Water Energy to Blastoise once per turn", () =>
        {
            var d = new Duel("C1-031", Array.Empty<string>());
            d.W.P1.NextEnergy = "fire";
            var action = new UseAbilityAction("p1", d.Me.InstanceId, "aqua-charge");
            d.W.Engine.Act(action);
            Check.Seq(new[] { "water" }, d.Me.AttachedEnergy);
            Assert.Equal("fire", d.W.P1.NextEnergy, "ability leaves the normal Zone attachment available");
            Check.Throws<RuleViolation>(() => d.W.Engine.Act(action));
            d.W.Engine.Act(new EndTurnAction("p1"));
            d.W.Engine.Act(new EndTurnAction("p2"));
            d.W.Engine.Act(action);
            Check.Seq(new[] { "water", "water" }, d.Me.AttachedEnergy);
        });
        Row("C1-031", "surf", "100 damage", Hits("C1-031", "surf", 100));
        Row("C1-060", "brainwave", "10 damage plus 20 per attached Psychic Energy", () =>
        {
            foreach (int psychic in new[] { 0, 2 })
            {
                var energy = new[] { "fire" }.Concat(Of("psychic", psychic)).ToArray();
                var d = new Duel("C1-060", energy).Attack("brainwave");
                Assert.Equal(10 + 20 * psychic, d.Foe.Damage);
                Assert.Equal(energy.Length, d.Me.AttachedEnergy.Count);
            }
        });
        Row("C1-066", "wings-of-the-moone", "110 damage and distributes all Energy across the selected friendly Bench", () =>
        {
            var d = new Duel("C1-066", new[] { "psychic", "water", "psychic" });
            var first = d.W.P1.Bench[0];
            var second = d.W.P1.Bench[1];
            P1Attacks(d.W, "wings-of-the-moone");
            Candidate Allocation(CardInstance mon, int n) => new(CandidateIds.Pokemon(mon.InstanceId), n);
            for (int i = 0; i < 2; i++)
            {
                var choice = d.W.S.PendingChoice!;
                Assert.Equal("p1", choice.PlayerId);
                var count = ((DistributeCardinality)choice.Cardinality!).Total;
                SubmitChoiceAction Answer(params Candidate[] allocations) => new("p1", ChoiceResponse.ForAllocations(choice.ContextId, allocations));
                Check.Throws<RuleViolation>(() => d.W.Engine.Act(Answer()));
                Check.Throws<RuleViolation>(() => d.W.Engine.Act(Answer(Allocation(d.Foe, count))));
                var answer = count == 2 ? Answer(Allocation(first, 1), Allocation(second, 1)) : Answer(Allocation(second, 1));
                d.W.Engine.Act(answer);
            }
            Assert.Equal(110, d.Foe.Damage);
            Assert.Equal(0, d.Me.AttachedEnergy.Count);
            Assert.Equal(1, first.AttachedEnergy.Count);
            Assert.Equal(2, second.AttachedEnergy.Count);
            Check.Seq(new[] { "psychic", "psychic", "water" }, first.AttachedEnergy.Concat(second.AttachedEnergy).Order());

            var alone = new Duel("C1-066", new[] { "psychic", "psychic" });
            alone.W.P1.Bench.Clear();
            alone.W.Engine.RebaselineInvariants();
            alone.Attack("wings-of-the-moone");
            Assert.Equal(110, alone.Foe.Damage);
            Assert.Equal(2, alone.Me.AttachedEnergy.Count);
            Assert.True(alone.W.S.PendingChoice == null);
        });
        Row("C1-078", "power-press", "40 damage, plus 60 with at least three extra Fighting Energy",
            ExtraEnergyDamage("C1-078", "power-press", "fighting", 1, 3, 40, 60));
        Row("C1-101", "slash", "50 damage", Hits("C1-101", "slash", 50));
        Row("C1-101", "dragon-impact", "140 damage and discards two random attached Energy",
            DiscardsOwnEnergy("C1-101", "dragon-impact", 140, new[] { "grass", "psychic", "water", "fire" }, new[] { "fire", "grass" }));
        Row("C1-108", "powered-ball", "30 damage and discards one random attached Energy",
            DiscardsOwnEnergy("C1-108", "powered-ball", 30, new[] { "water", "fire" }, new[] { "fire" }));
        Elsewhere("C1-128", "play", "Rika attaches two Fighting Energy to the chosen Whiscash or Paldean Clodsire");

        // Review-Needed reference corrections.
        Elsewhere("A2-007", "air-slash", "Yanmega ex and Magnezone discard Energy from themselves after the damage");
        Row("A2-061", "sparking-gadget", "40 damage, plus 40 with a Tool", () =>
        {
            foreach (bool hasTool in new[] { false, true })
            {
                var d = new Duel("A2-061", new[] { "lightning", "lightning" });
                if (hasTool) PlayTool(d, "A2:A2-148");
                d.Attack("sparking-gadget");
                Assert.Equal(hasTool ? 80 : 40, d.Foe.Damage);
                Assert.Equal(hasTool ? 1 : 0, d.Me.AttachedTools.Count);
            }
        });
        Row("A2-099", "scratching-nails", "30 damage, plus 40 against an already damaged defender", () =>
        {
            foreach (int prior in new[] { 0, 10 })
            {
                var d = new Duel("A2-099", new[] { "darkness" });
                d.Foe.Damage = prior;
                d.Attack("scratching-nails");
                Assert.Equal(prior + (prior > 0 ? 70 : 30), d.Foe.Damage);
                Assert.Equal(0, d.Me.Damage);
            }
        });
        Elsewhere("A2-110", "nightmare-aura", "Darkrai: 20 damage whenever a DARKNESS Energy goes from the Energy Zone onto it");
        Row("A2-110", "dark-prism", "80 damage", Hits("A2-110", "dark-prism", 80));
        Row("A2-149", "play", "cures all conditions and discards itself before Checkup", () =>
        {
            var d = new Duel("A2-061", Array.Empty<string>());
            var berry = PlayTool(d, "A2:A2-149");
            d.W.Engine.Act(new EndTurnAction("p1"));
            Assert.Equal(berry.InstanceId, d.Me.AttachedTools.Single().InstanceId, "healthy holder keeps Berry");
            d.Me.StatusConditions.Add(StatusCondition.Poisoned);
            d.Me.StatusConditions.Add(StatusCondition.Asleep);
            d.W.Rng.Coins.Enqueue(false);
            d.W.Engine.Act(new EndTurnAction("p2"));
            Assert.Equal(0, d.Me.StatusConditions.Count);
            Assert.Equal(0, d.Me.Damage, "Poison was removed before Checkup");
            Assert.Equal(0, d.Me.AttachedTools.Count);
            Assert.True(d.W.P1.Discard.Any(c => c.InstanceId == berry.InstanceId));
        });
        Row("A2a-056", "iron-beam-breaker", "one Colorless, 20 damage, plus 30 against Metal", () =>
        {
            foreach (bool metal in new[] { false, true })
            {
                var w = NewWorld(db => db.Add(World.Mon("MetalTarget", "metal", 200)));
                Real(w, "p1", "A2a:A2a-056", "active", "water");
                var defender = w.Put("p2", metal ? "MetalTarget" : "Big", "active");
                Assert.True(w.Engine.GenerateLegalActions("p1").OfType<AttackAction>().Any(a => a.AttackId == "iron-beam-breaker"));
                P1Attacks(w, "iron-beam-breaker");
                Assert.Equal(metal ? 50 : 20, defender.Damage);
            }
        });
        Row("A3-100", "crunch", "80 damage and heads discards an Energy from the defender", () =>
        {
            foreach (bool heads in new[] { false, true })
            {
                var d = new Duel("A3-100", new[] { "fighting", "fighting" }, heads);
                Assert.False(d.W.Engine.GenerateLegalActions("p1").OfType<AttackAction>().Any(a => a.AttackId == "crunch"));
                d.Me.AttachedEnergy.Add("water");
                d.Foe.AttachedEnergy.AddRange(new[] { "fire", "psychic" });
                d.Attack("crunch");
                Assert.Equal(80, d.Foe.Damage);
                Assert.Equal(heads ? 1 : 2, d.Foe.AttachedEnergy.Count);
                Assert.Equal(heads ? 1 : 0, d.W.P2.EnergyDiscard.Count);
                Assert.Equal(3, d.Me.AttachedEnergy.Count);
            }
        });
        Row("A3-124", "berserk", "20 damage, plus 50 with a damaged friendly Benched Pokémon", () =>
        {
            foreach (bool damaged in new[] { false, true })
            {
                var d = new Duel("A3-124", new[] { "water", "fire" });
                var bench = d.W.P1.Bench[0];
                if (damaged) bench.Damage = 10;
                var retreats = d.W.Engine.GenerateLegalActions("p1").OfType<RetreatAction>().ToArray();
                Assert.True(retreats.Any(a => a.BenchInstanceId == bench.InstanceId && a.EnergyToDiscard?.Count == 2));
                Assert.False(retreats.Any(a => a.EnergyToDiscard?.Count == 1));
                d.Attack("berserk");
                Assert.Equal(damaged ? 70 : 20, d.Foe.Damage);
            }
            var retreat = new Duel("A3-124", new[] { "water", "fire" });
            var destination = retreat.W.P1.Bench[0];
            retreat.W.Engine.Act(new RetreatAction("p1", destination.InstanceId, new[] { "water", "fire" }));
            Assert.Equal(destination.InstanceId, retreat.W.P1.Active!.InstanceId);
            Check.Seq(new[] { "fire", "water" }, retreat.W.P1.EnergyDiscard.Order());
        });
        Row("B1a-031", "stored-power", "60 damage and moves only Psychic Energy to the chosen Bench Pokémon", () =>
        {
            var d = new Duel("B1a-031", new[] { "psychic", "water" });
            Assert.False(d.W.Engine.GenerateLegalActions("p1").OfType<AttackAction>().Any(a => a.AttackId == "stored-power"));
            d.Me.AttachedEnergy.Add("psychic");
            var chosen = d.W.P1.Bench[1];
            var other = d.W.P1.Bench[0];
            P1Attacks(d.W, "stored-power");
            var pending = d.W.S.PendingChoice!;
            Assert.Equal("p1", pending.PlayerId);
            Check.Throws<RuleViolation>(() => d.W.Engine.Act(new SubmitChoiceAction("p1", ForInstance(d.W, d.Foe))));
            d.W.Engine.Act(new SubmitChoiceAction("p1", ForInstance(d.W, chosen)));
            Assert.Equal(60, d.Foe.Damage);
            Check.Seq(new[] { "water" }, d.Me.AttachedEnergy);
            Check.Seq(new[] { "psychic", "psychic" }, chosen.AttachedEnergy);
            Assert.Equal(0, other.AttachedEnergy.Count);
        });
        // ---- plain damage: the printed number, and nothing else happening to either side
        Row("Tyranitar", "buster-tail", "130 damage", Hits("Tyranitar", "buster-tail", 130));
        Row("Cutiefly", "bug-bite", "20 damage", Hits("Cutiefly", "bug-bite", 20));
        Row("Ribombee", "bug-buzz", "40 damage", Hits("Ribombee", "bug-buzz", 40));
        Row("Raboot", "headbutt", "30 damage", Hits("Raboot", "headbutt", 30));
        Row("Froakie", "pound", "20 damage", Hits("Froakie", "pound", 20));
        Row("Frogadier", "wave-splash", "30 damage", Hits("Frogadier", "wave-splash", 30));
        Row("C1-043", "pika-punch", "30 damage", Hits("C1-043", "pika-punch", 30));
        Row("C1-048", "zap-kick", "20 damage", Hits("C1-048", "zap-kick", 20));
        Row("C1-049", "electric-punch", "40 damage", Hits("C1-049", "electric-punch", 40));
        Row("C1-050", "mach-bolt", "50 damage", Hits("C1-050", "mach-bolt", 50));
        Row("Mew ex", "psyburn", "60 damage", Hits("Mew ex", "psyburn", 60));
        Row("Marill", "rollout", "20 damage", Hits("Marill", "rollout", 20));
        Row("C1-075", "bite", "20 damage", Hits("C1-075", "bite", 20));

        // Plain attacks on the additional reviewed prints.
        Row("A2-006", "flap", "20 damage", Hits("A2-006", "flap", 20));
        Row("A2-018", "pierce", "70 damage", Hits("A2-018", "pierce", 70));
        Row("A2-051", "ram", "10 damage", Hits("A2-051", "ram", 10));
        Row("A2-052", "lightning-ball", "50 damage", Hits("A2-052", "lightning-ball", 50));
        Row("A2-063", "pound", "20 damage", Hits("A2-063", "pound", 20));
        Row("A2-064", "fairy-wind", "40 damage", Hits("A2-064", "fairy-wind", 40));
        Row("A2-088", "headbutt", "50 damage", Hits("A2-088", "headbutt", 50));
        Row("A3-038", "scratch", "20 damage", Hits("A3-038", "scratch", 20));
        Row("A3-099", "tackle", "20 damage", Hits("A3-099", "tackle", 20));
        Row("A4-062", "rain-splash", "10 damage", Hits("A4-062", "rain-splash", 10));
        Row("A4-103", "tackle", "10 damage", Hits("A4-103", "tackle", 10));
        Row("C1-006", "vise-grip", "30 damage", Hits("C1-006", "vise-grip", 30));
        Row("C1-007", "flap", "20 damage", Hits("C1-007", "flap", 20));
        Row("C1-009", "flop", "40 damage", Hits("C1-009", "flop", 40));
        Row("C1-011", "beat", "20 damage", Hits("C1-011", "beat", 20));
        Row("C1-017", "flame-tail", "50 damage", Hits("C1-017", "flame-tail", 50));
        Row("C1-020", "flare", "30 damage", Hits("C1-020", "flare", 30));
        Row("C1-021", "heat-blast", "70 damage", Hits("C1-021", "heat-blast", 70));
        Row("C1-026", "will-o-wisp", "40 damage", Hits("C1-026", "will-o-wisp", 40));
        Row("C1-030", "spinning-attack", "50 damage", Hits("C1-030", "spinning-attack", 50));
        Row("C1-032", "waterfall", "40 damage", Hits("C1-032", "waterfall", 40));
        Row("C1-034", "water-gun", "40 damage", Hits("C1-034", "water-gun", 40));
        Row("C1-036", "slap", "30 damage", Hits("C1-036", "slap", 30));
        Row("C1-044", "rollout", "10 damage", Hits("C1-044", "rollout", 10));
        Row("C1-046", "electric-ball", "80 damage", Hits("C1-046", "electric-ball", 80));
        Row("C1-053", "beam", "30 damage", Hits("C1-053", "beam", 30));
        Row("C1-054", "psychic-sphere", "50 damage", Hits("C1-054", "psychic-sphere", 50));
        Row("C1-061", "headbutt-bounce", "30 damage", Hits("C1-061", "headbutt-bounce", 30));
        Row("C1-065", "ram", "30 damage", Hits("C1-065", "ram", 30));
        Row("C1-069", "lunge-out", "20 damage", Hits("C1-069", "lunge-out", 20));
        Row("C1-071", "earthen-press", "110 damage", Hits("C1-071", "earthen-press", 110));
        Row("C1-072", "elbow-strike", "40 damage", Hits("C1-072", "elbow-strike", 40));
        Row("C1-073", "mud-slap", "20 damage", Hits("C1-073", "mud-slap", 20));
        Row("C1-077", "vibration", "20 damage", Hits("C1-077", "vibration", 20));
        Row("C1-079", "paw-shake-punch", "10 damage", Hits("C1-079", "paw-shake-punch", 10));
        Row("C1-082", "suffocating-gas", "30 damage", Hits("C1-082", "suffocating-gas", 30));
        Row("C1-087", "scratch", "10 damage", Hits("C1-087", "scratch", 10));
        Row("C1-089", "rear-kick", "20 damage", Hits("C1-089", "rear-kick", 20));
        Row("C1-090", "claw-slash", "70 damage", Hits("C1-090", "claw-slash", 70));
        Row("C1-093", "pierce", "40 damage", Hits("C1-093", "pierce", 40));
        Row("C1-094", "hammer-in", "90 damage", Hits("C1-094", "hammer-in", 90));
        Row("C1-096", "ram", "40 damage", Hits("C1-096", "ram", 40));
        Row("C1-098", "hook", "30 damage", Hits("C1-098", "hook", 30));
        Row("C1-099", "beam", "60 damage", Hits("C1-099", "beam", 60));
        Row("C1-103", "cutting-wind", "40 damage", Hits("C1-103", "cutting-wind", 40));
        Row("C1-105", "flap", "20 damage", Hits("C1-105", "flap", 20));
        Row("C1-106", "drill-peck", "50 damage", Hits("C1-106", "drill-peck", 50));
        Row("C1-109", "tackle", "30 damage", Hits("C1-109", "tackle", 30));
        Row("C1-113", "gnaw", "20 damage", Hits("C1-113", "gnaw", 20));
        Row("C1-114", "strength", "80 damage", Hits("C1-114", "strength", 80));
        Row("C1-117", "beat", "20 damage", Hits("C1-117", "beat", 20));

        Row("C1-064", "dust-gathering", "draws one card", () =>
        {
            var d = new Duel("C1-064", Pay("C1-064", "dust-gathering"));
            var drawn = d.W.P1.Deck[0];
            int before = d.W.P1.Hand.Count;
            d.Attack("dust-gathering");
            Assert.Equal(before + 1, d.W.P1.Hand.Count, "one card is drawn");
            Assert.True(d.W.P1.Hand.Any(card => card.InstanceId == drawn.InstanceId), "the drawn card moves to the hand");
            Assert.Equal(0, d.Foe.Damage, "the attack deals no damage");
        });

        // ---- "Rabbit Jumping": 2 coins, damage for each heads (Scorbunny 20, Buneary 20, Lopunny 40, Azumarill 60)
        Row("Scorbunny", "rabbit-jumping", "20 for each of 2 coins that land heads", PerHeads("Scorbunny", "rabbit-jumping", 20));
        Row("Buneary", "rabbit-jumping", "20 for each of 2 coins that land heads", PerHeads("Buneary", "rabbit-jumping", 20));
        Row("Lopunny", "rabbit-jumping", "40 for each of 2 coins that land heads", PerHeads("Lopunny", "rabbit-jumping", 40));
        Row("Azumarill", "rabbit-jumping", "60 for each of 2 coins that land heads", PerHeads("Azumarill", "rabbit-jumping", 60));

        Row("A2-017", "call-for-family", "puts 1 random Basic Pokemon from the deck onto the Bench, and no card from the hand", () =>
        {
            var d = new Duel("A2-017", Pay("A2-017", "call-for-family"));
            Real(d.W, "p1", "Frogadier", "deck"); d.W.Engine.RebaselineInvariants();
            var before = d.W.P1.Bench.Select(b => b.InstanceId).ToHashSet(); int hand = d.W.P1.Hand.Count, deck = d.W.P1.Deck.Count;
            d.Attack("call-for-family");
            var added = d.W.P1.Bench.Where(b => !before.Contains(b.InstanceId)).ToList();
            Assert.Equal(1, added.Count, "one more on the Bench"); Assert.Equal(deck - 1, d.W.P1.Deck.Count, "one fewer in the deck"); Assert.Equal(hand, d.W.P1.Hand.Count, "the hand is untouched");
            Assert.True(d.W.Db.Get(added[0].DefinitionKey).Pokemon!.Stage == PokemonStage.Basic, "a Basic, never the Stage 1 in the deck");
        });

        Row("C1-047", "thunderbolt", "90 damage, then all its Energy is discarded", () =>
        {
            var d = new Duel("C1-047", Of("lightning", 3)).Attack("thunderbolt");
            Assert.Equal(90, d.Foe.Damage, "damage"); Assert.Equal(0, d.Me.AttachedEnergy.Count, "every Energy discarded");
            Assert.Equal(3, d.W.P1.EnergyDiscard.Count, "they went to the Energy discard pile");
        });

        Row("Mega Greninja ex", "splash-of-darkness", "100 damage, and the Defending Pokemon can't retreat during the opponent's next turn (only that one)", () =>
        {
            RetreatResult Run(bool attacked)
            {
                var d = new Duel("Mega Greninja ex", Pay("Mega Greninja ex", "splash-of-darkness"));
                d.Foe.AttachedEnergy.AddRange(new[] { "grass", "grass" }); d.W.Engine.RebaselineInvariants();
                if (attacked) d.Attack("splash-of-darkness"); else d.W.Engine.Act(new EndTurnAction("p1")); // (an attack ends the turn by itself)
                var benched = d.W.P2.Bench[0]; bool refused = false;
                try { d.W.Engine.Act(new RetreatAction("p2", benched.InstanceId, new List<string>())); } catch (RuleViolation) { refused = true; }
                return new(d.Foe.Damage, refused);
            }
            var with = Run(true); var without = Run(false);
            Assert.Equal(100, with.Damage, "damage"); Assert.True(with.Refused, "p2 cannot retreat after the attack");
            Assert.True(!without.Refused, "control: without the attack p2 can retreat with the same Energy");
        });

        Row("Mega Mewtwo X ex", "dual-impact", "100 damage, 40 more when a Stadium is in play", () =>
        {
            Assert.Equal(100, new Duel("Mega Mewtwo X ex", Pay("Mega Mewtwo X ex", "dual-impact")).Attack("dual-impact").Foe.Damage, "no Stadium");
            var d = new Duel("Mega Mewtwo X ex", Pay("Mega Mewtwo X ex", "dual-impact"));
            var stadium = Real(d.W, "p1", KeyOf("Arena of Antiquity"), "hand"); d.W.P1.Hand.Remove(stadium); d.W.Engine.RebaselineInvariants();
            d.W.S.StadiumInPlay = new StadiumInPlay { InstanceId = stadium.InstanceId, OwnerId = "p2", DefinitionKey = stadium.DefinitionKey };
            d.Attack("dual-impact");
            Assert.Equal(140, d.Foe.Damage, "a Stadium is in play (either player's)");
        });

        Row("C1-062", "psycho-boost", "100 damage; on your next turn the same attack does 50 less", () =>
        {
            var d = new Duel("C1-062", Pay("C1-062", "psycho-boost")).Attack("psycho-boost");
            Assert.Equal(100, d.Foe.Damage, "first use");
            d.W.Engine.Act(new EndTurnAction("p2")); // the attack ended p1's turn
            Assert.Equal("p1", d.W.S.ActivePlayerId, "p1's next turn");
            d.W.S.Phase = TurnPhase.Action; d.Attack("psycho-boost");
            Assert.Equal(150, d.Foe.Damage, "the second use does 100 - 50 = 50 more");
        });

        Row("Mew ex", "secret-guidance", "flips 3 coins; that many [P] Energy from the Energy Zone go onto the Benched [P] Pokemon, as the player divides them", () =>
        {
            var d = new Duel("Mew ex", Pay("Mew ex", "secret-guidance"), true, true, false);
            d.W.P1.Bench.Clear(); var b1 = Real(d.W, "p1", KeyOf("Marill"), "bench"); var b2 = Real(d.W, "p1", KeyOf("Marill"), "bench"); d.W.Engine.RebaselineInvariants();
            d.W.P1.EnergyTypes.Clear(); d.W.P1.EnergyTypes.Add("psychic");
            d.W.Engine.Act(new AttackAction("p1", "secret-guidance")); d.Settle();
            Assert.Equal(3, d.W.Log("CoinsFlipped").Sum(e => ((PocketEngine.Events.CoinsFlipped)e.Data!).Coins), "three coins");
            Assert.Equal(2, b1.AttachedEnergy.Count + b2.AttachedEnergy.Count, "two heads: two Energy on the Benched Pokemon");
            Assert.True(b1.AttachedEnergy.Concat(b2.AttachedEnergy).All(e => e == "psychic"), "all [P]");
            Assert.Equal(Pay("Mew ex", "secret-guidance").Length, d.Me.AttachedEnergy.Count, "none on the attacker");
        });

        Row("C1-050", "electrocreation", "attaches a [L] Energy from the Energy Zone to the [L] Pokemon in the Active Spot, once a turn", () =>
        {
            var d = new Duel("C1-050", null); d.W.P1.EnergyTypes.Clear(); d.W.P1.EnergyTypes.Add("lightning");
            d.W.Engine.Act(new UseAbilityAction("p1", d.Me.InstanceId, "electrocreation"));
            Assert.Equal(1, d.Me.AttachedEnergy.Count, "one Energy attached"); Assert.Equal("lightning", d.Me.AttachedEnergy[0], "a [L] Energy");
            Check.Throws<RuleViolation>(() => d.W.Engine.Act(new UseAbilityAction("p1", d.Me.InstanceId, "electrocreation"))); // once each turn
        });

        Row("Frogadier", "sudden-duplication", "when played from the hand to evolve a Pokemon, a random Frogadier from the deck goes onto the Bench", () =>
        {
            var d = new Duel("Froakie", Of("water", 1));
            d.Me.TurnPlayed = 1; d.W.S.TurnNumber = 3; var evolution = Real(d.W, "p1", KeyOf("Frogadier"), "hand"); var copy = Real(d.W, "p1", KeyOf("Frogadier"), "deck"); d.W.Engine.RebaselineInvariants();
            int bench = d.W.P1.Bench.Count;
            d.W.Engine.Act(new EvolvePokemonAction("p1", d.Me.InstanceId, evolution.InstanceId));
            Assert.True(d.W.S.PendingChoice != null, "the player is offered the Ability (\"you may\")");
            d.W.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(d.W.S.PendingChoice!.ContextId, RulesEngine.ConfirmYes))); d.Settle();
            Assert.Equal("Frogadier", d.W.Db.Get(d.Me.DefinitionKey).Name, "it evolved");
            Assert.Equal(bench + 1, d.W.P1.Bench.Count, "one more on the Bench"); Assert.True(d.W.P1.Bench.Any(b => b.InstanceId == copy.InstanceId), "it is the Frogadier that was in the deck");
        });

        Row("Sweet Honey", "play", "flip until tails; heal 20 from the chosen Pokemon for each heads", () =>
        {
            foreach (var (coins, healed) in new[] { (new[] { true, true, false }, 40), (new[] { false }, 0), (new[] { true, false }, 20) })
            {
                var d = new Duel("Marill", Of("psychic", 1), coins); d.Me.Damage = 50;
                var honey = Real(d.W, "p1", KeyOf("Sweet Honey"), "hand"); d.W.P1.Bench.Clear(); d.W.Engine.RebaselineInvariants();
                d.W.Engine.Act(new PlayTrainerAction("p1", honey.InstanceId)); d.Settle();
                Assert.Equal(50 - healed, d.Me.Damage, $"flips {string.Join("", coins.Select(c => c ? "H" : "T"))}");
                Assert.Equal(coins.Length, d.W.Log("CoinsFlipped").Sum(e => ((PocketEngine.Events.CoinsFlipped)e.Data!).Coins), "flipped until the first tails");
            }
        });


        // ---- Set Coverage - Round 3, batch 1 (the cards the new engine pieces unblocked)
        Row("Nihilego", "more-poison", "your opponent's Poisoned Pokemon takes 20 at the Checkup instead of 10; yours still takes 10", () =>
        {
            var d = new Duel("Nihilego", null);
            d.Foe.StatusConditions.Add(StatusCondition.Poisoned); d.Me.StatusConditions.Add(StatusCondition.Poisoned);
            d.W.Engine.Act(new EndTurnAction("p1"));
            Assert.Equal(20, d.Foe.Damage, "the opponent's Poison: 10 + 10");
            Assert.Equal(10, d.Me.Damage, "control: its own Poison is the usual 10");
        });

        Row("Nihilego", "new-wave", "30 damage, and the Defending Pokemon is Poisoned (which hurts at once: the attack ends the turn, and More Poison makes it 20)", () =>
        {
            var d = new Duel("Nihilego", Pay("Nihilego", "new-wave")).Attack("new-wave");
            Assert.Equal(50, d.Foe.Damage, "30 from the attack + 10 Poison + 10 More Poison at the Checkup"); Assert.True(d.Foe.StatusConditions.Contains(StatusCondition.Poisoned), "Poisoned");
        });

        Row("Bewear", "superpowered-hug", "flip 2 coins: only if both are heads the Defending Pokemon is Knocked Out (a point, and it goes to the discard pile)", () =>
        {
            foreach (var (coins, ko) in new[] { (new[] { true, true }, true), (new[] { true, false }, false), (new[] { false, true }, false), (new[] { false, false }, false) })
            {
                var d = new Duel("Bewear", Pay("Bewear", "superpowered-hug"), coins); var foe = d.Foe; d.Attack("superpowered-hug");
                Assert.Equal(ko ? 1 : 0, d.W.P1.Points, $"flips {string.Join("", coins.Select(c => c ? "H" : "T"))}: points");
                Assert.Equal(ko, d.W.P2.Discard.Contains(foe), "it is in the discard pile only after a Knock Out");
                Assert.Equal(0, foe.Damage, "never damage");
            }
        });

        Row("Type: Null", "quick-blow", "20 damage, 20 more on heads", () =>
        {
            Assert.Equal(40, new Duel("Type: Null", Pay("Type: Null", "quick-blow"), true).Attack("quick-blow").Foe.Damage, "heads");
            Assert.Equal(20, new Duel("Type: Null", Pay("Type: Null", "quick-blow"), false).Attack("quick-blow").Foe.Damage, "tails");
        });

        Row("Silvally", "brave-buddies", "50 damage, 50 more if a Supporter was played from the hand this turn", () =>
        {
            Assert.Equal(50, new Duel("Silvally", Pay("Silvally", "brave-buddies")).Attack("brave-buddies").Foe.Damage, "no Supporter played");
            var d = new Duel("Silvally", Pay("Silvally", "brave-buddies")); d.W.P1.SupportersPlayedThisTurn = 1;
            Assert.Equal(100, d.Attack("brave-buddies").Foe.Damage, "a Supporter was played");
        });

        Row("Beast Wall", "play", "only while the opponent has no points: during their next turn your Ultra Beasts take 20 less from their attacks", () =>
        {
            int Hit(bool play, int oppPoints)
            {
                var d = new Duel("Nihilego", null);
                d.W.P2.Points = oppPoints;
                if (play)
                {
                    var wall = Real(d.W, "p1", KeyOf("Beast Wall"), "hand"); d.W.Engine.RebaselineInvariants();
                    try { d.W.Engine.Act(new PlayTrainerAction("p1", wall.InstanceId)); d.Settle(); } catch (RuleViolation) { }
                }
                var pawmi = Real(d.W, "p2", KeyOf("C1-048"), "active", Pay("C1-048", "zap-kick")); d.W.Engine.RebaselineInvariants();
                d.W.Engine.Act(new EndTurnAction("p1")); d.W.S.Phase = TurnPhase.Action;
                d.W.Engine.Act(new AttackAction("p2", "zap-kick"));
                return d.Me.Damage;
            }
            Assert.Equal(20, Hit(false, 0), "control: Pawmi's Zap Kick does 20 to Nihilego");
            Assert.Equal(0, Hit(true, 0), "with Beast Wall: 20 - 20");
            Assert.Equal(20, Hit(true, 1), "the opponent has a point: the card cannot be used, so Nihilego takes the full 20");
        });

        Row("Looker", "play", "shows both players the Supporter cards in the opponent's deck, and nothing else changes", () =>
        {
            var d = new Duel("Nihilego", null);
            var lillie = Real(d.W, "p2", KeyOf("Lillie"), "deck"); var looker = Real(d.W, "p1", KeyOf("Looker"), "hand"); d.W.Engine.RebaselineInvariants();
            int deck = d.W.P2.Deck.Count;
            d.W.Engine.Act(new PlayTrainerAction("p1", looker.InstanceId)); d.Settle();
            var shown = (PocketEngine.Events.DeckRevealed)d.W.Log("DeckRevealed").Single().Data!;
            Assert.Equal(1, shown.Count, "exactly the one Supporter in the deck");
            Assert.Equal(deck, d.W.P2.Deck.Count, "the deck is untouched");
            Assert.True(((IEnumerable<Dictionary<string, string>>)shown.Cards!).Any(c => c["instanceId"] == lillie.InstanceId), "and it is Lillie");
        });

        Row("Lusamine", "play", "only if the opponent has a point: attach 2 random Energy from your discard pile to your chosen Ultra Beast", () =>
        {
            int Attached(int oppPoints)
            {
                var d = new Duel("Nihilego", null); d.W.P2.Points = oppPoints; d.W.P1.EnergyDiscard.AddRange(new[] { "fire", "water", "grass" });
                var lusamine = Real(d.W, "p1", KeyOf("Lusamine"), "hand"); d.W.Engine.RebaselineInvariants();
                try { d.W.Engine.Act(new PlayTrainerAction("p1", lusamine.InstanceId)); d.Settle(); } catch (RuleViolation) { }
                Assert.Equal(3, d.Me.AttachedEnergy.Count + d.W.P1.EnergyDiscard.Count, "no Energy created or lost");
                return d.Me.AttachedEnergy.Count;
            }
            Assert.Equal(2, Attached(1), "two Energy on the Ultra Beast");
            Assert.Equal(0, Attached(0), "the opponent has no points: nothing happens");
        });

        Row("Raging Bolt", "baneful-boom", "discards all its Energy, then the Defending Pokemon is Knocked Out (a point)", () =>
        {
            var d = new Duel("Raging Bolt", Pay("Raging Bolt", "baneful-boom")); var foe = d.Foe; d.Attack("baneful-boom");
            Assert.Equal(0, d.Me.AttachedEnergy.Count, "every Energy discarded");
            Assert.Equal(5, d.W.P1.EnergyDiscard.Count, "into the Energy discard pile");
            Assert.True(d.W.P2.Discard.Contains(foe), "the Defending Pokemon is Knocked Out"); Assert.Equal(1, d.W.P1.Points, "for a point");
        });

        Row("Terapagos ex", "prism-impact", "80 damage, 20 more for each TYPE of Energy attached to it (not each Energy)", () =>
        {
            Assert.Equal(100, new Duel("Terapagos ex", Of("grass", 3)).Attack("prism-impact").Foe.Damage, "three Grass: one type");
            Assert.Equal(140, new Duel("Terapagos ex", new[] { "grass", "fire", "water" }).Attack("prism-impact").Foe.Damage, "three types");
        });


        // ---- Set Coverage - Round 3, batch 2
        Row("A3a-030", "spinning-attack", "30 damage", Hits("A3a-030", "spinning-attack", 30));
        Row("A3a-031", "power-beam", "50 damage", Hits("A3a-031", "power-beam", 50));

        Row("A3a-031", "heal-block", "no Pokemon on either side can be healed while it is in play", () =>
        {
            int After(bool mine, bool theirs)
            {
                var d = new Duel("Marill", Of("psychic", 1), true, false); d.Me.Damage = 50;
                if (mine) Real(d.W, "p1", KeyOf("A3a-031"), "bench");
                if (theirs) Real(d.W, "p2", KeyOf("A3a-031"), "bench");
                var honey = Real(d.W, "p1", KeyOf("Sweet Honey"), "hand"); d.W.P1.Bench.RemoveAll(b => d.W.Db.Get(b.DefinitionKey).Name == "Dummy"); d.W.Engine.RebaselineInvariants();
                d.W.Engine.Act(new PlayTrainerAction("p1", honey.InstanceId)); d.Settle();
                return d.Me.Damage;
            }
            Assert.Equal(30, After(false, false), "control: Sweet Honey heals 20 once, as usual");
            Assert.Equal(50, After(true, false), "your own Claydol on the Bench blocks it");
            Assert.Equal(50, After(false, true), "so does the opponent's");
        });

        Row("Celesteela", "ultra-thrusters", "switches the Active Ultra Beast with a Benched Ultra Beast, once during your turn", () =>
        {
            var d = new Duel("Celesteela", null); var beast = Real(d.W, "p1", KeyOf("Nihilego"), "bench"); d.W.Engine.RebaselineInvariants();
            d.W.Engine.Act(new UseAbilityAction("p1", d.Me.InstanceId, "ultra-thrusters")); d.Settle();
            Assert.True(d.W.P1.Active == beast, "the Benched Ultra Beast is now Active");
            Assert.True(d.W.P1.Bench.Contains(d.Me), "Celesteela went to the Bench");
            Check.Throws<RuleViolation>(() => d.W.Engine.Act(new UseAbilityAction("p1", d.Me.InstanceId, "ultra-thrusters"))); // not again this turn
        });

        Row("Celesteela", "moombahton", "flip a coin: heads 100 damage, tails does nothing", () =>
        {
            Assert.Equal(100, new Duel("Celesteela", Pay("Celesteela", "moombahton"), true).Attack("moombahton").Foe.Damage, "heads");
            Assert.Equal(0, new Duel("Celesteela", Pay("Celesteela", "moombahton"), false).Attack("moombahton").Foe.Damage, "tails: nothing");
        });

        Row("Beastite", "play", "the Ultra Beast it is attached to does 10 more to the Defending Pokemon for each point you have; another Pokemon is unchanged", () =>
        {
            int Dmg(string mon, string attack, bool tool, int points, params bool[] coins)
            {
                var d = new Duel(mon, Pay(mon, attack), coins); d.W.P1.Points = points;
                if (tool) AttachTool(d, "Beastite");
                return d.Attack(attack).Foe.Damage;
            }
            Assert.Equal(100, Dmg("Celesteela", "moombahton", false, 2, true), "control: no tool");
            Assert.Equal(120, Dmg("Celesteela", "moombahton", true, 2, true), "an Ultra Beast with 2 points: +20");
            Assert.Equal(100, Dmg("Celesteela", "moombahton", true, 0, true), "no points: nothing added");
            Assert.Equal(50, Dmg("Silvally", "brave-buddies", true, 2), "not an Ultra Beast: unchanged");
        });

        Row("Flutter Mane ex", "spellbinding-start", "70 damage; if it is the first attack since it came into play, the opponent can't play Trainer cards from their hand during their next turn", () =>
        {
            bool Refused(bool first, string trainer)
            {
                var d = new Duel("Flutter Mane ex", Pay("Flutter Mane ex", "spellbinding-start")); if (!first) d.Me.AttacksUsed = 1;
                var card = Real(d.W, "p2", KeyOf(trainer), "hand"); d.W.Engine.RebaselineInvariants();
                d.Attack("spellbinding-start"); Assert.Equal(70, d.Foe.Damage, "damage");
                d.W.S.Phase = TurnPhase.Action;
                try { d.W.Engine.Act(new PlayTrainerAction("p2", card.InstanceId)); d.Settle(); return false; } catch (RuleViolation) { return true; }
            }
            foreach (var t in new[] { "Looker", "Giant Cape", "Arena of Antiquity" })
            {
                Assert.True(Refused(true, t), $"first attack: {t} is refused");
                Assert.True(!Refused(false, t), $"control, not the first attack: {t} can be played");
            }
        });

        Row("Iron Valiant", "slicing-blade", "50 damage", Hits("Iron Valiant", "slicing-blade", 50));
        Elsewhere("Iron Valiant", "future-system", "Iron Valiant Future System");

        Row("Ancient Booster Energy Capsule", "play", "the Ancient Pokemon it is attached to has +40 HP; another Pokemon is unchanged", () =>
        {
            int FoePoints(string mon, int damage, bool capsule)
            {
                var d = new Duel(mon, null); d.Me.Damage = damage;
                if (capsule) AttachTool(d, "Ancient Booster Energy Capsule");
                Real(d.W, "p2", KeyOf("C1-048"), "active", Pay("C1-048", "zap-kick")); d.W.Engine.RebaselineInvariants();
                d.W.Engine.Act(new EndTurnAction("p1")); d.W.S.Phase = TurnPhase.Action;
                d.W.Engine.Act(new AttackAction("p2", "zap-kick")); d.Settle();
                return d.W.P2.Points;
            }
            Assert.Equal(2, FoePoints("Flutter Mane ex", 120, false), "control: 120 damage on 130 HP and a hit for 20 is a Knock Out (an ex is worth 2 points)");
            Assert.Equal(0, FoePoints("Flutter Mane ex", 120, true), "with the capsule (170 HP) it stands");
            Assert.Equal(1, FoePoints("Silvally", 100, true), "a Pokemon that is not Ancient gets nothing");
        });

        Row("Future Booster Energy Capsule", "play", "the Future Pokemon it is attached to does 20 more to the Defending Pokemon; another Pokemon is unchanged", () =>
        {
            int Dmg(string mon, string attack, bool capsule)
            {
                var d = new Duel(mon, Pay(mon, attack)); if (capsule) AttachTool(d, "Future Booster Energy Capsule");
                return d.Attack(attack).Foe.Damage;
            }
            Assert.Equal(50, Dmg("Iron Valiant", "slicing-blade", false), "control");
            Assert.Equal(70, Dmg("Iron Valiant", "slicing-blade", true), "a Future Pokemon: +20");
            Assert.Equal(50, Dmg("Silvally", "brave-buddies", true), "not a Future Pokemon: unchanged");
        });


        Row("Professor Turo", "play", "shuffles one of your Future Pokemon in play into your deck (its Energy goes to the Energy Discard Pile); with none in play nothing is returned", () =>
        {
            var d = new Duel("Nihilego", null); var valiant = Real(d.W, "p1", KeyOf("Iron Valiant"), "bench", "psychic"); var turo = Real(d.W, "p1", KeyOf("Professor Turo"), "hand"); d.W.Engine.RebaselineInvariants();
            int deck = d.W.P1.Deck.Count, discard = d.W.P1.Discard.Count, energyDiscard = d.W.P1.EnergyDiscard.Count;
            d.W.Engine.Act(new PlayTrainerAction("p1", turo.InstanceId)); d.Settle();
            Assert.True(!d.W.P1.Bench.Contains(valiant), "the Future Pokemon left play");
            Assert.Equal(deck + 1, d.W.P1.Deck.Count, "and went into the deck");
            Assert.True(d.W.P1.Deck.Any(c => c.InstanceId == valiant.InstanceId), "it is the card in the deck");
            Assert.Equal(discard + 1, d.W.P1.Discard.Count, "Turo is in the discard pile");
            Assert.Equal(energyDiscard + 1, d.W.P1.EnergyDiscard.Count, "and the Energy that was on the Pokemon is in the Energy Discard Pile");
            var e = new Duel("Nihilego", null); var turo2 = Real(e.W, "p1", KeyOf("Professor Turo"), "hand"); e.W.Engine.RebaselineInvariants(); int bench = e.W.P1.Bench.Count; int edeck = e.W.P1.Deck.Count;
            try { e.W.Engine.Act(new PlayTrainerAction("p1", turo2.InstanceId)); e.Settle(); } catch (RuleViolation) { }
            Assert.Equal(bench, e.W.P1.Bench.Count, "no Future Pokemon in play: the Bench is unchanged");
            Assert.Equal(edeck, e.W.P1.Deck.Count, "and the deck is unchanged");
        });


        // ---- Set Coverage - Round 3, batch 3
        Row("Shinx", "bite", "20 damage", Hits("Shinx", "bite", 20));
        Row("Luxio", "head-bolt", "50 damage", Hits("Luxio", "head-bolt", 50));
        Row("Morelull", "hook", "20 damage", Hits("Morelull", "hook", 20));
        Row("Lillipup", "tackle", "20 damage", Hits("Lillipup", "tackle", 20));
        Row("Herdier", "bite", "30 damage", Hits("Herdier", "bite", 30));
        Row("Luxray", "electric-ball", "90 damage", Hits("Luxray", "electric-ball", 90));
        Row("Shiinotic", "gentle-slap", "40 damage", Hits("Shiinotic", "gentle-slap", 40));
        Row("Stoutland", "sharp-fang", "70 damage", Hits("Stoutland", "sharp-fang", 70));
        Row("Passimian", "let-s-throw", "40 damage from the Active Spot (the +40 for being on the Bench can never apply: a Benched Pokemon can't attack)", Hits("Passimian", "let-s-throw", 40));
        Row("Buzzwole ex", "punch", "30 damage", Hits("Buzzwole ex", "punch", 30));

        Row("Buzzwole ex", "big-beat", "120 damage; on your next turn this Pokemon can't use Big Beat (its other attack is still usable)", () =>
        {
            var d = new Duel("Buzzwole ex", Pay("Buzzwole ex", "big-beat").Concat(Pay("Buzzwole ex", "punch")).ToArray()).Attack("big-beat");
            Assert.Equal(120, d.Foe.Damage, "first use");
            d.W.Engine.Act(new EndTurnAction("p2")); d.W.S.Phase = TurnPhase.Action;
            Assert.Equal("p1", d.W.S.ActivePlayerId, "p1's next turn");
            Check.Throws<RuleViolation>(() => d.W.Engine.Act(new AttackAction("p1", "big-beat"))); // locked out
            d.Attack("punch");
            Assert.Equal(150, d.Foe.Damage, "Punch still works");
        });

        Row("Luxray", "intimidating-fang", "while Active, attacks used by the opponent's Active Pokemon do 20 less damage; on the Bench it does nothing", () =>
        {
            int Taken(string active, bool luxrayBenched)
            {
                var d = new Duel(active, null); if (luxrayBenched) Real(d.W, "p1", KeyOf("Luxray"), "bench");
                Real(d.W, "p2", KeyOf("Celesteela"), "active", Pay("Celesteela", "moombahton")); d.W.Rng.Coins.Enqueue(true); d.W.Engine.RebaselineInvariants();
                d.W.Engine.Act(new EndTurnAction("p1")); d.W.S.Phase = TurnPhase.Action;
                d.W.Engine.Act(new AttackAction("p2", "moombahton")); d.Settle();
                return d.Me.Damage;
            }
            Assert.Equal(100, Taken("Buzzwole ex", false), "control: Moombahton does 100");
            Assert.Equal(80, Taken("Luxray", false), "Luxray Active: 20 less");
            Assert.Equal(100, Taken("Buzzwole ex", true), "Luxray on the Bench: nothing");
        });

        Row("Stoutland", "guard-dog-visage", "while Active, the opponent's Active Pokemon's attacks cost 1 more [C]; on the Bench it does nothing", () =>
        {
            bool CanAttack(string active, bool stoutlandBenched, bool extraEnergy)
            {
                var d = new Duel(active, null); if (stoutlandBenched) Real(d.W, "p1", KeyOf("Stoutland"), "bench");
                var pay = Pay("Celesteela", "moombahton"); if (extraEnergy) pay = pay.Append("grass").ToArray();
                Real(d.W, "p2", KeyOf("Celesteela"), "active", pay); d.W.Rng.Coins.Enqueue(true); d.W.Engine.RebaselineInvariants();
                d.W.Engine.Act(new EndTurnAction("p1")); d.W.S.Phase = TurnPhase.Action;
                try { d.W.Engine.Act(new AttackAction("p2", "moombahton")); return true; } catch (RuleViolation) { return false; }
            }
            Assert.True(CanAttack("Buzzwole ex", false, false), "control: exactly the cost is enough");
            Assert.True(!CanAttack("Stoutland", false, false), "Stoutland Active: the exact cost is not enough");
            Assert.True(CanAttack("Stoutland", false, true), "one more Energy pays it");
            Assert.True(CanAttack("Buzzwole ex", true, false), "Stoutland on the Bench: no effect");
        });

        Row("Shiinotic", "illuminate", "once during your turn, put a random Pokemon from your deck into your hand (Trainers stay in the deck)", () =>
        {
            var d = new Duel("Shiinotic", null); d.W.P1.Deck.Clear();
            var marill = Real(d.W, "p1", KeyOf("Marill"), "deck"); var looker = Real(d.W, "p1", KeyOf("Looker"), "deck"); d.W.Engine.RebaselineInvariants();
            int hand = d.W.P1.Hand.Count;
            d.W.Engine.Act(new UseAbilityAction("p1", d.Me.InstanceId, "illuminate")); d.Settle();
            Assert.True(d.W.P1.Hand.Any(c => c.InstanceId == marill.InstanceId), "the only Pokemon in the deck is in the hand");
            Assert.Equal(hand + 1, d.W.P1.Hand.Count, "exactly one card");
            Assert.True(d.W.P1.Deck.Any(c => c.InstanceId == looker.InstanceId), "the Trainer stays in the deck");
            Check.Throws<RuleViolation>(() => d.W.Engine.Act(new UseAbilityAction("p1", d.Me.InstanceId, "illuminate"))); // once each turn
        });

        Row("Repel", "play", "switches the opponent's Active Basic Pokemon to the Bench (they choose the new Active); a Pokemon that is not Basic stays", () =>
        {
            CardInstance ActiveAfter(string foe, out CardInstance old)
            {
                var d = new Duel("Nihilego", null); old = d.Foe;
                if (foe != "Dummy") old = Real(d.W, "p2", KeyOf(foe), "active");
                var repel = Real(d.W, "p1", KeyOf("Repel"), "hand"); d.W.Engine.RebaselineInvariants();
                try { d.W.Engine.Act(new PlayTrainerAction("p1", repel.InstanceId)); d.Settle(); } catch (RuleViolation) { }
                return d.W.P2.Active!;
            }
            var basicNow = ActiveAfter("Dummy", out var basicBefore);
            Assert.True(basicNow != basicBefore, "a Basic Active Pokemon is switched out");
            var stageNow = ActiveAfter("A3a-031", out var stageBefore);
            Assert.True(stageNow == stageBefore, "a Stage 1 Active Pokemon stays");
        });

        Row("Gladion", "play", "puts 1 random Type: Null or Silvally from your deck into your hand; other cards stay", () =>
        {
            var d = new Duel("Nihilego", null); d.W.P1.Deck.Clear();
            var nul = Real(d.W, "p1", KeyOf("Type: Null"), "deck"); var sil = Real(d.W, "p1", KeyOf("Silvally"), "deck"); var other = Real(d.W, "p1", KeyOf("Marill"), "deck");
            var gladion = Real(d.W, "p1", KeyOf("Gladion"), "hand"); d.W.Engine.RebaselineInvariants();
            d.W.Engine.Act(new PlayTrainerAction("p1", gladion.InstanceId)); d.Settle();
            int got = new[] { nul, sil }.Count(c => d.W.P1.Hand.Any(h => h.InstanceId == c.InstanceId));
            Assert.Equal(1, got, "exactly one of Type: Null and Silvally is now in the hand");
            Assert.True(d.W.P1.Deck.Any(c => c.InstanceId == other.InstanceId), "Marill stays in the deck");
            Assert.Equal(2, d.W.P1.Deck.Count, "two cards are left in the deck");
        });

        Row("Juliana", "play", "puts a random Stage 2 Pokemon from your deck into your hand; Basic and Stage 1 Pokemon stay", () =>
        {
            var d = new Duel("Nihilego", null); d.W.P1.Deck.Clear();
            var s2 = Real(d.W, "p1", KeyOf("Luxray"), "deck"); var s1 = Real(d.W, "p1", KeyOf("A3a-031"), "deck"); var basic = Real(d.W, "p1", KeyOf("Marill"), "deck");
            var juliana = Real(d.W, "p1", KeyOf("Juliana"), "hand"); d.W.Engine.RebaselineInvariants();
            d.W.Engine.Act(new PlayTrainerAction("p1", juliana.InstanceId)); d.Settle();
            Assert.True(d.W.P1.Hand.Any(c => c.InstanceId == s2.InstanceId), "the Stage 2 Pokemon is in the hand");
            Assert.True(d.W.P1.Deck.Any(c => c.InstanceId == s1.InstanceId) && d.W.P1.Deck.Any(c => c.InstanceId == basic.InstanceId), "the Stage 1 and the Basic stay in the deck");
        });


        // ---- Set Coverage - Round 3, batch 4
        Row("Blitzle", "rear-kick", "40 damage", Hits("Blitzle", "rear-kick", 40));
        Row("Zebstrika", "head-bolt", "70 damage", Hits("Zebstrika", "head-bolt", 70));
        Row("A3a-011", "bite", "20 damage", Hits("A3a-011", "bite", 20));
        Row("Medicham", "high-jump-kick", "50 damage", Hits("Medicham", "high-jump-kick", 50));
        Row("A3a-035", "sandy-shot", "30 damage", Hits("A3a-035", "sandy-shot", 30));
        Row("Aron", "headbutt", "40 damage", Hits("Aron", "headbutt", 40));
        Row("Lairon", "lunge-out", "60 damage", Hits("Lairon", "lunge-out", 60));

        int CoinDamage(string mon, string attack, params bool[] coins) => new Duel(mon, Pay(mon, attack), coins).Attack(attack).Foe.Damage;

        Row("Rowlet", "fury-attack", "flip 3 coins; 10 damage for each heads", () =>
        {
            Assert.Equal(30, CoinDamage("Rowlet", "fury-attack", true, true, true), "three heads");
            Assert.Equal(10, CoinDamage("Rowlet", "fury-attack", false, true, false), "one head");
            Assert.Equal(0, CoinDamage("Rowlet", "fury-attack", false, false, false), "no heads: nothing");
        });
        Row("Poipole", "2-step", "flip 2 coins; 20 damage for each heads", () =>
        {
            Assert.Equal(40, CoinDamage("Poipole", "2-step", true, true), "both heads");
            Assert.Equal(20, CoinDamage("Poipole", "2-step", true, false), "one head");
            Assert.Equal(0, CoinDamage("Poipole", "2-step", false, false), "none");
        });
        Row("Alolan Dugtrio ex", "triplet-headbutt", "flip 3 coins; 60 damage for each heads", () =>
        {
            Assert.Equal(180, CoinDamage("Alolan Dugtrio ex", "triplet-headbutt", true, true, true), "three heads");
            Assert.Equal(60, CoinDamage("Alolan Dugtrio ex", "triplet-headbutt", false, true, false), "one head");
            Assert.Equal(0, CoinDamage("Alolan Dugtrio ex", "triplet-headbutt", false, false, false), "none");
        });
        Row("Meditite", "trip-over", "10 damage; if the coin is heads, 20 more", () =>
        {
            Assert.Equal(30, CoinDamage("Meditite", "trip-over", true), "heads");
            Assert.Equal(10, CoinDamage("Meditite", "trip-over", false), "tails");
        });
        Row("A3a-046", "happened-to-headbutt", "flip a coin; tails does nothing, heads 40 damage", () =>
        {
            Assert.Equal(40, CoinDamage("A3a-046", "happened-to-headbutt", true), "heads");
            Assert.Equal(0, CoinDamage("A3a-046", "happened-to-headbutt", false), "tails: nothing");
        });

        // "20/70 damage to 1 of your opponent's Pokemon": the player chooses the Active or a Benched Pokemon, and only that one takes it
        Action Snipes(string mon, string attack, int damage) => () =>
        {
            foreach (var bench in new[] { false, true })
            {
                var d = new Duel(mon, Pay(mon, attack)); d.W.Engine.Act(new AttackAction("p1", attack));
                var target = bench ? d.W.P2.Bench[0] : d.Foe;
                d.W.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(d.W.S.PendingChoice!.ContextId, target.InstanceId))); d.Settle();
                Assert.Equal(damage, target.Damage, bench ? "the chosen Benched Pokemon" : "the chosen Active Pokemon");
                Assert.Equal(damage, d.W.P2.Active!.Damage + d.W.P2.Bench.Sum(b => b.Damage), "and nobody else");
            }
        };
        Row("Dartrix", "skill-dive", "20 damage to 1 of the opponent's Pokemon", Snipes("Dartrix", "skill-dive", 20));
        Row("Decidueye", "sniping-arrow", "70 damage to 1 of the opponent's Pokemon", Snipes("Decidueye", "sniping-arrow", 70));

        Row("Naganadel", "electro-house", "40 damage and the Defending Pokemon is Poisoned", () =>
        {
            var d = new Duel("Naganadel", Pay("Naganadel", "electro-house")).Attack("electro-house");
            Assert.True(d.Foe.StatusConditions.Contains(StatusCondition.Poisoned), "Poisoned");
            Assert.Equal(50, d.Foe.Damage, "40 + 10 Poison at the Checkup");
        });
        Row("Xurkitree", "electronica", "60 damage and the Defending Pokemon is Confused", () =>
        {
            var d = new Duel("Xurkitree", Pay("Xurkitree", "electronica")).Attack("electronica");
            Assert.True(d.Foe.StatusConditions.Contains(StatusCondition.Confused), "Confused");
            Assert.Equal(60, d.Foe.Damage, "damage");
        });
        Row("A3a-012", "crunch", "50 damage; on heads a random Energy is discarded from the Defending Pokemon", () =>
        {
            int Left(bool heads)
            {
                var d = new Duel("A3a-012", Pay("A3a-012", "crunch"), heads); d.Foe.AttachedEnergy.AddRange(new[] { "grass", "fire" }); d.W.Engine.RebaselineInvariants();
                d.Attack("crunch"); Assert.Equal(50, d.Foe.Damage, "damage");
                return d.Foe.AttachedEnergy.Count;
            }
            Assert.Equal(1, Left(true), "heads: one of the two is discarded");
            Assert.Equal(2, Left(false), "tails: none");
        });
        Row("A3a-036", "sand-tomb", "90 damage; during the opponent's next turn the Defending Pokemon can't retreat", () =>
        {
            bool CanRetreat(bool attacked)
            {
                var d = new Duel("A3a-036", Pay("A3a-036", "sand-tomb")); d.Foe.AttachedEnergy.AddRange(new[] { "grass", "grass", "grass" }); d.W.Engine.RebaselineInvariants();
                if (attacked) { d.Attack("sand-tomb"); Assert.Equal(90, d.Foe.Damage, "damage"); } else d.W.Engine.Act(new EndTurnAction("p1"));
                d.W.S.Phase = TurnPhase.Action;
                return d.W.Engine.GenerateLegalActions("p2").OfType<RetreatAction>().Any();
            }
            Assert.True(CanRetreat(false), "control: with Energy and a Bench it could retreat");
            Assert.True(!CanRetreat(true), "after Sand Tomb it can't");
        });
        Row("Aggron", "giga-impact", "150 damage; during your next turn this Pokemon can't use Giga Impact", () =>
        {
            var d = new Duel("Aggron", Pay("Aggron", "giga-impact")).Attack("giga-impact");
            Assert.Equal(150, d.Foe.Damage, "damage");
            d.W.Engine.Act(new EndTurnAction("p2")); d.W.S.Phase = TurnPhase.Action;
            Check.Throws<RuleViolation>(() => d.W.Engine.Act(new AttackAction("p1", "giga-impact")));
        });
        Row("Stakataka", "brass-rock", "40 damage; during the opponent's next turn this Pokemon takes 20 less damage from attacks", () =>
        {
            int Taken(bool attacked)
            {
                var d = new Duel("Stakataka", Pay("Stakataka", "brass-rock"));
                Real(d.W, "p2", KeyOf("Celesteela"), "active", Pay("Celesteela", "moombahton")); d.W.Rng.Coins.Enqueue(true); d.W.Engine.RebaselineInvariants();
                if (attacked) d.W.Engine.Act(new AttackAction("p1", "brass-rock")); else d.W.Engine.Act(new EndTurnAction("p1"));
                d.W.S.Phase = TurnPhase.Action;
                d.W.Engine.Act(new AttackAction("p2", "moombahton")); d.Settle();
                return d.Me.Damage;
            }
            Assert.Equal(100, Taken(false), "control: Moombahton does 100");
            Assert.Equal(80, Taken(true), "after Brass Rock: 20 less");
        });


        // ---- Set Coverage - Round 3, batch 5 (the rest of A3a)
        Row("A3a-001", "seed-bomb", "20 damage", Hits("A3a-001", "seed-bomb", 20));
        Row("A3a-002", "cut", "60 damage", Hits("A3a-002", "cut", 60));
        Row("Kartana", "thrash-metal", "40 damage", Hits("Kartana", "thrash-metal", 40));
        Row("Mantine", "surf", "50 damage", Hits("Mantine", "surf", 50));
        Row("Emolga", "static-shock", "30 damage", Hits("Emolga", "static-shock", 30));
        Row("Clefairy", "pound", "10 damage", Hits("Clefairy", "pound", 10));
        Row("Clefable", "moon-kick", "60 damage", Hits("Clefable", "moon-kick", 60));
        Row("Phantump", "spooky-shot", "30 damage", Hits("Phantump", "spooky-shot", 30));
        Row("Trevenant", "wrack-down", "70 damage", Hits("Trevenant", "wrack-down", 70));
        Row("A3a-032", "rock-throw", "40 damage", Hits("A3a-032", "rock-throw", 40));
        Row("Sandile", "bite", "20 damage", Hits("Sandile", "bite", 20));
        Row("Krokorok", "light-punch", "40 damage", Hits("Krokorok", "light-punch", 40));
        Row("A3a-051", "spike-sting", "40 damage", Hits("A3a-051", "spike-sting", 40));
        Row("A3a-057", "ram", "40 damage", Hits("A3a-057", "ram", 40));
        Row("A3a-059", "hammer-in", "70 damage", Hits("A3a-059", "hammer-in", 70));
        Row("Tapu Koko ex", "mach-bolt", "90 damage", Hits("Tapu Koko ex", "mach-bolt", 90));
        Row("A3a-021", "lightning-claw", "50 damage", Hits("A3a-021", "lightning-claw", 50));
        Row("Guzzlord ex", "tyrannical-hole", "120 damage", Hits("Guzzlord ex", "tyrannical-hole", 120));
        Row("A3a-052", "spinning-attack", "70 damage", Hits("A3a-052", "spinning-attack", 70));

        Row("Blacephalon", "beat-punk", "130 damage; this Pokemon also does 70 damage to itself", () =>
        {
            var d = new Duel("Blacephalon", Pay("Blacephalon", "beat-punk")).Attack("beat-punk");
            Assert.Equal(130, d.Foe.Damage, "the Defending Pokemon"); Assert.Equal(70, d.Me.Damage, "itself");
        });
        Row("Tapu Koko ex", "plasma-hurricane", "20 damage; a [L] Energy from the Energy Zone is attached to this Pokemon", () =>
        {
            var d = new Duel("Tapu Koko ex", Pay("Tapu Koko ex", "plasma-hurricane")); d.W.P1.EnergyTypes.Clear(); d.W.P1.EnergyTypes.Add("lightning"); d.W.Engine.RebaselineInvariants();
            d.Attack("plasma-hurricane");
            Assert.Equal(20, d.Foe.Damage, "damage"); Assert.Equal(2, d.Me.AttachedEnergy.Count, "one more Energy"); Assert.Equal("lightning", d.Me.AttachedEnergy.Last(), "a Lightning one");
        });
        Row("A3a-021", "thunderclap-flash", "at the end of your first turn, a [L] Energy from the Energy Zone is attached to this Pokemon (not at the end of a later turn)", () =>
        {
            int After(int turnsTaken)
            {
                var d = new Duel("A3a-021", null); d.W.P1.EnergyTypes.Clear(); d.W.P1.EnergyTypes.Add("lightning"); d.W.P1.TurnsTaken = turnsTaken; d.W.Engine.RebaselineInvariants();
                d.W.Engine.Act(new EndTurnAction("p1")); d.Settle();
                return d.Me.AttachedEnergy.Count;
            }
            Assert.Equal(1, After(1), "your first turn ends (the counter is 1 during it): one Lightning Energy");
            Assert.Equal(0, After(3), "a later turn: nothing");
        });
        Row("A3a-033", "lycanfang", "130 damage; discard a [F] Energy from this Pokemon", () =>
        {
            var d = new Duel("A3a-033", Pay("A3a-033", "lycanfang")).Attack("lycanfang");
            Assert.Equal(130, d.Foe.Damage, "damage"); Assert.Equal(2, d.Me.AttachedEnergy.Count, "one Energy fewer");
            Assert.Equal(1, d.Me.AttachedEnergy.Count(e => e == "fighting"), "a [F] one went"); Assert.Equal(1, d.W.P1.EnergyDiscard.Count, "to the Energy Discard Pile");
        });
        Row("Alolan Meowth", "meddle", "discard a random Pokemon Tool card from the opponent's hand; other cards stay", () =>
        {
            var d = new Duel("Alolan Meowth", Pay("Alolan Meowth", "meddle"));
            var tool = Real(d.W, "p2", KeyOf("Beastite"), "hand"); var other = Real(d.W, "p2", KeyOf("Looker"), "hand"); d.W.Engine.RebaselineInvariants();
            d.Attack("meddle");
            Assert.True(d.W.P2.Discard.Any(c => c.InstanceId == tool.InstanceId), "the Tool card is discarded");
            Assert.True(d.W.P2.Hand.Any(c => c.InstanceId == other.InstanceId), "the Supporter stays in the hand");
            Assert.Equal(0, d.Foe.Damage, "no damage");
        });
        Row("Alolan Persian", "fake-out", "50 damage; flip a coin: heads, the Defending Pokemon is Paralyzed", () =>
        {
            var h = new Duel("Alolan Persian", Pay("Alolan Persian", "fake-out"), true).Attack("fake-out");
            Assert.True(h.Foe.StatusConditions.Contains(StatusCondition.Paralyzed), "heads: Paralyzed"); Assert.Equal(50, h.Foe.Damage, "damage");
            var t = new Duel("Alolan Persian", Pay("Alolan Persian", "fake-out"), false).Attack("fake-out");
            Assert.True(!t.Foe.StatusConditions.Contains(StatusCondition.Paralyzed), "tails: not"); Assert.Equal(50, t.Foe.Damage, "damage");
        });
        Row("Krookodile", "poaching-fangs", "90 damage; flip 3 coins, and for each heads a random card from the opponent's hand is shown and shuffled into their deck", () =>
        {
            (int shuffled, int damage) Run(params bool[] coins)
            {
                var d = new Duel("Krookodile", Pay("Krookodile", "poaching-fangs"), coins);
                for (int i = 0; i < 4; i++) Real(d.W, "p2", KeyOf("Looker"), "hand"); d.W.Engine.RebaselineInvariants();
                d.Attack("poaching-fangs");
                // (the opponent draws for their turn right after, so the hand and deck sizes are counted from the events, not from the piles)
                return (d.W.Log("CardsShuffledIntoDeck").Sum(l => ((PocketEngine.Events.CardsShuffledIntoDeck)l.Data!).Count), d.Foe.Damage);
            }
            Assert.Equal((2, 90), Run(true, false, true), "two heads: two cards go from the hand into the deck");
            Assert.Equal((0, 90), Run(false, false, false), "no heads: none");
        });
        Row("Guzzlord ex", "grindcore", "30 damage; flip a coin until tails, and for each heads discard a random Energy from the Defending Pokemon", () =>
        {
            int Left(params bool[] coins)
            {
                var d = new Duel("Guzzlord ex", Pay("Guzzlord ex", "grindcore"), coins); d.Foe.AttachedEnergy.AddRange(new[] { "grass", "fire", "water" }); d.W.Engine.RebaselineInvariants();
                d.Attack("grindcore"); Assert.Equal(30, d.Foe.Damage, "damage");
                return d.Foe.AttachedEnergy.Count;
            }
            Assert.Equal(1, Left(true, true, false), "two heads then tails: two Energy discarded");
            Assert.Equal(3, Left(false), "tails at once: none");
        });
        Row("A3a-052", "steel-spikes", "while Active, when damaged by an attack the Attacking Pokemon takes 20; on the Bench it does nothing", () =>
        {
            int Reflected(bool active)
            {
                var d = new Duel(active ? "A3a-052" : "Buzzwole ex", null); if (!active) Real(d.W, "p1", KeyOf("A3a-052"), "bench");
                var atk = Real(d.W, "p2", KeyOf("Celesteela"), "active", Pay("Celesteela", "moombahton")); d.W.Rng.Coins.Enqueue(true); d.W.Engine.RebaselineInvariants();
                d.W.Engine.Act(new EndTurnAction("p1")); d.W.S.Phase = TurnPhase.Action;
                d.W.Engine.Act(new AttackAction("p2", "moombahton")); d.Settle();
                return atk.Damage;
            }
            Assert.Equal(20, Reflected(true), "Active: 20 to the attacker"); Assert.Equal(0, Reflected(false), "on the Bench: nothing");
        });


        // ---- Set Coverage - Round 3, batch 6 (B3a, first twenty)
        Row("Surskit", "ram", "10 damage", Hits("Surskit", "ram", 10));
        Row("Psyduck", "ram", "10 damage", Hits("Psyduck", "ram", 10));
        Row("Buizel", "surf", "40 damage", Hits("Buizel", "surf", 40));
        Row("Floatzel", "waterfall", "90 damage", Hits("Floatzel", "waterfall", 90));
        Row("Snom", "gnaw", "20 damage", Hits("Snom", "gnaw", 20));
        Row("Frosmoth", "aurora-beam", "60 damage", Hits("Frosmoth", "aurora-beam", 60));
        Row("B3a-014", "bite", "30 damage", Hits("B3a-014", "bite", 30));
        Row("Greavard", "sharp-fang", "20 damage", Hits("Greavard", "sharp-fang", 20));
        Row("Houndstone", "spooky-shot", "70 damage", Hits("Houndstone", "spooky-shot", 70));

        Row("Masquerain", "air-slash", "70 damage; discard a random Energy from this Pokemon", () =>
        {
            var d = new Duel("Masquerain", Pay("Masquerain", "air-slash")).Attack("air-slash");
            Assert.Equal(70, d.Foe.Damage, "damage"); Assert.Equal(1, d.Me.AttachedEnergy.Count, "one of its two Energy is gone"); Assert.Equal(1, d.W.P1.EnergyDiscard.Count, "to the Energy Discard Pile");
        });
        Row("Golduck", "psychic", "20 damage, and 20 more for each Energy attached to the opponent's Active Pokemon", () =>
        {
            int Dmg(int energy)
            {
                var d = new Duel("Golduck", Pay("Golduck", "psychic")); d.Foe.AttachedEnergy.AddRange(Enumerable.Repeat("fire", energy)); d.W.Engine.RebaselineInvariants();
                return d.Attack("psychic").Foe.Damage;
            }
            Assert.Equal(20, Dmg(0), "no Energy"); Assert.Equal(80, Dmg(3), "three Energy");
        });
        Row("B3a-015", "spark", "20 damage, and 10 damage to 1 of the opponent's Benched Pokemon", () =>
        {
            var d = new Duel("B3a-015", Pay("B3a-015", "spark")); d.W.Engine.Act(new AttackAction("p1", "spark"));
            var target = d.W.P2.Bench[0];
            d.W.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(d.W.S.PendingChoice!.ContextId, target.InstanceId))); d.Settle();
            Assert.Equal(20, d.Foe.Damage, "the Defending Pokemon"); Assert.Equal(10, target.Damage, "the chosen Benched Pokemon"); Assert.Equal(10, d.W.P2.Bench.Sum(b => b.Damage), "and nobody else on the Bench");
        });
        Row("B3a-056", "tail-whip", "flip a coin; on heads the Defending Pokemon can't attack during the opponent's next turn", () =>
        {
            bool OpponentCanAttack(bool heads)
            {
                var d = new Duel("B3a-056", Pay("B3a-056", "tail-whip"), heads);
                Real(d.W, "p2", KeyOf("Celesteela"), "active", Pay("Celesteela", "moombahton")); d.W.Rng.Coins.Enqueue(true); d.W.Engine.RebaselineInvariants();
                d.W.Engine.Act(new AttackAction("p1", "tail-whip")); d.Settle(); d.W.S.Phase = TurnPhase.Action;
                try { d.W.Engine.Act(new AttackAction("p2", "moombahton")); return true; } catch (RuleViolation) { return false; }
            }
            Assert.True(!OpponentCanAttack(true), "heads: it can't attack"); Assert.True(OpponentCanAttack(false), "tails: it can");
        });
        Row("Vaporeon", "impound", "60 damage; during the opponent's next turn the Defending Pokemon can't retreat", () =>
        {
            bool CanRetreat(bool attacked)
            {
                var d = new Duel("Vaporeon", Pay("Vaporeon", "impound")); d.Foe.AttachedEnergy.AddRange(new[] { "grass", "grass", "grass" }); d.W.Engine.RebaselineInvariants();
                if (attacked) { d.Attack("impound"); Assert.Equal(60, d.Foe.Damage, "damage"); } else d.W.Engine.Act(new EndTurnAction("p1"));
                d.W.S.Phase = TurnPhase.Action;
                return d.W.Engine.GenerateLegalActions("p2").OfType<RetreatAction>().Any();
            }
            Assert.True(CanRetreat(false), "control: it could retreat"); Assert.True(!CanRetreat(true), "after Impound it can't");
        });
        Row("B3a-020", "hypnoblast", "40 damage; the Defending Pokemon is now Asleep", () =>
        {
            var d = new Duel("B3a-020", Pay("B3a-020", "hypnoblast"), false).Attack("hypnoblast"); // (the Checkup coin is tails: it stays asleep)
            Assert.True(d.Foe.StatusConditions.Contains(StatusCondition.Asleep), "Asleep"); Assert.Equal(40, d.Foe.Damage, "damage");
        });
        Row("B3a-037", "confuse-ray", "50 damage; the Defending Pokemon is now Confused", () =>
        {
            var d = new Duel("B3a-037", Pay("B3a-037", "confuse-ray")).Attack("confuse-ray");
            Assert.True(d.Foe.StatusConditions.Contains(StatusCondition.Confused), "Confused"); Assert.Equal(50, d.Foe.Damage, "damage");
        });
        Row("Flittle", "psy-bolt", "10 damage; flip a coin: heads, the Defending Pokemon is Paralyzed", () =>
        {
            var h = new Duel("Flittle", Pay("Flittle", "psy-bolt"), true).Attack("psy-bolt");
            Assert.True(h.Foe.StatusConditions.Contains(StatusCondition.Paralyzed), "heads: Paralyzed"); Assert.Equal(10, h.Foe.Damage, "damage");
            var t = new Duel("Flittle", Pay("Flittle", "psy-bolt"), false).Attack("psy-bolt");
            Assert.True(!t.Foe.StatusConditions.Contains(StatusCondition.Paralyzed), "tails: not"); Assert.Equal(10, t.Foe.Damage, "damage");
        });
        Row("Espathra", "lumina-crash", "50 damage; during your next turn the Defending Pokemon takes 50 more damage from attacks", () =>
        {
            var d = new Duel("Espathra", Pay("Espathra", "lumina-crash")).Attack("lumina-crash");
            Assert.Equal(50, d.Foe.Damage, "first use");
            d.W.Engine.Act(new EndTurnAction("p2")); d.W.S.Phase = TurnPhase.Action; d.Attack("lumina-crash");
            Assert.Equal(150, d.Foe.Damage, "the second use does 50 + 50 more");
        });
        Row("B3a-038", "quick-attack", "10 damage; if the coin is heads, 20 more", () =>
        {
            Assert.Equal(30, CoinDamage("B3a-038", "quick-attack", true), "heads"); Assert.Equal(10, CoinDamage("B3a-038", "quick-attack", false), "tails");
        });
        Row("Weavile", "raid", "40 damage; 20 more if this Pokemon evolved this turn", () =>
        {
            int Dmg(bool evolved)
            {
                var d = new Duel("Weavile", Pay("Weavile", "raid")); if (evolved) d.Me.TurnEvolved = d.W.S.TurnNumber;
                return d.Attack("raid").Foe.Damage;
            }
            Assert.Equal(40, Dmg(false), "control"); Assert.Equal(60, Dmg(true), "evolved this turn: 20 more");
        });


        // ---- Set Coverage - Round 3, batch 7 (B3a, the middle)
        Row("Nacli", "headbutt", "20 damage", Hits("Nacli", "headbutt", 20));
        Row("Naclstack", "rock-throw", "50 damage", Hits("Naclstack", "rock-throw", 50));
        Row("Garganacl", "land-crush", "90 damage", Hits("Garganacl", "land-crush", 90));
        Row("B3a-041", "slash", "30 damage", Hits("B3a-041", "slash", 30));
        Row("B3a-042", "dark-cutter", "50 damage", Hits("B3a-042", "dark-cutter", 50));
        Row("Glimmet", "hang-down", "20 damage", Hits("Glimmet", "hang-down", 20));
        Row("Corviknight", "metal-claw", "90 damage", Hits("Corviknight", "metal-claw", 90));
        Row("Cufant", "strength", "60 damage", Hits("Cufant", "strength", 60));
        Row("Girafarig", "headbang", "30 damage", Hits("Girafarig", "headbang", 30));
        Row("Dunsparce", "rollout", "30 damage", Hits("Dunsparce", "rollout", 30));
        Row("Rufflet", "peck", "30 damage", Hits("Rufflet", "peck", 30));
        Row("Corvisquire", "flap", "40 damage", Hits("Corvisquire", "flap", 40));

        Row("B3a-016", "volt-wave", "60 damage; flip a coin: heads, the Defending Pokemon is Paralyzed", () =>
        {
            var h = new Duel("B3a-016", Pay("B3a-016", "volt-wave"), true).Attack("volt-wave");
            Assert.True(h.Foe.StatusConditions.Contains(StatusCondition.Paralyzed), "heads: Paralyzed"); Assert.Equal(60, h.Foe.Damage, "damage");
            var t = new Duel("B3a-016", Pay("B3a-016", "volt-wave"), false).Attack("volt-wave");
            Assert.True(!t.Foe.StatusConditions.Contains(StatusCondition.Paralyzed), "tails: not"); Assert.Equal(60, t.Foe.Damage, "damage");
        });
        Row("Garganacl", "blessed-salt", "during Pokemon Checkup, heal 10 damage from each of your Pokemon (Active and Bench; not the opponent's)", () =>
        {
            var d = new Duel("Garganacl", null); d.Me.Damage = 30; d.W.P1.Bench[0].Damage = 20; d.Foe.Damage = 40;
            d.W.Engine.Act(new EndTurnAction("p1")); d.Settle();
            Assert.Equal(20, d.Me.Damage, "the Active Pokemon"); Assert.Equal(10, d.W.P1.Bench[0].Damage, "a Benched Pokemon"); Assert.Equal(40, d.Foe.Damage, "the opponent's is not healed");
        });
        Row("B3a-043", "overlord-s-blade", "60 damage, and 40 more for each time your Pokemon have been Knocked Out during this game", () =>
        {
            int Dmg(int knockedOut)
            {
                var d = new Duel("B3a-043", Pay("B3a-043", "overlord-s-blade")); d.W.P1.KnockedOutCount = knockedOut;
                return d.Attack("overlord-s-blade").Foe.Damage;
            }
            Assert.Equal(60, Dmg(0), "none yet"); Assert.Equal(140, Dmg(2), "two Knock Outs");
        });
        Row("Glimmora", "venomous-hit", "30 damage; the Defending Pokemon is now Poisoned", () =>
        {
            var d = new Duel("Glimmora", Pay("Glimmora", "venomous-hit")).Attack("venomous-hit");
            Assert.True(d.Foe.StatusConditions.Contains(StatusCondition.Poisoned), "Poisoned"); Assert.Equal(40, d.Foe.Damage, "30 + 10 Poison at the Checkup");
        });
        Row("Glimmora", "shattering-crystal", "when it is Knocked Out, flip a coin: heads, the opponent gets no points for it", () =>
        {
            int OpponentPoints(bool heads)
            {
                var d = new Duel("Glimmora", null);
                Real(d.W, "p2", KeyOf("Celesteela"), "active", Pay("Celesteela", "moombahton")); d.W.Rng.Coins.Enqueue(true); d.W.Rng.Coins.Enqueue(heads); d.W.Engine.RebaselineInvariants();
                d.W.Engine.Act(new EndTurnAction("p1")); d.W.S.Phase = TurnPhase.Action;
                d.W.Engine.Act(new AttackAction("p2", "moombahton")); d.Settle(); // 100 damage Knocks Glimmora Out (90 HP)
                return d.W.P2.Points;
            }
            Assert.Equal(0, OpponentPoints(true), "heads: no points"); Assert.Equal(1, OpponentPoints(false), "tails: the usual point");
        });
        Row("Copperajah", "iron-swing", "flip 2 coins; 100 damage for each heads", () =>
        {
            Assert.Equal(200, CoinDamage("Copperajah", "iron-swing", true, true), "two heads"); Assert.Equal(100, CoinDamage("Copperajah", "iron-swing", true, false), "one head"); Assert.Equal(0, CoinDamage("Copperajah", "iron-swing", false, false), "none");
        });
        Row("Farigiraf", "double-hit", "flip 2 coins; 60 damage for each heads", () =>
        {
            Assert.Equal(120, CoinDamage("Farigiraf", "double-hit", true, true), "two heads"); Assert.Equal(60, CoinDamage("Farigiraf", "double-hit", false, true), "one head"); Assert.Equal(0, CoinDamage("Farigiraf", "double-hit", false, false), "none");
        });
        Row("B3a-061", "fury-attack", "flip 3 coins; 10 damage for each heads", () =>
        {
            Assert.Equal(30, CoinDamage("B3a-061", "fury-attack", true, true, true), "three heads"); Assert.Equal(10, CoinDamage("B3a-061", "fury-attack", false, true, false), "one head"); Assert.Equal(0, CoinDamage("B3a-061", "fury-attack", false, false, false), "none");
        });
        Row("Hawlucha", "acrobatics", "10 damage; flip 2 coins, 20 more for each heads", () =>
        {
            Assert.Equal(50, CoinDamage("Hawlucha", "acrobatics", true, true), "two heads"); Assert.Equal(30, CoinDamage("Hawlucha", "acrobatics", true, false), "one head"); Assert.Equal(10, CoinDamage("Hawlucha", "acrobatics", false, false), "none");
        });
        Row("Rookidee", "claw", "flip a coin; tails does nothing, heads 40 damage", () =>
        {
            Assert.Equal(40, CoinDamage("Rookidee", "claw", true), "heads"); Assert.Equal(0, CoinDamage("Rookidee", "claw", false), "tails: nothing");
        });
        Row("Braviary", "brave-bird", "100 damage; this Pokemon also does 20 damage to itself", () =>
        {
            var d = new Duel("Braviary", Pay("Braviary", "brave-bird")).Attack("brave-bird"); Assert.Equal(100, d.Foe.Damage, "the Defending Pokemon"); Assert.Equal(20, d.Me.Damage, "itself");
        });
        Row("Flamigo", "nosedive", "80 damage; this Pokemon also does 20 damage to itself", () =>
        {
            var d = new Duel("Flamigo", Pay("Flamigo", "nosedive")).Attack("nosedive"); Assert.Equal(80, d.Foe.Damage, "the Defending Pokemon"); Assert.Equal(20, d.Me.Damage, "itself");
        });
        Row("Dudunsparce", "sudden-drilling", "60 damage; if it evolved this turn, discard 2 random Energy from the Defending Pokemon", () =>
        {
            int Left(bool evolved)
            {
                var d = new Duel("Dudunsparce", Pay("Dudunsparce", "sudden-drilling")); if (evolved) d.Me.TurnEvolved = d.W.S.TurnNumber;
                d.Foe.AttachedEnergy.AddRange(new[] { "grass", "fire", "water" }); d.W.Engine.RebaselineInvariants();
                d.Attack("sudden-drilling"); Assert.Equal(60, d.Foe.Damage, "damage"); return d.Foe.AttachedEnergy.Count;
            }
            Assert.Equal(3, Left(false), "control: nothing discarded"); Assert.Equal(1, Left(true), "evolved this turn: two discarded");
        });
        Row("Altaria", "fly", "flip a coin: tails does nothing; heads 50 damage and, during the opponent's next turn, all damage from attacks done to this Pokemon is prevented", () =>
        {
            Assert.Equal(0, new Duel("Altaria", Pay("Altaria", "fly"), false).Attack("fly").Foe.Damage, "tails: nothing");
            int OpponentPoints(bool fly)
            {
                var d = new Duel("Altaria", Pay("Altaria", "fly"), true);
                Real(d.W, "p2", KeyOf("Celesteela"), "active", Pay("Celesteela", "moombahton")); d.W.Rng.Coins.Enqueue(true); d.W.Engine.RebaselineInvariants();
                if (fly) { d.W.Engine.Act(new AttackAction("p1", "fly")); d.Settle(); } else d.W.Engine.Act(new EndTurnAction("p1"));
                d.W.S.Phase = TurnPhase.Action;
                d.W.Engine.Act(new AttackAction("p2", "moombahton")); d.Settle(); // 100 damage Knocks Altaria Out (100 HP) unless prevented
                return d.W.P2.Points;
            }
            Assert.Equal(1, OpponentPoints(false), "control: Moombahton Knocks it Out"); Assert.Equal(0, OpponentPoints(true), "after a heads Fly: the damage is prevented");
            Assert.Equal(50, new Duel("Altaria", Pay("Altaria", "fly"), true).Attack("fly").Foe.Damage, "heads: 50 damage");
        });


        // ---- Set Coverage - Round 3, batch 8 (B3a, the Ancient and Future cards)
        Row("Brute Bonnet", "spirited-smack", "flip a coin; tails does nothing, heads 90 damage", () =>
        {
            Assert.Equal(90, CoinDamage("Brute Bonnet", "spirited-smack", true), "heads"); Assert.Equal(0, CoinDamage("Brute Bonnet", "spirited-smack", false), "tails: nothing");
        });
        Row("Slither Wing", "wildly-writhe", "120 damage; this Pokemon also does 60 damage to itself", () =>
        {
            var d = new Duel("Slither Wing", Pay("Slither Wing", "wildly-writhe")).Attack("wildly-writhe"); Assert.Equal(120, d.Foe.Damage, "the Defending Pokemon"); Assert.Equal(60, d.Me.Damage, "itself");
        });
        Row("Iron Bundle ex", "cold-start", "60 damage; the first time this Pokemon attacks after coming into play: 20 more and the Defending Pokemon is Paralyzed", () =>
        {
            var first = new Duel("Iron Bundle ex", Pay("Iron Bundle ex", "cold-start")).Attack("cold-start");
            Assert.Equal(80, first.Foe.Damage, "first attack: 60 + 20"); Assert.True(first.Foe.StatusConditions.Contains(StatusCondition.Paralyzed), "and Paralyzed");
            var later = new Duel("Iron Bundle ex", Pay("Iron Bundle ex", "cold-start")); later.Me.AttacksUsed = 1; later.Attack("cold-start");
            Assert.Equal(60, later.Foe.Damage, "a later attack: 60"); Assert.True(!later.Foe.StatusConditions.Contains(StatusCondition.Paralyzed), "not Paralyzed");
        });
        Row("Iron Hands", "successive-slapping", "flip 2 coins; 70 damage for each heads", () =>
        {
            Assert.Equal(140, CoinDamage("Iron Hands", "successive-slapping", true, true), "two heads"); Assert.Equal(70, CoinDamage("Iron Hands", "successive-slapping", true, false), "one head"); Assert.Equal(0, CoinDamage("Iron Hands", "successive-slapping", false, false), "none");
        });
        Row("Iron Thorns", "binary-thunder", "40 damage; 40 more if the opponent's Active Pokemon is a Pokemon ex", () =>
        {
            Assert.Equal(40, new Duel("Iron Thorns", Pay("Iron Thorns", "binary-thunder")).Attack("binary-thunder").Foe.Damage, "not an ex");
            var d = new Duel("Iron Thorns", Pay("Iron Thorns", "binary-thunder")); var ex = Real(d.W, "p2", KeyOf("Buzzwole ex"), "active"); d.W.Engine.RebaselineInvariants();
            d.Attack("binary-thunder"); Assert.Equal(80, ex.Damage, "an ex: 40 + 40");
        });
        Row("Miraidon ex", "hadron-ray", "20 damage, and 20 more for each [L] Energy attached to this Pokemon", () =>
        {
            int Dmg(params string[] energy) => new Duel("Miraidon ex", energy).Attack("hadron-ray").Foe.Damage;
            Assert.Equal(20, Dmg("fire", "fire", "fire"), "no [L]"); Assert.Equal(60, Dmg("lightning", "lightning", "fire"), "two [L]");
        });
        // "when you put this Pokemon from your hand onto your Bench, you may switch it with your Active Pokemon; if you do, move all of your Energy in play to it" (Miraidon ex, Koraidon ex)
        Action LegendaryDrive(string card, string ability) => () =>
        {
            foreach (var use in new[] { true, false })
            {
                var d = new Duel("Nihilego", new[] { "psychic", "psychic" }); var bench0 = d.W.P1.Bench[0]; bench0.AttachedEnergy.Add("fire");
                var mon = Real(d.W, "p1", KeyOf(card), "hand"); d.W.Engine.RebaselineInvariants();
                d.W.Engine.Act(new PlayBasicPokemonAction("p1", mon.InstanceId));
                Assert.True(d.W.S.PendingChoice != null, "the player is offered the Ability (\"you may\")");
                d.W.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(d.W.S.PendingChoice!.ContextId, use ? RulesEngine.ConfirmYes : RulesEngine.ConfirmNo))); d.Settle();
                if (use)
                {
                    Assert.True(d.W.P1.Active == mon, "it is now the Active Pokemon"); Assert.Equal(3, mon.AttachedEnergy.Count, "all three Energy in play are on it");
                    Assert.Equal(0, d.Me.AttachedEnergy.Count + bench0.AttachedEnergy.Count, "and none is left on the others");
                }
                else { Assert.True(d.W.P1.Bench.Contains(mon), "declined: it stays on the Bench"); Assert.Equal(0, mon.AttachedEnergy.Count, "with no Energy"); }
            }
        };
        Row("Miraidon ex", "legendary-drive", "when put from the hand onto the Bench: may switch with the Active Pokemon and move all your Energy to it", LegendaryDrive("Miraidon ex", "legendary-drive"));
        Row("Koraidon ex", "legendary-drive", "when put from the hand onto the Bench: may switch with the Active Pokemon and move all your Energy to it", LegendaryDrive("Koraidon ex", "legendary-drive"));
        Row("Koraidon ex", "world-wrecker", "110 damage; discard the top card of your deck", () =>
        {
            var d = new Duel("Koraidon ex", Pay("Koraidon ex", "world-wrecker")); var top = d.W.P1.Deck[0]; int deck = d.W.P1.Deck.Count, discard = d.W.P1.Discard.Count;
            d.Attack("world-wrecker"); Assert.Equal(110, d.Foe.Damage, "damage");
            Assert.Equal(deck - 1, d.W.P1.Deck.Count, "one card fewer in the deck"); Assert.Equal(discard + 1, d.W.P1.Discard.Count, "one more in the discard pile");
            Assert.True(d.W.P1.Discard.Any(c => c.InstanceId == top.InstanceId), "the card that was on top");
        });


        Row("Iron Leaves", "avenging-edge", "50 damage; 50 more if any of your Pokemon were Knocked Out by damage from an attack during your opponent's last turn", () =>
        {
            int Dmg(bool knockedOut)
            {
                var d = new Duel("Iron Leaves", Pay("Iron Leaves", "avenging-edge")); if (knockedOut) d.W.P1.KnockedOutByAttackOnTurn = d.W.S.TurnNumber - 1;
                return d.Attack("avenging-edge").Foe.Damage;
            }
            Assert.Equal(50, Dmg(false), "control"); Assert.Equal(100, Dmg(true), "after a Knock Out last turn");
        });
        Row("Iron Boulder", "modular-axe", "80 damage; 40 more if this Pokemon has a Pokemon Tool attached", () =>
        {
            var plain = new Duel("Iron Boulder", Pay("Iron Boulder", "modular-axe")).Attack("modular-axe");
            var tooled = new Duel("Iron Boulder", Pay("Iron Boulder", "modular-axe")); AttachTool(tooled, "Beastite");
            Assert.Equal(80, plain.Foe.Damage, "no Tool"); Assert.Equal(120, tooled.Attack("modular-axe").Foe.Damage, "a Tool attached");
        });
        Row("Iron Crown", "enumerating-blade", "10 damage, and 20 more for each of the opponent's Benched Pokemon", () =>
        {
            int Dmg(int bench)
            {
                var d = new Duel("Iron Crown", Pay("Iron Crown", "enumerating-blade")); while (d.W.P2.Bench.Count > bench) d.W.P2.Bench.RemoveAt(0); d.W.Engine.RebaselineInvariants();
                return d.Attack("enumerating-blade").Foe.Damage;
            }
            Assert.Equal(10, Dmg(0), "no Bench"); Assert.Equal(50, Dmg(2), "two Benched Pokemon");
        });
        Row("Great Tusk", "shaking-stomp", "80 damage; this attack also does 20 damage to each of your Benched Pokemon", () =>
        {
            var d = new Duel("Great Tusk", Pay("Great Tusk", "shaking-stomp")).Attack("shaking-stomp");
            Assert.Equal(80, d.Foe.Damage, "the Defending Pokemon"); Assert.True(d.W.P1.Bench.Count >= 2 && d.W.P1.Bench.All(b => b.Damage == 20), "each of your Benched Pokemon takes 20"); Assert.Equal(0, d.Me.Damage, "this Pokemon does not");
        });
        Row("Sandy Shocks", "pull-in-and-pound", "switch in 1 of the opponent's Benched Pokemon to the Active Spot; if you do, 50 damage to the new Active Pokemon (none when the Bench is empty)", () =>
        {
            var d = new Duel("Sandy Shocks", Pay("Sandy Shocks", "pull-in-and-pound")); var oldActive = d.Foe; var pulled = d.W.P2.Bench[1];
            d.W.Engine.Act(new AttackAction("p1", "pull-in-and-pound"));
            d.W.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(d.W.S.PendingChoice!.ContextId, pulled.InstanceId))); d.Settle();
            Assert.True(d.W.P2.Active == pulled, "the chosen Benched Pokemon is Active"); Assert.Equal(50, pulled.Damage, "and takes 50"); Assert.Equal(0, oldActive.Damage, "the old Active Pokemon takes none"); Assert.True(d.W.P2.Bench.Contains(oldActive), "it went to the Bench");
            // "If you do": with nobody on the opponent's Bench no switch happens, so no damage either (the `ran` check reads false after a Switch that did nothing).
            var empty = new Duel("Sandy Shocks", Pay("Sandy Shocks", "pull-in-and-pound")); empty.W.P2.Bench.Clear(); empty.W.Engine.RebaselineInvariants();
            empty.Attack("pull-in-and-pound");
            Assert.Equal(0, empty.Foe.Damage, "an empty Bench: no switch, no damage");
        });
        Row("Iron Jugulis", "automated-combat", "while Active, when damaged by an attack from the opponent's Pokemon, do 20 damage to the Attacking Pokemon; on the Bench it does nothing", () =>
        {
            int Reflected(bool active)
            {
                var d = new Duel(active ? "Iron Jugulis" : "Buzzwole ex", null); if (!active) Real(d.W, "p1", KeyOf("Iron Jugulis"), "bench");
                var atk = Real(d.W, "p2", KeyOf("Celesteela"), "active", Pay("Celesteela", "moombahton")); d.W.Rng.Coins.Enqueue(true); d.W.Engine.RebaselineInvariants();
                d.W.Engine.Act(new EndTurnAction("p1")); d.W.S.Phase = TurnPhase.Action;
                d.W.Engine.Act(new AttackAction("p2", "moombahton")); d.Settle();
                return atk.Damage;
            }
            Assert.Equal(20, Reflected(true), "Active: 20 to the attacker"); Assert.Equal(0, Reflected(false), "on the Bench: nothing");
        });
        Row("Iron Jugulis", "blasting-wind", "70 damage", Hits("Iron Jugulis", "blasting-wind", 70));
        Row("Roaring Moon", "wind-of-darkness", "70 damage", Hits("Roaring Moon", "wind-of-darkness", 70));
        Row("Roaring Moon", "ancient-roar", "when put from the hand onto the Bench: may switch the opponent's Active Pokemon to the Bench (they choose the new Active Pokemon)", () =>
        {
            foreach (var use in new[] { true, false })
            {
                var d = new Duel("Nihilego", null); var oldFoe = d.Foe; var mon = Real(d.W, "p1", KeyOf("Roaring Moon"), "hand"); d.W.Engine.RebaselineInvariants();
                d.W.Engine.Act(new PlayBasicPokemonAction("p1", mon.InstanceId));
                d.W.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(d.W.S.PendingChoice!.ContextId, use ? RulesEngine.ConfirmYes : RulesEngine.ConfirmNo))); d.Settle();
                if (use) { Assert.True(d.W.P2.Active != oldFoe, "the opponent has a new Active Pokemon"); Assert.True(d.W.P2.Bench.Contains(oldFoe), "the old one is on their Bench"); }
                else { Assert.True(d.W.P2.Active == oldFoe, "declined: nothing changes"); Assert.True(d.W.P1.Bench.Contains(mon), "and it is on your Bench"); }
            }
        });
        Row("Iron Treads", "roll-and-release", "50 damage; flip a coin until tails, 30 more for each heads", () =>
        {
            Assert.Equal(50, CoinDamage("Iron Treads", "roll-and-release", false), "tails at once"); Assert.Equal(110, CoinDamage("Iron Treads", "roll-and-release", true, true, false), "two heads then tails");
        });
        Row("Walking Wake", "sweeping-billow", "60 damage; discard an Energy from this Pokemon, and 20 damage to each of the opponent's Benched Pokemon", () =>
        {
            var d = new Duel("Walking Wake", Pay("Walking Wake", "sweeping-billow")).Attack("sweeping-billow");
            Assert.Equal(60, d.Foe.Damage, "the Defending Pokemon"); Assert.Equal(1, d.Me.AttachedEnergy.Count, "one of its two Energy is gone"); Assert.True(d.W.P2.Bench.Count >= 2 && d.W.P2.Bench.All(b => b.Damage == 20), "each Benched Pokemon takes 20");
        });
        Row("Gouging Fire", "scorching-interruption", "100 damage; discard 2 Energy from this Pokemon; during the opponent's next turn it takes 30 less damage from attacks", () =>
        {
            var d = new Duel("Gouging Fire", Pay("Gouging Fire", "scorching-interruption").Append("fire").ToArray()).Attack("scorching-interruption");
            Assert.Equal(100, d.Foe.Damage, "damage"); Assert.Equal(2, d.W.P1.EnergyDiscard.Count, "two Energy discarded"); Assert.Equal(2, d.Me.AttachedEnergy.Count, "from four down to two");
            int Taken(bool attacked)
            {
                var e = new Duel("Gouging Fire", Pay("Gouging Fire", "scorching-interruption")); e.Me.AttachedEnergy.Add("fire"); e.Me.AttachedEnergy.Add("fire");
                Real(e.W, "p2", KeyOf("Celesteela"), "active", Pay("Celesteela", "moombahton")); e.W.Rng.Coins.Enqueue(true); e.W.Engine.RebaselineInvariants();
                if (attacked) { e.W.Engine.Act(new AttackAction("p1", "scorching-interruption")); e.Settle(); } else e.W.Engine.Act(new EndTurnAction("p1"));
                e.W.S.Phase = TurnPhase.Action; e.W.Engine.Act(new AttackAction("p2", "moombahton")); e.Settle();
                return e.Me.Damage;
            }
            Assert.Equal(100, Taken(false), "control: Moombahton does 100"); Assert.Equal(70, Taken(true), "after the attack: 30 less");
        });
        Row("Scream Tail", "shooing-shout", "flip 2 coins; if both are heads, discard the opponent's Active Pokemon (no Knock Out, no point)", () =>
        {
            var both = new Duel("Scream Tail", Pay("Scream Tail", "shooing-shout"), true, true); var foe = both.Foe; both.Attack("shooing-shout");
            Assert.True(both.W.P2.Active != foe, "both heads: the Active Pokemon is gone"); Assert.True(both.W.P2.Discard.Any(c => c.InstanceId == foe.InstanceId), "it is in their discard pile"); Assert.Equal(0, both.W.P1.Points, "and you get no point for it");
            var one = new Duel("Scream Tail", Pay("Scream Tail", "shooing-shout"), true, false); var foe1 = one.Foe; one.Attack("shooing-shout");
            Assert.True(one.W.P2.Active == foe1, "one head: nothing happens"); Assert.Equal(0, one.W.P1.Points, "no points");
        });

        Row("Sableye", "jeweled-gift", "attach a random Energy (of the eight types) from the Energy Zone to 1 of your Benched Pokemon", () =>
        {
            var d = new Duel("Sableye", Pay("Sableye", "jeweled-gift")); var bench = d.W.P1.Bench[0]; int before = bench.AttachedEnergy.Count;
            d.W.Engine.Act(new AttackAction("p1", "jeweled-gift"));
            d.W.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(d.W.S.PendingChoice!.ContextId, bench.InstanceId))); d.Settle();
            Assert.Equal(before + 1, bench.AttachedEnergy.Count, "one Energy more on the chosen Benched Pokemon");
            Assert.True(new[] { "grass", "fire", "water", "lightning", "psychic", "fighting", "darkness", "metal" }.Contains(bench.AttachedEnergy.Last()), "of one of the eight types: " + bench.AttachedEnergy.Last());
            Assert.Equal(1, d.Me.AttachedEnergy.Count, "this Pokemon keeps its own"); Assert.Equal(0, d.W.P1.Bench.Where(b => b != bench).Sum(b => b.AttachedEnergy.Count), "the other Benched Pokemon get none");
        });

        Row("Iron Moth", "thermal-gust", "10 damage; flip 3 coins: 1 heads 20 more, 2 heads 50 more, 3 heads 120 more", () =>
        {
            Assert.Equal(10, CoinDamage("Iron Moth", "thermal-gust", false, false, false), "no heads: nothing extra");
            Assert.Equal(30, CoinDamage("Iron Moth", "thermal-gust", false, true, false), "one head: 10 + 20");
            Assert.Equal(60, CoinDamage("Iron Moth", "thermal-gust", true, false, true), "two heads: 10 + 50");
            Assert.Equal(130, CoinDamage("Iron Moth", "thermal-gust", true, true, true), "three heads: 10 + 120");
        });

        Row("Professor Sada", "play", "attaches up to 3 different types of Energy from the Energy Discard Pile to your Ancient Pokemon, split any way the player likes; one Energy per type", () =>
        {
            var d = new Duel("Nihilego", null); d.W.P1.Bench.Clear(); var moon = Real(d.W, "p1", KeyOf("Roaring Moon"), "bench"); Real(d.W, "p1", KeyOf("Roaring Moon"), "bench"); var sada = Real(d.W, "p1", KeyOf("Professor Sada"), "hand");
            d.W.P1.EnergyDiscard.AddRange(new[] { "fire", "fire", "water", "grass", "grass" }); d.W.Engine.RebaselineInvariants();
            d.W.Engine.Act(new PlayTrainerAction("p1", sada.InstanceId));
            Assert.True(d.W.S.PendingChoice != null, "the player is asked which type goes where");
            d.W.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForAllocations(d.W.S.PendingChoice!.ContextId, new[] { "fire", "water", "grass" }.Select(t => new Candidate(CandidateIds.EnergyAssign(moon.InstanceId, t))))));
            d.Settle();
            Assert.Equal("fire,grass,water", string.Join(",", moon.AttachedEnergy.OrderBy(x => x)), "three different types are on the Ancient Pokemon");
            Assert.Equal(2, d.W.P1.EnergyDiscard.Count, "and only one Energy of each left the pile");
            Assert.Equal(0, d.Me.AttachedEnergy.Count, "a Pokemon that is not Ancient gets none");
        });

        Row("Electrical Cord", "play", "a [L] Pokemon Knocked Out in the Active Spot by an opponent's attack: the player moves 2 [L] Energy from it, 1 each to 2 Benched Pokemon, before the Knockout is settled; nothing happens for other Knockouts or other types", () =>
        {
            Duel Setup(string mon, string[] energy, int bench, int preDamage = 0)
            {
                var d = new Duel(mon, energy); AttachTool(d, "Electrical Cord"); d.Me.Damage = preDamage;
                while (d.W.P1.Bench.Count > bench) d.W.P1.Bench.RemoveAt(0);
                while (d.W.P1.Bench.Count < bench) Real(d.W, "p1", "t:Dummy", "bench");
                Real(d.W, "p2", KeyOf("Celesteela"), "active", Pay("Celesteela", "moombahton")); d.W.Engine.RebaselineInvariants(); // 100 damage Knocks the holder out
                d.W.Engine.Act(new EndTurnAction("p1")); d.W.S.Phase = TurnPhase.Action;
                d.W.Engine.Act(new AttackAction("p2", "moombahton"));
                return d;
            }
            var d = Setup("Shinx", Of("lightning", 3), 3);
            Assert.True(d.W.S.PendingChoice != null && d.W.P1.Active == d.Me, "the choice comes first: the holder is still in play, with its Energy");
            Assert.Equal(3, d.Me.AttachedEnergy.Count, "and has not lost any yet");
            var benched = d.W.P1.Bench.ToList();
            d.W.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForAllocations(d.W.S.PendingChoice!.ContextId, benched.Take(2).Select(b => new Candidate(CandidateIds.Pokemon(b.InstanceId))))));
            d.Settle();
            var chosen = benched.Take(2).ToList();
            Assert.True(chosen.All(b => b.AttachedEnergy.SequenceEqual(new[] { "lightning" })), "one [L] Energy on each of the 2 chosen Benched Pokemon");
            Assert.Equal(1, d.W.P1.EnergyDiscard.Count(e => e == "lightning"), "the third [L] Energy was discarded with the Knockout");
            Assert.Equal(1, d.W.P2.Points, "the point is awarded");
            Assert.True(d.W.P1.Discard.Any(c => c.DefinitionKey == KeyOf("Electrical Cord")), "the Cord is discarded with the Pokemon");
            Assert.True(d.W.P1.Active == null || d.W.P1.Active != d.Me, "the holder is out of play");

            var one = Setup("Shinx", Of("lightning", 3), 1); // one Benched Pokemon: no choice to make, it gets the one Energy a Pokemon may take
            one.Settle();
            Assert.Equal(1, one.W.P1.Active?.AttachedEnergy.Count(e => e == "lightning") ?? 0, "the Benched Pokemon (now Active) got 1 [L]");
            Assert.Equal(2, one.W.P1.EnergyDiscard.Count(e => e == "lightning"), "and the other two went with the Knockout");
            var two = Setup("Shinx", Of("lightning", 3), 2); // two Benched Pokemon: exactly one way to give each 1, so no question is asked
            two.Settle();
            Assert.Equal(1, two.W.P1.EnergyDiscard.Count(e => e == "lightning"), "2 moved, 1 discarded");

            var other = Setup("Celesteela", Of("lightning", 3), 2, preDamage: 100); // not a [L] Pokemon
            other.Settle();
            Assert.Equal(0, other.W.P1.Bench.Sum(b => b.AttachedEnergy.Count) + (other.W.P1.Active?.AttachedEnergy.Count ?? 0), "no Energy moved for a Pokemon that is not [L]");
        });

        // ---- covered by a dedicated test (the title fragment must be in a registered test's name)
        Elsewhere("Giant Cape", "play", "Giant Cape: the Pokemon it is attached to has +20 HP");
        Elsewhere("Rare Candy", "play", "Rare Candy: puts a Stage 2 card");
        Elsewhere("Lillie", "play", "Lillie heals 60 from a Stage 2");
        Elsewhere("Wally", "play", "Wally attaches a real Colorless Energy");
        Elsewhere("Tyranitar", "energy-plunder", "Tyranitar Energy Plunder");
        Elsewhere("Suicune ex", "legendary-pulse", "Suicune ex: Crystal Waltz does 20");
        Elsewhere("Suicune ex", "crystal-waltz", "Suicune ex: Crystal Waltz does 20");
        Elsewhere("May", "play", "May: puts 2 random Pokemon");
        Elsewhere("Lisia", "play", "Lisia: 2 random Basic Pokemon");
        Elsewhere("Ditto", "copy-a-friend", "Ditto (B1a) Copy a Friend");
        Elsewhere("Quick-Grow Extract", "play", "Quick-Grow Extract: a Grass Pokemon evolves");
        Elsewhere("Arena of Antiquity", "play", "Arena of Antiquity: +20");
        Elsewhere("Flutter Mane", "hexing-flight", "Flutter Mane Hexing Flight");
        Elsewhere("Wynaut", "stompy-jammer", "Wynaut Stompy Jammer");
        Elsewhere("C1-008", "honey-rush", "handCount: 50 damage for each Sweet Honey");
        Elsewhere("Ribombee", "honey-gather", "rental: Honey Gather puts a Sweet Honey");
        Elsewhere("Raboot", "jumping-coach", "two Jumping Coaches add up");
        Elsewhere("C1-043", "thundertail", "C1 Pikachu ex Thundertail");
        Elsewhere("C1-076", "amass", "C1 Pupitar Amass");
        Elsewhere("Mega Tyranitar ex", "crushing-rampage", "C1 Mega Tyranitar ex Crushing Rampage");
        Elsewhere("Eviolite", "play", "Lorelei / Eviolite / Light Ball");
        Elsewhere("Light Ball", "play", "Lorelei / Eviolite / Light Ball");
        Elsewhere("Serena's Choice", "play", "LookAtDeck take: the player is shown the top 3");

        // Review queue promotion, 2026-11-21: exact-print gameplay evidence.
        Elsewhere("A2-145", "play", "Review Fossil A2:A2-145: is Colorless in play and discards itself without awarding points");
        Elsewhere("A2-146", "play", "Pokemon Communication: the Pokemon you choose goes into the deck and a Pokemon from the deck comes to the hand; the rest of the hand stays");
        Elsewhere("A2-151", "play", "Team Galactic Grunt: puts 1 random Glameow, Stunky or Croagunk from the deck into the hand - and nothing else");
        Elsewhere("A2-152", "play", "Cynthia: Garchomp's attack does +50 damage to the opponent's Active");
        Elsewhere("A2a-073", "play", "Celestic Town Elder: a random Basic Pokemon from the discard pile into the hand - never a Stage 1 or a Trainer");
        Elsewhere("A2a-074", "play", "Barry: Snorlax (cost [C][C], no Energy) can attack after Barry");
        Elsewhere("A2a-075", "play", "Adaman: a Steelix takes 30 from a 50-damage attack on the opponent's next turn");
        Elsewhere("A2B-072", "play", "Team Rocket Grunt: coins True,True,False leave 1 of 3 Energy on the opponent's Active");
        Elsewhere("A3-143", "play", "Fishing Net: puts a random Basic [W] Pokemon from your discard pile into your hand - never a Fire Basic or a Stage 1");
        Elsewhere("A3-145", "play", "Rotom Dex: looks at the top card, then asks whether to shuffle (two options) - nothing is shuffled before the answer");
        Elsewhere("A3-147", "play", "Leaf Cape: on Grassy (60 HP) an 80-damage attack leaves it with 10 HP");
        Elsewhere("A3-149", "play", "Ilima: a damaged [C] Pokemon goes to the hand; an undamaged one and a damaged non-[C] one stay");
        Elsewhere("A3-151", "play", "Guzma: every Tool on every one of the opponent's Pokemon is discarded; your own stay");
        Elsewhere("A3-153", "play", "Sophocles: Alolan Golem's attack does +30 damage to the opponent's Active");
        Elsewhere("A3-154", "play", "Mallow: heals ALL damage from a damaged Shiinotic and discards all its Energy");
        Elsewhere("A3B-067", "play", "Leftovers: heals 10 from its Active holder at the end of your turn, and not at the end of the opponent's turn");
        Elsewhere("A3B-068", "play", "Hau: Decidueye ex's attack does +30 damage to the opponent's Active");
        Elsewhere("A3B-069", "play", "Penny: uses the effect of a Supporter from the opponent's deck, which is shuffled back (the opponent's deck keeps its size)");
        Elsewhere("A4-156", "play", "Fisher: three tails bring back 1 [W] Pokemon after Will");
        Elsewhere("A4-157", "play", "Lyra: a damaged Active is switched with the Benched Pokemon");
        Elsewhere("A4-159", "play", "Fisher: three tails bring back 1 [W] Pokemon after Will (the first coin is heads)");
        Elsewhere("A4-160", "play", "Jasmine: Steelix takes 30 from an 80-damage attack on the opponent's next turn");
        Elsewhere("A4a-067", "play", "Inflatable Boat: a Swimmer (Retreat Cost 1, no Energy) can retreat with it");
        Elsewhere("A4a-069", "play", "Whitney: heals 60 from a Miltank");
        Elsewhere("A4a-070", "play", "Traveling Merchant: takes ALL matching cards among the top 4 into the hand, and no other card");
        Elsewhere("B1-213", "play", "Prank Spinner: exactly one card leaves the two hands and goes into its owner's deck");
        Elsewhere("B1-214", "play", "Review Fossil B1:B1-214: is Colorless in play and discards itself without awarding points");
        Elsewhere("B1-215", "play", "Hitting Hammer: coins True,True leave 1 Energy on the opponent's Active");
        Elsewhere("B1-216", "play", "Review Fossil B1:B1-216: is Colorless in play and discards itself without awarding points");
        Elsewhere("B1-220", "play", "Lucky Mittens: the holder's attack Knocking Out an opposing Pokemon draws a card; an attack that does not, draws none");
        Elsewhere("B1-221", "play", "Marlon: heals 70 from a Carracosta");
        Elsewhere("B1-222", "play", "Hala: a Hariyama (60 HP) hit for 80 is left with 10 HP");
        Elsewhere("B1-224", "play", "Fantina: each of Drifblim and Mismagius gets one [P] Energy; another Pokemon gets none");
        Elsewhere("B1a-066", "play", "Clemont's Backpack: Magneton's attack does +20 to the opponent's Pokemon");
        Elsewhere("B1a-068", "play", "Clemont: exactly 2 of the three named cards come to the hand; nothing else");
        Elsewhere("B2-144", "play", "Review Fossil B2:B2-144: is Colorless in play and discards itself without awarding points");
        Elsewhere("B2-146", "play", "Review Fossil B2:B2-146: is Colorless in play and discards itself without awarding points");
        Elsewhere("B2-148", "play", "Metal Core Barrier: a Steelix takes 0 from a 50-damage attack");
        Elsewhere("B2-149", "play", "Diantha: heals 90 and discards exactly 2 [P] Energy (a third stays)");
        Elsewhere("B2-150", "play", "Sightseer: takes ALL matching cards among the top 4 into the hand, and no other card");
        Elsewhere("B2A-087", "play", "Big Air Balloon: on a Charizard (no Energy) retreating is free - a Stage 2 has no Retreat Cost");
        Elsewhere("B2a-090", "play", "Nemona: Pawmot against Wet ex does +80 damage");
        Elsewhere("B2a-091", "play", "Arven: heads puts a random Item into the hand, not the other kind");
        Elsewhere("B2b-067", "play", "Iris: Haxorus Knocking the Active Pokemon out after Iris scores 2");
        Elsewhere("B3-148", "play", "Lucky Egg: the holder Knocked Out by an attack with 2 cards in hand leaves you with 5");
        Elsewhere("B3-149", "play", "Korrina: Fighter against Wet ex does +30 damage");
        Elsewhere("B3-150", "play", "Cabbie: a random Stadium from the deck into the hand (no other card)");
        Elsewhere("B3-152", "play", "Parasol Lady: a [W] Pokemon (and everything on it) goes to the hand");
        Elsewhere("B3B-064", "play", "Small Balloon: a Heavy (Retreat Cost 2, one Energy) can retreat: a Basic pays 1 less");
        Elsewhere("B3B-065", "play", "Elegant Cape: a Stage 1 holder (60 HP) hit for 80 survives with 10 HP");
        Elsewhere("B3B-067", "play", "Puppy-Loving Girl: takes ALL matching cards among the top 4 into the hand, and no other card");
        Elsewhere("B3B-068", "play", "Wallace: a [W] Pokemon with max HP 50 or less evolves into the random [W] card from the deck that evolves from it");
        Elsewhere("B4-145", "play", "Order Pad: heads puts a random Item card from your deck into your hand; tails does nothing");
        Elsewhere("B4-146", "play", "Review Fossil B4:B4-146: is Colorless in play and discards itself without awarding points");
        Elsewhere("B4-147", "play", "Review Fossil B4:B4-147: is Colorless in play and discards itself without awarding points");
        Elsewhere("B4-148", "play", "Deceptive Needle: a [D] Active holder does 10 damage to the opponent's Active at the end of your turn - and not at the end of the opponent's");
        Elsewhere("B4-149", "play", "Clear Veil: an attack's damage still lands, but its Special Condition does not");
        Elsewhere("B4A-068", "play", "Team Rocket's Goo-zooka: the opponent's Active can't pay a Retreat Cost of 1 + 1 with one Energy, but can without the Goo-zooka");
        Elsewhere("B4A-070", "play", "Team Rocket's Master Plan: the opponent's Active is Confused; coin heads: my Active is not Confused");
        Elsewhere("P-C-001", "thunder-jolt", "P-C-001 Pikachu, Thunder Jolt: 30 damage, and 10 damage to ITSELF");
        Elsewhere("P-C-002", "psychic-blaster", "P-C-002 Mega Mewtwo Y ex, Psychic Blaster with [P]+[P]: flips one coin per [P] Energy only (2)");
        Elsewhere("P-C-003", "psycho-boost", "Review P-C-003 Deoxys: Psycho Boost deals 100 then 50 on its next turn");
        Elsewhere("P-C-004", "perplex", "P-C-004 Inkay, Perplex: the opponent's Active is Confused, no damage");
        Elsewhere("P-C-005", "pester-the-dizzy", "P-C-005 Malamar, Pester the Dizzy: 100 damage against an opponent who is Confused");
        Elsewhere("P-C-006", "dust-gathering", "Review P-C-006 Cosmog: Dust Gathering draws one card from its own deck");
        Elsewhere("P-C-007", "ram", "promoted Round 4 cards: every attack of every Pokemon can be used");
        Elsewhere("P-C-008", "wings-of-the-moone", "Review P-C-008 Lunala: Wings of the Moone hits for 110 and distributes all Energy to its Bench");
        Elsewhere("P-C-009", "play", "P-C-009 Genome Converter Y: moves ALL [P] Energy from a Benched [P] Pokemon to Mega Mewtwo Y ex; other Energy stays");
        Elsewhere("P-C-010", "enhanced-horns", "P-C-010 Stantler, Enhanced Horns with a Pokemon Tool attached: 70 damage");
        Elsewhere("P-C-012", "box-of-surprises", "P-C-012 Delibird, Box of Surprises, heads: 70 damage to the opponent's Active");
        Elsewhere("P-C-013", "draconic-meteor", "Review P-C-013 Mega Dragonite ex: Draconic Meteor deals 250 to exactly one opposing Pokemon");

        // ---- Remaining review queue - Round 5. Each link plays this exact print.
        Elsewhere("A3-148", "play", "Acerola: 40 of the chosen Pokemon's damage moves");
        Elsewhere("A4-161", "play", "Hiker: one [F] Pokemon for each card");
        Elsewhere("A4a-071", "play", "Morty: the player counts THEIR [P] Pokemon");
        Row("B1-025", "beat", "one Grass Energy pays for 20 damage", () =>
        {
            var d = new Duel("B1-025", new[] { "grass" }).Attack("beat");
            Assert.Equal(20, d.Foe.Damage); Assert.Equal(0, d.Me.Damage);
        });
        Row("B1-026", "hammer-in", "two Grass Energy pay for 50 damage", () =>
        {
            var d = new Duel("B1-026", new[] { "grass", "grass" }).Attack("hammer-in");
            Assert.Equal(50, d.Foe.Damage); Assert.Equal(0, d.Me.Damage);
        });
        Row("B1-027", "drum-rush", "three Grass and any fourth Energy pay for 120 damage", () =>
        {
            var d = new Duel("B1-027", new[] { "grass", "grass", "grass", "water" }).Attack("drum-rush");
            Assert.Equal(120, d.Foe.Damage); Assert.Equal(0, d.Me.Damage);
        });
        Elsewhere("B1-027", "captivating-rhythm", "Rillaboom: the ability flips a coin, then on heads asks");
        Elsewhere("B1-124", "quick-straight", "Hitmonchan ex: Quick Straight deals its printed 50 with no Weakness bonus");
        Elsewhere("B1-150", "ominous-claw", "Absol: heads reveals the opponent's hand to both players");
        Elsewhere("B1a-051", "metal-defender", "Steelix: after Metal Defender the opponent's Fire attack");
        Elsewhere("B1a-052", "adamantine-rolling", "Mega Steelix ex: Adamantine Rolling makes the next Fire attack");
        Row("B2-001", "punch", "any Energy pays for 10 damage", () =>
        {
            var d = new Duel("B2-001", new[] { "water" }).Attack("punch");
            Assert.Equal(10, d.Foe.Damage); Assert.Equal(0, d.Me.Damage);
        });
        Elsewhere("B2-002", "swift", "Ledian: Swift is 40 against a Pokemon weak to Grass");
        Elsewhere("B2a-086", "play", "B2a:B2a-086 Electric Generator: heads with several");
        Elsewhere("B3-151", "play", "Cheren: a Watchog hit by Striker ex takes 50");
        Elsewhere("B3-155", "play", "B3:B3-155 Bounded Field: doubles the attacker's other bonuses");
        Elsewhere("B4-032", "swift", "Ledian / Staryu / Starmie: the defender's -20 reduction");
        Elsewhere("B4-033", "swift", "Ledian / Staryu / Starmie: the defender's -20 reduction");
        Elsewhere("B4B-199", "play", "B4B:B4B-199 Electric Generator: heads with several");
        Elsewhere("B4B-230", "play", "B4B:B4B-230 Bounded Field: doubles the attacker's other bonuses");
        Elsewhere("B4B-365", "play", "B4B:B4B-365 Electric Generator: heads with several");
        Elsewhere("B4B-396", "play", "B4B:B4B-396 Bounded Field: doubles the attacker's other bonuses");
        Elsewhere("P-A-095", "luring-glow", "Chinchou: heads with several Benched Pokemon asks AFTER the flip");

        // ---- The last Review-Needed prints - Round 6 (2026-12-08). Each link plays this exact print from the hand.
        Elsewhere("A2A-072", "play", "A2A:A2A-072 Irida: played from the hand");
        Elsewhere("A4B-330", "play", "A4B:A4B-330 Irida: played from the hand");
        Elsewhere("A4B-331", "play", "A4B:A4B-331 Irida: played from the hand");
        Elsewhere("A4-158", "play", "A4:A4-158 Silver: the opponent's hand is revealed");
        Elsewhere("A4B-336", "play", "A4B:A4B-336 Silver: the opponent's hand is revealed");
        Elsewhere("A4B-337", "play", "A4B:A4B-337 Silver: the opponent's hand is revealed");
        Elsewhere("B4-152", "play", "B4:B4-152 Skyla: a Stage 1 Active switches");
        Elsewhere("B4B-221", "play", "B4B:B4B-221 Skyla: a Stage 1 Active switches");
        Elsewhere("B4B-387", "play", "B4B:B4B-387 Skyla: a Stage 1 Active switches");
        Elsewhere("B2-147", "play", "B2:B2-147 Protective Poncho: played onto a Benched Pokemon");
        Elsewhere("B4B-209", "play", "B4B:B4B-209 Protective Poncho: played onto a Benched Pokemon");
        Elsewhere("B4B-375", "play", "B4B:B4B-375 Protective Poncho: played onto a Benched Pokemon");
        Elsewhere("A4-154", "play", "A4:A4-154 Dark Pendant: played onto an Active [D] Pokemon");
        Elsewhere("B4A-069", "play", "Team Rocket's Researcher: flips until tails and puts one random Pokemon");
        Elsewhere("B4A-067", "play", "Thieving Machine: takes an Item from the opponent's discard pile into your hand");

        // ---- Trainer Coverage - Round 4, step 4-0
        Row("Copycat", "play", "your hand (not Copycat itself) is shuffled into your deck, then you draw one card per card in the opponent's hand; the opponent's hand is untouched", () =>
        {
            foreach (int oppHand in new[] { 0, 1, 4, 8 })
            {
                var d = new Duel("Nihilego", null);
                for (int i = 0; i < 2; i++) Real(d.W, "p1", "t:Dummy", "hand");
                for (int i = 0; i < oppHand; i++) Real(d.W, "p2", "t:Dummy", "hand");
                var copycat = Real(d.W, "p1", KeyOf("Copycat"), "hand"); d.W.Engine.RebaselineInvariants();
                int shuffles = d.W.Rng.ShuffleCalls, oppDeck = d.W.P2.Deck.Count, deckBefore = d.W.P1.Deck.Count, otherInHand = d.W.P1.Hand.Count - 1;
                d.W.Engine.Act(new PlayTrainerAction("p1", copycat.InstanceId)); d.Settle();
                int deckAfterShuffle = deckBefore + otherInHand;          // the old deck plus the other hand cards; Copycat has left the hand when it resolves
                Assert.Equal(2, otherInHand, "setup: two other cards in hand");
                int drawn = Math.Min(oppHand, deckAfterShuffle);
                Assert.Equal(drawn, d.W.P1.Hand.Count, $"opponent hand {oppHand}: one card is drawn for each card the opponent holds (or what is left of the deck)");
                Assert.Equal(deckAfterShuffle - drawn, d.W.P1.Deck.Count, $"opponent hand {oppHand}: the rest of the shuffled deck stays");
                Assert.True(d.W.P1.Discard.Any(c => c.InstanceId == copycat.InstanceId), "Copycat itself is in the discard pile, not shuffled into the deck");
                Assert.Equal(oppHand, d.W.P2.Hand.Count, "the opponent's hand is not touched");
                Assert.Equal(oppDeck, d.W.P2.Deck.Count, "the opponent's deck is not touched");
                Assert.Equal(1, d.W.Rng.ShuffleCalls - shuffles, "the deck is shuffled once");
            }
        });

        // ---- Round 10: the cards of the six QR decks of 2026-12-28 (Round10PromotedCardTests), all played in QrDeckRound3CardPlayTests.
        Elsewhere("A2b-035", "chaotic-impact", "Giratina ex (A2b-035) Chaotic Impact");
        Elsewhere("A2b-035", "broken-space-bellow", "Giratina ex (A2b-035) Broken-Space Bellow");
        Elsewhere("A2b-042", "punch", "QR decks 3: A2b:A2b-042 punch does");
        Elsewhere("A3-093", "scratch", "QR decks 3: A3:A3-093 scratch does");
        Elsewhere("A3-098", "signs-of-evolution", "Rockruff (A3-098) Signs of Evolution");
        Elsewhere("A3-104", "seismic-toss", "QR decks 3: A3:A3-104 seismic-toss does");
        Elsewhere("A3-104", "offload-pass", "Passimian ex (A3-104) Offload Pass");
        Elsewhere("A3-117", "headbutt", "QR decks 3: A3:A3-117 headbutt does");
        Elsewhere("A3-119", "slash", "QR decks 3: A3:A3-119 slash does");
        Elsewhere("A4-034", "phoenix-turbo", "Ho-Oh ex (A4-034) Phoenix Turbo");
        Elsewhere("B2-063", "confuse-ray", "Ralts (B2-063) Confuse Ray");
        Elsewhere("B2-064", "psybeam", "Kirlia (B2-064) Psybeam");
        Elsewhere("B2a-034", "chilly", "QR decks 3: B2a:B2a-034 chilly does");
        Elsewhere("B2a-035", "frost-smash", "QR decks 3: B2a:B2a-035 frost-smash does");
        Elsewhere("B2a-036", "buster-tail", "QR decks 3: B2a:B2a-036 buster-tail does");
        Elsewhere("B2a-036", "ice-maker", "Baxcalibur (B2a-036) Ice Maker");
        Elsewhere("B3-054", "storm-blade", "Magnezone ex (B3-054) Storm Blade");

        // ---- Round 9: the cards of the nine QR decks of 2026-12-25 (Round9PromotedCardTests), all played in QrDeckRound2CardPlayTests.
        Elsewhere("A2-091", "jab", "QR decks 2: A2:A2-091 jab does");
        Elsewhere("A2-092", "fighting-coach", "QR decks 2: Lucario (A2-092) Submarine Blow does 40, and Fighting Coach");
        Elsewhere("A2-092", "submarine-blow", "QR decks 2: Lucario (A2-092) Submarine Blow");
        Elsewhere("A2-119", "metallic-turbo", "QR decks 2: Dialga ex (A2-119) Metallic Turbo");
        Elsewhere("A2-119", "heavy-impact", "QR decks 2: A2:A2-119 heavy-impact does");
        Elsewhere("A2a-010", "forest-breath", "QR decks 2: Leafeon ex (A2a-010) Forest Breath");
        Elsewhere("A2a-010", "solar-beam", "QR decks 2: A2a:A2a-010 solar-beam does");
        Elsewhere("A2b-022", "thunderbolt", "QR decks 2: Pikachu ex (A2b-022) Thunderbolt");
        Elsewhere("A3-084", "energy-arrow", "QR decks 2: Tapu Lele (A3-084) Energy Arrow");
        Elsewhere("A3-090", "slap-push", "QR decks 2: A3:A3-090 slap-push does");
        Elsewhere("A4-099", "reckless-charge", "QR decks 2: Phanpy (A4-099) Reckless Charge");
        Elsewhere("A4-100", "gigantic-press", "QR decks 2: Donphan ex (A4-100) Gigantic Press");
        Elsewhere("A4-120", "leap-over", "QR decks 2: Absol (A4-120) Leap Over");
        Elsewhere("A4a-010", "legendary-pulse", "QR decks 2: Entei ex (A4a-010) Legendary Pulse");
        Elsewhere("A4a-010", "blazing-beatdown", "QR decks 2: Donphan ex (A4-100) Gigantic Press does 50, or 110 with at least 2 extra [F] Energy; Entei ex (A4a-010) Blazing Beatdown");
        Elsewhere("A4a-023", "splashy-toss", "QR decks 2: Mantyke (A4a-023) Splashy Toss");
        Elsewhere("B1-002", "critical-scissors", "QR decks 2: Mega Pinsir ex (B1-002) Critical Scissors");
        Elsewhere("B1-017", "flop", "QR decks 2: B1:B1-017 flop does");
        Elsewhere("B1-018", "toughness-aroma", "QR decks 2: Lilligant (B1-018) Toughness Aroma");
        Elsewhere("B1-018", "smack", "QR decks 2: B1:B1-018 smack does");
        Elsewhere("B1-033", "peck", "QR decks 2: B1:B1-033 peck does");
        Elsewhere("B1-034", "high-jump-kick", "QR decks 2: B1:B1-034 high-jump-kick does");
        Elsewhere("B1-036", "mega-burning", "QR decks 2: Mega Blaziken ex (B1-036) Mega Burning");
        Elsewhere("B1-050", "waterfall-evolution", "QR decks 2: Magikarp (B1-050) Waterfall Evolution");
        Elsewhere("B1-052", "mega-blaster", "QR decks 2: Mega Gyarados ex (B1-052) Mega Blaster");
        Elsewhere("B1-068", "water-gun", "QR decks 2: B1:B1-068 water-gun does");
        Elsewhere("B1-069", "bouncy-body", "QR decks 2: Jellicent (B1-069) Bouncy Body");
        Elsewhere("B1-069", "surf", "QR decks 2: B1:B1-069 surf does");
        Elsewhere("B1-081", "electromagnetic-wall", "QR decks 2: Jolteon ex (B1-081) Electromagnetic Wall");
        Elsewhere("B1-081", "mach-bolt", "QR decks 2: B1:B1-081 mach-bolt does");
        Elsewhere("B1-102", "mega-harmony", "QR decks 2: Mega Altaria ex (B1-102) Mega Harmony");
        Elsewhere("B1-106", "star-drop", "QR decks 2: Jirachi (B1-106) Star Drop");
        Elsewhere("B1-119", "guard-press", "QR decks 2: Carbink (B1-119) Guard Press");
        Elsewhere("B1-151", "darkness-claw", "QR decks 2: Mega Absol ex (B1-151) Darkness Claw");
        Elsewhere("B1-155", "headbutt", "QR decks 2: B1:B1-155 headbutt does");
        Elsewhere("B1-156", "darkness-fang", "QR decks 2: B1:B1-156 darkness-fang does");
        Elsewhere("B1-157", "roar-in-unison", "QR decks 2: Hydreigon (B1-157) Roar in Unison");
        Elsewhere("B1-157", "hyper-ray", "QR decks 2: Pikachu ex (A2b-022) Thunderbolt does 150 and Hydreigon (B1-157) Hyper Ray");
        Elsewhere("B1-174", "headbutt", "QR decks 2: B1:B1-174 headbutt does");
        Elsewhere("B1-174", "metal-arms", "QR decks 2: Melmetal ex (B1-174) Metal Arms");
        Elsewhere("B1-184", "boosted-evolution", "QR decks 2: Eevee (B1-184) Boosted Evolution");
        Elsewhere("B1-184", "stampede", "QR decks 2: B1:B1-184 stampede does");
        Elsewhere("B1-194", "search-for-friends", "QR decks 2: Delcatty (B1-194) Search for Friends");
        Elsewhere("B1-194", "cat-kick", "QR decks 2: B1:B1-194 cat-kick does");
        Elsewhere("B1-196", "sing", "QR decks 2: Swablu (B1-196) Sing");
        Elsewhere("B2-110", "slash", "QR decks 2: B2:B2-110 slash does");
        Elsewhere("B2-111", "dig-up", "QR decks 2: Galarian Perrserker (B2-111) Dig Up");
        Elsewhere("B2-111", "metal-claw", "QR decks 2: B2:B2-111 metal-claw does");
        Elsewhere("B4-080", "pivot-throw", "QR decks 2: Hariyama (B4-080) Pivot Throw");
        Elsewhere("P-B-084", "whimsy-tackle", "QR decks 2: Skitty (P-B-084) Whimsy Tackle");

        // ---- Round 7: the cards of the nine QR decks (Round7PromotedCardTests). QrDeckCardPlayTests and C2CardPlayTests play most of them.
        Elsewhere("A1a-001", "growth-spurt", "QR decks: Exeggcute (A1a-001) Growth Spurt");
        Elsewhere("A2b-036", "chest-ouflage", "QR decks: Gimmighoul (A2b-036) Chest-ouflage on heads prevents all damage");
        Elsewhere("A3-123", "silver-cannon", "QR decks: Magearna (A3-123) Silver Cannon");
        Elsewhere("A3B-010", "flamethrower", "QR decks: Torkoal (A3B-010) Flamethrower");
        Elsewhere("A4-066", "crackly-toss", "QR decks: Pichu (A4-066) Crackly Toss");
        Elsewhere("A4a-026", "tiny-bolt", "QR decks: Tynamo (A4a-026) Tiny Bolt does 10");
        Elsewhere("B1-070", "sacred-sword", "QR decks: Keldeo (B1-070) Sacred Sword");
        Elsewhere("B1-080", "ice-face", "QR decks: Eiscue (B1-080) Ice Face");
        Elsewhere("B1-080", "ram", "QR decks: Eiscue (B1-080) Ice Face takes 40 less from an attack while at full HP, the full amount once damaged; Ram does 50");
        Elsewhere("B1-121", "watch-over", "QR decks: Indeedee ex (B1-121) Watch Over");
        Elsewhere("B1-121", "psychic", "QR decks: Indeedee ex (B1-121) Watch Over heals 20 from your Active once a turn; Psychic does 30 more");
        Elsewhere("B4-116", "slam", "QR decks: Dratini (B4-116) Slam");
        Elsewhere("B4-117", "dragons-blessing", "QR decks: Dragonair (B4-117) Dragon's Blessing");
        Row("B4-117", "draconic-whip", "40 damage", Hits("B4-117", "draconic-whip", 40));
        Elsewhere("B4-124", "power-blast", "QR decks: Drampa (B4-124) Power Blast");
        Elsewhere("B4A-051", "luxury-coin", "QR decks: Gholdengo (B4A-051) Luxury Coin");
        Elsewhere("B4A-051", "power-gem", "QR decks: Gholdengo (B4A-051) Luxury Coin lets you flip a Trainer's coins again once each turn; without it nothing is asked; Power Gem does 50");
        Elsewhere("B4A-058", "ambush", "QR decks: Team Rocket's Rattata (B4A-058) Ambush");
        Elsewhere("B4A-059", "thieving-incisors", "QR decks: Team Rocket's Raticate ex (B4A-059) Thieving Incisors moves the very Energy");
        Elsewhere("B4A-059", "boost-dash", "Thieving Incisors, when evolving from the hand, may move a random Energy from the opponent's Active to it; Boost Dash does 70");
        Row("C2-012", "scratch", "20 damage", Hits("C2-012", "scratch", 20));
        Elsewhere("C2-013", "alluring-fireball", "C2 Braixen (C2-013) Alluring Fireball");
        Row("C2-014", "mystic-flare", "110 damage; the Defending Pokemon is now Burned and Confused, and nothing on the Bench is", () =>
        {
            var d = new Duel("C2-014", Pay("C2-014", "mystic-flare"), false); // tails at the Checkup: the Burn stays
            Assert.Equal(110, DirectDamage(P1Attacks(d.W, "mystic-flare"), d.Me, d.Foe), "the attack's damage (Burn adds its own 20 at the Checkup)");
            Assert.True(d.Foe.StatusConditions.Contains(StatusCondition.Burned), "Burned");
            Assert.True(d.Foe.StatusConditions.Contains(StatusCondition.Confused), "and Confused");
            Assert.True(d.W.P2.Bench.All(p => p.StatusConditions.Count == 0), "the Bench is untouched");
        });
        Row("C2-020", "spinning-attack", "40 damage", Hits("C2-020", "spinning-attack", 40));
        Row("C2-021", "galaxy-knuckle", "150 damage, and 20 to itself", () =>
        {
            var d = new Duel("C2-021", Pay("C2-021", "galaxy-knuckle")).Attack("galaxy-knuckle");
            Assert.Equal(150, d.Foe.Damage, "damage");
            Assert.Equal(20, d.Me.Damage, "20 to itself");
            Assert.Equal(0, d.W.P1.Bench.Sum(b => b.Damage) + d.W.P2.Bench.Sum(b => b.Damage), "nobody on a Bench is hurt");
        });
        Row("C2-025", "bratty-bubble", "40 damage; a Water Energy from the Energy Zone goes to the Benched Pokemon you choose", () =>
        {
            var d = new Duel("C2-025", Pay("C2-025", "bratty-bubble"));
            var chosen = d.W.P1.Bench[1];
            d.W.Engine.Act(new AttackAction("p1", "bratty-bubble"));
            d.W.Engine.Act(new SubmitChoiceAction("p1", ForInstance(d.W, chosen)));
            Assert.Equal(40, d.Foe.Damage, "damage");
            Check.Seq(new[] { "water" }, chosen.AttachedEnergy);
            Assert.Equal(0, d.W.P1.Bench[0].AttachedEnergy.Count, "the other Benched Pokemon gets nothing");
            Check.Seq(Pay("C2-025", "bratty-bubble"), d.Me.AttachedEnergy);
        });
        Row("C2-029", "volt-switch", "20 damage, then it switches with a Benched [L] Pokemon (not another type)", () =>
        {
            var d = new Duel("C2-029", Pay("C2-029", "volt-switch"));
            var raichu = Real(d.W, "p1", KeyOf("C2-030"), "bench"); d.W.Engine.RebaselineInvariants();
            d.W.Engine.Act(new AttackAction("p1", "volt-switch"));
            if (d.W.S.PendingChoice != null)
            {
                Assert.Equal(1, d.W.Engine.GenerateLegalActions("p1").OfType<SubmitChoiceAction>().Count(), "only the [L] Pokemon is offered");
                d.W.Engine.Act(new SubmitChoiceAction("p1", ForInstance(d.W, raichu)));
            }
            Assert.Equal(20, d.Foe.Damage, "damage");
            Assert.Equal(raichu.InstanceId, d.W.P1.Active!.InstanceId, "the [L] Pokemon is now Active");
            Assert.True(d.W.P1.Bench.Any(b => b.InstanceId == d.Me.InstanceId), "Pikachu went to the Bench");
        });
        Row("C2-030", "zip-zap-surfing", "80 damage; Paralyzed only if this Pokemon moved to the Active Spot this turn", () =>
        {
            var stayed = new Duel("C2-030", Pay("C2-030", "zip-zap-surfing")).Attack("zip-zap-surfing");
            Assert.Equal(80, stayed.Foe.Damage, "damage");
            Assert.False(stayed.Foe.StatusConditions.Contains(StatusCondition.Paralyzed), "Active since an earlier turn: not Paralyzed");
            var moved = new Duel("C2-030", Pay("C2-030", "zip-zap-surfing"));
            moved.Me.MovedToActiveOnTurn = moved.W.S.TurnNumber;
            moved.Attack("zip-zap-surfing");
            Assert.Equal(80, moved.Foe.Damage, "damage");
            Assert.True(moved.Foe.StatusConditions.Contains(StatusCondition.Paralyzed), "moved to the Active Spot this turn: Paralyzed");
        });
        Row("C2-035", "static-shock", "30 damage", Hits("C2-035", "static-shock", 30));
        Row("C2-036", "thunderstrike-cannon", "120 damage; 80 more with 2 extra [L] Energy beyond the cost", ExtraEnergyDamage("C2-036", "thunderstrike-cannon", "lightning", 3, 2, 120, 80));
        Row("C2-062", "cat-kick", "30 damage", Hits("C2-062", "cat-kick", 30));
        Row("C2-063", "spike-draw", "30 damage and draws one card", () =>
        {
            var d = new Duel("C2-063", Pay("C2-063", "spike-draw"));
            var top = d.W.P1.Deck[0]; int hand = d.W.P1.Hand.Count;
            d.Attack("spike-draw");
            Assert.Equal(30, d.Foe.Damage, "damage");
            Assert.Equal(hand + 1, d.W.P1.Hand.Count, "one card is drawn");
            Assert.True(d.W.P1.Hand.Any(c => c.InstanceId == top.InstanceId), "the top card of the deck");
        });
        Row("C2-064", "cut", "20 damage", Hits("C2-064", "cut", 20));
        Row("C2-065", "slashing-strike", "90 damage; during your next turn this Pokemon can't use Slashing Strike", () =>
        {
            var d = new Duel("C2-065", Pay("C2-065", "slashing-strike")).Attack("slashing-strike");
            Assert.Equal(90, d.Foe.Damage, "damage");
            d.W.Engine.Act(new EndTurnAction("p2")); d.W.S.Phase = TurnPhase.Action;
            Check.Throws<RuleViolation>(() => d.W.Engine.Act(new AttackAction("p1", "slashing-strike")));
        });
        Row("C2-069", "metal-claw", "20 damage", Hits("C2-069", "metal-claw", 20));
        Row("C2-070", "scritch-scratch-nails", "70 damage; one random Energy off the Defending Pokemon for each of 2 heads", () =>
        {
            foreach (var (coins, heads) in new[] { (new[] { true, true }, 2), (new[] { true, false }, 1), (new[] { false, false }, 0) })
            {
                var d = new Duel("C2-070", Pay("C2-070", "scritch-scratch-nails"), coins);
                d.Foe.AttachedEnergy.AddRange(new[] { "water", "fire", "grass" }); d.W.Engine.RebaselineInvariants();
                d.Attack("scritch-scratch-nails");
                Assert.Equal(70, d.Foe.Damage, $"{heads} heads: damage");
                Assert.Equal(3 - heads, d.Foe.AttachedEnergy.Count, $"{heads} heads: {heads} Energy discarded");
                Assert.Equal(heads, d.W.P2.EnergyDiscard.Count, $"{heads} heads: into the opponent's discard");
            }
        });
        Row("C2-079", "cutting-wind", "50 damage", Hits("C2-079", "cutting-wind", 50));
        Elsewhere("C2-079", "sea-guardians-storm", "C2 Silver Feather (C2-083) needs an Active Lugia ex");
        Elsewhere("C2-083", "play", "C2 Silver Feather (C2-083) needs an Active Lugia ex");
        Elsewhere("C2-085", "play", "C2 Canari (C2-085) puts 2 random Basic Lightning Pokemon");
        Elsewhere("C2-086", "play", "C2 Grimsley (C2-086): on heads, Liepard (C2-063) and Bisharp (C2-065) do +100 this turn");
        // ---------------------------------------------------------------- Round 8: Legend of the Silver Ocean (C2), its promos, Wailord ex, Rotom ex and Milcery
        Elsewhere("A3B-036", "sweets-relay", "C2 Milcery (A3B-036, for P-C-011 Alcremie)");
        Row("B4-037", "wondrous-waves", "100 damage, and this Pokemon recovers from all Special Conditions", () =>
        {
            var d = new Duel("B4-037", Pay("B4-037", "wondrous-waves"));
            d.Me.StatusConditions.Add(StatusCondition.Poisoned); d.Me.StatusConditions.Add(StatusCondition.Burned); d.W.Engine.RebaselineInvariants();
            Assert.Equal(100, DirectDamage(P1Attacks(d.W, "wondrous-waves"), d.Me, d.Foe), "damage");
            Assert.False(d.Me.StatusConditions.Contains(StatusCondition.Poisoned) || d.Me.StatusConditions.Contains(StatusCondition.Burned), "Poison and Burn are gone");
        });
        Elsewhere("B4-055", "junk-spark", "C2 Polteageist (C2-049) counts only");
        Row("C2-001", "stampede", "20 damage", Hits("C2-001", "stampede", 20));
        Row("C2-002", "slap", "40 damage", Hits("C2-002", "slap", 40));
        Row("C2-003", "petal-blizzard", "40 damage to each of the opponent's Pokemon, none to yours", () =>
        {
            var d = new Duel("C2-003", Pay("C2-003", "petal-blizzard")).Attack("petal-blizzard");
            Assert.Equal(40, d.Foe.Damage, "the Active");
            Assert.True(d.W.P2.Bench.Count == 2 && d.W.P2.Bench.All(b => b.Damage == 40), "each Benched Pokemon");
            Assert.Equal(0, d.Me.Damage + d.W.P1.Bench.Sum(b => b.Damage), "none of yours");
        });
        Row("C2-004", "beam", "30 damage", Hits("C2-004", "beam", 30));
        Elsewhere("C2-005", "stinging-scales", "C2 Sunken Temple (C2-088) stops Venomoth's Stinging Scales");
        Row("C2-005", "flap", "50 damage", Hits("C2-005", "flap", 50));
        Row("C2-006", "double-whip", "flip 2 coins, 30 damage for each heads", PerHeads("C2-006", "double-whip", 30));
        Row("C2-007", "ram", "40 damage", Hits("C2-007", "ram", 40));
        Row("C2-008", "armor-press", "60 damage; during the opponent's next turn this Pokemon takes 30 less from attacks", TakesLessNextTurn("C2-008", "armor-press", 60, 30));
        Row("C2-009", "push-down", "50 damage, then the opponent's Active goes to the Bench and the opponent chooses the new Active", () =>
        {
            var d = new Duel("C2-009", Pay("C2-009", "push-down")); var old = d.Foe;
            d.W.Engine.Act(new AttackAction("p1", "push-down"));
            Assert.Equal(50, old.Damage, "damage to the Pokemon that was Active");
            Assert.True(d.W.S.PendingChoice?.PlayerId == "p2", "the opponent chooses the new Active");
            d.Settle();
            Assert.True(d.W.P2.Active != old && d.W.P2.Bench.Contains(old), "it went to the Bench and another came up");
        });
        Row("C2-010", "ram", "10 damage", Hits("C2-010", "ram", 10));
        Row("C2-011", "heat-wave", "30 damage; the opponent's Active is now Burned", () =>
        {
            var d = new Duel("C2-011", Pay("C2-011", "heat-wave"), false); // tails at the Checkup: the Burn stays
            Assert.Equal(30, DirectDamage(P1Attacks(d.W, "heat-wave"), d.Me, d.Foe), "the attack's damage (the Burn adds its own at the Checkup)");
            Assert.True(d.Foe.StatusConditions.Contains(StatusCondition.Burned), "Burned");
        });
        Row("C2-015", "flare", "40 damage", Hits("C2-015", "flare", 40));
        Row("C2-016", "heat-crawler", "120 damage", Hits("C2-016", "heat-crawler", 120));
        Row("C2-017", "razor-fin", "20 damage", Hits("C2-017", "razor-fin", 20));
        Row("C2-018", "sharp-fin", "30 damage", Hits("C2-018", "sharp-fin", 30));
        Elsewhere("C2-019", "aqua-burst", "C2 Energy counts: Kingdra (C2-019)");
        Row("C2-022", "tornado-shot", "40 damage, discard a Water Energy from this Pokemon, and 30 to the opponent's Benched Pokemon you choose", () =>
        {
            var d = new Duel("C2-022", new[] { "water", "water", "water" }); var chosen = d.W.P2.Bench[1];
            d.W.Engine.Act(new AttackAction("p1", "tornado-shot"));
            if (d.W.S.PendingChoice != null) d.W.Engine.Act(new SubmitChoiceAction("p1", ForInstance(d.W, chosen))); d.Settle();
            Assert.Equal(40, d.Foe.Damage, "the Active"); Assert.Equal(30, chosen.Damage, "the chosen Benched Pokemon"); Assert.Equal(0, d.W.P2.Bench[0].Damage, "the other one");
            Check.Seq(new[] { "water", "water" }, d.Me.AttachedEnergy); Check.Seq(new[] { "water" }, d.W.P1.EnergyDiscard);
        });
        Row("C2-023", "hold-still", "no damage; heal 30 from this Pokemon", HealingAttack("C2-023", "hold-still", 0, 30, Pay("C2-023", "hold-still")));
        Row("C2-024", "heavy-impact", "100 damage", Hits("C2-024", "heavy-impact", 100));
        Row("C2-026", "dive", "40 damage; on heads, no damage from attacks during the opponent's next turn", Dive("C2-026", 40));
        Row("C2-027", "peck", "20 damage", Hits("C2-027", "peck", 20));
        Row("C2-028", "pin-missile", "flip 4 coins, 40 damage for each heads", CoinsEach("C2-028", "pin-missile", 40, 4));
        Row("C2-031", "gentle-slap", "30 damage", Hits("C2-031", "gentle-slap", 30));
        Elsewhere("C2-032", "aqua-spark", "C2 Energy counts: Kingdra (C2-019)");
        Elsewhere("C2-033", "junk-spark", "C2 Polteageist (C2-049) counts only");
        Row("C2-034", "thunder-wave", "10 damage; on heads the opponent's Active is Paralyzed until the end of their turn", ParalysisCoin("C2-034", "thunder-wave", 10, Pay("C2-034", "thunder-wave")));
        Row("C2-037", "body-trap", "while Active, an opponent's attack that damages it takes 20 back to the attacker; on the Bench nothing", () =>
        {
            foreach (bool active in new[] { true, false })
            {
                var d = new Duel("C2-037", Array.Empty<string>());
                if (!active) { d.W.P1.Active = d.W.P1.Bench[0]; d.W.P1.Bench[0] = d.Me; }
                var attacker = d.W.Put("p2", "Striker", "active");
                d.W.Engine.Act(new EndTurnAction("p1"));
                d.W.Engine.Act(new AttackAction("p2", "hit")); d.Settle();
                Assert.Equal(active ? 20 : 0, attacker.Damage, active ? "Active: 20 back" : "Benched: nothing");
            }
        });
        Row("C2-037", "flop", "20 damage", Hits("C2-037", "flop", 20));
        Row("C2-038", "electro-ball", "40 damage", Hits("C2-038", "electro-ball", 40));
        Row("C2-039", "fairy-wind", "10 damage", Hits("C2-039", "fairy-wind", 10));
        Row("C2-040", "flap", "20 damage", Hits("C2-040", "flap", 20));
        Elsewhere("C2-041", "cheering-tailwind", "C2 Togekiss (C2-041) Cheering Tailwind");
        Row("C2-041", "speed-wing", "60 damage", Hits("C2-041", "speed-wing", 60));
        Row("C2-042", "triple-strike", "flip 3 coins, 10 damage for each heads", CoinsEach("C2-042", "triple-strike", 10, 3));
        Elsewhere("C2-043", "psychic", "C2 Energy counts: Kingdra (C2-019)");
        Row("C2-044", "powerjack", "10 damage, 40 more if the opponent's Active has an Ability", () =>
        {
            var plain = new Duel("C2-044", Pay("C2-044", "powerjack")).Attack("powerjack");
            Assert.Equal(10, plain.Foe.Damage, "no Ability: 10");
            var d = new Duel("C2-044", Pay("C2-044", "powerjack")); var pidgeot = Real(d.W, "p2", KeyOf("C2-078"), "active"); d.W.Engine.RebaselineInvariants();
            d.Attack("powerjack");
            Assert.Equal(50, pidgeot.Damage, "Pidgeot has an Ability (Mach Draw): 10 + 40, no Weakness");
        });
        Row("C2-045", "rain-splash", "30 damage", Hits("C2-045", "rain-splash", 30));
        Row("C2-046", "wave-splash", "70 damage", Hits("C2-046", "wave-splash", 70));
        Row("C2-047", "devilish-hands", "6 random picks among the opponent's Pokemon, 20 damage for each time one is picked", () =>
        {
            var d = new Duel("C2-047", Pay("C2-047", "devilish-hands")).Attack("devilish-hands");
            var theirs = new[] { d.Foe }.Concat(d.W.P2.Bench).ToList();
            Assert.Equal(120, theirs.Sum(p => p.Damage), "6 x 20 in all");
            Assert.True(theirs.All(p => p.Damage % 20 == 0), "in steps of 20");
            Assert.Equal(0, d.Me.Damage + d.W.P1.Bench.Sum(b => b.Damage), "none of yours");
        });
        Row("C2-048", "dual-draw", "each player draws a card", () =>
        {
            var d = new Duel("C2-048", Pay("C2-048", "dual-draw")); int mine = d.W.P1.Hand.Count, theirs = d.W.P2.Hand.Count;
            d.Attack("dual-draw");
            Assert.Equal(mine + 1, d.W.P1.Hand.Count, "you draw one"); Assert.True(d.W.P2.Hand.Count >= theirs + 1, "the opponent draws one (and the turn they start draws another)");
            Assert.Equal(0, d.Foe.Damage, "no damage");
        });
        Elsewhere("C2-049", "poltergeist", "C2 Polteageist (C2-049) counts only");
        Row("C2-050", "training", "no damage; a Fighting Energy from the Energy Zone onto this Pokemon", () =>
        {
            var d = new Duel("C2-050", new[] { "fighting" }).Attack("training");
            Check.Seq(new[] { "fighting", "fighting" }, d.Me.AttachedEnergy);
            Assert.Equal(0, d.Foe.Damage, "no damage");
        });
        Row("C2-051", "beatdown", "70 damage", Hits("C2-051", "beatdown", 70));
        Elsewhere("C2-052", "goal-saving-chop", "C2 Machamp (C2-052) Goal-Saving Chop");
        Row("C2-053", "slight-intrusion", "30 damage, and 10 to itself", () =>
        {
            var d = new Duel("C2-053", Pay("C2-053", "slight-intrusion")).Attack("slight-intrusion");
            Assert.Equal(30, d.Foe.Damage, "damage"); Assert.Equal(10, d.Me.Damage, "10 to itself");
        });
        Row("C2-054", "fight-back", "40 damage, 60 more if this Pokemon has damage on it", () =>
        {
            foreach (int hurt in new[] { 0, 10 })
            {
                var d = new Duel("C2-054", Pay("C2-054", "fight-back")); d.Me.Damage = hurt;
                d.Attack("fight-back");
                Assert.Equal(hurt > 0 ? 100 : 40, d.Foe.Damage, hurt > 0 ? "damaged: 40 + 60" : "undamaged: 40");
            }
        });
        Row("C2-055", "sand-spray", "20 damage", Hits("C2-055", "sand-spray", 20));
        Elsewhere("C2-056", "seal-in-clay", "C2 Claydol (C2-056) Seal in Clay");
        Row("C2-056", "spinning-attack", "40 damage", Hits("C2-056", "spinning-attack", 40));
        Row("C2-057", "dive", "50 damage; on heads, no damage from attacks during the opponent's next turn", Dive("C2-057", 50));
        Row("C2-058", "hook", "50 damage", Hits("C2-058", "hook", 50));
        Row("C2-059", "spooky-sand", "100 damage", Hits("C2-059", "spooky-sand", 100));
        Row("C2-060", "darkness-fang", "40 damage", Hits("C2-060", "darkness-fang", 40));
        Row("C2-061", "crunch", "70 damage, and a random Energy is discarded from the opponent's Active", () =>
        {
            var d = new Duel("C2-061", Pay("C2-061", "crunch")); d.Foe.AttachedEnergy.AddRange(new[] { "water", "fire" }); d.W.Engine.RebaselineInvariants();
            d.Attack("crunch");
            Assert.Equal(70, d.Foe.Damage, "damage"); Assert.Equal(1, d.Foe.AttachedEnergy.Count, "one Energy left"); Assert.Equal(1, d.W.P2.EnergyDiscard.Count, "one discarded");
        });
        Row("C2-066", "slashing-strike", "130 damage; this Pokemon can't use it during your next turn, and can again after that", () =>
        {
            var d = new Duel("C2-066", Pay("C2-066", "slashing-strike"));
            bool Offered() => d.W.Engine.GenerateLegalActions("p1").OfType<AttackAction>().Any(a => a.AttackId == "slashing-strike");
            d.Attack("slashing-strike");
            Assert.Equal(130, d.Foe.Damage, "damage");
            d.W.Engine.Act(new EndTurnAction("p2"));
            Assert.False(Offered(), "your next turn: not offered");
            d.W.Engine.Act(new EndTurnAction("p1")); d.W.Engine.Act(new EndTurnAction("p2"));
            Assert.True(Offered(), "the turn after: offered again");
        });
        Row("C2-067", "spit-poison", "no damage; the opponent's Active is now Poisoned", StatusAttack("C2-067", "spit-poison", 0, StatusCondition.Poisoned, Pay("C2-067", "spit-poison")));
        Row("C2-068", "smokescreen", "40 damage; the Defending Pokemon's next attack needs heads, or it doesn't happen", () =>
        {
            foreach (bool heads in new[] { false, true })
            {
                var d = new Duel("C2-068", Pay("C2-068", "smokescreen"), heads); var striker = d.W.Put("p2", "Striker", "active");
                d.Attack("smokescreen");
                Assert.Equal(40, striker.Damage, "damage");
                d.W.Engine.Act(new AttackAction("p2", "hit")); d.Settle();
                Assert.Equal(heads, d.Me.Damage > 0, heads ? "heads: the attack happens" : "tails: it doesn't");
            }
        });
        Row("C2-071", "surprise-attack", "flip a coin: heads 60, tails nothing", NothingOnTails("C2-071", "surprise-attack", 60));
        Elsewhere("C2-072", "doom-desire", "C2 Jirachi (C2-072) Doom Desire");
        Row("C2-073", "bite", "20 damage", Hits("C2-073", "bite", 20));
        Row("C2-074", "dragon-headbutt", "60 damage", Hits("C2-074", "dragon-headbutt", 60));
        Elsewhere("C2-075", "dragon-darts", "C2 Sunken Temple (C2-088) stops Venomoth's Stinging Scales and Dragapult's Dragon Darts");
        Row("C2-076", "quick-attack", "10 damage, 20 more on heads", HeadsBonus("C2-076", "quick-attack", 10, 20));
        Row("C2-077", "peck-bugs", "30 damage, 40 more against a Grass Pokemon", () =>
        {
            var plain = new Duel("C2-077", Pay("C2-077", "peck-bugs")).Attack("peck-bugs");
            Assert.Equal(30, plain.Foe.Damage, "not Grass: 30");
            var d = new Duel("C2-077", Pay("C2-077", "peck-bugs")); var golisopod = Real(d.W, "p2", KeyOf("C2-008"), "active"); d.W.Engine.RebaselineInvariants();
            d.Attack("peck-bugs");
            Assert.Equal(70, golisopod.Damage, "Grass (Golisopod): 30 + 40");
        });
        Row("C2-078", "mach-draw", "once during your turn, draw a card", () =>
        {
            var d = new Duel("C2-078", Array.Empty<string>()); int hand = d.W.P1.Hand.Count;
            d.W.Engine.Act(new UseAbilityAction("p1", d.Me.InstanceId, "mach-draw"));
            Assert.Equal(hand + 1, d.W.P1.Hand.Count, "one card drawn");
            Assert.False(d.W.Engine.GenerateLegalActions("p1").OfType<UseAbilityAction>().Any(a => a.AbilityId == "mach-draw"), "not twice in a turn");
        });
        Row("C2-078", "wing-attack", "70 damage", Hits("C2-078", "wing-attack", 70));
        Row("C2-080", "whap-down", "50 damage", Hits("C2-080", "whap-down", 50));
        Row("C2-081", "spray-fluid", "20 damage", Hits("C2-081", "spray-fluid", 20));
        Row("C2-082", "venomous-hit", "50 damage; the opponent's Active is now Poisoned", StatusAttack("C2-082", "venomous-hit", 50, StatusCondition.Poisoned, Pay("C2-082", "venomous-hit")));
        Elsewhere("C2-084", "play", "C2 Giant Bomb (C2-084)");
        Elsewhere("C2-087", "play", "C2 Young Expeditioner (C2-087)");
        Elsewhere("C2-088", "play", "C2 Sunken Temple (C2-088): both players' Benches");
        Elsewhere("P-C-011", "sweets-overload", "C2 Milcery (A3B-036, for P-C-011 Alcremie)");
        Elsewhere("P-C-014", "stinging-scales", "C2 Sunken Temple (C2-088) stops Venomoth's Stinging Scales");
        Row("P-C-014", "flap", "50 damage", Hits("P-C-014", "flap", 50));
        Row("P-C-015", "trip-over", "10 damage, 20 more on heads", HeadsBonus("P-C-015", "trip-over", 10, 20));
        Row("P-C-016", "blot", "30 damage; heal 10 from this Pokemon", HealingAttack("P-C-016", "blot", 30, 10, Pay("P-C-016", "blot")));
        Elsewhere("P-C-017", "noxious-acid", "C2 promo Mega Victreebel ex (P-C-017)");
        Row("P-C-018", "megahorn", "flip a coin: heads 130, tails nothing", NothingOnTails("P-C-018", "megahorn", 130));
        Row("P-C-019", "flare-shot", "180 damage; discard all Energy from this Pokemon", DiscardsOwnEnergy("P-C-019", "flare-shot", 180, Pay("P-C-019", "flare-shot"), Pay("P-C-019", "flare-shot")));
        Row("P-C-020", "scratch", "20 damage", Hits("P-C-020", "scratch", 20));
        Row("P-C-021", "rising-lunge", "40 damage, 40 more on heads", HeadsBonus("P-C-021", "rising-lunge", 40, 40));
        Row("P-C-022", "follow-the-scent", "on heads, a random card from your discard pile into your hand; tails, nothing", () =>
        {
            foreach (bool heads in new[] { true, false })
            {
                var d = new Duel("P-C-022", Pay("P-C-022", "follow-the-scent"), heads); var card = Real(d.W, "p1", "t:Dummy", "discard"); d.W.Engine.RebaselineInvariants();
                d.Attack("follow-the-scent");
                Assert.Equal(heads, d.W.P1.Hand.Contains(card), heads ? "heads: it is in the hand" : "tails: it stays in the discard pile");
                Assert.Equal(0, d.Foe.Damage, "no damage");
            }
        });
        Elsewhere("P-C-023", "play", "C2 promo Alder (P-C-023)");
        Row("P-C-024", "fairy-wind", "10 damage", Hits("P-C-024", "fairy-wind", 10));
        Row("P-C-025", "rear-kick", "10 damage", Hits("P-C-025", "rear-kick", 10));
        Row("P-C-026", "electric-punch", "40 damage", Hits("P-C-026", "electric-punch", 40));

        // The other cards that were in review on 2026-12-22, promoted with the Silver Ocean round.
        Row("B1-003", "ram", "20 damage", Hits("B1-003", "ram", 20));
        Elsewhere("B1-006", "harden", "b1 G1 Harden: damage of 40 or less is prevented, 50 is not");
        Elsewhere("B1-007", "select-powder", "b1 G2 Select Powder: each pick gives exactly its Special Condition");
        Row("B2a-001", "leafage", "20 damage", Hits("B2a-001", "leafage", 20));
        Row("B2a-002", "leaf-step", "30 damage", Hits("B2a-002", "leaf-step", 30));
        Elsewhere("B2a-003", "flower-trick", "spot reaction: Meowscarada ex's Flower Trick does 70 to the Pokemon in the chosen Bench spot");
        Row("B2a-003", "solar-beam", "80 damage", Hits("B2a-003", "solar-beam", 80));
        Row("B4-081", "slash", "40 damage", Hits("B4-081", "slash", 40));
        Elsewhere("B4-082", "abyssal-drop", "spot reaction: Armaldo's Abyssal Drop discards all its Energy");
        Row("P-C-027", "zapping-bullet", "90 damage, and 20 to one of the opponent's Benched Pokemon chosen at random", () =>
        {
            var d = new Duel("P-C-027", Pay("P-C-027", "zapping-bullet")).Attack("zapping-bullet");
            Assert.Equal(90, d.Foe.Damage, "the Active");
            Assert.True(d.W.P2.Bench.Sum(b => b.Damage) == 20 && d.W.P2.Bench.Count(b => b.Damage == 20) == 1, "20 to exactly one Benched Pokemon");
            Assert.Equal(0, d.W.P1.Bench.Sum(b => b.Damage), "none of yours");
        });
    }

    private readonly record struct RetreatResult(int Damage, bool Refused);

    /// <summary>The elements of a promoted card: each attack's and ability's id, or "play" for a Trainer.</summary>
    private static IEnumerable<string> ElementsOf(CardDefinition def) =>
        def.Trainer != null ? new[] { "play" } : def.Pokemon!.Attacks.Select(a => a.Id).Concat(def.Pokemon.Abilities.Select(a => a.Id));

    public static void RegisterAll()
    {
        foreach (var e in Entries.Where(e => e.Run != null))
        {
            var entry = e;
            Test($"card behavior: {entry.Card} / {entry.Element}: {entry.Says}", () =>
            {
                int before = Assert.Count; entry.Run!();
                Assert.True(Assert.Count - before >= 2, $"{entry.Card} / {entry.Element}: a row must assert (at least a result and what it was compared with)");
            });
        }

        Test("card behavior: a row names a card by its name or its id; a name that two promoted cards share is refused", () =>
        {
            Assert.Equal("A3a:A3a-021", KeyOf("A3a-021"), "an id names one print");
            Assert.Equal("C1:C1-047", KeyOf("c1-047"), "an id is not case sensitive");
            Assert.Equal("A3a:A3a-015", KeyOf("Luxray"), "a name only one promoted card has still works");
            Check.Throws<InvalidOperationException>(() => KeyOf("Zeraora")); // C1-047 and A3a-021
            Check.Throws<InvalidOperationException>(() => KeyOf("No Such Card"));
        });

        Test("card behavior: every attack, ability and Trainer of the promoted sets has exactly one entry - a row, or the dedicated test that covers it", () =>
        {
            var names = RegisteredNames;
            foreach (var (key, name, _) in Promoted)
            {
                var def = TestData.All.Get(key);
                foreach (var element in ElementsOf(def))
                {
                    var entries = Entries.Where(e => KeyOf(e.Card) == key && e.Element == element).ToList();
                    Assert.Equal(1, entries.Count, $"{name} / {element}: needs exactly one entry in CardBehaviorTests");
                    if (entries[0].Test is { } fragment)
                        Assert.True(names.Any(n => n.Contains(fragment, StringComparison.OrdinalIgnoreCase)), $"{name} / {element}: no registered test has \"{fragment}\" in its name");
                }
            }
            var known = Promoted.ToDictionary(c => c.Key, c => ElementsOf(TestData.All.Get(c.Key)).ToHashSet());
            foreach (var e in Entries)
                Assert.True(known.TryGetValue(KeyOf(e.Card), out var set) && set.Contains(e.Element), $"{e.Card} / {e.Element}: not an element of a promoted card (a stale or misspelt entry)");
        });
    }
}
