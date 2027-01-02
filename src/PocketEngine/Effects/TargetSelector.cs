using PocketEngine.Actions;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;

namespace PocketEngine.Effects;

/// <summary>Everything TargetSelector needs to evaluate a spec. Built from a ResolutionContext, or from plain state for legality checks (CanSatisfy).</summary>
public sealed class SelectionEnv
{
    public required GameState State { get; init; }
    public required CardDatabase CardDB { get; init; }
    /// <summary>The effect's CONTROLLER: "owner: self" is resolved relative to this player.</summary>
    public required string ActingPlayerId { get; init; }
    public string? SourceInstanceId { get; init; }
    public IReadOnlyDictionary<string, ResolvedResult> Results { get; init; } = new Dictionary<string, ResolvedResult>();
    public IRandomProvider? Rng { get; init; }
    public Func<CountSpec, int>? CountResolver { get; init; }
    public List<string>? AttackCost { get; init; }
    /// <summary>How many Tools a Pokemon may hold, for the `toolSlotFree` filter where there is no `Ctx` to ask (null: one).</summary>
    public Func<CardInstance, int>? ToolCapacity { get; init; }
    /// <summary>The resolution in progress, when the query is evaluated by an effect: lets a filter ask about the live game (`playedThisTurn`, `evolutionInHand`). Null for legality probes.</summary>
    public ResolutionContext? Ctx { get; init; }

    public PlayerState Me => State.Player(ActingPlayerId);
    public PlayerState Opponent => State.OpponentOf(ActingPlayerId);
}

public enum SelectionKind { Auto, Random, Supplied, Pending }

/// <summary>What a pause needs to raise a PendingChoice. Pure data - the engine assigns the deterministic contextId.</summary>
public sealed record SelectionRequest(
    string Kind,                         // "select" | "distribute"
    string Chooser,                      // "controller" | "opponent"
    CandidateSet Candidates,             // frozen at raise time
    int EffectiveMin, int EffectiveMax,  // select: bounds after clamping to |candidates| (§7.4)
    DistributeCardinality? Distribute,   // distribute: effective total (§7.4)
    string Visibility,                   // "public" | "chooserOnly"
    string? Prompt,
    ChoicePrompt? PromptMessage = null); // the same question as a message key and arguments

public sealed class SelectionOutcome
{
    public SelectedTargets? Targets { get; init; }
    public SelectionRequest? Request { get; init; }
    public SelectionKind Kind { get; init; }
    public bool IsPending => Request != null;
    /// <summary>True when a real decision existed (answered or pending). Used to forbid two dependent choices inside one primitive.</summary>
    public bool NeededDecision => Kind is SelectionKind.Supplied or SelectionKind.Pending;
}

/// <summary>
/// The targeting pipeline (targeting-schema §1): Evaluate (TargetQuery -> CandidateSet, a pure
/// function), Select (CandidateSet + SelectionSpec -> SelectedTargets, or a request to pause),
/// Revalidate (§9) and CanSatisfy (§14.2). Replaces the old chooseOwn/chooseOpponent string parser.
/// </summary>
public static class TargetSelector
{
    /// <summary>Fixed, ruleset-independent ordering used to order Energy candidates on one host (§12.5).</summary>
    private static readonly string[] EnergyTypeOrder = PocketEngine.Model.EnergyTypes.All.ToArray();

    // ------------------------------------------------------------------ Evaluate

    public static CandidateSet Evaluate(TargetQuery q, SelectionEnv env)
    {
        var owners = OwnersOf(q.Owner, env);
        // Several kinds (Tool + Stadium) pool into one candidate set, in the order the card lists them: one prompt offers them all.
        return new CandidateSet(q.Kinds.SelectMany(kind => kind switch
        {
            "pokemon" => PokemonCandidates(q, owners, env),
            "card" => CardCandidates(q, owners, env),
            "energy" => EnergyCandidates(q, owners, env),
            "tool" => ToolCandidates(q, owners, env),
            _ => throw new InvalidOperationException($"Unknown entity '{kind}'"),
        }));
    }

    /// <summary>Energy candidates on an explicit host list (used by primitives that already resolved their hosts).</summary>
    public static CandidateSet EvaluateEnergyOn(IEnumerable<CardInstance> hosts, IReadOnlyList<Predicate> filters, SelectionEnv env) =>
        new(hosts.SelectMany(h => EnergyOnHost(h, filters, Array.Empty<Relationship>(), env)));

    private static List<PlayerState> OwnersOf(string owner, SelectionEnv env) => owner switch
    {
        "self" => new() { env.Me },
        "opponent" => new() { env.Opponent },
        _ => new() { env.Me, env.Opponent }, // "any" (or omitted): controller's side first, for stable ordering
    };

    private static IEnumerable<Candidate> PokemonCandidates(TargetQuery q, List<PlayerState> owners, SelectionEnv env)
    {
        foreach (var owner in owners)
        {
            var instances = new List<CardInstance>();
            if (q.Zone.Locations.Contains(Zones.Active) && owner.Active != null) instances.Add(owner.Active);
            if (q.Zone.Locations.Contains(Zones.Bench)) instances.AddRange(owner.Bench);
            foreach (var inst in instances)
            {
                var subject = new PredicateSubject(inst, env.CardDB.Get(inst.DefinitionKey), InPlay: true);
                var c = Admit(new Candidate(CandidateIds.Pokemon(inst.InstanceId)), subject, q.Filters, q.Relationships, env);
                if (c != null) yield return c.Value;
            }
        }
    }

    /// <summary>
    /// "card" entity candidates: hand/discard/deck per player (§12.5 ordering), plus - unlike every other
    /// zone here - the single shared Stadium slot, which belongs to neither player exclusively (it affects
    /// both while in play), so it's yielded once regardless of the query's `owner` rather than per-owner.
    /// </summary>
    private static IEnumerable<Candidate> CardCandidates(TargetQuery q, List<PlayerState> owners, SelectionEnv env)
    {
        if (q.Zone.Locations.Contains(Zones.Stadium) && env.State.StadiumInPlay is { } stadium)
        {
            var subject = new PredicateSubject(null, env.CardDB.Has(stadium.DefinitionKey) ? env.CardDB.Get(stadium.DefinitionKey) : null);
            var stadiumCandidate = Admit(new Candidate(CandidateIds.Card(stadium.InstanceId)), subject, q.Filters, q.Relationships, env);
            if (stadiumCandidate != null) yield return stadiumCandidate.Value;
        }
        foreach (var owner in owners)
        {
            // §12.5 ordering: hand, then discard, then deck.
            var zones = new List<IEnumerable<CardInstance>>();
            // The Trainer being played is still in the hand while the game asks whether it may be played, but it has left it by the time it resolves: it is never one of "the cards in your hand" it asks for (Maintenance with one other card).
            if (q.Zone.Locations.Contains(Zones.Hand)) zones.Add(owner.Hand.Where(c => c.InstanceId != env.SourceInstanceId));
            if (q.Zone.Locations.Contains(Zones.Discard)) zones.Add(owner.Discard);
            if (q.Zone.Locations.Contains(Zones.Deck)) zones.Add(owner.Deck);
            foreach (var inst in zones.SelectMany(z => z))
            {
                var subject = new PredicateSubject(inst, env.CardDB.Get(inst.DefinitionKey));
                var c = Admit(new Candidate(CandidateIds.Card(inst.InstanceId)), subject, q.Filters, q.Relationships, env);
                if (c != null) yield return c.Value;
            }
        }
    }

    /// <summary>The Pokemon an Energy/Tool query is scoped to: a nested query, a stored result, or (default) the owner's whole board.</summary>
    private static List<CardInstance> HostsOf(TargetQuery q, List<PlayerState> owners, SelectionEnv env)
    {
        IEnumerable<CardInstance> hosts;
        if (q.Zone.AttachedToQuery != null)
            hosts = InstancesOf(Evaluate(q.Zone.AttachedToQuery, env).Candidates.Select(c => c.Id), env);
        else if (q.Zone.AttachedToRef != null)
            hosts = InstancesOf(env.Results.TryGetValue(q.Zone.AttachedToRef, out var r) ? Revalidate(r, env).Ids : Array.Empty<string>(), env);
        else
            hosts = owners.SelectMany(o => o.AllBoardPokemon());
        var ownerIds = owners.Select(o => o.PlayerId).ToHashSet();
        return hosts.Where(h => ownerIds.Contains(h.OwnerId)).ToList();
    }

    private static IEnumerable<Candidate> EnergyCandidates(TargetQuery q, List<PlayerState> owners, SelectionEnv env)
    {
        var found = new List<Candidate>();
        // Energy attached to Pokemon (scoped by `attachedTo`, default: the owners' whole board)...
        if (q.Zone.Locations.Contains(Zones.Attached))
            found.AddRange(HostsOf(q, owners, env).SelectMany(h => EnergyOnHost(h, q.Filters, q.Relationships, env)));
        // ...and/or Energy in a player's Energy Discard Pile (Volkner, Flame Patch): one candidate per type, with the pile's count of it.
        if (q.Zone.Locations.Contains(Zones.EnergyDiscard))
            foreach (var owner in owners)
                found.AddRange(EnergyInDiscardPile(owner, q.Filters, q.Relationships, env));
        return found;
    }

    private static IEnumerable<Candidate> EnergyInDiscardPile(PlayerState owner, IReadOnlyList<Predicate> filters, IReadOnlyList<Relationship> rels, SelectionEnv env)
    {
        foreach (var type in owner.EnergyDiscard.Distinct().OrderBy(TypeRank).ThenBy(t => t, StringComparer.Ordinal))
        {
            int count = owner.EnergyDiscard.Count(e => e == type);
            var subject = new PredicateSubject(null, null, type, count, InPlay: false);
            var c = Admit(new Candidate(CandidateIds.EnergyDiscard(owner.PlayerId, type), count), subject, filters, rels, env);
            if (c != null) yield return c.Value;
        }
    }

    /// <summary>One candidate per host that has a Tool attached (id "tool:&lt;host&gt;", schema §2). Filters are evaluated against the Tool's own card definition.</summary>
    private static IEnumerable<Candidate> ToolCandidates(TargetQuery q, List<PlayerState> owners, SelectionEnv env)
    {
        if (!q.Zone.Locations.Contains(Zones.Attached)) yield break;
        foreach (var host in HostsOf(q, owners, env))
        {
            foreach (var tool in host.AttachedTools) // every Tool, not just the first: a ruleset may let a Pokemon hold several
            {
                var toolDef = env.CardDB.Has(tool.DefinitionKey) ? env.CardDB.Get(tool.DefinitionKey) : null;
                if (toolDef == null && q.Filters.Count > 0) continue; // can't evaluate a filter against an unknown tool
                var c = Admit(new Candidate(CandidateIds.Tool(host.InstanceId, tool.InstanceId)), new PredicateSubject(host, toolDef), q.Filters, q.Relationships, env);
                if (c != null) yield return c.Value;
            }
        }
    }

    private static IEnumerable<Candidate> EnergyOnHost(CardInstance host, IReadOnlyList<Predicate> filters, IReadOnlyList<Relationship> rels, SelectionEnv env)
    {
        var def = env.CardDB.Get(host.DefinitionKey);
        foreach (var type in host.AttachedEnergy.Distinct().OrderBy(TypeRank).ThenBy(t => t, StringComparer.Ordinal))
        {
            int count = host.AttachedEnergy.Count(e => e == type);
            var subject = new PredicateSubject(host, def, type, count, InPlay: true);
            var c = Admit(new Candidate(CandidateIds.Energy(host.InstanceId, type), count), subject, filters, rels, env);
            if (c != null) yield return c.Value;
        }
    }

    private static int TypeRank(string t) { int i = Array.IndexOf(EnergyTypeOrder, t); return i < 0 ? EnergyTypeOrder.Length : i; }

    /// <summary>Conjunctive (§12.3): every filter and every relationship must match. Relationships may reduce an Energy candidate's count.</summary>
    private static Candidate? Admit(Candidate c, PredicateSubject subject, IReadOnlyList<Predicate> filters, IReadOnlyList<Relationship> rels, SelectionEnv env)
    {
        foreach (var f in filters)
            if (!Predicates.Evaluate(env.CardDB.Registries, f, subject, env.AttackCost, permissiveUnknown: false, toolCapacity: env.ToolCapacity, sourceInstanceId: env.SourceInstanceId, ctx: env.Ctx)) return null;

        foreach (var rel in rels)
        {
            var stored = env.Results.TryGetValue(rel.Ref, out var r) ? Revalidate(r, env) : SelectedTargets.Empty;
            int selected = stored.CountOf(c.Id);
            if (!rel.Negate)
            {
                if (selected == 0) return null;
                c = c with { Count = Math.Min(c.Count, selected) };
            }
            else
            {
                int remaining = c.Count - selected;
                if (remaining <= 0) return null;
                c = c with { Count = remaining };
            }
        }
        return c;
    }

    private static IEnumerable<CardInstance> InstancesOf(IEnumerable<string> ids, SelectionEnv env)
    {
        foreach (var id in ids)
            if (CandidateIds.TryPokemon(id, out var raw) && FindBoard(env.State, raw) is { } found) yield return found.Instance;
    }

    /// <summary>
    /// A Pokemon strictly ON THE BOARD (Active/Bench). Deliberately not PlayerState.FindInstance, which also
    /// searches Hand, Discard and Deck: a Knocked-Out Pokemon keeps its InstanceId in Discard, and "still in
    /// play" must mean a zone check, not an identity check (targeting-schema §2, §9).
    /// </summary>
    private static (CardInstance Instance, PlayerState Owner)? FindBoard(GameState state, string instanceId)
    {
        foreach (var p in state.Players.Values)
            if (p.OnBoard(instanceId) is { } i) return (i, p);
        return null;
    }

    // ------------------------------------------------------------------ Revalidate (§9)

    /// <summary>
    /// Drops members that are no longer valid: zone-based for Pokemon/cards (a Knocked-Out Pokemon
    /// keeps its InstanceId in Discard, so identity alone proves nothing), count-clamped for Energy.
    /// The result may be empty, which is a valid, well-formed value (§13).
    /// </summary>
    public static SelectedTargets Revalidate(ResolvedResult stored, SelectionEnv env)
    {
        if (stored.Targets == null) return SelectedTargets.Empty;
        var origin = stored.Origin ?? ResultOrigin.AnyBoardPokemon(env.ActingPlayerId);
        var controller = env.State.Player(origin.ControllerPlayerId);
        var allowed = origin.Owner switch
        {
            "self" => new List<PlayerState> { controller },
            "opponent" => new List<PlayerState> { env.State.OpponentOf(controller.PlayerId) },
            _ => new List<PlayerState> { controller, env.State.OpponentOf(controller.PlayerId) },
        };

        var kept = new List<Candidate>();
        foreach (var t in stored.Targets.Targets)
        {
            if (CandidateIds.TryPokemon(t.Id, out var pid))
            {
                bool ok = allowed.Any(o =>
                    (origin.Locations.Contains(Zones.Active) && o.Active?.InstanceId == pid) ||
                    (origin.Locations.Contains(Zones.Bench) && o.Bench.Any(b => b.InstanceId == pid)));
                if (ok) kept.Add(t);
            }
            else if (CandidateIds.TryCard(t.Id, out var cid))
            {
                bool ok = allowed.Any(o =>
                    (origin.Locations.Contains(Zones.Hand) && o.Hand.Any(c => c.InstanceId == cid)) ||
                    (origin.Locations.Contains(Zones.Discard) && o.Discard.Any(c => c.InstanceId == cid)) ||
                    (origin.Locations.Contains(Zones.Deck) && o.Deck.Any(c => c.InstanceId == cid)));
                if (ok) kept.Add(t);
            }
            else if (CandidateIds.TryAttachedEnergy(t.Id, out var hostId, out var type))
            {
                var host = FindBoard(env.State, hostId);
                if (host == null || allowed.All(o => o.PlayerId != host.Value.Owner.PlayerId)) continue;
                int now = host.Value.Instance.AttachedEnergy.Count(e => e == type);
                if (now > 0) kept.Add(t with { Count = Math.Min(t.Count, now) });
            }
            else if (CandidateIds.TryDiscardEnergy(t.Id, out var pileOwnerId, out var pileType))
            {
                if (allowed.All(o => o.PlayerId != pileOwnerId)) continue;
                int now = env.State.Player(pileOwnerId).EnergyDiscard.Count(e => e == pileType);
                if (now > 0) kept.Add(t with { Count = Math.Min(t.Count, now) });
            }
            else if (CandidateIds.TryToolCard(t.Id, out var toolHostId, out var toolCardId))
            {
                var host = FindBoard(env.State, toolHostId);
                var tools = host?.Instance.AttachedTools;
                if (host != null && tools!.Count > 0 && (toolCardId == null || tools.Any(x => x.InstanceId == toolCardId)) && allowed.Any(o => o.PlayerId == host.Value.Owner.PlayerId)) kept.Add(t);
            }
            // anything else is not revalidatable -> dropped
        }
        return new SelectedTargets(kept);
    }

    // ------------------------------------------------------------------ Select (§7)

    public static SelectionOutcome Select(QueryTarget spec, CandidateSet cands, SelectionEnv env, ChoiceData? supplied = null)
    {
        var sel = spec.Selection;
        int n = cands.TotalMultiplicity, m = cands.Size;

        switch (sel.Cardinality)
        {
            case AllCardinality:
                return Auto(new SelectedTargets(cands.Candidates));

            case ExactlyCardinality ex:
            {
                int v = ex.Per != null ? (env.CountResolver ?? throw new InvalidOperationException("exactly.per needs a CountResolver"))(ex.Per) : ex.Value;
                // "Chosen 1 more time for this attack" (Drayden): the timed tags on the acting player's team that name the attack in progress.
                if (sel.WithReplacement && env.Ctx?.CurrentAttackId is { } atk)
                    foreach (var t in env.State.Player(env.ActingPlayerId).TeamExtraPicks) if (t.AttackId == atk && t.IsValidNow(env.State.TurnNumber)) v += t.Amount;
                if (sel.WithReplacement && n > 0 && v > 0) // k independent picks from everything: a candidate may come up several times (its Count says how many)
                {
                    var rng = env.Rng ?? throw new InvalidOperationException("random selection needs an IRandomProvider");
                    var picked = new Dictionary<string, int>();
                    for (int i = 0; i < v; i++) { var id = rng.Pick(cands.Candidates.Select(c => c.Id).ToList()); picked[id] = picked.GetValueOrDefault(id) + 1; }
                    return new SelectionOutcome { Kind = SelectionKind.Random, Targets = new SelectedTargets(cands.Candidates.Where(c => picked.ContainsKey(c.Id)).Select(c => new Candidate(c.Id, picked[c.Id]))) };
                }
                int k = Math.Min(Math.Max(0, v), n);
                if (k == 0) return Auto(SelectedTargets.Empty);
                if (sel.SelectionMode == SelectionModes.Random)
                    return new SelectionOutcome { Kind = SelectionKind.Random, Targets = Sample(cands, k, env.Rng ?? throw new InvalidOperationException("random selection needs an IRandomProvider")) };
                if (sel.SelectionMode == SelectionModes.Top) // the deck's top k cards: candidates come in deck order, top first (CardCandidates)
                    return Auto(new SelectedTargets(cands.Candidates.Take(k)));
                return SelectSubset(spec, cands, env, supplied, k, k);
            }

            case PlayerChoiceCardinality pc:
                return SelectSubset(spec, cands, env, supplied, Math.Min(pc.Min, n), Math.Min(pc.Max, n));

            case DistributeCardinality d:
                return SelectAllocation(spec, cands, env, supplied, d);

            default:
                throw new InvalidOperationException($"Unknown cardinality {sel.Cardinality.GetType().Name}");
        }

        static SelectionOutcome Auto(SelectedTargets t) => new() { Kind = SelectionKind.Auto, Targets = t };
    }

    /// <summary>Handles `exactly k` and `playerChoice emin..emax` (both already clamped to N). Raises a choice only if >1 distinct valid selection exists (§7.3).</summary>
    private static SelectionOutcome SelectSubset(QueryTarget spec, CandidateSet cands, SelectionEnv env, ChoiceData? supplied, int emin, int emax)
    {
        int n = cands.TotalMultiplicity, m = cands.Size;
        if (emax == 0) return new SelectionOutcome { Kind = SelectionKind.Auto, Targets = SelectedTargets.Empty };

        if (emin == emax)
        {
            int k = emin;
            if (k == n) return new SelectionOutcome { Kind = SelectionKind.Auto, Targets = new SelectedTargets(cands.Candidates) };
            if (m == 1) return new SelectionOutcome { Kind = SelectionKind.Auto, Targets = new SelectedTargets(new[] { new Candidate(cands.Candidates[0].Id, k) }) };
        }
        // Otherwise: 0 < k < N with >= 2 distinct candidates, or a range of sizes -> more than one distinct valid selection exists.

        var chooser = spec.Selection.Chooser
            ?? throw new InvalidOperationException("A selection needing a decision must declare selectionMode 'choose' with a chooser (schema §7.2)");

        if (TryReadSubset(cands, supplied, emin, emax) is { } answered)
            return new SelectionOutcome { Kind = SelectionKind.Supplied, Targets = answered };

        // A count worked out from the game ("until they have 4 cards in their hand", Nasty Notice) is asked for as the number it came to. Only the message
        // says it: the English prompt is saved and hashed, so a match saved while it is asked still loads.
        var asked = spec.Selection.Cardinality is ExactlyCardinality { Per: not null }
            ? spec with { Selection = spec.Selection with { Cardinality = new ExactlyCardinality(emax) } } : spec;

        return new SelectionOutcome
        {
            Kind = SelectionKind.Pending,
            Request = new SelectionRequest("select", chooser, cands, emin, emax, null, VisibilityOf(spec.Query), spec.Selection.Prompt ?? Describe(spec), DescribeMessage(asked)),
        };
    }

    private static SelectionOutcome SelectAllocation(QueryTarget spec, CandidateSet cands, SelectionEnv env, ChoiceData? supplied, DistributeCardinality d)
    {
        int m = cands.Size;
        long capSum = cands.Candidates.Sum(c => (long)Multisets.Capacity(c, d));
        int total = (int)Math.Min(d.Total, capSum);
        if (total == 0) return new SelectionOutcome { Kind = SelectionKind.Auto, Targets = SelectedTargets.Empty };

        if (d.Exact && m == 1)
            return new SelectionOutcome { Kind = SelectionKind.Auto, Targets = new SelectedTargets(new[] { new Candidate(cands.Candidates[0].Id, total) }) };
        if (d.Exact && total == capSum)
            return new SelectionOutcome { Kind = SelectionKind.Auto, Targets = new SelectedTargets(cands.Candidates.Select(c => new Candidate(c.Id, Multisets.Capacity(c, d)))) };

        var chooser = spec.Selection.Chooser
            ?? throw new InvalidOperationException("distribute must declare a chooser (schema §7.2)");
        var effective = d with { Total = total };

        if (TryReadAllocation(cands, supplied, effective) is { } answered)
            return new SelectionOutcome { Kind = SelectionKind.Supplied, Targets = answered };

        return new SelectionOutcome
        {
            Kind = SelectionKind.Pending,
            Request = new SelectionRequest("distribute", chooser, cands, 0, total, effective, VisibilityOf(spec.Query), spec.Selection.Prompt ?? Describe(spec), DescribeMessage(spec)),
        };
    }

    // -- supplied answers (scripted callers and resumed ChoiceResponses, §14.1 / ChoiceData) --

    private static SelectedTargets? TryReadSubset(CandidateSet cands, ChoiceData? supplied, int emin, int emax)
    {
        if (supplied == null) return null;
        List<Candidate> picks;
        if (supplied.Selected != null)
            // A canonical answer, strict: validated below, never truncated. An EMPTY list is a real answer
            // ("select nothing", valid when the minimum is 0), which is different from no answer (null).
            picks = supplied.Selected.ToList();
        else
        {
            // Legacy raw-instance-id answers. Lenient like the pre-schema code: ignore non-candidates, cap at max.
            var raw = supplied.InstanceIds is { Count: > 0 } ids ? ids.ToList()
                    : supplied.TargetInstanceId != null ? new List<string> { supplied.TargetInstanceId } : new List<string>();
            if (raw.Count == 0) return null; // nothing supplied: the step must pause (or auto-resolve) on its own
            picks = new List<Candidate>();
            foreach (var r in raw)
            {
                if (picks.Count >= emax) break;
                var id = cands.Candidates.Select(c => c.Id).FirstOrDefault(cid => CandidateIds.ToRaw(cid) == r && !CandidateIds.IsEnergy(cid));
                if (id != null) picks.Add(new Candidate(id));
            }
        }
        return Multisets.NormalizeSubset(cands.Candidates, picks, emin, emax);
    }

    private static SelectedTargets? TryReadAllocation(CandidateSet cands, ChoiceData? supplied, DistributeCardinality effective)
    {
        if (supplied?.Allocations is not { } allocations) return null; // null = nothing supplied; [] = spend nothing (valid only if !Exact)
        return Multisets.NormalizeAllocation(cands.Candidates, allocations, effective);
    }

    // -- random selection (§12.4) --

    /// <summary>
    /// Draws k units without replacement from the ordered set expanded by count. Exactly k RNG
    /// calls (one Pick per unit) regardless of candidate contents, so seeded games stay stable
    /// across refactors that don't change k. Changing this procedure is a replay-breaking change.
    /// </summary>
    public static SelectedTargets Sample(CandidateSet cands, int k, IRandomProvider rng)
    {
        var units = new List<string>();
        foreach (var c in cands.Candidates)
            for (int i = 0; i < c.Count; i++) units.Add(c.Id);
        var picked = new Dictionary<string, int>();
        for (int i = 0; i < k && units.Count > 0; i++)
        {
            var id = rng.Pick(units);
            units.Remove(id); // removes one unit of that id; units of one id are interchangeable
            picked[id] = picked.GetValueOrDefault(id) + 1;
        }
        return new SelectedTargets(cands.Candidates.Where(c => picked.ContainsKey(c.Id)).Select(c => new Candidate(c.Id, picked[c.Id])));
    }

    // ------------------------------------------------------------------ References and legality

    /// <summary>Resolves a resultReference: stored SelectedTargets, revalidated on use. Unknown ref -> empty (a no-op, as before).</summary>
    public static SelectedTargets ResolveReference(ResultReferenceTarget r, SelectionEnv env) =>
        env.Results.TryGetValue(r.Ref, out var stored) ? Revalidate(stored, env) : SelectedTargets.Empty;

    /// <summary>
    /// Pure legality check (§14.2), using the SAME Evaluate as resolution. Only specs that declare
    /// `required` can make an action illegal. Steps depending on an unresolved ref are assumed
    /// satisfiable (conservative: never hides a legal action). "Required" is read as the NOMINAL
    /// minimum (at least 1) being reachable - the clamped effective minimum is always satisfiable
    /// by definition, which would make the flag meaningless.
    /// </summary>
    public static bool CanSatisfy(TargetSpec spec, SelectionEnv env)
    {
        if (spec is not QueryTarget q || !q.Selection.Required) return true;
        if (DependsOnUnresolved(q.Query, env)) return true;

        var cands = Evaluate(q.Query, env);
        long n = cands.TotalMultiplicity;
        switch (q.Selection.Cardinality)
        {
            case AllCardinality: return n >= 1;
            case ExactlyCardinality e:
            {
                int v = e.Per == null ? e.Value : env.CountResolver?.Invoke(e.Per) ?? -1;
                return v < 0 ? true : n >= Math.Max(1, v);
            }
            case PlayerChoiceCardinality p: return n >= Math.Max(1, p.Min);
            case DistributeCardinality d: return cands.Candidates.Sum(c => (long)Multisets.Capacity(c, d)) >= Math.Max(1, d.Total);
            default: return true;
        }
    }

    private static bool DependsOnUnresolved(TargetQuery q, SelectionEnv env) =>
        (q.Zone.AttachedToRef != null && !env.Results.ContainsKey(q.Zone.AttachedToRef)) ||
        q.Relationships.Any(r => !env.Results.ContainsKey(r.Ref)) ||
        (q.Zone.AttachedToQuery != null && DependsOnUnresolved(q.Zone.AttachedToQuery, env));

    // ------------------------------------------------------------------ Presentation / visibility

    /// <summary>Deck and hand contents are hidden information: the candidate list goes only to the chooser (§14.3).</summary>
    public static string VisibilityOf(TargetQuery q) =>
        q.Entity == "card" && (q.Zone.Locations.Contains(Zones.Deck) || q.Zone.Locations.Contains(Zones.Hand)) ? "chooserOnly" : "public";

    public static string Describe(QueryTarget spec)
    {
        if (spec.Selection.Prompt != null) return spec.Selection.Prompt;
        return spec.Selection.Cardinality switch
        {
            ExactlyCardinality e => $"Choose {e.Value} {spec.Query.EntityLabel}",
            PlayerChoiceCardinality p => p.Max == int.MaxValue ? $"Choose any number of {spec.Query.EntityLabel}" : $"Choose {p.Min}-{p.Max} {spec.Query.EntityLabel}",
            DistributeCardinality d => $"Distribute {d.Total} among {spec.Query.EntityLabel}",
            _ => $"Choose {spec.Query.EntityLabel}",
        };
    }

    /// <summary><see cref="Describe"/> as a message key and arguments: the authored prompt when there is one, else the question its cardinality asks.</summary>
    public static ChoicePrompt DescribeMessage(QueryTarget spec)
    {
        if (spec.Selection.PromptMessage is { } message) return message;
        if (spec.Selection.Prompt is { } prompt) return ChoicePrompt.Authored(LocalizedText.FromPlainString(prompt));
        var kinds = PromptArg.Kinds("kinds", spec.Query.Kinds);
        return spec.Selection.Cardinality switch
        {
            ExactlyCardinality e => ChoicePrompt.Of("prompt.choose.exactly", PromptArg.Number("count", e.Value), kinds),
            PlayerChoiceCardinality p => p.Max == int.MaxValue ? ChoicePrompt.Of("prompt.choose.any", kinds)
                : ChoicePrompt.Of("prompt.choose.range", PromptArg.Number("min", p.Min), PromptArg.Number("max", p.Max), kinds),
            DistributeCardinality d => ChoicePrompt.Of("prompt.distribute", PromptArg.Number("total", d.Total), kinds),
            _ => ChoicePrompt.Of("prompt.choose", kinds),
        };
    }
}
