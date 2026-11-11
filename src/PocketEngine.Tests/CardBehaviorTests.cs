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
    private static string KeyOf(string name) => Promoted.First(c => c.Name == name).Key;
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
        Row("Pawmi", "zap-kick", "20 damage", Hits("Pawmi", "zap-kick", 20));
        Row("Pawmo", "electric-punch", "40 damage", Hits("Pawmo", "electric-punch", 40));
        Row("Pawmot", "mach-bolt", "50 damage", Hits("Pawmot", "mach-bolt", 50));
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

        Row("Zeraora", "thunderbolt", "90 damage, then all its Energy is discarded", () =>
        {
            var d = new Duel("Zeraora", Of("lightning", 3)).Attack("thunderbolt");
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

        Row("Pawmot", "electrocreation", "attaches a [L] Energy from the Energy Zone to the [L] Pokemon in the Active Spot, once a turn", () =>
        {
            var d = new Duel("Pawmot", null); d.W.P1.EnergyTypes.Clear(); d.W.P1.EnergyTypes.Add("lightning");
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
                var pawmi = Real(d.W, "p2", KeyOf("Pawmi"), "active", Pay("Pawmi", "zap-kick")); d.W.Engine.RebaselineInvariants();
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
                Real(d.W, "p2", KeyOf("Pawmi"), "active", Pay("Pawmi", "zap-kick")); d.W.Engine.RebaselineInvariants();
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

        Test("card behavior: every attack, ability and Trainer of the promoted sets (C1 and Round 3) has exactly one entry - a row, or the dedicated test that covers it", () =>
        {
            var names = RegisteredNames;
            foreach (var (key, name, _) in Promoted)
            {
                var def = TestData.All.Get(key);
                foreach (var element in ElementsOf(def))
                {
                    var entries = Entries.Where(e => e.Card == name && e.Element == element).ToList();
                    Assert.Equal(1, entries.Count, $"{name} / {element}: needs exactly one entry in CardBehaviorTests");
                    if (entries[0].Test is { } fragment)
                        Assert.True(names.Any(n => n.Contains(fragment, StringComparison.OrdinalIgnoreCase)), $"{name} / {element}: no registered test has \"{fragment}\" in its name");
                }
            }
            var known = Promoted.ToDictionary(c => c.Name, c => ElementsOf(TestData.All.Get(c.Key)).ToHashSet());
            foreach (var e in Entries)
                Assert.True(known.TryGetValue(e.Card, out var set) && set.Contains(e.Element), $"{e.Card} / {e.Element}: not an element of a promoted card (a stale or misspelt entry)");
        });
    }
}
