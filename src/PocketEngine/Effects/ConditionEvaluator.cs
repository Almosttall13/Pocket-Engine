using PocketEngine.Events;
using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Effects.EffectToolkit;
using static PocketEngine.Effects.ConditionEvaluator;
using static PocketEngine.Effects.EffectRunner;
using static PocketEngine.Effects.DamageEffects;
using static PocketEngine.Effects.EnergyEffects;
using static PocketEngine.Effects.CardEffects;
using static PocketEngine.Effects.StandingEffects;
using static PocketEngine.Effects.FlowEffects;

namespace PocketEngine.Effects;

/// <summary>Evaluates an effect's `condition` array (docs/damage-modifier-schema.md) against a resolution.</summary>
internal static class ConditionEvaluator
{

    // --- Condition evaluation (docs/damage-modifier-schema.md's `condition` array) ---

    /// <summary>
    /// Evaluates one ANDed `condition` predicate through the ONE shared predicate evaluator (targeting-schema §4), so `condition` and query
    /// `filters` can't drift apart. What the `subject` means is decided by the CHECK (see <see cref="CheckSubject"/>): a Pokemon check reads it as a
    /// board keyword - possibly several Pokemon ("benchSelf"), in which case `quantifier` says how many must satisfy it - a Player check as a side
    /// ("player" / "opponent"), and Attack / Event checks have no subject at all. Conditions never choose, so resolving a subject can never pause.
    /// A check that is not registered passes (the loader rejects it first; only scripted callers can reach that).
    /// </summary>
    private static bool EvaluateCondition(ResolutionContext ctx, EffectCondition cond, List<string>? currentAttackCost)
    {
        // A group is decided by its members (anyOf: at least one, allOf: every one); `negate` then turns the whole entry around - after a `quantifier` too.
        bool holds = cond.AnyOf != null ? cond.AnyOf.Any(c => EvaluateCondition(ctx, c, currentAttackCost))
                   : cond.AllOf != null ? cond.AllOf.All(c => EvaluateCondition(ctx, c, currentAttackCost))
                   : EvaluateCheck(ctx, cond, currentAttackCost);
        return cond.Negate == true ? !holds : holds;
    }

    private static bool EvaluateCheck(ResolutionContext ctx, EffectCondition cond, List<string>? currentAttackCost)
    {
        if (!ctx.Registries.Predicates.TryGet(cond.Check, out var check)) return true;
        var predicate = new Predicate
        {
            Subject = cond.Subject, Check = cond.Check ?? "", Operator = cond.Operator, Value = cond.Value, EnergyType = cond.EnergyType?.Camel(), Ref = cond.Ref,
        };

        switch (check.Subject)
        {
            case CheckSubject.Pokemon:
            {
                var subjects = ConditionPokemon(ctx, cond.Subject);
                // A condition about "the Pokemon I chose earlier" that is no longer a legal target (Knocked Out, left the zone it was chosen from) cannot hold - for every
                // quantifier, "none" included: a vacuous "none of them are damaged" would otherwise turn true exactly when the Pokemon is gone.
                if (cond.SubjectRefId != null && subjects.Count == 0) return false;
                bool Holds(CardInstance i) => Predicates.Evaluate(ctx.Registries, predicate, new PredicateSubject(i, ctx.CardDB.Get(i.DefinitionKey), InPlay: true), currentAttackCost, permissiveUnknown: true, ctx: ctx);
                return (cond.Quantifier ?? "any") switch
                {
                    "all" => subjects.Count > 0 && subjects.All(Holds),
                    "none" => !subjects.Any(Holds),
                    _ => subjects.Any(Holds),
                };
            }
            case CheckSubject.Player:
            {
                var side = cond.Subject is "opponent" or "opponentPlayer" or "allOpponent" ? ctx.State.OpponentOf(ctx.ActingPlayerId) : ctx.State.Player(ctx.ActingPlayerId);
                return Predicates.Evaluate(ctx.Registries, predicate, default, currentAttackCost, permissiveUnknown: true, ctx: ctx, player: side);
            }
            default:
                return Predicates.Evaluate(ctx.Registries, predicate, default, currentAttackCost, permissiveUnknown: true, ctx: ctx);
        }
    }

    /// <summary>The Pokemon a condition's `subject` keyword names: one for "self" / "activeOpponent" / ..., several for "benchSelf" / "allSelf" / ....</summary>
    private static List<CardInstance> ConditionPokemon(ResolutionContext ctx, string subject)
    {
        // `{"ref": id}`: the Pokemon an earlier effect selected, revalidated now (targeting-schema section 9) - so a Pokemon that has left the zone it was chosen from is dropped.
        if (KeywordOrRef.IdOf(subject) is { } resultId) return PokemonOf(ctx, ResolveSpec(ctx, new ResultReferenceTarget(resultId), null).Targets);
        if (!TargetSpecs.TryFromKeyword(subject, out var spec) || spec == null) return new();
        if (spec is QueryTarget { Selection.Cardinality: AllCardinality }) return ResolveBoardSelector(ctx, subject, guarded: false);
        var one = ResolveSingleTarget(ctx, EffectTarget.OfKeyword(subject), subject, guarded: false).Instance;
        return one == null ? new() : new List<CardInstance> { one };
    }

    internal static bool EvaluateConditions(ResolutionContext ctx, List<EffectCondition>? conditions, List<string>? currentAttackCost = null) =>
        conditions == null || conditions.All(c => EvaluateCondition(ctx, c, currentAttackCost));
}
