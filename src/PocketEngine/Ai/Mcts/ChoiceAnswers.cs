using PocketEngine.Actions;
using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.Ai.Mcts;

/// <summary>
/// More answers to a pending choice than the engine lists. The engine's list is canonical, not exhaustive: of the ways to pick two cards it names "the first two", and of the ways to share out Energy
/// only "fill them in order". That is enough for a player that picks at random, but a search can only find what it is offered. Every answer added here passes the checks the engine makes of a
/// player's own answer.
/// </summary>
internal static class ChoiceAnswers
{
    /// <summary>At most this many answers are added: a search with a few hundred iterations cannot tell more apart.</summary>
    internal const int MostAdded = 12;

    /// <summary>A pick of many cards has thousands of answers, most of them the same cards again: look at this many at most.</summary>
    private const int MostLookedAt = 400;

    /// <summary>`listed` (first, as they were), and other picks of several things or other ways to share them out. The same list when the choice is of one thing.</summary>
    public static IReadOnlyList<PlayerAction> Widen(GameState state, IReadOnlyList<PlayerAction> listed)
    {
        if (state.PendingChoice is not { } pending) return listed;
        var found = pending switch
        {
            { Kind: "distribute", Cardinality: DistributeCardinality d } => Allocations(pending.Candidates, d).Select(a => (Picks: a, Response: ChoiceResponse.ForAllocations(pending.ContextId, a))),
            { Kind: "select", MaxCount: >= 2 } => Picks(pending.Candidates, pending.MaxCount, pending.MinCount).Select(p => (Picks: p, Response: ChoiceResponse.ForSelected(pending.ContextId, p))),
            { Kind: "instance", MaxCount: >= 2 } => Picks(pending.Options.Select(o => new Candidate(o)).ToList(), pending.MaxCount, pending.MinCount)
                .Select(p => (Picks: p, Response: ChoiceResponse.ForInstances(pending.ContextId, p.Select(c => c.Id).ToList()))),
            _ => [],
        };
        var hidden = HiddenCards(state);
        var known = listed.OfType<SubmitChoiceAction>().Select(a => MctsSearch.Key(a)).ToHashSet();
        var says = listed.OfType<SubmitChoiceAction>().Select(a => Says(a.Response.Selected ?? a.Response.Allocations ?? a.Response.GetInstanceIds().Select(id => new Candidate(id)).ToList(), hidden)).ToHashSet();
        var all = new List<PlayerAction>(listed);
        foreach (var (picks, response) in found.Take(MostLookedAt))
        {
            if (all.Count - listed.Count >= MostAdded) break;
            var answer = new SubmitChoiceAction(pending.PlayerId, response);
            if (says.Add(Says(picks, hidden)) && known.Add(MctsSearch.Key(answer))) all.Add(answer);
        }
        return all.Count == listed.Count ? listed : all;
    }

    /// <summary>What an answer amounts to: two copies of a card that is not in play are the same card.</summary>
    private static string Says(IReadOnlyList<Candidate> picks, Dictionary<string, string> hidden) => string.Join('|', picks
        .Select(c => (Id: hidden.GetValueOrDefault(CandidateIds.IsEnergy(c.Id) || CandidateIds.TryEnergyAssign(c.Id, out _, out _) ? c.Id : CandidateIds.ToRaw(c.Id), c.Id), c.Count))
        .OrderBy(c => c.Id, StringComparer.Ordinal).Select(c => $"{c.Id}*{c.Count}"));

    private static Dictionary<string, string> HiddenCards(GameState state) => state.Players.Values
        .SelectMany(p => p.Hand.Concat(p.Deck).Concat(p.Discard)).ToDictionary(c => c.InstanceId, c => c.DefinitionKey, StringComparer.Ordinal);

    /// <summary>Every pick of `most` units in candidate order, then every pick of `fewest` (when that is another number above 1).</summary>
    private static IEnumerable<IReadOnlyList<Candidate>> Picks(IReadOnlyList<Candidate> candidates, int most, int fewest)
    {
        most = Math.Min(most, candidates.Sum(c => Math.Min(c.Count, most)));
        foreach (int size in new[] { most, fewest }.Distinct().Where(s => s >= 2))
            foreach (var pick in Shares(candidates, size, c => c.Count, 0)) yield return pick;
    }

    /// <summary>Every way to spend the whole total: first those that put as much as possible on one candidate, then the rest.</summary>
    private static IEnumerable<IReadOnlyList<Candidate>> Allocations(IReadOnlyList<Candidate> candidates, DistributeCardinality d)
    {
        bool Valid(IReadOnlyList<Candidate> a) => Multisets.NormalizeAllocation(candidates, a, d) != null;
        for (int first = 0; first < candidates.Count; first++)
        {
            var filled = new List<Candidate>(); int left = d.Total;
            for (int i = 0; i < candidates.Count && left > 0; i++)
            {
                var c = candidates[(first + i) % candidates.Count];
                int give = Math.Min(left, Multisets.Capacity(c, d));
                if (give <= 0) continue;
                filled.Add(new Candidate(c.Id, give)); left -= give;
            }
            if (Valid(filled)) yield return filled;
        }
        foreach (var share in Shares(candidates, d.Total, c => Multisets.Capacity(c, d), 0)) if (Valid(share)) yield return share;
    }

    /// <summary>Every way to take exactly `units` from the candidates from `from` on, the first candidates used first.</summary>
    private static IEnumerable<IReadOnlyList<Candidate>> Shares(IReadOnlyList<Candidate> candidates, int units, Func<Candidate, int> capacity, int from)
    {
        if (units == 0) { yield return []; yield break; }
        if (from >= candidates.Count) yield break;
        for (int take = Math.Min(units, capacity(candidates[from])); take >= 0; take--)
            foreach (var rest in Shares(candidates, units - take, capacity, from + 1))
                yield return take == 0 ? rest : [new Candidate(candidates[from].Id, take), .. rest];
    }
}
