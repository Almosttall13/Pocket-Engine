using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>
/// Starting a game and placing the opening board are the two places a bad input can corrupt everything that follows, so both are refused WHOLE and
/// BEFORE anything changes: StartGame checks players, ids, cards, Energy types and (under DeckRules.Standard) the deck rules; SetupPlacement checks the
/// player, the phase, the cards and the counts before it moves a single card.
/// </summary>
public static class SetupTests
{
    /// <summary>Ten different Basic Pokemon, two copies each: a legal 20-card deck. Plus a Stage 1 and a Trainer for the cases that need them.</summary>
    private static CardDatabase Db()
    {
        var db = new CardDatabase();
        for (int i = 0; i < 10; i++) db.Add(Mon($"B{i}", "fire", 60));
        db.Add(new CardDefinition { Id = "Evo", Name = "Evo", CardType = CardType.Pokemon, Pokemon = new PokemonDefinition { Hp = 90, Stage = PokemonStage.Stage1, EvolvesFrom = "B0", Types = new() { "fire" }, Attacks = new() } });
        db.Add(TrainerCard("Potion"));
        // Same NAME as B0 under another id: the two-copy limit counts by name, across printings.
        db.Add(new CardDefinition { Id = "B0-alt", Name = "B0", CardType = CardType.Pokemon, Pokemon = new PokemonDefinition { Hp = 60, Stage = PokemonStage.Basic, Types = new() { "fire" }, Attacks = new() } });
        db.Add(new CardDefinition { Id = "Badge", Name = "Badge", CardType = null }); // a card type that cannot be in a deck
        db.Add(new CardDefinition { Id = "Hollow", Name = "Hollow", CardType = CardType.Pokemon });  // says "pokemon" but has no Pokemon data
        return db;
    }

    private static List<DeckListEntry> LegalDeck() => Enumerable.Range(0, 10).Select(i => new DeckListEntry(K($"B{i}"), 2)).ToList();

    private static (RulesEngine Engine, EventBus Events, ScriptedRng Rng) NewEngine(CardDatabase? db = null)
    {
        var events = new EventBus(); var rng = new ScriptedRng();
        return (new RulesEngine(LoadRuleset(), db ?? Db(), events, rng) { VerifyInvariants = true, AllowScenarios = true }, events, rng);
    }

    private static List<PlayerSetup> Two(List<DeckListEntry>? a = null, List<DeckListEntry>? b = null, List<string>? energyA = null) => new()
    {
        new("p1", energyA ?? new() { "fire" }, a ?? LegalDeck()), new("p2", new() { "water" }, b ?? LegalDeck()),
    };

    private static RuleViolation Refused(Func<List<PlayerSetup>> players, DeckRules rules = DeckRules.Standard, string? expectCode = null)
    {
        var (engine, events, rng) = NewEngine();
        var ex = Check.Throws<RuleViolation>(() => engine.StartGameState("g", players(), 1, rules));
        if (expectCode != null) Check.Eq(expectCode, ex.Code, ex.Message);
        Check.Eq(0, events.Count, "a refused start emits nothing");
        Check.Eq(0, rng.ShuffleCalls + rng.ChanceCalls + rng.PickCalls + rng.IntRangeCalls, "a refused start draws no randomness");
        return ex;
    }

    /// <summary>A started game with both players' hands known: p1's first five cards are B0 B0 B1 B1 B2 (the double does not shuffle).</summary>
    private static (RulesEngine Engine, GameState State) Started(Action<GameState>? tweak = null)
    {
        var (engine, _, _) = NewEngine();
        var state = engine.StartGameState("g", Two(), 1, tweak == null ? DeckRules.Standard : DeckRules.Scenario); // a hand-tweaked table is a scenario
        tweak?.Invoke(state);
        if (tweak != null) engine.RebaselineInvariants(); // the author's hand-made table is the scenario's cards - declared, not guessed by the engine
        return (engine, state);
    }

    private static string Snapshot(RulesEngine e) => e.Save();

    public static IEnumerable<(string, Action)> All()
    {
        // ---------------------------------------------------------------- players
        yield return ("StartGame: exactly two players - one, three or none are refused", () =>
        {
            Refused(() => new() { new("p1", new() { "fire" }, LegalDeck()) }, expectCode: "INVALID_PLAYER_COUNT");
            Refused(() => Two().Append(new("p3", new() { "fire" }, LegalDeck())).ToList(), expectCode: "INVALID_PLAYER_COUNT");
            Refused(() => new(), expectCode: "INVALID_PLAYER_COUNT");
        });

        yield return ("StartGame: player ids must be present and distinct", () =>
        {
            Refused(() => new() { new("p1", new() { "fire" }, LegalDeck()), new("p1", new() { "water" }, LegalDeck()) }, expectCode: "DUPLICATE_PLAYER_ID");
            Refused(() => new() { new("", new() { "fire" }, LegalDeck()), new("p2", new() { "water" }, LegalDeck()) }, expectCode: "INVALID_PLAYER_ID");
            Refused(() => new() { new("  ", new() { "fire" }, LegalDeck()), new("p2", new() { "water" }, LegalDeck()) }, expectCode: "INVALID_PLAYER_ID");
        });

        // ---------------------------------------------------------------- Energy types
        yield return ("StartGame: Energy types - none, too many, a repeat and an unknown one are all refused", () =>
        {
            Refused(() => Two(energyA: new()), expectCode: "INVALID_DECK_ENERGY_TYPES");
            Refused(() => Two(energyA: new() { "grass", "fire", "water", "lightning", "psychic", "fighting", "darkness", "metal", "dragon", "colorless", "fire" }), expectCode: "INVALID_DECK_ENERGY_TYPES");
            Refused(() => Two(energyA: new() { "fire", "fire" }), expectCode: "DUPLICATE_ENERGY_TYPE");
            Refused(() => Two(energyA: new() { "Fire" }), expectCode: "UNKNOWN_ENERGY_TYPE"); // case matters: the engine compares strings
            Refused(() => Two(energyA: new() { "electric" }), expectCode: "UNKNOWN_ENERGY_TYPE");
        });

        // ---------------------------------------------------------------- cards
        yield return ("StartGame: an unknown card, a card that cannot be in a deck, and a nonsense count are refused in EVERY mode", () =>
        {
            foreach (var rules in new[] { DeckRules.Standard, DeckRules.Scenario })
            {
                Refused(() => Two(a: LegalDeck().Append(new("t:Nope", 1)).ToList()), rules, "UNKNOWN_CARD");
                Refused(() => Two(a: new() { new(K("Badge"), 2) }), rules, "INVALID_CARD_TYPE");
                Refused(() => Two(a: new() { new(K("Hollow"), 2) }), rules, "INVALID_CARD_TYPE");
                Refused(() => Two(a: new() { new(K("B0"), 0) }), rules, "INVALID_DECK");
                Refused(() => Two(a: new() { new(K("B0"), -3) }), rules, "INVALID_DECK");
                Refused(() => Two(a: new() { new("", 2) }), rules, "INVALID_DECK");
            }
        });

        // ---------------------------------------------------------------- deck rules
        yield return ("StartGame (Standard): a deck is exactly 20 cards", () =>
        {
            Refused(() => Two(a: LegalDeck().Take(9).ToList()), expectCode: "INVALID_DECK_SIZE");        // 18
            Refused(() => Two(a: LegalDeck().Append(new(K("Potion"), 1)).ToList()), expectCode: "INVALID_DECK_SIZE"); // 21
            Refused(() => Two(b: new()), expectCode: "INVALID_DECK_SIZE");
        });

        yield return ("StartGame (Standard): at most two cards of one NAME - counted across entries and across printings", () =>
        {
            // three copies of one key
            Refused(() => Two(a: LegalDeck().Skip(1).Append(new(K("B1"), 3)).Take(10).ToList()).Select(p => p).ToList(), expectCode: null).ToString();
            var threeInOne = Enumerable.Range(1, 9).Select(i => new DeckListEntry(K($"B{i}"), 2)).Append(new(K("B0"), 2)).ToList();
            threeInOne[0] = new(K("B1"), 3); threeInOne.RemoveAt(threeInOne.Count - 1); threeInOne.Add(new(K("B0"), 1)); // 3 + 16 + 1 = 20
            Refused(() => Two(a: threeInOne), expectCode: "TOO_MANY_COPIES");
            // the same key listed on two lines
            var split = Enumerable.Range(1, 9).Select(i => new DeckListEntry(K($"B{i}"), 2)).Append(new(K("B0"), 1)).Append(new(K("B0"), 1)).ToList();
            var (e1, _, _) = NewEngine(); e1.StartGameState("g", Two(a: split), 1); // 1 + 1 = 2 copies: fine
            var over = Enumerable.Range(1, 8).Select(i => new DeckListEntry(K($"B{i}"), 2)).Append(new(K("B0"), 2)).Append(new(K("B0-alt"), 2)).ToList(); // 4 named B0
            var ex = Refused(() => Two(a: over), expectCode: "TOO_MANY_COPIES");
            Check.True(ex.Message.Contains("B0"), ex.Message);
        });

        yield return ("StartGame (Standard): a deck with no Basic Pokemon cannot start (it would fail only after shuffling for a hand)", () =>
        {
            var noBasic = new List<DeckListEntry> { new(K("Evo"), 2), new(K("Potion"), 2) };
            noBasic.AddRange(Enumerable.Range(0, 0).Select(_ => new DeckListEntry(K("Potion"), 1)));
            var twenty = new List<DeckListEntry> { new(K("Evo"), 2), new(K("Potion"), 2), new(K("Potion"), 0 + 1) };
            // 20 cards, none Basic: ten copies of... only two per name are allowed, so use ten distinct Trainers
            var db = Db(); for (int i = 0; i < 9; i++) db.Add(TrainerCard($"T{i}"));
            var deck = Enumerable.Range(0, 9).Select(i => new DeckListEntry(K($"T{i}"), 2)).Append(new(K("Evo"), 2)).ToList();
            var (engine, events, rng) = NewEngine(db);
            var ex = Check.Throws<RuleViolation>(() => engine.StartGameState("g", Two(a: deck), 1));
            Check.Eq("NO_BASIC_IN_DECK", ex.Code);
            Check.Eq(0, rng.ShuffleCalls);
        });

        yield return ("StartGame (Standard): a legal deck starts; Scenario lets a hand-built deck through", () =>
        {
            var (engine, _, _) = NewEngine();
            var state = engine.StartGameState("g", Two(), 1);
            Check.Eq(2, state.Players.Count);
            Check.Eq(15, state.Player("p1").Deck.Count);
            Check.Eq(5, state.Player("p1").Hand.Count);

            var (relaxed, _, _) = NewEngine();
            relaxed.StartGameState("g", Two(a: new() { new(K("B0"), 20) }), 1, DeckRules.Scenario); // 20 of one card: against the rules, allowed on request
        });

        yield return ("StartGame: every problem is reported at once, and the first one's code is the exception's code", () =>
        {
            var (engine, _, _) = NewEngine();
            var ex = Check.Throws<RuleViolation>(() => engine.StartGameState("g", new()
            {
                new("p1", new() { "fire", "fire" }, new() { new("t:Nope", 1), new(K("Badge"), 2) }),
                new("p2", new() { "water" }, new() { new(K("B0"), 3) }),
            }, 1));
            Check.True(ex.Details.Count >= 5, $"{ex.Details.Count} problems: {ex.Message}");
            Check.True(ex.Details.Any(d => d.StartsWith("DUPLICATE_ENERGY_TYPE")));
            Check.True(ex.Details.Any(d => d.StartsWith("UNKNOWN_CARD")));
            Check.True(ex.Details.Any(d => d.StartsWith("INVALID_CARD_TYPE")));
            Check.True(ex.Details.Any(d => d.StartsWith("TOO_MANY_COPIES")));
            Check.True(ex.Details.Any(d => d.StartsWith("INVALID_DECK_SIZE")));
            Check.Eq(ex.Details[0].Split(':')[0], ex.Code);
        });

        yield return ("StartGame: every deck shipped in data/decks is legal under the Standard rules", () =>
        {
            var db = CardDatabase.FromDirectory(Path.Combine(RepoRoot(), "data", "cards"), CardDatabase.Unreleased.ReviewNeeded | CardDatabase.Unreleased.WorkInProgress);
            var ruleset = LoadRuleset();
            foreach (var file in Directory.GetFiles(Path.Combine(RepoRoot(), "data", "decks"), "*.json"))
            {
                var deck = DeckList.LoadFromFile(file);
                var setup = new PlayerSetup("p", deck.EnergyTypes, deck.Resolve(db));
                var problems = SetupValidator.Validate(ruleset, db, new[] { setup, new PlayerSetup("q", deck.EnergyTypes, deck.Resolve(db)) }, DeckRules.Standard);
                Check.Eq(0, problems.Count, $"{Path.GetFileName(file)}: {string.Join("; ", problems.Select(p => p.Message))}");
            }
        });

        // ---------------------------------------------------------------- setup placement
        yield return ("Setup: a valid placement - one Active and 0..BenchSize Bench - is accepted, and the game starts only once BOTH players are ready", () =>
        {
            var (engine, state) = Started();
            var h = state.Player("p1").Hand;
            engine.Act(new SetupPlacementAction("p1", h[0].InstanceId, new[] { h[1].InstanceId, h[2].InstanceId, h[3].InstanceId })); // BenchSize (3)
            Check.Eq(GameStatus.Setup, state.Status, "one ready player does not start the game");
            Check.True(state.Player("p1").SetupReady && !state.Player("p2").SetupReady);
            Check.Eq(3, state.Player("p1").Bench.Count);
            Check.Eq(1, state.Player("p1").Hand.Count);

            var g = state.Player("p2").Hand;
            engine.Act(new SetupPlacementAction("p2", g[0].InstanceId, Array.Empty<string>())); // an empty Bench is fine
            Check.Eq(GameStatus.InProgress, state.Status);
            Check.Eq(0, state.Player("p2").Bench.Count);
            Check.Eq(1, new[] { engine.State.Players.Values.Count(p => p.Active != null && p.Active.TurnPlayed == 0) }.Single() - 1);
        });

        yield return ("Setup: a second submission is refused and changes nothing (it used to take more cards from the hand)", () =>
        {
            var (engine, state) = Started();
            var ids = state.Player("p1").Hand.Select(c => c.InstanceId).ToList(); // the hand shrinks as cards are placed
            engine.Act(new SetupPlacementAction("p1", ids[0], new[] { ids[1] }));
            var before = Snapshot(engine);
            var ex = Check.Throws<RuleViolation>(() => engine.Act(new SetupPlacementAction("p1", ids[2], new[] { ids[3] })));
            Check.Eq("SETUP_ALREADY_SUBMITTED", ex.Code);
            Check.Eq(before, Snapshot(engine));
            Check.Eq(ids[0], state.Player("p1").Active!.InstanceId, "the first placement stands");
        });

        yield return ("Setup: too many Benched Pokemon is refused outright, not truncated to the first three", () =>
        {
            var (engine, state) = Started(s => { for (int i = 0; i < 3; i++) s.Player("p1").Hand.Add(s.NewCard(K("B5"), "p1")); });
            var h = state.Player("p1").Hand;
            Check.True(h.Count >= 8);
            var before = Snapshot(engine);
            var ex = Check.Throws<RuleViolation>(() => engine.Act(new SetupPlacementAction("p1", h[0].InstanceId, h.Skip(1).Take(4).Select(c => c.InstanceId).ToList())));
            Check.Eq("SETUP_BENCH_TOO_LARGE", ex.Code);
            Check.Eq(before, Snapshot(engine));
            Check.False(state.Player("p1").SetupReady);
        });

        yield return ("Setup: the same card twice (as Active and Benched, or twice on the Bench) is refused", () =>
        {
            var (engine, state) = Started();
            var h = state.Player("p1").Hand; var before = Snapshot(engine);
            Check.Eq("SETUP_DUPLICATE_CARD", Check.Throws<RuleViolation>(() => engine.Act(new SetupPlacementAction("p1", h[0].InstanceId, new[] { h[0].InstanceId }))).Code);
            Check.Eq("SETUP_DUPLICATE_CARD", Check.Throws<RuleViolation>(() => engine.Act(new SetupPlacementAction("p1", h[0].InstanceId, new[] { h[1].InstanceId, h[1].InstanceId }))).Code);
            Check.Eq(before, Snapshot(engine));
        });

        yield return ("Setup: a card that is not in the hand (in the deck, the opponent's hand, or made up) is refused", () =>
        {
            var (engine, state) = Started();
            var h = state.Player("p1").Hand; var before = Snapshot(engine);
            foreach (var bogus in new[] { state.Player("p1").Deck[0].InstanceId, state.Player("p2").Hand[0].InstanceId, "ci-9999", "" })
            {
                var asActive = Check.Throws<RuleViolation>(() => engine.Act(new SetupPlacementAction("p1", bogus, Array.Empty<string>())));
                Check.True(asActive.Code is "SETUP_CARD_NOT_IN_HAND" or "SETUP_NO_ACTIVE", asActive.Code);
            }
            Check.Eq("SETUP_CARD_NOT_IN_HAND", Check.Throws<RuleViolation>(() => engine.Act(new SetupPlacementAction("p1", h[0].InstanceId, new[] { state.Player("p2").Hand[0].InstanceId }))).Code);
            Check.Eq(before, Snapshot(engine));
        });

        yield return ("Setup: only Basic Pokemon - not an evolution, not a Trainer - and a refusal leaves the hand untouched even when the bad card comes LAST", () =>
        {
            var (engine, state) = Started(s => { s.Player("p1").Hand.Add(s.NewCard(K("Evo"), "p1")); s.Player("p1").Hand.Add(s.NewCard(K("Potion"), "p1")); });
            var h = state.Player("p1").Hand;
            var evo = h.First(c => c.DefinitionKey == K("Evo")); var potion = h.First(c => c.DefinitionKey == K("Potion"));
            var before = Snapshot(engine);
            Check.Eq("SETUP_NOT_BASIC", Check.Throws<RuleViolation>(() => engine.Act(new SetupPlacementAction("p1", evo.InstanceId, Array.Empty<string>()))).Code);
            Check.Eq("SETUP_NOT_BASIC", Check.Throws<RuleViolation>(() => engine.Act(new SetupPlacementAction("p1", h[0].InstanceId, new[] { h[1].InstanceId, potion.InstanceId }))).Code);
            Check.Eq(before, Snapshot(engine), "the Active and the first Bench card were not half-placed");
            Check.True(state.Player("p1").Active == null && state.Player("p1").Bench.Count == 0);
            Check.Eq(7, state.Player("p1").Hand.Count);
        });

        yield return ("Setup: needs an Active, a Bench list, a real player - and only works during setup", () =>
        {
            var (engine, state) = Started();
            var h = state.Player("p1").Hand; var before = Snapshot(engine);
            Check.Eq("SETUP_NO_ACTIVE", Check.Throws<RuleViolation>(() => engine.Act(new SetupPlacementAction("p1", "", Array.Empty<string>()))).Code);
            Check.Eq("SETUP_INVALID", Check.Throws<RuleViolation>(() => engine.Act(new SetupPlacementAction("p1", h[0].InstanceId, null!))).Code);
            Check.Eq("UNKNOWN_PLAYER", Check.Throws<RuleViolation>(() => engine.Act(new SetupPlacementAction("nobody", h[0].InstanceId, Array.Empty<string>()))).Code);
            Check.Eq(before, Snapshot(engine));

            engine.Act(new SetupPlacementAction("p1", h[0].InstanceId, Array.Empty<string>()));
            var g = state.Player("p2").Hand;
            engine.Act(new SetupPlacementAction("p2", g[0].InstanceId, Array.Empty<string>()));
            Check.Eq("NOT_IN_SETUP", Check.Throws<RuleViolation>(() => engine.Act(new SetupPlacementAction("p1", h[1].InstanceId, Array.Empty<string>()))).Code);
        });

        yield return ("Setup: nothing else can be done during setup", () =>
        {
            var (engine, state) = Started();
            Check.Throws<RuleViolation>(() => engine.Act(new EndTurnAction("p1")));
            Check.Throws<RuleViolation>(() => engine.Act(new PlayBasicPokemonAction("p1", state.Player("p1").Hand[0].InstanceId)));
        });
    }
}
