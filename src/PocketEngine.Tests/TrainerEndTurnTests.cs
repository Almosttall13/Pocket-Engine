using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>Trainer Coverage - Round 4, G4: `EndTurn` ("Your turn ends", Kiawe). Played, not only loaded: the card does its other effects, lands in the discard pile, and THEN the turn passes.</summary>
public static class TrainerEndTurnTests
{
    private static string File1(string trainerJson) => $$"""{ "setId": "probe", "setVersion": 1, "cards": [ {{trainerJson}} ] }""";
    private static string Card(string id, string kind, string effects) => $$"""{ "id": "{{id}}", "name": "Card {{id}}", "cardType": "trainer", "trainer": { "kind": "{{kind}}", "effects": [ {{effects}} ] } }""";

    private static string Load(string cards)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, File1(cards));
        try { new CardDatabase().LoadSetFile(path); return ""; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
    }

    private static World Play(string cards, string playedId, Action<World>? setup = null)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, File1(cards));
        World w;
        var dummy = new CardDefinition { Id = "Dummy", Name = "Dummy", CardType = CardType.Pokemon, Pokemon = new PokemonDefinition { Hp = 100, Stage = PokemonStage.Basic, Types = new() { "colorless" }, RetreatCost = 1, Attacks = new(), Abilities = new() } };
        try { w = NewWorld(db => { db.Add(dummy); db.LoadSetFile(path); }); } finally { File.Delete(path); }
        foreach (var who in new[] { "p1", "p2" }) { Real(w, who, "t:Dummy", "active"); for (int i = 0; i < 4; i++) Real(w, who, "t:Dummy", "deck"); }
        setup?.Invoke(w);
        var card = Real(w, "p1", "probe:" + playedId, "hand");
        w.Engine.RebaselineInvariants(); w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
        return w;
    }

    private const string Draw1 = """{ "type": "Draw", "amount": 1 }""";
    private const string End = """{ "type": "EndTurn" }""";

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("EndTurn: a Supporter does its effects, goes to the discard pile, and then the turn passes to the opponent", () =>
        {
            var w = Play(Card("E-1", "supporter", Draw1 + ", " + End), "E-1");
            var me = w.S.Players["p1"];
            Check.Eq("p2", w.S.ActivePlayerId, "it is the opponent's turn");
            Check.True(me.Discard.Any(c => c.DefinitionKey == "probe:E-1"), "the card is in the discard pile");
            Check.True(me.Hand.All(c => c.DefinitionKey != "probe:E-1"), "and not in the hand");
        });
        yield return ("EndTurn: an Item with it ends the turn too, and without it the turn goes on", () =>
        {
            Check.Eq("p2", Play(Card("E-2", "item", Draw1 + ", " + End), "E-2").S.ActivePlayerId, "an Item can end the turn");
            Check.Eq("p1", Play(Card("E-3", "item", Draw1), "E-3").S.ActivePlayerId, "the same Item without EndTurn leaves the turn alone");
        });
        yield return ("EndTurn: a Supporter copied by another Supporter (Penny) ends the turn", () =>
        {
            var cards = Card("E-4", "supporter", Draw1 + ", " + End) + ", " + Card("E-5", "supporter", """{ "type": "CopySupporter", "source": "opponentHand" }""");
            var w = Play(cards, "E-5", w => Real(w, "p2", "probe:E-4", "hand"));
            Check.Eq("p2", w.S.ActivePlayerId, "the copied effect's 'your turn ends' happens");
        });
        yield return ("EndTurn: refused unless it is the LAST top-level effect of a Supporter or Item", () =>
        {
            Check.Eq("", Load(Card("E-6", "supporter", Draw1 + ", " + End)), "last: loads");
            Check.True(Load(Card("E-7", "supporter", End + ", " + Draw1)) != "", "not last: refused");
            Check.True(Load(Card("E-8", "supporter", """{ "type": "FlipCoins", "coins": 1, "onHeads": [ { "type": "EndTurn" } ] }""")) != "", "inside a coin flip: refused");
            Check.True(Load(Card("E-9", "tool", End)) != "", "on a Tool: refused");
            Check.True(Load(Card("E-10", "stadium", End)) != "", "on a Stadium: refused");
            Check.True(Load(Card("E-11", "item", """{ "type": "EndTurn", "condition": [{ "subject": "player", "check": "points", "operator": ">=", "value": 1 }] }"""))
                .Contains("EndTurn must be unconditional", StringComparison.Ordinal), "a conditional marker is refused");
        });
        yield return ("EndTurn: refused on a Pokemon's attack", () =>
        {
            var attack = $$"""{ "id": "P-1", "name": "Mon", "cardType": "pokemon", "pokemon": { "hp": 60, "stage": "basic", "types": ["colorless"], "retreatCost": 1, "attacks": [ { "id": "hit", "name": "Hit", "cost": [], "damage": 10, "effects": [ {{End}} ] } ] } }""";
            Check.True(Load(attack) != "", "an attack already ends the turn: refused");
        });
        yield return ("EndTurn: on a Pokemon's Ability it loads only as the last effect of a once-each-turn Ability that the player activates", () =>
        {
            static string Mon(string usage, string effects) => $$"""{ "id": "P-2", "name": "Mon", "cardType": "pokemon", "pokemon": { "hp": 60, "stage": "basic", "types": ["colorless"], "retreatCost": 1, "abilities": [ { "id": "a", "name": "A", {{usage}}, "effects": [ {{effects}} ] } ], "attacks": [] } }""";
            const string once = "\"usage\": \"onceEachTurn\"";
            Check.Eq("", Load(Mon(once, Draw1 + ", " + End)), "last: loads");
            Check.True(Load(Mon(once, End + ", " + Draw1)) != "", "not last: refused");
            Check.True(Load(Mon(once, """{ "type": "FlipCoins", "coins": 1, "onHeads": [ { "type": "EndTurn" } ] }""")) != "", "inside a coin flip: refused");
            Check.True(Load(Mon("\"usage\": \"passive\"", End)) != "", "a passive Ability: refused");
            Check.True(Load(Mon(once + ", \"trigger\": \"onEvolve\"", End)) != "", "a triggered Ability: refused");
        });
    }
}
