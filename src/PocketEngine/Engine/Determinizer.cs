using PocketEngine.Actions;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;

namespace PocketEngine.Engine;

/// <summary>
/// Plays out "what could the game be, given what ONE player knows": the source of the playable what-if games a search player (MCTS) needs, without ever letting it see the real hidden cards.
///
/// A <see cref="GameView"/> is not enough to rebuild a game (it has no turn flags, effect tags or paused effects), and a search needs a game it can PLAY. So the sampling is done here, on the engine's
/// side of the line: <see cref="Sample"/> forks the real game and then re-deals only the hidden zones, using nothing but what the viewer may know. What it may know is
///   - the table as the viewer sees it (the board, discard piles, their own hand), and the SIZE of every hand and deck;
///   - the deck lists: which cards the opponent brought is public to a sampler (the "known deck list" assumption), so "the opponent's hidden cards" are exactly their deck list minus every card
///     in view. The real game already holds that set (its hand and deck together), so it is re-dealt, not looked up;
///   - what the viewer has been SHOWN: a hand revealed to them (Hand Scope), the top of a deck they looked at (Pokedex) - tracked from their own event stream, never from state, and forgotten the moment
///     a shuffle or a move makes it stale;
///   - the cards a choice they are answering offers (a card picked from the opponent's hand stays in that hand).
/// Everything else is dealt again at random: the opponent's hand and deck, and the order of the viewer's own deck.
///
/// What a sample does NOT carry over from the real game: the arrangement of any hidden zone, and the random stream (the copy rolls its own dice, so it cannot "know" the real game's next coin flip or draw).
/// <c>DeterminizerTests</c> hold it to that: two real games that look the same to the viewer and differ in what is hidden give the same sample.
///
/// Create one when the game starts (it learns from the events it is shown from then on) and hand it to the player that searches. A sample is a whole <see cref="RulesEngine"/> of its own, so any number of
/// threads may draw samples at once (each thread plays its own); it must not be drawn from inside an event listener, or while the engine is being changed (the same rule as <see cref="RulesEngine.Fork"/>).
/// </summary>
public sealed class Determinizer : IDisposable
{
    private readonly RulesEngine _engine;
    private readonly IDisposable _subscription;
    private readonly object _gate = new();
    private readonly Dictionary<string, List<string>> _knownHand = new();
    private readonly Dictionary<string, List<string>> _knownDeckTop = new();
    private readonly Dictionary<string, List<string>> _knownInDeck = new(); // cards shown to be somewhere in a deck (Looker), not where: they stay in it until that player does anything
    // Rental cards (made from outside the game, in no deck list): where could one be? Under rental.handToDeck="deck" it can reach a deck only by a move from a hand into a deck, which this viewer would have seen happen.
    private readonly HashSet<string> _handToDeckSeen = new(); // players a card was moved from the hand into the deck of, since the start
    private bool _sawGameStart;                              // false when attached mid-game: whatever happened before is unknown, so nothing about rentals may be assumed

    /// <summary>The player whose knowledge the samples respect.</summary>
    public string ViewerId { get; }

    public Determinizer(RulesEngine engine, string viewerId, bool includeHistory = false)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        ViewerId = viewerId ?? throw new ArgumentNullException(nameof(viewerId));
        _subscription = engine.Observe(viewerId, Learn, includeHistory);
    }

    public void Dispose() => _subscription.Dispose();

    // ---- what the viewer has been shown (written from the viewer's own event stream)

    private static List<string> Slot(Dictionary<string, List<string>> map, string player) => map.TryGetValue(player, out var l) ? l : map[player] = new();

    private void Learn(GameEvent evt)
    {
        lock (_gate)
        {
            string? owner = evt.Payload.TryGetValue("playerId", out var p) ? p as string : null;
            string type = evt.Type; // the record's own name (GameEventData.EventType): compared with nameof, never a bare string
            switch (type)
            {
                case nameof(GameStarted): _knownHand.Clear(); _knownDeckTop.Clear(); _knownInDeck.Clear(); _handToDeckSeen.Clear(); _sawGameStart = true; break;
                // The viewer was shown this hand (Data is present only for the audience; for anyone else the cards were removed and there is nothing to learn).
                case nameof(HandRevealed) when evt.Data is HandRevealed h && h.Cards is IEnumerable<Dictionary<string, string>> cards && h.PlayerId != ViewerId:
                    _knownHand[h.PlayerId] = (h.Partial == true ? Slot(_knownHand, h.PlayerId) : new List<string>()).Union(cards.Select(c => c["instanceId"])).ToList(); // a random card of it joins what is known
                    break;
                // Some of a hand was revealed to everyone (Honey Rush's Sweet Honey): those cards are in that hand (the rest is still unknown), so they join what is known.
                case nameof(CardsRevealed) when evt.Data is CardsRevealed r && r.Cards is IEnumerable<Dictionary<string, string>> shown && r.PlayerId != ViewerId:
                    var known = Slot(_knownHand, r.PlayerId);
                    foreach (var c in shown) if (!known.Contains(c["instanceId"])) known.Add(c["instanceId"]);
                    break;
                // Some of a DECK was revealed to everyone (Looker's Supporters): those cards are in that deck, order unknown. Anything that player then does may take one out (a draw, a search, a
                // discard), and which one is not in the event, so the knowledge lasts only until the next event that player is part of.
                case nameof(DeckRevealed) when evt.Data is DeckRevealed v && v.Cards is IEnumerable<Dictionary<string, string>> inDeck && v.PlayerId != ViewerId:
                    _knownInDeck[v.PlayerId] = inDeck.Select(c => c["instanceId"]).ToList();
                    break;
                // The top cards of a deck. If some of them then moved (to the hand, to the bottom) which ones is not in the event, so only a plain look is remembered.
                case nameof(DeckLooked) when evt.Data is DeckLooked d && d.Cards is IEnumerable<Dictionary<string, string>> seen:
                    _knownDeckTop[d.PlayerId] = d.ToHand == 0 && d.ToBottom == 0 ? seen.Select(c => c["instanceId"]).ToList() : new();
                    break;
                // The top card of a known deck was drawn: it is now in that hand, and still known.
                case nameof(CardDrawn) when owner != null && _knownDeckTop.TryGetValue(owner, out var top) && top.Count > 0:
                    Slot(_knownHand, owner).Add(top[0]); top.RemoveAt(0);
                    break;
                // A deck was shuffled, searched or had cards put into it, or a hand was shuffled away: whatever was known about them is stale.
                case nameof(DeckShuffled) or nameof(SearchResolved) or nameof(PokemonReturned) when owner != null:
                    _knownDeckTop.Remove(owner);
                    break;
                case nameof(HandShuffledIntoDeck) or nameof(CardsShuffledIntoDeck) when owner != null:
                    _knownDeckTop.Remove(owner); _knownHand.Remove(owner); _handToDeckSeen.Add(owner);
                    break;
            }
            if (owner != null && type != nameof(DeckRevealed)) _knownInDeck.Remove(owner);
        }
    }

    // ---- sampling

    /// <summary>
    /// One game the viewer cannot tell from the real one: the same board, discard piles, turn and flags, with every hidden zone dealt again and a random stream drawn from `rng`. Always a new engine (a fresh
    /// event bus, no listeners, no recording). Only a game in progress can be sampled: during setup the boards themselves are still face down.
    /// </summary>
    public RulesEngine Sample(IRandomProvider rng)
    {
        ArgumentNullException.ThrowIfNull(rng);
        if (_engine.State.Status == GameStatus.Setup) throw new InvalidOperationException("A game in setup has face-down boards, which a sample would have to invent: sample once the game is in progress");
        var copy = _engine.ForkWith(null, rng.Fork());
        var state = copy.State;
        var pending = state.PendingChoice is { } pc && pc.PlayerId == ViewerId ? OfferedIds(pc) : new HashSet<string>();
        Dictionary<string, List<string>> hands, tops, inDecks; HashSet<string> handToDeck; bool sawStart;
        lock (_gate) { hands = _knownHand.ToDictionary(kv => kv.Key, kv => new List<string>(kv.Value)); tops = _knownDeckTop.ToDictionary(kv => kv.Key, kv => new List<string>(kv.Value)); inDecks = _knownInDeck.ToDictionary(kv => kv.Key, kv => new List<string>(kv.Value)); handToDeck = new(_handToDeckSeen); sawStart = _sawGameStart; }
        bool rentalsNeverEnterADeck = ((IEffectHost)copy).RentalsLeaveHandToDiscard;

        foreach (var player in state.Players.Values.OrderBy(p => p.PlayerId, StringComparer.Ordinal))
        {
            hands.TryGetValue(player.PlayerId, out var knownHand);
            tops.TryGetValue(player.PlayerId, out var knownTop);
            if (player.PlayerId == ViewerId) Redeal(player, rng, knownHand: null, knownTop, pending, ownHandIsVisible: true);
            else
            {
                // An opponent's rental that is still hidden is in their hand when it cannot have reached the deck: never under "discard"; under "deck" not until a card was seen moving from that hand into that deck.
                bool rentalsInHand = rentalsNeverEnterADeck || (sawStart && !handToDeck.Contains(player.PlayerId));
                var rentals = rentalsInHand ? player.Hand.Concat(player.Deck).Where(c => player.IsRental(c.InstanceId)).Select(c => c.InstanceId).OrderBy(id => id, StringComparer.Ordinal).ToList() : null;
                inDecks.TryGetValue(player.PlayerId, out var knownDeck);
                Redeal(player, rng, knownHand, knownTop, pending, ownHandIsVisible: false, rentals, knownDeck);
            }
        }
        return copy;
    }

    /// <summary>
    /// During setup: one game as it could go on once the viewer has placed `own`. The viewer's deck and the opponent's hand and deck are dealt again (the opponent's hand with a Basic Pokemon in it, as a
    /// mulligan sees to), and `placeOpponent` puts down the opponent's opening board from the hand it was dealt. Whether the real opponent has already placed theirs makes no difference: those cards are face
    /// down, so they go back into the pool they are dealt from.
    /// </summary>
    internal RulesEngine SampleOpening(IRandomProvider rng, SetupPlacementAction own, CardDatabase cards, Func<GameView, SetupPlacementAction> placeOpponent)
    {
        if (_engine.State.Status != GameStatus.Setup) throw new InvalidOperationException("The game is no longer in setup: use Sample");
        var copy = _engine.ForkWith(null, rng.Fork());
        foreach (var player in copy.State.Players.Values.OrderBy(p => p.PlayerId, StringComparer.Ordinal))
        {
            if (player.PlayerId == ViewerId) { Redeal(player, rng, null, null, new(), ownHandIsVisible: true); continue; }
            player.TakeBackOpening();
            do Redeal(player, rng, null, null, new(), ownHandIsVisible: false);
            while (!player.Hand.Any(c => cards.Get(c.DefinitionKey).Pokemon?.Stage == PokemonStage.Basic));
        }
        foreach (string id in copy.State.TurnOrder)
            if (!copy.TryAdvance(id == ViewerId ? own : placeOpponent(copy.PlainViewFor(id)), out var refusal))
                throw new InvalidOperationException($"An opening placement was refused in a simulated game: {refusal}");
        return copy;
    }

    /// <summary>The cards a choice offers (by instance id), whatever zone they are in.</summary>
    private static HashSet<string> OfferedIds(PendingChoice pc)
    {
        var ids = new HashSet<string>(pc.Options);
        foreach (var c in pc.Candidates)
            if (CandidateIds.TryCard(c.Id, out var card) || CandidateIds.TryPokemon(c.Id, out card)) ids.Add(card);
        return ids;
    }

    /// <summary>
    /// Deals `player`'s hidden zones again. The pool is dealt in a canonical order (by card, then id) before it is shuffled, so what comes out depends on the random numbers and on WHICH cards are hidden, never on how
    /// they were lying. For the viewer's own player only the deck is hidden (their hand is theirs to see); for anyone else the hand and the deck together are.
    /// </summary>
    private static void Redeal(PlayerState player, IRandomProvider rng, List<string>? knownHand, List<string>? knownTop, HashSet<string> offered, bool ownHandIsVisible, List<string>? rentalsInHand = null, List<string>? knownInDeck = null)
    {
        int handCount = player.Hand.Count, deckCount = player.Deck.Count;
        var byId = new Dictionary<string, CardInstance>(StringComparer.Ordinal);
        foreach (var c in player.Deck) byId[c.InstanceId] = c;
        if (!ownHandIsVisible) foreach (var c in player.Hand) byId[c.InstanceId] = c;

        // Cards the viewer knows the place of stay there: what they were shown (if it is still hidden), and what a choice they are answering offers.
        var heldInHand = new List<CardInstance>(); var heldInDeck = new List<CardInstance>();
        if (!ownHandIsVisible)
        {
            foreach (var c in player.Hand.Where(c => offered.Contains(c.InstanceId)).OrderBy(c => c.InstanceId, StringComparer.Ordinal)) heldInHand.Add(c);
            foreach (var id in knownHand ?? new()) if (byId.TryGetValue(id, out var c) && heldInHand.Count < handCount && !heldInHand.Contains(c)) heldInHand.Add(c);
            foreach (var id in rentalsInHand ?? new()) if (byId.TryGetValue(id, out var c) && heldInHand.Count < handCount && !heldInHand.Contains(c)) heldInHand.Add(c);
        }
        foreach (var c in player.Deck.Where(c => offered.Contains(c.InstanceId)).OrderBy(c => c.InstanceId, StringComparer.Ordinal)) if (!heldInHand.Contains(c)) heldInDeck.Add(c);

        // Cards the viewer was shown to be in this deck (and that are still hidden) stay in it.
        foreach (var id in knownInDeck ?? new()) if (byId.TryGetValue(id, out var c) && !heldInHand.Contains(c) && !heldInDeck.Contains(c) && player.Deck.Contains(c)) heldInDeck.Add(c);

        var top = new List<CardInstance>();
        foreach (var id in knownTop ?? new()) if (byId.TryGetValue(id, out var c) && !heldInHand.Contains(c) && !heldInDeck.Contains(c) && !top.Contains(c) && top.Count + heldInDeck.Count < deckCount) top.Add(c);

        var taken = new HashSet<string>(heldInHand.Concat(heldInDeck).Concat(top).Select(c => c.InstanceId));
        var free = rng.Shuffle(byId.Values.Where(c => !taken.Contains(c.InstanceId)).OrderBy(c => c.DefinitionKey, StringComparer.Ordinal).ThenBy(c => c.InstanceId, StringComparer.Ordinal).ToList());

        int handFree = ownHandIsVisible ? 0 : handCount - heldInHand.Count;
        if (!ownHandIsVisible) player.Hand = heldInHand.Concat(free.Take(handFree)).ToList();
        var deckRest = rng.Shuffle(free.Skip(handFree).Concat(heldInDeck).ToList());
        player.Deck = top.Concat(deckRest).ToList();
    }
}
