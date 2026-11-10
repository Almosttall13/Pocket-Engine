using PocketEngine.Actions;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>The `energyTypesAttached` measure (Set Coverage - Round 3, gap G11): Terapagos ex's Prism Impact, "20 more damage for each type of Energy attached to this Pokemon".</summary>
public static class EnergyTypesMeasureTests
{
    private static string Card(string per) =>
        $$"""{ "setId": "q", "setVersion": 1, "cards": [ { "id": "Q", "name": "Q", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 300, "types": ["colorless"], "retreatCost": 1, "abilities": [], "attacks": [ { "id": "a", "name": { "en": "A" }, "cost": [], "damage": 0, "effects": [ { "type": "VariableDamage", "target": "activeOpponent", "amount": 20, "per": {{per}} } ], "text": {} } ] } } ] }""";

    private const string Per = """{ "subject": "self", "count": "energyTypesAttached" }""";

    private static int Hit(params string[] energy)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, Card(Per));
        var w = new World(db => db.LoadSetFile(path));
        File.Delete(path);
        var key = w.Db.All().First(d => d.Name == "Q").Key;
        var me = new CardInstance(key, "p1"); me.AttachedEnergy.AddRange(energy);
        var foe = new CardInstance(key, "p2");
        w.P1.Active = me; w.P2.Active = foe; w.Engine.RebaselineInvariants();
        w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        w.Engine.Act(new AttackAction("p1", "a"));
        return foe.Damage;
    }

    public static void RegisterAll()
    {
        Test("energyTypesAttached: counts different Energy types, not Energy cards", () =>
        {
            Assert.Equal(0, Hit(), "no Energy");
            Assert.Equal(20, Hit("fire", "fire", "fire"), "three of one type");
            Assert.Equal(60, Hit("fire", "water", "grass", "fire"), "three types over four Energy");
            Assert.Equal(40, Hit("fire", "colorless"), "Colorless is a type of its own");
        });

        Test("energyTypesAttached: loads as a per.count on a Pokemon subject", () =>
        {
            var path = Path.GetTempFileName();
            File.WriteAllText(path, Card(Per));
            try { new CardDatabase().LoadSetFile(path); } finally { File.Delete(path); }
        });
    }
}
