using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// The hand limit at every way a card enters a hand (docs/Game-Rules.md, "hand limit"): a search, a random search, "look at the top cards and take", a bounce and a devolve.
/// The rule (the team's ruling of 2026-11-02): a move takes only as many cards as fit; a bounce needs room for the WHOLE stack and otherwise does nothing; a card that does not fit
/// stays where it was; the rest of the card's effect (the shuffle after a search) still happens. Draws and created cards are in C1HandLimitTests and C1RentalTests.
/// Each path is tried with room for some of the cards and with no room, and with no limit at all (nothing changes).
/// </summary>
public static class HandLimitEntryTests
{
    private const int Limit = 10;

    private static EffectData Hand(string type, int count = 1) => new() { Type = type, Count = count, Destination = EffectTarget.OfKeyword("hand") };

    /// <summary>
    /// p1 plays the Item "Use" holding `room` free slots once it has left the hand (so a hand of `Limit - room` cards remains). `limit` null = the ruleset has no hand block.
    /// p2 holds a full hand of its own, for the Devolve test.
    /// </summary>
    private static World Table(EffectData effect, int room, int? limit = Limit, Action<World>? board = null)
    {
        var w = new World(db => db.Add(World.TrainerCard("Use", effect)), null, r => r.Hand = limit == null ? null : new HandConfig { MaxSize = limit.Value, DrawAtLimit = "stop" });
        w.Put("p1", "Fire", "active"); w.Put("p2", "Water", "active");
        w.P1.Hand.Clear(); w.P2.Hand.Clear();
        for (int i = 0; i < Limit - room; i++) w.P1.Hand.Add(new CardInstance(World.K("Grass"), "p1"));
        for (int i = 0; i < Limit; i++) w.P2.Hand.Add(new CardInstance(World.K("Grass"), "p2"));
        board?.Invoke(w);
        w.Put("p1", "Use", "hand");
        w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        return w;
    }

    private static void Play(World w) => w.Engine.Act(new PlayTrainerAction("p1", w.P1.Hand.First(c => c.DefinitionKey == World.K("Use")).InstanceId));
    private static int Shuffles(World w) => w.Log("DeckShuffled").Count(e => (string)e.Payload["playerId"]! == "p1");

    public static void RegisterAll()
    {
        Test("hand limit, random search: with room for 1 of 2 cards, 1 is taken and the other stays in the deck", () =>
        {
            var w = Table(Hand("SearchRandom", 2), room: 1); int deck = w.P1.Deck.Count, hand = w.P1.Hand.Count;
            Play(w);
            Assert.Equal(hand - 1 + 1, w.P1.Hand.Count, "the Item left the hand, one card came in"); Assert.Equal(Limit - 1 + 1, w.P1.Hand.Count, "the hand is exactly full");
            Assert.Equal(deck - 1, w.P1.Deck.Count, "one card left the deck");
        });
        Test("hand limit, random search: with no room nothing is taken, and the deck is still shuffled", () =>
        {
            var w = Table(Hand("SearchRandom", 2), room: 0); int deck = w.P1.Deck.Count;
            Play(w);
            Assert.Equal(Limit, w.P1.Hand.Count, "the hand is unchanged"); Assert.Equal(deck, w.P1.Deck.Count, "no card left the deck"); Assert.Equal(1, Shuffles(w), "the rest of the search still happened");
            Assert.True(w.Engine.CheckInvariants().Count == 0, "sound");
        });
        Test("hand limit, search by choice: the player is asked for no more cards than fit", () =>
        {
            var w = Table(Hand("Search", 2), room: 1);
            Play(w);
            Assert.True(w.S.PendingChoice != null, "a real choice: many cards match"); Assert.Equal(1, w.S.PendingChoice!.MaxCount, "at most 1, the room left");
            var pick = w.S.PendingChoice.Options!.First();
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice.ContextId, pick)));
            Assert.Equal(Limit, w.P1.Hand.Count, "full"); Assert.True(w.P1.Hand.Any(c => c.InstanceId == pick), "the chosen card is in the hand");
        });
        Test("hand limit, search by choice: with no room nothing is asked and nothing is taken, and the deck is still shuffled", () =>
        {
            var w = Table(Hand("Search", 2), room: 0); int deck = w.P1.Deck.Count;
            Play(w);
            Assert.True(w.S.PendingChoice == null, "no question"); Assert.Equal(Limit, w.P1.Hand.Count, "unchanged"); Assert.Equal(deck, w.P1.Deck.Count, "deck untouched"); Assert.Equal(1, Shuffles(w), "shuffled");
        });
        Test("hand limit, search: with no hand limit in the ruleset a search takes everything it may", () =>
        {
            var w = Table(Hand("SearchRandom", 2), room: 0, limit: null); int deck = w.P1.Deck.Count;
            Play(w);
            Assert.Equal(Limit + 2, w.P1.Hand.Count, "no limit: both cards came in"); Assert.Equal(deck - 2, w.P1.Deck.Count, "two left the deck");
        });
        Test("hand limit, look at the top cards and take: with no room nothing is taken, nothing is asked, the rest go back and are shuffled", () =>
        {
            var take = Hand("LookAtDeck", 3) with { Target = EffectTarget.OfKeyword("self"), Take = 1, Remainder = DeckRemainder.Shuffle };
            var w = Table(take, room: 0); int deck = w.P1.Deck.Count;
            Play(w);
            Assert.True(w.S.PendingChoice == null, "no question"); Assert.Equal(Limit, w.P1.Hand.Count, "unchanged"); Assert.Equal(deck, w.P1.Deck.Count, "all three are back in the deck"); Assert.Equal(1, Shuffles(w), "shuffled");
            Assert.True(w.Engine.CheckInvariants().Count == 0, "sound");
        });
        Test("hand limit, look at the top cards and take: with room for 1 the player takes 1 as usual", () =>
        {
            var take = Hand("LookAtDeck", 3) with { Target = EffectTarget.OfKeyword("self"), Take = 1, Remainder = DeckRemainder.Shuffle };
            var w = Table(take, room: 1); int deck = w.P1.Deck.Count;
            Play(w);
            Assert.True(w.S.PendingChoice != null, "asked which one"); Assert.Equal(1, w.S.PendingChoice!.MinCount, "exactly 1");
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice.ContextId, w.S.PendingChoice.Options!.First())));
            Assert.Equal(Limit, w.P1.Hand.Count, "full"); Assert.Equal(deck - 1, w.P1.Deck.Count, "one card left the deck");
        });

        // --- Bounce: the whole stack must fit ---
        EffectData Bounce() => new() { Type = "ReturnPokemon", Target = EffectTarget.OfKeyword("activeSelf"), Destination = EffectTarget.OfKeyword("hand") };
        void Evolved(World w) { var mon = w.P1.Active!; mon.Under.Add(new CardRef(mon.InstanceId, mon.DefinitionKey)); mon.TopCardId = new CardInstance(World.K("Big"), "p1").InstanceId; mon.DefinitionKey = World.K("Big"); mon.AttachedEnergy.Add("fire"); w.P1.Bench.Add(new CardInstance(World.K("Fire"), "p1")); w.Engine.RebaselineInvariants(); }

        Test("hand limit, bounce: Koga's rule - with room for only 1 after the card is played, a Pokemon of 2 cards cannot be bounced, so the card cannot be played at all", () =>
        {
            var w = Table(Bounce(), room: 1, board: Evolved);   // 10 cards in hand with the Item: playing it leaves room for 1, the stack is 2
            var mon = w.P1.Active!; int hand = w.P1.Hand.Count; var item = w.P1.Hand.First(c => c.DefinitionKey == World.K("Use"));
            Assert.True(!w.Engine.GenerateLegalActions(w.S, "p1").OfType<PlayTrainerAction>().Any(a => a.HandCardInstanceId == item.InstanceId), "the card is not offered");
            Check.Throws<RuleViolation>(() => Play(w));
            Assert.True(w.P1.Active == mon && w.P1.Hand.Count == hand && w.P1.Hand.Contains(item), "nothing happened: the card is still in the hand, the Pokemon in play");
            Assert.Equal(1, w.P1.Active!.AttachedEnergy.Count, "its Energy was not taken off"); Assert.Equal(0, w.Log("PokemonReturned").Count(), "no bounce was reported");
        });
        Test("hand limit, bounce: Koga's rule - 9 cards in hand with the card is playable (playing it frees a slot, so both cards of the stack fit)", () =>
        {
            var w = Table(Bounce(), room: 2, board: Evolved);   // 9 cards in hand with the Item
            var item = w.P1.Hand.First(c => c.DefinitionKey == World.K("Use"));
            Assert.True(w.Engine.GenerateLegalActions(w.S, "p1").OfType<PlayTrainerAction>().Any(a => a.HandCardInstanceId == item.InstanceId), "offered");
            Play(w);
            Assert.Equal(Limit, w.P1.Hand.Count, "the Item left, two cards came in: exactly full"); Assert.Equal(1, w.Log("PokemonReturned").Count(), "reported");
        });
        Test("hand limit, bounce: a bounce to the DECK, or with no hand limit, is never refused for room", () =>
        {
            var toDeck = Table(Bounce() with { Destination = EffectTarget.OfKeyword("deck") }, room: 0, board: Evolved);
            Play(toDeck); Assert.Equal(1, toDeck.Log("PokemonReturned").Count(), "returned to the deck at a full hand");
            var free = Table(Bounce(), room: 0, limit: null, board: Evolved);
            Play(free); Assert.Equal(1, free.Log("PokemonReturned").Count(), "returned with no limit");
        });
        Test("hand limit, bounce: the execution still refuses a bounce that does not fit (an ability or a card played another way has no slot to free)", () =>
        {
            // Nothing frees a slot here (an ability, say): the hand holds 9, room is 1, the stack is 2. Reached by taking the Item out of the hand first.
            var w = Table(Bounce(), room: 1, board: Evolved);
            var item = w.P1.Hand.First(c => c.DefinitionKey == World.K("Use")); w.P1.Hand.Remove(item); w.Engine.RebaselineInvariants();
            Assert.Equal(1, w.P1.HandRoom(Limit), "the hand is at 9 with room for 1");
            Assert.True(!((IEffectHost)w.Engine).ReturnPokemonFromBoard("p1", w.P1.Active!.InstanceId, toDeck: false), "refused whole");
            Assert.True(w.P1.Active != null && w.P1.Active.AttachedEnergy.Count == 1, "stays in play with its Energy");
        });
        Test("hand limit, bounce: with room for the whole stack it goes back to the hand", () =>
        {
            var w = Table(Bounce(), room: 2, board: Evolved);
            Play(w);
            Assert.Equal(Limit, w.P1.Hand.Count, "both cards came in and the hand is exactly full"); Assert.Equal(1, w.Log("PokemonReturned").Count(), "reported");
            Assert.True(w.Engine.CheckInvariants().Count == 0, "sound");
        });
        Test("hand limit, bounce: a Pokemon that never evolved is one card, so room for 1 is enough", () =>
        {
            var w = Table(Bounce(), room: 1, board: x => { x.P1.Bench.Add(new CardInstance(World.K("Fire"), "p1")); x.Engine.RebaselineInvariants(); });
            Play(w);
            Assert.Equal(Limit, w.P1.Hand.Count, "the one card came in"); Assert.Equal(1, w.Log("PokemonReturned").Count(), "reported");
        });

        // --- Devolve puts the top card into the OPPONENT's hand; p2's hand is full ---
        Test("hand limit, devolve: a full hand cannot take the card, so the Pokemon stays as it is", () =>
        {
            var w = Table(new EffectData { Type = "Devolve", Target = EffectTarget.OfKeyword("activeOpponent") }, room: 5,
                board: x => { var mon = x.P2.Active!; mon.Under.Add(new CardRef(mon.InstanceId, World.K("Frail"))); mon.TopCardId = new CardInstance(World.K("Water"), "p2").InstanceId; x.Engine.RebaselineInvariants(); });
            var mon = w.P2.Active!; var form = mon.DefinitionKey; int hand = w.P2.Hand.Count;
            Play(w);
            Assert.Equal(1, w.P2.Active!.Under.Count, "still evolved"); Assert.Equal(form, w.P2.Active.DefinitionKey, "same form"); Assert.Equal(hand, w.P2.Hand.Count, "the hand is unchanged");
            Assert.Equal(0, w.Log("PokemonDevolved").Count(), "no devolve was reported"); Assert.True(w.Engine.CheckInvariants().Count == 0, "sound");
        });

        Test("hand limit, invariant: a hand over the limit is reported by the invariant check (no limit, no report)", () =>
        {
            var w = Table(Hand("SearchRandom"), room: 1); // (the Item is still in the hand: 10 cards)
            Assert.True(w.Engine.CheckInvariants().Count == 0, "at the limit is fine");
            w.P1.Hand.Add(new CardInstance(World.K("Grass"), "p1")); w.Engine.RebaselineInvariants();
            Assert.True(w.Engine.CheckInvariants().Any(p => p.Contains("hand holds 11 cards (limit 10)")), "over the limit is a problem");
            var free = Table(Hand("SearchRandom"), room: 1, limit: null);
            free.P1.Hand.Add(new CardInstance(World.K("Grass"), "p1")); free.Engine.RebaselineInvariants();
            Assert.True(free.Engine.CheckInvariants().Count == 0, "with no limit any size is sound");
        });
    }
}
