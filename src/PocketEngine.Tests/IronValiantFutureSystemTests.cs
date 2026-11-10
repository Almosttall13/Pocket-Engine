using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.ReviewedCardTests;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>Iron Valiant's Future System (B3a-027): "attacks used by your Future Pokemon cost 1 less [C] Energy". The real card, next to two synthetic Pokemon that cost CC and differ only in the `future` tag.</summary>
public static class IronValiantFutureSystemTests
{
    private const string Set = """
        { "setId": "q", "setVersion": 1, "cards": [
        { "id": "Fut", "name": "Fut", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 100, "types": ["colorless"], "tags": ["future"], "retreatCost": 1, "abilities": [], "attacks": [ { "id": "a", "name": { "en": "A" }, "cost": ["colorless", "colorless"], "damage": 10, "text": {} } ] } },
        { "id": "Plain", "name": "Plain", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 100, "types": ["colorless"], "retreatCost": 1, "abilities": [], "attacks": [ { "id": "a", "name": { "en": "A" }, "cost": ["colorless", "colorless"], "damage": 10, "text": {} } ] } } ] }
        """;

    private static bool CanAttack(string mon, bool valiantOnBench)
    {
        var w = NewWorld(db => LoadJson(Set, db));
        Real(w, "p1", mon, "active", "grass"); // one Energy for a CC attack
        if (valiantOnBench) Real(w, "p1", "B3a:B3a-027", "bench");
        Real(w, "p1", "t:Striker", "bench"); Real(w, "p2", "t:Striker", "active");
        w.Engine.RebaselineInvariants();
        w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        try { w.Engine.Act(new AttackAction("p1", "a")); return true; } catch (RuleViolation) { return false; }
    }

    public static void RegisterAll()
    {
        Test("Iron Valiant Future System: a Future Pokemon pays one [C] less for its attacks while Iron Valiant is in play; others and the no-Valiant case do not", () =>
        {
            Assert.True(CanAttack("Fut", true), "Future Pokemon, CC attack, one Energy, Iron Valiant on the Bench");
            Assert.True(!CanAttack("Fut", false), "control: without Iron Valiant one Energy is not enough");
            Assert.True(!CanAttack("Plain", true), "a Pokemon that is not Future gets no discount");
        });
    }
}
