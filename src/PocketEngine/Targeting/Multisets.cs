namespace PocketEngine.Targeting;

public enum MultisetIssue { None, Invalid, TooFew, TooMany }

/// <summary>
/// Multiset validation shared by TargetSelector (scripted answers) and ChoiceResolver (submitted
/// answers), so both apply the SAME rules (targeting-schema §17.5, §17.7, §17.9). Pure functions.
/// Validation never coerces: an answer is either valid or null/rejected.
/// </summary>
public static class Multisets
{
    /// <summary>Units one candidate can absorb in a `distribute`: Energy is bounded by what is attached, everything by perTargetMax.</summary>
    public static int Capacity(Candidate c, DistributeCardinality d) =>
        Math.Min(d.PerTargetMax ?? int.MaxValue, CandidateIds.IsEnergy(c.Id) ? c.Count : int.MaxValue);

    /// <summary>Valid iff a sub-multiset of the candidates whose total size is within [min, max]. Returned in candidate order.</summary>
    public static SelectedTargets? NormalizeSubset(IEnumerable<Candidate> candidates, IEnumerable<Candidate> picks, int min, int max)
        => NormalizeSubset(candidates, picks, min, max, out _);

    public static SelectedTargets? NormalizeSubset(IEnumerable<Candidate> candidates, IEnumerable<Candidate> picks, int min, int max, out MultisetIssue issue)
    {
        issue = MultisetIssue.Invalid;
        var cands = candidates.ToList();
        var merged = Merge(picks);
        if (merged == null) return null;
        foreach (var (id, count) in merged)
            if (count > cands.Where(c => c.Id == id).Sum(c => c.Count)) return null;
        long total = merged.Values.Sum(count => (long)count);
        if (total < min) { issue = MultisetIssue.TooFew; return null; }
        if (total > max) { issue = MultisetIssue.TooMany; return null; }
        issue = MultisetIssue.None;
        return InCandidateOrder(cands, merged);
    }

    /// <summary>Valid iff each target is a candidate within its capacity and the total respects `exact`.</summary>
    public static SelectedTargets? NormalizeAllocation(IEnumerable<Candidate> candidates, IEnumerable<Candidate> allocations, DistributeCardinality effective)
        => NormalizeAllocation(candidates, allocations, effective, out _);

    public static SelectedTargets? NormalizeAllocation(IEnumerable<Candidate> candidates, IEnumerable<Candidate> allocations, DistributeCardinality effective, out MultisetIssue issue)
    {
        issue = MultisetIssue.Invalid;
        var cands = candidates.ToList();
        var merged = Merge(allocations);
        if (merged == null) return null;
        foreach (var (id, count) in merged)
        {
            var match = cands.Where(c => c.Id == id).ToList();
            if (match.Count == 0 || count > Capacity(match[0], effective)) return null;
        }
        if (effective.DistinctTypes)
        {
            var seen = new HashSet<string>();
            foreach (var id in merged.Keys)
                if (!CandidateIds.TryEnergyAssign(id, out _, out var type) || !seen.Add(type)) return null;
        }
        long total = merged.Values.Sum(count => (long)count);
        if (total > effective.Total) { issue = MultisetIssue.TooMany; return null; }
        if (effective.Exact && total < effective.Total) { issue = MultisetIssue.TooFew; return null; }
        issue = MultisetIssue.None;
        return InCandidateOrder(cands, merged);
    }

    private static Dictionary<string, int>? Merge(IEnumerable<Candidate> items)
    {
        var merged = new Dictionary<string, int>();
        foreach (var p in items)
        {
            if (string.IsNullOrEmpty(p.Id) || p.Count < 1) return null;
            long count = (long)merged.GetValueOrDefault(p.Id) + p.Count;
            if (count > int.MaxValue) return null;
            merged[p.Id] = (int)count;
        }
        return merged;
    }

    private static SelectedTargets InCandidateOrder(List<Candidate> cands, Dictionary<string, int> merged) =>
        new(cands.Where(c => merged.ContainsKey(c.Id)).Select(c => c.Id).Distinct().Select(id => new Candidate(id, merged[id])));
}
