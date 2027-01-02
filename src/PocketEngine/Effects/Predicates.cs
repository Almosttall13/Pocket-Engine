using System.Text.Json;
using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.Effects;

/// <summary>
/// What a predicate is evaluated against: a Pokemon/card instance, or one Energy-type candidate on a host. `InPlay` says the subject is a
/// Pokemon ON THE BOARD, so Pokemon-shaped checks (type, stage, HP) read the card's in-play view - which is what makes a Fossil in play a
/// 40-HP Basic - while the same card in a hand or deck is judged as the Trainer it is (Poke Ball can't fetch it as a Basic Pokemon).
/// </summary>
public readonly record struct PredicateSubject(CardInstance? Instance, CardDefinition? Def, string? EnergyType = null, int EnergyCount = 0, bool InPlay = false);

/// <summary>
/// The ONE predicate evaluator (targeting-schema §4), shared by query `filters` and effect
/// `condition` arrays. The vocabulary itself lives in <see cref="PredicateRegistry"/>; this class only dispatches.
/// `permissiveUnknown` preserves the pre-schema behaviour for `condition` at RUN time (an unregistered check passes);
/// the loader now rejects unknown checks up front, so that path is only reachable from scripted callers. Query filters are
/// strict, because an unknown filter that silently matched everything would widen a target set.
/// </summary>
public static class Predicates
{
    public static bool Evaluate(Registries reg, Predicate p, PredicateSubject s, List<string>? attackCost = null, bool permissiveUnknown = false,
        ResolutionContext? ctx = null, PlayerState? player = null, Func<CardInstance, int>? toolCapacity = null, string? sourceInstanceId = null)
    {
        bool result;
        if (reg.Predicates.TryGet(p.Check, out var check)) result = check.Evaluate(new PredicateEnv(ctx, attackCost, player, toolCapacity, sourceInstanceId ?? ctx?.SourceInstanceId), p, s);
        else if (permissiveUnknown) result = true; // documented pre-schema limitation for `condition`
        else throw new NotSupportedException($"Unknown predicate check '{p.Check}'");
        return p.Negate ? !result : result;
    }

    internal static bool Compare(string? op, int actual, int threshold, bool unknownOperatorResult) => op switch
    {
        ">=" => actual >= threshold,
        ">" => actual > threshold,
        "<=" => actual <= threshold,
        "<" => actual < threshold,
        "!=" => actual != threshold,
        "==" or null => actual == threshold,
        _ => unknownOperatorResult ? true : throw new NotSupportedException($"Unknown operator '{op}'"),
    };

    /// <summary>
    /// The number a numeric check compares against: a literal, or a measure of another Pokemon -
    /// `{"subject": "self", "count": "remainingHp"}` ("the opponent's Active has more remaining HP than THIS Pokemon", Lycanroc).
    /// A measure needs the resolution (to find the Pokemon), so it reads as 0 where there is none (a plain query filter).
    /// </summary>
    internal static int Number(PredicateEnv env, Predicate p)
    {
        var v = p.Value;
        if (v.ValueKind == JsonValueKind.Number) return v.GetInt32();
        // An earlier result: {"ref": id, "of": "count" | "target" | "triggered"} - read exactly as an effect's `amount` is (a result that was never produced reads 0).
        if (v.ValueKind == JsonValueKind.Object && env.Ctx != null && v.TryGetProperty("ref", out var refId) && refId.ValueKind == JsonValueKind.String)
            return EffectToolkit.ProducedBy(env.Ctx, refId.GetString()!, v.TryGetProperty("of", out var of) && of.ValueKind == JsonValueKind.String ? of.GetString() : "count");
        if (v.ValueKind == JsonValueKind.Object && env.Ctx != null
            && v.TryGetProperty("subject", out var subject) && v.TryGetProperty("count", out var count))
            return EffectToolkit.CountOf(env.Ctx, subject.GetString() ?? "", count.GetString() ?? "");
        return 0;
    }
}
