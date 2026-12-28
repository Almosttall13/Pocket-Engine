using System.Collections.Immutable;

namespace PocketEngine.Presentation;

public sealed record CardPresentation(string InstanceId, string DefinitionKey, string Name, string ArtworkKey, string Description,
    int? MaxHp, int Damage, ImmutableArray<EnergyType> AttachedEnergy, ImmutableArray<StatusCondition> StatusConditions,
    ImmutableArray<string> AttachedTools, ImmutableArray<string> StandingEffects)
{
    public MessageRef DescriptionMessage { get; init; } = MessageRef.Empty;
    public CardFacePresentation? Face { get; init; }
}

public sealed record PokemonSlotPresentation(int? BenchNumber, CardPresentation? Pokemon);
public sealed record EnergyZonePresentation(EnergyType? Next, ImmutableArray<EnergyType> Queue, ImmutableArray<EnergyType> Discard)
{
    /// <summary>The type this Zone will generate at the start of its owner's next turn (ruleset `turn.energyPreview`); null when the rule is off.</summary>
    public EnergyType? Preview { get; init; }
}
public sealed record PlayerBoardPresentation(string PlayerId, int Points, int HandCount, int DeckCount, bool SetupReady, bool OpeningHidden,
    PokemonSlotPresentation Active, ImmutableArray<PokemonSlotPresentation> Bench, EnergyZonePresentation EnergyZone,
    ImmutableArray<CardPresentation> Discard, ImmutableArray<string> StandingEffects)
{
    /// <summary>While <see cref="OpeningHidden"/>: how many cards this player has placed face down (the Active, then the Bench); 0 before they place.</summary>
    public int HiddenOpeningCount { get; init; }
}
public sealed record HandPresentation(ImmutableArray<CardPresentation> Cards);
public sealed record StadiumPresentation(CardPresentation Card, string OwnerId, ImmutableArray<string> AbilitiesUsed);
public sealed record TurnPresentation(MatchStatusView Status, int Number, string? ActivePlayerId, string FirstPlayerId, TurnPhaseView? Phase)
{
    /// <summary>
    /// What the ruleset does not let <see cref="ActivePlayerId"/> do on this turn because it is a first turn, as the engine reports it: a client shows these
    /// instead of working them out from the ruleset. Empty on any turn that limits nothing.
    /// </summary>
    public ImmutableArray<TurnLimitPresentation> FirstTurnLimits { get; init; } = [];
}

/// <summary>
/// One first-turn limit on the turn being played. `Code` is the engine's stable code (FIRST_TURN_NO_ENERGY, FIRST_TURN_NO_DRAW, FIRST_TURN_NO_ATTACK,
/// FIRST_TURN_NO_EVOLVE, …) for the client's own words; `Message` is the App's text for it.
/// </summary>
public sealed record TurnLimitPresentation(string Code)
{
    public MessageRef Message { get; init; } = MessageRef.Empty;
    public string Text { get; init; } = "";
}
public sealed record ResultPresentation(string? WinnerId, WinReason? Reason)
{
    public bool IsDraw => WinnerId == null;
}
public sealed record EventCuePresentation(ImmutableArray<string> History, string Recent)
{
    public static EventCuePresentation Empty { get; } = new([], "");
    public MatchCuePresentation? Cue { get; init; }
    public ImmutableArray<HistoryRowPresentation> Rows { get; init; } = [];
    public ImmutableArray<PresentedEvent> PresentedEvents { get; init; } = [];
    public MessageRef RecentMessage { get; init; } = MessageRef.Empty;
    /// <summary>What happened to cards in the events this publication added (hits, heals, Knockouts, coin flips), in event order, for the table to show on the cards themselves.</summary>
    public ImmutableArray<CardMomentPresentation> Moments { get; init; } = [];
    /// <summary>What happened on the table in the events this publication added, in the engine's order: what a motion plan is made from. Only this publication's, like <see cref="Moments"/>.</summary>
    public ImmutableArray<TableEventPresentation> Table { get; init; } = [];
    /// <summary>
    /// The Trainers, Stadiums and Tools played in <see cref="Table"/>, as printed, one of each: they were seen by everybody, and may be on no board that a player can look
    /// up (a Tool on a Pokemon, a card that went back to the opponent's hand). Their instance ids are not those of the cards that were played.
    /// </summary>
    public ImmutableArray<CardPresentation> Played { get; init; } = [];
    /// <summary>The cursor (<see cref="BattlefieldPresentation.EventCursor"/>) this publication's events start at. A table that shows an older board missed some of them.</summary>
    public int TableFrom { get; init; }
    /// <summary>The Item or Supporter whose effect is not over yet, if one is.</summary>
    public ResolvingTrainerPresentation? Resolving { get; init; }
    /// <summary>Every time this match that cards were shown to the viewer, oldest first. They stay here, so a table that skipped a publication still shows them; it remembers which it closed.</summary>
    public ImmutableArray<RevealPresentation> Reveals { get; init; } = [];
    /// <summary>What each player has done in the match so far, for the results view. A player who has done nothing yet has none.</summary>
    public ImmutableArray<PlayerTally> Tallies { get; init; } = [];
}

/// <summary>
/// One player's match in numbers: the opponent's Pokemon that were Knocked Out, however it happened, and the damage the opponent's Pokemon took. Damage a player's own
/// cards did to their own Pokemon (recoil) counts for nobody.
/// </summary>
public sealed record PlayerTally(string PlayerId, int KnockOuts, int DamageDealt);

/// <summary>
/// Cards an effect showed the viewer: a hand, cards from a hand, or cards of a deck. Only a player the engine showed the cards to gets one.
/// `EventSequence` identifies it. The cards are as printed, in the order they were shown (the top of a deck first), in the projection's language.
/// </summary>
public sealed record RevealPresentation(int EventSequence, string Text, ImmutableArray<RevealedCard> Shown)
{
    public MessageRef Message { get; init; } = MessageRef.Empty;
    public ImmutableArray<CardPresentation> Cards { get; init; } = [];
}
public sealed record RevealedCard(string InstanceId, string DefinitionKey);

public enum CardMomentKind { Hit, Heal, Knockout, Coins }
public enum KnockoutDestination { Discard, Hand }

/// <summary>
/// One thing that happened to a card, for the table to show on it for a moment. `EventSequence` identifies it, so a table that draws the same publication again does
/// not show it twice. `PlayerId` owns the card; `InstanceId` is the card (for coins: the card whose effect flipped them, null when none is known).
/// A hit or heal: <see cref="Amount"/>, and for a hit the card's remaining HP before and after it (<see cref="HpBefore"/>, <see cref="HpAfter"/>; HpAfter is raised again
/// when the Pokemon avoids the Knockout), where the damage came from and what Weakness added.
/// A Knockout: where the Pokemon was (<see cref="BenchNumber"/>, null for the Active spot), what it was (<see cref="Card"/>, since it is gone from the board) and where its
/// cards went (<see cref="Destination"/>). Coins: each coin in order, true for heads.
/// </summary>
public sealed record CardMomentPresentation(int EventSequence, CardMomentKind Kind, string PlayerId, string? InstanceId)
{
    public int Amount { get; init; }
    public int? HpBefore { get; init; }
    public int? HpAfter { get; init; }
    public DamageReason? DamageReason { get; init; }
    public int? WeaknessBonus { get; init; }
    /// <summary>For a Knockout: the Bench slot it was in (from 1); null when it was the Active Pokemon.</summary>
    public int? BenchNumber { get; init; }
    public string? DefinitionKey { get; init; }
    /// <summary>For a Knockout: the card as it is printed, in the projection's language.</summary>
    public CardPresentation? Card { get; init; }
    public KnockoutDestination? Destination { get; init; }
    public ImmutableArray<bool> Coins { get; init; } = [];
    /// <summary>For coins: flipped until tails came up.</summary>
    public bool UntilTails { get; init; }
    /// <summary>For the coins an Asleep or Burned Pokemon's owner flips at the Checkup: that Special Condition; null for every other coin.</summary>
    public StatusCondition? RecoveryFrom { get; init; }
    /// <summary>For those coins: the Special Condition ended.</summary>
    public bool Recovered { get; init; }
}

public enum MatchCueKind { Attack, Damage, Knockout, Energy, Status, Coin, Draw, Point, Played }
public sealed record HistoryRowPresentation(string Text, MatchCueKind? Kind)
{
    public MessageRef Message { get; init; } = MessageRef.Empty;
    public override string ToString() => Text;
}
public sealed record MatchCuePresentation(int EventSequence, MatchCueKind Kind, string Text, StatusCondition? Status = null)
{
    public MessageRef Message { get; init; } = MessageRef.Empty;
    /// <summary>For a damage cue: where the damage came from, so the board can label it ("Poison", "Burn") without reading the text.</summary>
    public DamageReason? DamageReason { get; init; }
    /// <summary>For a damage cue: what Weakness added to the hit, when it did (the board's "Weakness" label); null otherwise.</summary>
    public int? WeaknessBonus { get; init; }
}

public sealed record BattlefieldPresentation(string ViewerId, PlayerBoardPresentation Player, PlayerBoardPresentation Opponent,
    HandPresentation Hand, StadiumPresentation? Stadium, TurnPresentation Turn, ResultPresentation? Result,
    DecisionPresentation? Decision, EventCuePresentation Events)
{
    public long Revision { get; init; }
    public SessionId SessionId { get; init; }
    public long ViewGeneration { get; init; }
    public int EventCursor { get; init; }
    public DecisionToken? Token => Decision?.Token;
    public ViewScope Scope => new(SessionId, ViewerId, ViewGeneration);
    public bool IsStale { get; init; }
    public bool IsReadOnly { get; init; }
    public OperationOutcome? DisplayFailure { get; init; }
    public int? PointsToWin { get; init; }
    /// <summary>The table the ruleset describes; null only for a presentation built without a ruleset.</summary>
    public TableShape? Table { get; init; }
}

public readonly record struct ActionId(string Value);
public sealed record ActionPresentation(ActionId Id, string Label, string? HandCardId, string? SourceCardId,
    string? TargetCardId, bool TargetsEmptyBench, string? EnergyCost, ActionRole Role = ActionRole.Unknown)
{

    public MessageRef Message { get; init; } = MessageRef.Empty;
    public string? DisplayRowId { get; init; }
    /// <summary>For a play onto an empty Bench slot (<see cref="TargetsEmptyBench"/>): the slot it goes into, numbered like <see cref="PokemonSlotPresentation.BenchNumber"/> (from 1). Null: the first empty slot.</summary>
    public int? BenchNumber { get; init; }
    /// <summary>For a retreat: the attached Energy it discards to pay the cost. A retreat with several ways to pay is offered once per way, so a client asks which.</summary>
    public ImmutableArray<EnergyType> EnergyToDiscard { get; init; } = [];
}

/// <summary>
/// A printed move on one of the viewer's own cards that the engine refuses right now, and why: a client shows the reason beside the greyed-out row instead of
/// working it out. `RowId` is the <see cref="CardRowPresentation.Id"/> of the attack or ability ("attack:…", "ability:…"), or "retreat". `Code` is the engine's
/// stable refusal code (NOT_ENOUGH_ENERGY, FIRST_TURN_NO_ATTACK, ASLEEP_OR_PARALYZED, ALREADY_RETREATED, RETREAT_COST, RETREAT_NO_BENCH, CANNOT_RETREAT,
/// ABILITY_USED, CONDITION_NOT_MET, DENIED, NO_VALID_TARGET, …) for the client's own words; `Message` is the App's text for it.
/// </summary>
public sealed record UnavailableRowPresentation(string CardId, string RowId, string Code)
{
    public MessageRef Message { get; init; } = MessageRef.Empty;
    public string Text { get; init; } = "";
}
public sealed record OpeningPresentation(ImmutableArray<CardPresentation> Candidates, int BenchLimit);
public sealed record ChoiceOptionPresentation(string Id, string Label, string? CardId)
{
    public CardPresentation? Card { get; init; }
}
public sealed record ChoiceCandidatePresentation(string Id, string Label, int Limit, string? CardId, string? ArtworkKey = null)
{
    public bool IsCardSelection { get; init; }
    /// <summary>The type of Energy one unit of this answer is: what is attached, taken or divided. Null when the answer is not Energy.</summary>
    public EnergyType? Energy { get; init; }
    public CardPresentation? Card { get; init; }
    /// <summary>The Pokémon in play this answer is about when it is not the answer itself: the one that has the Energy or the Tool, or that the Energy goes to.</summary>
    public CardPresentation? Host { get; init; }
    /// <summary>Where the answer is, for a card that looks the same elsewhere ("Pikachu (Player 1 Bench 2)" for a Tool on it); null when the card says it all.</summary>
    public string? Place { get; init; }
}
public sealed record ChoicePresentation(string ContextId, ChoiceKindView Kind, string? Prompt, int MinCount, int MaxCount,
    ImmutableArray<ChoiceOptionPresentation> Options, ImmutableArray<ChoiceCandidatePresentation> Candidates, AllocationView? Allocation)
{
    /// <summary>What asks, in the viewer's language ("Moltres ex · Inferno Dance", "Potion"); null when the rules ask.</summary>
    public string? Source { get; init; }
    /// <summary>For a yes or no about using an Ability on some coins: that Ability's row on its card, and the coins. Null otherwise.</summary>
    public AbilityOfferPresentation? AbilityOffer { get; init; }
}
/// <summary>The Ability a <see cref="ChoicePresentation"/> asks about: "yes" uses it. <see cref="Coins"/> are the results it would ignore, as flipped (true = heads).</summary>
public sealed record AbilityOfferPresentation(string CardId, string RowId, ImmutableArray<bool> Coins);
public sealed record DecisionPresentation(DecisionToken Token, string Prompt, ImmutableArray<ActionPresentation> Actions,
    OpeningPresentation? Opening, ChoicePresentation? Choice)
{
    public string ViewerId => Token.ViewerId;
    public long RequestId => Token.DecisionId;
    public MessageRef PromptMessage { get; init; } = MessageRef.Empty;
    /// <summary>For an action decision: the printed moves on the viewer's cards that are not offered, each with the reason.</summary>
    public ImmutableArray<UnavailableRowPresentation> Unavailable { get; init; } = [];
}

/// <summary>Input for a displayed request. The host may refuse a stale request or an action the engine cannot admit.</summary>
public abstract record MatchIntent;
public sealed record SelectActionIntent(ActionId Id) : MatchIntent;
public sealed record PlaceOpeningIntent(string ActiveId, ImmutableArray<string> BenchIds) : MatchIntent;
public sealed record AnswerChoiceIntent(ChoiceAnswer Response) : MatchIntent;
