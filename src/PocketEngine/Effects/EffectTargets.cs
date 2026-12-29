using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.Effects;

/// <summary>
/// Bridges an effect's authored `target` (the existing EffectTarget: keyword or {ref, of}) to a
/// canonical TargetSpec. Desugaring is cached (TargetSpecs), so it costs one dictionary lookup.
///
/// Canonical object-form targets (targeting-schema §3/§5) are parsed at load time by
/// EffectTargetConverter (via TargetSpecParser) and carried on EffectTarget.Spec, which wins here.
/// </summary>
public static class EffectTargets
{
    public static TargetSpec For(EffectTarget? target, string defaultKeyword)
    {
        if (Written(target) is { } spec) return spec;
        return TargetSpecs.FromKeyword(target?.Keyword ?? defaultKeyword);
    }

    /// <summary>The target of an effect that does not name it by a keyword; null when it does (or names none).</summary>
    private static TargetSpec? Written(EffectTarget? target)
    {
        if (target?.Spec != null) return target.Spec; // canonical object form, parsed at load time
        if (target?.IsRef == true)
            // Only {ref, of: "target"} names targets. Any other ref resolves to nothing (a no-op, as before).
            return new ResultReferenceTarget(target.RefOf == "target" && target.RefId != null ? target.RefId : "");
        return null;
    }

    /// <summary>
    /// The player an effect acts on when its `target` names a SIDE rather than a Pokemon ("self" / "opponent"): Draw, Switch,
    /// and team/global-bound modifiers. Derived from the target's spec, so the keyword form and the canonical object form of
    /// the same target always agree (a canonical target has no Keyword to read).
    /// </summary>
    public static string SideOf(EffectTarget? target, string defaultKeyword) =>
        For(target, defaultKeyword) is QueryTarget q && q.Query.Owner == "opponent" ? "opponent" : "self";

    /// <summary>Non-throwing variant for legality checks, where an unknown keyword must not break GenerateLegalActions.</summary>
    public static TargetSpec? TryFor(EffectTarget? target, string defaultKeyword) =>
        Written(target) ?? (TargetSpecs.TryFromKeyword(target?.Keyword ?? defaultKeyword, out var spec) ? spec : null);
}
