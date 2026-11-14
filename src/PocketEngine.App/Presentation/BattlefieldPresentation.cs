using System.Collections.Immutable;
using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.App.Presentation;

public sealed record CardPresentation(string InstanceId, string DefinitionKey, string Name, string ArtworkKey, string Description,
    int? MaxHp, int Damage, ImmutableArray<string> AttachedEnergy, ImmutableArray<string> StatusConditions,
    ImmutableArray<string> AttachedTools, ImmutableArray<string> StandingEffects);

public sealed record PokemonSlotPresentation(int? BenchNumber, CardPresentation? Pokemon);
public sealed record EnergyZonePresentation(string? Next, ImmutableArray<string> Queue, ImmutableArray<string> Discard);
public sealed record PlayerBoardPresentation(string PlayerId, int Points, int HandCount, int DeckCount, bool SetupReady, bool OpeningHidden,
    PokemonSlotPresentation Active, ImmutableArray<PokemonSlotPresentation> Bench, EnergyZonePresentation EnergyZone,
    ImmutableArray<CardPresentation> Discard, ImmutableArray<string> StandingEffects);
public sealed record HandPresentation(ImmutableArray<CardPresentation> Cards);
public sealed record StadiumPresentation(CardPresentation Card, string OwnerId, ImmutableArray<string> AbilitiesUsed);
public sealed record TurnPresentation(GameStatus Status, int Number, string? ActivePlayerId, string FirstPlayerId, string? Phase);
public sealed record ResultPresentation(string? WinnerId, string? Reason)
{
    public bool IsDraw => WinnerId == null;
}
public sealed record EventCuePresentation(ImmutableArray<string> History, string Recent)
{
    public static EventCuePresentation Empty { get; } = new([], "");
    public MatchCuePresentation? Cue { get; init; }
    public ImmutableArray<HistoryRowPresentation> Rows { get; init; } = [];
}

public enum MatchCueKind { Attack, Damage, Knockout, Energy, Status, Coin, Draw, Point, Played }
public sealed record HistoryRowPresentation(string Text, MatchCueKind? Kind)
{
    public override string ToString() => Text;
}
public sealed record MatchCuePresentation(int EventSequence, MatchCueKind Kind, string Text, string? Status = null);

public sealed record BattlefieldPresentation(string ViewerId, PlayerBoardPresentation Player, PlayerBoardPresentation Opponent,
    HandPresentation Hand, StadiumPresentation? Stadium, TurnPresentation Turn, ResultPresentation? Result,
    DecisionPresentation? Decision, EventCuePresentation Events);

public sealed record ActionPresentation(int Index, string Label, string? HandCardId, string? SourceCardId,
    string? TargetCardId, bool TargetsEmptyBench, string? EnergyCost, bool ConfirmsEndTurn = false, bool IsEnergyAttachment = false)
{
    public bool IsRetreat { get; init; }
    public bool IsAttack { get; init; }
    public bool PlaysToTrainerZone { get; init; }
    public ImmutableArray<string> ToolTargets { get; init; } = [];
}
public sealed record OpeningPresentation(ImmutableArray<CardPresentation> Candidates, int BenchLimit);
public sealed record ChoiceOptionPresentation(string Id, string Label, string? CardId);
public sealed record ChoiceCandidatePresentation(string Id, string Label, int Limit, string? CardId, string? ArtworkKey = null);
public sealed record ChoicePresentation(string ContextId, ChoiceKind Kind, string? Prompt, int MinCount, int MaxCount,
    ImmutableArray<ChoiceOptionPresentation> Options, ImmutableArray<ChoiceCandidatePresentation> Candidates, DistributeCardinality? Allocation);
public sealed record DecisionPresentation(string ViewerId, long RequestId, string Prompt, ImmutableArray<ActionPresentation> Actions,
    OpeningPresentation? Opening, ChoicePresentation? Choice);

/// <summary>Input for a displayed request. The host may refuse a stale request or an action the engine cannot admit.</summary>
public abstract record MatchIntent;
public sealed record SelectActionIntent(int Index) : MatchIntent;
public sealed record AttachToolIntent(int Index, string TargetCardId) : MatchIntent;
public sealed record PlaceOpeningIntent(string ActiveId, ImmutableArray<string> BenchIds) : MatchIntent;
public sealed record AnswerChoiceIntent(PocketEngine.Actions.ChoiceResponse Response) : MatchIntent;
