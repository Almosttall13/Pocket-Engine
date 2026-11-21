using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>Real-card Pokemon Communication tests from the wave 4c patch.</summary>
public static class TrainerWave4cTests
{
    private const string Communication = "A2:A2-146", Jasmine = "A4:A4-160", Potion = "P-A:P-A-001";

    private static CardDefinition Mon(string name, string type, int hp) => new()
    {
        Id = name, Name = name, CardType = CardType.Pokemon,
        Pokemon = new PokemonDefinition { Hp = hp, Stage = PokemonStage.Basic, Types = new() { type }, Attacks = new(), RetreatCost = 0 },
    };

    private static World Ready(Action<World> setup)
    {
        var w = new World(db =>
        {
            LoadRealCards(db);
            foreach (var m in new[] { Mon("Dummy", "colorless", 1000), Mon("Splash", "water", 100), Mon("Flame", "fire", 100), Mon("Mid", "grass", 100) }) db.Add(m);
        });
        setup(w);
        for (int i = 0; i < 4; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        return w;
    }

    private static void Play(World w, string player, string key)
    {
        var card = Real(w, player, key, "hand"); w.Engine.RebaselineInvariants();
        w.Engine.Act(new PlayTrainerAction(player, card.InstanceId, null));
    }

    private static void Settle(World w)
    {
        for (int i = 0; i < 10 && w.S.PendingChoice != null; i++) w.Engine.Act(w.Engine.GenerateLegalActions(w.S.PendingChoice.PlayerId).OfType<SubmitChoiceAction>().First());
    }

    public static IEnumerable<(string, Action)> All()
    {
        // ---- Pokemon Communication: choose a Pokemon in your hand and switch it with a random Pokemon in your deck
        CardInstance? Pick1(World w, CardInstance chosen) { if (w.S.PendingChoice != null) w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice.ContextId, chosen.InstanceId))); Settle(w); return chosen; }
        World Comm(Action<World> setup) { var w = Ready(w => { Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); w.P1.Deck.Clear(); setup(w); }); w.P1.Deck.RemoveAll(c => w.Db.Get(c.DefinitionKey).Name == "Dummy"); w.Engine.RebaselineInvariants(); return w; }
        yield return ("Pokemon Communication: the Pokemon you choose goes into the deck and a Pokemon from the deck comes to the hand; the rest of the hand stays", () =>
        {
            CardInstance a = null!, ivy = null!, drawn = null!;
            var w = Comm(w => { a = Real(w, "p1", "t:Splash", "hand"); ivy = Real(w, "p1", "t:Mid", "hand"); drawn = Real(w, "p1", "t:Flame", "deck"); Real(w, "p1", Potion, "deck"); });
            int hand = w.P1.Hand.Count, deck = w.P1.Deck.Count, shuffles = w.Rng.ShuffleCalls; Play(w, "p1", Communication); Pick1(w, a);
            Check.Eq(hand, w.P1.Hand.Count, "the Item left the hand and the drawn Pokemon came in: hand stays the same size after the Item is gone"); Check.Eq(deck, w.P1.Deck.Count, "one card out, one card in");
            Check.True(w.P1.Deck.Any(c => c.InstanceId == a.InstanceId), "the chosen Pokemon is in the deck"); Check.True(w.P1.Hand.Any(c => c.InstanceId == drawn.InstanceId), "the Pokemon from the deck is in the hand"); Check.True(w.P1.Hand.Any(c => c.InstanceId == ivy.InstanceId), "the other Pokemon in the hand stays");
            Check.Eq(2, w.Rng.ShuffleCalls - shuffles, "one shuffle to draw at random from the matches, one of the deck afterwards (as SearchRandom)");
        });
        yield return ("Pokemon Communication: send your first Splash and a second Splash in the deck can come back - a different card with the same name (the exact case of a Bulbasaur sent with another in the deck)", () =>
        {
            CardInstance first = null!, second = null!;
            var w = Comm(w => { first = Real(w, "p1", "t:Splash", "hand"); Real(w, "p1", "t:Mid", "hand"); second = Real(w, "p1", "t:Splash", "deck"); Real(w, "p1", Potion, "deck"); });
            Play(w, "p1", Communication); Pick1(w, first);
            Check.True(w.P1.Hand.Any(c => c.InstanceId == second.InstanceId), "the second copy is drawn"); Check.True(w.P1.Deck.Any(c => c.InstanceId == first.InstanceId), "the first copy is in the deck"); Check.True(!w.P1.Hand.Any(c => c.InstanceId == first.InstanceId));
        });
        yield return ("Pokemon Communication: the Pokemon you sent can NEVER be the one that comes back - with no other Pokemon in the deck nothing is drawn", () =>
        {
            CardInstance a = null!;
            var w = Comm(w => { a = Real(w, "p1", "t:Splash", "hand"); Real(w, "p1", Potion, "deck"); Real(w, "p1", Jasmine, "deck"); });
            Play(w, "p1", Communication); Pick1(w, a);
            Check.True(w.P1.Hand.Any(c => c.InstanceId == a.InstanceId), "the chosen Pokemon is still in the hand"); Check.True(!w.P1.Deck.Any(c => c.InstanceId == a.InstanceId), "and not in the deck");
        });
        yield return ("Pokemon Communication: with no Pokemon in the deck the card is still played and discarded, the choice is made, a 'search found nothing' is told, and nothing moves or is shuffled", () =>
        {
            CardInstance a = null!;
            var w = Comm(w => { a = Real(w, "p1", "t:Splash", "hand"); Real(w, "p1", "t:Mid", "hand"); Real(w, "p1", Potion, "deck"); });
            int hand = w.P1.Hand.Count, deck = w.P1.Deck.Count, discard = w.P1.Discard.Count, shuffles = w.Rng.ShuffleCalls; Play(w, "p1", Communication); Check.True(w.S.PendingChoice != null, "the player is asked which Pokemon"); Pick1(w, a);
            Check.Eq(hand, w.P1.Hand.Count, "the hand is unchanged (the Item went to the discard pile)"); Check.Eq(deck, w.P1.Deck.Count); Check.Eq(discard + 1, w.P1.Discard.Count, "Pokemon Communication is discarded");
            Check.Eq(1, w.Log("SearchResolved").Count(), "the empty search is told"); Check.Eq(0, w.Rng.ShuffleCalls - shuffles, "no shuffle");
        });
        yield return ("Pokemon Communication: the Pokemon you pick of two is the one sent", () =>
        {
            CardInstance a = null!, b = null!;
            var w = Comm(w => { a = Real(w, "p1", "t:Splash", "hand"); b = Real(w, "p1", "t:Flame", "hand"); Real(w, "p1", "t:Mid", "deck"); });
            Play(w, "p1", Communication); Pick1(w, b);
            Check.True(w.P1.Deck.Any(c => c.InstanceId == b.InstanceId), "Flame went to the deck"); Check.True(w.P1.Hand.Any(c => c.InstanceId == a.InstanceId), "Splash stayed");
        });
        yield return ("Pokemon Communication: only a Pokemon can be chosen from the hand (a Trainer is not offered); with none in the hand the card cannot be played", () =>
        {
            var w = Comm(w => { Real(w, "p1", Potion, "hand"); Real(w, "p1", "t:Splash", "deck"); });
            var card = Real(w, "p1", Communication, "hand"); w.Engine.RebaselineInvariants();
            Check.Throws<RuleViolation>(() => w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId, null)));
        });
        yield return ("Pokemon Communication: from a FULL hand the switch still works (the sent card makes the room for the drawn one)", () =>
        {
            CardInstance a = null!, drawn = null!;
            var w = Comm(w => { a = Real(w, "p1", "t:Splash", "hand"); for (int i = 0; i < 8; i++) Real(w, "p1", Potion, "hand"); drawn = Real(w, "p1", "t:Flame", "deck"); });
            var card = Real(w, "p1", Communication, "hand"); w.Engine.RebaselineInvariants(); w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId, null)); Pick1(w, a);
            Check.True(w.P1.Hand.Any(c => c.InstanceId == drawn.InstanceId), "the drawn Pokemon is in the hand"); Check.True(w.P1.Deck.Any(c => c.InstanceId == a.InstanceId));
        });
        yield return ("Pokemon Communication: the opponent is not told which Pokemon went back (face down, as May)", () =>
        {
            CardInstance a = null!;
            var w = Comm(w => { a = Real(w, "p1", "t:Splash", "hand"); Real(w, "p1", "t:Mid", "hand"); Real(w, "p1", "t:Flame", "deck"); });
            Play(w, "p1", Communication); Pick1(w, a);
            var seen = w.Log("CardsShuffledIntoDeck").ToList(); Check.Eq(1, seen.Count);
            Check.Eq("p1", (string?)seen[0].Payload["audience"], "the card is told only to its owner"); Check.True(((IEnumerable<string>)seen[0].Payload["redact"]!).Contains("cards"), "and is redacted for everyone else");
        });
        yield return ("SwapWithDeck: refused at load without a canonical `target`, and with a filter key it does not know", () =>
        {
            string Card(string body) => $$"""{ "setId": "x", "setVersion": 1, "cards": [ { "id": "X-1", "name": "T", "cardType": "trainer", "trainer": { "kind": "item", "effects": [ { "type": "SwapWithDeck", {{body}} } ], "text": {} } } ] }""";
            void Load(string body) { var p = Path.GetTempFileName(); File.WriteAllText(p, Card(body)); try { new CardDatabase().LoadSetFile(p); } finally { File.Delete(p); } }
            Check.Throws<InvalidDataException>(() => Load("\"filter\": { \"cardType\": \"pokemon\" }"));
            Check.Throws<InvalidDataException>(() => Load("\"filter\": { \"nonsense\": \"x\" }, \"target\": { \"query\": { \"entity\": \"card\", \"zone\": { \"location\": \"hand\" }, \"owner\": \"self\" }, \"selection\": { \"cardinality\": { \"mode\": \"exactly\", \"value\": 1 }, \"selectionMode\": \"choose\", \"chooser\": \"controller\" } }"));
        });

        foreach (var (match, expectedDraw) in new[] { (true, 1), (false, 0) })
            yield return ($"SwapWithDeck: its Count is {expectedDraw} when {(match ? "a switch happened" : "the deck had no match")} (read by a later effect: Draw 1 per switch)", () =>
            {
                var path = Path.GetTempFileName(); var q = """{ "query": { "entity": "card", "zone": { "location": "hand" }, "owner": "self", "filters": [ { "check": "cardType", "value": "pokemon" } ] }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller", "required": true } }""";
                File.WriteAllText(path, $$"""{ "setId": "x", "setVersion": 1, "cards": [ { "id": "X-1", "name": "Swapper", "cardType": "trainer", "trainer": { "kind": "item", "effects": [ { "type": "SwapWithDeck", "id": "swap", "filter": { "cardType": "pokemon" }, "target": {{q}} }, { "type": "Draw", "amount": 1, "per": { "ref": "swap", "of": "count" } } ], "text": {} } } ] }""");
                World w; try { w = new World(db => { LoadRealCards(db); foreach (var m in new[] { Mon("Dummy", "colorless", 1000), Mon("Splash", "water", 100), Mon("Flame", "fire", 100) }) db.Add(m); db.LoadSetFile(path); }); } finally { File.Delete(path); }
                Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active"); w.P1.Deck.Clear(); var a = Real(w, "p1", "t:Splash", "hand"); Real(w, "p1", Potion, "deck"); Real(w, "p1", Potion, "deck"); if (match) Real(w, "p1", "t:Flame", "deck");
                w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action; int hand = w.P1.Hand.Count;
                var item = Real(w, "p1", "x:X-1", "hand"); w.Engine.RebaselineInvariants(); w.Engine.Act(new PlayTrainerAction("p1", item.InstanceId, null)); Settle(w);
                Check.Eq(hand + expectedDraw, w.P1.Hand.Count, "hand: the switch keeps the size, the Draw adds one only after a switch");
            });

    }
}
