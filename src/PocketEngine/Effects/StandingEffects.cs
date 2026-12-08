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

/// <summary>Primitives that leave something standing after they run: Reaction, damage modifiers and prevention, effect prevention, denials, cost modifiers.</summary>
internal static class StandingEffects
{

    // --- Core primitives ---

    /// <summary>
    /// Leaves a REACTION on a Pokemon for a duration: "during your opponent's next turn, if this Pokemon is damaged by an attack, do 40 damage to the
    /// Attacking Pokemon" (Alolan Sandslash). The effect itself is only the grant; what the reaction does, and when, is the business of Effects/Reactions.cs.
    /// The same effect with no `duration`, inside a passive ability or on a Pokemon Tool, is a STANDING reaction and is never run - it is read when its event happens.
    /// </summary>
    public static EffectResult Reaction(ResolutionContext ctx, EffectData effect)
    {
        // A selection of ALL the Pokemon that match ("your Hariyama or Crabominable", "your Haxorus") leaves the reaction on each of them; anything else is one Pokemon.
        if (EffectTargets.TryFor(effect.Target, "self") is QueryTarget { Selection.Cardinality: AllCardinality } everyone)
        {
            var many = ResolveSpec(ctx, everyone, effect.Id);
            if (many.IsPaused) return EffectResult.Pause(many.Pending!);
            foreach (var each in PokemonOf(ctx, many.Targets))
                each.Reactions.Add(new ReactionTag { Effect = effect, Lifetime = BuildModifierTag(ctx, 0, effect.Duration) });
            return EffectResult.None; // (the selection is already recorded under the effect's id)
        }
        var resolution = ResolveSingleTarget(ctx, effect.Target, "self", effect.Id);
        if (resolution.IsPaused) return EffectResult.Pause(resolution.PendingChoice!);
        if (resolution.Instance == null) return EffectResult.None;
        if (effect.Anchor == ReactionAnchor.Spot)
        {
            // The reaction stays with the SPOT the Pokemon is in now, not with the Pokemon: whoever is there when it fires is what it acts on (Reactions.FireSpots).
            var owner = resolution.Owner;
            bool active = owner.Active?.InstanceId == resolution.Instance.InstanceId;
            int benchIndex = owner.Bench.FindIndex(b => b.InstanceId == resolution.Instance.InstanceId);
            if (!active && benchIndex < 0) return EffectResult.None; // (not in play: there is no spot to remember)
            var tag = new SpotReactionTag
            {
                Effect = effect, Lifetime = BuildModifierTag(ctx, 0, effect.Duration), Position = active ? "active" : "bench", BenchIndex = active ? 0 : benchIndex,
                SourcePlayerId = ctx.ActingPlayerId, SourceInstanceId = ctx.SourceInstanceId,
            };
            owner.SpotReactions.Add(tag);
            ctx.Events.Emit(new SpotMarked(PlayerId: owner.PlayerId, Spot: tag.SpotName, InstanceId: resolution.Instance.InstanceId, Event: effect.On?.Camel(), Turn: tag.Lifetime.ValidAtTurnNumber, SourcePlayerId: ctx.ActingPlayerId));
            return EffectResult.ForTarget(resolution.Instance.InstanceId);
        }
        resolution.Instance.Reactions.Add(new ReactionTag { Effect = effect, Lifetime = BuildModifierTag(ctx, 0, effect.Duration) });
        return EffectResult.ForTarget(resolution.Instance.InstanceId);
    }

    // --- Damage Modifier Effect Schema (docs/damage-modifier-schema.md) ---

    /// <summary>The tag an effect leaves behind, valid for `duration` from now.</summary>
    private static ModifierTag BuildModifierTag(ResolutionContext ctx, int amount, Duration? duration, string? attackId = null, List<EffectCondition>? appliesWhen = null, string? energyType = null, bool appliesToBench = false)
    {
        int now = ctx.State.TurnNumber;
        var (permanent, validAt) = duration switch
        {
            Duration.Permanent => (true, (int?)null),
            Duration.OpponentNextTurn => (false, now + 1),
            // The turn after the opponent's reply. (Turns alternate and are numbered globally: now = N, opponent = N+1, me again = N+2.)
            Duration.YourNextTurn => (false, now + 2),
            // Lasts until a lifecycle hook ends it (Denials.EndOnLeavingActive); the tag itself never expires on a turn boundary.
            Duration.UntilLeavesActive => (true, null),
            _ => (false, now), // "thisTurn" / unset ("instant" is handled separately - see below)
        };
        return new ModifierTag
        {
            Amount = amount, Permanent = permanent, ValidAtTurnNumber = validAt, AttackId = attackId,
            AppliesWhen = appliesWhen, EnergyType = energyType, AppliesToBench = appliesToBench,
        };
    }

    /// <summary>
    /// Registers a future damage adjustment. This does NOT touch any damage
    /// currently being dealt - Cubone's Growl (instance-bound, opponentNextTurn)
    /// and Giovanni (team-bound, thisTurn) both just tag something for a LATER
    /// attack to read; RulesEngine.Attack() sums the applicable tags when it
    /// computes damage for that later attack.
    ///
    /// "instant"-duration DamageModifiers found INSIDE an attack's own effects
    /// (e.g. Blastoise's conditional Hydro Pump bonus) are pulled out and
    /// folded into that SAME attack's damage total by RulesEngine.Attack
    /// instead - see ComputeInstantDamageModifierBonus. This generic primitive
    /// only runs for "instant" modifiers encountered OUTSIDE attack resolution
    /// (no larger total to fold into), where it falls back to thisTurn-like tagging.
    /// </summary>
    public static EffectResult DamageModifier(ResolutionContext ctx, EffectData effect)
    {
        if (!EvaluateConditions(ctx, effect.Condition, ctx.CurrentAttackCost)) return EffectResult.None; // (this primitive owns its condition: the attack's cost is part of it)
        int amount = IntOf(ctx, effect.Amount);
        var tag = BuildModifierTag(ctx, amount, effect.Duration, effect.AttackId, effect.AppliesWhen, appliesToBench: effect.AppliesToBench == true);
        bool outgoing = effect.Direction != Direction.Incoming;

        // An omitted `binding` means "instance" here exactly as it does for a passive's reach (Modifiers.Reaches) and for CostModifier: one default, not two.
        if (effect.Binding is null or Binding.Instance)
        {
            var resolution = ResolveSingleTarget(ctx, effect.Target, "self", effect.Id);
            if (resolution.IsPaused) return EffectResult.Pause(resolution.PendingChoice!);
            if (resolution.Instance == null) return EffectResult.None;
            (outgoing ? resolution.Instance.OutgoingDamageModifiers : resolution.Instance.IncomingDamageModifiers).Add(tag);
            return EffectResult.ForTarget(resolution.Instance.InstanceId);
        }

        // "team" or "global" (global is treated as team-for-both-players, since no stadium in this card batch needs true global yet)
        var players = effect.Binding == Binding.Global
            ? ctx.State.Players.Values.ToList()
            : effect.Binding == Binding.Opponent
                ? new List<PlayerState> { ctx.State.OpponentOf(ctx.ActingPlayerId) }
                : new List<PlayerState> { ResolvePlayerTarget(ctx, effect.Target, "self") };
        foreach (var p in players)
            (outgoing ? p.TeamOutgoingDamageModifiers : p.TeamIncomingDamageModifiers).Add(tag);
        return EffectResult.None;
    }

    /// <summary>
    /// Reduces damage to 0, in one of two shapes (docs/coin-flip-schema.md's "DamagePrevention gains
    /// direction"):
    ///   - "incoming" (default when omitted): the target takes NO damage from attacks for `duration` -
    ///     e.g. a Sleep-Pendulum-style "flip a coin, if heads prevent all damage during opponent's next
    ///     turn". Registers a full-immunity tag (CardInstance.IncomingDamageImmunities) rather than an
    ///     additive modifier, since "zero, regardless of anything else" isn't expressible as a number to
    ///     add. Only ever consulted by RulesEngine.Attack's own damage step - it does not block status
    ///     damage (poison/burn) or a Trainer card's flat Damage, neither of which are "an attack".
    ///   - "outgoing": voids THIS attack's own damage - "if tails, this attack does nothing" (Moltres).
    ///     Sets ctx.OutgoingDamageVoided rather than touching board state directly: RulesEngine.Attack
    ///     pre-runs any effect that could set this (a bare DamagePrevention, or a FlipCoins wrapping one)
    ///     BEFORE computing its own damage at all, specifically so this can cancel it before any of it is
    ///     ever applied - by the time ordinary effects run, a lethal hit may already have caused a knockout,
    ///     far too late to undo.
    /// </summary>
    public static EffectResult DamagePrevention(ResolutionContext ctx, EffectData effect)
    {

        if (effect.Direction == Direction.Outgoing)
        {
            ctx.OutgoingDamageVoided.Value = true;
            return EffectResult.None;
        }

        var resolution = ResolveSingleTarget(ctx, effect.Target, "self", effect.Id);
        if (resolution.IsPaused) return EffectResult.Pause(resolution.PendingChoice!);
        if (resolution.Instance == null) return EffectResult.None;
        resolution.Instance.IncomingDamageImmunities.Add(BuildModifierTag(ctx, 0, effect.Duration));
        return EffectResult.ForTarget(resolution.Instance.InstanceId);
    }

    /// <summary>
    /// Leaves behind a standing PROHIBITION: "this Pokemon / this player can't do X for as long as ...". One primitive for the whole
    /// denial family - what is forbidden is the `deny` field (a registered DenialKind), not a different effect type - because every denial
    /// shares the same lifecycle (a tag with a duration, bound to a Pokemon or a player) and differs only in which action the engine
    /// refuses to perform. The enforcement lives where each action happens (RulesEngine asks Denials.Check / CheckPlayer); this
    /// primitive only records the prohibition.
    ///
    ///   Pokemon-bound kinds (attack, retreat, abilities): `target` is an ordinary Pokemon target. It is resolved the standard guarded way,
    ///       so EffectPrevention (Regice, Dugtrio) protects a Pokemon from being denied exactly as it protects it from a status.
    ///   Player-bound kinds (evolve, attachEnergyFromZone, supporter, item): `target` names a SIDE, with the same keywords Draw and team-bound
    ///       modifiers use ("allOpponent" = your opponent). A player is not a Pokemon "done to" by an attack, so EffectPrevention does not apply.
    ///
    /// A denial placed on the Pokemon that is attacking, or the player who is acting, is never exempt: "this Pokemon can't attack during your
    /// next turn" (Leafon) binds the attacker itself.
    /// </summary>
    public static EffectResult Denial(ResolutionContext ctx, EffectData effect)
    {
        ctx.Registries.Denials.TryGet(effect.Deny ?? "", out var kind);
        if (kind == null) throw new InvalidOperationException($"Unknown denial kind: {effect.Deny}"); // the loader rejects this; only scripted callers can reach it
        var lifetime = BuildModifierTag(ctx, 0, effect.Duration);

        if (kind.Subject == DenialSubject.Pokemon)
        {
            var resolution = ResolveSingleTarget(ctx, effect.Target, "self", effect.Id);
            if (resolution.IsPaused) return EffectResult.Pause(resolution.PendingChoice!);
            if (resolution.Instance == null) return EffectResult.None;
            // "1 of your opponent's Active Pokemon's attacks is chosen at random. During your opponent's next turn, that Pokemon can't use the chosen attack" (Quagsire): the pick is made now,
            // from the attacks printed on the Pokemon's card as it is, and the denial names it.
            string? picked = null;
            if (effect.Pick == "random")
            {
                var attacks = ctx.CardDB.Get(resolution.Instance.DefinitionKey).InPlayPokemon?.Attacks ?? new();
                if (attacks.Count == 0) return EffectResult.ForTarget(resolution.Instance.InstanceId);
                picked = attacks[ctx.Rng.IntRange(attacks.Count)].Id;
            }
            var tag = Denials.BuildTag(effect, lifetime, picked);
            resolution.Instance.Denials.Add(tag);
            ctx.Events.Emit(new DenialApplied(Kind: kind.Name, PlayerId: resolution.Owner.PlayerId, InstanceId: resolution.Instance.InstanceId));
            return EffectResult.ForTarget(resolution.Instance.InstanceId);
        }

        var player = ResolvePlayerTarget(ctx, effect.Target, "self");
        player.Denials.Add(Denials.BuildTag(effect, lifetime));
        ctx.Events.Emit(new DenialApplied(Kind: kind.Name, PlayerId: player.PlayerId));
        return EffectResult.None;
    }

    /// <summary>
    /// Stops the opponent's ATTACKS from applying their non-damage EFFECTS to a Pokemon for a duration (Dugtrio: "prevent all damage
    /// from and effects of attacks done to this Pokemon" is a DamagePrevention plus an EffectPrevention, each doing its own half).
    /// This primitive only registers the tag; it is enforced at the ONE place effects obtain the Pokemon they act on
    /// (ResolveSingleTarget / Unshielded), so status conditions, Energy discard, forced switches, modifier tags, ... are all covered
    /// without any of those primitives knowing about it. It does not undo effects already applied, and it does not stop damage,
    /// abilities, Trainer cards or Pokemon Checkup - the rules say "effects of attacks". Same durations as DamagePrevention.
    /// </summary>
    public static EffectResult EffectPrevention(ResolutionContext ctx, EffectData effect)
    {
        var resolution = ResolveSingleTarget(ctx, effect.Target, "self", effect.Id);
        if (resolution.IsPaused) return EffectResult.Pause(resolution.PendingChoice!);
        if (resolution.Instance == null) return EffectResult.None;
        resolution.Instance.IncomingEffectImmunities.Add(BuildModifierTag(ctx, 0, effect.Duration));
        return EffectResult.ForTarget(resolution.Instance.InstanceId);
    }

    /// <summary>
    /// Pure computation of an "instant"-duration DamageModifier's bonus (e.g.
    /// Blastoise's Hydro Pump: +60 if 2+ Water Energy are attached beyond the
    /// attack's own cost) for RulesEngine.Attack to fold into the SAME damage
    /// total as base damage, rather than applying it as a separate hit.
    /// </summary>
    public static int ComputeInstantDamageModifierBonus(ResolutionContext ctx, EffectData effect, List<string>? currentAttackCost)
    {
        if (effect.AttackId != null && effect.AttackId != ctx.CurrentAttackId) return 0;
        if (!EvaluateConditions(ctx, effect.Condition, currentAttackCost)) return 0;
        return IntOf(ctx, effect.Amount);
    }

    /// <summary>"During this turn, 1 of your opponent's Pokemon is chosen 1 more time for the [attack] used by your Pokemon" (Drayden): leaves a timed tag on the player's team that the random pick of that attack reads.</summary>
    public static EffectResult ExtraRandomPick(ResolutionContext ctx, EffectData effect)
    {
        ctx.State.Player(ctx.ActingPlayerId).TeamExtraPicks.Add(BuildModifierTag(ctx, IntOf(ctx, effect.Amount), effect.Duration, effect.AttackId));
        return EffectResult.None;
    }

    /// <summary>
    /// Adjusts a cost for a while: the retreat cost of one Pokemon, or what the attacks of one Pokemon (or of a team's Pokemon that `appliesWhen` accepts) cost. Registered under both
    /// "CostModifier" (current schema) and the earlier "RetreatCost" name. An attack-cost tag names the Energy type it adds or removes (`energyType`, default colorless): "cost 1 less [C]"
    /// is `amount: -1`, "cost 1 [C] more" is `amount: 1`. Applied when an attack's cost is checked: see EnergyAccounting.AttackCosts.
    /// </summary>
    public static EffectResult CostModifier(ResolutionContext ctx, EffectData effect)
    {
        if (effect.CostType == CostKind.Attack)
        {
            var tag = BuildModifierTag(ctx, ModifierAmount(ctx, effect), effect.Duration, effect.AttackId, effect.AppliesWhen, Modifiers.EnergyChoiceName(effect));
            if (effect.Binding is Binding.Team or Binding.Global or Binding.Opponent)
            {
                var players = effect.Binding == Binding.Global ? ctx.State.Players.Values.ToList()
                    : effect.Binding == Binding.Opponent ? new List<PlayerState> { ctx.State.Player(ctx.State.OpponentOf(ctx.ActingPlayerId).PlayerId) }
                    : new List<PlayerState> { ctx.State.Player(ctx.ActingPlayerId) };
                foreach (var p in players) p.TeamAttackCostModifiers.Add(tag);
                return EffectResult.None;
            }
            var chosen = ResolveSingleTarget(ctx, effect.Target, "activeSelf", effect.Id);
            if (chosen.IsPaused) return EffectResult.Pause(chosen.PendingChoice!);
            if (chosen.Instance == null) return EffectResult.None;
            chosen.Instance.AttackCostModifiers.Add(tag);
            return EffectResult.ForTarget(chosen.Instance.InstanceId);
        }
        var resolution = ResolveSingleTarget(ctx, effect.Target, "activeSelf", effect.Id);
        if (resolution.IsPaused) return EffectResult.Pause(resolution.PendingChoice!);
        if (resolution.Instance == null) return EffectResult.None;
        resolution.Instance.RetreatCostModifiers.Add(BuildModifierTag(ctx, ModifierAmount(ctx, effect), effect.Duration));
        return EffectResult.ForTarget(resolution.Instance.InstanceId);
    }
}
