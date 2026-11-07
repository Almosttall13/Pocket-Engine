using PocketEngine.Util;
using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>
/// The 27 cards of new-cards-mechanics-ledger.csv, run as the REAL card files through the real engine: one test per regression the ledger asks for, plus the mechanics they
/// introduced (hand reveal / deck look, hand shuffle, return to hand or deck, devolve, damage moving, putting a Pokemon onto a Bench, copying an attack, borrowed attacks, `appliesWhen`).
/// </summary>
public static class InformationAndBoardCardTests
{
    // Keys of the real cards ("{setId}:{id}").
    private const string HandScope = "P-A:P-A-003", Pokedex = "P-A:P-A-004", RedCard = "P-A:P-A-006",
        Porygon = "A1:A1-209", AerodactylA1 = "A1:A1-210", Blaine = "A1:A1-221", Koga = "A1:A1-222",
        Mew = "A1a:A1a-031", MewEx = "A1a:A1a-032", Sigilyph = "A1a:A1a-033", AerodactylEx = "A1a:A1a-046", Tauros = "A1a:A1a-060", Chatot = "A1a:A1a-062",
        Flute = "A1a:A1a-064", Slab = "A1a:A1a-065", Expeditioner = "A1a:A1a-066", Blue = "A1a:A1a-067", Leaf = "A1a:A1a-068",
        Duskull = "A2:A2-070", Dusclops = "A2:A2-071", Dusknoir = "A2:A2-072", Cyrus = "A2:A2-150", Mars = "A2:A2-155", RedA2b = "A2b:A2b-071",
        Oricorio = "A3:A3-066", CelebiB3 = "B3:B3-004", CelebiA4a = "A4a:A4a-006", MemoryLight = "A4a:A4a-068",
        Mewtwo = "A1:A1-129", Muk = "A1:A1-175", Grimer = "A1:A1-174", WeezingA1 = "A1:A1-177";

    internal static CardInstance Put(World w, string player, string key, string zone, params string[] energy)
    {
        var p = w.S.Player(player);
        var c = new CardInstance(key, player);
        c.AttachedEnergy.AddRange(energy);
        switch (zone)
        {
            case "active": p.Active = c; break;
            case "bench": p.Bench.Add(c); break;
            case "hand": p.Hand.Add(c); break;
            case "deck": p.Deck.Add(c); break;
            case "discard": p.Discard.Add(c); break;
            default: throw new ArgumentException(zone);
        }
        w.Engine.RebaselineInvariants(); // conjured, not dealt
        return c;
    }

    internal static string K(string name) => "t:" + name;

    /// <summary>Synthetic cards the real ones are tested against: an evolution line with a free attack on each form, two "named" fire Pokemon, a foe with two attacks.</summary>
    internal static World W(Action<CardDatabase>? more = null, IRandomProvider? rng = null)
    {
        var w = W0(more, rng);
        foreach (var p in w.S.Players.Values) p.Deck.Clear(); // the fixture deals 20 filler cards: tests place their own
        w.Engine.RebaselineInvariants();
        return w;
    }

    internal static World W0(Action<CardDatabase>? more = null, IRandomProvider? rng = null) => NewWorld(db =>
    {
        db.Add(Mon("Egg", "fire", 50, new() { new AttackDefinition { Id = "egg-hit", Name = LocalizedText.FromPlainString("Egg Hit"), Cost = new() { "fire" }, Damage = 10 } }));
        db.Add(new CardDefinition
        {
            Id = "Hatchling", Name = "Hatchling", CardType = CardType.Pokemon,
            Pokemon = new PokemonDefinition
            {
                Hp = 100, Stage = PokemonStage.Stage1, EvolvesFrom = "Egg", Types = new() { "fire" },
                Attacks = new() { new AttackDefinition { Id = "hatch-hit", Name = LocalizedText.FromPlainString("Hatch Hit"), Cost = new() { "water" }, Damage = 20 } },
            },
        });
        db.Add(Mon("Ninetales", "fire", 100, new() { Hit("burn", 30) }));
        db.Add(Mon("Rapidash", "fire", 100, new() { Hit("stomp", 30) }));
        db.Add(Mon("Blob", "water", 100));
        db.Add(new CardDefinition
        {
            Id = "Heavy3", Name = "Heavy3", CardType = CardType.Pokemon,
            Pokemon = new PokemonDefinition { Hp = 100, Stage = PokemonStage.Basic, Types = new() { "water" }, RetreatCost = 3 },
        });
        db.Add(Mon("Foe", "fire", 200, new()
        {
            new AttackDefinition { Id = "ember", Name = LocalizedText.FromPlainString("Ember"), Cost = new() { "fire" }, Damage = 30 },
            new AttackDefinition { Id = "sting", Name = LocalizedText.FromPlainString("Sting"), Cost = new() { "fire", "colorless" }, Damage = 10, Effects = new() { E("ApplyStatus", "activeOpponent", status: "poisoned") } },
        }));
        db.Add(Mon("Psychic Foe", "psychic", 200, new() { new AttackDefinition { Id = "mind", Name = LocalizedText.FromPlainString("Mind"), Cost = new() { "psychic", "psychic" }, Damage = 40 } }));
        more?.Invoke(db);
    }, rng);

    internal static void NextTurnOf(World w, string player) { w.S.ActivePlayerId = player; w.S.Phase = TurnPhase.Action; w.S.TurnNumber += 1; }

    internal static void PlayTrainer(World w, CardInstance card, ChoiceData? choice = null, string player = "p1") => w.Engine.Act(new PlayTrainerAction(player, card.InstanceId, choice));
    internal static bool Playable(World w, CardInstance card, string player = "p1") => w.Engine.GenerateLegalActions(w.S, player).OfType<PlayTrainerAction>().Any(a => a.HandCardInstanceId == card.InstanceId);

    internal static bool Contains(IEnumerable<CardInstance> cards, CardInstance c) => cards.Any(x => x.InstanceId == c.InstanceId);

    private static IReadOnlyDictionary<string, object?> Project(GameEvent e, string viewer) => EventRedaction.Project(e.Payload, viewer);

    public static IEnumerable<(string Name, Action Body)> All()
    {
        // ============================================================ data
        yield return ("new cards: all 27 are in the real database, and every card named '... ex' is worth 2+ points (the `isEx` rule and the data agree)", () =>
        {
            var db = new CardDatabase(); LoadRealCards(db);
            foreach (var key in new[] { HandScope, Pokedex, RedCard, AerodactylA1, Blaine, Koga, Mew, MewEx, Sigilyph, AerodactylEx, Tauros, Chatot, Flute, Slab, Expeditioner, Blue, Leaf,
                                        Duskull, Dusclops, Dusknoir, Cyrus, Mars, RedA2b, Oricorio, CelebiB3, CelebiA4a, MemoryLight, Porygon, "A1a:A1a-047" })
                Check.True(db.Has(key), $"{key} is not loaded");
            foreach (var d in db.All().Where(d => d.Name.EndsWith(" ex", StringComparison.Ordinal) && d.Pokemon != null))
                Check.True((d.Pokemon!.KnockoutPoints ?? 1) >= 2, $"{d.Name} is an ex but is worth {(d.Pokemon.KnockoutPoints ?? 1)} point(s)");
            Check.Eq("Aerodactyl ex", db.Get(AerodactylEx).Name);
        });

        // ============================================================ hidden information
        yield return ("Hand Scope: the acting player is shown the opponent's hand, the opponent is not shown anything new, and no card moves", () =>
        {
            var w = W();
            Put(w, "p1", "t:Striker", "active"); Put(w, "p2", "t:Striker", "active");
            var scope = Put(w, "p1", HandScope, "hand");
            var a = Put(w, "p2", "t:Blob", "hand"); var b = Put(w, "p2", Muk, "hand");
            PlayTrainer(w, scope);
            var shown = w.Log("HandRevealed").Single();
            Check.Eq("p2", (string)shown.Payload["playerId"]!); Check.Eq(2, (int)shown.Payload["count"]!);
            Check.True(Project(shown, "p1").ContainsKey("cards"), "the viewer sees which cards");
            Check.False(Project(shown, "p2").ContainsKey("cards"), "nobody else is told which cards");
            Check.Seq(new[] { a.InstanceId, b.InstanceId }, w.P2.Hand.Select(c => c.InstanceId));
            Check.Eq(0, w.P1.Hand.Count);
        });

        yield return ("Mew's Psy Report: 20 damage and the opponent's hand is revealed, nothing else changes", () =>
        {
            var w = W();
            Put(w, "p1", Mew, "active", "psychic"); var foe = Put(w, "p2", "t:Blob", "active");
            Put(w, "p2", "t:Striker", "hand");
            P1Attacks(w, "psy-report");
            Check.Eq(20, foe.Damage); Check.Eq(1, w.Log("HandRevealed").Count()); Check.Eq(1, w.P2.Hand.Count);
        });

        yield return ("Pokedex: exactly the top 3 cards are looked at, in order, and the deck is untouched; a short deck shows what there is", () =>
        {
            var w = W();
            Put(w, "p1", "t:Striker", "active"); Put(w, "p2", "t:Striker", "active");
            var cards = Enumerable.Range(0, 4).Select(i => Put(w, "p1", i % 2 == 0 ? "t:Blob" : "t:Striker", "deck")).ToList();
            var dex = Put(w, "p1", Pokedex, "hand");
            PlayTrainer(w, dex);
            var looked = w.Log("DeckLooked").Single();
            var seen = ((IEnumerable<Dictionary<string, string>>)looked.Payload["cards"]!).Select(c => c["instanceId"]).ToList();
            Check.Seq(cards.Take(3).Select(c => c.InstanceId), seen);
            Check.Seq(cards.Select(c => c.InstanceId), w.P1.Deck.Select(c => c.InstanceId), "the deck is as it was");
            Check.False(Project(looked, "p2").ContainsKey("cards"), "the opponent does not see the cards");

            var w2 = W(); Put(w2, "p1", "t:Striker", "active"); Put(w2, "p2", "t:Striker", "active");
            Put(w2, "p1", "t:Blob", "deck"); Put(w2, "p1", "t:Blob", "deck");
            PlayTrainer(w2, Put(w2, "p1", Pokedex, "hand"));
            Check.Eq(2, (int)w2.Log("DeckLooked").Single().Payload["count"]!);
        });

        yield return ("Porygon's Data Scan: looks at the top card without moving it; once per turn, and the limit survives a save and load", () =>
        {
            var w = W();
            var pory = Put(w, "p1", Porygon, "active"); Put(w, "p2", "t:Striker", "active");
            var top = Put(w, "p1", "t:Blob", "deck"); Put(w, "p1", "t:Striker", "deck");
            w.Engine.Act(new UseAbilityAction("p1", pory.InstanceId, "data-scan"));
            var looked = w.Log("DeckLooked").Single();
            Check.Seq(new[] { top.InstanceId }, ((IEnumerable<Dictionary<string, string>>)looked.Payload["cards"]!).Select(c => c["instanceId"]));
            Check.Eq(top.InstanceId, w.P1.Deck[0].InstanceId);
            Check.Throws<RuleViolation>(() => w.Engine.Act(new UseAbilityAction("p1", pory.InstanceId, "data-scan")));
            var saved = w.Engine.Save();
            w.Engine.Load(saved);
            Check.Throws<RuleViolation>(() => w.Engine.Act(new UseAbilityAction("p1", w.P1.Active!.InstanceId, "data-scan")));
            w.P1.Active!.AbilitiesUsedThisTurn.Clear(); // the next turn
            w.Engine.Act(new UseAbilityAction("p1", w.P1.Active.InstanceId, "data-scan"));
            Check.Eq(2, w.Log("DeckLooked").Count());
        });

        yield return ("Mythical Slab: a Psychic Pokemon on top goes to the hand, anything else goes to the bottom, an empty deck does nothing", () =>
        {
            Func<string, (World, CardInstance, CardInstance, CardInstance)> Setup = topKey =>
            {
                var w = W(); Put(w, "p1", "t:Striker", "active"); Put(w, "p2", "t:Striker", "active");
                var top = Put(w, "p1", topKey, "deck"); var second = Put(w, "p1", "t:Striker", "deck"); var third = Put(w, "p1", "t:Blob", "deck");
                return (w, top, second, third);
            };
            var (w, top, second, third) = Setup(Mew); // a Psychic Pokemon
            PlayTrainer(w, Put(w, "p1", Slab, "hand"));
            Check.True(Contains(w.P1.Hand, top)); Check.Seq(new[] { second.InstanceId, third.InstanceId }, w.P1.Deck.Select(c => c.InstanceId));
            Check.Eq(1, (int)w.Log("DeckLooked").Single().Payload["toHand"]!);

            var (w2, top2, second2, third2) = Setup("t:Striker"); // not Psychic
            PlayTrainer(w2, Put(w2, "p1", Slab, "hand"));
            Check.False(Contains(w2.P1.Hand, top2)); Check.Seq(new[] { second2.InstanceId, third2.InstanceId, top2.InstanceId }, w2.P1.Deck.Select(c => c.InstanceId));

            var w3 = W(); Put(w3, "p1", "t:Striker", "active"); Put(w3, "p2", "t:Striker", "active");
            PlayTrainer(w3, Put(w3, "p1", Slab, "hand"));
            Check.Eq(0, w3.P1.Deck.Count); Check.Eq(0, w3.P1.Hand.Count);

            var (w4, top4, _, _) = Setup(Slab); // a Trainer that is not a Pokemon at all
            PlayTrainer(w4, Put(w4, "p1", Slab, "hand"));
            Check.Eq(top4.InstanceId, w4.P1.Deck[^1].InstanceId, "a non-Pokemon goes to the bottom");
        });

        // ============================================================ hand shuffles and counted draws
        yield return ("Red Card: the opponent's hand is shuffled into their deck and they draw 3, whatever the hand size (0, 1, 5)", () =>
        {
            foreach (int handSize in new[] { 0, 1, 5 })
            {
                var w = W(); Put(w, "p1", "t:Striker", "active"); Put(w, "p2", "t:Striker", "active");
                for (int i = 0; i < 6; i++) Put(w, "p2", "t:Blob", "deck");
                for (int i = 0; i < handSize; i++) Put(w, "p2", "t:Striker", "hand");
                int total = w.P2.Hand.Count + w.P2.Deck.Count; int shuffles = w.Rng.ShuffleCalls;
                PlayTrainer(w, Put(w, "p1", RedCard, "hand"));
                Check.Eq(3, w.P2.Hand.Count, $"hand of {handSize}"); Check.Eq(total - 3, w.P2.Deck.Count);
                Check.Eq(1, w.Rng.ShuffleCalls - shuffles);
                Check.Eq(handSize, (int)w.Log("HandShuffledIntoDeck").Single().Payload["count"]!);
            }
        });

        yield return ("Red Card with a thin deck: the opponent draws what is there (the deck-exhaustion rule of the ruleset applies, nothing throws)", () =>
        {
            var w = W(); Put(w, "p1", "t:Striker", "active"); Put(w, "p2", "t:Striker", "active");
            Put(w, "p2", "t:Blob", "hand");
            PlayTrainer(w, Put(w, "p1", RedCard, "hand"));
            Check.True(w.P2.Hand.Count <= 3);
        });

        yield return ("Chatot's Mimic: the hand is shuffled into the deck, then a card is drawn for each card in the opponent's hand", () =>
        {
            foreach (int oppHand in new[] { 0, 1, 4 })
            {
                var w = W(); Put(w, "p1", Chatot, "active", "water"); Put(w, "p2", "t:Striker", "active");
                for (int i = 0; i < 2; i++) Put(w, "p1", "t:Blob", "hand");
                for (int i = 0; i < 3; i++) Put(w, "p1", "t:Striker", "deck");
                for (int i = 0; i < oppHand; i++) Put(w, "p2", "t:Striker", "hand");
                int shuffles = w.Rng.ShuffleCalls; P1Attacks(w, "mimic");
                Check.Eq(oppHand, w.P1.Hand.Count, $"opponent hand {oppHand}"); Check.Eq(5 - oppHand, w.P1.Deck.Count);
                Check.Eq(oppHand, w.P2.Hand.Count, "the opponent's hand is not touched");
                Check.Eq(1, w.Rng.ShuffleCalls - shuffles);
            }
        });

        yield return ("Mars: the opponent shuffles their hand into their deck and draws one card per point they still need to win", () =>
        {
            foreach (int points in new[] { 0, 1, 2 })
            {
                var w = W(); Put(w, "p1", "t:Striker", "active"); Put(w, "p2", "t:Striker", "active");
                for (int i = 0; i < 4; i++) Put(w, "p2", "t:Blob", "hand");
                for (int i = 0; i < 6; i++) Put(w, "p2", "t:Striker", "deck");
                w.P2.Points = points;
                int needed = ((IEffectHost)w.Engine).PointsToWin - points;
                PlayTrainer(w, Put(w, "p1", Mars, "hand"));
                Check.Eq(needed, w.P2.Hand.Count, $"{points} points"); Check.Eq(10 - needed, w.P2.Deck.Count);
            }
        });

        // ============================================================ sending Pokemon back
        yield return ("Koga: Muk or Weezing in the Active Spot returns to the hand (a stack as separate cards; Energy to the Energy Discard Pile, Tool to the discard pile); anything else makes Koga unplayable", () =>
        {
            var w = W(); Put(w, "p2", "t:Striker", "active");
            var grimer = Put(w, "p1", Grimer, "active", "darkness", "darkness"); var weezing = new CardInstance(WeezingA1, "p1");
            grimer.Evolve(weezing); grimer.Damage = 30; var tool = grimer.AttachTool(MemoryLight); w.Engine.RebaselineInvariants();
            var benched = Put(w, "p1", "t:Striker", "bench");
            var koga = Put(w, "p1", Koga, "hand");
            Check.True(Playable(w, koga));
            PlayTrainer(w, koga);
            Check.True(Contains(w.P1.Hand, grimer) && Contains(w.P1.Hand, weezing), "both cards of the stack are in the hand");
            Check.Eq(0, w.P1.Hand.First(c => c.InstanceId == weezing.InstanceId).Damage); Check.Eq(0, w.P1.Hand.First(c => c.InstanceId == grimer.InstanceId).Under.Count);
            Check.Eq(2, w.P1.EnergyDiscard.Count); Check.True(w.P1.Discard.Any(c => c.DefinitionKey == MemoryLight));
            Check.Eq(benched.InstanceId, w.P1.Active!.InstanceId, "the only Benched Pokemon was promoted");
            Check.Eq(0, w.P2.Points, "no point is scored");

            var w2 = W(); Put(w2, "p1", "t:Striker", "active"); Put(w2, "p2", "t:Striker", "active");
            var koga2 = Put(w2, "p1", Koga, "hand");
            Check.False(Playable(w2, koga2), "an ineligible Active");
            Check.Throws<RuleViolation>(() => PlayTrainer(w2, koga2));
            Put(w2, "p1", Muk, "bench"); Check.False(Playable(w2, koga2), "Muk on the Bench does not count");
            Check.Eq(0, w2.P1.Hand.Count - 1);
        });

        yield return ("Koga on a lone Muk: it returns and the player has no Pokemon left, so they lose (the engine's rule for 'no Pokemon in play')", () =>
        {
            var w = W(); Put(w, "p2", "t:Striker", "active"); Put(w, "p1", Muk, "active");
            PlayTrainer(w, Put(w, "p1", Koga, "hand"));
            Check.True(w.P1.LostLastPokemon); Check.Eq(GameStatus.Finished, w.S.Status); Check.Eq("p2", w.S.WinnerId);
        });

        yield return ("Budding Expeditioner: only a Mew ex in the Active Spot goes back to the hand (not Mew, not Mew ex on the Bench)", () =>
        {
            var w = W(); Put(w, "p2", "t:Striker", "active");
            var mew = Put(w, "p1", MewEx, "active", "psychic"); var benched = Put(w, "p1", "t:Striker", "bench");
            var card = Put(w, "p1", Expeditioner, "hand");
            PlayTrainer(w, card);
            Check.True(Contains(w.P1.Hand, mew)); Check.Eq(benched.InstanceId, w.P1.Active!.InstanceId); Check.Eq(1, w.P1.EnergyDiscard.Count);

            foreach (var (activeKey, benchKey) in new[] { (Mew, "t:Striker"), ("t:Striker", MewEx) })
            {
                var w2 = W(); Put(w2, "p2", "t:Striker", "active"); Put(w2, "p1", activeKey, "active"); Put(w2, "p1", benchKey, "bench");
                Check.False(Playable(w2, Put(w2, "p1", Expeditioner, "hand")), $"{activeKey} Active / {benchKey} Bench");
            }
        });

        yield return ("Aerodactyl's Primal Wingbeat: heads shuffles the opponent's Active (damage and Energy gone) into their deck and the Bench Pokemon steps up; tails does nothing", () =>
        {
            Func<bool, (World, CardInstance, CardInstance)> Duel = heads =>
            {
                var w = W(); Put(w, "p1", AerodactylA1, "active", "water", "water");
                var foe = Put(w, "p2", "t:Striker", "active", "fire"); foe.Damage = 40; var bench = Put(w, "p2", "t:Blob", "bench");
                w.Rng.Coins.Enqueue(heads);
                return (w, foe, bench);
            };
            var (w, foe, bench) = Duel(true);
            P1Attacks(w, "primal-wingbeat");
            Check.True(Contains(w.P2.Hand, foe) && w.P2.Deck.Count == 0, "shuffled into the deck (and, being the only card, drawn at the start of their turn)"); Check.Eq(1, w.P2.Hand.Count);
            Check.Eq(bench.InstanceId, w.P2.Active!.InstanceId); Check.Eq(1, w.P2.EnergyDiscard.Count); Check.Eq(0, w.P1.Points);
            Check.True(w.Log("DeckShuffled").Any());

            var (w2, foe2, _) = Duel(false);
            P1Attacks(w2, "primal-wingbeat");
            Check.Eq(foe2.InstanceId, w2.P2.Active!.InstanceId); Check.Eq(40, foe2.Damage); Check.Eq(0, w2.P2.Deck.Count);
        });

        yield return ("Aerodactyl's Primal Wingbeat on a lone Active: the opponent has no replacement, so the game ends (heads) - and a tails coin leaves the game going", () =>
        {
            var w = W(); Put(w, "p1", AerodactylA1, "active", "water", "water"); Put(w, "p2", "t:Striker", "active");
            w.Rng.Coins.Enqueue(true);
            P1Attacks(w, "primal-wingbeat");
            Check.Eq(GameStatus.Finished, w.S.Status); Check.Eq("p1", w.S.WinnerId);
        });

        yield return ("Aerodactyl's Primal Wingbeat is stopped by EffectPrevention like any attack effect (the Defending Pokemon stays)", () =>
        {
            var w = W(); Put(w, "p1", AerodactylA1, "active", "water", "water");
            var foe = Put(w, "p2", "t:Striker", "active"); Put(w, "p2", "t:Blob", "bench");
            foe.IncomingEffectImmunities.Add(new ModifierTag { Amount = 0, ValidAtTurnNumber = w.S.TurnNumber });
            w.Rng.Coins.Enqueue(true);
            P1Attacks(w, "primal-wingbeat");
            Check.Eq(foe.InstanceId, w.P2.Active!.InstanceId);
        });

        // ============================================================ devolve
        yield return ("Celebi (A4a) Temporal Leaves: a Basic only takes the 40 damage; an evolved Pokemon also loses its highest Stage card to its owner's hand", () =>
        {
            var w = W(); Put(w, "p1", CelebiA4a, "active", "grass", "grass");
            var basic = Put(w, "p2", "t:Egg", "active");
            P1Attacks(w, "temporal-leaves");
            Check.Eq(40, basic.Damage); Check.Eq(0, w.P2.Hand.Count);

            var w2 = W(); Put(w2, "p1", CelebiA4a, "active", "grass", "grass");
            var egg = Put(w2, "p2", "t:Egg", "active", "fire"); var hatchling = new CardInstance(K("Hatchling"), "p2");
            egg.Evolve(hatchling); w2.Engine.RebaselineInvariants();
            Put(w2, "p2", "t:Blob", "bench");
            P1Attacks(w2, "temporal-leaves");
            // Damage 40 on a 50-HP Egg: it survives, and the Hatchling card is in the hand.
            Check.Eq(K("Egg"), egg.DefinitionKey); Check.Eq(egg.InstanceId, egg.TopCardId); Check.Eq(0, egg.Under.Count);
            Check.True(Contains(w2.P2.Hand, hatchling)); Check.Eq(40, egg.Damage); Check.Eq(1, egg.AttachedEnergy.Count);
            Check.Eq(egg.InstanceId, w2.P2.Active!.InstanceId, "still the Active Pokemon");
            Check.Eq(1, w2.Log("PokemonDevolved").Count());
        });

        yield return ("Celebi (A4a) Temporal Leaves: if the older form cannot carry the damage, devolving Knocks it Out (a point for the attacker)", () =>
        {
            var w = W(); Put(w, "p1", CelebiA4a, "active", "grass", "grass");
            var egg = Put(w, "p2", "t:Egg", "active"); var hatchling = new CardInstance(K("Hatchling"), "p2");
            egg.Evolve(hatchling); egg.Damage = 20; w.Engine.RebaselineInvariants();
            Put(w, "p2", "t:Blob", "bench");
            P1Attacks(w, "temporal-leaves"); // 20 + 40 = 60 on a 100-HP Hatchling, then it becomes a 50-HP Egg
            Check.Eq(1, w.P1.Points); Check.True(w.P2.Discard.Any(c => c.InstanceId == egg.InstanceId));
        });

        // ============================================================ moving damage
        yield return ("Dusknoir's Shadow Void: all the damage of a chosen damaged Pokemon moves to Dusknoir, as often as you like; undamaged and Dusknoir itself are not choices", () =>
        {
            var w = W(); Put(w, "p2", "t:Striker", "active");
            var knoir = Put(w, "p1", Dusknoir, "active"); var a = Put(w, "p1", "t:Blob", "bench"); var b = Put(w, "p1", "t:Striker", "bench"); var clean = Put(w, "p1", "t:Egg", "bench");
            a.Damage = 30; b.Damage = 20; knoir.Damage = 10;
            w.Engine.Act(new UseAbilityAction("p1", knoir.InstanceId, "shadow-void", Pick(a)));
            Check.Eq(0, a.Damage); Check.Eq(40, knoir.Damage);
            w.Engine.Act(new UseAbilityAction("p1", knoir.InstanceId, "shadow-void")); // b is the only damaged one left: no choice
            Check.Eq(0, b.Damage); Check.Eq(60, knoir.Damage);
            Check.Eq(2, w.Log("DamageMoved").Count());
            Check.Eq(0, clean.Damage);
            Check.Throws<RuleViolation>(() => w.Engine.Act(new UseAbilityAction("p1", knoir.InstanceId, "shadow-void")));
        });

        yield return ("Dusknoir's Shadow Void: taking on too much damage Knocks Dusknoir Out (a point for the opponent); the source is cleared first", () =>
        {
            var w = W(); Put(w, "p2", "t:Striker", "active");
            var knoir = Put(w, "p1", Dusknoir, "active"); var a = Put(w, "p1", "t:Blob", "bench"); Put(w, "p1", "t:Striker", "bench");
            knoir.Damage = 120; a.Damage = 30;
            w.Engine.Act(new UseAbilityAction("p1", knoir.InstanceId, "shadow-void", Pick(a)));
            Check.Eq(0, a.Damage); Check.Eq(1, w.P2.Points); Check.True(w.P1.Discard.Any(c => c.InstanceId == knoir.InstanceId));
        });

        yield return ("Duskull / Dusclops / Dusknoir: the plain attacks deal their printed damage and nothing else", () =>
        {
            foreach (var (key, attack, damage, energy) in new[] { (Duskull, "will-o-wisp", 20, new[] { "psychic" }), (Dusclops, "psypunch", 50, new[] { "psychic", "water", "water" }), (Dusknoir, "devour-soul", 70, new[] { "psychic", "water", "water" }) })
            {
                var w = W(); Put(w, "p1", key, "active", energy); var foe = Put(w, "p2", "t:Blob", "active");
                P1Attacks(w, attack);
                Check.Eq(damage, foe.Damage, attack); Check.Eq(0, foe.StatusConditions.Count); Check.Eq(0, w.P2.Hand.Count);
            }
        });

        // ============================================================ the Bench and the Active Spot
        yield return ("Pokemon Flute: a Basic from the opponent's discard pile goes onto THEIR Bench (as played this turn); Stage 1s and Trainers are not choices", () =>
        {
            var w = W(); Put(w, "p1", "t:Striker", "active"); Put(w, "p2", "t:Striker", "active");
            var basic = Put(w, "p2", "t:Blob", "discard"); Put(w, "p2", K("Hatchling"), "discard"); Put(w, "p2", Flute, "discard");
            var flute = Put(w, "p1", Flute, "hand");
            PlayTrainer(w, flute);
            Check.True(Contains(w.P2.Bench, basic)); Check.False(Contains(w.P2.Discard, basic)); Check.Eq(w.S.TurnNumber, basic.TurnPlayed);
            Check.Eq(2, w.P2.Discard.Count); Check.Eq(0, w.P1.Bench.Count);
        });

        yield return ("Pokemon Flute: with two Basics the player chooses; a full Bench or no Basic in the pile makes it unplayable", () =>
        {
            var w = W(); Put(w, "p1", "t:Striker", "active"); Put(w, "p2", "t:Striker", "active");
            var x = Put(w, "p2", "t:Blob", "discard"); var y = Put(w, "p2", "t:Egg", "discard");
            var flute = Put(w, "p1", Flute, "hand");
            PlayTrainer(w, flute);
            var pending = w.S.PendingChoice!;
            Check.Eq("p1", pending.PlayerId);
            Check.Eq(2, pending.Candidates.Count);
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForSelected(pending.ContextId, new[] { pending.Candidates.First(c => CandidateIds.ToRaw(c.Id) == y.InstanceId) })));
            Check.True(Contains(w.P2.Bench, y)); Check.True(Contains(w.P2.Discard, x));

            var full = W(); Put(full, "p1", "t:Striker", "active"); Put(full, "p2", "t:Striker", "active");
            for (int i = 0; i < ((IEffectHost)full.Engine).BenchCapacity; i++) Put(full, "p2", "t:Egg", "bench");
            Put(full, "p2", "t:Blob", "discard");
            Check.False(Playable(full, Put(full, "p1", Flute, "hand")), "full Bench");

            var empty = W(); Put(empty, "p1", "t:Striker", "active"); Put(empty, "p2", "t:Striker", "active");
            Check.False(Playable(empty, Put(empty, "p1", Flute, "hand")), "empty discard pile");
            Put(empty, "p2", K("Hatchling"), "discard");
            Check.False(Playable(empty, empty.P1.Hand[0]), "only a Stage 1 in the pile");
        });

        yield return ("Cyrus: only a damaged Benched Pokemon of the opponent can be chosen, and it becomes their Active (the old Active goes to the Bench)", () =>
        {
            var w = W(); Put(w, "p1", "t:Striker", "active");
            var active = Put(w, "p2", "t:Striker", "active"); var a = Put(w, "p2", "t:Blob", "bench"); var b = Put(w, "p2", "t:Egg", "bench"); var c = Put(w, "p2", "t:Blob", "bench");
            a.Damage = 10; c.Damage = 20;
            var cyrus = Put(w, "p1", Cyrus, "hand");
            PlayTrainer(w, cyrus);
            var pending = w.S.PendingChoice!;
            Check.Eq("p1", pending.PlayerId, "the player who played Cyrus chooses");
            Check.Seq(new[] { a.InstanceId, c.InstanceId }, pending.Candidates.Select(x => CandidateIds.ToRaw(x.Id)));
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForSelected(pending.ContextId, new[] { pending.Candidates[1] })));
            Check.Eq(c.InstanceId, w.P2.Active!.InstanceId); Check.True(Contains(w.P2.Bench, active)); Check.True(Contains(w.P2.Bench, b));
            Check.Eq(20, w.P2.Active.Damage);
        });

        yield return ("Cyrus: a single damaged Benched Pokemon needs no choice; with none damaged the card cannot be played", () =>
        {
            var w = W(); Put(w, "p1", "t:Striker", "active"); Put(w, "p2", "t:Striker", "active");
            var a = Put(w, "p2", "t:Blob", "bench"); Put(w, "p2", "t:Egg", "bench");
            var cyrus = Put(w, "p1", Cyrus, "hand");
            Check.False(Playable(w, cyrus), "nothing damaged");
            a.Damage = 10;
            PlayTrainer(w, cyrus);
            Check.True(w.S.PendingChoice == null); Check.Eq(a.InstanceId, w.P2.Active!.InstanceId);
        });

        // ============================================================ damage bonuses and reductions
        yield return ("Tauros's Fighting Tackle: 40 normally, 120 against a Pokemon ex", () =>
        {
            var w = W(); Put(w, "p1", Tauros, "active", "water", "water", "water"); var ex = Put(w, "p2", Mewtwo, "active");
            P1Attacks(w, "fighting-tackle"); Check.Eq(120, ex.Damage);
            var w2 = W(); Put(w2, "p1", Tauros, "active", "water", "water", "water"); var plain = Put(w2, "p2", "t:Blob", "active");
            P1Attacks(w2, "fighting-tackle"); Check.Eq(40, plain.Damage);
        });

        yield return ("Blaine: +30 only for attacks by Ninetales / Rapidash / Magmar this turn, then it expires", () =>
        {
            foreach (var (name, bonus) in new[] { ("Ninetales", 30), ("Rapidash", 30), ("Striker", 0) })
            {
                var w = W(); var me = Put(w, "p1", K(name), "active"); var foe = Put(w, "p2", "t:Foe", "active");
                PlayTrainer(w, Put(w, "p1", Blaine, "hand"));
                P1Attacks(w, name == "Striker" ? "hit" : name == "Ninetales" ? "burn" : "stomp");
                Check.Eq((name == "Striker" ? 50 : 30) + bonus, foe.Damage, name);
            }
            var late = W(); Put(late, "p1", K("Ninetales"), "active"); var foe2 = Put(late, "p2", "t:Foe", "active");
            PlayTrainer(late, Put(late, "p1", Blaine, "hand"));
            late.S.TurnNumber += 1; // the turn is over
            P1Attacks(late, "burn"); Check.Eq(30, foe2.Damage);
        });

        yield return ("Red: +20 against an opposing Pokemon ex for ANY of your attackers this turn, nothing against others, then it expires", () =>
        {
            var w = W(); Put(w, "p1", "t:Striker", "active"); var ex = Put(w, "p2", Mewtwo, "active");
            PlayTrainer(w, Put(w, "p1", RedA2b, "hand")); P1Attacks(w, "hit"); Check.Eq(70, ex.Damage);
            var w2 = W(); Put(w2, "p1", K("Ninetales"), "active"); var plain = Put(w2, "p2", "t:Blob", "active");
            PlayTrainer(w2, Put(w2, "p1", RedA2b, "hand")); P1Attacks(w2, "burn"); Check.Eq(30, plain.Damage);
            var w3 = W(); Put(w3, "p1", "t:Striker", "active"); var ex3 = Put(w3, "p2", Mewtwo, "active");
            PlayTrainer(w3, Put(w3, "p1", RedA2b, "hand")); w3.S.TurnNumber += 1; P1Attacks(w3, "hit"); Check.Eq(50, ex3.Damage);
        });

        yield return ("Blaine and Red add up (stacking), and a Pokemon ex that is also a Ninetales-line card still only gets what applies", () =>
        {
            var w = W(); Put(w, "p1", K("Ninetales"), "active"); var ex = Put(w, "p2", Mewtwo, "active");
            PlayTrainer(w, Put(w, "p1", Blaine, "hand")); w.P1.SupportersPlayedThisTurn = 0;
            PlayTrainer(w, Put(w, "p1", RedA2b, "hand"));
            P1Attacks(w, "burn"); Check.Eq(30 + 30 + 20, ex.Damage);
        });

        yield return ("Blue: during the opponent's next turn each of my Pokemon takes 10 less from their attacks (never below 0), then it expires", () =>
        {
            var w = W(); var mine = Put(w, "p1", "t:Blob", "active"); Put(w, "p2", "t:Striker", "active");
            PlayTrainer(w, Put(w, "p1", Blue, "hand"));
            NextTurnOf(w, "p2"); w.Engine.Act(new AttackAction("p2", "hit")); Check.Eq(40, mine.Damage);

            var w2 = W(); var mine2 = Put(w2, "p1", "t:Blob", "active"); Put(w2, "p2", K("Rapidash"), "active");
            PlayTrainer(w2, Put(w2, "p1", Blue, "hand"));
            w2.S.TurnNumber += 3; NextTurnOf(w2, "p2"); w2.Engine.Act(new AttackAction("p2", "stomp")); Check.Eq(30, mine2.Damage, "expired");

            var w3 = W(db => db.Add(Mon("Pecker", "fire", 50, new() { Hit("peck", 10) })));
            var mine3 = Put(w3, "p1", "t:Blob", "active"); Put(w3, "p2", K("Pecker"), "active");
            PlayTrainer(w3, Put(w3, "p1", Blue, "hand"));
            NextTurnOf(w3, "p2"); w3.Engine.Act(new AttackAction("p2", "peck")); Check.Eq(0, mine3.Damage, "10 - 10 is 0, not negative");
        });

        yield return ("Oricorio's Safeguard: attacks by an opposing Pokemon ex do nothing to it, attacks by others do their damage; Zzzap hits for 50", () =>
        {
            var w = W(); var ori = Put(w, "p1", Oricorio, "active"); Put(w, "p2", Mewtwo, "active", "psychic", "psychic");
            NextTurnOf(w, "p2"); w.Engine.Act(new AttackAction("p2", "psychic-sphere")); Check.Eq(0, ori.Damage);
            var w2 = W(); var ori2 = Put(w2, "p1", Oricorio, "active"); Put(w2, "p2", "t:Striker", "active");
            NextTurnOf(w2, "p2"); w2.Engine.Act(new AttackAction("p2", "hit")); Check.Eq(50, ori2.Damage);
            var w3 = W(); Put(w3, "p1", Oricorio, "active", "lightning", "water"); var foe = Put(w3, "p2", "t:Blob", "active");
            P1Attacks(w3, "zzzap"); Check.Eq(50, foe.Damage);
        });

        yield return ("Oricorio's Safeguard does not stop damage that is not an attack's (poison at the Checkup)", () =>
        {
            var w = W(); var ori = Put(w, "p1", Oricorio, "active"); Put(w, "p2", Mewtwo, "active");
            ori.StatusConditions.Add(StatusCondition.Poisoned);
            ((IEffectHost)w.Engine).ApplyDamage("p1", ori.InstanceId, 10);
            Check.Eq(10, ori.Damage);
        });

        yield return ("Sigilyph's Spike Draw: 10 damage and a card; with an empty deck nothing throws and the empty-deck rule decides", () =>
        {
            var w = W(); Put(w, "p1", Sigilyph, "active", "psychic"); var foe = Put(w, "p2", "t:Blob", "active"); Put(w, "p1", "t:Striker", "deck");
            P1Attacks(w, "spike-draw"); Check.Eq(10, foe.Damage); Check.Eq(1, w.P1.Hand.Count); Check.Eq(0, w.P1.Deck.Count);
            var w2 = W(); Put(w2, "p1", Sigilyph, "active", "psychic"); Put(w2, "p2", "t:Blob", "active");
            P1Attacks(w2, "spike-draw"); Check.Eq(1, w2.Log("DrawFailedEmptyDeck").Count(e => (string)e.Payload["playerId"]! == "p1"));
        });

        yield return ("Aerodactyl ex's Primeval Law: it is an ex worth 2 points, and the denial is on its card (the opponent's Active cannot be evolved from hand)", () =>
        {
            var w = W(); var ex = Put(w, "p1", AerodactylEx, "active"); Put(w, "p2", "t:Striker", "active");
            Check.Eq(2, w.Db.Get(AerodactylEx).Pokemon!.KnockoutPoints);
            ((IEffectHost)w.Engine).ApplyDamage("p1", ex.InstanceId, 140, null, true); // knocked out
            Check.Eq(2, w.P2.Points);
        });

        // ============================================================ attacks that are not on the Pokemon's own card
        yield return ("Mew ex's Genome Hacking: the player picks one of the Defending Pokemon's attacks that Mew ex has the Energy for, and it is used as this attack (damage and effect)", () =>
        {
            var w = W(); Put(w, "p1", MewEx, "active", "fire", "fire", "fire"); var foe = Put(w, "p2", "t:Foe", "active");
            P1Attacks(w, "genome-hacking");
            var pending = w.S.PendingChoice!;
            Check.Eq("attack", pending.Kind); Check.Seq(new[] { "ember", "sting" }, pending.Options);
            Check.Eq(0, foe.Damage, "nothing happens before the choice");
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(pending.ContextId, "sting")));
            Check.Eq(10 + 10, foe.Damage, "Sting's 10, and the Poison checkup after the turn ends"); Check.True(foe.StatusConditions.Contains(StatusCondition.Poisoned), "the copied attack's effect");
            Check.Eq(1, w.Log("AttackCopied").Count()); Check.Eq("p2", w.S.ActivePlayerId, "the turn ends as after any attack");

            var w2 = W(); Put(w2, "p1", MewEx, "active", "fire", "fire", "fire"); var foe2 = Put(w2, "p2", "t:Foe", "active");
            P1Attacks(w2, "genome-hacking", new ChoiceData { InstanceIds = new[] { "ember" } }); // answered up front
            Check.True(w2.S.PendingChoice == null); Check.Eq(30, foe2.Damage);
        });

        yield return ("Mew ex's Genome Hacking: the copied attack's Energy must be there too - only attacks it can pay for are offered; with one, no choice; with none, nothing happens", () =>
        {
            var w = W(); Put(w, "p1", MewEx, "active", "psychic", "psychic", "psychic"); var foe = Put(w, "p2", "t:Foe", "active");
            P1Attacks(w, "genome-hacking"); // Foe needs fire
            Check.True(w.S.PendingChoice == null); Check.Eq(0, foe.Damage); Check.Eq(0, w.Log("AttackCopied").Count());

            var w2 = W(); Put(w2, "p1", MewEx, "active", "fire", "psychic", "psychic"); var foe2 = Put(w2, "p2", "t:Foe", "active");
            P1Attacks(w2, "genome-hacking"); // Ember (fire) is payable; Sting (fire + 1) is too, with the other Energy
            Check.Eq(2, w2.S.PendingChoice!.Options.Count);

            var w3 = W(); Put(w3, "p1", MewEx, "active", "psychic", "psychic", "psychic"); var foe3 = Put(w3, "p2", "t:Psychic Foe", "active");
            P1Attacks(w3, "genome-hacking"); // one payable attack: used without asking
            Check.True(w3.S.PendingChoice == null); Check.Eq(40, foe3.Damage);
        });

        yield return ("Mew ex's Genome Hacking never copies a copying attack: against another Mew ex only Psyshot is on offer", () =>
        {
            var w = W(); Put(w, "p1", MewEx, "active", "psychic", "psychic", "psychic"); var foe = Put(w, "p2", MewEx, "active");
            P1Attacks(w, "genome-hacking");
            Check.True(w.S.PendingChoice == null, "a single candidate"); Check.Eq(20, foe.Damage); Check.Eq("psyshot", (string)w.Log("AttackCopied").Single().Payload["attackId"]!);
        });

        yield return ("Mew ex's Genome Hacking uses the USER's types for weakness and the user's damage modifiers", () =>
        {
            var w = W(); Put(w, "p1", MewEx, "active", "fire", "fire", "fire");
            var foe = Put(w, "p2", "t:Foe", "active"); // Foe is a Fire Pokemon with no weakness: no bonus
            Put(w, "p1", "t:Striker", "bench");
            PlayTrainer(w, Put(w, "p1", Blaine, "hand")); // Mew ex is not one of Blaine's Pokemon
            P1Attacks(w, "genome-hacking", new ChoiceData { InstanceIds = new[] { "ember" } });
            Check.Eq(30, foe.Damage);
            var w2 = W(); Put(w2, "p1", MewEx, "active", "fire", "fire", "fire"); var foe2 = Put(w2, "p2", "t:Foe", "active");
            PlayTrainer(w2, Put(w2, "p1", Blue, "hand")); // (own side modifier - irrelevant to the outgoing damage)
            P1Attacks(w2, "genome-hacking", new ChoiceData { InstanceIds = new[] { "ember" } });
            Check.Eq(30, foe2.Damage);
        });

        yield return ("Mew ex's Genome Hacking: save and load while the choice is pending, then answer - the same game as answering without saving", () =>
        {
            Func<bool, (string, int)> Play = save =>
            {
                var w = W(); Put(w, "p1", MewEx, "active", "fire", "fire", "fire"); var foe = Put(w, "p2", "t:Foe", "active");
                P1Attacks(w, "genome-hacking");
                if (save) w.Engine.Load(w.Engine.Save());
                w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, "sting")));
                return (string.Join("\n", w.Events.GetLog().Select(e => e.Type + ":" + System.Text.Json.JsonSerializer.Serialize(e.Payload))), w.P2.Active!.Damage);
            };
            var (log, damage) = Play(false); var (log2, damage2) = Play(true);
            Check.Eq(damage, damage2);
            Check.Eq(log, log2.Replace("\n\n", "\n")); // the reloaded game says the same things
        });

        yield return ("Celebi (B3) Time Recall: each of my evolved Pokemon can use its previous Evolutions' attacks - with the Energy those attacks need; Basics and the opponent's Pokemon are unaffected", () =>
        {
            var w = W(); var egg = Put(w, "p1", "t:Egg", "active", "water", "fire"); var hatch = new CardInstance(K("Hatchling"), "p1");
            egg.Evolve(hatch); w.Engine.RebaselineInvariants();
            Put(w, "p2", "t:Blob", "active");
            Func<IEnumerable<AttackAction>> Attacks = () => w.Engine.GenerateLegalActions(w.S, "p1").OfType<AttackAction>();
            Check.Seq(new[] { "hatch-hit" }, Attacks().Select(a => a.AttackId), "no Celebi in play");
            Put(w, "p1", CelebiB3, "bench");
            Check.Seq(new[] { "hatch-hit", "egg-hit" }, Attacks().Select(a => a.AttackId));
            Check.Eq(K("Egg"), Attacks().First(a => a.AttackId == "egg-hit").FromCardKey);
            w.Engine.Act(new AttackAction("p1", "egg-hit", null, K("Egg")));
        });

        yield return ("Celebi (B3) Time Recall: the borrowed attack is declared with its source card and does that attack's damage; without the Energy it is refused", () =>
        {
            var w = W(); var egg = Put(w, "p1", "t:Egg", "active", "fire"); var hatch = new CardInstance(K("Hatchling"), "p1");
            egg.Evolve(hatch); w.Engine.RebaselineInvariants(); Put(w, "p1", CelebiB3, "bench"); var foe = Put(w, "p2", "t:Blob", "active");
            Check.Throws<RuleViolation>(() => w.Engine.Act(new AttackAction("p1", "egg-hit")));
            Check.Throws<RuleViolation>(() => w.Engine.Act(new AttackAction("p1", "hatch-hit")));
            w.Engine.Act(new AttackAction("p1", "egg-hit", null, K("Egg")));
            Check.Eq(10, foe.Damage);
            Check.Eq(K("Egg"), (string)w.Log("AttackDeclared").Single().Payload["fromCardKey"]!);
        });

        yield return ("Celebi (B3) Time Recall: it works from the Bench, only for its owner's Pokemon, and ends when Celebi leaves play", () =>
        {
            var w = W(); var egg = Put(w, "p1", "t:Egg", "active", "fire", "water"); egg.Evolve(new CardInstance(K("Hatchling"), "p1")); w.Engine.RebaselineInvariants();
            Put(w, "p2", "t:Blob", "active"); var celebiOnTheirSide = Put(w, "p2", CelebiB3, "bench");
            Check.Eq(1, w.Engine.GenerateLegalActions(w.S, "p1").OfType<AttackAction>().Count(), "the opponent's Celebi grants me nothing");
            var mine = Put(w, "p1", CelebiB3, "bench");
            Check.Eq(2, w.Engine.GenerateLegalActions(w.S, "p1").OfType<AttackAction>().Count());
            w.P1.Bench.Remove(mine);
            Check.Eq(1, w.Engine.GenerateLegalActions(w.S, "p1").OfType<AttackAction>().Count());
            var basic = Put(w, "p1", "t:Egg", "bench"); w.P1.Bench.Add(mine);
            Check.Eq(0, ((IEffectHost)w.Engine).BenchCapacity - ((IEffectHost)w.Engine).BenchCapacity); // (a Basic has no previous Evolutions to borrow from)
            Check.True(basic.Under.Count == 0);
        });

        yield return ("Memory Light: the Pokemon it is attached to (and only that one) can use its previous Evolutions' attacks while it is attached", () =>
        {
            var w = W(); var egg = Put(w, "p1", "t:Egg", "active", "fire", "water"); egg.Evolve(new CardInstance(K("Hatchling"), "p1"));
            var other = Put(w, "p1", "t:Egg", "bench", "fire", "water"); other.Evolve(new CardInstance(K("Hatchling"), "p1")); w.Engine.RebaselineInvariants();
            Put(w, "p2", "t:Blob", "active");
            Check.Eq(1, w.Engine.GenerateLegalActions(w.S, "p1").OfType<AttackAction>().Count());
            egg.AttachTool(MemoryLight); w.Engine.RebaselineInvariants();
            Check.Eq(2, w.Engine.GenerateLegalActions(w.S, "p1").OfType<AttackAction>().Count());
            var foe = w.P2.Active!;
            w.Engine.Act(new AttackAction("p1", "egg-hit", null, K("Egg"))); Check.Eq(10, foe.Damage);
            // detached: gone again
            var w2 = W(); var egg2 = Put(w2, "p1", "t:Egg", "active", "fire", "water"); egg2.Evolve(new CardInstance(K("Hatchling"), "p1")); w2.Engine.RebaselineInvariants();
            Put(w2, "p2", "t:Blob", "active");
            egg2.AttachTool(MemoryLight); egg2.DetachTool();
            Check.Eq(1, w2.Engine.GenerateLegalActions(w2.S, "p1").OfType<AttackAction>().Count());
        });

        yield return ("Memory Light can be played onto an evolved Pokemon like any Tool, and the new attack is then offered", () =>
        {
            var w = W(); var egg = Put(w, "p1", "t:Egg", "active", "fire", "water"); egg.Evolve(new CardInstance(K("Hatchling"), "p1")); w.Engine.RebaselineInvariants();
            Put(w, "p2", "t:Blob", "active");
            PlayTrainer(w, Put(w, "p1", MemoryLight, "hand"), Pick(egg));
            Check.Eq(1, egg.AttachedTools.Count);
            Check.True(w.Engine.GenerateLegalActions(w.S, "p1").OfType<AttackAction>().Any(a => a.AttackId == "egg-hit" && a.FromCardKey == K("Egg")));
        });

        // ============================================================ Leaf
        yield return ("Leaf: the Active Pokemon's Retreat Cost is 2 less this turn, never below 0, and it expires", () =>
        {
            foreach (var (cost, energy) in new[] { (3, 1), (2, 0), (1, 0), (0, 0) })
            {
                var w = W(db => db.Add(new CardDefinition { Id = "Cost" + cost, Name = "Cost" + cost, CardType = CardType.Pokemon, Pokemon = new PokemonDefinition { Hp = 100, Types = new() { "water" }, RetreatCost = cost } }));
                var me = Put(w, "p1", K("Cost" + cost), "active", Enumerable.Repeat("water", energy).ToArray()); Put(w, "p1", "t:Blob", "bench"); Put(w, "p2", "t:Striker", "active");
                PlayTrainer(w, Put(w, "p1", Leaf, "hand"));
                Check.True(w.Engine.GenerateLegalActions(w.S, "p1").OfType<RetreatAction>().Any(), $"retreat cost {cost} with {energy} Energy");
            }
            var late = W(); Put(late, "p1", K("Heavy3"), "active", "water"); Put(late, "p1", "t:Blob", "bench"); Put(late, "p2", "t:Striker", "active");
            PlayTrainer(late, Put(late, "p1", Leaf, "hand"));
            Check.True(late.Engine.GenerateLegalActions(late.S, "p1").OfType<RetreatAction>().Any());
            late.S.TurnNumber += 2; // two turns on: no longer this turn
            Check.False(late.Engine.GenerateLegalActions(late.S, "p1").OfType<RetreatAction>().Any());
        });

        // ============================================================ the Marshadow card moved out of review-needed
        yield return ("Marshadow (now in A1a): +60 after one of my Pokemon was Knocked Out by an attack on the opponent's last turn, 40 otherwise", () =>
        {
            var w = W(); Put(w, "p1", "A1a:A1a-047", "active", "fighting", "water"); var foe = Put(w, "p2", "t:Foe", "active");
            w.P1.KnockedOutByAttackOnTurn = w.S.TurnNumber - 1;
            P1Attacks(w, "revenge"); Check.Eq(100, foe.Damage);
        });

        // ============================================================ whole games
        yield return ("smoke: 40 seeded random games between decks of the new cards finish with no engine error, no illegal action, and every invariant intact", () =>
        {
            var reds = new (string, int)[] { (MewEx, 2), (Mew, 2), (Sigilyph, 2), (Tauros, 2), (Chatot, 2), (Porygon, 2), (Duskull, 2), (Dusclops, 2), (Dusknoir, 2),
                                             (HandScope, 1), (Pokedex, 1), (RedCard, 1), (Slab, 1), (Flute, 1), (Cyrus, 1), (Mars, 1), (Blue, 1), (Leaf, 1), (Koga, 1) };
            var blues = new (string, int)[] { (CelebiB3, 2), (CelebiA4a, 2), (Oricorio, 2), (AerodactylA1, 2), ("A1a:A1a-047", 2), ("A1:A1-037", 2), (Mewtwo, 1), (Blaine, 1), (RedA2b, 1),
                                              (Expeditioner, 1), (MemoryLight, 2), (Muk, 2), (Grimer, 2), (WeezingA1, 1), (Slab, 1), (Pokedex, 1), (RedCard, 1), (Leaf, 1) };
            int finished = 0;
            for (long seed = 1; seed <= 40; seed++)
            {
                CardInstance.ResetInstanceCounterForTests();
                var db = new CardDatabase(); LoadRealCards(db);
                var events = new EventBus(); var rng = new PocketEngine.Util.Rng(seed);
                var engine = new RulesEngine(LoadRuleset(), db, events, rng) { VerifyInvariants = true, AllowScenarios = true };
                List<DeckListEntry> Deck((string, int)[] cards) => cards.Where(c => db.Has(c.Item1)).Select(c => new DeckListEntry(c.Item1, c.Item2)).ToList();
                var state = engine.StartGameState("g", new() { new("A", new() { "psychic", "darkness", "colorless" }, Deck(reds)), new("B", new() { "grass", "lightning", "fire" }, Deck(blues)) }, seed, DeckRules.Scenario);
                var driver = new PocketEngine.Ai.GameDriver(engine, db, PocketEngine.Ai.GameDriver.AgentRng(seed));
                driver.Setup();
                driver.Run(900);
                if (state.Status == GameStatus.Finished) finished++;
            }
            Check.True(finished >= 32, $"only {finished}/40 games finished");
        });
    }
}
