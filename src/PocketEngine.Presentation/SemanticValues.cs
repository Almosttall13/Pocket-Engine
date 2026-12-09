using System.Collections.Immutable;

namespace PocketEngine.Presentation;

public enum EnergyType { Grass, Fire, Water, Lightning, Psychic, Fighting, Darkness, Metal, Dragon, Colorless }
public enum StatusCondition { Asleep, Burned, Confused, Paralyzed, Poisoned }
public enum MatchStatusView { Setup, InProgress, Finished }
public enum ChoiceKindView { Select, Distribute, Instance, EnergyType, Order, Confirm, Attack, Mode }
public enum TurnPhaseView { Draw, Action, Attack }
public enum WinReason { Points, NoPokemonToPromote, DeckEmpty, TurnLimit, Concede }
public enum DamageReason { Attack, Recoil, Ability, Trainer, Reaction, Poison, Burn, Other }
public enum ActionRole { Unknown, Bench, Evolve, AttachEnergy, PlayTrainer, AttachTool, Retreat, Attack, UseAbility, EndTurn }

public sealed record AllocationView(int Total, int? PerTargetMax = null, bool Exact = true, bool DistinctTypes = false);
public readonly record struct ChoiceQuantity(string Id, int Count = 1);

/// <summary>Viewer-supplied identifiers and quantities, never engine objects or executable actions.</summary>
public sealed record ChoiceAnswer
{
    public required string ContextId { get; init; }
    public ImmutableArray<string>? InstanceIds { get; init; }
    public string? EnergyOptionId { get; init; }
    public ImmutableArray<ChoiceQuantity>? Selected { get; init; }
    public ImmutableArray<ChoiceQuantity>? Allocations { get; init; }
    public static ChoiceAnswer ForInstance(string contextId, string id) => ForInstances(contextId, [id]);
    public static ChoiceAnswer ForInstances(string contextId, IEnumerable<string> ids) => new() { ContextId = contextId, InstanceIds = [.. ids] };
    public static ChoiceAnswer ForEnergyType(string contextId, string typeId) => new() { ContextId = contextId, EnergyOptionId = typeId };
    public static ChoiceAnswer ForSelected(string contextId, IEnumerable<ChoiceQuantity> picks) => new() { ContextId = contextId, Selected = [.. picks] };
    public static ChoiceAnswer ForAllocations(string contextId, IEnumerable<ChoiceQuantity> picks) => new() { ContextId = contextId, Allocations = [.. picks] };
}
