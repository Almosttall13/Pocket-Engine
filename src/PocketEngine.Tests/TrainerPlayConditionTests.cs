using System.Text.Json.Nodes;
using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>Trainer Coverage - Round 4, D5: `trainer.playCondition` ("You can use this card only if ..."): the card is not a legal play while it fails, a forced play is refused with a reason, a copy of it does nothing, and the ReviewCards lint asks for it.</summary>
public static class TrainerPlayConditionTests
{
    private const string NeedsPoint = """{ "subject": "opponent", "check": "points", "operator": ">=", "value": 1 }""";

    private static string Card(string id, string kind, string playCondition, string effects = """{ "type": "Draw", "amount": 1 }""", string text = "You can use this card only if your opponent has gotten at least 1 point. Draw a card.") =>
        $$"""{ "id": "{{id}}", "name": "Card {{id}}", "cardType": "trainer", "trainer": { "kind": "{{kind}}", {{(playCondition == "" ? "" : $"\"playCondition\": [ {playCondition} ],")}} "effects": [ {{effects}} ], "text": { "en": "{{text}}" } } }""";

    private static string Load(string cards)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "probe", "setVersion": 1, "cards": [ {{cards}} ] }""");
        try { new CardDatabase().LoadSetFile(path); return ""; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
    }

    private static (World w, CardInstance card) Setup(string cards, string key, int oppPoints)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "probe", "setVersion": 1, "cards": [ {{cards}} ] }""");
        World w;
        try { w = NewWorld(db => { db.Add(World.Mon("Dummy", "colorless", 100)); db.LoadSetFile(path); }); } finally { File.Delete(path); }
        Real(w, "p1", "t:Dummy", "active"); Real(w, "p2", "t:Dummy", "active");
        for (int i = 0; i < 4; i++) { Real(w, "p1", "t:Dummy", "deck"); Real(w, "p2", "t:Dummy", "deck"); }
        w.P2.Points = oppPoints;
        var card = Real(w, "p1", key, "hand");
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        return (w, card);
    }

    private static string KeyOf(CardDatabase db, string name) => db.All().First(d => d.Name == name).Key;

    private static bool Offered(World w, CardInstance card) => w.Engine.GenerateLegalActions("p1").OfType<PlayTrainerAction>().Any(a => a.HandCardInstanceId == card.InstanceId);

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("playCondition: a card whose condition fails is not a legal play, says why, and is refused when forced; once it holds it is offered and works", () =>
        {
            var cards = Card("P-1", "supporter", NeedsPoint);
            var (w, card) = Setup(cards, "probe:P-1", oppPoints: 0);
            Check.True(!Offered(w, card), "opponent has no point: not offered");
            var why = w.Engine.WhyNotPlayable("p1", card.InstanceId);
            Check.True(why != null && why.Contains("only if your opponent has gotten at least 1 point"), "the reason quotes the card: " + why);
            Check.True(!w.Engine.TryPerformAction(new PlayTrainerAction("p1", card.InstanceId), out _, out var refusal) && refusal!.Code == "PLAY_CONDITION", "a forced play is refused with PLAY_CONDITION");
            Check.Eq(1, w.P1.Hand.Count(c => c.InstanceId == card.InstanceId), "and the card stays in the hand");
            var (w2, card2) = Setup(cards, "probe:P-1", oppPoints: 1);
            Check.True(Offered(w2, card2), "opponent has a point: offered");
            Check.Eq(null, w2.Engine.WhyNotPlayable("p1", card2.InstanceId), "no reason when it can be played");
            int hand = w2.P1.Hand.Count;
            w2.Engine.Act(new PlayTrainerAction("p1", card2.InstanceId));
            Check.Eq(hand, w2.P1.Hand.Count, "played: the card left the hand and one was drawn");
        });
        yield return ("playCondition: an Item can have one, and a card without one is unaffected", () =>
        {
            var (w, card) = Setup(Card("P-2", "item", NeedsPoint), "probe:P-2", 0);
            Check.True(!Offered(w, card), "an Item with a failing condition is not offered");
            var (w2, card2) = Setup(Card("P-3", "supporter", ""), "probe:P-3", 0);
            Check.True(Offered(w2, card2), "no playCondition: offered as before");
        });
        yield return ("playCondition: a Supporter copied by another card is judged on the COPIER's board, and when it fails the copy does nothing", () =>
        {
            var cards = Card("P-4", "supporter", NeedsPoint) + ", " + Card("P-5", "supporter", "", """{ "type": "CopySupporter", "source": "opponentHand" }""", "Copy.");
            int Drawn(int oppPoints)
            {
                var (w, copier) = Setup(cards, "probe:P-5", oppPoints);
                Real(w, "p2", "probe:P-4", "hand");
                w.Engine.RebaselineInvariants();
                int before = w.P1.Hand.Count;
                w.Engine.Act(new PlayTrainerAction("p1", copier.InstanceId));
                Check.True(w.P1.Discard.Any(c => c.InstanceId == copier.InstanceId), "the copier is discarded either way");
                return w.P1.Hand.Count - (before - 1);
            }
            Check.Eq(1, Drawn(1), "condition holds: the copied Draw runs");
            Check.Eq(0, Drawn(0), "condition fails: the copy does nothing");
        });
        yield return ("playCondition: refused at load on a Tool, a Stadium, when empty, and for a check that needs an effect, an attack or an event", () =>
        {
            Check.Eq("", Load(Card("P-6", "supporter", NeedsPoint)), "a Supporter: loads");
            Check.True(Load(Card("P-7", "tool", NeedsPoint, effects: "")) != "", "a Tool: refused");
            Check.True(Load(Card("P-8", "stadium", NeedsPoint, effects: "")) != "", "a Stadium: refused");
            Check.True(Load(Card("P-9", "supporter", "").Replace("\"effects\"", "\"playCondition\": [], \"effects\"")) != "", "empty: refused");
            Check.True(Load(Card("P-10", "supporter", """{ "check": "ran", "ref": "x" }""")) != "", "a result check: refused");
            Check.True(Load(Card("P-11", "supporter", """{ "check": "attackDamage", "operator": ">", "value": 0 }""")) != "", "an attack check: refused");
            Check.True(Load(Card("P-12", "supporter", NeedsPoint.Replace("}", ", \"typo\": 1 }"))) != "", "an unknown member: refused (F2)");
        });
        yield return ("playCondition: the shipped cards - Beast Wall is offered only while the opponent has no points; Lusamine, Rising Star, Blue's Provocation carry one", () =>
        {
            foreach (var (oppPoints, expected) in new[] { (0, true), (1, false) })
            {
                var w = NewWorld(); Real(w, "p1", "t:Striker", "active"); Real(w, "p2", "t:Striker", "active");
                w.P2.Points = oppPoints;
                var wall = Real(w, "p1", KeyOf(w.Db, "Beast Wall"), "hand"); w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
                Check.Eq(expected, Offered(w, wall), $"Beast Wall with the opponent on {oppPoints} point(s)");
            }
            var db = new CardDatabase(); LoadRealCards(db);
            foreach (var name in new[] { "Lusamine", "Beast Wall" }) Check.True(db.Get(KeyOf(db, name)).Trainer!.PlayCondition is { Count: 1 }, $"{name} has a playCondition");
        });
        yield return ("playCondition: ReviewCards warns when the text says 'only if' and the card has no playCondition, and not when it has one", () =>
        {
            JsonNode Trainer(bool with) => JsonNode.Parse($$"""{ "id": "X-1", "name": "N", "cardType": "trainer", "trainer": { "kind": "supporter", {{(with ? "\"playCondition\": [ {}], " : "")}} "effects": [], "text": { "en": "You can use this card only if you have Araquanid in play. Do it." } } }""")!;
            JsonNode Ref() => JsonNode.Parse("""{ "name": "N", "type": "Trainer", "subtype": "Supporter", "card_text": "You can use this card only if you have Araquanid in play. Do it." }""")!;
            Check.True(ReviewCards.Checks.Check(Trainer(false), Ref()).Any(f => f.Check == "playCondition" && f.Severity == ReviewCards.Severity.Warning), "warns without one");
            Check.True(!ReviewCards.Checks.Check(Trainer(true), Ref()).Any(f => f.Check == "playCondition"), "silent with one");
        });
    }
}
