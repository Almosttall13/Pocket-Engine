using System.Text.Json.Serialization;

namespace PocketEngine.Actions;

/// <summary>
/// Base type for every action a caller (UI, AI, network message, replay
/// feeder) can submit to RulesEngine.PerformAction. This is the "PlayerAction"
/// side of the core pipeline:
///
///   GameState + PlayerAction -> RulesEngine -> StateTransition -> GameState
///
/// Using a small type hierarchy (rather than a bag of properties like the
/// original JS's plain objects) buys compile-time checking of each action's
/// required fields while keeping the "engine only changes state via
/// PerformAction" contract - callers never reach into GameState directly,
/// they only ever submit one of these. IActionGenerator produces exactly
/// these same types, so "what's legal right now" and "what actually
/// happens" share one vocabulary.
///
/// On the wire (<see cref="ActionJson"/>) an action is a JSON object whose "type" names the action; the names below are part of the replay and network format and never change.
/// A new action type must be listed here: <c>ActionJsonTests</c> fails for a PlayerAction subtype that is not.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type", UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization)]
[JsonDerivedType(typeof(SetupPlacementAction), "setupPlacement")]
[JsonDerivedType(typeof(PlayBasicPokemonAction), "playBasicPokemon")]
[JsonDerivedType(typeof(EvolvePokemonAction), "evolvePokemon")]
[JsonDerivedType(typeof(AttachEnergyAction), "attachEnergy")]
[JsonDerivedType(typeof(PlayTrainerAction), "playTrainer")]
[JsonDerivedType(typeof(RetreatAction), "retreat")]
[JsonDerivedType(typeof(AttackAction), "attack")]
[JsonDerivedType(typeof(UseAbilityAction), "useAbility")]
[JsonDerivedType(typeof(SubmitChoiceAction), "submitChoice")]
[JsonDerivedType(typeof(EndTurnAction), "endTurn")]
[JsonDerivedType(typeof(ConcedeAction), "concede")]
public abstract record PlayerAction([property: JsonPropertyOrder(-1)] string PlayerId);

/// <summary>Setup-phase action: each player secretly places their opening board.</summary>
public sealed record SetupPlacementAction(
    string PlayerId,
    string ActiveInstanceId,
    IReadOnlyList<string> BenchInstanceIds) : PlayerAction(PlayerId);

/// <summary>
/// Plays a Basic Pokemon from the hand: into the Active Spot when it is empty, otherwise onto the Bench. `BenchSlot` is the Bench slot it goes into, counted from 0;
/// it must be empty and inside the ruleset's Bench. Null puts it in the first empty slot (and is the only value when the card goes to the Active Spot). The legal
/// actions name one slot each, so a player choosing where it goes picks one of them.
/// </summary>
public sealed record PlayBasicPokemonAction(string PlayerId, string InstanceId, int? BenchSlot = null) : PlayerAction(PlayerId);

public sealed record EvolvePokemonAction(
    string PlayerId,
    string TargetInstanceId,
    string HandCardInstanceId) : PlayerAction(PlayerId);

public sealed record AttachEnergyAction(string PlayerId, string TargetInstanceId) : PlayerAction(PlayerId);

/// <summary>Plays a Trainer from the hand. `BenchSlot` is only for a Trainer played as a Pokemon (a Fossil): the Bench slot it goes into, as on <see cref="PlayBasicPokemonAction"/>.</summary>
public sealed record PlayTrainerAction(
    string PlayerId,
    string HandCardInstanceId,
    ChoiceData? Choice = null,
    int? BenchSlot = null) : PlayerAction(PlayerId);

public sealed record RetreatAction(
    string PlayerId,
    string BenchInstanceId,
    IReadOnlyList<string>? EnergyToDiscard = null) : PlayerAction(PlayerId);

/// <summary>
/// Declares an attack of the Active Pokemon. `FromCardKey` is the card the attack is PRINTED on when that is not the Pokemon's own card - an attack of a form it evolved from, granted by
/// Celebi's Time Recall or Memory Light (see Legality.UsableAttacks). Null (the usual case): the attack is on the Pokemon's own card.
/// </summary>
public sealed record AttackAction(
    string PlayerId,
    string AttackId,
    ChoiceData? Choice = null,
    string? FromCardKey = null) : PlayerAction(PlayerId);

/// <summary>Activates a Pokemon's ability (usage: "onceEachTurn" abilities are checked against CardInstance.AbilitiesUsedThisTurn).</summary>
public sealed record UseAbilityAction(
    string PlayerId,
    string SourceInstanceId,
    string AbilityId,
    ChoiceData? Choice = null) : PlayerAction(PlayerId);

/// <summary>Answers whatever GameState.PendingChoice is currently outstanding (see ChoiceResolver for validation).</summary>
public sealed record SubmitChoiceAction(string PlayerId, ChoiceResponse Response) : PlayerAction(PlayerId);

public sealed record EndTurnAction(string PlayerId) : PlayerAction(PlayerId);

/// <summary>
/// The player gives up: the game ends at once and the other player wins (win reason <see cref="Model.WinReason.Concede"/>).
/// Unlike every other action it is not a move: it is admitted on either player's turn, while a choice is pending (whoever's it is), and during setup, and it is not part of
/// <c>GenerateLegalActions</c> (so agents and searches never consider it). Ask <c>WouldAdmit</c> / <c>CanConcede</c> whether a player may.
/// </summary>
public sealed record ConcedeAction(string PlayerId) : PlayerAction(PlayerId);
