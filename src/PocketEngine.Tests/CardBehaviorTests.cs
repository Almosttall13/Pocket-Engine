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
    private static string KeyOf(string name) => C1PromotedCardTests.Cards.First(c => c.Name == name).Key;
    /// <summary>Energy that pays for `attack` of `mon` exactly: its own types, and Grass for each Colorless.</summary>
    private static string[] Pay(string mon, string attack) => TestData.All.Get(KeyOf(mon)).Pokemon!.Attacks.First(a => a.Id == attack).Cost.Select(t => t == "colorless" ? "grass" : t).ToArray();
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

        Test("card behavior: every attack, ability and Trainer of the promoted C1 set has exactly one entry - a row, or the dedicated test that covers it", () =>
        {
            var names = RegisteredNames;
            foreach (var (key, name, _) in C1PromotedCardTests.Cards)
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
            var known = C1PromotedCardTests.Cards.ToDictionary(c => c.Name, c => ElementsOf(TestData.All.Get(c.Key)).ToHashSet());
            foreach (var e in Entries)
                Assert.True(known.TryGetValue(e.Card, out var set) && set.Contains(e.Element), $"{e.Card} / {e.Element}: not an element of a promoted card (a stale or misspelt entry)");
        });
    }
}
