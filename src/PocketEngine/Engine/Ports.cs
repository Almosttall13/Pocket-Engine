using PocketEngine.Actions;
using PocketEngine.Continuations;
using PocketEngine.Effects;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Engine;

// The capabilities the engine's parts ask of each other. A part is given the ones it needs (constructor parameters) and nothing else, so what it can reach is
// readable from its constructor. EngineContext (the composition root, used only by the facade) is the one place that knows who provides which.

/// <summary>The CURRENT game. StartGame and Load replace it, so no part keeps its own copy: it reads this each time.</summary>
internal interface IGameStateSource { GameState State { get; } }

internal sealed class GameStateHolder : IGameStateSource
{
    public GameState State { get; set; } = null!;
}

/// <summary>Pausing and queueing work (provided by <see cref="EffectRuntime"/>): "do this next", "ask this, and give the answer to that frame".</summary>
internal interface IWorkScheduler
{
    void Defer(Continuation frame);
    void CommitDeferred();
    void Suspend(PendingChoice pending, Continuation receiver);
}

/// <summary>Running one frame, with the answer it was waiting for if it was waiting (provided by <see cref="EffectRuntime"/>).</summary>
internal interface IFrameRunner { void Execute(Continuation frame, ChoiceResponse? answer); }

/// <summary>Numbering for PendingChoices (provided by <see cref="ChoiceManager"/>).</summary>
internal interface IChoiceIds { string NextChoiceContextId(); }

/// <summary>Dealing damage, which may Knock a Pokemon Out (provided by <see cref="KnockoutResolver"/>). Returns true if it did.</summary>
internal interface IDamageSink
{
    bool ApplyDamage(string playerId, string instanceId, int amount, string? sourceInstanceId = null, bool fromAttack = false, DamageReason reason = DamageReason.Other, int weaknessBonus = 0);
}

/// <summary>Replacing Active Pokemon that left play during an attack (provided by <see cref="KnockoutResolver"/>).</summary>
internal interface IPromotions
{
    /// <summary>
    /// The attack has done everything it does: each player left without an Active Pokemon promotes, the attacking player first. Returns true when it had to ask someone, so
    /// whatever comes next must wait in a frame.
    /// </summary>
    bool PromoteAfterAttack(string attackingPlayerId);
}

/// <summary>The turn's boundaries (provided by <see cref="TurnManager"/>).</summary>
internal interface ITurnFlow
{
    void ScheduleEndTurn(string playerId);
    bool IsGlobalFirstTurn();
}

/// <summary>The end of the game (provided by <see cref="GameEndResolver"/>): the only place a game is finished.</summary>
internal interface IGameEnd
{
    /// <summary>Ends the game if the board decides it. Returns true when the game is over.</summary>
    bool SettleGameEnd();
    /// <summary>The board already decides the game (a replacement Pokemon would be pointless).</summary>
    bool GameEndDecided();
    /// <summary>Ends the game now. A null winner is a draw.</summary>
    void FinishGame(string? winnerId, WinReason reason);
}

/// <summary>What the effect code (primitives, predicates) may ask of the engine through <see cref="ResolutionContext.Engine"/>. Nothing else of the engine is visible to a card.</summary>
public interface IEffectHost
{
    int ToolsPerPokemon { get; }
    int BenchCapacity { get; }
    /// <summary>The ruleset's hand limit, or null for none (a draw or a created card needs room under it).</summary>
    int? HandLimit { get; }
    /// <summary>The ruleset's `rental.handToDeck` is "discard": a rental card an effect would put from the hand into the deck goes to the discard pile instead.</summary>
    bool RentalsLeaveHandToDiscard { get; }
    /// <summary>The ruleset's `turn.energyPreview` is on: each Energy Zone shows the type of the Energy it will generate next, and Porygon-Z / Rainbow Cave act on that preview (see <c>EnergyZone</c>).</summary>
    bool EnergyPreviewEnabled { get; }
    /// <summary>The ruleset's points needed to win (a player's "remaining points" is this minus their points).</summary>
    int PointsToWin { get; }
    double CoinHeadsChance { get; }
    string NextChoiceContextId();
    bool ApplyDamage(string playerId, string instanceId, int amount, string? sourceInstanceId = null, bool fromAttack = false, DamageReason reason = DamageReason.Other, int weaknessBonus = 0);
    void DrawCard(string playerId);
    void RecheckKnockout(string playerId, string instanceId);
    void RecheckAllKnockouts();
    void RemovePokemonFromBoard(string playerId, string instanceId, bool awardPointToOpponent);
    /// <summary>Takes a Pokemon off the board WITHOUT a knockout: its cards (the Pokemon and everything it evolved from) go to the owner's hand or deck (shuffled in), its Energy to the Energy Discard Pile and its Tools to the discard pile. A promotion follows if it was the Active Pokemon.</summary>
    /// <remarks>Returns false, changing nothing, when it cannot be done: to a hand, the hand limit must have room for the WHOLE stack (a refused bounce leaves the Pokemon in play with its Energy and Tools).</remarks>
    bool ReturnPokemonFromBoard(string playerId, string instanceId, bool toDeck);
    /// <summary>
    /// A nested effect list (a FlipCoins branch) starts running. Until the matching <see cref="EndNestedEffects"/>, a knockout that needs a promotion is held back
    /// rather than raised: a nested list cannot pause (docs/continuations.md), and the effects after the knockout in the same branch - the second heads of a
    /// "for each heads" loop - should not run with a question outstanding. Calls nest; only the outermost one releases what was held.
    /// </summary>
    void BeginNestedEffects();
    /// <summary>True while a nested effect list (a FlipCoins branch, a Reaction's `then`) is running: nothing in it can pause, so a question (the coin re-flip offer) is not asked there.</summary>
    bool InNestedEffects { get; }
    /// <summary>The nested list is over. `completed` is false when it ended by an exception (the held promotions are dropped: the engine is faulting). When the outermost list completes, each held promotion is requested now - exactly the choice an inline knockout would have raised, so whatever follows the effect that contained the list waits behind it.</summary>
    void EndNestedEffects(bool completed);
    /// <summary>The Benched Pokemon trades places with the Active one, whose Special Conditions and effects end. Returns how many effects did, for the caller to announce (EffectsEnded) after the switch itself.</summary>
    int SwitchActive(string playerId, string benchInstanceId);
    void EnergyAttachedFromZone(PlayerState owner, CardInstance host, string energyType);
    /// <summary>Announces that a Pokemon Tool was attached to `host`, so Reactions to it (Steel Apron) can answer.</summary>
    void ToolAttached(PlayerState owner, CardInstance host);
    /// <summary>Puts `evolution` (a card already taken out of whatever zone it was in) on top of `target`: the one place a Pokemon evolves, whether a player played the card from hand or an effect put it there. Damage, Energy and Tools stay; Special Conditions clear when the ruleset says so.</summary>
    void EvolveInPlace(CardInstance target, CardInstance evolution, bool fromEffect);
    /// <summary>Whether the ruleset's evolution timing rules (first turn, the turn it was played, twice in a turn) allow this Pokemon to evolve now: what a card that says "you can't use this on your first turn or on a Pokemon put into play this turn" asks.</summary>
    bool CanEvolveNow(CardInstance target, PlayerState owner);
}

/// <summary>Builds the <see cref="ResolutionContext"/>s the engine hands to effect code and to its own read-only questions.</summary>
internal sealed class ContextFactory
{
    private readonly CardDatabase _cardDB;
    private readonly EventBus _events;
    private readonly IRandomProvider _rng;
    private readonly IEffectHost _host;

    public ContextFactory(CardDatabase cardDB, EventBus events, IRandomProvider rng, IEffectHost host)
    { _cardDB = cardDB; _events = events; _rng = rng; _host = host; }

    /// <summary>
    /// A context for the engine's own questions about a state (may this be done?), never for running effects. Denials are asked
    /// through the same Effects/Denials.cs whether the question comes from performing an action or from offering it.
    /// </summary>
    public ResolutionContext Read(GameState state, string playerId, string? sourceInstanceId = null) => new()
    {
        State = state, CardDB = _cardDB, Events = _events, Rng = _rng, Engine = _host, ActingPlayerId = playerId, SourceInstanceId = sourceInstanceId,
    };
}
