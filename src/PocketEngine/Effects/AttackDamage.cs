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
    ///   1. weakness, once per attack, only to the Pokemon it was pinned to when the attack was declared (the opponent's Active then);
    ///   2. the attacker's OUTGOING modifiers - all apply to an Active hit, only those with appliesToBench apply to an opposing Bench hit;
    ///   3. the target's INCOMING modifiers - to ANY of the opponent's Pokemon, Benched or Active;
    ///   4. attack-damage immunity (DamagePrevention incoming) - overrides everything above;
    ///   5. floored at 0.
    /// A hit on the attacker's OWN Pokemon (recoil) is left alone: reductions and immunities are protections against the opponent's attacks.
    /// If an earlier effect voided this attack (DamagePrevention outgoing), everything it deals is 0.
    /// </summary>
    public static int Apply(ResolutionContext ctx, CardInstance target, int amount)
    {
        if (!ctx.IsAttack) return amount;
        if (ctx.OutgoingDamageVoided.Value) return 0;
        if (amount <= 0) return Math.Max(0, amount);
        if (target.OwnerId == ctx.ActingPlayerId) return amount;

        if (ctx.AttackWeakness is { Consumed: false } weakness && weakness.TargetInstanceId == target.InstanceId)
        {
            amount += weakness.Amount;
            weakness.Consumed = true;
        }

        bool targetIsOpponentsActive = ctx.State.OpponentOf(ctx.ActingPlayerId).Active?.InstanceId == target.InstanceId;
        var attacker = ctx.State.Player(ctx.ActingPlayerId).AllBoardPokemon().FirstOrDefault(p => p.InstanceId == ctx.SourceInstanceId);
        if (attacker != null)
            amount += Modifiers.Sum(ctx, attacker, ModifierChannel.OutgoingDamage, outgoingBenchHit: !targetIsOpponentsActive);

        amount += Modifiers.Sum(ctx, target, ModifierChannel.IncomingDamage);

        if (Modifiers.IsActive(ctx, target, ModifierChannel.DamageImmunity)) amount = 0;
        return Math.Max(0, amount);
    }
}
