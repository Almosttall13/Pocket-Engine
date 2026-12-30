using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Trainer Coverage - Round 4, G14: the `isMega` check, the `boardSize` player measure and the `bothPlayers` subject. Serena (a random Mega ex from the deck) and Calem
/// (a card for each Mega ex in play, both sides), each played as its real file.
/// </summary>
public static class TrainerMegaCardsTests
{
    private static CardDefinition Mon(string name) => new()
    {
        Id = name, Name = name, CardType = CardType.Pokemon,
        Pokemon = new PokemonDefinition { Hp = 100, Stage = PokemonStage.Basic, Types = new() { "colorless" }, RetreatCost = 1, Attacks = new(), Abilities = new() },
    };

    private static World Table() => NewWorld(db => { foreach (var n in new[] { "Dummy", "Mega Gardevoir ex", "Mega Evolution Fan", "Gardevoir ex", "Megagross ex", "Mega Kangaskhan" }) db.Add(Mon(n)); });
    private static void Ready(World w) { w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action; }

    private static int CalemDraws(Action<World> setup, int deck = 8)
    {
        var w = Table();
        Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active");
        for (int i = 0; i < deck; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
        setup(w);
        var calem = Real(w, "p1", "B2b:B2b-068", "hand"); Ready(w);
        int before = w.P1.Hand.Count - 1;
        w.Engine.Act(new PlayTrainerAction("p1", calem.InstanceId));
        return w.P1.Hand.Count - before;
    }

    private static string Load(string per, string filter = "")
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "probe", "setVersion": 1, "cards": [ { "id": "C-1", "name": "Card", "cardType": "trainer", "trainer": { "kind": "supporter", "effects": [ { "type": "Draw", "target": "self", "per": { {{per}} } } ], "text": { "en": "x" } } } ] }""");
        try { new CardDatabase().LoadSetFile(path); return ""; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
    }

    /// <summary>Plays a synthetic Supporter "draw per {subject} boardSize" (no filter) with 2 Pokemon of mine and 3 of theirs in play; returns the cards drawn.</summary>
    private static int DrawnPer(string subject)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "probe", "setVersion": 1, "cards": [ { "id": "C-1", "name": "Counter", "cardType": "trainer", "trainer": { "kind": "supporter", "effects": [ { "type": "Draw", "target": "self", "per": { "subject": "{{subject}}", "count": "boardSize" } } ], "text": { "en": "x" } } } ] }""");
        World w;
        try { w = NewWorld(db => { db.Add(Mon("Dummy")); db.LoadSetFile(path); }); } finally { File.Delete(path); }
        Real(w, "p1", "t:Dummy", "active"); Real(w, "p1", "t:Dummy", "bench");
        Real(w, "p2", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "bench"); Real(w, "p2", "t:Dummy", "bench");
        for (int i = 0; i < 10; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
        var card = Real(w, "p1", "probe:C-1", "hand"); Ready(w);
        int before = w.P1.Hand.Count - 1;
        w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
        return w.P1.Hand.Count - before;
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("boardSize: counts the Active Spot and the Bench; bothPlayers adds the two sides", () =>
        {
            Check.Eq(2, DrawnPer("player"), "mine: Active + 1 Bench");
            Check.Eq(3, DrawnPer("opponent"), "theirs: Active + 2 Bench");
            Check.Eq(5, DrawnPer("bothPlayers"), "both");
        });

        yield return ("bothPlayers: only `boardSize` can be read from both sides, and a filter only goes with benchSize, boardSize, handSize, discardSize or deckSize", () =>
        {
            Check.Eq("", Load("\"subject\": \"bothPlayers\", \"count\": \"boardSize\""), "unfiltered loads");
            Check.Eq("", Load("\"subject\": \"player\", \"count\": \"boardSize\", \"filter\": { \"isMega\": \"true\" }"), "one side, filtered, loads");
            Check.True(Load("\"subject\": \"bothPlayers\", \"count\": \"handSize\"").Contains("unknown count 'handSize'"), "handSize across both sides is refused");
            Check.True(Load("\"subject\": \"player\", \"count\": \"handSize\", \"filter\": { \"isMega\": \"true\" }").Contains("unknown key 'isMega'"), "a Pokemon-only filter key on handSize is refused (handSize takes cardType, stage, type, name: Polteageist)");
            Check.Eq("", Load("\"subject\": \"player\", \"count\": \"deckSize\", \"filter\": { \"cardType\": \"item\" }"), "a filter on deckSize loads (Porygon-Z)");
            Check.True(Load("\"subject\": \"player\", \"count\": \"points\", \"filter\": { \"cardType\": \"item\" }").Contains("`filter` only applies"), "a filter on points is refused");
            var typo = Load("\"subject\": \"bothPlayers\", \"count\": \"boardSize\", \"filter\": { \"isMegaa\": \"true\" }");
            Check.True(typo.Length > 0, "a misspelt filter key is refused, not read as 'every Pokemon': " + typo);
        });

        yield return ("Calem: draws one card per Mega ex in play, mine and theirs, on the Active Spot and the Bench", () =>
        {
            Check.Eq(0, CalemDraws(_ => { }), "none in play: nothing");
            Check.Eq(1, CalemDraws(w => Real(w, "p1", "t:Mega Gardevoir ex", "bench")), "one of mine on the Bench");
            Check.Eq(3, CalemDraws(w => { Real(w, "p1", "t:Mega Gardevoir ex", "bench"); Real(w, "p2", "t:Mega Gardevoir ex", "bench"); Real(w, "p2", "t:Mega Gardevoir ex", "bench"); }), "one of mine, two of theirs");
        });

        yield return ("Calem: only a Mega ex counts - not a plain ex, not a name that merely contains 'Mega', not a Mega that is not an ex", () =>
        {
            Check.Eq(0, CalemDraws(w => { Real(w, "p1", "t:Gardevoir ex", "bench"); Real(w, "p1", "t:Mega Evolution Fan", "bench"); Real(w, "p2", "t:Megagross ex", "bench"); Real(w, "p2", "t:Mega Kangaskhan", "bench"); }));
        });

        yield return ("Calem: the Active Spot counts, and the deck runs out before the draw does without a fault", () =>
        {
            var w = Table();
            Real(w, "p1", "t:Mega Gardevoir ex", "active"); Real(w, "p2", "t:Mega Gardevoir ex", "active"); Real(w, "p1", "t:Dummy", "deck");
            var calem = Real(w, "p1", "B2b:B2b-068", "hand"); Ready(w);
            w.P1.Deck.Clear(); Real(w, "p1", "t:Dummy", "deck"); w.Engine.RebaselineInvariants();
            w.Engine.Act(new PlayTrainerAction("p1", calem.InstanceId));
            Check.Eq(1, w.P1.Hand.Count, "two to draw, one card in the deck");
        });

        yield return ("Serena: puts a random Mega ex from the deck into the hand, and nothing else", () =>
        {
            var w = Table();
            Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active");
            for (int i = 0; i < 4; i++) Real(w, "p1", "t:Dummy", "deck");
            Real(w, "p1", "t:Gardevoir ex", "deck"); Real(w, "p1", "t:Mega Kangaskhan", "deck"); var mega = Real(w, "p1", "t:Mega Gardevoir ex", "deck");
            var serena = Real(w, "p1", "B1a:B1a-069", "hand"); Ready(w);
            w.Engine.Act(new PlayTrainerAction("p1", serena.InstanceId));
            Check.Eq(1, w.P1.Hand.Count, "one card");
            Check.True(w.P1.Hand.Contains(mega), "the Mega ex");
        });

        yield return ("Serena: with no Mega ex in the deck nothing is found", () =>
        {
            var w = Table();
            Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active");
            Real(w, "p1", "t:Gardevoir ex", "deck"); Real(w, "p1", "t:Dummy", "deck");
            var serena = Real(w, "p1", "B1a:B1a-069", "hand"); Ready(w);
            w.Engine.Act(new PlayTrainerAction("p1", serena.InstanceId));
            Check.Eq(0, w.P1.Hand.Count);
        });
    }
}
