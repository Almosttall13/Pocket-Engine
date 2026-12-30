using PocketEngine.Actions;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Effects.EffectToolkit;

namespace PocketEngine.Effects;

/// <summary>Primitives that decide WHICH attack is being used: Mew ex's "use one of your opponent's Active Pokemon's attacks as this attack".</summary>
internal static class AttackEffects
{
    /// <summary>
    /// "This attack will be used twice in a row. ... The second attack does 40 damage" (Mega Kangaskhan ex). It only records the second attack (<see cref="AttackOutcome.RepeatDamage"/>); the engine
    /// uses it once the first is over, Knocked Out Pokemon are replaced and the attacker is still in the Active Spot. It is an attack of its own: it hits the opponent's Active Pokemon of that
    /// moment, with that Pokemon's Weakness, every damage modifier again, and that Pokemon's Reactions.
    /// </summary>
    public static EffectResult RepeatAttack(ResolutionContext ctx, EffectData effect)
    {
        ctx.Outcome.RepeatDamage = IntOf(ctx, effect.Amount);
        return EffectResult.None;
    }

    /// <summary>
    /// "Choose 1 of your opponent's Active Pokemon's attacks and use it as this attack." The choice is made by the attacking player among the attacks printed on the Defending
    /// Pokemon's card - except attacks that themselves copy an attack, so a copy can never copy a copy (no loop). Unless `requireCost` is false, only attacks whose Energy cost the user
    /// could pay with what is attached to it are on offer (the Energy is a requirement, not spent: exactly as for any attack). Nothing is chosen, nothing is copied and the attack does
    /// nothing more when no attack qualifies; with exactly one there is no decision.
    ///
    /// The effect only RECORDS the choice (<see cref="AttackOutcome.CopiedAttackId"/>); the engine then runs the copied attack as this attack - its before-damage effects, its damage
    /// (with the USER's weakness, modifiers and immunities, and the copied attack's own bonuses), its after-damage effects - in EffectRuntime.RunEffectsFrame and AttackResolver.AttackDealDamage.
    /// Like every choosing primitive it resolves the choice before changing anything (the pause contract); it asks with a choice of kind "attack" whose options are attack ids.
    /// </summary>
    public static EffectResult CopyAttack(ResolutionContext ctx, EffectData effect)
    {
        if (ctx.CurrentAttackId == null || ctx.SourceInstanceId == null) return EffectResult.None; // only an attack can use another attack
        var user = ctx.State.Player(ctx.ActingPlayerId).FindInstance(ctx.SourceInstanceId);
        var foe = ctx.State.OpponentOf(ctx.ActingPlayerId);
        var defender = foe.OnBoard(ctx.Outcome.PinnedDefenderId) ?? foe.Active;
        if (user == null || defender == null || ctx.Outcome.CopiedAttackId != null) return EffectResult.None;

        // "1 attack from among the Pokemon in your opponent's hand and deck is chosen at random, and you use the chosen attack as this attack" (Mew). Every attack printed on a Pokemon card in
        // either zone is one entry (a card in the deck counts as often as it is there); copying attacks are not on offer. Nobody is asked, so this never pauses.
        var copies = ctx.CardDB.Registries.Effects;
        if (effect.CopyFrom == CopySource.OpponentHandAndDeck)
        {
            var pool = new List<(string Key, AttackDefinition Attack)>();
            foreach (var card in foe.Hand.Concat(foe.Deck))
                foreach (var a in ctx.CardDB.Get(card.DefinitionKey).InPlayPokemon?.Attacks ?? new())
                    if (!a.Effects.Any(e => copies.Copies(e, CopyKind.Attack))) pool.Add((card.DefinitionKey, a));
            if (pool.Count == 0) return EffectResult.None;
            var pick = pool[ctx.Rng.IntRange(pool.Count)];
            if (effect.RequireCost != false && !EnergyAccounting.CanPayAttack(ctx, user, pick.Attack)) return EffectResult.None;
            ctx.Outcome.CopiedFromKey = pick.Key;
            ctx.Outcome.CopiedAttackId = pick.Attack.Id;
            ctx.Events.Emit(new Events.AttackCopied(PlayerId: ctx.ActingPlayerId, AttackerInstanceId: user.InstanceId, FromCardKey: pick.Key, AttackId: pick.Attack.Id));
            return EffectResult.None;
        }

        // What may be copied: (card, attack) pairs. `copyFrom: defending` = the Defending Pokemon's printed attacks (option id = the attack id); `opponentPokemon` = those of every opposing
        // Pokemon in play, one entry per distinct (card, attack) (option id = "cardKey|attackId", since two cards can print attacks with the same id). Copying attacks are never on offer.
        // `ownBench`: the attacks of your own Benched Pokemon, except any Pokemon ex (B1a Ditto, "Copy a Friend"); like `opponentPokemon`, one entry per distinct (card, attack).
        bool ownBench = effect.CopyFrom == CopySource.OwnBench;
        bool anyPokemon = effect.CopyFrom == CopySource.OpponentPokemon || ownBench;
        bool nothingIfUnpayable = effect.OnUnpayable == UnpayableAction.Nothing;
        bool payCost = effect.RequireCost != false && !nothingIfUnpayable;
        var sources = ownBench ? ctx.State.Player(ctx.ActingPlayerId).Bench.Select(b => b.DefinitionKey).Where(k => !ctx.CardDB.Get(k).Name.EndsWith(" ex", StringComparison.Ordinal)).Distinct().ToList()
            : anyPokemon ? foe.AllBoardPokemon().Select(p => p.DefinitionKey).Distinct().ToList() : new List<string> { defender.DefinitionKey };
        var options = new List<(string Key, AttackDefinition Attack, string OptionId)>();
        foreach (var key in sources)
            foreach (var a in ctx.CardDB.Get(key).InPlayPokemon?.Attacks ?? new())
                if (!a.Effects.Any(e => copies.Copies(e, CopyKind.Attack)) && (!payCost || EnergyAccounting.CanPayAttack(ctx, user, a)))
                    options.Add((key, a, anyPokemon ? $"{key}|{a.Id}" : a.Id));
        if (options.Count == 0) return EffectResult.None;

        (string Key, AttackDefinition Attack, string OptionId)? chosen = null;
        if (options.Count == 1) chosen = options[0];
        else
        {
            var offered = ctx.ChoiceConsumed.Value ? ChoiceData.Empty : ctx.Choice;
            if (offered.InstanceIds is { Count: 1 } answer && options.FirstOrDefault(o => o.OptionId == answer[0]) is { Attack: not null } picked)
            {
                ctx.ChoiceConsumed.Value = true;
                chosen = picked;
            }
        }
        if (chosen == null)
            return EffectResult.Pause(new PendingChoice
            {
                ContextId = ctx.Engine.NextChoiceContextId(),
                PlayerId = ctx.ActingPlayerId,
                Kind = "attack",
                Options = options.Select(o => o.OptionId).ToList(),
                MinCount = 1, MaxCount = 1,
                Prompt = ownBench ? "Choose one of your Benched Pokemon's attacks to use as this attack" : anyPokemon ? "Choose one of your opponent's Pokemon's attacks to use as this attack" : $"Choose one of {ctx.CardDB.Get(defender.DefinitionKey).Name}'s attacks to use as this attack",
                PromptMessage = ownBench ? ChoicePrompt.Of("prompt.attack.bench") : anyPokemon ? ChoicePrompt.Of("prompt.attack.opponent")
                    : ChoicePrompt.Of("prompt.attack.of", PromptArg.Named("card", ctx.CardDB.Get(defender.DefinitionKey).LocalizedName)),
                Visibility = "public",
            });

        // "If this Pokemon doesn't have the necessary Energy to use that attack, this attack does nothing" (Ditto): the choice was made, nothing is copied.
        if (nothingIfUnpayable && !EnergyAccounting.CanPayAttack(ctx, user, chosen.Value.Attack)) return EffectResult.None;

        ctx.Outcome.CopiedFromKey = chosen.Value.Key;
        ctx.Outcome.CopiedAttackId = chosen.Value.Attack.Id;
        ctx.Events.Emit(new Events.AttackCopied(PlayerId: ctx.ActingPlayerId, AttackerInstanceId: user.InstanceId, FromCardKey: chosen.Value.Key, AttackId: chosen.Value.Attack.Id));
        return EffectResult.None;
    }
}
