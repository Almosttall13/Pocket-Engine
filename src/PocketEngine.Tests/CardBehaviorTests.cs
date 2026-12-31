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
    private static IEnumerable<(string Key, string Name, bool Trainer)> Promoted => C1PromotedCardTests.Cards.Concat(Round3PromotedCardTests.Cards).Concat(Round4PromotedCardTests.Cards).Concat(Round5PromotedCardTests.Cards).Concat(Round6PromotedCardTests.Cards).Concat(Round7PromotedCardTests.Cards).Concat(Round8PromotedCardTests.Cards).Concat(Round9PromotedCardTests.Cards).Concat(Round10PromotedCardTests.Cards).Concat(Round11PromotedCardTests.Cards).Concat(Round12PromotedCardTests.Cards);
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
        Row("A4-119", "buster-tail", "130 damage", Hits("A4-119", "buster-tail", 130));
        Row("C1-014", "bug-bite", "20 damage", Hits("C1-014", "bug-bite", 20));
        Row("C1-015", "bug-buzz", "40 damage", Hits("C1-015", "bug-buzz", 40));
        Row("C1-023", "headbutt", "30 damage", Hits("C1-023", "headbutt", 30));
        Row("C1-040", "pound", "20 damage", Hits("C1-040", "pound", 20));
        Row("C1-041", "wave-splash", "30 damage", Hits("C1-041", "wave-splash", 30));
        Row("C1-043", "pika-punch", "30 damage", Hits("C1-043", "pika-punch", 30));
        Row("C1-048", "zap-kick", "20 damage", Hits("C1-048", "zap-kick", 20));
        Row("C1-049", "electric-punch", "40 damage", Hits("C1-049", "electric-punch", 40));
        Row("C1-050", "mach-bolt", "50 damage", Hits("C1-050", "mach-bolt", 50));
        Row("Mew ex", "psyburn", "60 damage", Hits("Mew ex", "psyburn", 60));
        Row("C1-058", "rollout", "20 damage", Hits("C1-058", "rollout", 20));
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
        Row("C1-022", "rabbit-jumping", "20 for each of 2 coins that land heads", PerHeads("C1-022", "rabbit-jumping", 20));
        Row("C1-115", "rabbit-jumping", "20 for each of 2 coins that land heads", PerHeads("C1-115", "rabbit-jumping", 20));
        Row("C1-116", "rabbit-jumping", "40 for each of 2 coins that land heads", PerHeads("C1-116", "rabbit-jumping", 40));
        Row("C1-059", "rabbit-jumping", "60 for each of 2 coins that land heads", PerHeads("C1-059", "rabbit-jumping", 60));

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
            d.W.P1.Bench.Clear(); var b1 = Real(d.W, "p1", KeyOf("C1-058"), "bench"); var b2 = Real(d.W, "p1", KeyOf("C1-058"), "bench"); d.W.Engine.RebaselineInvariants();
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

        Row("C1-041", "sudden-duplication", "when played from the hand to evolve a Pokemon, a random Frogadier from the deck goes onto the Bench", () =>
        {
            var d = new Duel("C1-040", Of("water", 1));
            d.Me.TurnPlayed = 1; d.W.S.TurnNumber = 3; var evolution = Real(d.W, "p1", KeyOf("C1-041"), "hand"); var copy = Real(d.W, "p1", KeyOf("C1-041"), "deck"); d.W.Engine.RebaselineInvariants();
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
                var d = new Duel("C1-058", Of("psychic", 1), coins); d.Me.Damage = 50;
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

        Row("A3a-058", "superpowered-hug", "flip 2 coins: only if both are heads the Defending Pokemon is Knocked Out (a point, and it goes to the discard pile)", () =>
        {
            foreach (var (coins, ko) in new[] { (new[] { true, true }, true), (new[] { true, false }, false), (new[] { false, true }, false), (new[] { false, false }, false) })
            {
                var d = new Duel("A3a-058", Pay("A3a-058", "superpowered-hug"), coins); var foe = d.Foe; d.Attack("superpowered-hug");
                Assert.Equal(ko ? 1 : 0, d.W.P1.Points, $"flips {string.Join("", coins.Select(c => c ? "H" : "T"))}: points");
                Assert.Equal(ko, d.W.P2.Discard.Contains(foe), "it is in the discard pile only after a Knock Out");
                Assert.Equal(0, foe.Damage, "never damage");
            }
        });

        Row("A3a-060", "quick-blow", "20 damage, 20 more on heads", () =>
        {
            Assert.Equal(40, new Duel("A3a-060", Pay("A3a-060", "quick-blow"), true).Attack("quick-blow").Foe.Damage, "heads");
            Assert.Equal(20, new Duel("A3a-060", Pay("A3a-060", "quick-blow"), false).Attack("quick-blow").Foe.Damage, "tails");
        });

        Row("A3a-061", "brave-buddies", "50 damage, 50 more if a Supporter was played from the hand this turn", () =>
        {
            Assert.Equal(50, new Duel("A3a-061", Pay("A3a-061", "brave-buddies")).Attack("brave-buddies").Foe.Damage, "no Supporter played");
            var d = new Duel("A3a-061", Pay("A3a-061", "brave-buddies")); d.W.P1.SupportersPlayedThisTurn = 1;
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
                var d = new Duel("C1-058", Of("psychic", 1), true, false); d.Me.Damage = 50;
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
            Assert.Equal(50, Dmg("A3a-061", "brave-buddies", true, 2), "not an Ultra Beast: unchanged");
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
            Assert.Equal(1, FoePoints("A3a-061", 100, true), "a Pokemon that is not Ancient gets nothing");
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
            Assert.Equal(50, Dmg("A3a-061", "brave-buddies", true), "not a Future Pokemon: unchanged");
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
        Row("A3a-013", "bite", "20 damage", Hits("A3a-013", "bite", 20));
        Row("A3a-014", "head-bolt", "50 damage", Hits("A3a-014", "head-bolt", 50));
        Row("A3a-026", "hook", "20 damage", Hits("A3a-026", "hook", 20));
        Row("A3a-054", "tackle", "20 damage", Hits("A3a-054", "tackle", 20));
        Row("A3a-055", "bite", "30 damage", Hits("A3a-055", "bite", 30));
        Row("A3a-015", "electric-ball", "90 damage", Hits("A3a-015", "electric-ball", 90));
        Row("A3a-027", "gentle-slap", "40 damage", Hits("A3a-027", "gentle-slap", 40));
        Row("A3a-056", "sharp-fang", "70 damage", Hits("A3a-056", "sharp-fang", 70));
        Row("A3a-034", "let-s-throw", "40 damage from the Active Spot (the +40 for being on the Bench can never apply: a Benched Pokemon can't attack)", Hits("A3a-034", "let-s-throw", 40));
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

        Row("A3a-015", "intimidating-fang", "while Active, attacks used by the opponent's Active Pokemon do 20 less damage; on the Bench it does nothing", () =>
        {
            int Taken(string active, bool luxrayBenched)
            {
                var d = new Duel(active, null); if (luxrayBenched) Real(d.W, "p1", KeyOf("A3a-015"), "bench");
                Real(d.W, "p2", KeyOf("Celesteela"), "active", Pay("Celesteela", "moombahton")); d.W.Rng.Coins.Enqueue(true); d.W.Engine.RebaselineInvariants();
                d.W.Engine.Act(new EndTurnAction("p1")); d.W.S.Phase = TurnPhase.Action;
                d.W.Engine.Act(new AttackAction("p2", "moombahton")); d.Settle();
                return d.Me.Damage;
            }
            Assert.Equal(100, Taken("Buzzwole ex", false), "control: Moombahton does 100");
            Assert.Equal(80, Taken("A3a-015", false), "Luxray Active: 20 less");
            Assert.Equal(100, Taken("Buzzwole ex", true), "Luxray on the Bench: nothing");
        });

        Row("A3a-056", "guard-dog-visage", "while Active, the opponent's Active Pokemon's attacks cost 1 more [C]; on the Bench it does nothing", () =>
        {
            bool CanAttack(string active, bool stoutlandBenched, bool extraEnergy)
            {
                var d = new Duel(active, null); if (stoutlandBenched) Real(d.W, "p1", KeyOf("A3a-056"), "bench");
                var pay = Pay("Celesteela", "moombahton"); if (extraEnergy) pay = pay.Append("grass").ToArray();
                Real(d.W, "p2", KeyOf("Celesteela"), "active", pay); d.W.Rng.Coins.Enqueue(true); d.W.Engine.RebaselineInvariants();
                d.W.Engine.Act(new EndTurnAction("p1")); d.W.S.Phase = TurnPhase.Action;
                try { d.W.Engine.Act(new AttackAction("p2", "moombahton")); return true; } catch (RuleViolation) { return false; }
            }
            Assert.True(CanAttack("Buzzwole ex", false, false), "control: exactly the cost is enough");
            Assert.True(!CanAttack("A3a-056", false, false), "Stoutland Active: the exact cost is not enough");
            Assert.True(CanAttack("A3a-056", false, true), "one more Energy pays it");
            Assert.True(CanAttack("Buzzwole ex", true, false), "Stoutland on the Bench: no effect");
        });

        Row("A3a-027", "illuminate", "once during your turn, put a random Pokemon from your deck into your hand (Trainers stay in the deck)", () =>
        {
            var d = new Duel("A3a-027", null); d.W.P1.Deck.Clear();
            var marill = Real(d.W, "p1", KeyOf("C1-058"), "deck"); var looker = Real(d.W, "p1", KeyOf("Looker"), "deck"); d.W.Engine.RebaselineInvariants();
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
            var nul = Real(d.W, "p1", KeyOf("A3a-060"), "deck"); var sil = Real(d.W, "p1", KeyOf("A3a-061"), "deck"); var other = Real(d.W, "p1", KeyOf("C1-058"), "deck");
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
            var s2 = Real(d.W, "p1", KeyOf("A3a-015"), "deck"); var s1 = Real(d.W, "p1", KeyOf("A3a-031"), "deck"); var basic = Real(d.W, "p1", KeyOf("C1-058"), "deck");
            var juliana = Real(d.W, "p1", KeyOf("Juliana"), "hand"); d.W.Engine.RebaselineInvariants();
            d.W.Engine.Act(new PlayTrainerAction("p1", juliana.InstanceId)); d.Settle();
            Assert.True(d.W.P1.Hand.Any(c => c.InstanceId == s2.InstanceId), "the Stage 2 Pokemon is in the hand");
            Assert.True(d.W.P1.Deck.Any(c => c.InstanceId == s1.InstanceId) && d.W.P1.Deck.Any(c => c.InstanceId == basic.InstanceId), "the Stage 1 and the Basic stay in the deck");
        });


        // ---- Set Coverage - Round 3, batch 4
        Row("A3a-016", "rear-kick", "40 damage", Hits("A3a-016", "rear-kick", 40));
        Row("A3a-017", "head-bolt", "70 damage", Hits("A3a-017", "head-bolt", 70));
        Row("A3a-011", "bite", "20 damage", Hits("A3a-011", "bite", 20));
        Row("A3a-029", "high-jump-kick", "50 damage", Hits("A3a-029", "high-jump-kick", 50));
        Row("A3a-035", "sandy-shot", "30 damage", Hits("A3a-035", "sandy-shot", 30));
        Row("Aron", "headbutt", "40 damage", Hits("Aron", "headbutt", 40));
        Row("Lairon", "lunge-out", "60 damage", Hits("Lairon", "lunge-out", 60));

        int CoinDamage(string mon, string attack, params bool[] coins) => new Duel(mon, Pay(mon, attack), coins).Attack(attack).Foe.Damage;

        Row("A3a-003", "fury-attack", "flip 3 coins; 10 damage for each heads", () =>
        {
            Assert.Equal(30, CoinDamage("A3a-003", "fury-attack", true, true, true), "three heads");
            Assert.Equal(10, CoinDamage("A3a-003", "fury-attack", false, true, false), "one head");
            Assert.Equal(0, CoinDamage("A3a-003", "fury-attack", false, false, false), "no heads: nothing");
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
        Row("A3a-028", "trip-over", "10 damage; if the coin is heads, 20 more", () =>
        {
            Assert.Equal(30, CoinDamage("A3a-028", "trip-over", true), "heads");
            Assert.Equal(10, CoinDamage("A3a-028", "trip-over", false), "tails");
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
        Row("A3a-004", "skill-dive", "20 damage to 1 of the opponent's Pokemon", Snipes("A3a-004", "skill-dive", 20));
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
        Row("A3a-008", "thrash-metal", "40 damage", Hits("A3a-008", "thrash-metal", 40));
        Row("A3a-010", "surf", "50 damage", Hits("A3a-010", "surf", 50));
        Row("A3a-018", "static-shock", "30 damage", Hits("A3a-018", "static-shock", 30));
        Row("A3a-022", "pound", "10 damage", Hits("A3a-022", "pound", 10));
        Row("A3a-023", "moon-kick", "60 damage", Hits("A3a-023", "moon-kick", 60));
        Row("A3a-024", "spooky-shot", "30 damage", Hits("A3a-024", "spooky-shot", 30));
        Row("A3a-025", "wrack-down", "70 damage", Hits("A3a-025", "wrack-down", 70));
        Row("A3a-032", "rock-throw", "40 damage", Hits("A3a-032", "rock-throw", 40));
        Row("A3a-039", "bite", "20 damage", Hits("A3a-039", "bite", 20));
        Row("A3a-040", "light-punch", "40 damage", Hits("A3a-040", "light-punch", 40));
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
        Row("A3a-037", "meddle", "discard a random Pokemon Tool card from the opponent's hand; other cards stay", () =>
        {
            var d = new Duel("A3a-037", Pay("A3a-037", "meddle"));
            var tool = Real(d.W, "p2", KeyOf("Beastite"), "hand"); var other = Real(d.W, "p2", KeyOf("Looker"), "hand"); d.W.Engine.RebaselineInvariants();
            d.Attack("meddle");
            Assert.True(d.W.P2.Discard.Any(c => c.InstanceId == tool.InstanceId), "the Tool card is discarded");
            Assert.True(d.W.P2.Hand.Any(c => c.InstanceId == other.InstanceId), "the Supporter stays in the hand");
            Assert.Equal(0, d.Foe.Damage, "no damage");
        });
        Row("A3a-038", "fake-out", "50 damage; flip a coin: heads, the Defending Pokemon is Paralyzed", () =>
        {
            var h = new Duel("A3a-038", Pay("A3a-038", "fake-out"), true).Attack("fake-out");
            Assert.True(h.Foe.StatusConditions.Contains(StatusCondition.Paralyzed), "heads: Paralyzed"); Assert.Equal(50, h.Foe.Damage, "damage");
            var t = new Duel("A3a-038", Pay("A3a-038", "fake-out"), false).Attack("fake-out");
            Assert.True(!t.Foe.StatusConditions.Contains(StatusCondition.Paralyzed), "tails: not"); Assert.Equal(50, t.Foe.Damage, "damage");
        });
        Row("A3a-041", "poaching-fangs", "90 damage; flip 3 coins, and for each heads a random card from the opponent's hand is shown and shuffled into their deck", () =>
        {
            (int shuffled, int damage) Run(params bool[] coins)
            {
                var d = new Duel("A3a-041", Pay("A3a-041", "poaching-fangs"), coins);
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
        Row("B3a-001", "ram", "10 damage", Hits("B3a-001", "ram", 10));
        Row("B3a-006", "ram", "10 damage", Hits("B3a-006", "ram", 10));
        Row("B3a-009", "surf", "40 damage", Hits("B3a-009", "surf", 40));
        Row("B3a-010", "waterfall", "90 damage", Hits("B3a-010", "waterfall", 90));
        Row("Snom", "gnaw", "20 damage", Hits("Snom", "gnaw", 20));
        Row("Frosmoth", "aurora-beam", "60 damage", Hits("Frosmoth", "aurora-beam", 60));
        Row("B3a-014", "bite", "30 damage", Hits("B3a-014", "bite", 30));
        Row("B3a-023", "sharp-fang", "20 damage", Hits("B3a-023", "sharp-fang", 20));
        Row("B3a-024", "spooky-shot", "70 damage", Hits("B3a-024", "spooky-shot", 70));

        Row("B3a-002", "air-slash", "70 damage; discard a random Energy from this Pokemon", () =>
        {
            var d = new Duel("B3a-002", Pay("B3a-002", "air-slash")).Attack("air-slash");
            Assert.Equal(70, d.Foe.Damage, "damage"); Assert.Equal(1, d.Me.AttachedEnergy.Count, "one of its two Energy is gone"); Assert.Equal(1, d.W.P1.EnergyDiscard.Count, "to the Energy Discard Pile");
        });
        Row("B3a-007", "psychic", "20 damage, and 20 more for each Energy attached to the opponent's Active Pokemon", () =>
        {
            int Dmg(int energy)
            {
                var d = new Duel("B3a-007", Pay("B3a-007", "psychic")); d.Foe.AttachedEnergy.AddRange(Enumerable.Repeat("fire", energy)); d.W.Engine.RebaselineInvariants();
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
        Row("B3a-008", "impound", "60 damage; during the opponent's next turn the Defending Pokemon can't retreat", () =>
        {
            bool CanRetreat(bool attacked)
            {
                var d = new Duel("B3a-008", Pay("B3a-008", "impound")); d.Foe.AttachedEnergy.AddRange(new[] { "grass", "grass", "grass" }); d.W.Engine.RebaselineInvariants();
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
        Row("B3a-021", "psy-bolt", "10 damage; flip a coin: heads, the Defending Pokemon is Paralyzed", () =>
        {
            var h = new Duel("B3a-021", Pay("B3a-021", "psy-bolt"), true).Attack("psy-bolt");
            Assert.True(h.Foe.StatusConditions.Contains(StatusCondition.Paralyzed), "heads: Paralyzed"); Assert.Equal(10, h.Foe.Damage, "damage");
            var t = new Duel("B3a-021", Pay("B3a-021", "psy-bolt"), false).Attack("psy-bolt");
            Assert.True(!t.Foe.StatusConditions.Contains(StatusCondition.Paralyzed), "tails: not"); Assert.Equal(10, t.Foe.Damage, "damage");
        });
        Row("B3a-022", "lumina-crash", "50 damage; during your next turn the Defending Pokemon takes 50 more damage from attacks", () =>
        {
            var d = new Duel("B3a-022", Pay("B3a-022", "lumina-crash")).Attack("lumina-crash");
            Assert.Equal(50, d.Foe.Damage, "first use");
            d.W.Engine.Act(new EndTurnAction("p2")); d.W.S.Phase = TurnPhase.Action; d.Attack("lumina-crash");
            Assert.Equal(150, d.Foe.Damage, "the second use does 50 + 50 more");
        });
        Row("B3a-038", "quick-attack", "10 damage; if the coin is heads, 20 more", () =>
        {
            Assert.Equal(30, CoinDamage("B3a-038", "quick-attack", true), "heads"); Assert.Equal(10, CoinDamage("B3a-038", "quick-attack", false), "tails");
        });
        Row("B3a-039", "raid", "40 damage; 20 more if this Pokemon evolved this turn", () =>
        {
            int Dmg(bool evolved)
            {
                var d = new Duel("B3a-039", Pay("B3a-039", "raid")); if (evolved) d.Me.TurnEvolved = d.W.S.TurnNumber;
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
        Row("B3a-048", "metal-claw", "90 damage", Hits("B3a-048", "metal-claw", 90));
        Row("B3a-049", "strength", "60 damage", Hits("B3a-049", "strength", 60));
        Row("B3a-057", "headbang", "30 damage", Hits("B3a-057", "headbang", 30));
        Row("B3a-059", "rollout", "30 damage", Hits("B3a-059", "rollout", 30));
        Row("B3a-062", "peck", "30 damage", Hits("B3a-062", "peck", 30));
        Row("B3a-066", "flap", "40 damage", Hits("B3a-066", "flap", 40));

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
        Row("B3a-050", "iron-swing", "flip 2 coins; 100 damage for each heads", () =>
        {
            Assert.Equal(200, CoinDamage("B3a-050", "iron-swing", true, true), "two heads"); Assert.Equal(100, CoinDamage("B3a-050", "iron-swing", true, false), "one head"); Assert.Equal(0, CoinDamage("B3a-050", "iron-swing", false, false), "none");
        });
        Row("Farigiraf", "double-hit", "flip 2 coins; 60 damage for each heads", () =>
        {
            Assert.Equal(120, CoinDamage("Farigiraf", "double-hit", true, true), "two heads"); Assert.Equal(60, CoinDamage("Farigiraf", "double-hit", false, true), "one head"); Assert.Equal(0, CoinDamage("Farigiraf", "double-hit", false, false), "none");
        });
        Row("B3a-061", "fury-attack", "flip 3 coins; 10 damage for each heads", () =>
        {
            Assert.Equal(30, CoinDamage("B3a-061", "fury-attack", true, true, true), "three heads"); Assert.Equal(10, CoinDamage("B3a-061", "fury-attack", false, true, false), "one head"); Assert.Equal(0, CoinDamage("B3a-061", "fury-attack", false, false, false), "none");
        });
        Row("B3a-064", "acrobatics", "10 damage; flip 2 coins, 20 more for each heads", () =>
        {
            Assert.Equal(50, CoinDamage("B3a-064", "acrobatics", true, true), "two heads"); Assert.Equal(30, CoinDamage("B3a-064", "acrobatics", true, false), "one head"); Assert.Equal(10, CoinDamage("B3a-064", "acrobatics", false, false), "none");
        });
        Row("B3a-065", "claw", "flip a coin; tails does nothing, heads 40 damage", () =>
        {
            Assert.Equal(40, CoinDamage("B3a-065", "claw", true), "heads"); Assert.Equal(0, CoinDamage("B3a-065", "claw", false), "tails: nothing");
        });
        Row("B3a-063", "brave-bird", "100 damage; this Pokemon also does 20 damage to itself", () =>
        {
            var d = new Duel("B3a-063", Pay("B3a-063", "brave-bird")).Attack("brave-bird"); Assert.Equal(100, d.Foe.Damage, "the Defending Pokemon"); Assert.Equal(20, d.Me.Damage, "itself");
        });
        Row("B3a-067", "nosedive", "80 damage; this Pokemon also does 20 damage to itself", () =>
        {
            var d = new Duel("B3a-067", Pay("B3a-067", "nosedive")).Attack("nosedive"); Assert.Equal(80, d.Foe.Damage, "the Defending Pokemon"); Assert.Equal(20, d.Me.Damage, "itself");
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
        Row("B3a-052", "fly", "flip a coin: tails does nothing; heads 50 damage and, during the opponent's next turn, all damage from attacks done to this Pokemon is prevented", () =>
        {
            Assert.Equal(0, new Duel("B3a-052", Pay("B3a-052", "fly"), false).Attack("fly").Foe.Damage, "tails: nothing");
            int OpponentPoints(bool fly)
            {
                var d = new Duel("B3a-052", Pay("B3a-052", "fly"), true);
                Real(d.W, "p2", KeyOf("Celesteela"), "active", Pay("Celesteela", "moombahton")); d.W.Rng.Coins.Enqueue(true); d.W.Engine.RebaselineInvariants();
                if (fly) { d.W.Engine.Act(new AttackAction("p1", "fly")); d.Settle(); } else d.W.Engine.Act(new EndTurnAction("p1"));
                d.W.S.Phase = TurnPhase.Action;
                d.W.Engine.Act(new AttackAction("p2", "moombahton")); d.Settle(); // 100 damage Knocks Altaria Out (100 HP) unless prevented
                return d.W.P2.Points;
            }
            Assert.Equal(1, OpponentPoints(false), "control: Moombahton Knocks it Out"); Assert.Equal(0, OpponentPoints(true), "after a heads Fly: the damage is prevented");
            Assert.Equal(50, new Duel("B3a-052", Pay("B3a-052", "fly"), true).Attack("fly").Foe.Damage, "heads: 50 damage");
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

        Row("B3a-040", "jeweled-gift", "attach a random Energy (of the eight types) from the Energy Zone to 1 of your Benched Pokemon", () =>
        {
            var d = new Duel("B3a-040", Pay("B3a-040", "jeweled-gift")); var bench = d.W.P1.Bench[0]; int before = bench.AttachedEnergy.Count;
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
            var d = Setup("A3a-013", Of("lightning", 3), 3);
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

            var one = Setup("A3a-013", Of("lightning", 3), 1); // one Benched Pokemon: no choice to make, it gets the one Energy a Pokemon may take
            one.Settle();
            Assert.Equal(1, one.W.P1.Active?.AttachedEnergy.Count(e => e == "lightning") ?? 0, "the Benched Pokemon (now Active) got 1 [L]");
            Assert.Equal(2, one.W.P1.EnergyDiscard.Count(e => e == "lightning"), "and the other two went with the Knockout");
            var two = Setup("A3a-013", Of("lightning", 3), 2); // two Benched Pokemon: exactly one way to give each 1, so no question is asked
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
        Elsewhere("A4-119", "energy-plunder", "Tyranitar Energy Plunder");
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
        Elsewhere("C1-015", "honey-gather", "rental: Honey Gather puts a Sweet Honey");
        Elsewhere("C1-023", "jumping-coach", "two Jumping Coaches add up");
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

        // ---- Round 12: the 23 cards that needed engine work, played in MissingCardEffectTests.
        Row("A3B-056", "bite", "30 damage", Hits("A3B-056", "bite", 30));
        Elsewhere("A2-135", "super-fang", "missing cards: Super Fang halves the remaining HP");
        Elsewhere("A3B-028", "energy-crush", "missing cards: Energy Crush counts every Energy");
        Elsewhere("A3B-056", "veevee-volve", "missing cards: Eevee ex takes a card that evolves from Eevee");
        Elsewhere("A4-082", "life-drain", "missing cards: Life Drain leaves 10 HP");
        Elsewhere("A4a-041", "cliff-crumbler", "missing cards: Cliff Crumbler adds damage");
        Elsewhere("B1-136", "heavy-rocket", "missing cards: Heavy Rocket reveals three cards");
        Elsewhere("B1a-058", "cyberjack", "missing cards: Cyberjack counts the Trainer cards");
        Elsewhere("B2-059", "photon-laser", "missing cards: Photon Laser needs 5");
        Elsewhere("B2-113", "heat-up-crunch", "missing cards: Heat-Up Crunch grows by 30");
        Elsewhere("B2-117", "snapping-trap", "missing cards: Snapping Trap hits the Pokemon that comes in");
        Elsewhere("B2-127", "double-punching-family", "missing cards: Double-Punching Family hits twice");
        Elsewhere("B2a-078", "spending-rush", "missing cards: Spending Rush picks once for each");
        Elsewhere("B2b-044", "energy-crush", "missing cards: Energy Crush counts every Energy");
        Elsewhere("B3-137", "puppy-pile", "missing cards: Puppy Pile counts itself");
        Elsewhere("B3B-010", "puppy-pile", "missing cards: Puppy Pile counts itself");
        Elsewhere("B3B-023", "windup-thunder", "missing cards: Windup Thunder counts");
        Elsewhere("B3B-038", "puppy-pile", "missing cards: Puppy Pile counts itself");
        Elsewhere("B4-054", "crackling-snap", "missing cards: Crackling Snap adds damage");
        Elsewhere("B4-058", "energy-crush", "missing cards: Energy Crush counts every Energy");
        Elsewhere("B4-077", "mischievous-ring", "missing cards: Mischievous Ring shuffles");
        Elsewhere("B4-135", "energy-blender", "missing cards: Energy Blender puts your Energy");
        Elsewhere("B4A-005", "flog", "missing cards: Flog does 60 more on heads");
        Elsewhere("B4A-005", "regal-bloom", "missing cards: Regal Bloom gives 30 HP");
        Elsewhere("P-B-091", "rocket-frenzy", "missing cards: Rocket Frenzy counts");

        // ---- Round 11: the 789 other prints of 2026-12-30 (MissingVariantCards), all played in PrintedTextCardTests.
        Elsewhere("A1a-002", "psychic", "printed text: A1a-002 Exeggutor psychic does");
        Elsewhere("A1a-003", "powerful-bloom", "printed text: A1a-003 Celebi ex powerful-bloom does");
        Elsewhere("A1a-007", "ram", "printed text: A1a-007 Morelull ram does");
        Elsewhere("A1a-008", "flickering-spores", "printed text: A1a-008 Shiinotic flickering-spores does");
        Elsewhere("A1a-010", "stomp", "printed text: A1a-010 Ponyta stomp does");
        Elsewhere("A1a-011", "rising-lunge", "printed text: A1a-011 Rapidash rising-lunge does");
        Elsewhere("A1a-012", "fire-blast", "printed text: A1a-012 Magmar fire-blast does");
        Elsewhere("A1a-013", "combustion", "printed text: A1a-013 Larvesta combustion does");
        Elsewhere("A1a-014", "volcanic-ash", "printed text: A1a-014 Volcarona volcanic-ash does");
        Elsewhere("A1a-017", "leap-out", "printed text: A1a-017 Magikarp leap-out does");
        Elsewhere("A1a-018", "rampaging-whirlpool", "printed text: A1a-018 Gyarados ex rampaging-whirlpool does");
        Elsewhere("A1a-025", "circle-circuit", "printed text: A1a-025 Pikachu circle-circuit does");
        Elsewhere("A1a-026", "gigashock", "printed text: A1a-026 Raichu gigashock does");
        Elsewhere("A1a-027", "thunder-spear", "printed text: A1a-027 Electabuzz thunder-spear does");
        Elsewhere("A1a-041", "focus-fist", "printed text: A1a-041 Mankey focus-fist does");
        Elsewhere("A1a-042", "punch", "printed text: A1a-042 Primeape punch does");
        Elsewhere("A1a-043", "light-punch", "printed text: A1a-043 Geodude light-punch does");
        Elsewhere("A1a-044", "lunge-out", "printed text: A1a-044 Graveler lunge-out does");
        Elsewhere("A1a-045", "guard-press", "printed text: A1a-045 Golem guard-press does");
        Elsewhere("A1a-051", "scratch", "printed text: A1a-051 Purrloin scratch does");
        Elsewhere("A1a-052", "slash", "printed text: A1a-052 Liepard slash does");
        Elsewhere("A1a-057", "flap", "printed text: A1a-057 Pidgey flap does");
        Elsewhere("A1a-058", "wing-attack", "printed text: A1a-058 Pidgeotto wing-attack does");
        Elsewhere("A1a-059", "scattering-cyclone", "printed text: A1a-059 Pidgeot ex scattering-cyclone does");
        Elsewhere("A1a-061", "continuous-steps", "printed text: A1a-061 Eevee continuous-steps does");
        Elsewhere("A2-001", "blot", "printed text: A2-001 Oddish blot does");
        Elsewhere("A2-002", "razor-leaf", "printed text: A2-002 Gloom razor-leaf does");
        Elsewhere("A2-003", "leaf-step", "printed text: A2-003 Bellossom leaf-step does");
        Elsewhere("A2-004", "vine-whip", "printed text: A2-004 Tangela vine-whip does");
        Elsewhere("A2-019", "flog", "printed text: A2-019 Carnivine flog does");
        Elsewhere("A2-021", "energy-cutoff", "printed text: A2-021 Mow Rotom energy-cutoff does");
        Elsewhere("A2-023", "stoke", "printed text: A2-023 Magmar stoke does");
        Elsewhere("A2-030", "heat-breath", "printed text: A2-030 Heat Rotom heat-breath does");
        Elsewhere("A2-035", "nap", "printed text: A2-035 Piplup nap does");
        Elsewhere("A2-038", "water-gun", "printed text: A2-038 Buizel water-gun does");
        Elsewhere("A2-039", "jet-screw", "printed text: A2-039 Floatzel jet-screw does");
        Elsewhere("A2-047", "wave-splash", "printed text: A2-047 Wash Rotom wave-splash does");
        Elsewhere("A2-048", "blizzard", "printed text: A2-048 Frost Rotom blizzard does");
        Elsewhere("A2-049", "slash", "printed text: A2-049 Palkia ex slash does");
        Elsewhere("A2-049", "dimensional-storm", "printed text: A2-049 Palkia ex dimensional-storm does");
        Elsewhere("A2-054", "big-explosion", "printed text: A2-054 Voltorb big-explosion does");
        Elsewhere("A2-055", "rolling-attack", "printed text: A2-055 Electrode rolling-attack does");
        Elsewhere("A2-058", "hide", "printed text: A2-058 Shinx hide does");
        Elsewhere("A2-059", "electric-claws", "printed text: A2-059 Luxio electric-claws does");
        Elsewhere("A2-060", "volt-bolt", "printed text: A2-060 Luxray volt-bolt does");
        Elsewhere("A2-062", "assault-laser", "printed text: A2-062 Rotom assault-laser does");
        Elsewhere("A2-066", "mumble", "printed text: A2-066 Misdreavus mumble does");
        Elsewhere("A2-067", "magical-delusion", "printed text: A2-067 Mismagius ex magical-delusion does");
        Elsewhere("A2-068", "teleport", "printed text: A2-068 Ralts teleport does");
        Elsewhere("A2-069", "slap", "printed text: A2-069 Kirlia slap does");
        Elsewhere("A2-080", "horn-attack", "printed text: A2-080 Rhyhorn horn-attack does");
        Elsewhere("A2-081", "wrack-down", "printed text: A2-081 Rhydon wrack-down does");
        Elsewhere("A2-109", "dark-void", "printed text: A2-109 Darkrai dark-void does");
        Elsewhere("A2-120", "steel-tackle", "printed text: A2-120 Heatran steel-tackle does");
        Elsewhere("A2-124", "tongue-slap", "printed text: A2-124 Lickitung tongue-slap does");
        Elsewhere("A2-126", "quick-attack", "printed text: A2-126 Eevee quick-attack does");
        Elsewhere("A2-127", "beam", "printed text: A2-127 Porygon beam does");
        Elsewhere("A2-128", "sharpen", "printed text: A2-128 Porygon2 sharpen does");
        Elsewhere("A2-129", "buggy-beam", "printed text: A2-129 Porygon-Z buggy-beam does");
        Elsewhere("A2-136", "rolling-tackle", "printed text: A2-136 Bibarel rolling-tackle does");
        Elsewhere("A2-137", "splash", "printed text: A2-137 Buneary splash does");
        Elsewhere("A2-138", "jump-kick", "printed text: A2-138 Lopunny jump-kick does");
        Elsewhere("A2-141", "fury-attack", "printed text: A2-141 Chatot fury-attack does");
        Elsewhere("A2-142", "spin-storm", "printed text: A2-142 Fan Rotom spin-storm does");
        Elsewhere("A2a-001", "single-horn-throw", "printed text: A2a-001 Heracross single-horn-throw does");
        Elsewhere("A2a-004", "bug-bite", "printed text: A2a-004 Combee bug-bite does");
        Elsewhere("A2a-005", "reckless-charge", "printed text: A2a-005 Vespiquen reckless-charge does");
        Elsewhere("A2a-014", "water-gun", "printed text: A2a-014 Marill water-gun does");
        Elsewhere("A2a-015", "waterfall", "printed text: A2a-015 Azumarill waterfall does");
        Elsewhere("A2a-016", "mud-slap", "printed text: A2a-016 Barboach mud-slap does");
        Elsewhere("A2a-017", "thrash", "printed text: A2a-017 Whiscash thrash does");
        Elsewhere("A2a-023", "zone-smash", "printed text: A2a-023 Origin Forme Palkia zone-smash does");
        Elsewhere("A2a-025", "spark", "printed text: A2a-025 Pikachu spark does");
        Elsewhere("A2a-026", "spark", "printed text: A2a-026 Raichu spark does");
        Elsewhere("A2a-026", "resilience-link", "printed text: A2a-026 Raichu resilience-link does");
        Elsewhere("A2a-029", "smack", "printed text: A2a-029 Clefairy smack does");
        Elsewhere("A2a-030", "moonblast", "printed text: A2a-030 Clefable moonblast does");
        Elsewhere("A2a-031", "astonish", "printed text: A2a-031 Gastly astonish does");
        Elsewhere("A2a-032", "mumble", "printed text: A2a-032 Haunter mumble does");
        Elsewhere("A2a-033", "hypnoblast", "printed text: A2a-033 Gengar hypnoblast does");
        Elsewhere("A2a-035", "dash-attack", "printed text: A2a-035 Rotom dash-attack does");
        Elsewhere("A2a-035", "speed-link", "printed text: A2a-035 Rotom speed-link does");
        Elsewhere("A2a-036", "fighting-headbutt", "printed text: A2a-036 Sudowoodo fighting-headbutt does");
        Elsewhere("A2a-037", "rollout", "printed text: A2a-037 Phanpy rollout does");
        Elsewhere("A2a-038", "rolling-spin", "printed text: A2a-038 Donphan rolling-spin does");
        Elsewhere("A2a-039", "corkscrew-punch", "printed text: A2a-039 Larvitar corkscrew-punch does");
        Elsewhere("A2a-040", "speed-attack", "printed text: A2a-040 Pupitar speed-attack does");
        Elsewhere("A2a-041", "land-crush", "printed text: A2a-041 Tyranitar land-crush does");
        Elsewhere("A2a-041", "power-link", "printed text: A2a-041 Tyranitar power-link does");
        Elsewhere("A2a-043", "kick", "printed text: A2a-043 Meditite kick does");
        Elsewhere("A2a-044", "kick-shot", "printed text: A2a-044 Medicham kick-shot does");
        Elsewhere("A2a-045", "tackle", "printed text: A2a-045 Gible tackle does");
        Elsewhere("A2a-046", "sharp-scythe", "printed text: A2a-046 Gabite sharp-scythe does");
        Elsewhere("A2a-047", "linear-attack", "printed text: A2a-047 Garchomp ex linear-attack does");
        Elsewhere("A2a-047", "dragon-claw", "printed text: A2a-047 Garchomp ex dragon-claw does");
        Elsewhere("A2a-048", "bite", "printed text: A2a-048 Zubat bite does");
        Elsewhere("A2a-049", "bite", "printed text: A2a-049 Golbat bite does");
        Elsewhere("A2a-053", "tackle", "printed text: A2a-053 Magnemite tackle does");
        Elsewhere("A2a-054", "rolling-attack", "printed text: A2a-054 Magneton rolling-attack does");
        Elsewhere("A2a-055", "power-beam", "printed text: A2a-055 Magnezone power-beam does");
        Elsewhere("A2a-055", "resilience-link", "printed text: A2a-055 Magnezone resilience-link does");
        Elsewhere("A2a-060", "time-mash", "printed text: A2a-060 Origin Forme Dialga time-mash does");
        Elsewhere("A2a-061", "crisis-dive", "printed text: A2a-061 Giratina crisis-dive does");
        Elsewhere("A2a-062", "tail-whap", "printed text: A2a-062 Eevee tail-whap does");
        Elsewhere("A2a-063", "collapse", "printed text: A2a-063 Snorlax collapse does");
        Elsewhere("A2a-071", "ultimate-force", "printed text: A2a-071 Arceus ex ultimate-force does");
        Elsewhere("A2a-071", "fabled-luster", "printed text: A2a-071 Arceus ex fabled-luster does");
        Elsewhere("A2b-001", "multiply", "printed text: A2b-001 Weedle multiply does");
        Elsewhere("A2b-002", "string-shot", "printed text: A2b-002 Kakuna string-shot does");
        Elsewhere("A2b-003", "crushing-spear", "printed text: A2b-003 Beedrill ex crushing-spear does");
        Elsewhere("A2b-004", "guillotine-rush", "printed text: A2b-004 Pinsir guillotine-rush does");
        Elsewhere("A2b-005", "cry-for-help", "printed text: A2b-005 Sprigatito cry-for-help does");
        Elsewhere("A2b-006", "slash", "printed text: A2b-006 Floragato slash does");
        Elsewhere("A2b-007", "fighting-claws", "printed text: A2b-007 Meowscarada fighting-claws does");
        Elsewhere("A2b-008", "combustion", "printed text: A2b-008 Charmander combustion does");
        Elsewhere("A2b-009", "combustion", "printed text: A2b-009 Charmeleon combustion does");
        Elsewhere("A2b-010", "stoke", "printed text: A2b-010 Charizard ex stoke does");
        Elsewhere("A2b-010", "steam-artillery", "printed text: A2b-010 Charizard ex steam-artillery does");
        Elsewhere("A2b-011", "flare", "printed text: A2b-011 Magmar flare does");
        Elsewhere("A2b-013", "blaze-tackle", "printed text: A2b-013 Paldean Tauros blaze-tackle does");
        Elsewhere("A2b-014", "rain-splash", "printed text: A2b-014 Tentacool rain-splash does");
        Elsewhere("A2b-015", "wave-splash", "printed text: A2b-015 Tentacruel wave-splash does");
        Elsewhere("A2b-016", "water-gun", "printed text: A2b-016 Buizel water-gun does");
        Elsewhere("A2b-017", "water-arrow", "printed text: A2b-017 Floatzel water-arrow does");
        Elsewhere("A2b-023", "lightning-ball", "printed text: A2b-023 Voltorb lightning-ball does");
        Elsewhere("A2b-024", "tumbling-attack", "printed text: A2b-024 Electrode tumbling-attack does");
        Elsewhere("A2b-025", "plasma", "printed text: A2b-025 Pachirisu plasma does");
        Elsewhere("A2b-026", "punch", "printed text: A2b-026 Pawmi punch does");
        Elsewhere("A2b-027", "punch", "printed text: A2b-027 Pawmo punch does");
        Elsewhere("A2b-028", "electric-punch", "printed text: A2b-028 Pawmot electric-punch does");
        Elsewhere("A2b-028", "counterattack", "printed text: A2b-028 Pawmot counterattack does");
        Elsewhere("A2b-029", "psyshot", "printed text: A2b-029 Abra psyshot does");
        Elsewhere("A2b-030", "psyshot", "printed text: A2b-030 Kadabra psyshot does");
        Elsewhere("A2b-031", "psychic-suppression", "printed text: A2b-031 Alakazam psychic-suppression does");
        Elsewhere("A2b-032", "juggling", "printed text: A2b-032 Mr. Mime juggling does");
        Elsewhere("A2b-037", "low-kick", "printed text: A2b-037 Machop low-kick does");
        Elsewhere("A2b-038", "pummel", "printed text: A2b-038 Machoke pummel does");
        Elsewhere("A2b-039", "power-press", "printed text: A2b-039 Machamp power-press does");
        Elsewhere("A2b-040", "kick", "printed text: A2b-040 Hitmonlee kick does");
        Elsewhere("A2b-041", "magnum-punch", "printed text: A2b-041 Hitmonchan magnum-punch does");
        Elsewhere("A2b-043", "aura-sphere", "printed text: A2b-043 Lucario ex aura-sphere does");
        Elsewhere("A2b-044", "double-kick", "printed text: A2b-044 Flamigo double-kick does");
        Elsewhere("A2b-045", "ram", "printed text: A2b-045 Ekans ram does");
        Elsewhere("A2b-046", "venomous-fang", "printed text: A2b-046 Arbok venomous-fang does");
        Elsewhere("A2b-047", "poison-jab", "printed text: A2b-047 Paldean Wooper poison-jab does");
        Elsewhere("A2b-048", "venoshock", "printed text: A2b-048 Paldean Clodsire ex venoshock does");
        Elsewhere("A2b-050", "gnaw", "printed text: A2b-050 Shroodle gnaw does");
        Elsewhere("A2b-051", "bite", "printed text: A2b-051 Grafaiai bite does");
        Elsewhere("A2b-051", "poison-coating", "printed text: A2b-051 Grafaiai poison-coating does");
        Elsewhere("A2b-057", "scintillating-surfing", "printed text: A2b-057 Gholdengo scintillating-surfing does");
        Elsewhere("A2b-058", "tackle", "printed text: A2b-058 Rattata tackle does");
        Elsewhere("A2b-059", "tackle", "printed text: A2b-059 Raticate tackle does");
        Elsewhere("A2b-060", "rollout", "printed text: A2b-060 Jigglypuff rollout does");
        Elsewhere("A2b-061", "gentle-slap", "printed text: A2b-061 Wigglytuff gentle-slap does");
        Elsewhere("A2b-061", "comforting-song", "printed text: A2b-061 Wigglytuff comforting-song does");
        Elsewhere("A2b-062", "rollout", "printed text: A2b-062 Lickitung rollout does");
        Elsewhere("A2b-064", "headbutt", "printed text: A2b-064 Bidoof headbutt does");
        Elsewhere("A2b-065", "carefree-press", "printed text: A2b-065 Bibarel ex carefree-press does");
        Elsewhere("A2b-066", "pound", "printed text: A2b-066 Buneary pound does");
        Elsewhere("A2b-067", "hopping-shot", "printed text: A2b-067 Lopunny hopping-shot does");
        Elsewhere("A3-001", "rolling-tackle", "printed text: A3-001 Exeggcute rolling-tackle does");
        Elsewhere("A3-002", "tropical-hammer", "printed text: A3-002 Alolan Exeggutor tropical-hammer does");
        Elsewhere("A3-003", "quick-attack", "printed text: A3-003 Surskit quick-attack does");
        Elsewhere("A3-004", "bug-buzz", "printed text: A3-004 Masquerain bug-buzz does");
        Elsewhere("A3-007", "hook", "printed text: A3-007 Phantump hook does");
        Elsewhere("A3-008", "claw-slash", "printed text: A3-008 Trevenant claw-slash does");
        Elsewhere("A3-009", "leafage", "printed text: A3-009 Rowlet leafage does");
        Elsewhere("A3-010", "skill-dive", "printed text: A3-010 Rowlet skill-dive does");
        Elsewhere("A3-011", "razor-wing", "printed text: A3-011 Dartrix razor-wing does");
        Elsewhere("A3-012", "pierce-the-pain", "printed text: A3-012 Decidueye ex pierce-the-pain does");
        Elsewhere("A3-012", "razor-leaf", "printed text: A3-012 Decidueye ex razor-leaf does");
        Elsewhere("A3-016", "stampede", "printed text: A3-016 Morelull stampede does");
        Elsewhere("A3-017", "flickering-light", "printed text: A3-017 Shiinotic flickering-light does");
        Elsewhere("A3-023", "anchor-shot", "printed text: A3-023 Dhelmise ex anchor-shot does");
        Elsewhere("A3-025", "combustion", "printed text: A3-025 Growlithe combustion does");
        Elsewhere("A3-026", "fire-mane", "printed text: A3-026 Arcanine fire-mane does");
        Elsewhere("A3-027", "burning-bonemerang", "printed text: A3-027 Alolan Marowak burning-bonemerang does");
        Elsewhere("A3-034", "kindle", "printed text: A3-034 Oricorio kindle does");
        Elsewhere("A3-035", "gnaw", "printed text: A3-035 Salandit gnaw does");
        Elsewhere("A3-036", "heated-poison", "printed text: A3-036 Salazzle heated-poison does");
        Elsewhere("A3-041", "blizzard", "printed text: A3-041 Alolan Ninetales blizzard does");
        Elsewhere("A3-042", "tackle", "printed text: A3-042 Shellder tackle does");
        Elsewhere("A3-043", "guard-press", "printed text: A3-043 Cloyster guard-press does");
        Elsewhere("A3-044", "surf", "printed text: A3-044 Lapras surf does");
        Elsewhere("A3-050", "call-for-family", "printed text: A3-050 Wishiwashi call-for-family does");
        Elsewhere("A3-051", "school-storm", "printed text: A3-051 Wishiwashi ex school-storm does");
        Elsewhere("A3-055", "wave-splash", "printed text: A3-055 Bruxish wave-splash does");
        Elsewhere("A3-057", "tail-smack", "printed text: A3-057 Pikachu tail-smack does");
        Elsewhere("A3-058", "psychic", "printed text: A3-058 Alolan Raichu ex psychic does");
        Elsewhere("A3-059", "knuckle-punch", "printed text: A3-059 Alolan Geodude knuckle-punch does");
        Elsewhere("A3-060", "heavy-impact", "printed text: A3-060 Alolan Graveler heavy-impact does");
        Elsewhere("A3-061", "super-zap-cannon", "printed text: A3-061 Alolan Golem super-zap-cannon does");
        Elsewhere("A3-062", "smash-kick", "printed text: A3-062 Helioptile smash-kick does");
        Elsewhere("A3-063", "rear-kick", "printed text: A3-063 Heliolisk rear-kick does");
        Elsewhere("A3-068", "volt-switch", "printed text: A3-068 Tapu Koko volt-switch does");
        Elsewhere("A3-069", "barrier-shove", "printed text: A3-069 Mr. Mime barrier-shove does");
        Elsewhere("A3-070", "corner", "printed text: A3-070 Sableye corner does");
        Elsewhere("A3-076", "dazzle-dance", "printed text: A3-076 Oricorio dazzle-dance does");
        Elsewhere("A3-077", "spiteful-dance", "printed text: A3-077 Oricorio spiteful-dance does");
        Elsewhere("A3-078", "flap", "printed text: A3-078 Cutiefly flap does");
        Elsewhere("A3-079", "fairy-wind", "printed text: A3-079 Ribombee fairy-wind does");
        Elsewhere("A3-081", "vibration", "printed text: A3-081 Sandygast vibration does");
        Elsewhere("A3-082", "spooky-shot", "printed text: A3-082 Palossand spooky-shot does");
        Elsewhere("A3-083", "shadow-hit", "printed text: A3-083 Mimikyu shadow-hit does");
        Elsewhere("A3-085", "teleport", "printed text: A3-085 Cosmog teleport does");
        Elsewhere("A3-086", "stiffen", "printed text: A3-086 Cosmoem stiffen does");
        Elsewhere("A3-087", "lunar-blast", "printed text: A3-087 Lunala ex lunar-blast does");
        Elsewhere("A3-087", "psychic-connect", "printed text: A3-087 Lunala ex psychic-connect does");
        Elsewhere("A3-089", "beat", "printed text: A3-089 Cubone beat does");
        Elsewhere("A3-091", "push-out", "printed text: A3-091 Hariyama push-out does");
        Elsewhere("A3-101", "blood-fang", "printed text: A3-101 Lycanroc blood-fang does");
        Elsewhere("A3-106", "bite", "printed text: A3-106 Alolan Rattata bite does");
        Elsewhere("A3-107", "scrounge-and-scarf", "printed text: A3-107 Alolan Raticate scrounge-and-scarf does");
        Elsewhere("A3-108", "scratch", "printed text: A3-108 Alolan Meowth scratch does");
        Elsewhere("A3-109", "claw-slash", "printed text: A3-109 Alolan Persian claw-slash does");
        Elsewhere("A3-109", "fur-coat", "printed text: A3-109 Alolan Persian fur-coat does");
        Elsewhere("A3-110", "sludge-toss", "printed text: A3-110 Alolan Grimer sludge-toss does");
        Elsewhere("A3-111", "chemical-panic", "printed text: A3-111 Alolan Muk ex chemical-panic does");
        Elsewhere("A3-115", "pierce", "printed text: A3-115 Mareanie pierce does");
        Elsewhere("A3-116", "spike-cannon", "printed text: A3-116 Toxapex spike-cannon does");
        Elsewhere("A3-118", "iron-head", "printed text: A3-118 Alolan Dugtrio iron-head does");
        Elsewhere("A3-122", "sol-breaker", "printed text: A3-122 Solgaleo ex sol-breaker does");
        Elsewhere("A3-122", "rising-road", "printed text: A3-122 Solgaleo ex rising-road does");
        Elsewhere("A3-128", "rising-lunge", "printed text: A3-128 Tauros rising-lunge does");
        Elsewhere("A3-129", "tackle", "printed text: A3-129 Skitty tackle does");
        Elsewhere("A3-130", "energy-assist", "printed text: A3-130 Delcatty energy-assist does");
        Elsewhere("A3-132", "justified-press", "printed text: A3-132 Hawlucha justified-press does");
        Elsewhere("A3-138", "hammer-in", "printed text: A3-138 Stufful hammer-in does");
        Elsewhere("A3-139", "tantrum", "printed text: A3-139 Bewear tantrum does");
        Elsewhere("A3-140", "primates-trap", "printed text: A3-140 Oranguru primates-trap does");
        Elsewhere("A3B-002", "leaf-blast", "printed text: A3B-002 Leafeon leaf-blast does");
        Elsewhere("A3B-008", "assisting-heater", "printed text: A3B-008 Flareon assisting-heater does");
        Elsewhere("A3B-009", "fire-spin", "printed text: A3B-009 Flareon ex fire-spin does");
        Elsewhere("A3B-009", "combust", "printed text: A3B-009 Flareon ex combust does");
        Elsewhere("A3B-014", "ember", "printed text: A3B-014 Salandit ember does");
        Elsewhere("A3B-015", "combustion", "printed text: A3B-015 Salazzle combustion does");
        Elsewhere("A3B-016", "hyper-whirlpool", "printed text: A3B-016 Vaporeon hyper-whirlpool does");
        Elsewhere("A3B-025", "beginning-bolt", "printed text: A3B-025 Jolteon beginning-bolt does");
        Elsewhere("A3B-026", "jolt", "printed text: A3B-026 Joltik jolt does");
        Elsewhere("A3B-027", "electric-shock", "printed text: A3B-027 Galvantula electric-shock does");
        Elsewhere("A3B-029", "gust", "printed text: A3B-029 Woobat gust does");
        Elsewhere("A3B-030", "psyshot", "printed text: A3B-030 Swoobat psyshot does");
        Elsewhere("A3B-035", "try-to-imitate", "printed text: A3B-035 Mimikyu try-to-imitate does");
        Elsewhere("A3B-038", "mud-shot", "printed text: A3B-038 Barboach mud-shot does");
        Elsewhere("A3B-039", "earthquake", "printed text: A3B-039 Whiscash earthquake does");
        Elsewhere("A3B-040", "kick-shot", "printed text: A3B-040 Mienfoo kick-shot does");
        Elsewhere("A3B-041", "low-kick", "printed text: A3B-041 Mienshao low-kick does");
        Elsewhere("A3B-042", "hard-roll", "printed text: A3B-042 Carbink hard-roll does");
        Elsewhere("A3B-043", "dark-binding", "printed text: A3B-043 Umbreon dark-binding does");
        Elsewhere("A3B-044", "scratch", "printed text: A3B-044 Sableye scratch does");
        Elsewhere("A3B-045", "playful-knockdown", "printed text: A3B-045 Purrloin playful-knockdown does");
        Elsewhere("A3B-046", "slashing-claw", "printed text: A3B-046 Liepard slashing-claw does");
        Elsewhere("A3B-047", "powerful-vise", "printed text: A3B-047 Mawile powerful-vise does");
        Elsewhere("A3B-049", "headbutt", "printed text: A3B-049 Meltan headbutt does");
        Elsewhere("A3B-050", "mega-punch", "printed text: A3B-050 Melmetal mega-punch does");
        Elsewhere("A3B-051", "beat", "printed text: A3B-051 Dratini beat does");
        Elsewhere("A3B-052", "waterfall", "printed text: A3B-052 Dragonair waterfall does");
        Elsewhere("A3B-053", "giga-impact", "printed text: A3B-053 Dragonite ex giga-impact does");
        Elsewhere("A3B-054", "dragon-breath", "printed text: A3B-054 Drampa dragon-breath does");
        Elsewhere("A3B-055", "collect", "printed text: A3B-055 Eevee collect does");
        Elsewhere("A3B-057", "flop-down-punch", "printed text: A3B-057 Snorlax ex flop-down-punch does");
        Elsewhere("A3B-057", "full-mouth-manner", "printed text: A3B-057 Snorlax ex full-mouth-manner does");
        Elsewhere("A3B-060", "tone-deaf", "printed text: A3B-060 Chatot tone-deaf does");
        Elsewhere("A3B-062", "pound", "printed text: A3B-062 Minccino pound does");
        Elsewhere("A3B-063", "slap", "printed text: A3B-063 Cinccino slap does");
        Elsewhere("A4-001", "poison-powder", "printed text: A4-001 Oddish poison-powder does");
        Elsewhere("A4-002", "leaf-step", "printed text: A4-002 Gloom leaf-step does");
        Elsewhere("A4-003", "petal-dance", "printed text: A4-003 Bellossom petal-dance does");
        Elsewhere("A4-004", "sleep-powder", "printed text: A4-004 Tangela sleep-powder does");
        Elsewhere("A4-006", "slash", "printed text: A4-006 Scyther slash does");
        Elsewhere("A4-007", "guillotine", "printed text: A4-007 Pinsir guillotine does");
        Elsewhere("A4-011", "bug-bite", "printed text: A4-011 Ledyba bug-bite does");
        Elsewhere("A4-012", "punch", "printed text: A4-012 Ledian punch does");
        Elsewhere("A4-018", "u-turn", "printed text: A4-018 Yanma u-turn does");
        Elsewhere("A4-019", "bug-buzz", "printed text: A4-019 Yanmega bug-buzz does");
        Elsewhere("A4-021", "triple-slap", "printed text: A4-021 Shuckle ex triple-slap does");
        Elsewhere("A4-021", "solid-shell", "printed text: A4-021 Shuckle ex solid-shell does");
        Elsewhere("A4-022", "single-lunge", "printed text: A4-022 Heracross single-lunge does");
        Elsewhere("A4-025", "live-coal", "printed text: A4-025 Vulpix live-coal does");
        Elsewhere("A4-026", "scorching-breath", "printed text: A4-026 Ninetales scorching-breath does");
        Elsewhere("A4-033", "strong-flare", "printed text: A4-033 Entei strong-flare does");
        Elsewhere("A4-037", "roasting-heat", "printed text: A4-037 Heatmor roasting-heat does");
        Elsewhere("A4-038", "water-gun", "printed text: A4-038 Poliwag water-gun does");
        Elsewhere("A4-039", "wave-splash", "printed text: A4-039 Poliwhirl wave-splash does");
        Elsewhere("A4-041", "hook", "printed text: A4-041 Horsea hook does");
        Elsewhere("A4-042", "razor-fin", "printed text: A4-042 Seadra razor-fin does");
        Elsewhere("A4-043", "stormy-prison", "printed text: A4-043 Kingdra ex stormy-prison does");
        Elsewhere("A4-044", "splashing-dodge", "printed text: A4-044 Magikarp splashing-dodge does");
        Elsewhere("A4-045", "wild-swing", "printed text: A4-045 Gyarados wild-swing does");
        Elsewhere("A4-049", "tackle", "printed text: A4-049 Marill tackle does");
        Elsewhere("A4-050", "tail-smack", "printed text: A4-050 Azumarill tail-smack does");
        Elsewhere("A4-050", "thick-fat", "printed text: A4-050 Azumarill thick-fat does");
        Elsewhere("A4-051", "rain-splash", "printed text: A4-051 Wooper rain-splash does");
        Elsewhere("A4-057", "stumbling-draw", "printed text: A4-057 Delibird stumbling-draw does");
        Elsewhere("A4-058", "dive", "printed text: A4-058 Mantine dive does");
        Elsewhere("A4-059", "cure-stream", "printed text: A4-059 Suicune cure-stream does");
        Elsewhere("A4-064", "lightning-ball", "printed text: A4-064 Chinchou lightning-ball does");
        Elsewhere("A4-065", "flashing-signal", "printed text: A4-065 Lanturn ex flashing-signal does");
        Elsewhere("A4-067", "static-shock", "printed text: A4-067 Mareep static-shock does");
        Elsewhere("A4-068", "zap-kick", "printed text: A4-068 Flaaffy zap-kick does");
        Elsewhere("A4-069", "thunder-punch", "printed text: A4-069 Ampharos thunder-punch does");
        Elsewhere("A4-072", "raging-thunder", "printed text: A4-072 Emolga raging-thunder does");
        Elsewhere("A4-073", "rest", "printed text: A4-073 Slowpoke rest does");
        Elsewhere("A4-076", "attract-smack", "printed text: A4-076 Jynx attract-smack does");
        Elsewhere("A4-078", "charm", "printed text: A4-078 Togepi charm does");
        Elsewhere("A4-079", "speed-dive", "printed text: A4-079 Togetic speed-dive does");
        Elsewhere("A4-080", "magical-shot", "printed text: A4-080 Togekiss magical-shot does");
        Elsewhere("A4-080", "celestial-blessing", "printed text: A4-080 Togekiss celestial-blessing does");
        Elsewhere("A4-081", "peck", "printed text: A4-081 Natu peck does");
        Elsewhere("A4-083", "super-psy-bolt", "printed text: A4-083 Espeon ex super-psy-bolt does");
        Elsewhere("A4-083", "psychic-healing", "printed text: A4-083 Espeon ex psychic-healing does");
        Elsewhere("A4-086", "reply-strongly", "printed text: A4-086 Wobbuffet reply-strongly does");
        Elsewhere("A4-087", "psybeam", "printed text: A4-087 Girafarig psybeam does");
        Elsewhere("A4-092", "headbutt", "printed text: A4-092 Onix headbutt does");
        Elsewhere("A4-093", "rock-throw", "printed text: A4-093 Sudowoodo rock-throw does");
        Elsewhere("A4-096", "mud-slap", "printed text: A4-096 Swinub mud-slap does");
        Elsewhere("A4-097", "headbutt-bounce", "printed text: A4-097 Piloswine headbutt-bounce does");
        Elsewhere("A4-098", "earthquake", "printed text: A4-098 Mamoswine earthquake does");
        Elsewhere("A4-107", "venomous-fang", "printed text: A4-107 Zubat venomous-fang does");
        Elsewhere("A4-108", "venomous-fang", "printed text: A4-108 Golbat venomous-fang does");
        Elsewhere("A4-112", "darkness-fang", "printed text: A4-112 Umbreon ex darkness-fang does");
        Elsewhere("A4-112", "dark-chase", "printed text: A4-112 Umbreon ex dark-chase does");
        Elsewhere("A4-115", "scratch", "printed text: A4-115 Sneasel scratch does");
        Elsewhere("A4-116", "slash", "printed text: A4-116 Weavile slash does");
        Elsewhere("A4-122", "heavy-impact", "printed text: A4-122 Steelix heavy-impact does");
        Elsewhere("A4-124", "steel-wing", "printed text: A4-124 Skarmory ex steel-wing does");
        Elsewhere("A4-125", "bite", "printed text: A4-125 Mawile bite does");
        Elsewhere("A4-129", "glide", "printed text: A4-129 Spearow glide does");
        Elsewhere("A4-130", "peck-bugs", "printed text: A4-130 Fearow peck-bugs does");
        Elsewhere("A4-131", "scrunch", "printed text: A4-131 Chansey scrunch does");
        Elsewhere("A4-133", "cross-cut", "printed text: A4-133 Kangaskhan cross-cut does");
        Elsewhere("A4-134", "find-a-friend", "printed text: A4-134 Eevee find-a-friend does");
        Elsewhere("A4-135", "ram", "printed text: A4-135 Porygon ram does");
        Elsewhere("A4-136", "spinning-attack", "printed text: A4-136 Porygon2 spinning-attack does");
        Elsewhere("A4-136", "buggy-evolution", "printed text: A4-136 Porygon2 buggy-evolution does");
        Elsewhere("A4-137", "slowing-beam", "printed text: A4-137 Porygon-Z slowing-beam does");
        Elsewhere("A4-144", "sudden-flash", "printed text: A4-144 Dunsparce sudden-flash does");
        Elsewhere("A4-149", "elemental-blast", "printed text: A4-149 Lugia ex elemental-blast does");
        Elsewhere("A4-150", "continuous-headbutt", "printed text: A4-150 Bouffalant continuous-headbutt does");
        Elsewhere("A4a-013", "call-for-family", "printed text: A4a-013 Poliwag call-for-family does");
        Elsewhere("A4a-014", "ram", "printed text: A4a-014 Poliwhirl ram does");
        Elsewhere("A4a-015", "poison-sting", "printed text: A4a-015 Tentacool poison-sting does");
        Elsewhere("A4a-016", "stun-poison", "printed text: A4a-016 Tentacruel stun-poison does");
        Elsewhere("A4a-017", "water-gun", "printed text: A4a-017 Slowpoke water-gun does");
        Elsewhere("A4a-019", "dazzle-dance", "printed text: A4a-019 Jynx dazzle-dance does");
        Elsewhere("A4a-027", "electro-ball", "printed text: A4a-027 Eelektrik electro-ball does");
        Elsewhere("A4a-028", "wild-charge", "printed text: A4a-028 Eelektross wild-charge does");
        Elsewhere("A4a-029", "static-shock", "printed text: A4a-029 Stunfisk static-shock does");
        Elsewhere("A4a-032", "will-o-wisp", "printed text: A4a-032 Misdreavus will-o-wisp does");
        Elsewhere("A4a-032", "infiltrating-inspection", "printed text: A4a-032 Misdreavus infiltrating-inspection does");
        Elsewhere("A4a-033", "cursed-prose", "printed text: A4a-033 Mismagius cursed-prose does");
        Elsewhere("A4a-038", "absorb", "printed text: A4a-038 Frillish absorb does");
        Elsewhere("A4a-039", "devour-soul", "printed text: A4a-039 Jellicent devour-soul does");
        Elsewhere("A4a-040", "headbutt", "printed text: A4a-040 Diglett headbutt does");
        Elsewhere("A4a-042", "hydro-knuckle", "printed text: A4a-042 Poliwrath ex hydro-knuckle does");
        Elsewhere("A4a-043", "flail", "printed text: A4a-043 Phanpy flail does");
        Elsewhere("A4a-044", "land-crush", "printed text: A4a-044 Donphan land-crush does");
        Elsewhere("A4a-044", "exoskeleton", "printed text: A4a-044 Donphan exoskeleton does");
        Elsewhere("A4a-045", "take-down", "printed text: A4a-045 Relicanth take-down does");
        Elsewhere("A4a-048", "fateful-fang", "printed text: A4a-048 Seviper fateful-fang does");
        Elsewhere("A4a-049", "ram", "printed text: A4a-049 Zorua ram does");
        Elsewhere("A4a-050", "night-daze", "printed text: A4a-050 Zoroark night-daze does");
        Elsewhere("A4a-050", "illusive-trickery", "printed text: A4a-050 Zoroark illusive-trickery does");
        Elsewhere("A4a-051", "tackle", "printed text: A4a-051 Inkay tackle does");
        Elsewhere("A4a-052", "mental-surge", "printed text: A4a-052 Malamar mental-surge does");
        Elsewhere("A4a-053", "melt", "printed text: A4a-053 Skrelp melt does");
        Elsewhere("A4a-054", "sludge-bomb", "printed text: A4a-054 Dragalge sludge-bomb does");
        Elsewhere("A4a-055", "dragon-arcana", "printed text: A4a-055 Altaria dragon-arcana does");
        Elsewhere("A4a-056", "leek-slam", "printed text: A4a-056 Farfetch'd leek-slam does");
        Elsewhere("A4a-057", "stretch-tongue", "printed text: A4a-057 Lickitung stretch-tongue does");
        Elsewhere("A4a-064", "peck", "printed text: A4a-064 Swablu peck does");
        Elsewhere("A4a-065", "slash", "printed text: A4a-065 Zangoose slash does");
        Elsewhere("A4a-065", "counterattack", "printed text: A4a-065 Zangoose counterattack does");
        Elsewhere("B1-001", "x-scissor", "printed text: B1-001 Pinsir x-scissor does");
        Elsewhere("B1-015", "razor-leaf", "printed text: B1-015 Cottonee razor-leaf does");
        Elsewhere("B1-016", "grass-knot", "printed text: B1-016 Whimsicott ex grass-knot does");
        Elsewhere("B1-021", "razor-leaf", "printed text: B1-021 Skiddo razor-leaf does");
        Elsewhere("B1-022", "double-edge", "printed text: B1-022 Gogoat double-edge does");
        Elsewhere("B1-023", "branch-poke", "printed text: B1-023 Phantump branch-poke does");
        Elsewhere("B1-024", "horn-leech", "printed text: B1-024 Trevenant horn-leech does");
        Elsewhere("B1-028", "dig-claws", "printed text: B1-028 Growlithe dig-claws does");
        Elsewhere("B1-029", "fire-fang", "printed text: B1-029 Arcanine fire-fang does");
        Elsewhere("B1-030", "combustion", "printed text: B1-030 Ponyta combustion does");
        Elsewhere("B1-031", "sprinting-flare", "printed text: B1-031 Rapidash ex sprinting-flare does");
        Elsewhere("B1-032", "blessed-burn", "printed text: B1-032 Ho-Oh blessed-burn does");
        Elsewhere("B1-035", "blaze-kick", "printed text: B1-035 Blaziken blaze-kick does");
        Elsewhere("B1-044", "tongue-whip", "printed text: B1-044 Heatmor tongue-whip does");
        Elsewhere("B1-048", "rain-splash", "printed text: B1-048 Psyduck rain-splash does");
        Elsewhere("B1-049", "wave-splash", "printed text: B1-049 Golduck wave-splash does");
        Elsewhere("B1-051", "hammering-tail", "printed text: B1-051 Gyarados hammering-tail does");
        Elsewhere("B1-056", "surf", "printed text: B1-056 Wailmer surf does");
        Elsewhere("B1-057", "whale-pump", "printed text: B1-057 Wailord whale-pump does");
        Elsewhere("B1-071", "water-drip", "printed text: B1-071 Froakie water-drip does");
        Elsewhere("B1-072", "bounce", "printed text: B1-072 Frogadier bounce does");
        Elsewhere("B1-073", "aqua-edge", "printed text: B1-073 Greninja ex aqua-edge does");
        Elsewhere("B1-073", "shifting-stream", "printed text: B1-073 Greninja ex shifting-stream does");
        Elsewhere("B1-085", "lightning-lancer", "printed text: B1-085 Mega Ampharos ex lightning-lancer does");
        Elsewhere("B1-086", "flop", "printed text: B1-086 Shinx flop does");
        Elsewhere("B1-087", "bite", "printed text: B1-087 Luxio bite does");
        Elsewhere("B1-088", "flash-impact", "printed text: B1-088 Luxray flash-impact does");
        Elsewhere("B1-089", "attack-the-wound", "printed text: B1-089 Pachirisu attack-the-wound does");
        Elsewhere("B1-090", "tiny-charge", "printed text: B1-090 Blitzle tiny-charge does");
        Elsewhere("B1-091", "electric-ball", "printed text: B1-091 Zebstrika electric-ball does");
        Elsewhere("B1-092", "attach", "printed text: B1-092 Joltik attach does");
        Elsewhere("B1-093", "electro-ball", "printed text: B1-093 Galvantula electro-ball does");
        Elsewhere("B1-097", "peck", "printed text: B1-097 Natu peck does");
        Elsewhere("B1-098", "zen-headbutt", "printed text: B1-098 Xatu zen-headbutt does");
        Elsewhere("B1-099", "double-spin", "printed text: B1-099 Misdreavus double-spin does");
        Elsewhere("B1-100", "spooky-shot", "printed text: B1-100 Mismagius spooky-shot does");
        Elsewhere("B1-101", "dirty-throw", "printed text: B1-101 Sableye dirty-throw does");
        Elsewhere("B1-103", "ambush", "printed text: B1-103 Duskull ambush does");
        Elsewhere("B1-104", "will-o-wisp", "printed text: B1-104 Dusclops will-o-wisp does");
        Elsewhere("B1-105", "hammer-in", "printed text: B1-105 Dusknoir hammer-in does");
        Elsewhere("B1-105", "fade-into-darkness", "printed text: B1-105 Dusknoir fade-into-darkness does");
        Elsewhere("B1-122", "sand-spray", "printed text: B1-122 Sandshrew sand-spray does");
        Elsewhere("B1-123", "cut", "printed text: B1-123 Sandslash cut does");
        Elsewhere("B1-125", "fight-back", "printed text: B1-125 Sudowoodo fight-back does");
        Elsewhere("B1-126", "lunge-out", "printed text: B1-126 Makuhita lunge-out does");
        Elsewhere("B1-127", "slapping-knockdown", "printed text: B1-127 Hariyama slapping-knockdown does");
        Elsewhere("B1-130", "gnaw", "printed text: B1-130 Sandile gnaw does");
        Elsewhere("B1-131", "bite", "printed text: B1-131 Krokorok bite does");
        Elsewhere("B1-132", "chomp-chomp-bite", "printed text: B1-132 Krookodile chomp-chomp-bite does");
        Elsewhere("B1-135", "stampede", "printed text: B1-135 Golett stampede does");
        Elsewhere("B1-141", "magnum-punch", "printed text: B1-141 Stufful magnum-punch does");
        Elsewhere("B1-142", "heavy-impact", "printed text: B1-142 Bewear heavy-impact does");
        Elsewhere("B1-143", "sand-attack", "printed text: B1-143 Sandygast sand-attack does");
        Elsewhere("B1-144", "life-sucker", "printed text: B1-144 Palossand life-sucker does");
        Elsewhere("B1-154", "shadow-cage", "printed text: B1-154 Darkrai shadow-cage does");
        Elsewhere("B1-159", "razor-fin", "printed text: B1-159 Skrelp razor-fin does");
        Elsewhere("B1-160", "draconic-whip", "printed text: B1-160 Dragalge ex draconic-whip does");
        Elsewhere("B1-160", "poison-point", "printed text: B1-160 Dragalge ex poison-point does");
        Elsewhere("B1-161", "poison-sting", "printed text: B1-161 Mareanie poison-sting does");
        Elsewhere("B1-162", "venoshock", "printed text: B1-162 Toxapex venoshock does");
        Elsewhere("B1-166", "rolling-tackle", "printed text: B1-166 Ferroseed rolling-tackle does");
        Elsewhere("B1-167", "guard-press", "printed text: B1-167 Ferrothorn guard-press does");
        Elsewhere("B1-173", "beam", "printed text: B1-173 Meltan beam does");
        Elsewhere("B1-175", "iron-wings", "printed text: B1-175 Corviknight iron-wings does");
        Elsewhere("B1-176", "giga-claw", "printed text: B1-176 Druddigon giga-claw does");
        Elsewhere("B1-180", "peck", "printed text: B1-180 Pidgey peck does");
        Elsewhere("B1-181", "speed-wing", "printed text: B1-181 Pidgeotto speed-wing does");
        Elsewhere("B1-182", "twister", "printed text: B1-182 Pidgeot twister does");
        Elsewhere("B1-183", "wild-tackle", "printed text: B1-183 Tauros ex wild-tackle does");
        Elsewhere("B1-193", "play-rough", "printed text: B1-193 Skitty play-rough does");
        Elsewhere("B1-197", "do-the-wave", "printed text: B1-197 Altaria do-the-wave does");
        Elsewhere("B1-198", "sleepy-song", "printed text: B1-198 Chatot sleepy-song does");
        Elsewhere("B1-201", "collect", "printed text: B1-201 Lillipup collect does");
        Elsewhere("B1-202", "headbutt-bounce", "printed text: B1-202 Herdier headbutt-bounce does");
        Elsewhere("B1-203", "dangerous-bite", "printed text: B1-203 Stoutland dangerous-bite does");
        Elsewhere("B1-204", "wing-attack", "printed text: B1-204 Rufflet wing-attack does");
        Elsewhere("B1-205", "slash", "printed text: B1-205 Braviary slash does");
        Elsewhere("B1-209", "flap", "printed text: B1-209 Rookidee flap does");
        Elsewhere("B1-210", "drill-peck", "printed text: B1-210 Corvisquire drill-peck does");
        Elsewhere("B1-211", "continuous-tumble", "printed text: B1-211 Wooloo continuous-tumble does");
        Elsewhere("B1-212", "boundless-power", "printed text: B1-212 Dubwool boundless-power does");
        Elsewhere("B1a-001", "tackle", "printed text: B1a-001 Bulbasaur tackle does");
        Elsewhere("B1a-002", "synthesis", "printed text: B1a-002 Ivysaur synthesis does");
        Elsewhere("B1a-003", "poisonous-whip", "printed text: B1a-003 Venusaur poisonous-whip does");
        Elsewhere("B1a-004", "critical-bloom", "printed text: B1a-004 Mega Venusaur ex critical-bloom does");
        Elsewhere("B1a-011", "bite", "printed text: B1a-011 Charmander bite does");
        Elsewhere("B1a-012", "steady-firebreathing", "printed text: B1a-012 Charmeleon steady-firebreathing does");
        Elsewhere("B1a-012", "ignition", "printed text: B1a-012 Charmeleon ignition does");
        Elsewhere("B1a-013", "inferno-onrush", "printed text: B1a-013 Charizard inferno-onrush does");
        Elsewhere("B1a-014", "crimson-dive", "printed text: B1a-014 Mega Charizard Y ex crimson-dive does");
        Elsewhere("B1a-017", "tail-whap", "printed text: B1a-017 Squirtle tail-whap does");
        Elsewhere("B1a-018", "waterfall", "printed text: B1a-018 Wartortle waterfall does");
        Elsewhere("B1a-018", "shell-shield", "printed text: B1a-018 Wartortle shell-shield does");
        Elsewhere("B1a-019", "double-splash", "printed text: B1a-019 Blastoise double-splash does");
        Elsewhere("B1a-020", "triple-bombardment", "printed text: B1a-020 Mega Blastoise ex triple-bombardment does");
        Elsewhere("B1a-021", "surprise-strike", "printed text: B1a-021 Basculin surprise-strike does");
        Elsewhere("B1a-024", "electro-ball", "printed text: B1a-024 Magnemite electro-ball does");
        Elsewhere("B1a-025", "spark", "printed text: B1a-025 Magneton spark does");
        Elsewhere("B1a-026", "mirror-shot", "printed text: B1a-026 Magnezone mirror-shot does");
        Elsewhere("B1a-027", "mach-bolt", "printed text: B1a-027 Emolga mach-bolt does");
        Elsewhere("B1a-028", "thunder-shock", "printed text: B1a-028 Helioptile thunder-shock does");
        Elsewhere("B1a-029", "thunderbolt", "printed text: B1a-029 Heliolisk thunderbolt does");
        Elsewhere("B1a-038", "dig", "printed text: B1a-038 Onix dig does");
        Elsewhere("B1a-039", "strength", "printed text: B1a-039 Makuhita strength does");
        Elsewhere("B1a-040", "megaton-slap-push", "printed text: B1a-040 Hariyama megaton-slap-push does");
        Elsewhere("B1a-042", "rapid-smashers", "printed text: B1a-042 Mega Lopunny ex rapid-smashers does");
        Elsewhere("B1a-043", "chop", "printed text: B1a-043 Mienfoo chop does");
        Elsewhere("B1a-044", "low-sweep", "printed text: B1a-044 Mienshao low-sweep does");
        Elsewhere("B1a-045", "sludge-bomb", "printed text: B1a-045 Grimer sludge-bomb does");
        Elsewhere("B1a-046", "gunk-shot", "printed text: B1a-046 Muk gunk-shot does");
        Elsewhere("B1a-047", "trip-over", "printed text: B1a-047 Purrloin trip-over does");
        Elsewhere("B1a-048", "snatch-and-flee", "printed text: B1a-048 Liepard snatch-and-flee does");
        Elsewhere("B1a-054", "metal-blast", "printed text: B1a-054 Genesect metal-blast does");
        Elsewhere("B1a-056", "stiffen", "printed text: B1a-056 Porygon stiffen does");
        Elsewhere("B1a-057", "speed-attack", "printed text: B1a-057 Porygon2 speed-attack does");
        Elsewhere("B1a-062", "double-kick", "printed text: B1a-062 Buneary double-kick does");
        Elsewhere("B1a-063", "double-kick", "printed text: B1a-063 Lopunny double-kick does");
        Elsewhere("B1a-064", "revenge", "printed text: B1a-064 Bouffalant revenge does");
        Elsewhere("B2-003", "guard-press", "printed text: B2-003 Shuckle guard-press does");
        Elsewhere("B2-014", "ground-beat", "printed text: B2-014 Buzzwole ground-beat does");
        Elsewhere("B2-018", "fiery-bone", "printed text: B2-018 Alolan Marowak fiery-bone does");
        Elsewhere("B2-022", "inspiring-dance", "printed text: B2-022 Oricorio inspiring-dance does");
        Elsewhere("B2-023", "singe", "printed text: B2-023 Blacephalon ex singe does");
        Elsewhere("B2-023", "pop-punk", "printed text: B2-023 Blacephalon ex pop-punk does");
        Elsewhere("B2-024", "flop", "printed text: B2-024 Scorbunny flop does");
        Elsewhere("B2-025", "kick", "printed text: B2-025 Raboot kick does");
        Elsewhere("B2-026", "fireball-shot", "printed text: B2-026 Cinderace fireball-shot does");
        Elsewhere("B2-028", "gnaw", "printed text: B2-028 Alolan Vulpix gnaw does");
        Elsewhere("B2-030", "icy-snow", "printed text: B2-030 Galarian Mr. Mime icy-snow does");
        Elsewhere("B2-050", "thunder-spear", "printed text: B2-050 Alolan Raichu thunder-spear does");
        Elsewhere("B2-050", "surge-surfer", "printed text: B2-050 Alolan Raichu surge-surfer does");
        Elsewhere("B2-051", "heavy-thunder", "printed text: B2-051 Zapdos heavy-thunder does");
        Elsewhere("B2-058", "flop", "printed text: B2-058 Galarian Ponyta flop does");
        Elsewhere("B2-060", "flip-over", "printed text: B2-060 Wobbuffet flip-over does");
        Elsewhere("B2-065", "psy-turbo", "printed text: B2-065 Gardevoir psy-turbo does");
        Elsewhere("B2-066", "fantasia-force", "printed text: B2-066 Mega Gardevoir ex fantasia-force does");
        Elsewhere("B2-073", "claw-slash", "printed text: B2-073 Mimikyu ex claw-slash does");
        Elsewhere("B2-073", "disguise", "printed text: B2-073 Mimikyu ex disguise does");
        Elsewhere("B2-074", "hide", "printed text: B2-074 Sinistea hide does");
        Elsewhere("B2-075", "spooky-shot", "printed text: B2-075 Polteageist spooky-shot does");
        Elsewhere("B2-075", "refreshing-tea", "printed text: B2-075 Polteageist refreshing-tea does");
        Elsewhere("B2-076", "zen-shard", "printed text: B2-076 Indeedee zen-shard does");
        Elsewhere("B2-077", "double-scratch", "printed text: B2-077 Sandshrew double-scratch does");
        Elsewhere("B2-078", "fury-swipes", "printed text: B2-078 Sandslash fury-swipes does");
        Elsewhere("B2-079", "shatter", "printed text: B2-079 Machop shatter does");
        Elsewhere("B2-080", "chop", "printed text: B2-080 Machoke chop does");
        Elsewhere("B2-081", "knocking-hammer", "printed text: B2-081 Machamp knocking-hammer does");
        Elsewhere("B2-082", "headbutt", "printed text: B2-082 Cubone headbutt does");
        Elsewhere("B2-083", "smack", "printed text: B2-083 Meditite smack does");
        Elsewhere("B2-084", "psykick", "printed text: B2-084 Medicham psykick does");
        Elsewhere("B2-088", "headbutt-bounce", "printed text: B2-088 Drilbur headbutt-bounce does");
        Elsewhere("B2-091", "fling", "printed text: B2-091 Passimian fling does");
        Elsewhere("B2-094", "swagger", "printed text: B2-094 Alolan Meowth swagger does");
        Elsewhere("B2-095", "bite", "printed text: B2-095 Alolan Persian bite does");
        Elsewhere("B2-104", "whiny-voice", "printed text: B2-104 Purrloin whiny-voice does");
        Elsewhere("B2-105", "fasten-claws", "printed text: B2-105 Liepard fasten-claws does");
        Elsewhere("B2-109", "breakcore", "printed text: B2-109 Guzzlord breakcore does");
        Elsewhere("B2-112", "cavernous-chomp", "printed text: B2-112 Mawile cavernous-chomp does");
        Elsewhere("B2-114", "slashing-claw", "printed text: B2-114 Excadrill slashing-claw does");
        Elsewhere("B2-115", "tackle", "printed text: B2-115 Ferroseed tackle does");
        Elsewhere("B2-116", "pummel", "printed text: B2-116 Ferrothorn pummel does");
        Elsewhere("B2-124", "feelin-fine", "printed text: B2-124 Meowth feelin-fine does");
        Elsewhere("B2-124", "carefree-steps", "printed text: B2-124 Meowth carefree-steps does");
        Elsewhere("B2-125", "slash", "printed text: B2-125 Persian slash does");
        Elsewhere("B2-126", "steady-punch", "printed text: B2-126 Kangaskhan steady-punch does");
        Elsewhere("B2-131", "aeroblast", "printed text: B2-131 Lugia aeroblast does");
        Elsewhere("B2a-016", "cheerful-singing", "printed text: B2a-016 Fuecoco cheerful-singing does");
        Elsewhere("B2a-019", "punch", "printed text: B2a-019 Charcadet punch does");
        Elsewhere("B2a-020", "armor-cannon", "printed text: B2a-020 Armarouge ex armor-cannon does");
        Elsewhere("B2a-020", "armor", "printed text: B2a-020 Armarouge ex armor does");
        Elsewhere("B2a-038", "random-spark", "printed text: B2a-038 Pawmi random-spark does");
        Elsewhere("B2a-039", "head-bolt", "printed text: B2a-039 Pawmo head-bolt does");
        Elsewhere("B2a-040", "thunder-blast", "printed text: B2a-040 Pawmot thunder-blast does");
        Elsewhere("B2a-045", "lightning-laser", "printed text: B2a-045 Miraidon lightning-laser does");
        Elsewhere("B2a-048", "fighting-sword", "printed text: B2a-048 Ceruledge fighting-sword does");
        Elsewhere("B2a-050", "flop", "printed text: B2a-050 Flittle flop does");
        Elsewhere("B2a-051", "psychic", "printed text: B2a-051 Espathra psychic does");
        Elsewhere("B2a-052", "soul-shot", "printed text: B2a-052 Greavard soul-shot does");
        Elsewhere("B2a-053", "last-respects", "printed text: B2a-053 Houndstone last-respects does");
        Elsewhere("B2a-054", "continuous-coin-toss", "printed text: B2a-054 Gimmighoul continuous-coin-toss does");
        Elsewhere("B2a-055", "fury-swipes", "printed text: B2a-055 Mankey fury-swipes does");
        Elsewhere("B2a-056", "rage", "printed text: B2a-056 Primeape rage does");
        Elsewhere("B2a-058", "rear-kick", "printed text: B2a-058 Paldean Tauros rear-kick does");
        Elsewhere("B2a-063", "rampaging-fang", "printed text: B2a-063 Koraidon rampaging-fang does");
        Elsewhere("B2a-064", "flop", "printed text: B2a-064 Paldean Wooper flop does");
        Elsewhere("B2a-065", "muddy-hammer", "printed text: B2a-065 Paldean Clodsire muddy-hammer does");
        Elsewhere("B2a-069", "scratch", "printed text: B2a-069 Shroodle scratch does");
        Elsewhere("B2a-070", "colorful-attack", "printed text: B2a-070 Grafaiai colorful-attack does");
        Elsewhere("B2a-079", "tackle", "printed text: B2a-079 Lechonk tackle does");
        Elsewhere("B2a-085", "wing-attack", "printed text: B2a-085 Flamigo wing-attack does");
        Elsewhere("B2b-001", "u-turn", "printed text: B2b-001 Scyther u-turn does");
        Elsewhere("B2b-005", "tackle", "printed text: B2b-005 Phantump tackle does");
        Elsewhere("B2b-006", "rumble-stomp", "printed text: B2b-006 Trevenant rumble-stomp does");
        Elsewhere("B2b-007", "flame-tail", "printed text: B2b-007 Charmander flame-tail does");
        Elsewhere("B2b-008", "slash", "printed text: B2b-008 Charmeleon slash does");
        Elsewhere("B2b-008", "ignition", "printed text: B2b-008 Charmeleon ignition does");
        Elsewhere("B2b-009", "raging-blaze", "printed text: B2b-009 Mega Charizard X ex raging-blaze does");
        Elsewhere("B2b-010", "singe", "printed text: B2b-010 Ponyta singe does");
        Elsewhere("B2b-011", "overdrive-smash", "printed text: B2b-011 Rapidash overdrive-smash does");
        Elsewhere("B2b-012", "tail-whap", "printed text: B2b-012 Magmar tail-whap does");
        Elsewhere("B2b-014", "take-down", "printed text: B2b-014 Paldean Tauros take-down does");
        Elsewhere("B2b-015", "headbutt", "printed text: B2b-015 Slowpoke headbutt does");
        Elsewhere("B2b-016", "laundry-go-round", "printed text: B2b-016 Mega Slowbro ex laundry-go-round does");
        Elsewhere("B2b-017", "raging-freeze", "printed text: B2b-017 Lapras raging-freeze does");
        Elsewhere("B2b-018", "water-gun", "printed text: B2b-018 Piplup water-gun does");
        Elsewhere("B2b-022", "static-shock", "printed text: B2b-022 Pikachu static-shock does");
        Elsewhere("B2b-023", "thunder", "printed text: B2b-023 Raichu thunder does");
        Elsewhere("B2b-024", "head-bolt", "printed text: B2b-024 Electabuzz head-bolt does");
        Elsewhere("B2b-025", "incendiary-thunder", "printed text: B2b-025 Electivire incendiary-thunder does");
        Elsewhere("B2b-028", "hypnosis", "printed text: B2b-028 Drowzee hypnosis does");
        Elsewhere("B2b-029", "hypnoblast", "printed text: B2b-029 Hypno hypnoblast does");
        Elsewhere("B2b-030", "miraculous-memory", "printed text: B2b-030 Mew miraculous-memory does");
        Elsewhere("B2b-033", "slight-intrusion", "printed text: B2b-033 Diglett slight-intrusion does");
        Elsewhere("B2b-034", "mud-bomb", "printed text: B2b-034 Dugtrio mud-bomb does");
        Elsewhere("B2b-036", "take-down", "printed text: B2b-036 Hawlucha take-down does");
        Elsewhere("B2b-037", "mumble", "printed text: B2b-037 Gastly mumble does");
        Elsewhere("B2b-038", "spin-turn", "printed text: B2b-038 Haunter spin-turn does");
        Elsewhere("B2b-039", "labyrinth-of-shadows", "printed text: B2b-039 Mega Gengar ex labyrinth-of-shadows does");
        Elsewhere("B2b-040", "dark-slumber", "printed text: B2b-040 Darkrai dark-slumber does");
        Elsewhere("B2b-040", "bad-dreams", "printed text: B2b-040 Darkrai bad-dreams does");
        Elsewhere("B2b-043", "surprise-attack", "printed text: B2b-043 Zorua surprise-attack does");
        Elsewhere("B2b-045", "energizer-wheel", "printed text: B2b-045 Morpeko energizer-wheel does");
        Elsewhere("B2b-048", "thrash-metal", "printed text: B2b-048 Kartana thrash-metal does");
        Elsewhere("B2b-051", "tail-strike", "printed text: B2b-051 Dratini tail-strike does");
        Elsewhere("B2b-052", "skys-blessing", "printed text: B2b-052 Dragonair skys-blessing does");
        Elsewhere("B2b-053", "dragon-wave", "printed text: B2b-053 Dragonite dragon-wave does");
        Elsewhere("B2b-057", "clutch", "printed text: B2b-057 Druddigon clutch does");
        Elsewhere("B2b-058", "stampede", "printed text: B2b-058 Jigglypuff stampede does");
        Elsewhere("B2b-059", "hammer-in", "printed text: B2b-059 Wigglytuff hammer-in does");
        Elsewhere("B2b-061", "spinning-draw", "printed text: B2b-061 Chatot spinning-draw does");
        Elsewhere("B2b-062", "play-rough", "printed text: B2b-062 Minccino play-rough does");
        Elsewhere("B2b-063", "gentle-slap", "printed text: B2b-063 Cinccino gentle-slap does");
        Elsewhere("B3-001", "bind", "printed text: B3-001 Tangela bind does");
        Elsewhere("B3-003", "powerful-friends", "printed text: B3-003 Heracross powerful-friends does");
        Elsewhere("B3-009", "firefighting", "printed text: B3-009 Surskit firefighting does");
        Elsewhere("B3-010", "gust", "printed text: B3-010 Masquerain gust does");
        Elsewhere("B3-014", "bite", "printed text: B3-014 Carnivine bite does");
        Elsewhere("B3-023", "volcanic-kaboom", "printed text: B3-023 Mega Camerupt ex volcanic-kaboom does");
        Elsewhere("B3-031", "steady-firebreathing", "printed text: B3-031 Larvesta steady-firebreathing does");
        Elsewhere("B3-032", "fire-arrow", "printed text: B3-032 Volcarona fire-arrow does");
        Elsewhere("B3-033", "rain-splash", "printed text: B3-033 Poliwag rain-splash does");
        Elsewhere("B3-034", "hit-twice", "printed text: B3-034 Poliwhirl hit-twice does");
        Elsewhere("B3-036", "smash-kick", "printed text: B3-036 Paldean Tauros smash-kick does");
        Elsewhere("B3-037", "wave-splash", "printed text: B3-037 Vaporeon ex wave-splash does");
        Elsewhere("B3-037", "frozen-flow", "printed text: B3-037 Vaporeon ex frozen-flow does");
        Elsewhere("B3-038", "tail-whap", "printed text: B3-038 Wooper tail-whap does");
        Elsewhere("B3-045", "reflect-energy", "printed text: B3-045 Regice reflect-energy does");
        Elsewhere("B3-052", "thunder-shock", "printed text: B3-052 Magnemite thunder-shock does");
        Elsewhere("B3-053", "magnetic-blast", "printed text: B3-053 Magneton magnetic-blast does");
        Elsewhere("B3-055", "single-shot-blast", "printed text: B3-055 Voltorb single-shot-blast does");
        Elsewhere("B3-056", "electroblast", "printed text: B3-056 Electrode electroblast does");
        Elsewhere("B3-057", "razor-fin", "printed text: B3-057 Chinchou razor-fin does");
        Elsewhere("B3-058", "electric-ball", "printed text: B3-058 Lanturn electric-ball does");
        Elsewhere("B3-062", "full-belly-bolt", "printed text: B3-062 Morpeko full-belly-bolt does");
        Elsewhere("B3-063", "smack", "printed text: B3-063 Ralts smack does");
        Elsewhere("B3-064", "double-spin", "printed text: B3-064 Kirlia double-spin does");
        Elsewhere("B3-068", "pester-the-dizzy", "printed text: B3-068 Oricorio pester-the-dizzy does");
        Elsewhere("B3-079", "fighting-fist", "printed text: B3-079 Riolu fighting-fist does");
        Elsewhere("B3-080", "close-combat", "printed text: B3-080 Lucario close-combat does");
        Elsewhere("B3-081", "fighting-pulse", "printed text: B3-081 Mega Lucario ex fighting-pulse does");
        Elsewhere("B3-090", "tackle", "printed text: B3-090 Stufful tackle does");
        Elsewhere("B3-091", "triple-smash", "printed text: B3-091 Bewear triple-smash does");
        Elsewhere("B3-098", "spin-turn", "printed text: B3-098 Zubat spin-turn does");
        Elsewhere("B3-099", "cutting-wind", "printed text: B3-099 Golbat cutting-wind does");
        Elsewhere("B3-101", "gas-bomb", "printed text: B3-101 Koffing gas-bomb does");
        Elsewhere("B3-102", "sludge-bomb", "printed text: B3-102 Weezing sludge-bomb does");
        Elsewhere("B3-104", "poison-jab", "printed text: B3-104 Seviper poison-jab does");
        Elsewhere("B3-105", "ascension", "printed text: B3-105 Zorua ascension does");
        Elsewhere("B3-106", "brutal-bash", "printed text: B3-106 Zoroark ex brutal-bash does");
        Elsewhere("B3-107", "ram", "printed text: B3-107 Foongus ram does");
        Elsewhere("B3-108", "dangerous-spores", "printed text: B3-108 Amoonguss dangerous-spores does");
        Elsewhere("B3-111", "spinning-attack", "printed text: B3-111 Inkay spinning-attack does");
        Elsewhere("B3-112", "evolution-jammer", "printed text: B3-112 Malamar evolution-jammer does");
        Elsewhere("B3-119", "cut-up", "printed text: B3-119 Pawniard cut-up does");
        Elsewhere("B3-120", "night-slash", "printed text: B3-120 Bisharp night-slash does");
        Elsewhere("B3-121", "windup-cannon", "printed text: B3-121 Magearna windup-cannon does");
        Elsewhere("B3-122", "stampede", "printed text: B3-122 Meltan stampede does");
        Elsewhere("B3-123", "overdrive-smash", "printed text: B3-123 Melmetal overdrive-smash does");
        Elsewhere("B3-124", "air-crash", "printed text: B3-124 Corviknight ex air-crash does");
        Elsewhere("B3-127", "bind-wound", "printed text: B3-127 Chansey bind-wound does");
        Elsewhere("B3-129", "jumping-kick", "printed text: B3-129 Eevee jumping-kick does");
        Elsewhere("B3-130", "bop-n-burrow", "printed text: B3-130 Dunsparce bop-n-burrow does");
        Elsewhere("B3-138", "hammer-in", "printed text: B3-138 Herdier hammer-in does");
        Elsewhere("B3-139", "fighting-fangs", "printed text: B3-139 Stoutland fighting-fangs does");
        Elsewhere("B3-142", "fluffy-tail", "printed text: B3-142 Minccino fluffy-tail does");
        Elsewhere("B3-143", "knock-away", "printed text: B3-143 Cinccino knock-away does");
        Elsewhere("B3-145", "pluck", "printed text: B3-145 Rookidee pluck does");
        Elsewhere("B3-146", "joust", "printed text: B3-146 Corvisquire joust does");
        Elsewhere("B3B-001", "hook", "printed text: B3B-001 Caterpie hook does");
        Elsewhere("B3B-001", "quick-growth", "printed text: B3B-001 Caterpie quick-growth does");
        Elsewhere("B3B-002", "ram", "printed text: B3B-002 Metapod ram does");
        Elsewhere("B3B-003", "sunny-wind", "printed text: B3B-003 Butterfree sunny-wind does");
        Elsewhere("B3B-006", "double-spin", "printed text: B3B-006 Petilil double-spin does");
        Elsewhere("B3B-007", "dress-up", "printed text: B3B-007 Hisuian Lilligant dress-up does");
        Elsewhere("B3B-008", "hold-still", "printed text: B3B-008 Vulpix hold-still does");
        Elsewhere("B3B-009", "ember-dance", "printed text: B3B-009 Ninetales ember-dance does");
        Elsewhere("B3B-011", "confusion-wave", "printed text: B3B-011 Psyduck confusion-wave does");
        Elsewhere("B3B-012", "horn-attack", "printed text: B3B-012 Goldeen horn-attack does");
        Elsewhere("B3B-013", "aqua-bullet", "printed text: B3B-013 Seaking aqua-bullet does");
        Elsewhere("B3B-019", "bubble-beam", "printed text: B3B-019 Piplup bubble-beam does");
        Elsewhere("B3B-020", "bundled-pump", "printed text: B3B-020 Iron Bundle bundled-pump does");
        Elsewhere("B3B-021", "electro-ball", "printed text: B3B-021 Pikachu electro-ball does");
        Elsewhere("B3B-022", "mach-bolt", "printed text: B3B-022 Raichu mach-bolt does");
        Elsewhere("B3B-026", "growl", "printed text: B3B-026 Slowpoke growl does");
        Elsewhere("B3B-027", "psybeam", "printed text: B3B-027 Slowbro psybeam does");
        Elsewhere("B3B-031", "glittering-gift", "printed text: B3B-031 Carbink glittering-gift does");
        Elsewhere("B3B-036", "mud-shot", "printed text: B3B-036 Wooper mud-shot does");
        Elsewhere("B3B-039", "sand-spray", "printed text: B3B-039 Sandygast sand-spray does");
        Elsewhere("B3B-040", "ambush", "printed text: B3B-040 Palossand ambush does");
        Elsewhere("B3B-041", "cursed-jewel", "printed text: B3B-041 Mega Sableye ex cursed-jewel does");
        Elsewhere("B3B-046", "venoshock", "printed text: B3B-046 Mareanie venoshock does");
        Elsewhere("B3B-047", "severe-poison", "printed text: B3B-047 Toxapex severe-poison does");
        Elsewhere("B3B-051", "stompy-stomp", "printed text: B3B-051 Jigglypuff stompy-stomp does");
        Elsewhere("B3B-052", "expand", "printed text: B3B-052 Wigglytuff expand does");
        Elsewhere("B3B-053", "gnaw", "printed text: B3B-053 Eevee gnaw does");
        Elsewhere("B3B-055", "mega-punch", "printed text: B3B-055 Snorlax mega-punch does");
        Elsewhere("B3B-055", "massive-body", "printed text: B3B-055 Snorlax massive-body does");
        Elsewhere("B3B-059", "run-around", "printed text: B3B-059 Hisuian Zorua run-around does");
        Elsewhere("B3B-060", "spiteful-illusion", "printed text: B3B-060 Hisuian Zoroark ex spiteful-illusion does");
        Elsewhere("B4-001", "gnaw", "printed text: B4-001 Wurmple gnaw does");
        Elsewhere("B4-004", "cocoon-collector", "printed text: B4-004 Cascoon cocoon-collector does");
        Elsewhere("B4-005", "cutting-wind", "printed text: B4-005 Dustox cutting-wind does");
        Elsewhere("B4-005", "variety-powder", "printed text: B4-005 Dustox variety-powder does");
        Elsewhere("B4-008", "beat", "printed text: B4-008 Kricketot beat does");
        Elsewhere("B4-009", "bug-buzz", "printed text: B4-009 Kricketune bug-buzz does");
        Elsewhere("B4-010", "reckless-charge", "printed text: B4-010 Combee reckless-charge does");
        Elsewhere("B4-011", "chase-order", "printed text: B4-011 Vespiquen ex chase-order does");
        Elsewhere("B4-015", "spinning-attack", "printed text: B4-015 Dhelmise spinning-attack does");
        Elsewhere("B4-016", "prelude", "printed text: B4-016 Pheromosa prelude does");
        Elsewhere("B4-020", "stoke", "printed text: B4-020 Ponyta stoke does");
        Elsewhere("B4-021", "heat-blast", "printed text: B4-021 Rapidash heat-blast does");
        Elsewhere("B4-022", "bursting-tail", "printed text: B4-022 Flareon bursting-tail does");
        Elsewhere("B4-023", "sky-attack", "printed text: B4-023 Moltres sky-attack does");
        Elsewhere("B4-029", "fire-claws", "printed text: B4-029 Heatmor fire-claws does");
        Elsewhere("B4-030", "migraine", "printed text: B4-030 Psyduck migraine does");
        Elsewhere("B4-031", "surf", "printed text: B4-031 Golduck surf does");
        Elsewhere("B4-034", "sharp-fang", "printed text: B4-034 Carvanha sharp-fang does");
        Elsewhere("B4-035", "turbo-shark", "printed text: B4-035 Mega Sharpedo ex turbo-shark does");
        Elsewhere("B4-036", "wave-splash", "printed text: B4-036 Wailmer wave-splash does");
        Elsewhere("B4-048", "bite", "printed text: B4-048 Bruxish bite does");
        Elsewhere("B4-049", "growl", "printed text: B4-049 Pikachu growl does");
        Elsewhere("B4-050", "electro-ball", "printed text: B4-050 Raichu electro-ball does");
        Elsewhere("B4-050", "evoshock", "printed text: B4-050 Raichu evoshock does");
        Elsewhere("B4-051", "static-shock", "printed text: B4-051 Shinx static-shock does");
        Elsewhere("B4-052", "zap-kick", "printed text: B4-052 Luxio zap-kick does");
        Elsewhere("B4-053", "revenge-blast", "printed text: B4-053 Luxray revenge-blast does");
        Elsewhere("B4-056", "tackle", "printed text: B4-056 Tynamo tackle does");
        Elsewhere("B4-057", "headbutt", "printed text: B4-057 Eelektrik headbutt does");
        Elsewhere("B4-060", "jumping-kick", "printed text: B4-060 Helioptile jumping-kick does");
        Elsewhere("B4-061", "electrispark", "printed text: B4-061 Heliolisk electrispark does");
        Elsewhere("B4-064", "mini-metronome", "printed text: B4-064 Clefairy mini-metronome does");
        Elsewhere("B4-065", "hyper-voice", "printed text: B4-065 Clefable hyper-voice does");
        Elsewhere("B4-066", "ram", "printed text: B4-066 Drowzee ram does");
        Elsewhere("B4-067", "psychic", "printed text: B4-067 Hypno psychic does");
        Elsewhere("B4-069", "synchro-dance", "printed text: B4-069 Mr. Mime synchro-dance does");
        Elsewhere("B4-070", "psychic", "printed text: B4-070 Mewtwo psychic does");
        Elsewhere("B4-071", "lead", "printed text: B4-071 Ralts lead does");
        Elsewhere("B4-072", "double-spin", "printed text: B4-072 Kirlia double-spin does");
        Elsewhere("B4-075", "air-cutter", "printed text: B4-075 Woobat air-cutter does");
        Elsewhere("B4-076", "mind-bend", "printed text: B4-076 Swoobat mind-bend does");
        Elsewhere("B4-078", "supernatural-feather", "printed text: B4-078 Oricorio supernatural-feather does");
        Elsewhere("B4-079", "magnum-punch", "printed text: B4-079 Makuhita magnum-punch does");
        Elsewhere("B4-085", "mud-slap", "printed text: B4-085 Drilbur mud-slap does");
        Elsewhere("B4-086", "mud-shot", "printed text: B4-086 Excadrill mud-shot does");
        Elsewhere("B4-091", "gentle-slap", "printed text: B4-091 Grimer gentle-slap does");
        Elsewhere("B4-092", "ambush", "printed text: B4-092 Muk ambush does");
        Elsewhere("B4-100", "enhanced-blade", "printed text: B4-100 Absol enhanced-blade does");
        Elsewhere("B4-103", "shadow-bullet", "printed text: B4-103 Hoopa ex shadow-bullet does");
        Elsewhere("B4-103", "dynamite-punch", "printed text: B4-103 Hoopa ex dynamite-punch does");
        Elsewhere("B4-104", "drill-peck", "printed text: B4-104 Skarmory drill-peck does");
        Elsewhere("B4-105", "play-rough", "printed text: B4-105 Mawile play-rough does");
        Elsewhere("B4-111", "techno-blast", "printed text: B4-111 Genesect techno-blast does");
        Elsewhere("B4-118", "hyper-beam", "printed text: B4-118 Dragonite hyper-beam does");
        Elsewhere("B4-129", "surprise-attack", "printed text: B4-129 Rattata surprise-attack does");
        Elsewhere("B4-130", "speed-attack", "printed text: B4-130 Raticate speed-attack does");
        Elsewhere("B4-130", "treasure-collecting", "printed text: B4-130 Raticate treasure-collecting does");
        Elsewhere("B4-131", "tail-rap", "printed text: B4-131 Eevee tail-rap does");
        Elsewhere("B4-134", "charm", "printed text: B4-134 Skitty charm does");
        Elsewhere("B4-140", "wing-attack", "printed text: B4-140 Ducklett wing-attack does");
        Elsewhere("B4-141", "jet-wing", "printed text: B4-141 Swanna ex jet-wing does");
        Elsewhere("B4-143", "tackle", "printed text: B4-143 Type: Null tackle does");
        Elsewhere("B4-144", "gold-breaker", "printed text: B4-144 Silvally gold-breaker does");
        Elsewhere("B4A-003", "leaf-boomerang", "printed text: B4A-003 Snivy leaf-boomerang does");
        Elsewhere("B4A-004", "leaf-step", "printed text: B4A-004 Servine leaf-step does");
        Elsewhere("B4A-006", "derisive-roasting", "printed text: B4A-006 Team Rocket's Magmar derisive-roasting does");
        Elsewhere("B4A-007", "heat-charged", "printed text: B4A-007 Team Rocket's Moltres ex heat-charged does");
        Elsewhere("B4A-007", "netherwing", "printed text: B4A-007 Team Rocket's Moltres ex netherwing does");
        Elsewhere("B4A-010", "scratch", "printed text: B4A-010 Fennekin scratch does");
        Elsewhere("B4A-011", "psyshot", "printed text: B4A-011 Braixen psyshot does");
        Elsewhere("B4A-012", "psychic", "printed text: B4A-012 Delphox psychic does");
        Elsewhere("B4A-013", "ruthless-whirlpool", "printed text: B4A-013 Team Rocket's Lapras ruthless-whirlpool does");
        Elsewhere("B4A-014", "ice-wing", "printed text: B4A-014 Team Rocket's Articuno ex ice-wing does");
        Elsewhere("B4A-014", "hailstorm", "printed text: B4A-014 Team Rocket's Articuno ex hailstorm does");
        Elsewhere("B4A-017", "bite", "printed text: B4A-017 Hisuian Basculin bite does");
        Elsewhere("B4A-019", "rolling-attack", "printed text: B4A-019 Team Rocket's Voltorb rolling-attack does");
        Elsewhere("B4A-020", "random-spark", "printed text: B4A-020 Team Rocket's Electrode random-spark does");
        Elsewhere("B4A-020", "destiny-burst", "printed text: B4A-020 Team Rocket's Electrode destiny-burst does");
        Elsewhere("B4A-021", "electro-ball", "printed text: B4A-021 Team Rocket's Zapdos ex electro-ball does");
        Elsewhere("B4A-021", "thunderclaw", "printed text: B4A-021 Team Rocket's Zapdos ex thunderclaw does");
        Elsewhere("B4A-022", "double-headbutt", "printed text: B4A-022 Blitzle double-headbutt does");
        Elsewhere("B4A-023", "zap-kick", "printed text: B4A-023 Zebstrika zap-kick does");
        Elsewhere("B4A-024", "poison-jab", "printed text: B4A-024 Team Rocket's Pincurchin poison-jab does");
        Elsewhere("B4A-025", "scavenge", "printed text: B4A-025 Team Rocket's Slowpoke scavenge does");
        Elsewhere("B4A-027", "mumble", "printed text: B4A-027 Team Rocket's Drowzee mumble does");
        Elsewhere("B4A-028", "entrap", "printed text: B4A-028 Team Rocket's Hypno entrap does");
        Elsewhere("B4A-029", "slap-push", "printed text: B4A-029 Team Rocket's Mr. Mime slap-push does");
        Elsewhere("B4A-030", "psychic-explosion", "printed text: B4A-030 Team Rocket's Mewtwo psychic-explosion does");
        Elsewhere("B4A-033", "punch-and-draw", "printed text: B4A-033 Oranguru punch-and-draw does");
        Elsewhere("B4A-034", "tackle", "printed text: B4A-034 Gimmighoul tackle does");
        Elsewhere("B4A-035", "bone-beatdown", "printed text: B4A-035 Cubone bone-beatdown does");
        Elsewhere("B4A-036", "punish", "printed text: B4A-036 Marowak punish does");
        Elsewhere("B4A-038", "darkness-fang", "printed text: B4A-038 Team Rocket's Ekans darkness-fang does");
        Elsewhere("B4A-039", "shadow-seeker", "printed text: B4A-039 Team Rocket's Arbok shadow-seeker does");
        Elsewhere("B4A-040", "sludge", "printed text: B4A-040 Team Rocket's Grimer sludge does");
        Elsewhere("B4A-041", "poison-absorption", "printed text: B4A-041 Team Rocket's Muk poison-absorption does");
        Elsewhere("B4A-042", "reverse-thrust", "printed text: B4A-042 Team Rocket's Koffing reverse-thrust does");
        Elsewhere("B4A-043", "confusion-gas", "printed text: B4A-043 Team Rocket's Weezing ex confusion-gas does");
        Elsewhere("B4A-043", "boiler-smog", "printed text: B4A-043 Team Rocket's Weezing ex boiler-smog does");
        Elsewhere("B4A-044", "group-beatdown", "printed text: B4A-044 Team Rocket's Sneasel group-beatdown does");
        Elsewhere("B4A-046", "rollout", "printed text: B4A-046 Cufant rollout does");
        Elsewhere("B4A-047", "heavy-impact", "printed text: B4A-047 Copperajah heavy-impact does");
        Elsewhere("B4A-052", "take-down", "printed text: B4A-052 Gible take-down does");
        Elsewhere("B4A-053", "linear-attack", "printed text: B4A-053 Gabite linear-attack does");
        Elsewhere("B4A-054", "land-crush", "printed text: B4A-054 Garchomp land-crush does");
        Elsewhere("B4A-054", "mach-stealth", "printed text: B4A-054 Garchomp mach-stealth does");
        Elsewhere("B4A-060", "scratch", "printed text: B4A-060 Team Rocket's Meowth scratch does");
        Elsewhere("B4A-061", "dangerous-rogue", "printed text: B4A-061 Team Rocket's Persian dangerous-rogue does");
        Elsewhere("B4A-065", "headbutt", "printed text: B4A-065 Lechonk headbutt does");
        Elsewhere("P-A-014", "bubble-drain", "printed text: P-A-014 Lapras ex bubble-drain does");
        Elsewhere("P-A-017", "reckless-charge", "printed text: P-A-017 Mankey reckless-charge does");
        Elsewhere("P-A-020", "surprise-attack", "printed text: P-A-020 Haunter surprise-attack does");
        Elsewhere("P-A-022", "sing", "printed text: P-A-022 Jigglypuff sing does");
        Elsewhere("P-A-027", "tackle", "printed text: P-A-027 Snivy tackle does");
        Elsewhere("P-A-030", "growl", "printed text: P-A-030 Eevee growl does");
        Elsewhere("P-A-038", "confuse-ray", "printed text: P-A-038 Misdreavus confuse-ray does");
        Elsewhere("P-A-053", "attack-the-wound", "printed text: P-A-053 Floatzel attack-the-wound does");
        Elsewhere("P-A-056", "poison-sting", "printed text: P-A-056 Ekans poison-sting does");
        Elsewhere("P-A-072", "poison-gas", "printed text: P-A-072 Alolan Grimer poison-gas does");
        Elsewhere("P-A-088", "shed-skin", "printed text: P-A-088 Dragonair shed-skin does");
        Elsewhere("P-A-094", "water-arrow", "printed text: P-A-094 Horsea water-arrow does");
        Elsewhere("P-A-103", "surprise-attack", "printed text: P-A-103 Poliwag surprise-attack does");
        Elsewhere("P-A-111", "quick-attack", "printed text: P-A-111 Pikachu quick-attack does");
        Elsewhere("P-A-112", "volt-tackle", "printed text: P-A-112 Raichu ex volt-tackle does");
        Elsewhere("P-A-114", "hurricane-punch", "printed text: P-A-114 Machamp hurricane-punch does");
        Elsewhere("P-B-002", "surprise-attack", "printed text: P-B-002 Petilil surprise-attack does");
        Elsewhere("P-B-003", "bubble", "printed text: P-B-003 Froakie bubble does");
        Elsewhere("P-B-006", "giant-twister", "printed text: P-B-006 Mega Pidgeot ex giant-twister does");
        Elsewhere("P-B-014", "expert-splasher", "printed text: P-B-014 Magikarp expert-splasher does");
        Elsewhere("P-B-017", "find-a-friend", "printed text: P-B-017 Swablu find-a-friend does");
        Elsewhere("P-B-021", "tail-smash", "printed text: P-B-021 Onix tail-smash does");
        Elsewhere("P-B-022", "aerial-ace", "printed text: P-B-022 Hawlucha aerial-ace does");
        Elsewhere("P-B-028", "draining-kiss", "printed text: P-B-028 Ralts draining-kiss does");
        Elsewhere("P-B-029", "chakra-fist", "printed text: P-B-029 Mega Medicham ex chakra-fist does");
        Elsewhere("P-B-037", "stiffen", "printed text: P-B-037 Frigibax stiffen does");
        Elsewhere("P-B-056", "dynamic-horn", "printed text: P-B-056 Mega Heracross ex dynamic-horn does");
        Elsewhere("P-B-064", "protect", "printed text: P-B-064 Charcadet protect does");
        Elsewhere("P-B-066", "shimmering-slash", "printed text: P-B-066 Ceruledge ex shimmering-slash does");
        Elsewhere("P-B-067", "call-for-family", "printed text: P-B-067 Pawniard call-for-family does");
        Elsewhere("P-B-081", "aqua-jet", "printed text: P-B-081 Carvanha aqua-jet does");
        Elsewhere("P-B-088", "second-strike", "printed text: P-B-088 Team Rocket's Scyther second-strike does");
        Elsewhere("P-B-099", "falling-edge", "printed text: P-B-099 Mega Garchomp ex falling-edge does");
        Elsewhere("SP1-008", "peck", "printed text: SP1-008 Torchic peck does");
        Elsewhere("SP1-012", "peck", "printed text: SP1-012 Piplup peck does");
        Elsewhere("SP1-013", "vine-whip", "printed text: SP1-013 Snivy vine-whip does");
        Elsewhere("SP1-019", "tackle", "printed text: SP1-019 Rowlet tackle does");
        Elsewhere("SP1-022", "branch-poke", "printed text: SP1-022 Grookey branch-poke does");
        Elsewhere("SP1-023", "double-kick", "printed text: SP1-023 Scorbunny double-kick does");
        Elsewhere("SP1-025", "leafage", "printed text: SP1-025 Sprigatito leafage does");
        Elsewhere("SP1-026", "flamethrower", "printed text: SP1-026 Fuecoco flamethrower does");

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
            Assert.Equal("A3a:A3a-015", KeyOf("A3a-015"), "a name only one promoted card has still works");
            Check.Throws<InvalidOperationException>(() => KeyOf("Zeraora")); // C1-047 and A3a-021
            Check.Throws<InvalidOperationException>(() => KeyOf("No Such Card"));
        });

        Test("card behavior: every attack, ability and Trainer of the promoted sets has exactly one entry - a row, or the dedicated test that covers it", () =>
        {
            var names = RegisteredNames;
            var byElement = Entries.ToLookup(e => (Key: KeyOf(e.Card), e.Element)); // once: the lists are long
            foreach (var (key, name, _) in Promoted)
            {
                var def = TestData.All.Get(key);
                foreach (var element in ElementsOf(def))
                {
                    var entries = byElement[(key, element)].ToList();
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
