using PocketEngine.Actions;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// The `supporterPlayedThisTurn` player check (Set Coverage - Round 3, gap G6): Silvally's Brave Buddies, "if you played a Supporter card from your hand during this turn".
/// </summary>
public static class SupporterPlayedCheckTests
{
    private static string Card(string condition) =>
        $$"""{ "setId": "q", "setVersion": 1, "cards": [ { "id": "Q", "name": "Q", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 200, "types": ["colorless"], "retreatCost": 1, "abilities": [], "attacks": [ { "id": "a", "name": { "en": "A" }, "cost": [], "damage": 50, "effects": [ { "type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": "self", "amount": 50, "duration": "instant", "condition": [ {{condition}} ] } ], "text": {} } ] } } ] }""";

    private static string? TryLoad(string condition)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, Card(condition));
        try { new CardDatabase().LoadSetFile(path); return null; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
    }

    private static (World w, CardInstance foe) Table(string condition)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, Card(condition));
        var w = new World(db => db.LoadSetFile(path));
        File.Delete(path);
        var me = new CardInstance(w.Db.All().First(d => d.Name == "Q").Key, "p1");
        var foe = new CardInstance(w.Db.All().First(d => d.Name == "Q").Key, "p2");
        w.P1.Active = me; w.P2.Active = foe;
        w.Engine.RebaselineInvariants();
        w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        return (w, foe);
    }

    private static int Hit(World w, CardInstance foe)
    {
        w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        var turn = w.S.TurnNumber; foe.Damage = 0;
        w.Engine.Act(new AttackAction("p1", "a"));
        var dealt = foe.Damage; w.S.TurnNumber = turn; return dealt;
    }

    private const string Played = """{ "subject": "player", "check": "supporterPlayedThisTurn" }""";

    public static void RegisterAll()
    {
        Test("supporterPlayedThisTurn: +50 only when a Supporter was played this turn", () =>
        {
            var (w, foe) = Table(Played);
            Assert.Equal(50, Hit(w, foe), "no Supporter played");
            w.P1.SupportersPlayedThisTurn = 1;
            Assert.Equal(100, Hit(w, foe), "a Supporter was played");
        });

        Test("supporterPlayedThisTurn: a stale counter on the other side's turn reads false (opponent subject)", () =>
        {
            var (w, foe) = Table("""{ "subject": "opponent", "check": "supporterPlayedThisTurn" }""");
            w.P2.SupportersPlayedThisTurn = 1; // left over from p2's own last turn; it is p1's turn now
            Assert.Equal(50, Hit(w, foe), "the opponent's old counter does not count on my turn");
        });

        Test("supporterPlayedThisTurn: value false means no Supporter was played", () =>
        {
            var (w, foe) = Table("""{ "subject": "player", "check": "supporterPlayedThisTurn", "value": false }""");
            Assert.Equal(100, Hit(w, foe), "none played: condition holds");
            w.P1.SupportersPlayedThisTurn = 1;
            Assert.Equal(50, Hit(w, foe), "one played: condition fails");
        });

        Test("supporterPlayedThisTurn: refuses an operator and a non-boolean value", () =>
        {
            Assert.True(TryLoad("""{ "subject": "player", "check": "supporterPlayedThisTurn", "operator": ">=", "value": true }""")?.Contains("takes no `operator`") == true, "operator");
            Assert.True(TryLoad("""{ "subject": "player", "check": "supporterPlayedThisTurn", "value": "supporter" }""")?.Contains("yes/no check") == true, "string value");
            Assert.True(TryLoad(Played) == null, "plain form loads");
        });
    }
}
