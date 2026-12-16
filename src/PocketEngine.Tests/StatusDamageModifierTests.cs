using PocketEngine.Actions;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>`StatusDamageModifier` (Set Coverage - Round 3, gap G5): Nihilego's More Poison, "your opponent's Poisoned Active Pokemon takes 10 more damage from Poison".</summary>
public static class StatusDamageModifierTests
{
    private static string MorePoison(string effect) =>
        $$"""{ "id": "mp", "name": { "en": "More Poison" }, "usage": "passive", "effects": [ {{effect}} ], "text": {} }""";

    private const string Plus10 = """{ "type": "StatusDamageModifier", "binding": "opponent", "status": "poisoned", "amount": 10 }""";

    private static string Mon(string name, string abilities = "") =>
        $$"""{ "id": "{{name}}", "name": "{{name}}", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 200, "types": ["colorless"], "retreatCost": 1, "attacks": [], "abilities": [ {{abilities}} ] } }""";

    private static string File_(string effect) => $$"""{ "setId": "q", "setVersion": 1, "cards": [ {{Mon("Plain")}}, {{Mon("Nihilego", MorePoison(effect))}} ] }""";

    private static string? Load(string effect)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, File_(effect));
        try { new CardDatabase().LoadSetFile(path); return null; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
    }

    /// <summary>p1 has Nihilego (Active, or on the Bench) and p2's Active is `status`; p1 ends its turn and the Checkup runs. Returns (damage on p2's Active, damage on p1's Active).</summary>
    private static (int Foe, int Mine) Checkup(string effect, StatusCondition status, bool poisonMine = false, bool nihilegoBenched = false, int extraNihilego = 0)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, File_(effect));
        var w = new World(db => db.LoadSetFile(path));
        File.Delete(path);
        CardInstance Make(string n, string o) => new(w.Db.All().First(d => d.Name == n).Key, o);
        var nihilego = Make("Nihilego", "p1");
        if (nihilegoBenched) { w.P1.Active = Make("Plain", "p1"); w.P1.Bench.Add(nihilego); } else w.P1.Active = nihilego;
        w.P2.Active = Make("Plain", "p2"); w.P2.Active.StatusConditions.Add(status);
        for (int i = 0; i < extraNihilego; i++) w.P1.Bench.Add(Make("Nihilego", "p1"));
        if (poisonMine) w.P1.Active.StatusConditions.Add(StatusCondition.Poisoned);
        w.P2.Bench.Add(Make("Plain", "p2"));
        w.Engine.RebaselineInvariants();
        w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        w.Engine.Act(new EndTurnAction("p1"));
        return (w.P2.Active!.Damage, w.P1.Active!.Damage);
    }

    public static void RegisterAll()
    {
        Test("StatusDamageModifier: Nihilego makes the opponent's Poison do 20, in play on the Bench as well as Active", () =>
        {
            Assert.Equal(20, Checkup(Plus10, StatusCondition.Poisoned).Foe, "Active Nihilego");
            Assert.Equal(20, Checkup(Plus10, StatusCondition.Poisoned, nihilegoBenched: true).Foe, "Benched Nihilego");
        });

        // Owner's ruling (2026-12-16): +10 for EACH Nihilego in play, so with Mega Victreebel ex's 30 (C2 plan, decision D5) two Nihilego make 50.
        Test("StatusDamageModifier: each Nihilego in play adds its +10 (two make the opponent's Poison 30)", () =>
        {
            Assert.Equal(30, Checkup(Plus10, StatusCondition.Poisoned, extraNihilego: 1).Foe, "Active and Benched Nihilego: 10 + 10 + 10");
            Assert.Equal(40, Checkup(Plus10, StatusCondition.Poisoned, extraNihilego: 2).Foe, "three Nihilego: 10 + 30");
        });

        Test("StatusDamageModifier: binding opponent leaves your own Poisoned Pokemon and a Burn alone", () =>
        {
            Assert.Equal(10, Checkup(Plus10, StatusCondition.Poisoned, poisonMine: true).Mine, "your own Poison stays 10");
            Assert.Equal(20, Checkup(Plus10, StatusCondition.Burned).Foe, "a Burn is 20 with or without it");
        });

        Test("StatusDamageModifier: without the ability the Poison is the ruleset's 10", () =>
        {
            Assert.Equal(10, Checkup("""{ "type": "StatusDamageModifier", "binding": "opponent", "status": "burned", "amount": 10 }""", StatusCondition.Poisoned).Foe, "an effect about Burn does not change Poison");
        });

        Test("StatusDamageModifier: needs a numeric amount and a damaging status", () =>
        {
            Assert.True(Load(Plus10) == null, "Nihilego's shape loads");
            Assert.True(Load("""{ "type": "StatusDamageModifier", "binding": "opponent", "status": "asleep", "amount": 10 }""")?.Contains("poisoned") == true, "asleep deals no damage");
            Assert.True(Load("""{ "type": "StatusDamageModifier", "binding": "opponent", "status": "poisoned" }""")?.Contains("amount") == true, "no amount");
        });
    }
}
