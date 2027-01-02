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
using static PocketEngine.Effects.StandingEffects;
using static PocketEngine.Effects.FlowEffects;

namespace PocketEngine.Effects;

/// <summary>Primitives about cards outside the board: drawing, searching, discarding, arranging the deck, attaching a Tool.</summary>
internal static class CardEffects
{

    public static EffectResult Draw(ResolutionContext ctx, EffectData effect)
    {
        var player = EffectTargets.SideOf(effect.Target, "self") == "self"
            ? ctx.State.Player(ctx.ActingPlayerId)
            : ctx.State.OpponentOf(ctx.ActingPlayerId);
        int amount = effect.Per != null ? ResolveCount(ctx, effect.Per) * Math.Max(1, effect.Amount?.AsInt(1) ?? 1) : IntOf(ctx, effect.Amount); // "a card for each ..." (`per`), or a plain number
        for (int i = 0; i < amount; i++) ctx.Engine.DrawCard(player.PlayerId);
        return EffectResult.ForCount(amount);
    }

    /// <summary>The definition a `CreateCard` makes: the card of that name (the first by key when several prints share it).</summary>
    internal static CardDefinition? CreatedCardDefinition(CardDatabase db, string? name) => db.FindByName(name ?? "").OrderBy(d => d.Key, StringComparer.Ordinal).FirstOrDefault();

    private static bool HandHasRoom(ResolutionContext ctx, PlayerState player) => player.HandRoom(ctx.Engine.HandLimit) > 0;

    /// <summary>
    /// THE rule for a rental card that would go from a hand into its owner's deck (ruleset `rental.handToDeck`; team ruling 2026-11-02, tentatively "deck"): under "discard" it goes to the discard pile instead.
    /// Every effect that moves cards from a hand into a deck (ShuffleIntoDeck, ShuffleHandIntoDeck) asks here, so the next ruling is a change in one place.
    /// </summary>
    internal static bool RentalGoesToDiscardInstead(ResolutionContext ctx, PlayerState owner, CardInstance card) => ctx.Engine.RentalsLeaveHandToDiscard && owner.IsRental(card.InstanceId);

    /// <summary>"Put a Sweet Honey rental card into your hand": a card from outside the game, tagged rental. Needs room in the hand; at the limit it is not made.</summary>
    public static EffectResult CreateCard(ResolutionContext ctx, EffectData effect)
    {
        var player = ResolvePlayerTarget(ctx, effect.Target, "self");
        var def = CreatedCardDefinition(ctx.CardDB, effect.Card) ?? throw new InvalidOperationException($"CreateCard names '{effect.Card}', which is not a card in the database");
        if (!HandHasRoom(ctx, player)) return EffectResult.None;
        var card = ctx.State.NewCard(def.Key, player.PlayerId);
        (player.RentalRegister ??= new()).Add(new CardRef(card.InstanceId, card.DefinitionKey));
        player.AddToHand(card, ctx.Engine.HandLimit);
        ctx.Events.Emit(CardCreated.Of(player.PlayerId, card.InstanceId, card.DefinitionKey, (effect.Tag ?? CardTag.Rental).Wire()));
        return EffectResult.ForCount(1);
    }

    public static bool CreateCardCanResolve(ResolutionContext ctx, EffectData effect) => HandHasRoom(ctx, ResolvePlayerTarget(ctx, effect.Target, "self"));

    /// <summary>The pile a Search / SearchRandom reads: the deck, or - with `source: "discard"` - the discard pile ("put a Supporter card from your discard pile into your hand").</summary>
    private static List<CardInstance> PileOf(PlayerState player, EffectData effect) => effect.Source == "discard" ? player.Discard : player.Deck;

    private static List<CardInstance> FilterDeck(ResolutionContext ctx, PlayerState player, EffectData effect) =>
        PileOf(player, effect).Where(instance => MatchesFilter(ctx.CardDB.Get(instance.DefinitionKey), effect.Filter)).ToList();

    /// <summary>Whether a card matches an effect `filter` (no filter: everything does). A value may be a list of alternatives (see FilterConverter): the card needs to match any of them. Shared by Search, SearchRandom and RevealHand.</summary>
    internal static bool MatchesFilter(CardDefinition def, Dictionary<string, string>? filter) => FilterVocabulary.Matches(def, filter);

    private static EffectResult MoveSearchResults(ResolutionContext ctx, PlayerState player, List<string> chosenIds, string? destination, bool fromDiscard = false)
    {
        var pile = fromDiscard ? player.Discard : player.Deck;
        destination ??= "hand"; // (the loader refuses a search without one; a saved or hand-made effect must still not make the card vanish)
        var moved = new List<string>();
        foreach (var instanceId in chosenIds)
        {
            int idx = pile.FindIndex(c => c.InstanceId == instanceId);
            if (idx == -1) continue;
            var instance = pile[idx];
            if (destination == "bench")
            {
                // "Put it onto your Bench" is a Pokemon ENTERING PLAY: it needs a free spot (a full Bench leaves the card in the deck), and
                // it counts as played this turn - which is what stops it being evolved straight away (Koffing's Division).
                if (player.Bench.Count >= ctx.Engine.BenchCapacity) continue;
                pile.RemoveAt(idx);
                instance.TurnPlayed = ctx.State.TurnNumber;
                player.Bench.Add(instance);
                ctx.Events.Emit(new PokemonPlayed(PlayerId: player.PlayerId, InstanceId: instance.InstanceId, DefinitionKey: instance.DefinitionKey, FromEffect: true));
            }
            else
            {
                // The hand limit: a card that does not fit stays where it is (the cards before it in the list took the room).
                if (player.HandRoom(ctx.Engine.HandLimit) == 0) continue;
                pile.RemoveAt(idx);
                player.AddToHand(instance, ctx.Engine.HandLimit); // "hand" is the only other destination the loader allows
            }
            moved.Add(instanceId);
        }
        ctx.Events.Emit(SearchResolved.Of(player.PlayerId, moved));
        if (!fromDiscard) // taking from the discard pile is not a deck search: nothing is shuffled
        {
            player.Deck = ctx.Rng.Shuffle(player.Deck);
            ctx.Events.Emit(new DeckShuffled(PlayerId: player.PlayerId));
        }
        return EffectResult.ForCount(moved.Count);
    }

    /// <summary>
    /// Player chooses which matches to take (up to Count). Pauses when there
    /// are more matches than one and no answer has been supplied yet -
    /// unlike SearchRandom, this is a genuine player decision.
    /// </summary>
    public static EffectResult Search(ResolutionContext ctx, EffectData effect)
    {
        var player = ctx.State.Player(ctx.ActingPlayerId);
        var matches = FilterDeck(ctx, player, effect);
        int wantCount = effect.Count ?? 1;

        if (matches.Count == 0)
        {
            ctx.Events.Emit(SearchResolved.Of(player.PlayerId, new List<string>()));
            return EffectResult.ForCount(0);
        }
        // The hand limit: only as many cards as fit can be taken, so that is all the player is asked to choose; with no room nothing is taken (the rest of the search - the shuffle - still happens).
        if (effect.Destination?.Keyword != "bench")
        {
            wantCount = Math.Min(wantCount, player.HandRoom(ctx.Engine.HandLimit));
            if (wantCount == 0) return MoveSearchResults(ctx, player, new List<string>(), effect.Destination?.Keyword, effect.Source == "discard");
        }

        // Only the first decision in a chain may take the supplied answer (see SelectGuarded): an answer meant for an earlier effect - a Pokemon
        // picked for a Heal, the cards of a previous Search - must not be read here as "the cards to take".
        var offered = ctx.ChoiceConsumed.Value ? ChoiceData.Empty : ctx.Choice;
        if (offered.InstanceIds is { Count: > 0 } supplied && supplied.All(id => matches.Any(m => m.InstanceId == id)))
        {
            ctx.ChoiceConsumed.Value = true;
            return MoveSearchResults(ctx, player, supplied.Take(wantCount).ToList(), effect.Destination?.Keyword, effect.Source == "discard");
        }
        // "Choose UP TO n" may be answered with none (the choice below is raised with a minimum of 0): that is an answer - take nothing - not a missing one, which
        // would ask the same question again for ever. An answer with no picks is one that names its choice, or says "none" explicitly with an empty list.
        if (AnsweredWithNothing(offered))
        {
            ctx.ChoiceConsumed.Value = true;
            return MoveSearchResults(ctx, player, new List<string>(), effect.Destination?.Keyword, effect.Source == "discard");
        }

        if (matches.Count <= wantCount)
            return MoveSearchResults(ctx, player, matches.Select(c => c.InstanceId).ToList(), effect.Destination?.Keyword, effect.Source == "discard"); // take everything - no real decision

        // Search deliberately keeps its pre-schema semantics (auto-take when matches <= count, RNG use in
        // SearchRandom) - migrating it to a deck query changes pausing and seeded logs, which the schema
        // classes as replay-breaking (§12.4). It still raises a fully-formed PendingChoice (contextId, canonical
        // candidates, chooserOnly visibility because deck contents are hidden information).
        var pending = LegacyDeckChoice(ctx, "instance", matches.Select(c => c.InstanceId).ToList(), 0, wantCount, $"Choose up to {wantCount} card(s)",
            ChoicePrompt.Of("prompt.search", PromptArg.Number("count", wantCount)));
        return EffectResult.Pause(pending);
    }

    /// <summary>
    /// The supplied answer picks nothing at all - and is an answer: it answers a PendingChoice (it carries the choice's ContextId), or it says "none" explicitly with an empty
    /// list. <see cref="ChoiceData.Empty"/> (no answer) and an answer meant only for something else (a TargetInstanceId) are not.
    /// </summary>
    private static bool AnsweredWithNothing(ChoiceData offered) =>
        (offered.InstanceIds?.Count ?? 0) == 0 && (offered.Selected?.Count ?? 0) == 0
        && offered.TargetInstanceId == null && offered.EnergyType == null && offered.Allocations == null
        && (offered.ContextId != null || offered.InstanceIds != null || offered.Selected != null);

    /// <summary>The cards in the OPPONENT's discard pile that `filter` allows (no filter: all of them).</summary>
    private static List<CardInstance> OpponentDiscardMatches(ResolutionContext ctx, EffectData effect) =>
        ctx.State.OpponentOf(ctx.ActingPlayerId).Discard.Where(c => MatchesFilter(ctx.CardDB.Get(c.DefinitionKey), effect.Filter)).ToList();

    /// <summary>
    /// Is there a card to take? Playing the card is refused when there is not ("Thieving Machine cannot be played with no eligible Item"). The hand limit is not asked: the card being played has
    /// left the hand by the time this runs, and that is the room the taken card takes.
    /// </summary>
    public static bool TakeRandomFromOpponentDiscardCanResolve(ResolutionContext ctx, EffectData effect) => OpponentDiscardMatches(ctx, effect).Count > 0;

    /// <summary>
    /// "Put a random Item card from your opponent's discard pile into your hand" (Team Rocket's Thieving Machine): the card CHANGES OWNER. It leaves the opponent's discard pile for your hand, becomes
    /// yours (so it goes to YOUR discard pile when played or discarded, and into your deck if it is shuffled in), and both players' accounts say so: the opponent's register lists it as given away, yours as
    /// taken (see <see cref="PlayerState.TakenCards"/>). A card that was itself taken from you goes home instead: both entries are cleared. Never pauses; the pick is the game's RNG.
    /// </summary>
    public static EffectResult TakeRandomFromOpponentDiscard(ResolutionContext ctx, EffectData effect)
    {
        var taker = ctx.State.Player(ctx.ActingPlayerId);
        var from = ctx.State.OpponentOf(ctx.ActingPlayerId);
        var matches = OpponentDiscardMatches(ctx, effect);
        if (matches.Count == 0 || taker.HandRoom(ctx.Engine.HandLimit) == 0) return EffectResult.ForCount(0);
        var card = ctx.Rng.Shuffle(matches).First();
        from.Discard.Remove(card);
        card.OwnerId = taker.PlayerId;
        taker.AddToHand(card, ctx.Engine.HandLimit);

        var ref_ = new CardRef(card.InstanceId, card.DefinitionKey);
        if (from.TakenCards?.RemoveAll(t => t.InstanceId == card.InstanceId) > 0)
        {
            // It was the taker's own card to begin with (the opponent took it earlier): it is simply home again.
            taker.GivenAwayCardIds?.Remove(card.InstanceId);
            if (taker.GivenAwayCardIds is { Count: 0 }) taker.GivenAwayCardIds = null;
            if (from.TakenCards is { Count: 0 }) from.TakenCards = null;
        }
        else if (from.RentalRegister?.RemoveAll(r => r.InstanceId == card.InstanceId) > 0)
        {
            // A card the opponent made in the game (a rental) is a rental of whoever holds it now.
            if (from.RentalRegister is { Count: 0 }) from.RentalRegister = null;
            (taker.RentalRegister ??= new()).Add(ref_);
        }
        else
        {
            (from.GivenAwayCardIds ??= new()).Add(card.InstanceId);
            (taker.TakenCards ??= new()).Add(ref_);
        }
        ctx.Events.Emit(new CardTaken(taker.PlayerId, from.PlayerId, card.InstanceId, card.DefinitionKey));
        return EffectResult.ForCount(1);
    }

    /// <summary>Same as Search, but the engine picks randomly rather than the player choosing (e.g. Poke Ball) - never pauses.</summary>
    public static EffectResult SearchRandom(ResolutionContext ctx, EffectData effect)
    {
        var player = ctx.State.Player(ctx.ActingPlayerId);
        var matches = FilterDeck(ctx, player, effect);
        if (matches.Count == 0)
        {
            ctx.Events.Emit(SearchResolved.Of(player.PlayerId, new List<string>()));
            return EffectResult.ForCount(0);
        }
        var chosenIds = ctx.Rng.Shuffle(matches).Take(effect.Count ?? 1).Select(c => c.InstanceId).ToList(); // (MoveSearchResults stops at the hand limit)
        return MoveSearchResults(ctx, player, chosenIds, effect.Destination?.Keyword, effect.Source == "discard");
    }

    /// <summary>
    /// Discards cards, a Pokemon, an attached Tool, or the Stadium - the single generalized "move to a
    /// discard pile" effect, spanning every zone/entity targeting-schema.md's Candidate table defines:
    /// `card` (hand, deck, or the shared Stadium slot - see TargetSelector.CardCandidates), `pokemon`
    /// (Active/Bench - a card discarding ITSELF, e.g. a Fossil card that was in play as a Basic Pokemon -
    /// authored as `{"type": "self"}`, the same convention every other Pokemon-context effect already
    /// uses), and `tool` (a Pokemon Tool attached to a board Pokemon). Dispatch happens by the RESOLVED
    /// candidate id's own prefix (`card:`/`pokemon:`/`tool:`, targeting-schema §2) rather than the query's
    /// `entity` field, since a plain `{"type": "self"}` target has no query/entity at all - it's a direct
    /// reference - but still produces an ordinary `pokemon:<id>` candidate underneath (see ResolveSpec's
    /// SelfTarget case), so it flows through the exact same dispatch as a full query would.
    ///
    /// Always authored in canonical form (`{"type": "self"}`, `{"ref": "..."}`, or a full
    /// `{"query":...,"selection":...}`) - there is no zone-keyword shorthand here, since "which zone/entity"
    /// is exactly the thing that varies across the cards this now covers, and a shorthand would just be a
    /// second way to write the one case (hand) that used to be all there was.
    /// </summary>
    public static EffectResult Discard(ResolutionContext ctx, EffectData effect)
    {
        if (effect.Target?.Spec is not { } baseSpec)
            throw new InvalidOperationException(
                "Discard needs a canonical target (\"{\\\"type\\\":\\\"self\\\"}\", a ref, or {\"query\":...,\"selection\":...}) - see docs/targeting-schema.md §5. " +
                "Bare zone keywords like \"handOpponent\" are no longer supported now that Discard spans every zone/entity.");

        TargetSpec spec = baseSpec is QueryTarget qt && effect.Filter is { Count: > 0 }
            ? qt with { Query = qt.Query with { Filters = qt.Query.Filters.Concat(TargetSpecs.DeckFilters(effect.Filter)).ToList() } }
            : baseSpec;

        var resolution = ResolveSpec(ctx, spec, effect.Id);
        if (resolution.IsPaused) return EffectResult.Pause(resolution.Pending!);

        int total = 0;
        var affectedPlayers = new HashSet<string>();
        // `destination: "hand"` ("return all Pokemon Tools ... to their owner's hand", Elesa): the Tools go to their owner's HAND, not the discard pile. Told as ToolsReturnedToHand, not as a discard.
        bool toHand = effect.Destination?.Keyword == "hand";
        var returned = new Dictionary<string, List<string>>();
        foreach (var t in resolution.Targets!.Targets)
        {
            if (toHand)
            {
                if (ReturnTool(ctx, t.Id) is { } back) { total++; if (!returned.TryGetValue(back.Owner, out var ids)) returned[back.Owner] = ids = new(); ids.Add(back.CardId); }
                continue;
            }
            var owner =
                CandidateIds.TryCard(t.Id, out _) ? DiscardCard(ctx, t.Id) :
                CandidateIds.TryPokemon(t.Id, out _) ? DiscardPokemonSelf(ctx, t.Id) :
                CandidateIds.TryTool(t.Id, out _) ? DiscardTool(ctx, t.Id) : null;
            if (owner == null) continue;
            total++;
            affectedPlayers.Add(owner);
        }

        if (toHand)
        {
            foreach (var (playerId, ids) in returned) ctx.Events.Emit(new ToolsReturnedToHand(PlayerId: playerId, CardIds: ids));
            return EffectResult.ForCount(total);
        }
        ctx.Events.Emit(new CardsDiscarded(PlayerId: affectedPlayers.Count == 1 ? affectedPlayers.Single() : null, Count: total));
        return EffectResult.ForCount(total);
    }

    /// <summary>
    /// Detaches one Tool and puts the same card into its OWNER's hand (a Tool is always on its owner's own Pokemon). A hand with no room leaves the Tool attached (the one rule for every card that
    /// enters a hand). Returns the owner and the card, or null when nothing moved.
    /// </summary>
    private static (string Owner, string CardId)? ReturnTool(ResolutionContext ctx, string candidateId)
    {
        if (!CandidateIds.TryToolCard(candidateId, out var hostInstanceId, out var toolCardId)) return null;
        var host = FindOnBoard(ctx, hostInstanceId);
        if (host == null || host.AttachedTools.Count == 0) return null;
        int index = toolCardId == null ? 0 : host.AttachedTools.FindIndex(t => t.InstanceId == toolCardId);
        if (index < 0) return null;
        var owner = ctx.State.Player(host.OwnerId);
        if (owner.HandRoom(ctx.Engine.HandLimit) < 1) return null;
        var tool = host.DetachTool(index);
        owner.AddToHand(tool, ctx.Engine.HandLimit);
        ctx.Engine.RecheckKnockout(host.OwnerId, host.InstanceId); // a Tool that raised maximum HP is gone
        return (host.OwnerId, tool.InstanceId);
    }

    /// <summary>
    /// "Look at a random Supporter card that's not Penny from your opponent's deck and shuffle it back into their deck. Use the effect of that card as the effect of this card" (Penny), and
    /// "you may look at a random Supporter card from your opponent's hand. Use the effect of that card as the effect of this Ability" (Smeargle). `source` is "opponentDeck" (the deck is
    /// shuffled afterwards) or "opponentHand" (nothing moves). The engine picks the Supporter at random; a Supporter that itself copies one is never picked, so a copy cannot copy a copy.
    /// It only RECORDS the card (<see cref="AttackOutcome.CopiedCardKey"/>): the effects run as soon as this effect list is over (EffectRuntime), with the same player and source, and may ask
    /// that player to choose. No Supporter there: nothing happens.
    /// </summary>
    public static EffectResult CopySupporter(ResolutionContext ctx, EffectData effect)
    {
        var foe = ctx.State.OpponentOf(ctx.ActingPlayerId);
        var pile = effect.Source == "opponentHand" ? foe.Hand : foe.Deck;
        var copies = ctx.CardDB.Registries.Effects;
        var options = pile.Where(c =>
        {
            var def = ctx.CardDB.Get(c.DefinitionKey);
            return def.Trainer is { Kind: TrainerKind.Supporter } t && !t.Effects.Any(e => copies.Copies(e, CopyKind.Supporter))
                // "Your turn ends" is carried out by a played Trainer, not by an Ability that copies it: such a Supporter is not picked for an Ability.
                && (ctx.Origin == EffectOrigin.Trainer || !copies.EndsTurn(t.Effects));
        }).ToList();
        if (effect.Source != "opponentHand") foe.Deck = ctx.Rng.Shuffle(foe.Deck); // "shuffle it back into their deck": whatever was found, the deck is shuffled
        if (options.Count == 0) return EffectResult.None;
        var picked = options[ctx.Rng.IntRange(options.Count)];
        ctx.Outcome.CopiedCardKey = picked.DefinitionKey;
        ctx.Events.Emit(new SupporterCopied(PlayerId: ctx.ActingPlayerId, FromPlayerId: foe.PlayerId, DefinitionKey: picked.DefinitionKey, Zone: effect.Source == "opponentHand" ? "hand" : "deck"));
        if (effect.Source != "opponentHand") ctx.Events.Emit(new DeckShuffled(PlayerId: foe.PlayerId));
        return EffectResult.None;
    }

    /// <summary>
    /// Shuffles chosen cards into their OWNER's deck, face up: "a card from among both players' hands is chosen at random, revealed to the other player, and shuffled into its owner's deck"
    /// (Prank Spinner), "flip 3 coins; for each heads a card is chosen at random from your opponent's hand: your opponent reveals it and shuffles it into their deck" (Krookodile). `target` is
    /// the same canonical card selection `Discard` takes (hand or discard pile, either player, chosen or random); the cards go to the deck of whoever owns them. With `public: true` every card is shown to both
    /// players (the event is public: the owner knew it already); without it a card that leaves a HAND is face down and only its owner is told which (May, Area Zero).
    /// A `tool` query takes Pokemon Tools off the Pokemon they are attached to ("shuffle all Pokemon Tools from each of your opponent's Pokemon into their deck", Hoopa): they were face up, so everyone is told which. Each affected deck is shuffled once. Count produced: how many cards moved.
    /// </summary>
    public static EffectResult ShuffleIntoDeck(ResolutionContext ctx, EffectData effect)
    {
        if (effect.Target?.Spec is not { } spec) throw new InvalidOperationException("ShuffleIntoDeck needs a canonical target (see Discard)");
        var resolution = ResolveSpec(ctx, spec, effect.Id);
        if (resolution.IsPaused) return EffectResult.Pause(resolution.Pending!);

        var moved = new Dictionary<string, List<CardInstance>>(); var faceDown = new HashSet<string>(); var diverted = new Dictionary<string, int>(); // players with a card that left a hand without being shown
        foreach (var t in resolution.Targets!.Targets)
        {
            if (DetachTool(ctx, t.Id, card => ctx.State.Player(card.OwnerId).Deck.Add(card)) is { } tool)
            {
                if (!moved.TryGetValue(tool.OwnerId, out var tools)) moved[tool.OwnerId] = tools = new();
                tools.Add(tool);
                continue;
            }
            if (!CandidateIds.TryCard(t.Id, out var instanceId)) continue;
            foreach (var player in ctx.State.Players.Values)
            {
                var from = player.Hand.Any(c => c.InstanceId == instanceId) ? player.Hand : player.Discard.Any(c => c.InstanceId == instanceId) ? player.Discard : null;
                if (from == null) continue;
                var card = from.First(c => c.InstanceId == instanceId);
                from.Remove(card);
                if (ReferenceEquals(from, player.Hand) && RentalGoesToDiscardInstead(ctx, player, card)) { player.Discard.Add(card); diverted[player.PlayerId] = diverted.GetValueOrDefault(player.PlayerId) + 1; break; }
                player.Deck.Add(card);
                if (!moved.TryGetValue(player.PlayerId, out var list)) moved[player.PlayerId] = list = new();
                list.Add(card);
                if (ReferenceEquals(from, player.Hand) && effect.Public != true) faceDown.Add(player.PlayerId);
                break;
            }
        }
        // A rental that went to the discard pile instead (rental.handToDeck = "discard") is told as a discard, so the event log shows every card that left the hand.
        foreach (var (playerId, n) in diverted) ctx.Events.Emit(new CardsDiscarded(playerId, n));
        int total = 0;
        foreach (var (playerId, cards) in moved)
        {
            var owner = ctx.State.Player(playerId);
            owner.Deck = ctx.Rng.Shuffle(owner.Deck);
            total += cards.Count;
            var listed = cards.Select(c => new Dictionary<string, string> { ["instanceId"] = c.InstanceId, ["definitionKey"] = c.DefinitionKey }).ToList();
            ctx.Events.Emit(faceDown.Contains(playerId)
                ? new CardsShuffledIntoDeck(playerId, cards.Count, listed, playerId, new List<string> { "cards" })
                : new CardsShuffledIntoDeck(playerId, cards.Count, listed));
            ctx.Events.Emit(new DeckShuffled(PlayerId: playerId));
        }
        return EffectResult.ForCount(total);
    }

    /// <summary>
    /// "Choose a Pokemon in your hand and switch it with a random Pokemon in your deck" (Pokemon Communication). The player CHOOSES the hand card first (`target`, a canonical hand query, as ShuffleIntoDeck reads it);
    /// then the deck is searched, as it is NOW - the chosen card is still in the hand, so it can never be the card that comes back (another copy of it can) - for the cards matching `filter`. With none, the effect
    /// ends there: a SearchResolved with no cards is told (the client shows "There are no cards in the deck that can be a target of the effect"), the chosen card STAYS in the hand, and nothing is shuffled.
    /// Otherwise one match is drawn at random, the chosen card goes into the deck (face down: only its owner is told which, like a ShuffleIntoDeck without `public`), the drawn card goes into the hand and the deck is
    /// shuffled once. Count produced: 1 if a switch happened, 0 if not; Targets recorded: the card chosen from the hand.
    /// </summary>
    public static EffectResult SwapWithDeck(ResolutionContext ctx, EffectData effect)
    {
        if (effect.Target?.Spec is not { } spec) throw new InvalidOperationException("SwapWithDeck needs a canonical target (see Discard)");
        var resolution = ResolveSpec(ctx, spec, effect.Id);
        if (resolution.IsPaused) return EffectResult.Pause(resolution.Pending!);

        var player = ctx.State.Player(ctx.ActingPlayerId);
        var sent = resolution.Targets!.Targets.Select(t => CandidateIds.TryCard(t.Id, out var id) ? player.Hand.FirstOrDefault(c => c.InstanceId == id) : null).FirstOrDefault(c => c != null);
        if (sent == null) return EffectResult.ForCount(0);

        var matches = FilterDeck(ctx, player, effect);
        if (matches.Count == 0)
        {
            ctx.Events.Emit(SearchResolved.Of(player.PlayerId, new List<string>()));
            return EffectResult.ForCount(0);
        }
        var drawn = ctx.Rng.Shuffle(matches).First();

        player.Hand.Remove(sent);
        if (RentalGoesToDiscardInstead(ctx, player, sent)) { player.Discard.Add(sent); ctx.Events.Emit(new CardsDiscarded(player.PlayerId, 1)); }
        else
        {
            player.Deck.Add(sent);
            var listed = new List<Dictionary<string, string>> { new() { ["instanceId"] = sent.InstanceId, ["definitionKey"] = sent.DefinitionKey } };
            ctx.Events.Emit(new CardsShuffledIntoDeck(player.PlayerId, 1, listed, player.PlayerId, new List<string> { "cards" }));
        }
        // The drawn card goes into the hand and the deck is shuffled once (the room the sent card left is the room the drawn one takes).
        MoveSearchResults(ctx, player, new List<string> { drawn.InstanceId }, "hand");
        return EffectResult.ForCount(1);
    }

    /// <summary>Removes one "card"-entity candidate from wherever it actually is - a hand, a deck, or the
    /// shared Stadium slot - and moves it to its owner's discard pile. Returns the owning playerId, or null
    /// if it could no longer be found there.</summary>
    private static string? DiscardCard(ResolutionContext ctx, string candidateId)
    {
        if (!CandidateIds.TryCard(candidateId, out var instanceId)) return null;

        if (ctx.State.StadiumInPlay?.InstanceId == instanceId)
        {
            var stadium = ctx.State.StadiumInPlay;
            ctx.State.StadiumInPlay = null;
            ctx.State.Player(stadium.OwnerId).Discard.Add(CardInstance.Restore(stadium.InstanceId, stadium.DefinitionKey, stadium.OwnerId)); // the same card, now in the discard pile
            ctx.Engine.RecheckAllKnockouts(); // a Stadium that raised maximum HP (Starting Plains) is gone: whatever it was keeping alive is not
            return stadium.OwnerId;
        }

        foreach (var player in ctx.State.Players.Values)
        {
            int idx = player.Hand.FindIndex(c => c.InstanceId == instanceId);
            if (idx != -1)
            {
                var card = player.Hand[idx];
                player.Hand.RemoveAt(idx);
                player.Discard.Add(card);
                return player.PlayerId;
            }
            idx = player.Deck.FindIndex(c => c.InstanceId == instanceId);
            if (idx != -1)
            {
                var card = player.Deck[idx];
                player.Deck.RemoveAt(idx);
                player.Discard.Add(card);
                return player.PlayerId;
            }
        }
        return null;
    }

    /// <summary>A Pokemon discarding ITSELF from the board (e.g. a Fossil card leaving play) - removed from
    /// Active/Bench and moved to its owner's discard pile WITHOUT knockout consequences (no point to the
    /// opponent), but still requiring a promotion if it was Active, via the same shared path a knockout
    /// uses (RulesEngine.RemovePokemonFromBoard).</summary>
    private static string? DiscardPokemonSelf(ResolutionContext ctx, string candidateId)
    {
        if (!CandidateIds.TryPokemon(candidateId, out var instanceId)) return null;
        var owner = ctx.State.Players.Values.FirstOrDefault(p => p.Active?.InstanceId == instanceId || p.Bench.Any(c => c.InstanceId == instanceId));
        if (owner == null) return null;
        ctx.Engine.RemovePokemonFromBoard(owner.PlayerId, instanceId, awardPointToOpponent: false);
        return owner.PlayerId;
    }

    /// <summary>Removes the Tool attached to a host Pokemon (candidate id "tool:&lt;hostId&gt;/&lt;toolId&gt;") and moves
    /// it to its owner's discard pile as the same card (a Tool keeps its id while attached; it is addressed by its host in targeting).
    /// </summary>
    private static string? DiscardTool(ResolutionContext ctx, string candidateId)
    {
        if (DetachTool(ctx, candidateId, tool => ctx.State.Player(tool.OwnerId).Discard.Add(tool)) is not { } gone) return null; // the same card, now in the discard pile
        return gone.OwnerId;
    }

    /// <summary>Takes the Tool a candidate id names off its Pokemon and returns the card, once `place` (if given) has put it where it goes; null when the id names no Tool, or one that is no longer there.</summary>
    private static CardInstance? DetachTool(ResolutionContext ctx, string candidateId, Action<CardInstance>? place = null)
    {
        if (!CandidateIds.TryToolCard(candidateId, out var hostInstanceId, out var toolCardId)) return null;
        var host = FindOnBoard(ctx, hostInstanceId);
        if (host == null || host.AttachedTools.Count == 0) return null;
        int index = toolCardId == null ? 0 : host.AttachedTools.FindIndex(t => t.InstanceId == toolCardId); // the older host-only id meant the first Tool
        if (index < 0) return null;
        var tool = host.DetachTool(index);
        place?.Invoke(tool);
        ctx.Engine.RecheckKnockout(host.OwnerId, host.InstanceId); // losing a Tool that raised maximum HP can leave the Pokemon with more damage than HP
        return tool;
    }

    /// <summary>
    /// "Put a Basic Pokemon from your opponent's discard pile onto their Bench" (Pokemon Flute), "Put a random Frogadier from your deck onto your Bench" (Frogadier's Sudden Duplication). `target` is the CARD to put
    /// (a `card` query over a discard pile, deck or hand, with the owner and filters as authored). It enters play on its owner's Bench and counts as played this turn.
    /// A full Bench leaves the card in its original zone. A Trainer cannot be put on the Bench this way.
    /// </summary>
    public static EffectResult PutOnBench(ResolutionContext ctx, EffectData effect)
    {
        if (effect.Target?.Spec is not { } spec) throw new InvalidOperationException("PutOnBench needs a canonical target (a `card` query over a discard pile, deck or hand)");
        if (spec is QueryTarget { Query.Owner: "self" or "opponent", Selection.Cardinality: PlayerChoiceCardinality picks } query)
        {
            var recipient = ResolvePlayerTarget(ctx, effect.Target, "self");
            int max = Math.Min(picks.Max, ctx.Engine.BenchCapacity - recipient.Bench.Count);
            if (max <= 0 || max < picks.Min) return EffectResult.ForCount(0);
            spec = query with { Selection = query.Selection with { Cardinality = picks with { Max = max } } };
        }
        var resolution = ResolveSpec(ctx, spec, effect.Id);
        if (resolution.IsPaused) return EffectResult.Pause(resolution.Pending!);

        int placed = 0;
        foreach (var t in resolution.Targets!.Targets)
        {
            if (!CandidateIds.TryCard(t.Id, out var cardId)) continue;
            foreach (var owner in ctx.State.Players.Values)
            {
                var from = owner.Discard.Any(c => c.InstanceId == cardId) ? owner.Discard
                    : owner.Deck.Any(c => c.InstanceId == cardId) ? owner.Deck
                    : owner.Hand.Any(c => c.InstanceId == cardId) ? owner.Hand : null;
                if (from == null) continue;
                if (owner.Bench.Count >= ctx.Engine.BenchCapacity) break;
                var card = from.First(c => c.InstanceId == cardId);
                if (ctx.CardDB.Get(card.DefinitionKey).Pokemon == null) break;
                from.Remove(card);
                card.TurnPlayed = ctx.State.TurnNumber;
                owner.Bench.Add(card);
                ctx.Events.Emit(new PokemonPlayed(PlayerId: owner.PlayerId, InstanceId: card.InstanceId, DefinitionKey: card.DefinitionKey, FromEffect: true));
                placed++;
                break;
            }
        }
        return EffectResult.ForCount(placed);
    }

    // --- Ordering ---

    /// <summary>
    /// "Look at the top N cards of your deck and put them back in any order" (Hiker), and of the OPPONENT's deck (Morty). `target` names whose deck ("self", the default, or
    /// "allOpponent"); the player the effect belongs to always looks and always chooses. N is `count` (a plain number) or `per` (a measure: "for each of your [F] Pokemon in play, look at
    /// that many cards"), capped at the deck's size. 0 cards: nothing happens, nobody looks. 1 card: nothing to order, the player is only shown it. 2 or more: the order is chosen
    /// (the legacy `order` choice, shown to the chooser only). Whoever looked is told which cards in `DeckLooked`, sent AFTER the cards are back in their final order, so what the viewer
    /// remembers of that deck is its real top; the deck's owner (when it is the opponent's) gets the same event with the cards redacted - they know their deck was looked at, and
    /// nothing else (EventRedaction). The deck is not shuffled.
    /// </summary>
    public static EffectResult ArrangeDeckTop(ResolutionContext ctx, EffectData effect)
    {
        var owner = ResolvePlayerTarget(ctx, effect.Target, "self");
        int wanted = effect.Per != null ? ResolveCount(ctx, effect.Per) : effect.Count ?? 1;
        int count = Math.Min(Math.Max(0, wanted), owner.Deck.Count);
        if (count == 0) return EffectResult.ForCount(0); // no cards to look at

        var top = owner.Deck.Take(count).ToList();
        var topIds = top.Select(c => c.InstanceId).ToList();
        if (count == 1)
        {
            ctx.Events.Emit(DeckLooked.Of(owner.PlayerId, ctx.ActingPlayerId, InformationEffects.Describe(top), 0, 0)); // one card: shown, with no order to choose
            return EffectResult.ForCount(1);
        }

        var offered = ctx.ChoiceConsumed.Value ? ChoiceData.Empty : ctx.Choice;
        if (offered.InstanceIds is { } order && order.Count == count && new HashSet<string>(order).SetEquals(topIds))
        {
            ctx.ChoiceConsumed.Value = true;
            ApplyDeckOrder(owner, order);
            ctx.Events.Emit(DeckLooked.Of(owner.PlayerId, ctx.ActingPlayerId, InformationEffects.Describe(owner.Deck.Take(count)), 0, 0));
            return EffectResult.ForCount(count);
        }

        var pending = LegacyDeckChoice(ctx, "order", topIds, 0, 0, owner.PlayerId == ctx.ActingPlayerId ? $"Arrange the top {count} cards of your deck" : $"Arrange the top {count} cards of your opponent's deck",
            ChoicePrompt.Of(owner.PlayerId == ctx.ActingPlayerId ? "prompt.arrange.own" : "prompt.arrange.opponent", PromptArg.Number("count", count)));
        return EffectResult.Pause(pending);
    }

    /// <summary>Re-inserts the named deck instances at the top, in the given order (index 0 becomes the new top card).</summary>
    private static void ApplyDeckOrder(PlayerState player, IReadOnlyList<string> order)
    {
        var moved = order.Select(id => player.Deck.First(c => c.InstanceId == id)).ToList();
        foreach (var c in moved) player.Deck.Remove(c);
        player.Deck.InsertRange(0, moved);
    }

    /// <summary>
    /// Attaches the Pokemon Tool being played (the acting card, `ctx.SourceInstanceId`, still in the player's hand) to a Pokemon. The rules of Tools live here:
    /// a Pokemon holds ONE Tool, so by default the target is "one of your Pokemon with no Tool attached"; the card leaves the hand only when it lands.
    /// The engine runs this for every card of kind "tool" - the card's own `effects` are the standing effects of the Tool, not what playing it does.
    /// </summary>
    public static EffectResult AttachTool(ResolutionContext ctx, EffectData effect)
    {
        var resolution = ResolveSingleTarget(ctx, effect.Target, "chooseOwn", effect.Id);
        if (resolution.IsPaused) return EffectResult.Pause(resolution.PendingChoice!);
        var host = resolution.Instance;
        var me = ctx.State.Player(ctx.ActingPlayerId);
        var card = me.Hand.FirstOrDefault(c => c.InstanceId == ctx.SourceInstanceId);
        if (host == null || card == null || host.AttachedTools.Count >= Modifiers.ToolCapacity(ctx, host)) return EffectResult.None;
        me.Hand.Remove(card);
        host.AttachTool(card.DefinitionKey, card.InstanceId);
        ctx.Events.Emit(new ToolAttached(PlayerId: me.PlayerId, InstanceId: host.InstanceId, DefinitionKey: card.DefinitionKey));
        ctx.Engine.ToolAttached(me, host); // a Reaction on `toolAttached` (Steel Apron: recover from all Special Conditions) answers now
        return EffectResult.ForTarget(host.InstanceId, 1);
    }

    /// <summary>The target a Tool is played onto when the card names none: one of your own Pokemon that has no Tool.</summary>
    internal static TargetSpec OwnPokemonWithoutTool() => new QueryTarget(
        new TargetQuery
        {
            Entity = "pokemon", Zone = new ZoneSpec(new[] { Zones.Active, Zones.Bench }), Owner = "self",
            Filters = new[] { new Predicate { Check = "toolSlotFree" } },
        },
        new SelectionSpec
        {
            Cardinality = new ExactlyCardinality(1), SelectionMode = SelectionModes.Choose, Chooser = SelectionModes.Controller,
            Required = true, Prompt = "Choose a Pokemon to attach the Tool to", PromptMessage = ChoicePrompt.Of("prompt.tool"),
        });
}
