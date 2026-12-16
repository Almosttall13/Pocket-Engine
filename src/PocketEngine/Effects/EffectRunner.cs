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

/// <summary>Runs an effect list: in order, stopping early (resumably) when a primitive pauses or a knockout raises a choice. See docs/continuations.md for how the rest is captured and resumed.</summary>
internal static class EffectRunner
{
    /// <summary>
    /// Test/diagnostic switch: when on, every effect that finishes under an `id` is checked against its primitive's declared <see cref="EffectPrimitive.Produces"/>, and an
    /// effect that recorded a kind of result it did not declare throws. The loader trusts those declarations to refuse a reference to something never produced, so a
    /// primitive that outgrows its declaration must fail loudly here (the test suite and the invariant sweeps turn this on) instead of leaving a card the loader approves
    /// reading 0. Off in normal play: it is a check on the engine's own tables, not on the game.
    /// </summary>
    internal static bool VerifyProducts { get; set; }

    private static void CheckProduced(ResolutionContext ctx, EffectData effect, EffectPrimitive primitive)
    {
        if (effect.Id == null || primitive.Produces is not { } declared || !ctx.Results.TryGetValue(effect.Id, out var recorded)) return;
        var actual = (recorded.Targets != null ? ResultKinds.Targets : 0) | (recorded.Count != null ? ResultKinds.Count : 0) | (recorded.Triggered != null ? ResultKinds.Verdict : 0);
        if ((actual & ~declared) != 0)
            throw new InvalidOperationException($"Effect primitive '{effect.Type}' recorded {actual & ~declared} under id '{effect.Id}' but declares Produces = {declared}. Fix the declaration in BuiltInPrimitives (the loader uses it to reject references to results that are never produced).");
    }

    /// <summary>
    /// Runs effects starting at `startIndex`, stopping EARLY - without
    /// throwing - if either (a) a primitive itself pauses (result.IsPaused),
    /// or (b) a primitive's side effect (e.g. ApplyDamage causing a knockout)
    /// RAISED a PendingChoice while this list was running. In case (a) the paused effect
    /// hasn't completed and is included in Remaining so it re-runs once
    /// answered; in case (b) it already completed, so only what follows is
    /// deferred. A Count a completed effect returns is still stashed into
    /// ctx.Results under its "id" as it goes, exactly as an uninterrupted run
    /// would (a resolved TARGET is stashed earlier still, by ResolveSpec
    /// itself, the moment the step resolves) - this is what lets a caller
    /// resume from Remaining without rerunning (or losing track of) anything
    /// that already happened.
    /// A choice that was ALREADY outstanding when the list started (a promotion the Checkup raised, while end-of-turn Reactions run) is not this
    /// list's to wait for: it does not stop it. (A top-level list never starts with one outstanding - frames do not run while a choice is open.)
    /// </summary>
    public static (EffectResult Last, IReadOnlyList<EffectData>? Remaining) RunEffectsResumable(
        ResolutionContext ctx, IReadOnlyList<EffectData> effects, int startIndex = 0)
    {
        var alreadyOutstanding = ctx.State.PendingChoice;
        EffectResult last = EffectResult.None;
        for (int i = startIndex; i < effects.Count; i++)
        {
            // A game that has been won stops resolving at once: nothing later in the list (or the attack) happens after the final point.
            if (ctx.State.Status == GameStatus.Finished) return (last, null);
            var effect = effects[i];
            var primitive = ctx.Registries.Effects.Get(effect.Type);
            if (!primitive.OwnsCondition && !EvaluateConditions(ctx, effect.Condition, ctx.CurrentAttackCost)) { last = EffectResult.None; continue; }
            last = primitive.Execute(ctx, effect);

            if (last.IsPaused && !primitive.MayPause)
                throw new InvalidOperationException(
                    $"Effect primitive '{effect.Type}' returned a pause but is not registered with MayPause = true. " +
                    "Declare it on its descriptor and follow the pause contract (docs/effect-contract.md).");
            if (last.IsPaused)
                return (last, effects.Skip(i).ToList()); // this effect didn't finish - re-run it once answered

            // The effect ran to completion: remember it under its id, so a later `ran` condition can ask "did that happen" (a skipped effect leaves nothing, and so does one
            // that reported it could do nothing, EffectResult.DidNothing).
            if (effect.Id != null && last.Success)
                ctx.Results[effect.Id] = (ctx.Results.TryGetValue(effect.Id, out var ran) ? ran : new ResolvedResult()) with { Ran = true };

            // A count produced by this effect (Draw, EnergyDiscard, MoveEnergy, ...) is recorded here, next to
            // any targets ResolveSpec already recorded for the same id, so `{ref, of: "count"}` and target refs
            // share the one store (targeting-schema §10).
            if (effect.Id != null && last.Count is { } produced)
                ctx.Results[effect.Id] = (ctx.Results.TryGetValue(effect.Id, out var existing) ? existing : new ResolvedResult()) with { Count = produced, Triggered = last.Triggered };

            if (VerifyProducts) CheckProduced(ctx, effect, primitive);

            if (ctx.State.PendingChoice != null && !ReferenceEquals(ctx.State.PendingChoice, alreadyOutstanding))
                return (last, effects.Skip(i + 1).ToList()); // this effect DID finish; a side effect (e.g. a knockout) deferred what follows
        }
        return (last, null);
    }

    /// <summary>
    /// Executes a list of effect data objects to completion. Used for nested
    /// lists (FlipCoins' onHeads/onTails/perHeads) which cannot themselves be
    /// paused and resumed in this milestone - see docs/continuations.md
    /// comment on scope. If a nested effect DOES try to pause, this throws
    /// rather than silently dropping the rest of the list or double-running
    /// anything; top-level effect lists (an attack's, a trainer's, an
    /// ability's own effects) always go through RunEffectsResumable instead,
    /// via RulesEngine, so they CAN pause.
    /// </summary>
    public static EffectResult RunEffects(ResolutionContext ctx, IEnumerable<EffectData>? effects)
    {
        if (effects == null) return EffectResult.None;
        var list = effects as IReadOnlyList<EffectData> ?? effects.ToList();
        // A knockout inside this list may need a promotion. It is held until the list is over (see IEffectHost.BeginNestedEffects), because nothing in here can
        // wait for the answer; the caller - the FlipCoins that owns this list, and through it the top-level list - sees the choice once this returns.
        // Only effects that were left UNRUN, or a primitive's own pause, are an error: an empty remainder just means a choice was raised after the last one.
        ctx.Engine.BeginNestedEffects();
        EffectResult last; IReadOnlyList<EffectData>? remaining;
        try { (last, remaining) = RunEffectsResumable(ctx, list, 0); }
        catch { ctx.Engine.EndNestedEffects(completed: false); throw; }
        ctx.Engine.EndNestedEffects(completed: true);
        if (remaining is { Count: > 0 } || last.IsPaused)
            throw new NotSupportedException(
                "A choice was requested from within a nested effect list (e.g. FlipCoins' onHeads/onTails/perHeads), " +
                "which isn't resumable in this milestone - see docs/continuations.md for scope.");
        return last;
    }
}
