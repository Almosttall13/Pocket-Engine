using PocketEngine.Model;

namespace PocketEngine.Effects;

/// <summary>
/// How one attack's effects are ordered around its damage. Decided from each effect's registered <see cref="AttackPhase"/> and from the
/// results the effects read from one another - never from effect names:
///   BeforeDamage  - run (resumably: they may pause for a choice) BEFORE damage is computed: effects that decide whether damage happens at all
///                   (PreDamage phase), plus every effect that PRODUCES a result a damage bonus reads. Camerupt: "flip 3 coins, discard a Fire
///                   Energy for each heads, +30 damage per Energy discarded" - the flip and the discard must have happened by the time the
///                   bonus is computed, so they are pulled forward automatically because a bonus refers to their ids.
///   DamageBonuses - folded into the one damage hit (Alakazam, Blastoise, Camerupt's +30 per Energy).
///   AfterDamage   - everything else, in authored order, once the base damage has been dealt (Swanna's Energy move).
/// A producer is pulled forward together with whatever IT reads (the flip that supplies the discard's `amount`), in authored order.
/// </summary>
public sealed record AttackPlan(IReadOnlyList<EffectData> BeforeDamage, IReadOnlyList<EffectData> DamageBonuses, IReadOnlyList<EffectData> AfterDamage)
{
    public static AttackPlan Build(Registries reg, IReadOnlyList<EffectData> effects)
    {
        var bonuses = effects.Where(e => reg.Effects.PhaseOf(e) == AttackPhase.DamageBonus).ToList();
        var early = effects.Where(e => reg.Effects.PhaseOf(e) == AttackPhase.PreDamage).ToHashSet();

        // Ids the damage computation (bonuses, and effects that gate damage) depends on, closed over what the producers themselves read.
        var needed = bonuses.Concat(early).SelectMany(EffectReferences.Of).ToHashSet();
        bool grew = true;
        while (grew)
        {
            grew = false;
            foreach (var e in effects)
            {
                if (e.Id == null || !needed.Contains(e.Id) || bonuses.Contains(e) || !early.Add(e)) continue;
                foreach (var r in EffectReferences.Of(e)) needed.Add(r);
                grew = true;
            }
        }

        return new AttackPlan(
            effects.Where(early.Contains).ToList(),
            bonuses,
            effects.Where(e => !early.Contains(e) && !bonuses.Contains(e)).ToList());
    }
}
