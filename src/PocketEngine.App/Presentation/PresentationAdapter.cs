using System.Collections.Immutable;
using PocketEngine.Actions;
using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.App.Presentation;

/// <summary>Engine types terminate here. IDs and quantities are copied without translating identity or deciding admission.</summary>
public static class PresentationAdapter
{
    public static ChoiceResponse ToEngine(ChoiceAnswer answer) => new()
    {
        ContextId = answer.ContextId,
        InstanceIds = answer.InstanceIds?.ToArray() ?? (answer.Selected is { } selected
            ? ChoiceResponse.ForSelected(answer.ContextId, selected.Select(q => new Candidate(q.Id, q.Count))).InstanceIds : null),
        EnergyType = answer.EnergyOptionId,
        Selected = answer.Selected?.Select(q => new Candidate(q.Id, q.Count)).ToArray(),
        Allocations = answer.Allocations?.Select(q => new Candidate(q.Id, q.Count)).ToArray(),
    };
    public static ChoiceAnswer ToView(ChoiceResponse answer) => new()
    {
        ContextId = answer.ContextId, InstanceIds = answer.InstanceIds?.ToImmutableArray(), EnergyOptionId = answer.EnergyType,
        Selected = answer.Selected?.Select(q => new ChoiceQuantity(q.Id, q.Count)).ToImmutableArray(),
        Allocations = answer.Allocations?.Select(q => new ChoiceQuantity(q.Id, q.Count)).ToImmutableArray(),
    };
    /// <summary>The table the ruleset describes, for clients that draw zones and counters from data.</summary>
    public static TableShape ToTable(Ruleset rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return new(rules.RulesetId, rules.Board.BenchSize, rules.Win.PointsToWin, rules.HandLimit, rules.Turn.EnergyPreview,
            rules.Turn.StadiumsPerTurn > 0, rules.Board.EffectiveToolsPerPokemon, rules.Turn.MaxTurns)
        {
            FirstTurn = new(rules.Turn.FirstTurnGeneratesEnergy, rules.Turn.FirstPlayerCanAttack, rules.Turn.FirstPlayerDrawsOnFirstTurn, rules.Turn.CanEvolveOnOwnFirstTurn),
        };
    }
    public static ChoiceKindView ToView(ChoiceKind kind) => kind switch
    {
        ChoiceKind.Select => ChoiceKindView.Select, ChoiceKind.Distribute => ChoiceKindView.Distribute,
        ChoiceKind.Instance => ChoiceKindView.Instance, ChoiceKind.EnergyType => ChoiceKindView.EnergyType,
        ChoiceKind.Order => ChoiceKindView.Order, ChoiceKind.Confirm => ChoiceKindView.Confirm,
        ChoiceKind.Attack => ChoiceKindView.Attack, ChoiceKind.Mode => ChoiceKindView.Mode,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
    public static AllocationView? ToView(DistributeCardinality? value) => value == null ? null
        : new(value.Total, value.PerTargetMax, value.Exact, value.DistinctTypes);
    public static MatchStatusView ToView(GameStatus value) => value switch
    {
        GameStatus.Setup => MatchStatusView.Setup, GameStatus.InProgress => MatchStatusView.InProgress,
        GameStatus.Finished => MatchStatusView.Finished, _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };
    public static TurnPhaseView ToView(TurnPhase value) => value switch
    {
        TurnPhase.Draw => TurnPhaseView.Draw, TurnPhase.Action => TurnPhaseView.Action,
        TurnPhase.Attack => TurnPhaseView.Attack, _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };
    public static PocketEngine.Presentation.WinReason ToView(WinReason value) => value switch
    {
        WinReason.Points => PocketEngine.Presentation.WinReason.Points,
        WinReason.NoPokemonToPromote => PocketEngine.Presentation.WinReason.NoPokemonToPromote,
        WinReason.DeckEmpty => PocketEngine.Presentation.WinReason.DeckEmpty,
        WinReason.TurnLimit => PocketEngine.Presentation.WinReason.TurnLimit,
        WinReason.Concede => PocketEngine.Presentation.WinReason.Concede,
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };
    public static PocketEngine.Presentation.DamageReason ToView(PocketEngine.Model.DamageReason value) => value switch
    {
        PocketEngine.Model.DamageReason.Attack => PocketEngine.Presentation.DamageReason.Attack,
        PocketEngine.Model.DamageReason.Recoil => PocketEngine.Presentation.DamageReason.Recoil,
        PocketEngine.Model.DamageReason.Ability => PocketEngine.Presentation.DamageReason.Ability,
        PocketEngine.Model.DamageReason.Trainer => PocketEngine.Presentation.DamageReason.Trainer,
        PocketEngine.Model.DamageReason.Reaction => PocketEngine.Presentation.DamageReason.Reaction,
        PocketEngine.Model.DamageReason.Poison => PocketEngine.Presentation.DamageReason.Poison,
        PocketEngine.Model.DamageReason.Burn => PocketEngine.Presentation.DamageReason.Burn,
        PocketEngine.Model.DamageReason.Other => PocketEngine.Presentation.DamageReason.Other,
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };
    public static PocketEngine.Presentation.EnergyType ToView(EnergyType value) => value switch
    {
        EnergyType.Grass => PocketEngine.Presentation.EnergyType.Grass, EnergyType.Fire => PocketEngine.Presentation.EnergyType.Fire,
        EnergyType.Water => PocketEngine.Presentation.EnergyType.Water, EnergyType.Lightning => PocketEngine.Presentation.EnergyType.Lightning,
        EnergyType.Psychic => PocketEngine.Presentation.EnergyType.Psychic, EnergyType.Fighting => PocketEngine.Presentation.EnergyType.Fighting,
        EnergyType.Darkness => PocketEngine.Presentation.EnergyType.Darkness, EnergyType.Metal => PocketEngine.Presentation.EnergyType.Metal,
        EnergyType.Dragon => PocketEngine.Presentation.EnergyType.Dragon, EnergyType.Colorless => PocketEngine.Presentation.EnergyType.Colorless,
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };
    public static PocketEngine.Presentation.StatusCondition ToView(StatusCondition value) => value switch
    {
        StatusCondition.Asleep => PocketEngine.Presentation.StatusCondition.Asleep, StatusCondition.Burned => PocketEngine.Presentation.StatusCondition.Burned,
        StatusCondition.Confused => PocketEngine.Presentation.StatusCondition.Confused, StatusCondition.Paralyzed => PocketEngine.Presentation.StatusCondition.Paralyzed,
        StatusCondition.Poisoned => PocketEngine.Presentation.StatusCondition.Poisoned, _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };
}
