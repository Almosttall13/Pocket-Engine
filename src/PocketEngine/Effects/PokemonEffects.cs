using PocketEngine.Actions;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Effects.EffectToolkit;

namespace PocketEngine.Effects;

/// <summary>Primitives that rearrange Pokemon and what they are made of: sending one back to a hand or deck, devolving it, moving damage between Pokemon, putting one onto a Bench from a discard pile.</summary>
internal static class PokemonEffects
{
    /// <summary>
    /// Takes the targeted Pokemon off the board and puts its cards into its owner's hand (`destination: "hand"`) or shuffles them into its owner's deck (`"deck"`) - Koga,
    /// Budding Expeditioner, Aerodactyl's Primal Wingbeat. Not a knockout: no point is scored. What it was holding is not returned with it (see IEffectHost.ReturnPokemonFromBoard).
    /// The target is chosen/resolved first and nothing changes before that, so it follows the pause contract. An opponent's Pokemon is an attack's effect target like any other:
    /// EffectPrevention protects it.
    /// </summary>
    public static EffectResult ReturnPokemon(ResolutionContext ctx, EffectData effect)
    {
        var resolution = ResolveSingleTarget(ctx, effect.Target, "self", effect.Id);
        if (resolution.IsPaused) return EffectResult.Pause(resolution.PendingChoice!);
        var pokemon = resolution.Instance;
        if (pokemon == null) return EffectResult.None;
        // A hand with no room for the whole stack refuses the bounce: the Pokemon stays where it is (hand limit).
        if (!ctx.Engine.ReturnPokemonFromBoard(pokemon.OwnerId, pokemon.InstanceId, toDeck: effect.Destination?.Keyword == "deck")) return EffectResult.None;
        return EffectResult.ForTarget(pokemon.InstanceId);
    }

    /// <summary>
    /// "Your opponent's Active Pokemon is Knocked Out" (Bewear's Superpowered Hug, Raging Bolt's Baneful Boom). A real Knock Out - the Pokemon goes to the discard pile with its cards, the
    /// opponent scores what the card is worth (2 for an ex), a Reaction to the Knock Out answers, and the owner promotes a replacement - but it is not damage: Survive-style Reactions
    /// ("if this Pokemon would be Knocked Out by damage from an attack") and "Damaged" Reactions do not run, and no damage is recorded. The target is chosen/resolved first, so a Pokemon an
    /// EffectPrevention shields is untouched, exactly like any other effect on an opposing Pokemon. Default target: the opponent's Active Pokemon.
    /// </summary>
    public static EffectResult KnockOut(ResolutionContext ctx, EffectData effect)
    {
        var resolution = ResolveSingleTarget(ctx, effect.Target, "activeOpponent", effect.Id);
        if (resolution.IsPaused) return EffectResult.Pause(resolution.PendingChoice!);
        var pokemon = resolution.Instance;
        if (pokemon == null) return EffectResult.None;
        ctx.Engine.RemovePokemonFromBoard(pokemon.OwnerId, pokemon.InstanceId, awardPointToOpponent: true);
        return EffectResult.ForTarget(pokemon.InstanceId);
    }

    /// <summary>
    /// "Your opponent's Active Pokemon's remaining HP is now 10" (Xatu), "Halve your opponent's Active Pokemon's remaining HP" (Bidoof): the Pokemon is left with `amount` HP. It is an effect, not
    /// damage: no Weakness, no modifier and no Reaction to damage has a say, while an EffectPrevention shields the Pokemon as from any other effect. It never gives HP back: a Pokemon that has
    /// `amount` or less keeps what it has. Left with 0 it is Knocked Out. Default target: the opponent's Active Pokemon. Produces the Pokemon and the HP it lost.
    /// </summary>
    public static EffectResult SetRemainingHp(ResolutionContext ctx, EffectData effect)
    {
        var resolution = ResolveSingleTarget(ctx, effect.Target, "activeOpponent", effect.Id);
        if (resolution.IsPaused) return EffectResult.Pause(resolution.PendingChoice!);
        var pokemon = resolution.Instance;
        if (pokemon == null) return EffectResult.None;
        int before = Modifiers.RemainingHp(ctx, pokemon), after = Math.Max(0, IntOf(ctx, effect.Amount));
        if (after >= before) return EffectResult.ForTarget(pokemon.InstanceId, 0);
        pokemon.Damage += before - after;
        ctx.Events.Emit(new RemainingHpChanged(PlayerId: pokemon.OwnerId, InstanceId: pokemon.InstanceId, HpBefore: before, HpAfter: after));
        ctx.Engine.RecheckKnockout(pokemon.OwnerId, pokemon.InstanceId);
        return EffectResult.ForTarget(pokemon.InstanceId, before - after);
    }

    /// <summary>
    /// Playable only if some Pokemon the card could return fits in the hand whole (hand limit, ruling 2026-11-03: Koga is playable at 9 cards in hand but not at 10, because playing it frees its own
    /// slot for the two cards of a Muk). The room counts the slot the played card leaves, when it is played from the hand. A return to the DECK needs no room; a target that is not a plain query has no opinion
    /// (the execution still refuses a bounce that does not fit, so nothing is lost).
    /// </summary>
    public static bool ReturnPokemonCanResolve(ResolutionContext ctx, EffectData effect)
    {
        if (ctx.Engine.HandLimit is null || effect.Destination?.Keyword == "deck") return true;
        if (EffectTargets.TryFor(effect.Target, "self") is not QueryTarget q) return true;
        var env = EnvOf(ctx);
        var candidates = TargetSelector.Evaluate(q.Query, env).Candidates;
        var instances = candidates.Select(c => CandidateIds.TryPokemon(c.Id, out var id) ? FindOnBoard(ctx, id) : null).Where(i => i != null).Select(i => i!).ToList();
        if (instances.Count == 0) return true; // nothing to bounce is the target's `required`, not a question of room
        return instances.Any(i =>
        {
            var owner = ctx.State.Player(i.OwnerId);
            int room = owner.HandRoom(ctx.Engine.HandLimit);
            if (owner.PlayerId == ctx.ActingPlayerId && owner.Hand.Any(c => c.InstanceId == ctx.SourceInstanceId)) room++; // the card being played leaves the hand first
            return room >= (i.Under.Count == 0 ? 1 : i.Under.Count + 1);
        });
    }

    /// <summary>
    /// "Devolve it by putting the highest Stage Evolution card on it into your opponent's hand" (Celebi's Temporal Leaves): the top card of the Pokemon's stack goes to its owner's hand and the
    /// form underneath becomes the Pokemon. Damage, Energy, Tools and Special Conditions stay; a Basic has nothing to devolve to (a no-op). If the older form has less HP than the
    /// damage the Pokemon carries, it is Knocked Out (a point for the other player), like any Pokemon whose HP drops below its damage.
    /// </summary>
    public static EffectResult Devolve(ResolutionContext ctx, EffectData effect)
    {
        var resolution = ResolveSingleTarget(ctx, effect.Target, "activeOpponent", effect.Id);
        if (resolution.IsPaused) return EffectResult.Pause(resolution.PendingChoice!);
        var pokemon = resolution.Instance;
        if (pokemon == null || pokemon.Under.Count == 0) return EffectResult.None;

        var owner = ctx.State.Player(pokemon.OwnerId);
        if (owner.HandRoom(ctx.Engine.HandLimit) < 1) return EffectResult.None; // a full hand cannot take the card: the Pokemon stays as it is (hand limit)
        var removed = CardInstance.Restore(pokemon.TopCardId, pokemon.DefinitionKey, owner.PlayerId);
        var below = pokemon.Under[^1];
        pokemon.Under.RemoveAt(pokemon.Under.Count - 1);
        pokemon.TopCardId = below.InstanceId;
        pokemon.DefinitionKey = below.DefinitionKey;
        owner.AddToHand(removed, ctx.Engine.HandLimit);
        ctx.Events.Emit(new PokemonDevolved(PlayerId: owner.PlayerId, InstanceId: pokemon.InstanceId, RemovedInstanceId: removed.InstanceId, RemovedDefinitionKey: removed.DefinitionKey, NewDefinitionKey: pokemon.DefinitionKey));
        // The form below may hold fewer Tools (Varoom under Revavroom): the last ones attached do not fit any more and go to the discard pile.
        while (pokemon.AttachedTools.Count > Math.Max(ctx.Engine.ToolsPerPokemon, ctx.CardDB.PrintedToolSlots(pokemon.DefinitionKey)))
            owner.Discard.Add(pokemon.DetachTool(pokemon.AttachedTools.Count - 1));
        ctx.Engine.RecheckAllKnockouts(); // its own HP, and that of every Pokemon the form it lost was giving HP to (Lilligant)
        return EffectResult.ForTarget(pokemon.InstanceId);
    }

    /// <summary>
    /// "Choose 1 of your Pokemon that has damage on it, and move all of its damage to this Pokemon" (Dusknoir's Shadow Void). `target` is the Pokemon the damage comes from (a chosen one,
    /// normally with a `damage > 0` filter and `isSource` negated); `destination` is the one that receives it (default "self" - the Pokemon using the ability). The damage is moved, not
    /// dealt: no weakness, no modifiers, no reaction, and it is not "damage from an attack". Receiving it can Knock the destination Out.
    /// `amount` (a plain number, Acerola: "move 40 of its damage") limits what moves: the lesser of `amount` and the damage the source holds, so a Pokemon with 30 damage moves 30 and keeps none.
    /// Without `amount` all of it moves (Dusknoir).
    /// </summary>
    public static EffectResult MoveDamage(ResolutionContext ctx, EffectData effect)
    {
        var from = ResolveSingleTarget(ctx, effect.Target, "chooseOwn", effect.Id, guarded: false);
        if (from.IsPaused) return EffectResult.Pause(from.PendingChoice!);
        var source = from.Instance;
        var to = ResolveSingleTarget(ctx, effect.Destination ?? EffectTarget.OfKeyword("self"), "self", guarded: false); // fixed (the loader refuses a chosen one), so it cannot pause
        // The backstop for a card that did not come through the loader: a second decision cannot be resumed, and dropping it would make the effect silently do nothing.
        if (to.IsPaused) throw new NotSupportedException("MoveDamage's destination needs a choice after its source was chosen: a second decision in one effect cannot be resumed (the destination must be 'self' or a ref).");
        var destination = to.Instance;
        if (source == null || destination == null || source.InstanceId == destination.InstanceId || source.Damage <= 0) return EffectResult.None;

        int moved = effect.Amount?.Number is { } limit ? Math.Min((int)limit, source.Damage) : source.Damage;
        source.Damage -= moved;
        destination.Damage += moved;
        ctx.Events.Emit(new DamageMoved(PlayerId: source.OwnerId, FromInstanceId: source.InstanceId, ToInstanceId: destination.InstanceId, Amount: moved));
        ctx.Engine.RecheckKnockout(destination.OwnerId, destination.InstanceId);
        return EffectResult.ForTarget(source.InstanceId, moved);
    }

    /// <summary>The cards in `owner`'s deck that could evolve `pokemon` right now: they name its current form in `evolvesFrom`, and pass the effect's `filter` ("a random [G] Pokemon").</summary>
    private static List<CardInstance> EvolutionsInDeck(ResolutionContext ctx, PlayerState owner, CardInstance pokemon, EffectData effect)
    {
        var formName = ctx.CardDB.Get(pokemon.DefinitionKey).Name;
        var filters = TargetSpecs.DeckFilters(effect.Filter);
        return owner.Deck.Where(card =>
        {
            var def = ctx.CardDB.Get(card.DefinitionKey);
            return def.Pokemon?.EvolvesFrom == formName
                && filters.All(f => Predicates.Evaluate(ctx.Registries, f, new PredicateSubject(card, def), ctx: ctx));
        }).ToList();
    }

    /// <summary>
    /// "Put a random card from your deck that evolves from this Pokemon onto this Pokemon to evolve it" (Porygon2, Caterpie), and the chosen-Pokemon form "Choose 1 of your [G] Pokemon in
    /// play. Put a random [G] Pokemon from your deck that evolves from that Pokemon onto that Pokemon" (Quick-Grow Extract, Wallace). `target` is the Pokemon that evolves (default
    /// "self"; a canonical query is a choice like any other); `filter` narrows the cards that may be put on it. The engine picks among the matching evolution cards at random (seeded)
    /// and shuffles the deck afterwards. This is an EFFECT evolving the Pokemon, not a player playing a card from hand: the first-turn / just-played / already-evolved timing rules and
    /// the "can't play Pokemon from your hand to evolve" denial do not apply, no `onEvolve` ability is offered (it is for cards played from the hand), and the Pokemon still counts as
    /// having evolved this turn. No matching card: nothing happens (Count 0, nothing selected). Produces the evolved Pokemon (Targets) and how many evolved (Count).
    /// </summary>
    public static EffectResult EvolveFromDeck(ResolutionContext ctx, EffectData effect)
    {
        var resolution = ResolveSingleTarget(ctx, effect.Target, "self", effect.Id);
        if (resolution.IsPaused) return EffectResult.Pause(resolution.PendingChoice!);
        var pokemon = resolution.Instance;
        if (pokemon == null) return EffectResult.ForCount(0);

        var owner = ctx.State.Player(pokemon.OwnerId);
        var candidates = EvolutionsInDeck(ctx, owner, pokemon, effect);
        if (candidates.Count == 0) return EffectResult.ForCount(0);

        var chosen = ctx.Rng.Shuffle(candidates)[0];
        owner.Deck.Remove(chosen);
        ctx.Engine.EvolveInPlace(pokemon, chosen, fromEffect: true);
        owner.Deck = ctx.Rng.Shuffle(owner.Deck);
        ctx.Events.Emit(new DeckShuffled(PlayerId: owner.PlayerId));
        return EffectResult.ForTarget(pokemon.InstanceId, 1);
    }

    /// <summary>
    /// The cards in `owner`'s hand that could be put onto `pokemon` to evolve it: ones that evolve from it, or - with `skipStage` - from a card that evolves from it (a Stage 2 for a Basic: Rare
    /// Candy). A Pokemon that evolves as another one does (Eevee ex) takes that one's evolutions too. Which Pokemon qualify is the `evolutionInHand` check's business (it also asks the ruleset's evolution timing rules).
    /// </summary>
    internal static List<CardInstance> EvolutionsInHand(ResolutionContext ctx, PlayerState owner, CardInstance pokemon, bool skipStage)
    {
        var formName = ctx.CardDB.Get(pokemon.DefinitionKey).Name;
        return owner.Hand.Where(card =>
        {
            var def = ctx.CardDB.Get(card.DefinitionKey);
            if (def.Pokemon?.EvolvesFrom is not { } from) return false;
            if (!skipStage) return Modifiers.CanEvolveFrom(ctx, pokemon, from);
            return def.Pokemon.Stage == PokemonStage.Stage2 && ctx.CardDB.FindByName(from).Any(mid => mid.Pokemon is { Stage: PokemonStage.Stage1 } m && m.EvolvesFrom == formName);
        }).ToList();
    }

    /// <summary>
    /// "Choose 1 of your Basic Pokemon in play. If you have a Stage 2 card in your hand that evolves from that Pokemon, put that card onto the Basic Pokemon to evolve it, skipping the Stage 1"
    /// (Rare Candy). `target` is the Pokemon that evolves (give it the `evolutionInHand` filter so only Pokemon that can evolve now are on offer); `skipStage` takes the card two stages up.
    /// The player decides the Pokemon, then - when different cards in the hand fit it (Froakie: Greninja and Greninja ex) - which card: a second question, one card of each kind on offer
    /// (two copies of the same card are not a choice). Like EvolveFromDeck it counts as the Pokemon having evolved this turn, but never offers an `onEvolve` ability. Count: 1 or 0.
    /// Two questions in one effect: the effect re-runs from the start when the second answer arrives, so the Pokemon picked first is kept in the frame's Results under
    /// <see cref="PickedPokemonKey"/> (saved with the pause), and the first question is not asked again. Its selection is announced once, just before the second question.
    /// </summary>
    public static EffectResult EvolveFromHand(ResolutionContext ctx, EffectData effect)
    {
        CardInstance? pokemon;
        if (ctx.Results.TryGetValue(PickedPokemonKey, out var kept) && kept.Targets?.Ids.FirstOrDefault() is { } keptId && CandidateIds.TryPokemon(keptId, out var keptRaw))
            pokemon = ctx.State.Player(ctx.ActingPlayerId).FindInstance(keptRaw);
        else
        {
            var resolution = ResolveSingleTarget(ctx, effect.Target, "self", effect.Id, deferAnnounce: true);
            if (resolution.IsPaused) return EffectResult.Pause(resolution.PendingChoice!);
            resolution.Announce?.Invoke();
            pokemon = resolution.Instance;
        }
        if (pokemon == null) { ctx.Results.Remove(PickedPokemonKey); return EffectResult.ForCount(0); }
        var owner = ctx.State.Player(pokemon.OwnerId);
        var fits = EvolutionsInHand(ctx, owner, pokemon, effect.SkipStage == true);
        // One card of each kind: the player chooses between DIFFERENT cards, never between two copies of one.
        var kinds = fits.GroupBy(c => c.DefinitionKey).Select(g => g.First()).ToList();
        CardInstance? card;
        if (kinds.Count <= 1) card = kinds.FirstOrDefault();
        else
        {
            var given = ctx.ChoiceConsumed.Value ? ChoiceData.Empty : ctx.Choice;
            if (given.InstanceIds is { Count: 1 } answer && kinds.FirstOrDefault(c => c.InstanceId == answer[0]) is { } picked)
            {
                ctx.ChoiceConsumed.Value = true;
                card = picked;
            }
            else
            {
                ctx.Results[PickedPokemonKey] = new ResolvedResult { Targets = new SelectedTargets(new[] { new Candidate(CandidateIds.Pokemon(pokemon.InstanceId)) }) };
                return EffectResult.Pause(LegacyDeckChoice(ctx, "instance", kinds.Select(c => c.InstanceId).ToList(), 1, 1, "Choose the card to evolve it into",
                    ChoicePrompt.Of("prompt.evolve-card")));
            }
        }
        ctx.Results.Remove(PickedPokemonKey);
        if (card == null || !ctx.Engine.CanEvolveNow(pokemon, owner)) return EffectResult.ForCount(0);
        owner.Hand.Remove(card);
        ctx.Engine.EvolveInPlace(pokemon, card, fromEffect: true);
        return EffectResult.ForTarget(pokemon.InstanceId, 1);
    }

    /// <summary>Where EvolveFromHand keeps the Pokemon chosen by its first question while it asks the second (never an authored effect id: those cannot start with '#').</summary>
    internal const string PickedPokemonKey = "#evolveFromHand.pokemon";

    /// <summary>Playable only if some Pokemon of yours can evolve from a card in the hand right now.</summary>
    public static bool EvolveFromHandCanResolve(ResolutionContext ctx, EffectData effect)
    {
        var me = ctx.State.Player(ctx.ActingPlayerId);
        return me.AllBoardPokemon().Any(p => EvolutionsInHand(ctx, me, p, effect.SkipStage == true).Count > 0 && ctx.Engine.CanEvolveNow(p, me));
    }

    /// <summary>Playable only if some Pokemon in play (the target's own, when it is "self") has a matching evolution card in the deck.</summary>
    public static bool EvolveFromDeckCanResolve(ResolutionContext ctx, EffectData effect)
    {
        var me = ctx.State.Player(ctx.ActingPlayerId);
        if (EffectTargets.SideOf(effect.Target, "self") == "opponent") return true; // (the loader refuses it; no opinion)
        bool isSelf = effect.Target == null || effect.Target.Keyword == "self";
        var self = isSelf ? me.OnBoard(ctx.SourceInstanceId) : null;
        if (isSelf && self == null) return true; // not known from here (a card played rather than an ability): no opinion
        var pool = self != null ? new List<CardInstance> { self } : me.AllBoardPokemon().ToList();
        return pool.Any(p => EvolutionsInDeck(ctx, me, p, effect).Count > 0);
    }

    /// <summary>Playable only if the side whose Bench receives the Pokemon has room (the candidates themselves are the target's `required`).</summary>
    public static bool PutOnBenchCanResolve(ResolutionContext ctx, EffectData effect)
    {
        var owner = EffectTargets.SideOf(effect.Target, "self") == "opponent" ? ctx.State.OpponentOf(ctx.ActingPlayerId) : ctx.State.Player(ctx.ActingPlayerId);
        return owner.Bench.Count < ctx.Engine.BenchCapacity;
    }
}
