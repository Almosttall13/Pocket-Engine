using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Found by the widened non-interference run (review plan, A11): May's shuffle told the opponent exactly which cards went from the hand into the deck. A card shuffled in from a hand is face down unless the
/// effect says `public: true` (Prank Spinner, Krookodile, Amoonguss show it): then only the owner is told which, and everyone else sees how many.
/// </summary>
public static class ShuffleIntoDeckRedactionTests
{
    private static string Set(bool isPublic) => $$"""
    { "setId": "q", "setVersion": 1, "cards": [ { "id": "Q-1", "name": "Tuck", "cardType": "trainer", "trainer": { "kind": "item", "effects": [
      { "type": "ShuffleIntoDeck"{{(isPublic ? ", \"public\": true" : "")}}, "target": { "query": { "entity": "card", "zone": { "location": "hand" }, "owner": "self", "filters": [] },
        "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "random" } } } ],
      "text": {} } } ] }
    """;

    private static World Played(bool isPublic)
    {
        var path = Path.Combine(Path.GetTempPath(), $"tuck-{Environment.ProcessId}-{isPublic}.json"); File.WriteAllText(path, Set(isPublic));
        var w = new World(db => db.LoadSetFile(path));
        w.Put("p1", "Fire", "active"); w.Put("p2", "Water", "active");
        w.P1.Hand.Clear(); w.P1.Hand.Add(new CardInstance(World.K("Grass"), "p1"));
        var item = new CardInstance(w.Db.All().First(d => d.Name == "Tuck").Key, "p1"); w.P1.Hand.Add(item);
        w.Engine.RebaselineInvariants();
        w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        w.Engine.Act(new PlayTrainerAction("p1", item.InstanceId));
        return w;
    }

    public static void RegisterAll()
    {
        Test("ShuffleIntoDeck of a rental under rental.handToDeck=\"discard\": it goes to the discard pile, the deck does not grow, and the event log tells it as a discard (rule in one place: CardEffects.RentalGoesToDiscardInstead)", () =>
        {
            foreach (var mode in new[] { "deck", "discard" })
            {
                var path = Path.Combine(Path.GetTempPath(), $"tuck-{Environment.ProcessId}-False.json"); File.WriteAllText(path, Set(false));
                var w = new World(db => db.LoadSetFile(path), null, r => r.Rental = new RentalConfig { HandToDeck = mode });
                w.Put("p1", "Fire", "active"); w.Put("p2", "Water", "active");
                w.P1.Hand.Clear(); var rental = new CardInstance(World.K("Grass"), "p1"); w.P1.Hand.Add(rental); (w.P1.RentalRegister ??= new()).Add(new CardRef(rental.InstanceId, rental.DefinitionKey));
                var item = new CardInstance(w.Db.All().First(d => d.Name == "Tuck").Key, "p1"); w.P1.Hand.Add(item); w.Engine.RebaselineInvariants();
                w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action; int deck = w.P1.Deck.Count, discard = w.P1.Discard.Count;
                w.Engine.Act(new PlayTrainerAction("p1", item.InstanceId));
                if (mode == "deck") { Assert.Equal(deck + 1, w.P1.Deck.Count, "deck: it went into the deck"); Assert.Equal(1, w.Log("CardsShuffledIntoDeck").Count(), "told as a shuffle"); Assert.Equal(0, w.Log("CardsDiscarded").Count(), "not as a discard"); }
                else { Assert.Equal(deck, w.P1.Deck.Count, "discard: the deck did not grow"); Assert.True(w.P1.Discard.Any(c => c.InstanceId == rental.InstanceId), "in the discard pile"); Assert.Equal(0, w.Log("CardsShuffledIntoDeck").Count(), "no shuffle event"); Assert.Equal(1, w.Log("CardsDiscarded").Count(), "told as a discard"); }
                Assert.True(w.Engine.CheckInvariants().Count == 0, $"{mode}: sound");
            }
        });

        Test("ShuffleIntoDeck, face down (May, Area Zero): the owner is told which card went into the deck, the opponent only how many", () =>
        {
            var w = Played(isPublic: false);
            var e = w.Log("CardsShuffledIntoDeck").Single();
            Assert.True(e.ProjectFor("p1").Payload.ContainsKey("cards"), "the owner sees the card");
            var seen = e.ProjectFor("p2");
            Assert.True(!seen.Payload.ContainsKey("cards"), "the opponent does not"); Assert.Equal(1, Convert.ToInt32(seen.Payload["count"]), "but sees how many");
        });
        Test("ShuffleIntoDeck, `public: true` (Prank Spinner, Krookodile, Amoonguss): both players see the card", () =>
        {
            var w = Played(isPublic: true);
            var e = w.Log("CardsShuffledIntoDeck").Single();
            Assert.True(e.ProjectFor("p1").Payload.ContainsKey("cards") && e.ProjectFor("p2").Payload.ContainsKey("cards"), "both see it");
        });
    }
}
