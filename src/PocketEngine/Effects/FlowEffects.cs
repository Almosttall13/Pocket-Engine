using PocketEngine.Engine;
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

/// <summary>Primitives that decide what else happens: FlipCoins and Switch.</summary>
internal static class FlowEffects
{

    // --- Flip N Coins mini-language ---

    /// <summary>
    /// Flips coins and either runs `PerHeads` once per heads result, or runs
    /// `OnHeads`/`OnTails` based on `Mode`. `Coins` is a fixed count (default
    /// 1), or the keyword "untilTails" for a geometric flip (repeat until the
    /// first tails; each heads before that fires OnHeads once, same as
    /// PerHeads - see Misty). If `Target` is set, it's resolved ONCE up front
    /// - BEFORE any coin is flipped - by ResolveSingleTarget, which (when
    /// this effect also carries an "id") already records it in
    /// ResolutionContext.Results for nested effects to reference via
    /// {"ref": id, "of": "target"} instead of re-resolving (and potentially
    /// re-prompting) each time. Resolving the pinned target BEFORE any RNG
    /// draw is what makes pausing here safe: if it needs a choice, NO coins
    /// have been flipped yet, so resuming and re-running this whole primitive
    /// from scratch is exactly equivalent to having had the answer from the
    /// start (see RulesEngine.RunEffectsFrame's resume-equivalence note).
    ///   "all"  - every coin must be heads to trigger OnHeads
    ///   "any"  - at least one heads triggers OnHeads (default; also correct
    ///            for the common single-coin "flip a coin, if heads..." case)
    /// `PerHeads` takes precedence over Mode/OnHeads/OnTails when present.
    /// Nested onHeads/onTails/perHeads effects cannot themselves pause - see
    /// RunEffects's NotSupportedException for that documented limitation.
    /// </summary>
    public static EffectResult FlipCoins(ResolutionContext ctx, EffectData effect)
    {
        string? pinnedInstanceId = null;
        if (effect.Target != null)
        {
            // Pinning a target is a selection, not an effect on it: nested effects that act on it resolve it again through {ref} and are guarded then.
            var resolution = ResolveSingleTarget(ctx, effect.Target, "self", effect.Id, guarded: false);
            if (resolution.IsPaused) return EffectResult.Pause(resolution.PendingChoice!);
            pinnedInstanceId = resolution.Instance?.InstanceId;
        }

        if (effect.Coins?.IsKeyword("untilTails") == true)
        {
            // Every coin is flipped (and reported) BEFORE any effect they cause runs, as with a fixed number of coins: the log reads flips, then consequences.
            // Never more than MaxCoinFlips: a coin that cannot come up tails (headsChance 1, or a very long streak) must not keep this loop from ending.
            var flips = new List<bool>();
            while (flips.Count < MaxCoinFlips)
            {
                bool isHeads = FlipOne(ctx, first: flips.Count == 0);
                flips.Add(isHeads);
                if (!isHeads) break;
            }
            int heads = flips.Count(f => f); // the tails that ended the flip, if any, is the only coin that is not heads
            ctx.Events.Emit(new CoinsFlipped(PlayerId: ctx.ActingPlayerId, Coins: flips.Count, Heads: heads, Results: flips, UntilTails: true, SourceInstanceId: ctx.SourceInstanceId));
            for (int i = 0; i < heads; i++) RunEffects(ctx, effect.PerHeads ?? effect.OnHeads);
            RunEffects(ctx, effect.OnTails);
            return FlipResult(pinnedInstanceId, heads, heads > 0);
        }

        int coinCount = Math.Clamp(IntOf(ctx, effect.Coins, 1) + ExtraCoins(ctx), 0, MaxCoinFlips); // a count read from an earlier result is capped too
        List<bool> results;
        if (ctx.Outcome.PendingCoins is { } kept)
        {
            // Re-entered with the answer to "flip again?": the coins were flipped (and reported) the first time, and what the answer changes is only whether they stand.
            results = kept;
            ctx.Outcome.PendingCoins = null;
            if (ctx.Choice.InstanceIds?.FirstOrDefault() == RulesEngine.ConfirmYes && FindReroll(ctx) is { } found)
            {
                var (holder, ability) = found;
                holder.AbilitiesUsedThisTurn.Add(RerollKey);
                ctx.State.Player(ctx.ActingPlayerId).RerollAbilitiesUsedThisTurn.Add(ability);
                ctx.Events.Emit(new CoinsRerolled(PlayerId: ctx.ActingPlayerId, HolderInstanceId: holder.InstanceId));
                results = FlipAll(ctx, coinCount);
                ctx.Events.Emit(new CoinsFlipped(PlayerId: ctx.ActingPlayerId, Coins: coinCount, Heads: results.Count(r => r), Results: results, SourceInstanceId: ctx.SourceInstanceId));
            }
        }
        else
        {
            results = FlipAll(ctx, coinCount);
            ctx.Events.Emit(new CoinsFlipped(PlayerId: ctx.ActingPlayerId, Coins: coinCount, Heads: results.Count(r => r), Results: results, SourceInstanceId: ctx.SourceInstanceId));
            // "...you may ignore the results and flip again": asked once the coins are down, only where the question can wait for an answer (not inside a nested list, not when this
            // flip pinned a target - that answer would be for a different question), and only when a holder who has not used theirs this turn is there to flip again.
            if (coinCount > 0 && effect.Target == null && !ctx.Engine.InNestedEffects && FindReroll(ctx) is { } offered)
            {
                ctx.Outcome.PendingCoins = results;
                return EffectResult.Pause(new PendingChoice
                {
                    ContextId = ctx.Engine.NextChoiceContextId(),
                    PlayerId = ctx.ActingPlayerId,
                    Kind = RulesEngine.ConfirmKind,
                    Options = new[] { RulesEngine.ConfirmYes, RulesEngine.ConfirmNo },
                    Prompt = "Ignore these results and flip again?",
                    PromptMessage = ChoicePrompt.Of("prompt.reroll"),
                    // A Tool that flips again has no Ability to use on the table: that stays a plain question.
                    AbilityOffer = OwnAbility(ctx, offered.Holder, offered.Ability) ? new(offered.Holder.InstanceId, offered.Ability, results) : null,
                });
            }
        }
        int headsCount = results.Count(r => r);

        if (effect.PerHeads != null)
        {
            for (int i = 0; i < headsCount; i++) RunEffects(ctx, effect.PerHeads);
            return FlipResult(pinnedInstanceId, headsCount, headsCount > 0);
        }

        bool triggered = effect.Mode == FlipMode.All ? headsCount == coinCount : headsCount > 0; // "any"/default
        RunEffects(ctx, triggered ? effect.OnHeads : effect.OnTails);
        return FlipResult(pinnedInstanceId, headsCount, triggered);
    }

    /// <summary>
    /// "Choose 1: ① ... ② ..." (Eevee Bag): the acting player picks one of the options whose `condition` holds. One option on offer is taken without asking; none does nothing. The option is only
    /// RECORDED here (<see cref="AttackOutcome.ChosenOption"/>): its effects run as soon as this list is over (EffectRuntime), in a frame of their own, which is why an option may ask the player
    /// to choose without this being a pause inside a pause. The question is raised before anything changes, so re-entering with the answer is equivalent to never having paused.
    /// </summary>
    public static EffectResult Choose(ResolutionContext ctx, EffectData effect)
    {
        var options = effect.Options!;
        var offered = Enumerable.Range(0, options.Count).Where(i => options[i].Condition is not { Count: > 0 } c || EvaluateConditions(ctx, c)).ToList();
        if (offered.Count == 0) return EffectResult.None;

        int? picked = null;
        bool asked = false;
        if (offered.Count == 1) picked = offered[0];
        else
        {
            var given = ctx.ChoiceConsumed.Value ? ChoiceData.Empty : ctx.Choice;
            if (given.InstanceIds is { Count: 1 } answer && offered.Where(i => options[i].Id == answer[0]).Select(i => (int?)i).FirstOrDefault() is { } index)
            {
                ctx.ChoiceConsumed.Value = true;
                picked = index; asked = true;
            }
        }
        if (picked == null)
            return EffectResult.Pause(new PendingChoice
            {
                ContextId = ctx.Engine.NextChoiceContextId(),
                PlayerId = ctx.ActingPlayerId,
                Kind = "mode",
                Options = offered.Select(i => options[i].Id).ToList(),
                OptionLabels = offered.Select(i => options[i].Label?.English is { Length: > 0 } label ? label : options[i].Id).ToList(),
                LocalizedOptionLabels = offered.Select(i => options[i].Label is { } label && label.English.Length > 0 ? label : LocalizedText.FromPlainString(options[i].Id)).ToList(),
                MinCount = 1, MaxCount = 1,
                Prompt = "Choose 1",
                PromptMessage = ChoicePrompt.Of("prompt.mode"),
                Visibility = "public",
            });

        ctx.Events.Emit(new ModeChosen(PlayerId: ctx.ActingPlayerId, SourceInstanceId: ctx.SourceInstanceId, OptionId: options[picked.Value].Id, Asked: asked));
        ctx.Outcome.ChosenOption = picked;
        return EffectResult.None;
    }

    private const string RerollKey = "coinReroll";

    private static bool OwnAbility(ResolutionContext ctx, CardInstance holder, string ability) =>
        ctx.CardDB.Get(holder.DefinitionKey).InPlayPokemon?.Abilities?.Any(a => a.Id == ability) == true;

    /// <summary>The coins an attack flips on top of its own: the `CoinModifier`s of the acting player's Pokemon that name the attack being used (Raboot's Jumping Coach).</summary>
    private static int ExtraCoins(ResolutionContext ctx)
    {
        if (ctx.Origin != EffectOrigin.Attack || ctx.CurrentAttackId == null) return 0;
        var attacker = ctx.State.Player(ctx.ActingPlayerId).FindInstance(ctx.SourceInstanceId);
        var attack = attacker == null ? null : AttackDamage.CurrentAttack(ctx, attacker);
        if (attack == null) return 0;
        int extra = 0;
        foreach (var (_, mod) in Modifiers.PassiveSources(ctx, ModifierChannel.CoinCount, (h, _) => h.OwnerId == ctx.ActingPlayerId))
            if (string.Equals(mod.Attack, attack.Name.English, StringComparison.OrdinalIgnoreCase)) extra += (int)(mod.Amount?.Number ?? 0);
        return extra;
    }

    private static List<bool> FlipAll(ResolutionContext ctx, int count)
    {
        var results = new List<bool>(count);
        for (int i = 0; i < count; i++) results.Add(FlipOne(ctx, first: i == 0));
        return results;
    }

    /// <summary>One coin. The first coin of a flip is heads without being drawn when the acting player has "the next coin flip this turn" forced (Will); that is used up by it.</summary>
    private static bool FlipOne(ResolutionContext ctx, bool first)
    {
        var player = ctx.State.Player(ctx.ActingPlayerId);
        if (first && player.NextCoinHeadsTurn == ctx.State.TurnNumber)
        {
            player.NextCoinHeadsTurn = null;
            return true;
        }
        return ctx.Rng.Chance(ctx.Engine.CoinHeadsChance);
    }

    /// <summary>"The next coin flip this turn has its first coin definitely heads" (Will): for an attack, an Ability or a Trainer effect alike - any FlipCoins by this player.</summary>
    public static EffectResult ForceNextCoin(ResolutionContext ctx, EffectData effect)
    {
        ctx.State.Player(ctx.ActingPlayerId).NextCoinHeadsTurn = ctx.State.TurnNumber;
        ctx.Events.Emit(new NextCoinForced(PlayerId: ctx.ActingPlayerId));
        return EffectResult.None;
    }

    /// <summary>
    /// The Pokemon whose standing CoinReroll lets the acting player flip these coins again, and the id of the Ability it is: the acting player's own, not yet used this turn, whose `source`
    /// says where the coins come from (an attack - and then of a Pokemon of the type it names - or a Trainer card). "You can't use more than 1 Luxury Coin Ability each turn": once the
    /// player has used an Ability of that id this turn, no other copy of it offers a re-flip either (two Gholdengo give one re-flip a turn, not two).
    /// </summary>
    private static (CardInstance Holder, string Ability)? FindReroll(ResolutionContext ctx)
    {
        var origin = ctx.Origin;
        if (origin is not (EffectOrigin.Attack or EffectOrigin.Trainer)) return null;
        var player = ctx.State.Player(ctx.ActingPlayerId);
        var attacker = origin == EffectOrigin.Attack ? player.FindInstance(ctx.SourceInstanceId) : null;
        foreach (var (holder, effect) in Modifiers.PassiveSources(ctx, ModifierChannel.CoinReroll, (h, _) => h.OwnerId == ctx.ActingPlayerId))
        {
            if (holder.AbilitiesUsedThisTurn.Contains(RerollKey)) continue;
            // The Ability the effect belongs to (a Tool has none: its own card stands in for it).
            string ability = ctx.CardDB.Get(holder.DefinitionKey).InPlayPokemon?.Abilities?.FirstOrDefault(a => a.Effects.Any(e => ReferenceEquals(e, effect)))?.Id
                ?? holder.AttachedTools.Select(t => t.DefinitionKey).FirstOrDefault(k => ctx.CardDB.Has(k) && ctx.CardDB.Get(k).Trainer?.Effects.Any(e => ReferenceEquals(e, effect)) == true)
                ?? RerollKey;
            if (player.RerollAbilitiesUsedThisTurn.Contains(ability)) continue;
            if (effect.Source != (origin == EffectOrigin.Attack ? "attack" : "trainer")) continue;
            if (origin == EffectOrigin.Attack && effect.EnergyTypes is { Count: > 0 } types)
            {
                var own = attacker == null ? null : ctx.CardDB.Get(attacker.DefinitionKey).InPlayPokemon?.Types;
                if (own == null || !own.Any(t => types.Any(x => string.Equals(x.ToString(), t, StringComparison.OrdinalIgnoreCase)))) continue;
            }
            return (holder, ability);
        }
        return null;
    }

    /// <summary>
    /// A FlipCoins always reports how many heads it flipped as its Count (and the pinned target, if any), so a later effect can use it:
    /// `{"ref": "flips", "of": "count"}` as an `amount` ("for each heads, discard...") or in a `coins` count. Branches are optional - a flip with no
    /// `onHeads`/`onTails` is just the randomizer, and what the heads MEAN is whatever reads its count.
    /// </summary>
    private static EffectResult FlipResult(string? pinnedInstanceId, int heads, bool triggered) =>
        new() { TargetInstanceId = pinnedInstanceId, Count = heads, Triggered = triggered };

    /// <summary>
    /// Moves a Pokemon to the bench and promotes a replacement. `Chooser`
    /// ("controller" | "opponent", default "controller") is resolved relative
    /// to the ACTING player: "controller" = the acting player picks;
    /// "opponent" = the acting player's opponent picks (e.g. Sabrina).
    /// The replacement is now an ordinary selection - "exactly 1 of the target player's Bench, chosen by
    /// `Chooser`" - so it pauses exactly when a real decision exists (2+ bench Pokemon and no answer yet),
    /// uniformly for either chooser, and honours an already-supplied answer first: a resumed ChoiceResponse
    /// after this exact pause must win, or an opponent-chooser pause (Sabrina) would pause forever.
    /// </summary>
    public static EffectResult Switch(ResolutionContext ctx, EffectData effect)
    {
        var targetPlayer = ResolvePlayerTarget(ctx, effect.Target, "self");
        // When no switch happens, a later "if you do" must read false (Sandy Shocks, Braixen, Koraidon ex): DidNothing, not None.
        if (targetPlayer.Active == null || targetPlayer.Bench.Count == 0) return EffectResult.DidNothing; // nothing to switch, or no valid replacement
        if (Shield(ctx, targetPlayer.Active)) return EffectResult.DidNothing; // Switch resolves a SIDE, not a Pokemon, so it applies the effect guard itself

        // The replacement is "1 of the Bench, chosen by `chooser`" unless the card says which Benched Pokemon may come up (Cyrus: one that has damage on it): then its own
        // `destination` query is the replacement selection, authored like any other target.
        TargetSpec spec = effect.Destination?.Spec is QueryTarget authored ? authored : TargetSpecs.BenchChoice(
            owner: targetPlayer.PlayerId == ctx.ActingPlayerId ? "self" : "opponent",
            chooser: effect.Chooser == Chooser.Opponent ? SelectionModes.Opponent : SelectionModes.Controller,
            prompt: "Choose your new Active Pokemon", promptMessage: ChoicePrompt.Of("prompt.switch-active"));
        var resolution = ResolveSpec(ctx, spec, effect.Id);
        if (resolution.IsPaused) return EffectResult.Pause(resolution.Pending!);

        var chosen = PokemonOf(ctx, resolution.Targets).FirstOrDefault();
        if (chosen == null) return EffectResult.DidNothing;
        string benched = targetPlayer.Active.InstanceId;
        int ended = ctx.Engine.SwitchActive(targetPlayer.PlayerId, chosen.InstanceId);
        ctx.Events.Emit(new ActiveSwitched(PlayerId: targetPlayer.PlayerId, InstanceId: chosen.InstanceId, BenchedInstanceId: benched));
        if (ended > 0) ctx.Events.Emit(new EffectsEnded(PlayerId: targetPlayer.PlayerId, InstanceId: benched, Count: ended));
        return EffectResult.ForTarget(chosen.InstanceId);
    }
}
