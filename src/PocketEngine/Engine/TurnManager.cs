using PocketEngine.Actions;
using PocketEngine.Continuations;
using PocketEngine.Effects;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;

namespace PocketEngine.Engine;

/// <summary>The turn lifecycle: starting a turn (Energy Zone, draw), ending one, and the Pokemon Checkup between turns.</summary>
internal sealed class TurnManager : ITurnFlow
{
    private readonly IGameStateSource _game;
    private readonly Ruleset _ruleset;
    private readonly EventBus _events;
    private readonly IRandomProvider _rng;
    private readonly ContextFactory _contexts;
    private readonly IWorkScheduler _work;
    private readonly IDamageSink _damage;
    private readonly IGameEnd _end;

    public TurnManager(IGameStateSource game, Ruleset ruleset, EventBus events, IRandomProvider rng, ContextFactory contexts, IWorkScheduler work, IDamageSink damage, IGameEnd end)
    { _game = game; _ruleset = ruleset; _events = events; _rng = rng; _contexts = contexts; _work = work; _damage = damage; _end = end; }

    private GameState State => _game.State;

    internal void StartTurn(string playerId)
    {
        var player = State.Player(playerId);
        State.ActivePlayerId = playerId;
        State.TurnNumber += 1;
        player.TurnsTaken += 1;
        player.EnergyAttachedThisTurn = 0;
        player.RetreatsThisTurn = 0;
        player.SupportersPlayedThisTurn = 0;
        player.StadiumsPlayedThisTurn = 0;
        player.RerollAbilitiesUsedThisTurn.Clear();
        bool generatesEnergy = !FirstTurnLimits.BlocksEnergy(_ruleset.Turn, State.TurnNumber);
        bool previewAdvanced = false;
        if (_ruleset.Turn.EnergyPreview)
        {
            // The Zone makes what its preview showed, then the preview is rolled again (EnergyZone). A turn that generates nothing (the first player's turn 1) leaves it as it was.
            // Each extra Energy of an `energyPerTurn` above 1 is made the same way, so the preview that is left is the one after the last.
            player.NextEnergy = null;
            player.QueuedEnergy.Clear();
            if (generatesEnergy && player.EnergyTypes.Count > 0)
            {
                player.NextEnergy = EnergyZone.Take(player, _rng);
                for (int i = 1; i < _ruleset.Turn.EnergyPerTurn; i++) player.QueuedEnergy.Add(EnergyZone.Take(player, _rng)!);
                previewAdvanced = true;
            }
        }
        else
        {
            player.NextEnergy = generatesEnergy && player.EnergyTypes.Count > 0 ? player.NextEnergyOverride ?? _rng.Pick(player.EnergyTypes) : null;
            if (generatesEnergy) player.NextEnergyOverride = null; // (used up by the Energy it changed)
            player.QueuedEnergy.Clear();
            if (player.NextEnergy != null)
                for (int i = 1; i < _ruleset.Turn.EnergyPerTurn; i++) player.QueuedEnergy.Add(_rng.Pick(player.EnergyTypes));
        }
        foreach (var instance in player.AllBoardPokemon())
        {
            instance.AbilitiesUsedThisTurn.Clear();
            // Paralysis is NOT cleared here: it must still bind its controller through this whole turn. It ends at the Pokemon Checkup
            // after that turn (see ResolveBetweenTurns).
        }
        State.Phase = TurnPhase.Draw;
        _events.Emit(new TurnStarted(PlayerId: playerId, TurnNumber: State.TurnNumber, EnergyGenerated: player.NextEnergy, ExtraEnergyGenerated: player.QueuedEnergy.Count > 0 ? player.QueuedEnergy.ToList() : null));
        if (previewAdvanced) EnergyZone.Announce(player, _events, EnergyZone.CauseGenerated);

        bool skipDraw = FirstTurnLimits.BlocksDraw(_ruleset.Turn, State.TurnNumber);
        if (!skipDraw) DrawCard(playerId);
        if (State.Status == GameStatus.Finished) return; // drawing from an empty deck can end the game

        State.Phase = TurnPhase.Action;
        _events.Emit(new PhaseChanged(PlayerId: playerId, Phase: TurnPhase.Action));
        FireForEveryPokemon(ReactionEvents.StartOfTurn, playerId); // "At the beginning of your turn, ..."
    }

    /// <summary>"At the end of each player's turn, that player ..." (Hiking Trail, Soothing Shore): the Stadium's `endOfTurn` effects, run as the player whose turn it was. They cannot ask for a choice.</summary>
    private void RunStadiumEndOfTurn(string turnPlayerId)
    {
        var read = _contexts.Read(State, turnPlayerId);
        if (State.StadiumInPlay is not { } stadium || read.CardDB.Get(stadium.DefinitionKey).Trainer?.EndOfTurn is not { Count: > 0 } effects) return;
        var ctx = read with { DeclaredOrigin = EffectOrigin.Ability, ReasonOverride = DamageReason.Other };
        _events.Emit(new StadiumTriggered(PlayerId: turnPlayerId, InstanceId: stadium.InstanceId, Event: "endOfTurn"));
        // Between turns there is nothing to resume into: a knockout in here holds its promotion until the effects are over (nested mode, as in a FlipCoins branch).
        EffectResult last; IReadOnlyList<EffectData>? remaining;
        ctx.Engine.BeginNestedEffects();
        try { (last, remaining) = EffectRunner.RunEffectsResumable(ctx, effects); }
        catch { ctx.Engine.EndNestedEffects(completed: false); throw; }
        ctx.Engine.EndNestedEffects(completed: true);
        if (last.IsPaused || remaining is { Count: > 0 }) throw new NotSupportedException("A Stadium's end-of-turn effects cannot ask for a choice: they run between turns.");
    }

    /// <summary>Announces a turn-boundary event to every Pokemon in play (both players, in turn order); each reaction decides for itself whether it cares about `turnPlayerId`'s turn (`eventTurn`).</summary>
    private void FireForEveryPokemon(string eventName, string turnPlayerId)
    {
        foreach (var p in InTurnOrder())
            foreach (var pokemon in p.AllBoardPokemon().ToList())
            {
                if (State.Status == GameStatus.Finished) return;
                Reactions.Fire(_contexts.Read(State, p.PlayerId, pokemon.InstanceId), new ReactionEvent(eventName, pokemon.InstanceId, TurnPlayerId: turnPlayerId));
            }
        if (State.Status == GameStatus.Finished) return;
        // Then the reactions left on a spot (Meowscarada ex, Armaldo): they hear the same turn-boundary events, on whoever is in the spot now.
        Reactions.FireSpots(_contexts.Read(State, turnPlayerId), eventName, turnPlayerId);
    }

    /// <summary>The frame that starts the next turn: a game decided during the last turn does not start another.</summary>
    internal void OnStartTurnFrame(string playerId)
    {
        if (_end.SettleGameEnd()) return;
        // The turn limit: the turns played so far include the one just finished and its Checkup, so a win on that turn has already been settled above.
        if (_ruleset.Turn.MaxTurns is { } limit && State.TurnNumber >= limit) { _end.FinishGame(null, WinReason.TurnLimit); return; }
        StartTurn(playerId);
    }

    public bool IsGlobalFirstTurn() => State.TurnNumber == 1;

    public void DrawCard(string playerId)
    {
        var player = State.Player(playerId);
        // A full hand (ruleset `hand`): a draw that cannot be taken is not an attempt on an empty deck, so it never loses the game.
        if (_ruleset.HandLimit is { } limit && player.Hand.Count >= limit)
        {
            if (_ruleset.Hand!.DrawAtLimit == HandConfig.Stop || player.Deck.Count == 0) { _events.Emit(new DrawBlockedHandFull(PlayerId: playerId, Limit: limit)); return; }
            var overflow = player.Deck[0];
            player.Deck.RemoveAt(0);
            player.Discard.Add(overflow);
            _events.Emit(new DrawDiscardedHandFull(PlayerId: playerId, InstanceId: overflow.InstanceId, DefinitionKey: overflow.DefinitionKey, Limit: limit));
            return;
        }
        if (player.Deck.Count == 0)
        {
            _events.Emit(new DrawFailedEmptyDeck(PlayerId: playerId));
            if ((_ruleset.Win.MillingIsLoss || _ruleset.Win.DrawingFromEmptyDeckIsLoss) && State.Status == GameStatus.InProgress) _end.FinishGame(State.OpponentOf(playerId).PlayerId, WinReason.DeckEmpty); // attempting to draw from an empty deck loses
            return;
        }
        var instance = player.Deck[0];
        player.Deck.RemoveAt(0);
        player.AddToHand(instance, _ruleset.HandLimit); // (room was checked above)
        _events.Emit(CardDrawn.Of(playerId, instance.InstanceId));
    }

    /// <summary>Ends `playerId`'s turn. What follows - Checkup, end-of-turn reactions, the next turn - is one frame (<see cref="TurnEndFrame"/>) that waits behind any choice the checkup raises.</summary>
    internal Refusal? AdmitEndTurn(EndTurnAction action) =>
        action.PlayerId != State.ActivePlayerId ? new Refusal("Not this player's turn", "NOT_YOUR_TURN") : null;

    public void ScheduleEndTurn(string playerId)
    {
        _events.Emit(new TurnEnded(PlayerId: playerId));
        _work.Defer(new TurnEndFrame(playerId));
    }

    /// <summary>Both players in turn order - never the dictionary's order, which is an accident of how the game was built and decides the coin sequence.</summary>
    private IEnumerable<PlayerState> InTurnOrder() => State.TurnOrder.Select(id => State.Players[id]).ToList();

    /// <summary>
    /// Between turns, in the order the rules give: first the END OF THE TURN - every "at the end of the turn" effect (`endOfTurn` Reactions such as Lum Berry, then the
    /// Stadium's end-of-turn effects such as Hiking Trail and Soothing Shore) - and only then the Pokemon Checkup (Poison, Burn, the recovery coins, Paralysis ending, then
    /// the `pokemonCheckup` Reactions). So Lum Berry cures a Poisoned Pokemon before the Poison would hurt it, and Soothing Shore's heal lands before the Checkup's damage.
    /// </summary>
    internal void RunTurnEnd(string playerId)
    {
        FireForEveryPokemon(ReactionEvents.EndOfTurn, playerId);
        if (State.Status == GameStatus.Finished) return;
        RunStadiumEndOfTurn(playerId);
        if (_end.SettleGameEnd()) return; // the end of the turn decided the game: there is no Checkup after it

        ResolveBetweenTurns(playerId);
        if (_end.SettleGameEnd()) return; // the Checkup is over (both players' status damage counts together): if it decided the game, nothing else happens
        FireForEveryPokemon(ReactionEvents.PokemonCheckup, playerId);
        if (State.Status == GameStatus.Finished) return;
        // The next turn starts after everything deferred above (a between-turns knockout's promotion, ...) has been resolved.
        _work.Defer(new StartTurnFrame(State.OpponentOf(playerId).PlayerId));
    }

    /// <summary>
    /// Applies Poison/Burn damage and rolls the Asleep/Burned recovery coin
    /// flips for both players' Active Pokemon, once per turn boundary. Only
    /// Active Pokemon are checked since status conditions are cleared the
    /// moment a Pokemon leaves the Active spot (see StatusConditions.ClearOnBench).
    /// Paralyzed recovers here too, but only for the player whose turn JUST ENDED: a Pokemon paralyzed
    /// during the opponent's turn cannot attack or retreat through its owner's whole next turn, and
    /// recovers at the Checkup after it (Game-Rules.md, "Paralyzed").
    /// </summary>
    internal void ResolveBetweenTurns(string endingPlayerId)
    {
        var rules = _ruleset.StatusConditions;
        foreach (var player in InTurnOrder())
        {
            var instance = player.Active;
            if (instance == null) continue;

            // The order is the rulebook's: Poison, then Burn, then the Asleep coins, then Paralysis. After each damage step the Pokemon may be gone (Knocked Out and replaced, or the game
            // ended), and then nothing more happens to it - no Burn damage, no recovery coins.
            if (instance.StatusConditions.Contains(StatusCondition.Poisoned))
                _damage.ApplyDamage(player.PlayerId, instance.InstanceId, StatusDamage(player, instance, StatusCondition.Poisoned, instance.PoisonDamage > 0 ? instance.PoisonDamage : rules.PoisonDamage), reason: DamageReason.Poison);
            if (State.Status == GameStatus.Finished) return;
            if (!StillActive(player, instance)) continue;

            if (instance.StatusConditions.Contains(StatusCondition.Burned))
            {
                _damage.ApplyDamage(player.PlayerId, instance.InstanceId, StatusDamage(player, instance, StatusCondition.Burned, rules.BurnDamage), reason: DamageReason.Burn);
                if (State.Status == GameStatus.Finished) return;
                if (StillActive(player, instance)) FlipToRecover(player, instance, StatusCondition.Burned, 1);
            }

            if (StillActive(player, instance) && instance.StatusConditions.Contains(StatusCondition.Asleep))
                FlipToRecover(player, instance, StatusCondition.Asleep, Math.Max(1, instance.AsleepRecoveryCoins));

            // Paralysis has now lasted through its controller's turn (no coin flip - it always ends).
            if (player.PlayerId == endingPlayerId && StillActive(player, instance) && instance.StatusConditions.Contains(StatusCondition.Paralyzed))
                ClearStatus(player, instance, StatusCondition.Paralyzed);
        }
    }

    /// <summary>The Checkup damage of a Special Condition: the ruleset's amount (or the Pokemon's own Poison amount, Mega Victreebel ex) plus what standing effects add (Nihilego's More Poison, once per Nihilego), never below zero.</summary>
    private int StatusDamage(PlayerState player, CardInstance instance, StatusCondition status, int baseAmount) =>
        Math.Max(0, baseAmount + Modifiers.StatusDamageBonus(_contexts.Read(State, player.PlayerId, instance.InstanceId), instance, status));

    private static bool StillActive(PlayerState player, CardInstance instance) => player.Active?.InstanceId == instance.InstanceId;

    /// <summary>
    /// The recovery coins for Burned (one) or Asleep (one, or more when a card says so: <see cref="CardInstance.AsleepRecoveryCoins"/>). Every coin is flipped (none skipped after a tails)
    /// so the random stream does not depend on the results; the condition ends only when all are heads.
    /// </summary>
    private void FlipToRecover(PlayerState player, CardInstance instance, StatusCondition status, int coins)
    {
        var results = new bool[coins];
        for (int coin = 0; coin < coins; coin++) results[coin] = _rng.Chance(_ruleset.StatusConditions.RecoveryCoinChance);
        bool recovered = results.All(heads => heads);
        _events.Emit(new RecoveryCoinsFlipped(PlayerId: player.PlayerId, InstanceId: instance.InstanceId, Status: status.Camel(), Results: results, Recovered: recovered));
        if (recovered) ClearStatus(player, instance, status);
    }

    private void ClearStatus(PlayerState player, CardInstance instance, StatusCondition status)
    {
        instance.RemoveStatus(status);
        _events.Emit(new StatusCleared(PlayerId: player.PlayerId, InstanceId: instance.InstanceId, Status: status.Camel()));
    }
}
