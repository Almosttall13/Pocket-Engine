using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Trainer Coverage - Round 4, U29: Rotom Dex (A3-145) "Look at the top card of your deck. Then, you may shuffle your deck." Built from two small pieces: the `ShuffleDeck` effect, and a `Choose` whose second
/// option has no effects (the "decline" of a "you may"). Played as its real file.
/// </summary>
public static class TrainerRotomDexTests
{
    private const string Dex = "A3:A3-145";

    private static string Load(string effect)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "q", "setVersion": 1, "cards": [ { "id": "Q-2", "name": "Probe", "cardType": "trainer", "trainer": { "kind": "item", "effects": [ {{effect}} ], "text": {} } } ] }""");
        try { new CardDatabase().LoadSetFile(path); return ""; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
    }

    private static CardDefinition Dummy() => new() { Id = "Dummy", Name = "Dummy", CardType = CardType.Pokemon, Pokemon = new PokemonDefinition { Hp = 100, Stage = PokemonStage.Basic, Types = new() { "colorless" }, RetreatCost = 0, Attacks = new(), Abilities = new() } };

    private static World Ready(int deck = 8)
    {
        var w = new World(db => { LoadRealCards(db); db.Add(Dummy()); });
        foreach (var p in new[] { "p1", "p2" }) { Real(w, p, "t:Dummy", "active"); for (int i = 0; i < deck; i++) Real(w, p, "t:Dummy", "deck"); }
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        return w;
    }

    private static void PlayDex(World w) { var c = Real(w, "p1", Dex, "hand"); w.Engine.RebaselineInvariants(); w.Engine.Act(new PlayTrainerAction("p1", c.InstanceId, null)); }
    private static void Answer(World w, string id) => w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, id)));

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Rotom Dex: looks at the top card, then asks whether to shuffle (two options) - nothing is shuffled before the answer", () =>
        {
            var w = Ready(); PlayDex(w);
            Check.Eq(1, w.Log("DeckLooked").Count(), "the top card was looked at"); Check.Eq(1, w.Log("DeckLooked").Select(e => ((PocketEngine.Events.DeckLooked)e.Data!).Count).Single(), "exactly ONE card"); Check.True(w.S.PendingChoice != null, "the player is asked"); Check.Eq(0, w.Log("DeckShuffled").Count(), "no shuffle yet");
            Check.Eq(2, w.Engine.GenerateLegalActions("p1").OfType<SubmitChoiceAction>().Count(), "two answers: shuffle or leave");
        });
        yield return ("Rotom Dex: 'shuffle' shuffles the player's own deck (same cards, same size) and leaves the opponent's deck alone", () =>
        {
            var w = Ready(); Real(w, "p1", "t:Dummy", "hand"); Real(w, "p1", "t:Dummy", "hand"); w.Engine.RebaselineInvariants(); int hand = w.P1.Hand.Count; var order = w.P1.Deck.Select(c => c.InstanceId).ToList(); var mine = order.OrderBy(x => x).ToList(); var theirs = w.P2.Deck.Select(c => c.InstanceId).ToList();
            int calls = w.Rng.ShuffleCalls; PlayDex(w); Answer(w, "shuffle"); Check.Eq(1, w.Rng.ShuffleCalls - calls, "the deck really went through the shuffle"); Check.Eq(hand, w.P1.Hand.Count, "the hand is untouched (only the Dex left it, and the Dex was added to it)");
            Check.Eq(1, w.Log("DeckShuffled").Count(), "one shuffle"); Check.True(mine.SequenceEqual(w.P1.Deck.Select(c => c.InstanceId).OrderBy(x => x)), "the same cards"); Check.True(theirs.SequenceEqual(w.P2.Deck.Select(c => c.InstanceId)), "the opponent's deck is as it was");
            Check.True(w.S.PendingChoice == null, "nothing left to answer");
        });
        yield return ("Rotom Dex: 'leave' does nothing - the deck keeps its order and no shuffle is reported", () =>
        {
            var w = Ready(); var order = w.P1.Deck.Select(c => c.InstanceId).ToList();
            int calls = w.Rng.ShuffleCalls; PlayDex(w); Answer(w, "keep");
            Check.Eq(0, w.Rng.ShuffleCalls - calls, "no shuffle drawn"); Check.Eq(0, w.Log("DeckShuffled").Count()); Check.True(order.SequenceEqual(w.P1.Deck.Select(c => c.InstanceId)), "same order"); Check.True(w.S.PendingChoice == null);
        });
        yield return ("Rotom Dex: the card goes to the discard pile like any Item, after the answer", () =>
        {
            var w = Ready(); PlayDex(w); Answer(w, "keep");
            Check.True(w.P1.Discard.Any(c => w.Db.Get(c.DefinitionKey).Name == "Rotom Dex"));
        });
        yield return ("Rotom Dex: with an empty deck it can still be played and nothing breaks", () =>
        {
            var w = Ready(); w.P1.Deck.Clear(); w.Engine.RebaselineInvariants(); PlayDex(w); if (w.S.PendingChoice != null) Answer(w, "shuffle"); Check.Eq(0, w.P1.Deck.Count);
        });

        yield return ("ShuffleDeck: with no `target` it is the controller's own deck", () =>
        {
            var path = Path.GetTempFileName();
            File.WriteAllText(path, """{ "setId": "q", "setVersion": 1, "cards": [ { "id": "Q-9", "name": "Probe Shuffle", "cardType": "trainer", "trainer": { "kind": "item", "effects": [ { "type": "ShuffleDeck" } ], "text": {} } } ] }""");
            World w; try { w = new World(db => { db.Add(Dummy()); db.LoadSetFile(path); }); } finally { File.Delete(path); }
            foreach (var p in new[] { "p1", "p2" }) { Real(w, p, "t:Dummy", "active"); for (int i = 0; i < 8; i++) Real(w, p, "t:Dummy", "deck"); }
            var c = Real(w, "p1", "q:Q-9", "hand"); w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action; var theirs = w.P2.Deck.Select(x => x.InstanceId).ToList();
            w.Engine.Act(new PlayTrainerAction("p1", c.InstanceId, null));
            Check.Eq("p1", ((PocketEngine.Events.DeckShuffled)w.Log("DeckShuffled").Single().Data!).PlayerId); Check.True(theirs.SequenceEqual(w.P2.Deck.Select(x => x.InstanceId)), "the opponent's deck untouched");
        });

        // ---- load-time contract of the two pieces
        yield return ("Choose: an option with no effects is the 'decline' of a 'you may' and loads", () =>
        {
            Check.Eq("", Load("""{ "type": "Choose", "options": [ { "id": "a", "label": { "en": "Shuffle" }, "effects": [ { "type": "ShuffleDeck", "target": "self" } ] }, { "id": "b", "label": { "en": "Don't" }, "effects": [] } ] }"""));
        });
        yield return ("Choose: when EVERY option is empty the card does nothing at all, so it is refused", () =>
        {
            Check.True(Load("""{ "type": "Choose", "options": [ { "id": "a", "label": { "en": "A" }, "effects": [] }, { "id": "b", "label": { "en": "B" }, "effects": [] } ] }""").Contains("at least one option with an effect"));
        });
        yield return ("ShuffleDeck: reads only `target`; another field is refused", () =>
        {
            Check.Eq("", Load("""{ "type": "ShuffleDeck", "target": "self" }""")); Check.True(Load("""{ "type": "ShuffleDeck", "amount": 3 }""") != "", "amount is not a ShuffleDeck field");
        });
    }
}
