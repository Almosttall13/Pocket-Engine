using PocketEngine.Actions;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Effects.EffectToolkit;

namespace PocketEngine.Effects;

/// <summary>
/// Primitives about what a player may SEE or do with a whole zone: showing a hand, looking at the top of a deck (and sorting what is seen), shuffling a hand into the deck.
/// None of them asks a player anything, so none can pause; what they reveal travels in an event whose `audience` is the player who looked (see EventRedaction), never in state.
/// </summary>
internal static class InformationEffects
{
    internal static List<Dictionary<string, string>> Describe(IEnumerable<CardInstance> cards) =>
        cards.Select(c => new Dictionary<string, string> { ["instanceId"] = c.InstanceId, ["definitionKey"] = c.DefinitionKey }).ToList();

    /// <summary>
    /// "Your opponent reveals their hand." `target` names whose hand ("allOpponent" by default); it is shown to the player the effect belongs to. Nothing moves.
    /// `filter` (the keys Search reads) shows only the matching cards ("reveal all Sweet Honey in your hand"); `public: true` shows them to both players (`CardsRevealed`)
    /// instead of only the acting player (`HandRevealed`). Count produced: how many cards were shown.
    /// </summary>
    public static EffectResult RevealHand(ResolutionContext ctx, EffectData effect)
    {
        var owner = ResolvePlayerTarget(ctx, effect.Target, effect.Public == true ? "self" : "allOpponent");
        var shown = owner.Hand.Where(c => CardEffects.MatchesFilter(ctx.CardDB.Get(c.DefinitionKey), effect.Filter)).ToList();
        // "look at a random card from your opponent's hand" (Team Rocket's Kecleon): that many of them, picked at random.
        bool some = effect.Count is not null;
        if (effect.Count is { } n && n < shown.Count) shown = ctx.Rng.Shuffle(shown).Take(n).ToList();
        if (effect.Public == true) ctx.Events.Emit(CardsRevealed.Of(owner.PlayerId, Describe(shown)));
        else if (some) ctx.Events.Emit(HandRevealed.Some(owner.PlayerId, ctx.ActingPlayerId, Describe(shown)));
        else ctx.Events.Emit(HandRevealed.Of(owner.PlayerId, ctx.ActingPlayerId, Describe(shown)));
        return EffectResult.ForCount(shown.Count);
    }

    /// <summary>
    /// Shows the cards of a deck that match `filter` (the keys Search reads) to BOTH players ("your opponent reveals all of the Supporter cards in their deck", Looker). Only
    /// which cards are in the deck is shown, never their order, and the deck is not shuffled or changed. Always public.
    /// With `count` it is the TOP `count` cards that are shown, in order (all of them when the deck holds fewer); `filter` then picks among those. `remainder: "shuffle"` shuffles the deck
    /// afterwards ("Shuffle the revealed cards back into your deck", Golurk, Team Rocket's Wobbuffet). Produced: the cards shown (Targets) and how many (Count), so a damage bonus can count the ones it is about.
    /// </summary>
    public static EffectResult RevealDeck(ResolutionContext ctx, EffectData effect)
    {
        var owner = ResolvePlayerTarget(ctx, effect.Target, "allOpponent");
        var seen = effect.Count is { } top ? owner.Deck.Take(top) : owner.Deck.OrderBy(c => c.InstanceId, StringComparer.Ordinal); // the whole deck is sorted: its order stays hidden
        var shown = seen.Where(c => CardEffects.MatchesFilter(ctx.CardDB.Get(c.DefinitionKey), effect.Filter)).ToList();
        ctx.Events.Emit(DeckRevealed.Of(owner.PlayerId, Describe(shown)));
        if (effect.Id != null)
            ctx.Results[effect.Id] = new ResolvedResult
            {
                Targets = new SelectedTargets(shown.Select(c => new Candidate(CandidateIds.Card(c.InstanceId))).ToList()),
                Origin = new ResultOrigin("card", new[] { Zones.Deck }, owner.PlayerId == ctx.ActingPlayerId ? "self" : "opponent", ctx.ActingPlayerId),
            };
        if (effect.Remainder == DeckRemainder.Shuffle && owner.Deck.Count > 0)
        {
            owner.Deck = ctx.Rng.Shuffle(owner.Deck);
            ctx.Events.Emit(new DeckShuffled(PlayerId: owner.PlayerId));
        }
        return EffectResult.ForCount(shown.Count);
    }

    /// <summary>
    /// Looks at the top `count` cards of a deck (the controller's own by default; "allOpponent" for the other). With a `filter` (the same keys Search reads) and a
    /// `destination` of "hand", the matching cards among those looked at go to the hand ("If that card is a Psychic Pokemon, put it into your hand"); `remainder: "bottom"`
    /// puts the others on the bottom of the deck in the order they were seen, `remainder: "shuffle"` shuffles the deck once the matches have left it ("Shuffle the other cards back into your deck",
    /// Traveling Merchant), otherwise they stay where they were. Without a filter it only looks.
    /// A deck with fewer cards than `count` is looked at in full; an empty deck is a no-op. Count produced: how many cards went to the hand.
    /// </summary>
    public static EffectResult LookAtDeck(ResolutionContext ctx, EffectData effect)
    {
        var owner = ResolvePlayerTarget(ctx, effect.Target, "self");
        int n = Math.Min(Math.Max(0, effect.Count ?? 1), owner.Deck.Count);
        var seen = owner.Deck.Take(n).ToList();
        int toHand = 0, toBottom = 0; bool shuffle = false;
        if (effect.Take is { } take)
        {
            // "Look at the top 3 cards of your deck and put 1 of them into your hand. Shuffle the other cards back into your deck": the player picks, so this can pause - before any event.
            var mustTake = Math.Min(Math.Min(take, seen.Count), owner.HandRoom(ctx.Engine.HandLimit)); // only as many as fit in the hand (hand limit)
            List<string> chosen;
            var offered = ctx.ChoiceConsumed.Value ? ChoiceData.Empty : ctx.Choice;
            if (mustTake == seen.Count) chosen = seen.Select(c => c.InstanceId).ToList(); // nothing to decide
            else if (mustTake == 0) chosen = new List<string>(); // no room: nothing is taken, the rest of the effect still happens
            else if (offered.InstanceIds is { } supplied && supplied.Count == mustTake && supplied.Distinct().Count() == mustTake && supplied.All(id => seen.Any(c => c.InstanceId == id)))
            {
                ctx.ChoiceConsumed.Value = true;
                chosen = supplied.ToList();
            }
            else return EffectResult.Pause(LegacyDeckChoice(ctx, "instance", seen.Select(c => c.InstanceId).ToList(), mustTake, mustTake, $"Choose {mustTake} of the top {seen.Count} cards to put into your hand",
                ChoicePrompt.Of("prompt.top-cards", PromptArg.Number("count", mustTake), PromptArg.Number("seen", seen.Count))));
            var taken = seen.Where(c => chosen.Contains(c.InstanceId)).ToList();
            var rest = seen.Where(c => !chosen.Contains(c.InstanceId)).ToList();
            foreach (var c in seen) owner.Deck.Remove(c);
            owner.AddToHand(taken, ctx.Engine.HandLimit);
            if (effect.Remainder == DeckRemainder.Bottom) { owner.Deck.AddRange(rest); toBottom = rest.Count; }
            else owner.Deck.InsertRange(0, rest);
            ctx.Events.Emit(DeckLooked.Of(owner.PlayerId, ctx.ActingPlayerId, Describe(seen), taken.Count, toBottom));
            if (effect.Remainder == DeckRemainder.Shuffle && rest.Count > 0) { owner.Deck = ctx.Rng.Shuffle(owner.Deck); ctx.Events.Emit(new DeckShuffled(PlayerId: owner.PlayerId)); }
            return EffectResult.ForCount(taken.Count);
        }
        if (effect.Filter is { Count: > 0 } filter && seen.Count > 0)
        {
            var predicates = TargetSpecs.DeckFilters(filter);
            bool Matches(CardInstance c) => predicates.All(p => Predicates.Evaluate(ctx.Registries, p, new PredicateSubject(c, ctx.CardDB.Get(c.DefinitionKey)), ctx: ctx));
            var matched = seen.Where(Matches).Take(owner.HandRoom(ctx.Engine.HandLimit)).ToList(); // only as many as fit in the hand; a match that does not fit is treated as one that did not match
            var others = seen.Where(c => !matched.Contains(c)).ToList();
            foreach (var c in seen) owner.Deck.Remove(c);
            owner.AddToHand(matched, ctx.Engine.HandLimit);
            toHand = matched.Count;
            if (effect.Remainder == DeckRemainder.Bottom) { owner.Deck.AddRange(others); toBottom = others.Count; }
            else owner.Deck.InsertRange(0, others);
            shuffle = effect.Remainder == DeckRemainder.Shuffle && others.Count > 0;
        }
        ctx.Events.Emit(DeckLooked.Of(owner.PlayerId, ctx.ActingPlayerId, Describe(seen), toHand, toBottom));
        if (shuffle) { owner.Deck = ctx.Rng.Shuffle(owner.Deck); ctx.Events.Emit(new DeckShuffled(PlayerId: owner.PlayerId)); }
        return EffectResult.ForCount(toHand);
    }

    /// <summary>Shuffles a deck in place ("Then, you may shuffle your deck", Rotom Dex; the "may" is a `Choose` whose other option does nothing). The controller's own by default. Count produced: how many cards the deck holds.</summary>
    public static EffectResult ShuffleDeck(ResolutionContext ctx, EffectData effect)
    {
        var owner = ResolvePlayerTarget(ctx, effect.Target, "self");
        owner.Deck = ctx.Rng.Shuffle(owner.Deck);
        ctx.Events.Emit(new DeckShuffled(PlayerId: owner.PlayerId));
        return EffectResult.ForCount(owner.Deck.Count);
    }

    /// <summary>Puts a player's whole hand into their deck and shuffles it ("Your opponent shuffles their hand into their deck"). Count produced: how many cards were in the hand.</summary>
    public static EffectResult ShuffleHandIntoDeck(ResolutionContext ctx, EffectData effect)
    {
        var owner = ResolvePlayerTarget(ctx, effect.Target, "self");
        int count = owner.Hand.Count;
        var rentals = owner.Hand.Where(c => CardEffects.RentalGoesToDiscardInstead(ctx, owner, c)).ToList();
        if (rentals.Count > 0)
        {
            owner.Discard.AddRange(rentals);
            foreach (var r in rentals) owner.Hand.Remove(r);
            ctx.Events.Emit(new CardsDiscarded(owner.PlayerId, rentals.Count)); // (the event below counts only the cards that went into the deck)
        }
        owner.Deck.AddRange(owner.Hand);
        owner.Hand.Clear();
        owner.Deck = ctx.Rng.Shuffle(owner.Deck);
        ctx.Events.Emit(new HandShuffledIntoDeck(PlayerId: owner.PlayerId, Count: count - rentals.Count));
        ctx.Events.Emit(new DeckShuffled(PlayerId: owner.PlayerId));
        return EffectResult.ForCount(count);
    }
}
