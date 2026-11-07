using PocketEngine.Targeting;

namespace PocketEngine.Actions;

/// <summary>The player's answer to a PendingChoice, submitted via SubmitChoiceAction.</summary>
public sealed class ChoiceResponse
{
    /// <summary>
    /// The PendingChoice being answered (<see cref="PendingChoice.ContextId"/>). REQUIRED: admission refuses an answer whose id is not the pending choice's, so an
    /// answer that arrives late (a network client) can never be taken for the answer to a different choice the same player is asked next (targeting-schema §14.1).
    /// </summary>
    public required string ContextId { get; init; }

    /// <summary>Chosen CardInstance id(s), for Kind == "instance" (also accepted, for pokemon/card candidates, for Kind == "select").</summary>
    public IReadOnlyList<string>? InstanceIds { get; init; }

    /// <summary>Chosen energy type, for Kind == "energyType".</summary>
    public string? EnergyType { get; init; }

    /// <summary>Canonical answer to a "select": a sub-multiset of PendingChoice.Candidates, as {id, count}. The only way to answer an Energy selection.</summary>
    public IReadOnlyList<Candidate>? Selected { get; init; }

    /// <summary>Canonical answer to a "distribute": units given to each target, as {id, count}.</summary>
    public IReadOnlyList<Candidate>? Allocations { get; init; }

    public static ChoiceResponse ForInstance(string contextId, string instanceId) => new() { ContextId = contextId, InstanceIds = new[] { instanceId } };
    public static ChoiceResponse ForInstances(string contextId, IReadOnlyList<string> instanceIds) => new() { ContextId = contextId, InstanceIds = instanceIds };
    public static ChoiceResponse ForEnergyType(string contextId, string energyType) => new() { ContextId = contextId, EnergyType = energyType };
    /// <summary>Canonical answer to a "select". Also fills the legacy InstanceIds view for pokemon/card picks, so clients that only read InstanceIds (UIs, agents, existing tests) work unchanged.</summary>
    public static ChoiceResponse ForSelected(string contextId, IEnumerable<Candidate> selected)
    {
        var picks = selected.ToList();
        var raw = picks.Where(c => !CandidateIds.IsEnergy(c.Id)).Select(c => CandidateIds.ToRaw(c.Id)).ToList();
        return new() { ContextId = contextId, Selected = picks, InstanceIds = raw.Count > 0 ? raw : null };
    }
    public static ChoiceResponse ForAllocations(string contextId, IEnumerable<Candidate> allocations) => new() { ContextId = contextId, Allocations = allocations.ToList() };

    /// <summary>Raw instance ids from whichever form was used (canonical pokemon:/card: ids are stripped; Energy is not an instance).</summary>
    public IReadOnlyList<string> GetInstanceIds() =>
        Selected != null ? Selected.Where(c => !CandidateIds.IsEnergy(c.Id)).Select(c => CandidateIds.ToRaw(c.Id)).ToList()
        : InstanceIds ?? Array.Empty<string>();
}
