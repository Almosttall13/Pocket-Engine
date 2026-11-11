using PocketEngine.Actions;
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
    /// <summary>Every promoted set, newest last: the C1 decks and the Round 3 batches.</summary>
    private static IEnumerable<(string Key, string Name, bool Trainer)> Promoted => C1PromotedCardTests.Cards.Concat(Round3PromotedCardTests.Cards);
    /// <summary>Energy that pays for `attack` of `mon` exactly: its own types, and Grass for each Colorless.</summary>
    private static string[] Pay(string mon, string attack) => TestData.All.Get(KeyOf(mon)).Pokemon!.Attacks.First(a => a.Id == attack).Cost.Select(t => t == "colorless" ? "grass" : t).ToArray();
    /// <summary>`tool` (a real card) attached to the Active Pokemon of the duel, as if it had been played.</summary>
    private static void AttachTool(Duel d, string tool)
    {
        var t = Real(d.W, "p1", KeyOf(tool), "hand"); d.W.P1.Hand.Remove(t); d.Me.AttachedTools.Add(new CardRef(t.InstanceId, t.DefinitionKey)); d.W.Engine.RebaselineInvariants();
    }
    private static string[] Of(string type, int n = 5) => Enumerable.Repeat(type, n).ToArray();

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

    static CardBehaviorTests()
    {
        // ---- plain damage: the printed number, and nothing else happening to either side
        Row("Tyranitar", "buster-tail", "130 damage", Hits("Tyranitar", "buster-tail", 130));
        Row("Cutiefly", "bug-bite", "20 damage", Hits("Cutiefly", "bug-bite", 20));
        Row("Ribombee", "bug-buzz", "40 damage", Hits("Ribombee", "bug-buzz", 40));
        Row("Raboot", "headbutt", "30 damage", Hits("Raboot", "headbutt", 30));
        Row("Froakie", "pound", "20 damage", Hits("Froakie", "pound", 20));
        Row("Frogadier", "wave-splash", "30 damage", Hits("Frogadier", "wave-splash", 30));
        Row("Pikachu ex", "pika-punch", "30 damage", Hits("Pikachu ex", "pika-punch", 30));
        Row("C1-048", "zap-kick", "20 damage", Hits("C1-048", "zap-kick", 20));
        Row("C1-049", "electric-punch", "40 damage", Hits("C1-049", "electric-punch", 40));
        Row("C1-050", "mach-bolt", "50 damage", Hits("C1-050", "mach-bolt", 50));
        Row("Mew ex", "psyburn", "60 damage", Hits("Mew ex", "psyburn", 60));
        Row("Marill", "rollout", "20 damage", Hits("Marill", "rollout", 20));
        Row("Larvitar", "bite", "20 damage", Hits("Larvitar", "bite", 20));

        // ---- "Rabbit Jumping": 2 coins, damage for each heads (Scorbunny 20, Buneary 20, Lopunny 40, Azumarill 60)
        Row("Scorbunny", "rabbit-jumping", "20 for each of 2 coins that land heads", PerHeads("Scorbunny", "rabbit-jumping", 20));
        Row("Buneary", "rabbit-jumping", "20 for each of 2 coins that land heads", PerHeads("Buneary", "rabbit-jumping", 20));
        Row("Lopunny", "rabbit-jumping", "40 for each of 2 coins that land heads", PerHeads("Lopunny", "rabbit-jumping", 40));
        Row("Azumarill", "rabbit-jumping", "60 for each of 2 coins that land heads", PerHeads("Azumarill", "rabbit-jumping", 60));

        Row("Combee", "call-for-family", "puts 1 random Basic Pokemon from the deck onto the Bench, and no card from the hand", () =>
        {
            var d = new Duel("Combee", Pay("Combee", "call-for-family"));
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

        Row("Deoxys", "psycho-boost", "100 damage; on your next turn the same attack does 50 less", () =>
        {
            var d = new Duel("Deoxys", Pay("Deoxys", "psycho-boost")).Attack("psycho-boost");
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
        Row("Baltoy", "spinning-attack", "30 damage", Hits("Baltoy", "spinning-attack", 30));
        Row("Claydol", "power-beam", "50 damage", Hits("Claydol", "power-beam", 50));

        Row("Claydol", "heal-block", "no Pokemon on either side can be healed while it is in play", () =>
        {
            int After(bool mine, bool theirs)
            {
                var d = new Duel("Marill", Of("psychic", 1), true, false); d.Me.Damage = 50;
                if (mine) Real(d.W, "p1", KeyOf("Claydol"), "bench");
                if (theirs) Real(d.W, "p2", KeyOf("Claydol"), "bench");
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
            var stageNow = ActiveAfter("Claydol", out var stageBefore);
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
            var s2 = Real(d.W, "p1", KeyOf("Luxray"), "deck"); var s1 = Real(d.W, "p1", KeyOf("Claydol"), "deck"); var basic = Real(d.W, "p1", KeyOf("Marill"), "deck");
            var juliana = Real(d.W, "p1", KeyOf("Juliana"), "hand"); d.W.Engine.RebaselineInvariants();
            d.W.Engine.Act(new PlayTrainerAction("p1", juliana.InstanceId)); d.Settle();
            Assert.True(d.W.P1.Hand.Any(c => c.InstanceId == s2.InstanceId), "the Stage 2 Pokemon is in the hand");
            Assert.True(d.W.P1.Deck.Any(c => c.InstanceId == s1.InstanceId) && d.W.P1.Deck.Any(c => c.InstanceId == basic.InstanceId), "the Stage 1 and the Basic stay in the deck");
        });


        // ---- Set Coverage - Round 3, batch 4
        Row("Blitzle", "rear-kick", "40 damage", Hits("Blitzle", "rear-kick", 40));
        Row("Zebstrika", "head-bolt", "70 damage", Hits("Zebstrika", "head-bolt", 70));
        Row("Carvanha", "bite", "20 damage", Hits("Carvanha", "bite", 20));
        Row("Medicham", "high-jump-kick", "50 damage", Hits("Medicham", "high-jump-kick", 50));
        Row("Sandygast", "sandy-shot", "30 damage", Hits("Sandygast", "sandy-shot", 30));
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
        Row("Alolan Diglett", "happened-to-headbutt", "flip a coin; tails does nothing, heads 40 damage", () =>
        {
            Assert.Equal(40, CoinDamage("Alolan Diglett", "happened-to-headbutt", true), "heads");
            Assert.Equal(0, CoinDamage("Alolan Diglett", "happened-to-headbutt", false), "tails: nothing");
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
        Row("Sharpedo", "crunch", "50 damage; on heads a random Energy is discarded from the Defending Pokemon", () =>
        {
            int Left(bool heads)
            {
                var d = new Duel("Sharpedo", Pay("Sharpedo", "crunch"), heads); d.Foe.AttachedEnergy.AddRange(new[] { "grass", "fire" }); d.W.Engine.RebaselineInvariants();
                d.Attack("crunch"); Assert.Equal(50, d.Foe.Damage, "damage");
                return d.Foe.AttachedEnergy.Count;
            }
            Assert.Equal(1, Left(true), "heads: one of the two is discarded");
            Assert.Equal(2, Left(false), "tails: none");
        });
        Row("Palossand", "sand-tomb", "90 damage; during the opponent's next turn the Defending Pokemon can't retreat", () =>
        {
            bool CanRetreat(bool attacked)
            {
                var d = new Duel("Palossand", Pay("Palossand", "sand-tomb")); d.Foe.AttachedEnergy.AddRange(new[] { "grass", "grass", "grass" }); d.W.Engine.RebaselineInvariants();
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
        Row("Petilil", "seed-bomb", "20 damage", Hits("Petilil", "seed-bomb", 20));
        Row("Lilligant", "cut", "60 damage", Hits("Lilligant", "cut", 60));
        Row("Kartana", "thrash-metal", "40 damage", Hits("Kartana", "thrash-metal", 40));
        Row("Mantine", "surf", "50 damage", Hits("Mantine", "surf", 50));
        Row("Emolga", "static-shock", "30 damage", Hits("Emolga", "static-shock", 30));
        Row("Clefairy", "pound", "10 damage", Hits("Clefairy", "pound", 10));
        Row("Clefable", "moon-kick", "60 damage", Hits("Clefable", "moon-kick", 60));
        Row("Phantump", "spooky-shot", "30 damage", Hits("Phantump", "spooky-shot", 30));
        Row("Trevenant", "wrack-down", "70 damage", Hits("Trevenant", "wrack-down", 70));
        Row("Rockruff", "rock-throw", "40 damage", Hits("Rockruff", "rock-throw", 40));
        Row("Sandile", "bite", "20 damage", Hits("Sandile", "bite", 20));
        Row("Krokorok", "light-punch", "40 damage", Hits("Krokorok", "light-punch", 40));
        Row("Ferroseed", "spike-sting", "40 damage", Hits("Ferroseed", "spike-sting", 40));
        Row("Stufful", "ram", "40 damage", Hits("Stufful", "ram", 40));
        Row("Oranguru", "hammer-in", "70 damage", Hits("Oranguru", "hammer-in", 70));
        Row("Tapu Koko ex", "mach-bolt", "90 damage", Hits("Tapu Koko ex", "mach-bolt", 90));
        Row("A3a-021", "lightning-claw", "50 damage", Hits("A3a-021", "lightning-claw", 50));
        Row("Guzzlord ex", "tyrannical-hole", "120 damage", Hits("Guzzlord ex", "tyrannical-hole", 120));
        Row("Ferrothorn", "spinning-attack", "70 damage", Hits("Ferrothorn", "spinning-attack", 70));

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
        Row("Lycanroc ex", "lycanfang", "130 damage; discard a [F] Energy from this Pokemon", () =>
        {
            var d = new Duel("Lycanroc ex", Pay("Lycanroc ex", "lycanfang")).Attack("lycanfang");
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
        Row("Ferrothorn", "steel-spikes", "while Active, when damaged by an attack the Attacking Pokemon takes 20; on the Bench it does nothing", () =>
        {
            int Reflected(bool active)
            {
                var d = new Duel(active ? "Ferrothorn" : "Buzzwole ex", null); if (!active) Real(d.W, "p1", KeyOf("Ferrothorn"), "bench");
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
        Row("Eevee", "tail-whip", "flip a coin; on heads the Defending Pokemon can't attack during the opponent's next turn", () =>
        {
            bool OpponentCanAttack(bool heads)
            {
                var d = new Duel("Eevee", Pay("Eevee", "tail-whip"), heads);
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
        Row("Espeon", "hypnoblast", "40 damage; the Defending Pokemon is now Asleep", () =>
        {
            var d = new Duel("Espeon", Pay("Espeon", "hypnoblast"), false).Attack("hypnoblast"); // (the Checkup coin is tails: it stays asleep)
            Assert.True(d.Foe.StatusConditions.Contains(StatusCondition.Asleep), "Asleep"); Assert.Equal(40, d.Foe.Damage, "damage");
        });
        Row("Umbreon", "confuse-ray", "50 damage; the Defending Pokemon is now Confused", () =>
        {
            var d = new Duel("Umbreon", Pay("Umbreon", "confuse-ray")).Attack("confuse-ray");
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
        Row("Sneasel", "quick-attack", "10 damage; if the coin is heads, 20 more", () =>
        {
            Assert.Equal(30, CoinDamage("Sneasel", "quick-attack", true), "heads"); Assert.Equal(10, CoinDamage("Sneasel", "quick-attack", false), "tails");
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
        Row("Pawniard", "slash", "30 damage", Hits("Pawniard", "slash", 30));
        Row("Bisharp", "dark-cutter", "50 damage", Hits("Bisharp", "dark-cutter", 50));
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
        Row("Kingambit", "overlord-s-blade", "60 damage, and 40 more for each time your Pokemon have been Knocked Out during this game", () =>
        {
            int Dmg(int knockedOut)
            {
                var d = new Duel("Kingambit", Pay("Kingambit", "overlord-s-blade")); d.W.P1.KnockedOutCount = knockedOut;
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
        Row("Swablu", "fury-attack", "flip 3 coins; 10 damage for each heads", () =>
        {
            Assert.Equal(30, CoinDamage("Swablu", "fury-attack", true, true, true), "three heads"); Assert.Equal(10, CoinDamage("Swablu", "fury-attack", false, true, false), "one head"); Assert.Equal(0, CoinDamage("Swablu", "fury-attack", false, false, false), "none");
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
        Elsewhere("Vespiquen", "honey-rush", "handCount: 50 damage for each Sweet Honey");
        Elsewhere("Ribombee", "honey-gather", "rental: Honey Gather puts a Sweet Honey");
        Elsewhere("Raboot", "jumping-coach", "two Jumping Coaches add up");
        Elsewhere("Pikachu ex", "thundertail", "C1 Pikachu ex Thundertail");
        Elsewhere("Pupitar", "amass", "C1 Pupitar Amass");
        Elsewhere("Mega Tyranitar ex", "crushing-rampage", "C1 Mega Tyranitar ex Crushing Rampage");
        Elsewhere("Eviolite", "play", "Lorelei / Eviolite / Light Ball");
        Elsewhere("Light Ball", "play", "Lorelei / Eviolite / Light Ball");
        Elsewhere("Serena's Choice", "play", "LookAtDeck take: the player is shown the top 3");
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

        Test("card behavior: every attack, ability and Trainer of the promoted sets (C1 and Round 3) has exactly one entry - a row, or the dedicated test that covers it", () =>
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
