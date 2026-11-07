using PocketEngine.Targeting;

namespace PocketEngine.Actions;

/// <summary>
/// Resolves the player decision an effect primitive needs (which Pokemon to
/// heal, which cards to keep from a search, etc.), supplied by the action
/// that triggered the effect. Keeps effect primitives themselves UI-agnostic.
///
/// The legacy raw-instance-id fields (TargetInstanceId / InstanceIds / EnergyType) still work.
/// `Selected` / `Allocations` are the canonical {id, count} answers from the targeting schema
/// (§14.1); they are the only way to answer an Energy selection, where identity is (host, type)
/// with a multiplicity. A supplied answer is honoured only if it is valid for the selection being
/// resolved; otherwise the step behaves as if nothing had been supplied.
/// </summary>
public sealed class ChoiceData
{
    /// <summary>The PendingChoice this answer belongs to (null for scripted, up-front answers). Lets TargetsSelected events tie back to the choice.</summary>
    public string? ContextId { get; init; }
    public string? TargetInstanceId { get; init; }
    public string? EnergyType { get; init; }
    public IReadOnlyList<string>? InstanceIds { get; init; }

    /// <summary>Canonical answer to a `select` (sub-multiset of the candidates).</summary>
    public IReadOnlyList<Candidate>? Selected { get; init; }
    /// <summary>Canonical answer to a `distribute` (units per target).</summary>
    public IReadOnlyList<Candidate>? Allocations { get; init; }

    public static readonly ChoiceData Empty = new();
}
