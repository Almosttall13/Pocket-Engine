using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>The `handCount:<name>` player measure (Vespiquen's Honey Rush: 50 damage for each Sweet Honey in your hand).</summary>
public static class C1HandCountTests
{
    private static World Table() => new(db => db.LoadSetFile(Path.Combine(World.RepoRoot(), "docs", "cards", "examples", "dual-fusion.json")));
    private static World? _last;
    private static int Rush(int honey, int others, bool opponentHoney = false)
    {
        var w = Table(); _last = w;
        w.S.Player("p1").Active = new CardInstance(w.Db.All().First(d => d.Name == "Honey Rusher").Key, "p1");
        var foe = new CardInstance(w.Db.All().First(d => d.Name == "Plain Target").Key, "p2");
        w.S.Player("p2").Active = foe;
        var honeyKey = w.Db.All().First(d => d.Name == "Sweet Honey").Key;
        var otherKey = w.Db.All().First(d => d.Name == "Plain Stadium").Key;
        w.S.Player("p1").Hand.Clear();
        for (int i = 0; i < honey; i++) w.S.Player("p1").Hand.Add(new CardInstance(honeyKey, "p1"));
        for (int i = 0; i < others; i++) w.S.Player("p1").Hand.Add(new CardInstance(otherKey, "p1"));
        if (opponentHoney) w.S.Player("p2").Hand.Add(new CardInstance(honeyKey, "p2"));
        w.Engine.RebaselineInvariants();
        w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        w.Engine.Act(new AttackAction("p1", "rush"));
        return foe.Damage;
    }

    public static void RegisterAll()
    {
        Test("handCount: 50 damage for each Sweet Honey in your hand", () =>
        {
            Assert.Equal(0, Rush(0, 3), "none in hand");
            Assert.Equal(50, Rush(1, 2), "one");
            Assert.Equal(150, Rush(3, 1), "three, other cards ignored");
        });
        Test("handCount: only your own hand counts", () => Assert.Equal(100, Rush(2, 0, opponentHoney: true), "opponent's Sweet Honey is not counted"));
        Test("Honey Rush: every Sweet Honey in hand is revealed to both players, and only those", () =>
        {
            Rush(2, 3);
            var ev = _last!.Log("CardsRevealed").Single();
            var data = (CardsRevealed)ev.Data!;
            Assert.Equal("p1", data.PlayerId, "the attacker's hand");
            Assert.Equal(2, data.Count, "two Sweet Honey shown, the other three cards stay hidden");
            Assert.Equal(5, _last.S.Player("p1").Hand.Count, "nothing moved");
        });
        Test("Honey Rush: with no Sweet Honey the reveal shows nothing and the attack does 0", () =>
        {
            Assert.Equal(0, Rush(0, 2), "no damage");
            Assert.Equal(0, ((CardsRevealed)_last!.Log("CardsRevealed").Single().Data!).Count, "nothing to reveal");
        });
        Test("handCount: an empty name is refused at load", () =>
        {
            var path = Path.GetTempFileName();
            File.WriteAllText(path, """{ "setId": "q", "setVersion": 1, "cards": [ { "id": "Q", "name": "Q", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 60, "types": ["fire"], "retreatCost": 1, "abilities": [], "attacks": [ { "id": "a", "name": { "en": "A" }, "cost": [], "damage": 0, "effects": [ { "type": "VariableDamage", "target": "activeOpponent", "amount": 10, "per": { "subject": "player", "count": "handCount:" } } ], "text": {} } ] } } ] }""");
            string err = ""; try { new CardDatabase().LoadSetFile(path); } catch (Exception ex) { err = ex.Message; } finally { File.Delete(path); }
            Assert.True(err != "", "a missing card name is refused");
        });
    }
}
