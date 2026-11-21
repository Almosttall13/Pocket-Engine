using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.Effects;

/// <summary>
/// Which earlier results an effect READS: every `{ref}` it carries, wherever it sits - a `target` / `destination`
/// (also inside a canonical query's `attachedTo` / `selectedBy`), an `amount`, a `coins` count, a `per` - including
/// effects nested in onHeads / onTails / perHeads. This is schema-level knowledge, not per-primitive knowledge: it is
/// how the loader checks that a reference points at something defined earlier, and how an attack works out which
/// effects must run BEFORE its damage is computed (see <see cref="AttackPlan"/>). A new primitive gets both for free as
/// long as it keeps its references in the standard fields.
/// </summary>
public static class EffectReferences
{
    public static IEnumerable<string> Of(EffectData effect)
    {
        foreach (var r in OfTarget(effect.Target)) yield return r;
        foreach (var r in OfTarget(effect.Destination)) yield return r;
        if (effect.Amount != null) foreach (var r in effect.Amount.RefIds()) yield return r;
        if (effect.Coins != null) foreach (var r in effect.Coins.RefIds()) yield return r;
        if (effect.Pool != null) foreach (var r in effect.Pool.RefIds()) yield return r;
        if (effect.Per?.Ref != null) yield return effect.Per.Ref;
        if (KeywordOrRef.IdOf(effect.Source) is { } sourceRef) yield return sourceRef;
        if (effect.Condition != null)
            foreach (var c in effect.Condition)
                foreach (var r in OfCondition(c)) yield return r;
        foreach (var nested in new[] { effect.PerHeads, effect.OnHeads, effect.OnTails, effect.Then })
            if (nested != null)
                foreach (var e in nested)
                    foreach (var r in Of(e)) yield return r;
        foreach (var r in OfOptions(effect)) yield return r;
    }

    // (Choose: the option conditions and the option effects read like any other)
    private static IEnumerable<string> OfOptions(EffectData effect)
    {
        if (effect.Options == null) yield break;
        foreach (var option in effect.Options)
        {
            foreach (var c in option.Condition ?? new List<EffectCondition>())
                foreach (var r in OfCondition(c)) yield return r;
            foreach (var e in option.Effects)
                foreach (var r in Of(e)) yield return r;
        }
    }

    /// <summary>The ids a condition reads: a reference `subject`, a result `ref` (`triggered`), and a numeric `value` that is itself a reference.</summary>
    public static IEnumerable<string> OfCondition(EffectCondition c)
    {
        if (c.SubjectRefId is { } subject) yield return subject;
        if (c.Ref != null) yield return c.Ref;
        if (ValueRef(c) is { } value) yield return value.Id;
        foreach (var group in new[] { c.AnyOf, c.AllOf })
            if (group != null)
                foreach (var member in group)
                    foreach (var r in OfCondition(member)) yield return r;
    }

    /// <summary>The `{"ref": id, "of": ...}` a condition's `value` holds, if it is one.</summary>
    public static (string Id, string Of)? ValueRef(EffectCondition c) =>
        c.Value.ValueKind == System.Text.Json.JsonValueKind.Object && c.Value.TryGetProperty("ref", out var id) && id.ValueKind == System.Text.Json.JsonValueKind.String
            ? (id.GetString()!, c.Value.TryGetProperty("of", out var of) && of.ValueKind == System.Text.Json.JsonValueKind.String ? of.GetString()! : "count")
            : null;

    /// <summary>Every id a target (or destination) reads: the reference itself, and any `attachedTo` / `selectedBy` / `resultReference` inside a canonical query.</summary>
    public static IEnumerable<string> OfTarget(EffectTarget? target)
    {
        if (target == null) yield break;
        if (target.IsRef) yield return target.RefId!;
        else if (target.Spec != null) foreach (var r in OfSpec(target.Spec)) yield return r;
    }

    private static IEnumerable<string> OfSpec(TargetSpec spec)
    {
        switch (spec)
        {
            case ResultReferenceTarget r: yield return r.Ref; break;
            case QueryTarget q:
                foreach (var r in OfQuery(q.Query)) yield return r;
                break;
        }
    }

    private static IEnumerable<string> OfQuery(TargetQuery q)
    {
        if (q.Zone.AttachedToRef != null) yield return q.Zone.AttachedToRef;
        if (q.Zone.AttachedToQuery != null) foreach (var r in OfQuery(q.Zone.AttachedToQuery)) yield return r;
        foreach (var rel in q.Relationships) yield return rel.Ref;
    }
}
