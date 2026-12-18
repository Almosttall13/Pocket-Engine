using PocketEngine.Model;

namespace PocketEngine.Effects;

/// <summary>
/// The rules for damage that comes from an ATTACK, in one place. Both the attack's own printed/computed damage (RulesEngine.Attack) and any
/// `Damage` effect inside an attack (a bench snipe, a chosen-target hit, a recoil penalty) pass through <see cref="Apply"/>, so the two can
/// never disagree about weakness, reductions or immunity - which is what made "Cloyster takes -10" work against the Active but silently
/// not against a Benched Cloyster that a bench-damage attack chose.
///
/// Damage that does NOT come from an attack - an ability (Greninja's Water Shuriken), a Trainer card (Bolt), Poison/Burn - skips all of it:
/// weakness, "-10 damage from attacks", Giovanni's bonus and attack-damage immunity are all rules about attacks.
/// </summary>
public static class AttackDamage
{
    /// <summary>
    /// The damage `target` actually takes from `amount` of raw attack damage. Order of operations, all of which apply only when the attack
    /// really does damage (`amount` &gt; 0 - a utility attack is not made to hit by a +10 bonus):
    ///   1. the attacker's OUTGOING modifiers - all apply to an Active hit, only those with appliesToBench apply to an opposing Bench hit;
    ///   2. weakness, once per attack, only to the Pokemon it was pinned to when the attack was declared (the opponent's Active then): a flat bonus, or - under Bounded Field - the damage
    ///      so far multiplied (so Bounded Field doubles the outgoing bonuses too);
    ///   3. the target's INCOMING modifiers - to ANY of the opponent's Pokemon, Benched or Active;
    ///   4. attack-damage immunity (DamagePrevention incoming) - overrides everything above;
    ///   5. floored at 0.
    /// A hit on the attacker's OWN Pokemon (recoil) is left alone: reductions and immunities are protections against the opponent's attacks.
    /// If an earlier effect voided this attack (DamagePrevention outgoing), everything it deals is 0.
    /// </summary>
    /// <summary>Does the attack in progress "not get affected by any effects on the opponent's Active Pokemon" (<see cref="AttackDefinition.IgnoresOpposingEffects"/>)? Read from the card the attack is printed on.</summary>
    private static bool IgnoresOpposingEffects(ResolutionContext ctx, CardInstance? attacker) => CurrentAttack(ctx, attacker)?.IgnoresOpposingEffects ?? false;

    /// <summary>
    /// The attack in progress as printed: found by its id on the card it is printed on - <see cref="ResolutionContext.CurrentAttackCardKey"/> when it is not the attacker's own
    /// (an attack of a form it evolved from, a copied attack), the attacker's own card otherwise. Null outside an attack or when the card is unknown.
    /// </summary>
    internal static AttackDefinition? CurrentAttack(ResolutionContext ctx, CardInstance? attacker)
    {
        if (ctx.CurrentAttackId == null || (ctx.CurrentAttackCardKey ?? attacker?.DefinitionKey) is not { } key || !ctx.CardDB.Has(key)) return null;
        return ctx.CardDB.Get(key).InPlayPokemon?.Attacks.FirstOrDefault(a => a.Id == ctx.CurrentAttackId);
    }

    public static int Apply(ResolutionContext ctx, CardInstance target, int amount) => ApplyDetailed(ctx, target, amount).Amount;

    /// <summary>Why `ctx` would report damage it deals to a Pokemon of `targetOwnerId`: the origin of the effect, a hit on the attacker's own side being recoil.</summary>
    internal static DamageReason ReasonOf(ResolutionContext ctx, string targetOwnerId) => ctx.ReasonOverride ?? ctx.Origin switch
    {
        EffectOrigin.Attack => targetOwnerId == ctx.ActingPlayerId ? DamageReason.Recoil : DamageReason.Attack,
        EffectOrigin.Ability => DamageReason.Ability,
        EffectOrigin.Trainer => DamageReason.Trainer,
        _ => DamageReason.Other,
    };

    /// <summary>
    /// <see cref="Apply"/>, and what Weakness added to the result (0 when it did not apply): the flat bonus, or - under Bounded Field - the damage so far times (multiplier - 1).
    /// It is the amount weakness added BEFORE the defender's own reductions and immunity, which come after it.
    /// </summary>
    public static (int Amount, int WeaknessBonus) ApplyDetailed(ResolutionContext ctx, CardInstance target, int amount)
    {
        // An Ability's damage is subject to no modifier, with one exception: a passive prevention that says it covers Abilities too (Protective Poncho), against the opponent's Ability only.
        if (!ctx.IsAttack)
            return ctx.Origin == EffectOrigin.Ability && target.OwnerId != ctx.ActingPlayerId && Modifiers.PreventsAbilityDamage(ctx, target) ? (0, 0) : (amount, 0);
        if (ctx.OutgoingDamageVoided.Value) return (0, 0);
        if (amount <= 0) return (Math.Max(0, amount), 0);
        if (target.OwnerId == ctx.ActingPlayerId) return (amount, 0);

        var attacker = ctx.State.Player(ctx.ActingPlayerId).AllBoardPokemon().FirstOrDefault(p => p.InstanceId == ctx.SourceInstanceId);
        bool targetIsOpponentsActive = ctx.State.OpponentOf(ctx.ActingPlayerId).Active?.InstanceId == target.InstanceId;
        bool ignoresOpposing = IgnoresOpposingEffects(ctx, attacker);

        // The attacker's own side first: its outgoing modifiers (Giovanni, Clemont's Backpack). Weakness comes after them because Bounded Field doubles EVERYTHING the attack has
        // dealt so far, not just the printed damage; for the flat bonus the order makes no difference.
        if (attacker != null)
            amount += Modifiers.Sum(ctx, attacker, ModifierChannel.OutgoingDamage, outgoingBenchHit: !targetIsOpponentsActive);

        int weaknessBonus = 0;
        if (ctx.AttackWeakness is { Consumed: false } weakness && weakness.TargetInstanceId == target.InstanceId)
        {
            int multiplier = attacker == null ? 1 : Modifiers.WeaknessMultiplier(ctx, attacker); // an attack that ignores Weakness was declared with no bonus to apply, so it never gets here
            weaknessBonus = multiplier > 1 ? amount * (multiplier - 1) : weakness.Amount;
            amount += weaknessBonus;
            weakness.Consumed = true;
        }

        // The defender's side: skipped entirely by an attack that "isn't affected by any effects on your opponent's Active Pokemon" (Ledian, Staryu, Starmie).
        if (ignoresOpposing) return (Math.Max(0, amount), weaknessBonus);

        amount += Modifiers.Sum(ctx, target, ModifierChannel.IncomingDamage);

        if (Modifiers.IsActive(ctx, target, ModifierChannel.DamageImmunity)) amount = 0;
        return (Math.Max(0, amount), weaknessBonus);
    }
}
