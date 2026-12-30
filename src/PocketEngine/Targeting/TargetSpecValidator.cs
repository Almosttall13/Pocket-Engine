namespace PocketEngine.Targeting;

/// <summary>
/// Load-time validation of a single TargetSpec (targeting-schema §15). Collects messages rather
/// than throwing so a loader can report every problem in a card at once.
/// `defined` is the set of result ids visible at this point (§10 scope).
/// </summary>
public static class TargetSpecValidator
{
    public static void Validate(PocketEngine.Effects.Registries reg, TargetSpec spec, ISet<string> defined, string where, List<string> errors)
    {
        switch (spec)
        {
            case SelfTarget: return;
            case ResultReferenceTarget r:
                if (!defined.Contains(r.Ref)) errors.Add($"{where}: resultReference '{r.Ref}' is not defined earlier in scope");
                return;
            case QueryTarget q:
                ValidateQuery(reg, q.Query, defined, where + ".query", errors);
                ValidateSelection(q.Selection, q.Query, where + ".selection", errors);
                return;
        }
    }

    private static void ValidateQuery(PocketEngine.Effects.Registries reg, TargetQuery q, ISet<string> defined, string where, List<string> errors)
    {
        foreach (var kind in q.Kinds)
            if (!Zones.Entities.Contains(kind)) errors.Add($"{where}: unknown entity '{kind}'");
        if (q.AlsoEntities.Count > 0)
        {
            // The one combination that exists: a Tool or the Stadium. A Tool is found attached, the Stadium on the table, so the
            // zone must name exactly those two places (otherwise the "card" half would also search hands and decks).
            var kinds = q.Kinds.ToList();
            bool toolOrStadium = kinds.Count == 2 && kinds.Contains("tool") && kinds.Contains("card");
            bool zoneOk = q.Zone.Locations.Count == 2 && q.Zone.Locations.Contains(Zones.Attached) && q.Zone.Locations.Contains(Zones.Stadium);
            if (!toolOrStadium || !zoneOk)
                errors.Add($"{where}: a query may list several entity kinds only as [\"tool\", \"card\"] over zone [\"attached\", \"stadium\"] (a Tool or the Stadium)");
        }
        if (!Zones.Owners.Contains(q.Owner)) errors.Add($"{where}: unknown owner '{q.Owner}'");
        foreach (var z in q.Zone.Locations)
            if (!Zones.All.Contains(z)) errors.Add($"{where}: unknown zone '{z}'");
        if (q.Zone.AttachedToRef != null && !defined.Contains(q.Zone.AttachedToRef))
            errors.Add($"{where}: attachedTo.resultReference '{q.Zone.AttachedToRef}' is not defined earlier in scope");
        if (q.Zone.AttachedToQuery != null) ValidateQuery(reg, q.Zone.AttachedToQuery, defined, where + ".zone.attachedTo", errors);
        foreach (var rel in q.Relationships)
        {
            if (rel.Type != "selectedBy") errors.Add($"{where}: unknown relationship '{rel.Type}' (affectedBy/relatedTo are deferred)");
            else if (!defined.Contains(rel.Ref)) errors.Add($"{where}: selectedBy '{rel.Ref}' is not defined earlier in scope");
        }
        foreach (var p in q.Filters)
        {
            if (!PredicateChecks.IsKnown(reg, p.Check)) { errors.Add($"{where}: unknown filter check '{p.Check}'"); continue; }
            // A filter is evaluated while the candidates are being found, with no results to read: a `value` that is a reference would silently read 0.
            if (p.Value.ValueKind == System.Text.Json.JsonValueKind.Object && p.Value.TryGetProperty("ref", out _))
                errors.Add($"{where}.filters: a filter cannot compare against an earlier result (`value` is a reference); do that in the effect's `condition`, or select by `selectedBy` / `attachedTo`");
            if (reg.Predicates.TryGet(p.Check, out var resultCheck) && resultCheck.Subject == PocketEngine.Effects.CheckSubject.Result)
                errors.Add($"{where}.filters: `{p.Check}` reads an earlier result, which a filter cannot see; use it in the effect's `condition`");
            // the check's own rules for how it is written (a value from its vocabulary, a number where one is needed): same as in a `condition`
            if (reg.Predicates.TryGet(p.Check, out var check)) check.Validate?.Invoke(p, where + ".filters", errors);
        }
    }

    private static void ValidateSelection(SelectionSpec s, TargetQuery query, string where, List<string> errors)
    {
        switch (s.Cardinality)
        {
            case ExactlyCardinality e when e.Value < 0: errors.Add($"{where}: exactly.value < 0"); break;
            case PlayerChoiceCardinality pc when pc.Min < 0 || pc.Min > pc.Max: errors.Add($"{where}: playerChoice requires 0 <= min <= max"); break;
            case DistributeCardinality d when d.Total < 0: errors.Add($"{where}: distribute.total < 0"); break;
            case DistributeCardinality d when d.PerTargetMax is < 1: errors.Add($"{where}: distribute.perTargetMax < 1"); break;
        }
        if (s.Cardinality is ExactlyCardinality { Per: { Filter: { Count: > 0 } } per }
            && PocketEngine.Effects.MeasureRegistry.FilterProblem(new PocketEngine.Model.EffectPer { Subject = per.Subject, Count = per.Count, Filter = per.Filter }) is { } problem)
            errors.Add($"{where}.cardinality.value.per: {problem}");
        bool isAll = s.Cardinality is AllCardinality;
        // `exactly k` of a set that may hold more than k is a decision (or a random pick): with no selectionMode it loads, then throws in the middle of a game.
        // Only a query that can never hold two Pokemon (one side's Active Spot) may leave the mode out.
        if (s.Cardinality is ExactlyCardinality { Per: not null } or ExactlyCardinality { Value: > 0 } && s.SelectionMode == null && !StructurallySingle(query))
            errors.Add($"{where}: 'exactly' over a query that can match more than one candidate needs selectionMode 'choose' (with a chooser) or 'random'");
        if (s.SelectionMode == SelectionModes.Choose && s.Chooser is not (SelectionModes.Controller or SelectionModes.Opponent))
            errors.Add($"{where}: selectionMode 'choose' requires chooser 'controller' or 'opponent'");
        if (s.SelectionMode is SelectionModes.Random && s.Chooser != null) errors.Add($"{where}: selectionMode 'random' must not have a chooser");
        if (isAll && (s.SelectionMode != null || s.Chooser != null)) errors.Add($"{where}: cardinality 'all' must not have selectionMode/chooser");
        if (s.SelectionMode is not (null or SelectionModes.Choose or SelectionModes.Random or SelectionModes.Top)) errors.Add($"{where}: unknown selectionMode '{s.SelectionMode}'");
        // "top" means a deck's top cards: one player's deck, as cards, picked as `exactly k` with nobody choosing. Anywhere else there is no "top".
        if (s.SelectionMode == SelectionModes.Top)
        {
            if (s.Cardinality is not ExactlyCardinality) errors.Add($"{where}: selectionMode 'top' is only defined for cardinality 'exactly'");
            if (s.Chooser != null) errors.Add($"{where}: selectionMode 'top' must not have a chooser");
            if (query.Entity != "card" || query.Zone.Locations.Count != 1 || query.Zone.Locations[0] != Zones.Deck || query.Owner is not ("self" or "opponent"))
                errors.Add($"{where}: selectionMode 'top' picks a deck's top cards: it needs entity 'card', zone 'deck' alone, and owner 'self' or 'opponent'");
            // With a filter it would quietly mean "the top k cards that MATCH" (digging past the others), which is not "the top k cards".
            if (query.Filters.Count > 0 || query.Relationships.Count > 0) errors.Add($"{where}: selectionMode 'top' takes the deck's top cards whatever they are: it cannot have filters or relationships");
        }
        if (s.WithReplacement && (s.SelectionMode != SelectionModes.Random || s.Cardinality is not ExactlyCardinality)) errors.Add($"{where}: 'withReplacement' only applies to a random 'exactly' selection");
        if (s.SelectionMode == SelectionModes.Random && s.Cardinality is not ExactlyCardinality) errors.Add($"{where}: 'random' is only defined for cardinality 'exactly'");
        if (s.Cardinality is DistributeCardinality && s.SelectionMode != SelectionModes.Choose) errors.Add($"{where}: 'distribute' requires selectionMode 'choose'");
        if (s.Cardinality is PlayerChoiceCardinality && s.SelectionMode != SelectionModes.Choose) errors.Add($"{where}: 'playerChoice' requires selectionMode 'choose'");
    }

    /// <summary>The query can match at most one candidate whatever the board looks like: one side's Active Spot.</summary>
    private static bool StructurallySingle(TargetQuery q) =>
        q.Entity == "pokemon" && q.Owner is "self" or "opponent" && q.Zone.AttachedToQuery == null && q.Zone.AttachedToRef == null
        && q.Zone.Locations.Count == 1 && q.Zone.Locations[0] == Zones.Active;
}
