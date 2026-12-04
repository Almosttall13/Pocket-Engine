using PocketEngine.Actions;
using PocketEngine.Continuations;
using PocketEngine.Effects;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;

namespace PocketEngine.Engine;

/// <summary>Starting a game: validating and dealing the decks, the mulligan, the opening hand and the setup placement.</summary>
public sealed partial class RulesEngine
{
    /// <summary>
    /// Starts a game. Everything it is given is checked first (<see cref="SetupValidator"/>) and a setup with any problem is refused whole, with every problem listed,
    /// before a single card is dealt or random number drawn: exactly two players with distinct ids, known Pokemon / Trainer cards, valid Energy types and - under
    /// <see cref="DeckRules.Standard"/> - decks of the ruleset's size with no more than its limit of copies of a name.
    /// </summary>
    /// <remarks>It returns nothing, on purpose: the only view it could hand back by default is the whole table, and a server that forwarded that as-is would show every hidden card. Ask <see cref="ViewFor"/> for each player.</remarks>
    public void StartGame(string gameId, List<PlayerSetup> players, long seed, DeckRules rules = DeckRules.Standard) =>
        StartGameState(gameId, players, seed, rules);

    /// <summary><see cref="StartGame"/> for code that arranges the live game afterwards (tests, tools in this assembly's friends): returns the mutable state.</summary>
    internal GameState StartGameState(string gameId, List<PlayerSetup> players, long seed, DeckRules rules = DeckRules.Standard) =>
        Exclusively(nameof(StartGame), () => StartGameNow(gameId, players, seed, rules));

    private GameState StartGameNow(string gameId, List<PlayerSetup> players, long seed, DeckRules rules)
    {
        if (rules == DeckRules.Scenario && !AllowScenarios)
            throw new RuleViolation("This engine does not allow scenario games (DeckRules.Scenario is for tests and tools: set RulesEngine.AllowScenarios to use it)", "SCENARIO_NOT_ALLOWED");
        var problems = SetupValidator.Validate(_ruleset, _cardDB, players, rules);
        if (problems.Count > 0)
            throw new RuleViolation(string.Join("; ", problems.Select(p => p.Message)), problems[0].Code) { Details = problems.Select(p => $"{p.Code}: {p.Message}").ToList() };

        // Where the random stream stands before the game draws from it: what a replay restores to start the same game.
        var rngAtStart = _rng.Snapshot();
        var playerStates = new Dictionary<string, PlayerState>();
        int instanceSequence = 0;
        foreach (var p in players)
        {
            var built = BuildDeck(p.PlayerId, p.DeckList, ref instanceSequence);
            var ps = new PlayerState(p.PlayerId, p.EnergyTypes)
            {
                // The register is written from the cards as built, BEFORE dealing, so the first check of the game is that dealing them lost nothing.
                CardRegister = built.Select(c => new CardRef(c.InstanceId, c.DefinitionKey)).OrderBy(c => c.InstanceId, StringComparer.Ordinal).ToList(),
                // Ids were handed out in a random order (BuildDeck), and the deck is shuffled again independently: neither "ci-5 and ci-6 are the same card"
                // nor "ci-5 comes before ci-6" tells a viewer anything about the deck.
                Deck = _rng.Shuffle(built),
            };
            playerStates[p.PlayerId] = ps;
        }

        State = new GameState(gameId, _ruleset.RulesetId, playerStates, seed) { InstanceSequence = instanceSequence, Scenario = rules == DeckRules.Scenario };
        _fault = null; // a new game replaces whatever a failed resolution left behind

        foreach (var ps in playerStates.Values) DrawInitialHand(ps);

        var ids = playerStates.Keys.ToList();
        var turnOrder = _rng.Chance(0.5) ? ids : Enumerable.Reverse(ids).ToList();
        State.TurnOrder = turnOrder;
        State.Status = GameStatus.Setup;
        // `Scenario` is left out (null) for a real game: it is the normal case, and its events are byte-identical to before
        _events.Emit(new GameStarted(gameId, players.Select(p => p.PlayerId).ToList(), turnOrder[0], Scenario: rules == DeckRules.Scenario ? true : null));
        _monitor.Reset();
        // Dealing must have put every card of every deck list on the table - checked always, not only under VerifyInvariants: a mistake here is a mistake in the game's foundations.
        var dealt = GameInvariants.Check(State, _cardDB, _ruleset, MaxHpOf).Where(m => m.Contains("card register")).ToList();
        if (dealt.Count > 0) throw new InvariantViolation(dealt, "after dealing");
        VerifyAfter("after StartGame", _events.Count, history: false);
        _recorder = RecordActions && rules != DeckRules.Scenario ? ActionRecorder.ForNewGame(gameId, players, seed, rules, rngAtStart) : null;
        return State;
    }

    /// <summary>
    /// The deck list's cards as instances. Ids are assigned AFTER shuffling the list's cards, so an id carries no information about the card (ids handed out
    /// in deck-list order made equal cards neighbours: seeing ci-3 drawn showed that ci-1..ci-4 were copies of it).
    /// </summary>
    private List<CardInstance> BuildDeck(string playerId, List<DeckListEntry> deckList, ref int instanceSequence)
    {
        var keys = new List<string>();
        foreach (var entry in deckList)
            for (int i = 0; i < entry.Count; i++) keys.Add(entry.Key);
        var instances = new List<CardInstance>();
        foreach (var key in _rng.Shuffle(keys))
            instances.Add(CardInstance.Restore($"ci-{++instanceSequence}", key, playerId));
        return instances;
    }

    private void DrawInitialHand(PlayerState playerState)
    {
        int handSize = _ruleset.Deck.StartingHandSize;
        bool mulliganRequiresBasic = _ruleset.Deck.MulliganRequiresBasicPokemon;
        int attempts = 0;
        while (attempts < 50)
        {
            attempts++;
            var hand = playerState.Deck.Take(handSize).ToList();
            playerState.Deck.RemoveRange(0, Math.Min(handSize, playerState.Deck.Count));
            bool hasBasic = hand.Any(instance => _cardDB.Get(instance.DefinitionKey).Pokemon?.Stage == PokemonStage.Basic);
            if (hasBasic || !mulliganRequiresBasic)
            {
                playerState.Hand = hand;
                return;
            }
            // Mulligan: shuffle hand back in and redraw.
            var combined = new List<CardInstance>(playerState.Deck);
            combined.AddRange(hand);
            playerState.Deck = _rng.Shuffle(combined);
            _events.Emit(new Mulligan(PlayerId: playerState.PlayerId, Attempt: attempts));
        }
        throw new InvalidOperationException("Could not draw a legal opening hand: StartGame's validation (NO_BASIC_IN_DECK) should have refused this deck before anything was dealt");
    }

    /// <summary>
    /// Setup-phase action: each player secretly places their opening board - exactly one Active and up to BenchSize Benched Pokemon, all Basic and all from their
    /// hand. A player may do this once. The whole placement is checked before anything moves, so a refused placement leaves the hand and board exactly as they were
    /// (nothing is half-placed, nothing is silently truncated): too many Benched Pokemon is an error, not "the first three".
    /// </summary>
    private Refusal? AdmitSetupPlacement(SetupPlacementAction action)
    {
        if (State.Status != GameStatus.Setup) return new Refusal("Not in setup phase", "NOT_IN_SETUP");
        if (action.PlayerId == null || !State.Players.TryGetValue(action.PlayerId, out var player))
            return new Refusal($"Unknown player '{action.PlayerId}'", "UNKNOWN_PLAYER");
        if (player.SetupReady) return new Refusal($"{player.PlayerId} has already placed their opening board", "SETUP_ALREADY_SUBMITTED");

        if (string.IsNullOrEmpty(action.ActiveInstanceId)) return new Refusal("Setup needs exactly one Active Pokemon", "SETUP_NO_ACTIVE", ActionValidation.Incomplete("response.active.required"));
        var bench = action.BenchInstanceIds;
        if (bench == null) return new Refusal("Setup needs a Bench list (it may be empty)", "SETUP_INVALID", ActionValidation.Incomplete("response.bench.required"));
        if (bench.Count > _ruleset.Board.BenchSize)
            return new Refusal($"Setup places {bench.Count} Benched Pokemon; the Bench holds at most {_ruleset.Board.BenchSize}", "SETUP_BENCH_TOO_LARGE", ActionValidation.Illegal("response.bench.limit", new ValidationNumber("maximum", _ruleset.Board.BenchSize), new ValidationNumber("actual", bench.Count)));

        var chosenIds = new List<string> { action.ActiveInstanceId };
        chosenIds.AddRange(bench);
        var duplicate = chosenIds.GroupBy(id => id, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (duplicate != null) return new Refusal($"Card {duplicate.Key} is placed more than once", "SETUP_DUPLICATE_CARD", ActionValidation.Illegal("response.duplicate"));

        foreach (var id in chosenIds)
        {
            var card = player.Hand.FirstOrDefault(c => c.InstanceId == id);
            if (card == null) return new Refusal($"Card {id} not in hand", "SETUP_CARD_NOT_IN_HAND", ActionValidation.Illegal("response.card"));
            if (_cardDB.Get(card.DefinitionKey).Pokemon?.Stage != PokemonStage.Basic)
                return new Refusal($"Only Basic Pokemon may be placed at setup ({_cardDB.Get(card.DefinitionKey).Name} is not)", "SETUP_NOT_BASIC", ActionValidation.Illegal("response.basic.required"));
        }
        return null;
    }

    private void ApplySetupPlacement(SetupPlacementAction action)
    {
        var player = State.Player(action.PlayerId);
        var bench = action.BenchInstanceIds!;
        CardInstance TakeFromHand(string instanceId)
        {
            int idx = player.Hand.FindIndex(c => c.InstanceId == instanceId);
            var instance = player.Hand[idx];
            player.Hand.RemoveAt(idx);
            instance.TurnPlayed = 0;
            return instance;
        }

        player.Active = TakeFromHand(action.ActiveInstanceId);
        foreach (var id in bench) player.Bench.Add(TakeFromHand(id));

        player.SetupReady = true;
        _events.Emit(SetupPlacement.Of(action.PlayerId, action.ActiveInstanceId, action.BenchInstanceIds!));

        if (State.Players.Values.All(p => p.SetupReady))
        {
            State.Status = GameStatus.InProgress;
            _events.Emit(new BoardRevealed(State.TurnOrder.Select(id => State.Players[id]).Select(p => new Dictionary<string, object?>
            {
                ["playerId"] = p.PlayerId, ["activeInstanceId"] = p.Active!.InstanceId, ["benchInstanceIds"] = p.Bench.Select(b => b.InstanceId).ToList(),
            }).ToList()));
            if (_ruleset.Turn.EnergyPreview) EnergyZone.RollInitial(State, _rng, _events); // both Zones show their first Energy before turn 1
            _ctx.Turns.StartTurn(State.TurnOrder[0]);
        }
    }
}
