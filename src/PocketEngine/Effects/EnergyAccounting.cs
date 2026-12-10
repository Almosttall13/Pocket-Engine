using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.Effects;

/// <summary>
/// The ONE place that answers "how much Energy does this Pokemon have, for paying a cost?". Raw attachments are a list of types; a passive
/// <c>EnergyMultiplier</c> (Serperior's Jungle Totem: "each Grass Energy attached to your Grass Pokemon provides 2 Grass Energy") makes one
/// attached Energy provide several units. Attack costs ask here instead of counting the attachment list, so a new "provides N" source is an
/// ability on a card, not a change to cost payment. Multipliers do not stack: where several apply to the same Energy, the best one wins.
/// </summary>
public static class EnergyAccounting
{
    /// <summary>How many units of `type` ONE attached Energy of that type provides on `host` (1 when no multiplier applies).</summary>
    public static int UnitsPerEnergy(ResolutionContext ctx, CardInstance host, string type)
    {
        int best = 1;
        var def = ctx.CardDB.Get(host.DefinitionKey);
        var subject = new PredicateSubject(host, def, InPlay: true);
        foreach (var (_, effect) in Modifiers.PassiveSources(ctx, ModifierChannel.EnergyMultiplier, (holder, e) =>
                     Modifiers.Reaches(e.Binding, holder, host) && (e.EnergyType == null || e.EnergyType.Value.IsAny || e.EnergyType.Value.TypeName == type)))
        {
            // `filter` narrows which Pokemon the multiplier concerns (Grass Pokemon), exactly as it does for MoveEnergy's sources.
            if (!TargetSpecs.DeckFilters(effect.Filter).All(f => Predicates.Evaluate(ctx.Registries, f, subject))) continue;
            best = Math.Max(best, effect.Multiplier ?? 1);
        }
        return best;
    }

    /// <summary>
    /// Does discarding exactly `chosen` (attached Energy types) pay `cost` units with nothing to spare? Enough units - a Grass Energy under Jungle Totem is worth
    /// 2 - and no wasted Energy: take away any one chosen Energy and the cost is no longer met. With no multiplier this is just "exactly `cost` Energy".
    /// </summary>
    public static bool PaysExactly(ResolutionContext ctx, CardInstance host, IReadOnlyList<string> chosen, int cost)
    {
        var units = chosen.Select(t => UnitsPerEnergy(ctx, host, t)).ToList();
        int total = units.Sum();
        return total >= cost && units.All(u => total - u < cost);
    }

    /// <summary>One valid way for `host` to pay `cost` (the most valuable Energy first, then anything left over that was not needed dropped); null if it cannot pay.</summary>
    public static List<string>? CanonicalPayment(ResolutionContext ctx, CardInstance host, int cost)
    {
        var chosen = new List<string>();
        int total = 0;
        foreach (var type in host.AttachedEnergy.OrderByDescending(t => UnitsPerEnergy(ctx, host, t)))
        {
            if (total >= cost) break;
            chosen.Add(type);
            total += UnitsPerEnergy(ctx, host, type);
        }
        if (total < cost) return null;
        for (int i = chosen.Count - 1; i >= 0; i--)
        {
            int u = UnitsPerEnergy(ctx, host, chosen[i]);
            if (total - u >= cost) { total -= u; chosen.RemoveAt(i); }
        }
        return chosen;
    }

    /// <summary>
    /// Every distinct way for `host` to pay `cost` by discarding attached Energy (<see cref="PaysExactly"/>), so a player can pick which Energy a retreat
    /// costs. Energy of one type is interchangeable, so each way is a multiset of types: <see cref="CanonicalPayment"/> comes first, then the rest ordered
    /// by type name. Empty when `host` cannot pay. A Pokemon carries a handful of Energy, so walking every count of every type stays small.
    /// </summary>
    public static List<List<string>> ExactPayments(ResolutionContext ctx, CardInstance host, int cost)
    {
        var payments = new List<List<string>>();
        if (CanonicalPayment(ctx, host, cost) is not { } canonical) return payments;
        payments.Add(canonical);
        var seen = new HashSet<string>(StringComparer.Ordinal) { PaymentKey(canonical) };
        var types = host.AttachedEnergy.GroupBy(t => t).Select(g => (Type: g.Key, Count: g.Count())).OrderBy(g => g.Type, StringComparer.Ordinal).ToList();
        var counts = new int[types.Count];
        void Walk(int index)
        {
            if (index == types.Count)
            {
                var chosen = types.SelectMany((group, i) => Enumerable.Repeat(group.Type, counts[i])).ToList();
                if (PaysExactly(ctx, host, chosen, cost) && seen.Add(PaymentKey(chosen))) payments.Add(chosen);
                return;
            }
            for (int n = 0; n <= types[index].Count; n++) { counts[index] = n; Walk(index + 1); }
        }
        Walk(0);
        return payments;
    }

    private static string PaymentKey(IEnumerable<string> payment) => string.Join(",", payment.OrderBy(t => t, StringComparer.Ordinal));

    /// <summary>Can `host` pay `cost` (a list of Energy types, "colorless" accepting any)? What it can SPEND (a passive "provides 2" counts), not merely what is attached. Nothing is spent: an attack's cost is a requirement.</summary>
    public static bool CanPay(ResolutionContext ctx, CardInstance host, IReadOnlyList<string> cost)
    {
        var attached = ProvidedEnergy(ctx, host);
        var specific = cost.Where(c => c != "colorless").ToList();
        int colorlessCount = cost.Count - specific.Count;
        foreach (var type in specific)
        {
            int idx = attached.IndexOf(type);
            if (idx == -1) return false;
            attached.RemoveAt(idx);
        }
        return attached.Count >= colorlessCount;
    }

    /// <summary>
    /// Every way `host` may pay for `attack` right now: the printed cost, plus each alternative whose condition holds (Boltund), each with the standing and timed cost changes applied
    /// (Abomasnow's "1 less [C]", Oranguru's "1 [C] more", Barry's "2 less [C]"). A cost is a requirement, nothing is spent, so the attack is affordable if any one of these is met.
    /// </summary>
    public static List<List<string>> AttackCosts(ResolutionContext ctx, CardInstance host, AttackDefinition attack)
    {
        var options = new List<List<string>> { attack.Cost };
        if (attack.AlternateCosts != null)
        {
            var view = ctx with { ActingPlayerId = host.OwnerId, SourceInstanceId = host.InstanceId };
            foreach (var alt in attack.AlternateCosts)
                if (ConditionEvaluator.EvaluateConditions(view, alt.Condition, attack.Cost)) options.Add(alt.Cost);
        }
        var changes = Modifiers.AttackCostChanges(ctx, host, attack.Id);
        return changes.Count == 0 ? options : options.Select(o => ApplyCostChanges(o, changes)).ToList();
    }

    /// <summary>The cost after the changes: first what is added (a positive amount), then what is removed (a negative one, never more than the cost has of that type).</summary>
    internal static List<string> ApplyCostChanges(IReadOnlyList<string> cost, IEnumerable<(string EnergyType, int Amount)> changes)
    {
        var result = cost.ToList();
        foreach (var (type, amount) in changes.Where(c => c.Amount > 0))
            for (int i = 0; i < amount; i++) result.Add(type);
        foreach (var (type, amount) in changes.Where(c => c.Amount < 0))
            for (int i = 0; i < -amount; i++)
            {
                int idx = result.IndexOf(type);
                if (idx < 0) break;
                result.RemoveAt(idx);
            }
        return result;
    }

    /// <summary>Can `host` pay for `attack` in any of the ways <see cref="AttackCosts"/> lists?</summary>
    public static bool CanPayAttack(ResolutionContext ctx, CardInstance host, AttackDefinition attack) =>
        AttackCosts(ctx, host, attack).Any(cost => CanPay(ctx, host, cost));

    /// <summary>The Energy `host` can spend on a cost: each attached Energy repeated once per unit it provides.</summary>
    public static List<string> ProvidedEnergy(ResolutionContext ctx, CardInstance host)
    {
        var provided = new List<string>();
        foreach (var type in host.AttachedEnergy)
            for (int i = UnitsPerEnergy(ctx, host, type); i > 0; i--) provided.Add(type);
        return provided;
    }
}
