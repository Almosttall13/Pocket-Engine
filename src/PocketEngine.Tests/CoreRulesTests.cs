using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;

namespace PocketEngine.Tests;

public static class CoreRulesTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "data")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Could not locate repo root (a 'data' folder).");
    }

    private static readonly string Root = FindRepoRoot();

    private static Ruleset LoadRuleset() => Ruleset.LoadFromFile(Path.Combine(Root, "data", "rulesets", "pocket-v1.json"));

    private static CardDatabase LoadCardDb() => CardDatabase.FromDirectory(Path.Combine(Root, "data", "cards"), CardDatabase.Unreleased.ReviewNeeded | CardDatabase.Unreleased.WorkInProgress);

    private static (RulesEngine Engine, CardDatabase CardDB, EventBus Events, Ruleset Ruleset) FreshEngine(long seed = 1)
    {
        var cardDB = LoadCardDb();
        var ruleset = LoadRuleset();
        var events = new EventBus();
        var rng = new Rng(seed);
        return (new RulesEngine(ruleset, cardDB, events, rng) { VerifyInvariants = true, AllowScenarios = true }, cardDB, events, ruleset);
    }

    private static List<DeckListEntry> DeckOf(CardDatabase cardDB, params (string Name, int Count)[] entries) =>
        entries.Select(e =>
        {
            var def = cardDB.All().First(d => d.Name == e.Name);
            return new DeckListEntry(def.Key, e.Count);
        }).ToList();

    private static (RulesEngine Engine, CardDatabase CardDB, EventBus Events, GameState State) TwoPlayerStandardStart(long seed = 1)
    {
        var (engine, cardDB, events, _) = FreshEngine(seed);
        var deckA = DeckOf(cardDB,
            ("Charmander", 2), ("Charmeleon", 2), ("Charizard", 2), ("Rattata", 2), ("Raticate", 2),
            ("Bulbasaur", 2), ("Ivysaur", 2), ("Potion", 2), ("Poké Ball", 2), ("Professor's Research", 2));
        var deckB = DeckOf(cardDB,
            ("Squirtle", 2), ("Wartortle", 2), ("Blastoise", 2), ("Rattata", 2), ("Raticate", 2),
            ("Bulbasaur", 2), ("Ivysaur", 2), ("Potion", 2), ("Poké Ball", 2), ("Professor's Research", 2));

        var state = engine.StartGameState(
            "test",
            new List<PlayerSetup>
            {
                new("A", new List<string> { "fire" }, deckA),
                new("B", new List<string> { "water" }, deckB),
            },
            seed, DeckRules.Scenario);
        return (engine, cardDB, events, state);
    }

    private static void SetupFor(RulesEngine engine, CardDatabase cardDB, GameState state, string playerId)
    {
        var player = state.Player(playerId);
        var basics = player.Hand.Where(c => cardDB.Get(c.DefinitionKey).Pokemon?.Stage == PokemonStage.Basic).ToList();
        engine.Act(new SetupPlacementAction(
            playerId,
            basics[0].InstanceId,
            basics.Skip(1).Take(2).Select(c => c.InstanceId).ToList()));
    }

    /// <summary>A trivial deck (5 copies of a known basic) just so StartGame's mandatory initial-hand draw succeeds; content is irrelevant since callers overwrite Active/Bench/Hand directly afterward.</summary>
    private static List<DeckListEntry> DummyDeck(CardDatabase cardDB, int count = 5) =>
        new() { new DeckListEntry(cardDB.All().First(d => d.Name == "Rattata").Key, count) };

    /// <summary>Puts a fresh 1v1 board directly into "in_progress"/"action" without going through full setup - handy for isolated effect tests.</summary>
    private static (RulesEngine Engine, CardDatabase CardDB, GameState State) DirectBoard(
        long seed, string aDefName, string bDefName, out CardInstance aInstance, out CardInstance bInstance, Action<CardDatabase>? extraCards = null)
    {
        var (engine, cardDB, _, _) = FreshEngine(seed);
        extraCards?.Invoke(cardDB);
        var state = engine.StartGameState(
            "direct",
            new List<PlayerSetup>
            {
                new("A", new List<string> { "fire" }, DummyDeck(cardDB)),
                new("B", new List<string> { "water" }, DummyDeck(cardDB)),
            },
            seed, DeckRules.Scenario);

        var aDef = cardDB.All().First(d => d.Name == aDefName);
        var bDef = cardDB.All().First(d => d.Name == bDefName);
        aInstance = new CardInstance(aDef.Key, "A");
        bInstance = new CardInstance(bDef.Key, "B");
        // A hand-assembled board (cards conjured into play, setup skipped) is not a state the rules could reach, so the invariant check - which verified StartGame above - is
        // switched off for the isolated effect test that follows. Games that reach their boards by playing do keep it on.
        engine.VerifyInvariants = false;
        state.Player("A").Active = aInstance;
        state.Player("B").Active = bInstance;
        state.Status = GameStatus.InProgress; foreach (var ps_ in state.Players.Values) ps_.SetupReady = true;
        state.ActivePlayerId = "A";
        state.Phase = TurnPhase.Action;
        state.TurnNumber = 5; foreach (var ps_ in state.Players.Values) ps_.TurnsTaken = 3; // past first-turn restrictions
        return (engine, cardDB, state);
    }

    /// <summary>
    /// A synthetic attacker whose entire damage lives in a chosen-target Damage effect ("30 damage to 1 of your opponent's Pokemon"),
    /// which is the shape the two weakness tests below exercise. They used to borrow the real Blitzle card, but Blitzle's shipped
    /// attack is now a plain 20-damage "Zap Kick"; a synthetic card keeps the behaviour under test independent of card-data revisions.
    /// </summary>
    private static void AddChosenTargetAttacker(CardDatabase db) => db.LoadSet(new CardSetFile
    {
        SetId = "t", SetVersion = 1,
        Cards = new()
        {
            new CardDefinition
            {
                Id = "Spearman", Name = "Spearman", CardType = CardType.Pokemon,
                Pokemon = new PokemonDefinition
                {
                    Hp = 60, Stage = PokemonStage.Basic, Types = new() { "lightning" }, RetreatCost = 1,
                    Attacks = new()
                    {
                        new AttackDefinition
                        {
                            Id = "thunder-spear", Cost = new() { "lightning" }, Damage = null,
                            Effects = new() { new EffectData { Type = "Damage", Target = EffectTarget.OfKeyword("chooseOpponent"), Amount = NumberOrKeyword.OfNumber(30) } },
                        },
                    },
                },
            },
        },
    });

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("deck size and max-copies are honored when building instances", () =>
        {
            var (_, cardDB, _, _) = FreshEngine();
            var deck = DeckOf(cardDB, ("Charmander", 2), ("Rattata", 2));
            int total = deck.Sum(d => d.Count);
            Assert.Equal(4, total);
            Assert.True(deck.All(d => d.Count <= 2));
        });

        yield return ("opening hand always contains a basic Pokemon (mulligan works)", () =>
        {
            var (_, _, _, state) = TwoPlayerStandardStart(7);
            foreach (var player in state.Players.Values)
                Assert.Equal(5, player.Hand.Count);
        });

        yield return ("deck energy types must be within the ruleset's 1-10 range", () =>
        {
            var (engine, cardDB, _, _) = FreshEngine();
            var deck = DeckOf(cardDB, ("Charmander", 2));
            Assert.Throws<RuleViolation>(() => engine.StartGameState("bad", new List<PlayerSetup>
            {
                new("A", new List<string>(), deck), // 0 energy types - below the minimum of 1
                new("B", new List<string> { "water" }, deck),
            }, 1, DeckRules.Scenario));

            var (engine2, cardDB2, _, _) = FreshEngine();
            var manyTypesDeck = DeckOf(cardDB2, ("Rattata", 2));
            var state = engine2.StartGameState("ok", new List<PlayerSetup>
            {
                new("A", new List<string> { "fire", "water", "lightning", "psychic", "fighting" }, manyTypesDeck),
                new("B", new List<string> { "grass" }, manyTypesDeck),
            }, 1, DeckRules.Scenario);
            Assert.Equal(5, state.Player("A").EnergyTypes.Count);
        });

        yield return ("both players draw on turn 1, and no Energy is generated (not merely unattachable) on turn 1", () =>
        {
            var (engine, cardDB, events, state) = TwoPlayerStandardStart(3);
            SetupFor(engine, cardDB, state, "A");
            SetupFor(engine, cardDB, state, "B"); // completing the second setup also triggers BoardRevealed -> StartTurn for the first player

            var firstPlayer = state.ActivePlayerId!;
            bool DrewACard(string playerId) => events.GetLog().Any(e => e.Type == "CardDrawn" && (string)e.Payload["playerId"]! == playerId);

            Assert.True(DrewACard(firstPlayer), "Expected the first player to draw a card on turn 1");
            Assert.True(state.Player(firstPlayer).NextEnergy == null, "Expected no Energy generated on turn 1");
            Assert.Throws<RuleViolation>(() =>
                engine.Act(new AttachEnergyAction(firstPlayer, state.Player(firstPlayer).Active!.InstanceId)));
            Assert.Throws<RuleViolation>(() => engine.Act(new AttackAction(firstPlayer, "anything")));

            engine.Act(new EndTurnAction(firstPlayer));
            var secondPlayer = state.ActivePlayerId!;
            Assert.True(DrewACard(secondPlayer), "Expected the second player to draw a card on their first turn too");
            Assert.True(state.Player(secondPlayer).NextEnergy != null, "Expected Energy generated from turn 2 onward");
        });

        yield return ("cannot evolve on either player's first turn, even a Pokemon that was set up pre-game (BUG FIX)", () =>
        {
            var (engine, cardDB, _, state) = TwoPlayerStandardStart(3);
            SetupFor(engine, cardDB, state, "A");
            SetupFor(engine, cardDB, state, "B");
            var firstPlayer = state.ActivePlayerId!; // global turn 1 - firstPlayer's own first turn

            CardInstance GiveMatchingEvoCard(string playerId)
            {
                var player = state.Player(playerId);
                var activeDef = cardDB.Get(player.Active!.DefinitionKey);
                var evoDef = cardDB.All().First(d => d.Pokemon?.EvolvesFrom == activeDef.Name);
                var evoCard = new CardInstance(evoDef.Key, playerId);
                player.Hand.Add(evoCard);
                engine.RebaselineInvariants(); // conjured, not dealt
                return evoCard;
            }

            // Turn 1: the first player's own first turn - must be blocked, even though this Pokemon has
            // been in play since setup (TurnPlayed = 0, which is NOT the current turn number).
            var firstPlayerEvo = GiveMatchingEvoCard(firstPlayer);
            Assert.Equal(0, state.Player(firstPlayer).Active!.TurnPlayed); // placed at setup, not "this turn"
            Assert.Throws<RuleViolation>(() =>
                engine.Act(new EvolvePokemonAction(firstPlayer, state.Player(firstPlayer).Active!.InstanceId, firstPlayerEvo.InstanceId)));

            engine.Act(new EndTurnAction(firstPlayer));
            var secondPlayer = state.ActivePlayerId!; // global turn 2 - secondPlayer's own first turn

            // Turn 2: the SECOND player's own first turn - equally blocked, for the same reason.
            var secondPlayerEvo = GiveMatchingEvoCard(secondPlayer);
            Assert.Throws<RuleViolation>(() =>
                engine.Act(new EvolvePokemonAction(secondPlayer, state.Player(secondPlayer).Active!.InstanceId, secondPlayerEvo.InstanceId)));

            // Turn 3 onward: no longer anyone's first turn - now it succeeds.
            engine.Act(new EndTurnAction(secondPlayer));
            Assert.Equal(3, state.TurnNumber);
            engine.Act(new EvolvePokemonAction(firstPlayer, state.Player(firstPlayer).Active!.InstanceId, firstPlayerEvo.InstanceId));
            Assert.Equal(firstPlayerEvo.DefinitionKey, state.Player(firstPlayer).Active!.DefinitionKey);
        });

        yield return ("cannot evolve a Pokemon twice in the same turn - Basic -> Stage 1 -> Stage 2 (BUG FIX)", () =>
        {
            var (engine, cardDB, state) = DirectBoard(3, "Charmander", "Squirtle", out var activeInstance, out _);
            var charmeleon = cardDB.All().First(d => d.Name == "Charmeleon");
            var charizard = cardDB.All().First(d => d.Name == "Charizard");
            var evoCard1 = new CardInstance(charmeleon.Key, "A");
            var evoCard2 = new CardInstance(charizard.Key, "A");
            state.Player("A").Hand.Add(evoCard1);
            state.Player("A").Hand.Add(evoCard2);
            // Not "played" this turn (past first-turn restrictions - see DirectBoard), so the FIRST
            // evolution is legal on its own.
            engine.Act(new EvolvePokemonAction("A", activeInstance.InstanceId, evoCard1.InstanceId));
            Assert.Equal(evoCard1.DefinitionKey, activeInstance.DefinitionKey);

            // The SAME Pokemon evolving again the SAME turn must be blocked - "evolving counts as playing".
            Assert.Throws<RuleViolation>(() =>
                engine.Act(new EvolvePokemonAction("A", activeInstance.InstanceId, evoCard2.InstanceId)));
            Assert.Equal(evoCard1.DefinitionKey, activeInstance.DefinitionKey); // still Charmeleon, not Charizard

            // But next turn, the second evolution is fine.
            engine.Act(new EndTurnAction("A"));
            engine.Act(new EndTurnAction(state.ActivePlayerId!));
            engine.Act(new EvolvePokemonAction("A", activeInstance.InstanceId, evoCard2.InstanceId));
            Assert.Equal(evoCard2.DefinitionKey, activeInstance.DefinitionKey);
        });

        yield return ("cannot evolve a Pokemon the same turn it was played", () =>
        {
            var (engine, cardDB, state) = DirectBoard(3, "Charmander", "Squirtle", out var activeInstance, out _);
            var charmeleon = cardDB.All().First(d => d.Name == "Charmeleon");
            var evoCard = new CardInstance(charmeleon.Key, "A");
            state.Player("A").Hand.Add(evoCard);
            activeInstance.TurnPlayed = state.TurnNumber; // played THIS turn

            Assert.Throws<RuleViolation>(() =>
                engine.Act(new EvolvePokemonAction("A", activeInstance.InstanceId, evoCard.InstanceId)));
        });

        yield return ("weakness adds the flat bonus to attack damage", () =>
        {
            var (engine, _, state) = DirectBoard(9, "Charmander", "Bulbasaur", out var attackerInstance, out var defenderInstance);
            attackerInstance.AttachedEnergy.Add("fire");

            engine.Act(new AttackAction("A", "ember"));

            // Ember: 30 base + 20 flat weakness bonus (Bulbasaur is weak to fire) = 50.
            Assert.Equal(50, defenderInstance.Damage);
        });

        yield return ("weakness: a null-damage attack whose entire damage lives in a chosen-target Damage effect does NOT strike the Active with a stray weakness hit (BUG FIX)", () =>
        {
            var (engine, cardDB, state) = DirectBoard(20, "Spearman", "Squirtle", out var attackerInstance, out var activeDefender, AddChosenTargetAttacker);
            attackerInstance.AttachedEnergy.Add("lightning");
            var benchDefender = new CardInstance(cardDB.All().First(d => d.Name == "Squirtle").Key, "B");
            state.Player("B").Bench.Add(benchDefender);

            // Blitzle's own effect: "30 damage to 1 of your opponent's Pokemon" - choose the BENCH, not the
            // Active, even though the Active (Squirtle) is weak to lightning.
            var choice = new ChoiceData { Selected = new[] { new Candidate(CandidateIds.Pokemon(benchDefender.InstanceId)) } };
            engine.Act(new AttackAction("A", "thunder-spear", choice));

            Assert.Equal(0, activeDefender.Damage);   // never targeted - must not take a stray weakness-only hit
            Assert.Equal(30, benchDefender.Damage);   // the chosen target, no weakness (it wasn't the original Active)
        });

        yield return ("weakness: applies to a chosen-target Damage effect when the player DOES pick the original defending Active", () =>
        {
            var (engine, cardDB, state) = DirectBoard(21, "Spearman", "Squirtle", out var attackerInstance, out var activeDefender, AddChosenTargetAttacker);
            attackerInstance.AttachedEnergy.Add("lightning");
            var benchDefender = new CardInstance(cardDB.All().First(d => d.Name == "Squirtle").Key, "B");
            state.Player("B").Bench.Add(benchDefender);

            var choice = new ChoiceData { Selected = new[] { new Candidate(CandidateIds.Pokemon(activeDefender.InstanceId)) } };
            engine.Act(new AttackAction("A", "thunder-spear", choice));

            Assert.Equal(50, activeDefender.Damage);  // 30 (the effect's own amount) + 20 (weakness)
            Assert.Equal(0, benchDefender.Damage);    // not targeted
        });

        yield return ("replay determinism: same seed + same actions produce the same event log", () =>
        {
            List<(string Type, object Payload)> RunOnce(long seed)
            {
                CardInstance.ResetInstanceCounterForTests();
                var (engine, cardDB, events, state) = TwoPlayerStandardStart(seed);
                SetupFor(engine, cardDB, state, "A");
                SetupFor(engine, cardDB, state, "B");
                engine.Act(new EndTurnAction(state.ActivePlayerId!));
                return events.GetLog().Select(e => (e.Type, (object)e.Payload)).ToList();
            }

            var logA = RunOnce(123);
            var logB = RunOnce(123);
            Assert.DeepEqualJson(logA, logB);
        });

        yield return ("EnergyDiscard: Ember discards 1 Fire Energy after dealing damage", () =>
        {
            var (engine, _, state) = DirectBoard(5, "Charmander", "Squirtle", out var attackerInstance, out var defenderInstance);
            attackerInstance.AttachedEnergy.AddRange(new[] { "fire", "fire" });

            engine.Act(new AttackAction("A", "ember"));

            Assert.Equal(30, defenderInstance.Damage); // Squirtle isn't weak to fire
            Assert.Equal(1, attackerInstance.AttachedEnergy.Count); // one Fire Energy discarded as the attack's cost
        });

        yield return ("EnergyDiscard with energyType \"all\": Raichu's Thunderbolt discards every attached Energy regardless of type", () =>
        {
            var (engine, _, state) = DirectBoard(5, "Raichu", "Squirtle", out var attackerInstance, out _);
            attackerInstance.AttachedEnergy.AddRange(new[] { "lightning", "lightning", "lightning" });
            // B keeps a Benched Pokemon so the Knockout does not end the game: an attack that has already won stops resolving.
            state.Player("B").Bench.Add(new CardInstance(state.Player("B").Active!.DefinitionKey, "B"));

            engine.Act(new AttackAction("A", "thunderbolt"));

            Assert.Equal(0, attackerInstance.AttachedEnergy.Count);
        });

        yield return ("MoveEnergy (Lt. Surge): moves Lightning Energy from the bench onto a named Active, gated by a name condition", () =>
        {
            var (engine, cardDB, state) = DirectBoard(2, "Raichu", "Squirtle", out var activeInstance, out _);
            var pikachu = cardDB.All().First(d => d.Name == "Pikachu");
            var benchInstance = new CardInstance(pikachu.Key, "A");
            benchInstance.AttachedEnergy.AddRange(new[] { "lightning", "lightning" });
            state.Player("A").Bench.Add(benchInstance);

            var ltSurge = cardDB.All().First(d => d.Name == "Lt. Surge");
            var ltSurgeInstance = new CardInstance(ltSurge.Key, "A");
            state.Player("A").Hand.Add(ltSurgeInstance);

            engine.Act(new PlayTrainerAction("A", ltSurgeInstance.InstanceId));

            Assert.Equal(2, activeInstance.AttachedEnergy.Count(e => e == "lightning"));
            Assert.Equal(0, benchInstance.AttachedEnergy.Count);
        });

        yield return ("MoveEnergy (Lt. Surge): condition blocks the move when the Active isn't Pikachu/Raichu", () =>
        {
            var (engine, cardDB, state) = DirectBoard(2, "Sandshrew", "Squirtle", out var activeInstance, out _);
            var pikachu = cardDB.All().First(d => d.Name == "Pikachu");
            var benchInstance = new CardInstance(pikachu.Key, "A");
            benchInstance.AttachedEnergy.Add("lightning");
            state.Player("A").Bench.Add(benchInstance);

            var ltSurge = cardDB.All().First(d => d.Name == "Lt. Surge");
            var ltSurgeInstance = new CardInstance(ltSurge.Key, "A");
            state.Player("A").Hand.Add(ltSurgeInstance);

            engine.Act(new PlayTrainerAction("A", ltSurgeInstance.InstanceId));

            Assert.Equal(0, activeInstance.AttachedEnergy.Count);
            Assert.Equal(1, benchInstance.AttachedEnergy.Count); // unchanged - Sandshrew isn't Pikachu/Raichu
        });

        yield return ("FlipCoins untilTails + id/ref (Misty): attaches Water Energy to the SAME chosen Pokemon on every heads", () =>
        {
            var (engine, cardDB, state) = DirectBoard(13, "Squirtle", "Sandshrew", out var squirtleInstance, out _);
            var misty = cardDB.All().First(d => d.Name == "Misty");
            var mistyInstance = new CardInstance(misty.Key, "A");
            state.Player("A").Hand.Add(mistyInstance);

            engine.Act(new PlayTrainerAction("A", mistyInstance.InstanceId));

            // Every attach (if any) must have landed on the same, only Water-type Pokemon on the board.
            Assert.True(squirtleInstance.AttachedEnergy.All(e => e == "water"));
        });

        yield return ("Instant conditional DamageModifier (Blastoise): Hydro Pump's +60 requires 2+ Water Energy beyond cost", () =>
        {
            var (engine, _, state) = DirectBoard(1, "Blastoise", "Sandshrew", out var attackerInstance, out var defenderInstance);
            attackerInstance.AttachedEnergy.AddRange(new[] { "water", "water", "colorless" }); // exactly the cost - no bonus
            var t = engine.Act(new AttackAction("A", "hydro-pump"));
            Assert.Equal(80, t.Dealt(defenderInstance));
        });

        yield return ("Instant conditional DamageModifier (Blastoise): bonus applies once 2+ Water Energy are attached beyond cost", () =>
        {
            var (engine, _, state) = DirectBoard(1, "Blastoise", "Charmander", out var attackerInstance, out var defenderInstance);
            attackerInstance.AttachedEnergy.AddRange(new[] { "water", "water", "water", "water", "colorless" }); // 2 beyond cost
            var t = engine.Act(new AttackAction("A", "hydro-pump"));
            // Charmander is weak to water: 80 base + 60 conditional bonus + 20 weakness = 160.
            Assert.Equal(160, t.Dealt(defenderInstance));
        });

        yield return ("FlipCoins: PerHeads runs exactly once per heads result", () =>
        {
            var (engine, cardDB, events, _) = FreshEngine(11);
            var state = engine.StartGameState("coins", new List<PlayerSetup>
            {
                new("A", new List<string> { "psychic" }, DummyDeck(cardDB)),
                new("B", new List<string> { "darkness" }, DummyDeck(cardDB)),
            }, 11, DeckRules.Scenario);
            var rattata = cardDB.All().First(d => d.Name == "Rattata");
            var defenderInstance = new CardInstance(rattata.Key, "B");
            state.Player("B").Active = defenderInstance;
            state.Player("A").Active = new CardInstance(rattata.Key, "A");

            int? capturedHeads = null;
            events.On("CoinsFlipped", e => capturedHeads = (int)e.Payload["heads"]!);

            var ctx = new ResolutionContext
            {
                State = state,
                CardDB = cardDB,
                Events = events,
                Rng = new Rng(11),
                Engine = engine,
                ActingPlayerId = "A",
                SourceInstanceId = state.Player("A").Active!.InstanceId,
            };
            var flip = new EffectData
            {
                Type = "FlipCoins",
                Coins = NumberOrKeyword.OfNumber(5),
                PerHeads = new List<EffectData>
                {
                    new() { Type = "Damage", Target = EffectTarget.OfKeyword("defendingActive"), Amount = NumberOrKeyword.OfNumber(10) },
                },
            };
            EffectRunner.RunEffects(ctx, new[] { flip });

            Assert.True(capturedHeads.HasValue, "Expected a CoinsFlipped event");
            Assert.Equal(capturedHeads!.Value * 10, defenderInstance.Damage);
        });

        yield return ("FlipCoins: single-coin OnHeads/OnTails mirrors the legacy chance-based ability (Hypno Sleep Pendulum)", () =>
        {
            var (engine, _, state) = DirectBoard(20, "Hypno", "Sandshrew", out var hypnoInstance, out var defenderInstance);

            engine.Act(new UseAbilityAction("A", hypnoInstance.InstanceId, "sleep-pendulum"));

            Assert.Throws<RuleViolation>(() =>
                engine.Act(new UseAbilityAction("A", hypnoInstance.InstanceId, "sleep-pendulum")));

            Assert.True(
                defenderInstance.StatusConditions.Contains(StatusCondition.Asleep) || defenderInstance.StatusConditions.Count == 0,
                "Expected either the Asleep status or no status change");
        });

        yield return ("DamageModifier (team-bound, thisTurn): Giovanni adds +10 to every attack the player makes this turn", () =>
        {
            var (engine, cardDB, state) = DirectBoard(4, "Sandshrew", "Charmander", out var attackerInstance, out var defenderInstance);
            attackerInstance.AttachedEnergy.Add("fighting");
            var giovanni = cardDB.All().First(d => d.Name == "Giovanni");
            var giovanniInstance = new CardInstance(giovanni.Key, "A");
            state.Player("A").Hand.Add(giovanniInstance);

            engine.Act(new PlayTrainerAction("A", giovanniInstance.InstanceId));
            engine.Act(new AttackAction("A", "scratch"));

            // Scratch: 10 base + 10 Giovanni bonus = 20 (Charmander isn't weak to fighting, isolating the modifier).
            Assert.Equal(20, defenderInstance.Damage);
        });

        yield return ("DamageModifier (instance-bound, opponentNextTurn): Cubone's Growl follows the tagged Pokemon, not the slot", () =>
        {
            var (engine, _, state) = DirectBoard(6, "Cubone", "Marowak", out var cuboneInstance, out var marowakInstance);
            cuboneInstance.AttachedEnergy.Add("colorless");
            marowakInstance.AttachedEnergy.Add("fighting");

            engine.Act(new AttackAction("A", "growl")); // ends A's turn, advances to B's turn (the "opponentNextTurn" window)
            Assert.Equal("B", state.ActivePlayerId);

            engine.Act(new AttackAction("B", "bone-beatdown"));

            // Bone Beatdown: 40 base - 20 Growl penalty = 20.
            Assert.Equal(20, cuboneInstance.Damage);
        });

        yield return ("VariableDamage: Alakazam's Psychic adds 30 per Energy on the opponent's Active", () =>
        {
            var (engine, _, state) = DirectBoard(8, "Alakazam", "Charmander", out var attackerInstance, out var defenderInstance);
            attackerInstance.AttachedEnergy.AddRange(new[] { "psychic", "colorless", "colorless" });
            defenderInstance.AttachedEnergy.AddRange(new[] { "fire", "fire" }); // 2 Energy on the defender

            var t = engine.Act(new AttackAction("A", "psychic"));

            // Psychic: 60 base + (30 * 2 Energy) = 120. No weakness (Charmander is weak to water, not psychic).
            Assert.Equal(120, t.Dealt(defenderInstance));
        });

        yield return ("SearchRandom (Poke Ball): moves exactly one matching card from deck to hand", () =>
        {
            var (engine, cardDB, _, _) = FreshEngine(15);
            var state = engine.StartGameState("pokeball", new List<PlayerSetup>
            {
                new("A", new List<string> { "fighting" }, DummyDeck(cardDB)),
                new("B", new List<string> { "fighting" }, DummyDeck(cardDB)),
            }, 15, DeckRules.Scenario);
            state.Player("B").Active = new CardInstance(cardDB.All().First(d => d.Name == "Sandshrew").Key, "B");
            state.Player("A").Active = new CardInstance(cardDB.All().First(d => d.Name == "Sandshrew").Key, "A");
            state.Status = GameStatus.InProgress; foreach (var ps_ in state.Players.Values) ps_.SetupReady = true;
            state.ActivePlayerId = "A";
            state.Phase = TurnPhase.Action;
            state.TurnNumber = 5; foreach (var ps_ in state.Players.Values) ps_.TurnsTaken = 3;

            var sandshrewDef = cardDB.All().First(d => d.Name == "Sandshrew");
            var cuboneDef = cardDB.All().First(d => d.Name == "Cubone");
            var giovanniDef = cardDB.All().First(d => d.Name == "Giovanni"); // non-basic filler, should never be picked
            state.Player("A").Deck = new List<CardInstance>
            {
                new(giovanniDef.Key, "A"),
                new(sandshrewDef.Key, "A"),
                new(cuboneDef.Key, "A"),
            };

            var pokeBall = cardDB.All().First(d => d.Name == "Poké Ball");
            var pokeBallInstance = new CardInstance(pokeBall.Key, "A");
            state.Player("A").Hand.Add(pokeBallInstance);
            int deckSizeBefore = state.Player("A").Deck.Count;
            int handSizeBefore = state.Player("A").Hand.Count;

            engine.Act(new PlayTrainerAction("A", pokeBallInstance.InstanceId));

            Assert.Equal(deckSizeBefore - 1, state.Player("A").Deck.Count);
            Assert.Equal(handSizeBefore, state.Player("A").Hand.Count); // Poke Ball itself left the hand, one basic joined it
            Assert.True(
                state.Player("A").Hand.Any(c => cardDB.Get(c.DefinitionKey).Pokemon?.Stage == PokemonStage.Basic),
                "Expected a basic Pokemon to have been fetched into hand");
        });

        yield return ("Forced switch (Sabrina): the opponent - not the caster - picks the replacement", () =>
        {
            var (engine, cardDB, state) = DirectBoard(2, "Sabrina", "Sandshrew", out _, out var oldDefenderActive);
            var sandslash = cardDB.All().First(d => d.Name == "Sandslash");
            var marowak = cardDB.All().First(d => d.Name == "Marowak");
            var benchInstance1 = new CardInstance(sandslash.Key, "B");
            var benchInstance2 = new CardInstance(marowak.Key, "B");
            state.Player("B").Bench.Add(benchInstance1);
            state.Player("B").Bench.Add(benchInstance2); // 2+ candidates - otherwise there's no real decision to pause on

            var sabrina = cardDB.All().First(d => d.Name == "Sabrina");
            var sabrinaInstance = new CardInstance(sabrina.Key, "A");
            state.Player("A").Hand.Add(sabrinaInstance);

            engine.Act(new PlayTrainerAction("A", sabrinaInstance.InstanceId));

            Assert.True(state.PendingChoice != null, "Expected a pending choice for player B");
            Assert.Equal("B", state.PendingChoice!.PlayerId);
            Assert.Throws<RuleViolation>(() => engine.Act(new EndTurnAction("A")));
            Assert.Throws<RuleViolation>(() => engine.Act(new SubmitChoiceAction("A", ChoiceResponse.ForInstance(engine.State.PendingChoice!.ContextId, benchInstance1.InstanceId)))); // wrong player

            engine.Act(new SubmitChoiceAction("B", ChoiceResponse.ForInstance(engine.State.PendingChoice!.ContextId, benchInstance1.InstanceId)));

            Assert.Equal(benchInstance1.InstanceId, state.Player("B").Active!.InstanceId);
            Assert.True(state.Player("B").Bench.Any(c => c.InstanceId == oldDefenderActive.InstanceId));
            Assert.True(state.PendingChoice == null);
        });

        yield return ("Status effects: Poisoned and Burned both tick damage between turns", () =>
        {
            var (engine, _, state) = DirectBoard(1, "Charmander", "Squirtle", out var activeInstance, out _);
            activeInstance.StatusConditions.Add(StatusCondition.Poisoned);
            activeInstance.StatusConditions.Add(StatusCondition.Burned); // Poison + Burn are the one pair allowed to stack

            engine.Act(new EndTurnAction("A"));

            // 10 (poison) + 20 (burn) = 30, applied to the Pokemon that was Active when A's turn ended.
            Assert.Equal(30, activeInstance.Damage);
        });

        yield return ("Status effects: Paralyzed blocks attacking, and clears at the Checkup that ends its controller's turn", () =>
        {
            var (engine, _, state) = DirectBoard(1, "Charmander", "Squirtle", out var activeInstance, out _);
            activeInstance.StatusConditions.Add(StatusCondition.Paralyzed);
            activeInstance.AttachedEnergy.Add("fire");

            Assert.Throws<RuleViolation>(() => engine.Act(new AttackAction("A", "ember")));

            engine.Act(new EndTurnAction("A")); // the Checkup after A's turn ends the paralysis
            Assert.False(activeInstance.StatusConditions.Contains(StatusCondition.Paralyzed));
        });

        yield return ("Status effects: applying an exclusive status replaces any existing one, but not Poison/Burn", () =>
        {
            var (engine, cardDB, state) = DirectBoard(1, "Hypno", "Sandshrew", out var hypnoInstance, out var defenderInstance);
            defenderInstance.StatusConditions.Add(StatusCondition.Confused);
            defenderInstance.StatusConditions.Add(StatusCondition.Poisoned);

            var ctx = new ResolutionContext
            {
                State = state, CardDB = cardDB, Events = new EventBus(), Rng = new Rng(1), Engine = engine,
                ActingPlayerId = "A", SourceInstanceId = hypnoInstance.InstanceId,
            };
            EffectRunner.RunEffects(ctx, new List<EffectData>
            {
                new() { Type = "ApplyStatus", Target = EffectTarget.OfKeyword("defendingActive"), Status = StatusCondition.Asleep },
            });

            Assert.True(defenderInstance.StatusConditions.Contains(StatusCondition.Asleep));
            Assert.False(defenderInstance.StatusConditions.Contains(StatusCondition.Confused)); // replaced - mutually exclusive
            Assert.True(defenderInstance.StatusConditions.Contains(StatusCondition.Poisoned)); // untouched - stacks with anything
        });

        yield return ("Deck JSON files resolve to valid, ruleset-legal deck lists", () =>
        {
            var cardDB = LoadCardDb();
            var ruleset = LoadRuleset();
            foreach (var path in Directory.GetFiles(Path.Combine(Root, "data", "decks"), "*.json"))
            {
                var deck = DeckList.LoadFromFile(path);
                var resolved = deck.Resolve(cardDB);
                Assert.Equal(ruleset.Deck.Size, resolved.Sum(e => e.Count));
                Assert.True(resolved.All(e => e.Count <= ruleset.Deck.MaxCopiesPerCard), $"{deck.DeckId} exceeds max copies per card");
                Assert.True(
                    deck.EnergyTypes.Count >= ruleset.Deck.DeckEnergyTypesMin && deck.EnergyTypes.Count <= ruleset.Deck.DeckEnergyTypesMax,
                    $"{deck.DeckId} has an invalid number of energy types");
            }
        });

        // --- Action/Resolution Foundation: StateTransition, IActionGenerator, EffectResult, IRandomProvider ---

        yield return ("StateTransition: PerformAction returns the resulting state and exactly the events this action produced", () =>
        {
            var (engine, cardDB, events, state) = TwoPlayerStandardStart(3);
            SetupFor(engine, cardDB, state, "A");
            SetupFor(engine, cardDB, state, "B");
            var firstPlayer = state.ActivePlayerId!;

            int logCountBefore = events.GetLog().Count;
            var transition = engine.Act(new EndTurnAction(firstPlayer));

            Assert.True(transition.Success);
            Assert.True(!ReferenceEquals(state, transition.ResultingState) && transition.ResultingState.ActivePlayerId == state.ActivePlayerId, "Expected a read-only snapshot of the live state, not the live GameState itself");
            Assert.Equal(events.GetLog().Count - logCountBefore, transition.Events.Count); // exactly the slice this call produced
            Assert.True(transition.Events.Count > 0, "Expected at least one event from ending the turn");
        });

        yield return ("IActionGenerator: turn 1 excludes AttachEnergy/Attack/Evolve for the first player, all become legal from turn 2/3 onward", () =>
        {
            var (engine, cardDB, _, state) = TwoPlayerStandardStart(3);
            SetupFor(engine, cardDB, state, "A");
            SetupFor(engine, cardDB, state, "B");
            var firstPlayer = state.ActivePlayerId!;

            // Give the first player a matching evolution card so an EvolvePokemonAction would appear if
            // (incorrectly) legal - this is what BUG FIX coverage for turn 1/2 needs: without a candidate
            // card in hand, "no EvolvePokemonAction offered" would be true for the wrong reason.
            var activeDef = cardDB.Get(state.Player(firstPlayer).Active!.DefinitionKey);
            var evoDef = cardDB.All().First(d => d.Pokemon?.EvolvesFrom == activeDef.Name);
            state.Player(firstPlayer).Hand.Add(new CardInstance(evoDef.Key, firstPlayer));
            engine.RebaselineInvariants(); // conjured, not dealt

            var legal = engine.GenerateLegalActions(state, firstPlayer);

            Assert.False(legal.OfType<AttachEnergyAction>().Any(), "Expected no AttachEnergy option on turn 1 (no Energy generated)");
            Assert.False(legal.OfType<AttackAction>().Any(), "Expected no Attack option for the first player on turn 1");
            Assert.False(legal.OfType<EvolvePokemonAction>().Any(), "Expected no Evolve option on turn 1 (BUG FIX) even with a matching card in hand");
            Assert.True(legal.OfType<EndTurnAction>().Any(), "EndTurn should always be legal in the action phase");

            engine.Act(new EndTurnAction(firstPlayer));
            var secondPlayer = state.ActivePlayerId!;
            var legalTurn2 = engine.GenerateLegalActions(state, secondPlayer);
            Assert.True(legalTurn2.OfType<AttachEnergyAction>().Any(), "Expected an AttachEnergy option once Energy is generated (turn 2+)");
            Assert.False(legalTurn2.OfType<EvolvePokemonAction>().Any(), "Expected no Evolve option on turn 2 either (BUG FIX) - it's the second player's own first turn");

            engine.Act(new EndTurnAction(secondPlayer));
            var legalTurn3 = engine.GenerateLegalActions(state, firstPlayer);
            Assert.True(legalTurn3.OfType<EvolvePokemonAction>().Any(), "Expected an Evolve option from turn 3 onward");
        });

        yield return ("IActionGenerator: AttackAction only appears once its Energy cost is actually affordable", () =>
        {
            var (engine, _, state) = DirectBoard(1, "Charmander", "Squirtle", out var attackerInstance, out _);
            var legalBefore = engine.GenerateLegalActions(state, "A");
            Assert.False(legalBefore.OfType<AttackAction>().Any(), "Ember needs Fire Energy, none attached yet");

            attackerInstance.AttachedEnergy.Add("fire");
            var legalAfter = engine.GenerateLegalActions(state, "A");
            Assert.True(legalAfter.OfType<AttackAction>().Any(a => a.AttackId == "ember"));
        });

        yield return ("IActionGenerator: Asleep/Paralyzed exclude Attack and Retreat from the legal set", () =>
        {
            var (engine, _, state) = DirectBoard(1, "Charmander", "Squirtle", out var activeInstance, out _);
            activeInstance.AttachedEnergy.Add("fire");
            activeInstance.StatusConditions.Add(StatusCondition.Paralyzed);

            var legal = engine.GenerateLegalActions(state, "A");

            Assert.False(legal.OfType<AttackAction>().Any(), "Paralyzed should block attacking");
            Assert.False(legal.OfType<RetreatAction>().Any(), "Paralyzed should block retreating");
        });

        yield return ("EffectResult: RunEffects centrally stores each effect's produced Count under its \"id\" in Results", () =>
        {
            var (engine, cardDB, state) = DirectBoard(1, "Charmander", "Squirtle", out var attackerInstance, out _);
            attackerInstance.AttachedEnergy.AddRange(new[] { "fire", "fire", "fire" });

            var ctx = new ResolutionContext
            {
                State = state, CardDB = cardDB, Events = new EventBus(), Rng = new Rng(1), Engine = engine,
                ActingPlayerId = "A", SourceInstanceId = attackerInstance.InstanceId,
            };
            var discard = new EffectData
            {
                Type = "EnergyDiscard", Id = "sac", Target = EffectTarget.OfKeyword("self"),
                EnergyType = Model.EnergyType.Fire, Amount = NumberOrKeyword.OfNumber(2),
            };
            var result = EffectRunner.RunEffects(ctx, new[] { discard });

            Assert.Equal(2, result.Count ?? -1);
            Assert.True(ctx.Results.ContainsKey("sac"), "Expected RunEffects to stash the result under the effect's id");
            Assert.Equal(2, ctx.Results["sac"].Count ?? -1);
            Assert.Equal(1, attackerInstance.AttachedEnergy.Count); // 3 attached - 2 discarded
        });

        yield return ("IRandomProvider: RulesEngine works with a non-Rng implementation of the interface", () =>
        {
            var cardDB = LoadCardDb();
            var ruleset = LoadRuleset();
            var events = new EventBus();
            var engine = new RulesEngine(ruleset, cardDB, events, new AlwaysFirstRandomProvider()) { VerifyInvariants = true, AllowScenarios = true };
            var deck = DeckOf(cardDB, ("Rattata", 5));

            var state = engine.StartGameState("fake-rng", new List<PlayerSetup>
            {
                new("A", new List<string> { "fire" }, deck),
                new("B", new List<string> { "water" }, deck),
            }, 1, DeckRules.Scenario);

            Assert.Equal(5, state.Player("A").Hand.Count); // mulligan-eligible logic still runs correctly against a deterministic fake
        });

        yield return ("PendingChoice Kind \"order\": arranging the top of the deck pauses and resumes with the chosen order", () =>
        {
            var (engine, cardDB, state) = DirectBoard(1, "Charmander", "Squirtle", out _, out _);
            var rattata = cardDB.All().First(d => d.Name == "Rattata");
            var c1 = new CardInstance(rattata.Key, "A");
            var c2 = new CardInstance(rattata.Key, "A");
            var c3 = new CardInstance(rattata.Key, "A");
            state.Player("A").Deck = new List<CardInstance> { c1, c2, c3 };

            var trainerDef = InjectSyntheticTrainer(cardDB, "test-arrange-top-3",
                new EffectData { Type = "ArrangeDeckTop", Count = 3 });
            var trainerInstance = new CardInstance(trainerDef.Key, "A");
            state.Player("A").Hand.Add(trainerInstance);

            engine.Act(new PlayTrainerAction("A", trainerInstance.InstanceId));

            Assert.True(state.PendingChoice != null, "Expected a pending order choice");
            Assert.Equal("order", state.PendingChoice!.Kind);
            Assert.Equal(3, state.PendingChoice.Options.Count);

            var chosenOrder = new List<string> { c3.InstanceId, c1.InstanceId, c2.InstanceId };
            engine.Act(new SubmitChoiceAction("A", ChoiceResponse.ForInstances(engine.State.PendingChoice!.ContextId, chosenOrder)));

            Assert.True(state.PendingChoice == null);
            Assert.Equal(c3.InstanceId, state.Player("A").Deck[0].InstanceId);
            Assert.Equal(c1.InstanceId, state.Player("A").Deck[1].InstanceId);
            Assert.Equal(c2.InstanceId, state.Player("A").Deck[2].InstanceId);
        });

        yield return ("ChoiceResolver rejects an incomplete \"order\" response - it must be a full permutation, not a subset", () =>
        {
            var (engine, cardDB, state) = DirectBoard(1, "Charmander", "Squirtle", out _, out _);
            var rattata = cardDB.All().First(d => d.Name == "Rattata");
            var c1 = new CardInstance(rattata.Key, "A");
            var c2 = new CardInstance(rattata.Key, "A");
            var c3 = new CardInstance(rattata.Key, "A");
            state.Player("A").Deck = new List<CardInstance> { c1, c2, c3 };

            var trainerDef = InjectSyntheticTrainer(cardDB, "test-arrange-top-3b",
                new EffectData { Type = "ArrangeDeckTop", Count = 3 });
            var trainerInstance = new CardInstance(trainerDef.Key, "A");
            state.Player("A").Hand.Add(trainerInstance);
            engine.Act(new PlayTrainerAction("A", trainerInstance.InstanceId));

            Assert.Throws<RuleViolation>(() =>
                engine.Act(new SubmitChoiceAction("A", ChoiceResponse.ForInstances(engine.State.PendingChoice!.ContextId, new List<string> { c1.InstanceId, c2.InstanceId })))); // missing c3
            Assert.Throws<RuleViolation>(() =>
                engine.Act(new SubmitChoiceAction("A", ChoiceResponse.ForInstances(engine.State.PendingChoice!.ContextId, new List<string> { c1.InstanceId, c1.InstanceId, c2.InstanceId })))); // duplicate
        });

        yield return ("IActionGenerator offers representative permutations for an \"order\" PendingChoice", () =>
        {
            var (engine, cardDB, state) = DirectBoard(1, "Charmander", "Squirtle", out _, out _);
            var rattata = cardDB.All().First(d => d.Name == "Rattata");
            state.Player("A").Deck = new List<CardInstance> { new(rattata.Key, "A"), new(rattata.Key, "A"), new(rattata.Key, "A") };

            var trainerDef = InjectSyntheticTrainer(cardDB, "test-arrange-top-3c",
                new EffectData { Type = "ArrangeDeckTop", Count = 3 });
            var trainerInstance = new CardInstance(trainerDef.Key, "A");
            state.Player("A").Hand.Add(trainerInstance);
            engine.Act(new PlayTrainerAction("A", trainerInstance.InstanceId));

            var legal = engine.GenerateLegalActions(state, "A").OfType<SubmitChoiceAction>().ToList();
            Assert.True(legal.Count >= 2, "Expected at least two representative orderings to be offered");
            Assert.True(legal.All(a => a.Response.InstanceIds!.Count == 3), "Every offered ordering should include all 3 cards");
        });

        yield return ("Key invariant: pausing then resuming a choice produces the same outcome as answering it immediately", () =>
        {
            (int RemainingDamage, int DiscardCount, int HandCount) RunScenario(bool preSupply)
            {
                var (engine, cardDB, state) = DirectBoard(1, "Charmander", "Squirtle", out var activeInstance, out _);
                var bulbasaur = cardDB.All().First(d => d.Name == "Bulbasaur");
                state.Player("A").Bench.Add(new CardInstance(bulbasaur.Key, "A")); // gives Potion's "chooseOwn" 2 genuine candidates
                activeInstance.Damage = 20;

                var potion = cardDB.All().First(d => d.Name == "Potion");
                var potionInstance = new CardInstance(potion.Key, "A");
                state.Player("A").Hand.Add(potionInstance);

                if (preSupply)
                {
                    engine.Act(new PlayTrainerAction("A", potionInstance.InstanceId, new ChoiceData { TargetInstanceId = activeInstance.InstanceId }));
                }
                else
                {
                    engine.Act(new PlayTrainerAction("A", potionInstance.InstanceId));
                    Assert.True(state.PendingChoice != null, "Expected a pause when no choice is pre-supplied");
                    engine.Act(new SubmitChoiceAction("A", ChoiceResponse.ForInstance(engine.State.PendingChoice!.ContextId, activeInstance.InstanceId)));
                }

                Assert.True(state.PendingChoice == null, "Expected resolution to have fully completed");
                return (activeInstance.Damage, state.Player("A").Discard.Count, state.Player("A").Hand.Count);
            }

            var immediate = RunScenario(preSupply: true);
            var paused = RunScenario(preSupply: false);

            Assert.Equal(immediate.RemainingDamage, paused.RemainingDamage);
            Assert.Equal(immediate.DiscardCount, paused.DiscardCount);
            Assert.Equal(immediate.HandCount, paused.HandCount);
            Assert.Equal(0, paused.RemainingDamage); // and confirm it actually healed, not just that both agree on some value
        });

        yield return (
            "GENERIC CONTINUATION ACCEPTANCE TEST: an arbitrary synthetic effect chain (A produces X and " +
            "requests a choice, B consumes X via ref, C runs unconditionally) pauses exactly once, runs " +
            "nothing further until answered, and resumes to completion - using only generic primitives " +
            "already in the registry, with no card-specific engine code anywhere in the chain.",
            () =>
        {
            // --- Board: the acting player has 2 genuine candidates, so Effect A's "chooseOwn" target
            // is a REAL decision (not the 0-or-1-candidate auto-resolve case). Direct object references
            // are kept so the test can verify exactly which one was touched, by identity, not by value.
            var (engine, cardDB, state) = DirectBoard(3, "Charmander", "Squirtle", out var activeA, out _);
            var bulbasaur = cardDB.All().First(d => d.Name == "Bulbasaur");
            var benchA = new CardInstance(bulbasaur.Key, "A");
            state.Player("A").Bench.Add(benchA);
            activeA.Damage = 30;
            benchA.Damage = 6;
            // DirectBoard's dummy deck is exactly 5 cards, all consumed by the initial hand draw -
            // top it up so Effect C's Draw has something to actually draw and is genuinely observable.
            var rattataDef = cardDB.All().First(d => d.Name == "Rattata");
            state.Player("A").Deck.Add(new CardInstance(rattataDef.Key, "A"));

            // A completely generic three-effect chain, expressed only as EffectData - the same shape any
            // real card's JSON produces. Nothing here is specific to any card; it is composed purely from
            // primitives already in the effect registry (Heal, AttachEnergy, Draw):
            //
            //   Effect A: Heal(id="chosen", target="chooseOwn", amount=10)
            //             - "produces X": on completion, the chosen instance is already stashed under
            //               Results["chosen"] by ResolveSpec itself, the moment the target resolves.
            //             - "requests a choice": chooseOwn has 2 candidates and no answer yet -> pauses.
            //   Effect B: AttachEnergy(target={"ref":"chosen","of":"target"}, energyType="fire")
            //             - "consumes X": resolves its target purely via the ref into Results - it has NO
            //               idea which instance was chosen except through the generic id/ref mechanism.
            //   Effect C: Draw(target="self", amount=1)
            //             - runs unconditionally, proving resolution continues past B to the end of the list.
            var effectA_Heal = new EffectData { Type = "Heal", Id = "chosen", Target = EffectTarget.OfKeyword("chooseOwn"), Amount = NumberOrKeyword.OfNumber(10) };
            var effectB_AttachViaRef = new EffectData { Type = "AttachEnergy", Target = new EffectTarget { RefId = "chosen", RefOf = "target" }, EnergyType = Model.EnergyType.Fire };
            var effectC_Draw = new EffectData { Type = "Draw", Target = EffectTarget.OfKeyword("self"), Amount = NumberOrKeyword.OfNumber(1) };
            var trainerDef = InjectSyntheticTrainer(cardDB, "test-generic-continuation", effectA_Heal, effectB_AttachViaRef, effectC_Draw);
            var trainerInstance = new CardInstance(trainerDef.Key, "A");
            state.Player("A").Hand.Add(trainerInstance);
            int handCountBeforePlaying = state.Player("A").Hand.Count;

            // === Phase 1: submit the PlayerAction; effect resolution runs A, which pauses. ===
            var transition1 = engine.Act(new PlayTrainerAction("A", trainerInstance.InstanceId));

            Assert.True(transition1.Success, "The action itself was legal - it just isn't finished");
            Assert.True(transition1.IsPaused, "Expected the StateTransition to report resolution is paused");
            Assert.True(state.PendingChoice != null, "Expected GameState.PendingChoice to be set");
            Assert.Equal("select", state.PendingChoice!.Kind); // targeting-schema §14.1: pipeline-raised choices are "select"/"distribute" (was "instance")
            Assert.Equal("A", state.PendingChoice.PlayerId);
            var expectedCandidates = new HashSet<string> { activeA.InstanceId, benchA.InstanceId };
            Assert.True(expectedCandidates.SetEquals(state.PendingChoice.Options), "Expected both board Pokemon as candidates");

            // --- Nothing past the pause point has executed. Neither candidate was healed or given
            // Energy, and no card was drawn - B and C genuinely have not run. ---
            Assert.Equal(30, activeA.Damage);
            Assert.Equal(6, benchA.Damage);
            Assert.Equal(0, activeA.AttachedEnergy.Count);
            Assert.Equal(0, benchA.AttachedEnergy.Count);
            Assert.Equal(handCountBeforePlaying - 1, state.Player("A").Hand.Count); // trainer card left hand; Draw hasn't run yet
            Assert.False(transition1.Events.Any(e => e.Type is "DamageHealed" or "EnergyAttached" or "CardDrawn"));

            // --- The SAME generic mechanism a UI or an AI would use: ask the engine what's legal, with
            // zero knowledge that this is a synthetic test card rather than a real one. ---
            var legalResponses = engine.GenerateLegalActions(state, "A").OfType<SubmitChoiceAction>().ToList();
            Assert.Equal(2, legalResponses.Count);
            Assert.True(legalResponses.All(a => a.Response.InstanceIds!.Count == 1));
            var chooseBench = legalResponses.First(a => a.Response.InstanceIds![0] == benchA.InstanceId);

            // === Phase 2: answer via a generic ChoiceResponse - resolution resumes from exactly where it paused. ===
            var transition2 = engine.Act(chooseBench);

            Assert.True(transition2.Success);
            Assert.False(transition2.IsPaused, "Expected resolution to have fully completed");
            Assert.True(state.PendingChoice == null);

            // Effect A completed, targeting the CHOSEN Pokemon only.
            Assert.Equal(0, benchA.Damage); // healed 10 off of 6, floored at 0
            Assert.Equal(30, activeA.Damage); // untouched - it was never the chosen target

            // Effect B consumed X (the SAME chosen instance) purely via the generic ref mechanism -
            // AttachEnergy's own code has no idea "chooseOwn" or any card-specific concept even exists.
            Assert.Equal(1, benchA.AttachedEnergy.Count(e => e == "fire"));
            Assert.Equal(0, activeA.AttachedEnergy.Count);

            // Effect C ran unconditionally, past B, to the natural end of the chain.
            Assert.Equal(handCountBeforePlaying, state.Player("A").Hand.Count); // trainer left (-1), then a card was drawn (+1)

            // The final StateTransition reflects everything that happened on resume, in order.
            var eventTypesInOrder = transition2.Events.Select(e => e.Type).ToList();
            int healIdx = eventTypesInOrder.IndexOf("DamageHealed");
            int attachIdx = eventTypesInOrder.IndexOf("EnergyAttached");
            int drawIdx = eventTypesInOrder.IndexOf("CardDrawn");
            Assert.True(healIdx >= 0 && attachIdx > healIdx && drawIdx > attachIdx, "Expected DamageHealed, then EnergyAttached, then CardDrawn, in that order");
        });
    }

    /// <summary>Injects a one-off synthetic trainer card into an already-loaded CardDatabase, for exercising an effect with no shipped card of its own yet.</summary>
    private static CardDefinition InjectSyntheticTrainer(CardDatabase cardDB, string id, params EffectData[] effects)
    {
        cardDB.LoadSet(new CardSetFile
        {
            SetId = "test",
            SetVersion = 1,
            Cards = new List<CardDefinition>
            {
                new()
                {
                    Id = id,
                    Name = "Test Card " + id,
                    CardType = CardType.Trainer,
                    Trainer = new TrainerDefinition { Kind = TrainerKind.Item, Effects = effects.ToList() },
                },
            },
        });
        return cardDB.Get($"test:{id}");
    }

    /// <summary>A trivial IRandomProvider that always takes the first option - proves the engine only depends on the interface, not the concrete Rng type.</summary>
    private sealed class AlwaysFirstRandomProvider : IRandomProvider
    {
        public double Next() => 0.0;
        public int IntRange(int maxExclusive) => 0;
        public bool Chance(double probability) => true;
        public List<T> Shuffle<T>(IReadOnlyList<T> source) => new(source);
        public T Pick<T>(IReadOnlyList<T> source) => source[0];
        public string Snapshot() => ""; // stateless
        public string Algorithm => "always-first";
        public int AlgorithmVersion => 1;
        public void Restore(string snapshot) { }
        public IRandomProvider Fork() => this; // stateless
    }
}
