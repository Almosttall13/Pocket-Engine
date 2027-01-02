using PocketEngine.Model;

namespace PocketEngine.Effects;

/// <summary>
/// A "channel" is one kind of standing adjustment the rules consult at a specific moment: damage a Pokemon deals, damage it takes,
/// whether it is immune to an attack's damage, whether it is immune to an attack's other effects. Every source of such an adjustment -
/// a tag left behind by an attack (Mr. Mime's "-20 next turn"), a team-wide tag (Giovanni), or a PASSIVE ABILITY (Cloyster's "-10") -
/// feeds the same channel, and the rules ask the channel, never a particular source.
/// </summary>
public enum ModifierChannel
{
    /// <summary>Numeric: added to damage a Pokemon's attacks deal to the opponent's Active.</summary>
    OutgoingDamage,
    /// <summary>Numeric: added to damage an opposing attack deals to this Pokemon (negative = a reduction).</summary>
    IncomingDamage,
    /// <summary>Boolean: an opposing attack's DAMAGE does nothing to this Pokemon.</summary>
    DamageImmunity,
    /// <summary>Boolean: an opposing attack's NON-damage effects do nothing to this Pokemon. Damage is not an effect.</summary>
    EffectImmunity,
    /// <summary>A standing prohibition (Denial). Unlike the channels above it is not read through Modifiers.Sum/IsActive - it is queried by KIND through Effects/Denials.cs - but its passive effects are collected the same way.</summary>
    Denial,
    /// <summary>Numeric (best-of, never summed): how many units of Energy ONE attached Energy provides - Serperior's Jungle Totem. Read through Effects/EnergyAccounting.cs.</summary>
    EnergyMultiplier,
    /// <summary>Numeric: added to a Pokemon's retreat cost (a negative amount lowers it; "all" removes it entirely - Giratina, Wimpod, Heatran). Floored at 0 by the rules.</summary>
    RetreatCost,
    /// <summary>Numeric: added to a Pokemon's maximum HP (Giant Cape's +20). Read through <see cref="Modifiers.MaxHp"/>, so a Pokemon is Knocked Out against its CURRENT maximum.</summary>
    MaxHp,
    /// <summary>A Reaction: effects that run when something happens to the Pokemon (Rocky Helmet, Poliwrath's Counterattack, Darkrai's Nightmare Aura). Not summed - fired by Effects/Reactions.cs.</summary>
    Reaction,
    /// <summary>Boolean: this Pokemon may also use the attacks printed on the cards it evolved from (Celebi's Time Recall, Memory Light). Read through <see cref="Legality.UsableAttacks"/>.</summary>
    AttackGrant,
    /// <summary>Boolean: after the owner flips coins for an attack (or a Trainer card) they may ignore the results and flip again, once each turn per holder (Victini's Victory Star, Gholdengo's Luxury Coin). Read by FlowEffects.FlipCoins.</summary>
    CoinReroll,
    /// <summary>Numeric: extra coins an attack flips ("flip 3 more coins for the Rabbit Jumping attack used by your Pokemon" - Raboot's Jumping Coach). Summed by FlowEffects.FlipCoins.</summary>
    CoinCount,
    /// <summary>Numeric, per Energy type: what an attack of the Pokemon costs more or less of (Abomasnow, Goomy, Iron Valiant). Read through <see cref="Modifiers.AttackCostChanges"/>; each effect names the type it changes (default colorless).</summary>
    AttackCost,
    /// <summary>Numeric, per Special Condition: added to the damage Poison or Burn deals at the Pokemon Checkup (Nihilego's More Poison: +10). Passive only - nothing is stored. Read through <see cref="Modifiers.StatusDamageBonus"/>.</summary>
    StatusDamage,
    /// <summary>Numeric: what Weakness is multiplied by instead of adding its flat bonus (Bounded Field: x2). Stadium-only. Read through <see cref="Modifiers.WeaknessMultiplier"/>, from the point of view of the ATTACKER.</summary>
    WeaknessMultiplier,
    /// <summary>Boolean: this Pokemon may evolve during its owner's first turn and the turn it was put into play (Eevee's Boosted Evolution). Read through <see cref="Modifiers.CanEvolveEarly"/>.</summary>
    EarlyEvolution,
    /// <summary>This Pokemon takes the evolution cards of the Pokemon the effect names (`card`), played from the hand, as well as its own (Eevee ex: "any Pokemon that evolves from Eevee"). Read through <see cref="Modifiers.CanEvolveFrom"/>.</summary>
    EvolvesAs,
    /// <summary>Numeric (the highest, never summed): how many Pokemon Tools this Pokemon may hold (Revavroom: 2). Read through <see cref="Modifiers.ToolCapacity"/>.</summary>
    ToolSlots,
}

/// <summary>Which durations an effect accepts (docs/damage-modifier-schema.md). The values themselves are the <see cref="Duration"/> enum, parsed at load.</summary>
public static class Durations
{
    /// <summary>
    /// A DamageModifier on one Pokemon may also last until that Pokemon leaves the Active Spot (Mega Mawile ex: "Until this Pokemon leaves the Active Spot, this Pokemon's Heat-Up Crunch attack does
    /// +30 damage"): EndEffects clears its damage modifiers with every other effect on it. A modifier on a team has no such Pokemon to follow.
    /// </summary>
    public static bool IsKnownForDamageModifier(EffectData effect) =>
        IsKnown(effect.Duration) || (effect.Duration == Duration.UntilLeavesActive && effect.Binding is null or Binding.Instance);

    /// <summary>Instant | thisTurn | opponentNextTurn | yourNextTurn | permanent (or none). `UntilLeavesActive` needs a lifecycle hook - see <see cref="IsKnownForDenial"/>.</summary>
    public static bool IsKnown(Duration? duration) => duration is null || (Enum.IsDefined(duration.Value) && duration != Duration.UntilLeavesActive);

    /// <summary>
    /// Denial also accepts `untilLeavesActive`: lasts until the Pokemon leaves the Active spot (Budew). It needs a lifecycle hook (CardInstance.EndEffects,
    /// called wherever a Pokemon leaves the Active spot), so only primitives that implement the hook accept it; a primitive that merely stores a tag would never end it.
    /// </summary>
    public static bool IsKnownForDenial(Duration? duration) => duration is null || Enum.IsDefined(duration.Value);
}

/// <summary>
/// Reads a channel for one Pokemon: the tags stored on the card and on its owner's team, PLUS whatever the ability of any Pokemon in play
/// contributes passively - computed live from each Pokemon's CURRENT card every time the channel is read. Because nothing is copied
/// onto the board when a passive ability's card arrives, there is nothing to clean up when it leaves: evolving into Cloyster starts the
/// reduction, being knocked out (or evolving past it) ends it, and a Pokemon that changes definition can never carry a stale copy.
///
/// Passive effects are never "run". A primitive opts in by declaring an <see cref="EffectPrimitive.PassiveChannel"/>; the loader rejects
/// any other effect type inside a `passive` ability, so an author gets an immediate error instead of an ability that does nothing.
/// </summary>
public static class Modifiers
{
    /// <summary>The Retreat Cost the rules use for a Pokemon right now: the card's cost, tags left by effects (X Speed) and standing contributions, floored at 0. Legality (retreating) and the
    /// `retreatCost` check (Heavy Helmet) both ask here, so the two cannot disagree.</summary>
    public static int EffectiveRetreatCost(ResolutionContext ctx, CardInstance pokemon, PokemonDefinition printed) =>
        Math.Max(0, printed.RetreatCost + ModifierTag.SumValid(pokemon.RetreatCostModifiers, ctx.State.TurnNumber) + Sum(ctx, pokemon, ModifierChannel.RetreatCost));

    /// <summary>Sum of every valid numeric contribution to `channel` for `subject` (OutgoingDamage / IncomingDamage).</summary>
    public static int Sum(ResolutionContext ctx, CardInstance subject, ModifierChannel channel, bool outgoingBenchHit = false)
    {
        int turn = ctx.State.TurnNumber;
        var owner = ctx.State.Player(subject.OwnerId);
        int stored = channel switch
        {
            ModifierChannel.OutgoingDamage => SumTags(ctx, subject, subject.OutgoingDamageModifiers, ctx.CurrentAttackId, outgoingBenchHit)
                + SumTags(ctx, subject, owner.TeamOutgoingDamageModifiers, ctx.CurrentAttackId, outgoingBenchHit),
            ModifierChannel.IncomingDamage => SumTags(ctx, subject, subject.IncomingDamageModifiers, null) + SumTags(ctx, subject, owner.TeamIncomingDamageModifiers, null),
            _ => 0,
        };
        if (outgoingBenchHit) return stored;
        HashSet<string>? groups = null;
        foreach (var effect in Passives(ctx, subject, channel))
        {
            if (effect.NonStackingGroup is { } group && !(groups ??= new(StringComparer.Ordinal)).Add(group)) continue;
            int amount = EffectToolkit.ModifierAmount(ctx, effect);
            // "+30 HP for each [G] Energy attached to it" (Serperior): counted on the Pokemon the channel is read for, which is the holder (the loader allows a `per` on nothing wider).
            if (effect.Per != null) amount *= EffectToolkit.ResolveCount(ctx with { ActingPlayerId = subject.OwnerId, SourceInstanceId = subject.InstanceId }, effect.Per);
            stored += amount;
        }
        return stored;
    }

    /// <summary>
    /// The sum of the stored tags that are valid now, that name this attack (or no attack), and whose `appliesWhen` holds for `subject` - evaluated live, from the subject's
    /// side, exactly as a passive effect's `condition` is, so "self" is the Pokemon the channel is being read for and "activeOpponent" is whatever faces it.
    /// </summary>
    private static int SumTags(ResolutionContext ctx, CardInstance subject, IEnumerable<ModifierTag> tags, string? attackId, bool outgoingBenchHit = false)
    {
        int turn = ctx.State.TurnNumber;
        ResolutionContext? view = null;
        int total = 0;
        foreach (var t in tags)
        {
            if ((outgoingBenchHit && !t.AppliesToBench) || !t.IsValidNow(turn) || (t.AttackId != null && t.AttackId != attackId)) continue;
            if (t.AppliesWhen != null)
            {
                view ??= ctx with { ActingPlayerId = subject.OwnerId, SourceInstanceId = subject.InstanceId };
                if (!ConditionEvaluator.EvaluateConditions(view, t.AppliesWhen, ctx.CurrentAttackCost)) continue;
            }
            total += t.Amount;
        }
        return total;
    }

    /// <summary>
    /// What the attack `attackId` of `subject` costs more or less of, per Energy type, right now: the timed tags on the Pokemon and on its owner's team (valid this turn, naming this attack
    /// or none, whose `appliesWhen` holds for the Pokemon) plus every passive effect that reaches it. A negative amount removes that type from the cost, a positive one adds it.
    /// </summary>
    public static List<(string EnergyType, int Amount)> AttackCostChanges(ResolutionContext ctx, CardInstance subject, string attackId)
    {
        int turn = ctx.State.TurnNumber;
        var changes = new List<(string, int)>();
        var owner = ctx.State.Player(subject.OwnerId);
        ResolutionContext? view = null;
        foreach (var t in subject.AttackCostModifiers.Concat(owner.TeamAttackCostModifiers))
        {
            if (!t.IsValidNow(turn) || (t.AttackId != null && t.AttackId != attackId)) continue;
            if (t.AppliesWhen != null)
            {
                view ??= ctx with { ActingPlayerId = subject.OwnerId, SourceInstanceId = subject.InstanceId };
                if (!ConditionEvaluator.EvaluateConditions(view, t.AppliesWhen)) continue;
            }
            changes.Add((t.EnergyType ?? "colorless", t.Amount));
        }
        foreach (var e in Passives(ctx, subject, ModifierChannel.AttackCost))
            if (e.AttackId == null || e.AttackId == attackId)
                changes.Add((EnergyChoiceName(e), EffectToolkit.ModifierAmount(ctx, e)));
        return changes;
    }

    /// <summary>
    /// What the passive effects in play add to the damage `status` (Poisoned or Burned) deals to `subject` at the Checkup, on top of the ruleset's amount: every `StatusDamageModifier` of
    /// that status whose binding reaches the Pokemon. Zero when there is none, so the damage is the ruleset's own.
    /// </summary>
    public static int StatusDamageBonus(ResolutionContext ctx, CardInstance subject, StatusCondition status) =>
        Passives(ctx, subject, ModifierChannel.StatusDamage).Where(e => e.Status == status).Sum(e => EffectToolkit.ModifierAmount(ctx, e));

    /// <summary>The Energy type a cost effect names: its `energyType`, "colorless" when it names none.</summary>
    internal static string EnergyChoiceName(EffectData e) => e.EnergyType is { IsAny: false } t && t.TypeName != null ? t.TypeName : "colorless";

    /// <summary>
    /// What an attack by `attacker` multiplies Weakness by right now: the largest `amount` among the Stadium's WeaknessMultiplier effects whose `condition` holds about the attacker (Bounded Field:
    /// "that aren't Mega Evolution Pokemon ex"). 1 when none applies, which means the ruleset's flat bonus.
    /// </summary>
    public static int WeaknessMultiplier(ResolutionContext ctx, CardInstance attacker)
    {
        int best = 1;
        foreach (var effect in StadiumPassives(ctx, attacker, ModifierChannel.WeaknessMultiplier))
            best = Math.Max(best, EffectToolkit.ModifierAmount(ctx, effect));
        return best;
    }

    /// <summary>Does an Ability of `subject` let it evolve on its owner's first turn and the turn it was put into play (Eevee: "as long as this Pokemon is in the Active Spot")? Not twice in a turn.</summary>
    public static bool CanEvolveEarly(ResolutionContext ctx, CardInstance subject) =>
        PassiveSources(ctx, ModifierChannel.EarlyEvolution, (holder, effect) => Reaches(effect.Binding, holder, subject)).Any();

    /// <summary>
    /// Does a card that evolves from `from` go onto `subject` when it is played from the hand? Its own name, or a name it evolves as (Eevee ex's Veevee 'volve). Only the hand: an effect that takes
    /// "a card that evolves from this Pokemon" out of the deck looks at the name on the card.
    /// </summary>
    public static bool CanEvolveFrom(ResolutionContext ctx, CardInstance subject, string? from) =>
        from != null && (ctx.CardDB.Get(subject.DefinitionKey).Name == from
            || PassiveSources(ctx, ModifierChannel.EvolvesAs, (holder, effect) => effect.Card == from && Reaches(effect.Binding, holder, subject)).Any());

    /// <summary>
    /// How many Pokemon Tools `subject` may hold right now: the ruleset's `board.toolsPerPokemon`, or more with an Ability that says so (Revavroom's Dual Customization). The ONE place the limit is read.
    /// It limits attaching: a Pokemon that loses the Ability for a while keeps the Tools it has.
    /// </summary>
    public static int ToolCapacity(ResolutionContext ctx, CardInstance subject) =>
        PassiveSources(ctx, ModifierChannel.ToolSlots, (holder, effect) => Reaches(effect.Binding, holder, subject)).Select(s => (int)(s.Effect.Amount?.Number ?? 0)).Append(ctx.Engine.ToolsPerPokemon).Max();

    /// <summary>A Pokemon's maximum HP right now: its card's HP plus every MaxHp contribution (Giant Cape). The ONE place a Pokemon's HP is read.</summary>
    public static int MaxHp(ResolutionContext ctx, CardInstance subject) =>
        (ctx.CardDB.Get(subject.DefinitionKey).InPlayPokemon?.Hp ?? 0) + Sum(ctx, subject, ModifierChannel.MaxHp);

    public static int RemainingHp(ResolutionContext ctx, CardInstance subject) => Math.Max(0, MaxHp(ctx, subject) - subject.Damage);

    public static bool IsKnockedOut(ResolutionContext ctx, CardInstance subject) => RemainingHp(ctx, subject) <= 0;

    /// <summary>True if any valid contribution to a boolean channel (DamageImmunity / EffectImmunity) applies to `subject`.</summary>
    public static bool IsActive(ResolutionContext ctx, CardInstance subject, ModifierChannel channel)
    {
        int turn = ctx.State.TurnNumber;
        bool stored = channel switch
        {
            ModifierChannel.DamageImmunity => subject.IncomingDamageImmunities.Any(t => t.IsValidNow(turn)),
            ModifierChannel.EffectImmunity => subject.IncomingEffectImmunities.Any(t => t.IsValidNow(turn)),
            _ => false,
        };
        return stored || Passives(ctx, subject, channel).Any();
    }

    /// <summary>Does a passive incoming prevention that opted in (`includesAbilityDamage`) protect `subject` from the opponent's Ability damage right now (Protective Poncho)?</summary>
    public static bool PreventsAbilityDamage(ResolutionContext ctx, CardInstance subject) =>
        Passives(ctx, subject, ModifierChannel.DamageImmunity).Any(e => e.IncludesAbilityDamage == true);

    /// <summary>
    /// The passive effects, across the whole board, that currently feed `channel` for `subject`. A passive effect's reach follows its
    /// `binding`: "instance" (the default) only the Pokemon that holds the ability, "team" every Pokemon its owner controls, "global" everyone.
    /// </summary>
    private static IEnumerable<EffectData> Passives(ResolutionContext ctx, CardInstance subject, ModifierChannel channel) =>
        PassiveSources(ctx, channel, (holder, effect) => Reaches(effect.Binding, holder, subject) && AppliesToSubject(ctx, effect, subject)).Select(s => s.Effect)
            .Concat(StadiumPassives(ctx, subject, channel));

    /// <summary>
    /// The channels a Stadium's standing effects may feed. These are exactly the ones read through <see cref="Sum"/> / <see cref="IsActive"/>, which ask "what applies to THIS
    /// Pokemon": a Stadium belongs to the table, not to a Pokemon, so channels that look for a holder (Denial, Reaction, EnergyMultiplier) have nothing to anchor to yet.
    /// The loader rejects a Stadium effect on any other channel (CardDatabase.ValidateTrainer) instead of letting it silently do nothing.
    /// </summary>
    internal static bool StadiumCanFeed(ModifierChannel channel) =>
        channel is ModifierChannel.OutgoingDamage or ModifierChannel.IncomingDamage or ModifierChannel.DamageImmunity
            or ModifierChannel.EffectImmunity or ModifierChannel.RetreatCost or ModifierChannel.MaxHp or ModifierChannel.WeaknessMultiplier;

    /// <summary>
    /// The standing effects of the Stadium in play (if any) that feed `channel` for `subject`. A Stadium affects every Pokemon in play, both players', so there is no
    /// `binding` to consult (the loader requires "global"); what narrows it is the effect's own `condition`, evaluated about the Pokemon being asked about: inside it
    /// `self` IS `subject` (Starting Plains: "each Basic Pokemon" is `stage` of `self`; Training Area asks about the ATTACKER, because that is the subject of the
    /// outgoing-damage channel). Like a passive ability, nothing is copied onto the board: the effect is read live, so it ends the moment the Stadium leaves.
    /// </summary>
    private static IEnumerable<EffectData> StadiumPassives(ResolutionContext ctx, CardInstance subject, ModifierChannel channel)
    {
        var stadium = ctx.State.StadiumInPlay;
        if (stadium == null || !ctx.CardDB.Has(stadium.DefinitionKey)) yield break;
        var effects = ctx.CardDB.Get(stadium.DefinitionKey).Trainer?.Effects;
        if (effects == null) yield break;
        var subjectView = ctx with { ActingPlayerId = subject.OwnerId, SourceInstanceId = subject.InstanceId };
        foreach (var effect in effects)
        {
            if (!ctx.Registries.Effects.TryGet(effect.Type, out var primitive) || primitive.PassiveChannel?.Invoke(effect) != channel) continue;
            if (!ConditionEvaluator.EvaluateConditions(subjectView, effect.Condition)) continue;
            yield return effect;
        }
    }

    /// <summary>
    /// A passive effect's own test about the Pokemon it is being read for (its `appliesWhen`, evaluated with `self` = the subject): "Pokemon of yours that are Fire Pokemon",
    /// "your Active Basic Pokemon", "the Active Pokemon". The effect's `condition`, by contrast, is about the HOLDER and is checked by PassiveSources. No `appliesWhen`: it applies to
    /// everything its `binding` reaches.
    /// </summary>
    internal static bool AppliesToSubject(ResolutionContext ctx, EffectData effect, CardInstance subject) =>
        effect.AppliesWhen == null
        || ConditionEvaluator.EvaluateConditions(ctx with { ActingPlayerId = subject.OwnerId, SourceInstanceId = subject.InstanceId }, effect.AppliesWhen, ctx.CurrentAttackCost);

    /// <summary>Does a passive effect with this `binding`, held by `holder`, reach `subject`?</summary>
    internal static bool Reaches(Binding? binding, CardInstance holder, CardInstance subject) => binding switch
    {
        Binding.Global => true,
        Binding.Team => holder.OwnerId == subject.OwnerId,
        Binding.Opponent => holder.OwnerId != subject.OwnerId,
        _ => holder.InstanceId == subject.InstanceId,
    };

    /// <summary>
    /// Every (holder, effect) pair of passive abilities on the board that feed `channel`, in a fixed order, after three filters:
    ///   1. `accept` - the caller's own relevance test (reach, denial kind, ...), run first because it is cheap and, for ability denial,
    ///      what keeps the next filter from recursing;
    ///   2. `holderEnabled` - the holder's abilities are not switched off (Budew's "loses all Abilities", Alolan Muk). Defaults to
    ///      "not denied by anything"; ability denial itself passes a narrower test so that it cannot depend on itself;
    ///   3. the effect's own `condition`, evaluated live from the HOLDER's point of view, exactly as for an ordinary effect.
    /// </summary>
    internal static IEnumerable<(CardInstance Holder, EffectData Effect)> PassiveSources(ResolutionContext ctx, ModifierChannel channel,
        Func<CardInstance, EffectData, bool> accept, Func<CardInstance, EffectData, bool>? holderEnabled = null)
    {
        ulong bit = 1UL << (int)channel;
        foreach (var player in ctx.State.Players.Values)
        {
            // Active first, then the Bench: the order AllBoardPokemon gives, without building its list on every scan.
            for (int slot = player.Active == null ? 0 : -1; slot < player.Bench.Count; slot++)
            {
                var holder = slot < 0 ? player.Active! : player.Bench[slot];
                // A board scan is by far the commonest call and most Pokemon feed no channel: ask the card (cached) before opening anything.
                if (!FeedsChannel(ctx, holder, bit)) continue;
                // Two kinds of standing source: the passive abilities of the Pokemon's own card, and the effects of the Pokemon Tool attached to it
                // (a Tool's `effects` are standing effects of its holder, exactly like a passive ability's). A Tool is not an Ability, so a Pokemon
                // that "has no Abilities" still has its Tool.
                foreach (var (effects, isTool) in StandingEffectLists(ctx, holder))
                foreach (var effect in effects)
                {
                    if (!ctx.Registries.Effects.TryGet(effect.Type, out var primitive) || primitive.PassiveChannel?.Invoke(effect) != channel) continue;
                    if (!accept(holder, effect)) continue;
                    if (!isTool && !(holderEnabled?.Invoke(holder, effect) ?? !Denials.AbilitiesOff(ctx, holder))) continue;
                    var holderView = ctx with { ActingPlayerId = holder.OwnerId, SourceInstanceId = holder.InstanceId };
                    if (!ConditionEvaluator.EvaluateConditions(holderView, effect.Condition)) continue;
                    yield return (holder, effect);
                }
            }
        }
    }

    /// <summary>Whether the Pokemon's own card or one of its Tools can feed the channel (`bit`): see <see cref="CardDatabase.StandingChannels"/>.</summary>
    private static bool FeedsChannel(ResolutionContext ctx, CardInstance holder, ulong bit)
    {
        if ((ctx.CardDB.StandingChannels(holder.DefinitionKey) & bit) != 0) return true;
        foreach (var attached in holder.AttachedTools)
            if (ctx.CardDB.Has(attached.DefinitionKey) && (ctx.CardDB.StandingChannels(attached.DefinitionKey) & bit) != 0) return true;
        return false;
    }

    private static IEnumerable<(IReadOnlyList<EffectData> Effects, bool IsTool)> StandingEffectLists(ResolutionContext ctx, CardInstance holder)
    {
        var abilities = ctx.CardDB.Get(holder.DefinitionKey).InPlayPokemon?.Abilities;
        if (abilities != null)
            foreach (var ability in abilities)
                if (ability.Usage == AbilityUsage.Passive) yield return (ability.Effects, false);
        foreach (var attached in holder.AttachedTools)
            if (ctx.CardDB.Has(attached.DefinitionKey) && ctx.CardDB.Get(attached.DefinitionKey).Trainer is { } tool) yield return (tool.Effects, true);
    }
}
