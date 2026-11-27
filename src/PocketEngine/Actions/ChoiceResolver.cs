using PocketEngine.Engine;
using PocketEngine.Targeting;

namespace PocketEngine.Actions;

/// <summary>
/// Validates a ChoiceResponse against the PendingChoice it's answering, and
/// turns a valid one into the ChoiceData an effect primitive reads via
/// ResolutionContext.Choice. This is the single point where a response's
/// legality is checked - RulesEngine.PerformAction calls it exactly once,
/// synchronously, when a SubmitChoiceAction comes in, the same way any other
/// action's legality is checked before it's allowed to change state.
/// </summary>
public static class ChoiceResolver
{
    public static ActionValidation DryRun(PendingChoice pending, ChoiceResponse? response) => Check(pending, response!)?.Validation ?? ActionValidation.Ok;
    /// <summary>Throws RuleViolation if the response isn't a legal answer to `pending`; otherwise returns it (normalised). The throwing face of <see cref="TryValidate"/>, for callers outside admission.</summary>
    public static ChoiceResponse Validate(PendingChoice pending, ChoiceResponse response) =>
        TryValidate(pending, response, out var refusal) ?? throw refusal!.ToException();

    /// <summary>Whether `response` is a legal answer to `pending`: null if it is, otherwise why not. Never throws for a bad answer.</summary>
    public static Refusal? Check(PendingChoice pending, ChoiceResponse response)
    {
        TryValidate(pending, response, out var refusal);
        return refusal;
    }

    /// <summary>The validated (normalised) answer, or null with the <paramref name="refusal"/> saying why it is not a legal answer to `pending`.</summary>
    public static ChoiceResponse? TryValidate(PendingChoice pending, ChoiceResponse response, out Refusal? refusal)
    {
        refusal = null;
        if (response == null) return Fail(out refusal, "Invalid choice: a response is required", validation: ActionValidation.Incomplete("response.required"));

        // An answer names the choice it answers, and it must be THIS one: an answer that arrives late (a network client) must not be taken for the answer to a
        // different choice the same player is asked next.
        if (response.ContextId != pending.ContextId)
            return Fail(out refusal, $"Invalid choice: response is for {(string.IsNullOrEmpty(response.ContextId) ? "no choice" : response.ContextId)}, but the pending choice is {pending.ContextId}", "CHOICE_CONTEXT_MISMATCH", ActionValidation.Illegal("response.context"));

        if (pending.Kind == "select") return ValidateSelect(pending, response, out refusal);
        if (pending.Kind == "distribute") return ValidateDistribute(pending, response, out refusal);

        if (pending.Kind == "energyType")
        {
            if (response.EnergyType == null || !pending.Options.Contains(response.EnergyType))
                return Fail(out refusal, "Invalid choice: energy type is not among the offered options", validation: response.EnergyType == null ? ActionValidation.Incomplete("response.energy.required") : ActionValidation.Illegal("response.option"));
            return response;
        }

        var ids = response.InstanceIds ?? Array.Empty<string>();

        if (pending.Kind == "order")
        {
            // An ordering answers with EVERY option, exactly once, in the player's chosen sequence -
            // it's a permutation, not a subset, so MinCount/MaxCount don't apply the way they do
            // for a normal pick-N choice.
            if (ids.Count != pending.Options.Count)
                return Fail(out refusal, $"Invalid choice: expected an ordering of all {pending.Options.Count} option(s), got {ids.Count}", validation: Bounds(ids.Count, pending.Options.Count, pending.Options.Count, ids.Distinct().Count() == ids.Count && ids.All(id => pending.Options.Contains(id))));
        }
        else if (ids.Count < pending.MinCount || ids.Count > pending.MaxCount)
            return Fail(out refusal, $"Invalid choice: expected between {pending.MinCount} and {pending.MaxCount} selection(s), got {ids.Count}", validation: Bounds(ids.Count, pending.MinCount, pending.MaxCount, ids.Distinct().Count() == ids.Count && ids.All(id => pending.Options.Contains(id))));

        if (ids.Distinct().Count() != ids.Count) return Fail(out refusal, "Invalid choice: duplicate selections");
        foreach (var id in ids)
            if (!pending.Options.Contains(id)) return Fail(out refusal, "Invalid choice: selection is not among the offered options");
        if (pending.Kind == "order" && !new HashSet<string>(ids).SetEquals(pending.Options))
            return Fail(out refusal, "Invalid choice: an ordering must include every offered option exactly once");
        return response;
    }

    private static ChoiceResponse? Fail(out Refusal? refusal, string message, string code = "INVALID_CHOICE", ActionValidation? validation = null)
    { refusal = new Refusal(message, code, validation ?? ActionValidation.Illegal("response.selection")); return null; }

    private static ActionValidation Bounds(long count, int min, int max, bool valid = true) => !valid ? ActionValidation.Illegal("response.selection") : new(count < min ? ValidationStatus.Incomplete : ValidationStatus.Illegal,
        "response.bounds", [new ValidationNumber("minimum", min), new ValidationNumber("maximum", max), new ValidationNumber("actual", count)]);

    /// <summary>
    /// Validation for "select" (targeting-schema §17.7): the answer must be a sub-multiset of the frozen candidates
    /// whose size is within the effective bounds. Never coerced - it is valid or rejected. Legacy raw instance ids
    /// are accepted for pokemon/card candidates and mapped onto their canonical ids.
    /// </summary>
    private static ChoiceResponse? ValidateSelect(PendingChoice pending, ChoiceResponse response, out Refusal? refusal)
    {
        refusal = null;
        IEnumerable<Candidate> picks;
        if (response.Selected != null) picks = response.Selected;
        else if (response.InstanceIds != null)
        {
            var mapped = new List<Candidate>();
            foreach (var raw in response.InstanceIds)
            {
                var match = pending.Candidates.Where(c => !CandidateIds.IsEnergy(c.Id) && CandidateIds.ToRaw(c.Id) == raw).Select(c => c.Id).FirstOrDefault();
                if (match == null) { refusal = new Refusal("Invalid choice: selection is not among the offered options", "INVALID_CHOICE", ActionValidation.Illegal("response.selection")); return null; }
                mapped.Add(new Candidate(match));
            }
            picks = mapped;
        }
        else { refusal = new Refusal("Invalid choice: a select choice needs `Selected` (or legacy InstanceIds)", "INVALID_CHOICE", ActionValidation.Incomplete("response.required")); return null; }

        var supplied = picks.ToArray();
        var valid = Multisets.NormalizeSubset(pending.Candidates, supplied, pending.MinCount, pending.MaxCount, out var issue);
        if (valid == null)
        {
            refusal = new Refusal($"Invalid choice: not a valid sub-multiset of the offered candidates with {pending.MinCount}-{pending.MaxCount} selection(s)", "INVALID_CHOICE",
                issue is MultisetIssue.TooFew or MultisetIssue.TooMany ? Bounds(supplied.Sum(candidate => (long)candidate.Count), pending.MinCount, pending.MaxCount)
                : ActionValidation.Illegal("response.selection"));
            return null;
        }
        return new ChoiceResponse
        {
            ContextId = pending.ContextId,
            Selected = valid.Targets.ToList(),
            InstanceIds = valid.Targets.Where(t => !CandidateIds.IsEnergy(t.Id)).Select(t => CandidateIds.ToRaw(t.Id)).ToList(),
            EnergyType = response.EnergyType,
        };
    }

    private static ChoiceResponse? ValidateDistribute(PendingChoice pending, ChoiceResponse response, out Refusal? refusal)
    {
        refusal = null;
        if (pending.Cardinality is not DistributeCardinality d || response.Allocations == null)
        { refusal = new Refusal("Invalid choice: a distribute choice needs `Allocations`", "INVALID_CHOICE", ActionValidation.Incomplete("response.required")); return null; }
        var valid = Multisets.NormalizeAllocation(pending.Candidates, response.Allocations, d, out var issue);
        if (valid == null)
        { refusal = new Refusal("Invalid choice: allocation exceeds a target's capacity or does not spend the required total", "INVALID_CHOICE",
            issue == MultisetIssue.TooFew ? ActionValidation.Incomplete("response.allocation.remaining", new ValidationNumber("expected", d.Total), new ValidationNumber("actual", response.Allocations.Sum(candidate => (long)candidate.Count)))
            : ActionValidation.Illegal("response.allocation.invalid")); return null; }
        return new ChoiceResponse { ContextId = pending.ContextId, Allocations = valid.Targets.ToList() };
    }

    /// <summary>Converts a validated response into the ChoiceData shape effect primitives already know how to consume.</summary>
    public static ChoiceData ToChoiceData(ChoiceResponse response) => new()
    {
        ContextId = response.ContextId,
        TargetInstanceId = response.GetInstanceIds().FirstOrDefault(),
        InstanceIds = response.InstanceIds,
        EnergyType = response.EnergyType,
        Selected = response.Selected,
        Allocations = response.Allocations,
    };
}
