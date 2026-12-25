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

/// <summary>Primitives that deal, heal or change Special Conditions: Damage, Heal, ApplyStatus, RemoveStatus, VariableDamage.</summary>
internal static class DamageEffects
{

    /// <summary>A Damage that lands on several Pokemon (or several times): "each of your opponent's Benched Pokemon", "chosen at random 4 times".</summary>
    private static bool IsMultiHit(EffectTarget? target) =>
        EffectTargets.TryFor(target, "defendingActive") is QueryTarget { Selection: var s } && (s.Cardinality is AllCardinality || s.WithReplacement || s.Cardinality is ExactlyCardinality { Value: > 1 });

    /// <summary>
    /// How many times a Damage's `amount` is done to `target`: once, or with a `per` once for each thing counted on that same Pokemon ("20 damage to 1 of your opponent's Pokemon for each
    /// Energy attached to that Pokemon", Tapu Lele). Read after the Pokemon is chosen. 0 is no damage at all, so nothing is added to it either (Giovanni, weakness).
    /// </summary>
    private static int TimesFor(ResolutionContext ctx, EffectData effect, CardInstance target) =>
        effect.Per == null ? 1 : ctx.Registries.Measures.Of(ctx, target, effect.Per.Count);

    /// <summary>
    /// The multi-target form. The selection is resolved once (a random one never pauses; a chosen one may, before anything changes), then every selected Pokemon takes ONE hit:
    /// `amount` for each time it was selected, added up ("1 of your opponent's Pokemon is chosen at random 4 times. For each time a Pokemon was chosen, do 50 damage to it" -
    /// chosen 3 times is one hit of 150). It is one attack, so the attack's rules apply to that hit once, through the same pipeline as a single hit (AttackDamage.Apply):
    /// weakness, the attacker's bonuses (Giovanni) and the defender's reductions once, not once per time chosen - and the defender reacts once (Rocky Helmet).
    /// (An attack that is "used twice in a row" is two attacks, each with its own bonuses and reactions; that is not this.) The result is the total damage dealt.
    /// </summary>
    private static EffectResult DamageMany(ResolutionContext ctx, EffectData effect)
    {
        var resolution = ResolveSpec(ctx, EffectTargets.For(effect.Target, "defendingActive"), effect.Id);
        if (resolution.IsPaused) return EffectResult.Pause(resolution.Pending!);
        if (!PassesChance(ctx, effect)) return EffectResult.None;
        int total = 0;
        foreach (var t in resolution.Targets!.Targets)
        {
            if (!CandidateIds.TryPokemon(t.Id, out var raw)) continue;
            if (FindOnBoard(ctx, raw) is not { } instance) continue; // left play while an earlier target's hit was resolved (a reaction)
            if (TimesFor(ctx, effect, instance) is not (> 0 and var times)) continue;
            var (amount, weakness) = AttackDamage.ApplyDetailed(ctx, instance, IntOf(ctx, effect.Amount) * t.Count * times);
            ctx.Engine.ApplyDamage(instance.OwnerId, instance.InstanceId, amount, ctx.SourceInstanceId, fromAttack: ctx.IsAttack, reason: AttackDamage.ReasonOf(ctx, instance.OwnerId), weaknessBonus: weakness);
            total += amount;
        }
        return EffectResult.ForCount(total);
    }

    /// <summary>
    /// Flat, direct damage, independent of the attack's own base `damage`/cost math (see the coin-flip
    /// schema's "Not a new primitive after all: Damage" note). Used for a chosen-target hit within an
    /// attack's effects (Blitzle), a bench snipe (Pheromosa, Hitmonlee), a self-damage penalty (Mankey), an
    /// ABILITY's damage (Greninja's Water Shuriken) or a Trainer card's flat damage (Bolt).
    ///
    /// Where the damage came from decides which rules apply, and AttackDamage.Apply is the ONE place that
    /// decides: an attack's damage is subject to weakness (only if this lands on the Pokemon pinned when the attack
    /// was declared - never a Benched one), "damage from attacks" modifiers (a Benched Cloyster still takes -10) and
    /// attack-damage immunity; an ability's or Trainer's damage is subject to none of them.
    /// EffectPrevention does not apply here: damage is not an effect.
    /// Returns the target and, as its Count, the damage actually dealt (after modifiers), so a later effect can read
    /// it back through {"ref": id, "of": "count"}.
    /// </summary>
    public static EffectResult Damage(ResolutionContext ctx, EffectData effect)
    {
        if (IsMultiHit(effect.Target)) return DamageMany(ctx, effect);
        var resolution = ResolveSingleTarget(ctx, effect.Target, "defendingActive", effect.Id, guarded: false);
        if (resolution.IsPaused) return EffectResult.Pause(resolution.PendingChoice!);
        if (!PassesChance(ctx, effect)) return EffectResult.None; // after the decision: a pause must not have drawn randomness (pause contract)
        var instance = resolution.Instance;
        if (instance == null) return EffectResult.None;
        if (TimesFor(ctx, effect, instance) is not (> 0 and var times)) return EffectResult.ForTarget(instance.InstanceId, 0);
        var (amount, weakness) = AttackDamage.ApplyDetailed(ctx, instance, IntOf(ctx, effect.Amount) * times);
        ctx.Engine.ApplyDamage(resolution.Owner.PlayerId, instance.InstanceId, amount, ctx.SourceInstanceId, fromAttack: ctx.IsAttack, reason: AttackDamage.ReasonOf(ctx, resolution.Owner.PlayerId), weaknessBonus: weakness);
        return EffectResult.ForTarget(instance.InstanceId, amount);
    }

    /// <summary>The multi-target form of Heal ("heal 20 damage from each of your Pokemon"): every selected Pokemon the effect may touch is healed by `amount`.</summary>
    private static EffectResult HealMany(ResolutionContext ctx, EffectData effect)
    {
        var resolution = ResolveSpec(ctx, EffectTargets.For(Narrowed(effect), "self"), effect.Id);
        if (resolution.IsPaused) return EffectResult.Pause(resolution.Pending!);
        if (!PassesChance(ctx, effect)) return EffectResult.None;
        int healed = 0;
        foreach (var t in resolution.Targets!.Targets)
        {
            if (!CandidateIds.TryPokemon(t.Id, out var raw) || FindOnBoard(ctx, raw) is not { } instance || Shield(ctx, instance)) continue;
            if (Denials.Check(ctx, DenialKinds.Healing, instance).Blocked) continue; // "can't be healed" (Claydol)
            int before = instance.Damage;
            instance.Damage = Math.Max(0, instance.Damage - IntOf(ctx, effect.Amount));
            if (before == instance.Damage) continue; // nothing to heal: nothing to report
            ctx.Events.Emit(new DamageHealed(PlayerId: instance.OwnerId, InstanceId: instance.InstanceId, Amount: before - instance.Damage));
            healed += before - instance.Damage;
        }
        return EffectResult.ForCount(healed);
    }

    /// <summary>
    /// "Heal 50 damage from 1 of your Grass Pokemon" (Erika): a Heal's `filter` narrows a chosen (query) target, so only matching Pokemon are on offer. Without this the filter was read and
    /// then ignored, and Erika offered every damaged Pokemon of yours. A keyword or ref target is left as it is.
    /// </summary>
    private static EffectTarget? Narrowed(EffectData effect) =>
        effect.Target?.Spec is QueryTarget qt && effect.Filter is { Count: > 0 }
            ? new EffectTarget { Spec = qt with { Query = qt.Query with { Filters = qt.Query.Filters.Concat(TargetSpecs.DeckFilters(effect.Filter)).ToList() } } }
            : effect.Target;

    public static EffectResult Heal(ResolutionContext ctx, EffectData effect)
    {
        if (IsMultiHit(effect.Target)) return HealMany(ctx, effect);
        var resolution = ResolveSingleTarget(ctx, Narrowed(effect), "self", effect.Id);
        if (resolution.IsPaused) return EffectResult.Pause(resolution.PendingChoice!);
        if (!PassesChance(ctx, effect)) return EffectResult.None;
        var instance = resolution.Instance;
        if (instance == null) return EffectResult.None;
        if (Denials.Check(ctx, DenialKinds.Healing, instance).Blocked) return EffectResult.ForTarget(instance.InstanceId, 0); // "can't be healed" (Claydol): nothing healed
        int before = instance.Damage;
        instance.Damage = Math.Max(0, instance.Damage - (IntOf(ctx, effect.Amount)));
        ctx.Events.Emit(new DamageHealed(PlayerId: instance.OwnerId, InstanceId: instance.InstanceId, Amount: before - instance.Damage));
        return EffectResult.ForTarget(instance.InstanceId, before - instance.Damage); // the Count is the damage actually healed: "if you healed any damage in this way" (Diantha, Lucky Ice Pop)
    }

    /// <summary>Statuses that mutually exclude each other (a Pokemon has at most one at a time); Poison/Burn stack with anything.</summary>
    internal static readonly IReadOnlySet<StatusCondition> ExclusiveStatuses = new HashSet<StatusCondition> { StatusCondition.Asleep, StatusCondition.Paralyzed, StatusCondition.Confused };

    public static EffectResult ApplyStatus(ResolutionContext ctx, EffectData effect)
    {
        var resolution = ResolveSingleTarget(ctx, effect.Target, "defendingActive", effect.Id);
        if (resolution.IsPaused) return EffectResult.Pause(resolution.PendingChoice!);
        if (!PassesChance(ctx, effect)) return EffectResult.None;
        var instance = resolution.Instance;
        if (instance == null) return EffectResult.None;
        // "Special Conditions can only be applied to an Active Pokemon" (Game-Rules.md): aimed at a Benched Pokemon the effect has nothing to land on.
        if (!ReferenceEquals(ctx.State.Player(instance.OwnerId).Active, instance)) return EffectResult.ForTarget(instance.InstanceId);
        StatusCondition status;
        if (effect.Pick == "random")
        {
            // "Any Special Conditions already affecting that Pokemon will not be chosen."
            var open = (effect.Statuses is { Count: > 0 } named ? named : Enum.GetValues<StatusCondition>().ToList()).Where(s => !instance.StatusConditions.Contains(s) && !Denials.ImmuneTo(ctx, instance, s)).Distinct().ToList();
            if (open.Count == 0) return EffectResult.ForTarget(instance.InstanceId);
            status = open[ctx.Rng.IntRange(open.Count)];
        }
        else status = effect.Status!.Value;
        // "This Pokemon can't be affected by any Special Conditions" / "can't be Asleep" (Zangoose, Hoothoot): the condition does not land, and nothing it would have replaced is removed.
        if (Denials.ImmuneTo(ctx, instance, status)) return EffectResult.ForTarget(instance.InstanceId);
        if (ExclusiveStatuses.Contains(status))
            instance.StatusConditions.RemoveWhere(s => ExclusiveStatuses.Contains(s) && s != status);
        instance.StatusConditions.Add(status);
        if (status == StatusCondition.Asleep) instance.AsleepRecoveryCoins = effect.RecoveryCoins ?? 0;
        if (status == StatusCondition.Poisoned) instance.PoisonDamage = effect.PoisonDamage ?? 0;
        ctx.Events.Emit(new StatusApplied(PlayerId: resolution.Owner.PlayerId, InstanceId: instance.InstanceId, Status: status.Camel()));
        return EffectResult.ForTarget(instance.InstanceId);
    }

    /// <summary>
    /// The counterpart to ApplyStatus: clears Special Conditions rather than applying one (Pokemon Center
    /// Lady, Big Malasada - see Game-Rules.md's "Removing Special Conditions"). `effect.Status` names a
    /// single condition to clear ("asleep", ...); omitted or "all" clears every condition currently on the
    /// target, mirroring how ApplyStatus's `status` is a single value but a target can carry several
    /// conditions at once (Poison/Burn stack with anything - see ExclusiveStatuses). Goes through the SAME
    /// ResolveSingleTarget as Heal/ApplyStatus, so it inherits keyword targets, {ref, of: "target"} chaining
    /// (see Pokemon Center Lady: Heal picks the Pokemon once, RemoveStatus re-targets the SAME one via ref -
    /// no second choice, no leaked state), and pause/resume for free.
    /// </summary>
    public static EffectResult RemoveStatus(ResolutionContext ctx, EffectData effect)
    {
        var resolution = ResolveSingleTarget(ctx, effect.Target, "activeSelf", effect.Id);
        if (resolution.IsPaused) return EffectResult.Pause(resolution.PendingChoice!);
        var instance = resolution.Instance;
        if (instance == null) return EffectResult.None;

        // `pick: "random"`: ONE of the conditions the Pokemon has, at random ("remove a random Special Condition", Big Malasada). Nothing to remove draws nothing.
        var removed = effect.Pick == "random"
            ? (instance.StatusConditions.Count == 0 ? new List<StatusCondition>() : new List<StatusCondition> { instance.StatusConditions.ElementAt(ctx.Rng.IntRange(instance.StatusConditions.Count)) })
            : effect.Status is not { } named
                ? instance.StatusConditions.ToList()
                : instance.StatusConditions.Contains(named) ? new List<StatusCondition> { named } : new List<StatusCondition>();
        foreach (var s in removed) instance.RemoveStatus(s);

        if (removed.Count > 0)
            ctx.Events.Emit(new StatusRemoved(PlayerId: resolution.Owner.PlayerId, InstanceId: instance.InstanceId, Status: removed.Select(s => s.Camel()).ToList()));
        return EffectResult.ForTarget(instance.InstanceId);
    }

    /// <summary>
    /// Pure computation of a VariableDamage effect's bonus (e.g. Alakazam's
    /// Psychic: +30 per Energy on the opponent's Active), with no side
    /// effects. RulesEngine.Attack() uses this to fold the bonus into the
    /// SAME damage total as the attack's base damage - applied as a single
    /// ApplyDamage call - rather than dealing it as a separate second hit.
    /// That distinction matters whenever the base damage alone would already
    /// be lethal: applying it in two steps would knock out (and null out)
    /// the target before the bonus is ever computed, silently dropping it.
    /// </summary>
    public static int ComputeVariableDamageBonus(ResolutionContext ctx, EffectData effect)
    {
        int count = ResolveCount(ctx, effect.Per);
        if (effect.Amounts is { Count: > 0 } table) return table[Math.Clamp(count, 0, table.Count - 1)]; // a table, not a rate: the bonus for this count, and the last one for any count past the end
        return (IntOf(ctx, effect.Amount)) * count;
    }

    /// <summary>
    /// Generic entry point for VariableDamage effects encountered OUTSIDE an
    /// attack's own damage calculation (e.g. a future ability) - deals the
    /// bonus as its own damage application, since there's no larger "total"
    /// for it to fold into.
    /// </summary>
    public static EffectResult VariableDamage(ResolutionContext ctx, EffectData effect)
    {
        // This path deals RAW damage: no weakness, no modifiers, no immunity. That is right outside an attack (Ability, Trainer) and wrong inside one, where the bonus is
        // folded into the attack's own damage by the damage phase and this method is never reached. Fail loudly if that ever changes, rather than skip those rules.
        if (ctx.IsAttack) throw new InvalidOperationException("VariableDamage reached its own execute path during an attack: it would skip weakness and damage modifiers. Inside an attack its bonus must be folded into the attack's damage (ComputeVariableDamageBonus).");
        int bonus = ComputeVariableDamageBonus(ctx, effect);
        if (bonus <= 0) return EffectResult.None;
        var opponent = ctx.State.OpponentOf(ctx.ActingPlayerId);
        if (opponent.Active == null) return EffectResult.None;
        ctx.Engine.ApplyDamage(opponent.PlayerId, opponent.Active.InstanceId, bonus, ctx.SourceInstanceId, reason: AttackDamage.ReasonOf(ctx, opponent.PlayerId));
        return EffectResult.ForTarget(opponent.Active.InstanceId);
    }
}
