using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>`VariableDamage` with `amounts`, a table indexed by the count (Set Coverage - Round 3, gap G10: Iron Moth's Thermal Gust, "1 heads 20 more, 2 heads 50 more, 3 heads 120 more").</summary>
public static class VariableDamageTableTests
{
    private static string Set(string variable) => $$"""
        { "setId": "q", "setVersion": 1, "cards": [
          { "id": "Gust", "name": "Gust", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 100, "types": ["fire"], "retreatCost": 1, "abilities": [],
            "attacks": [ { "id": "a", "name": { "en": "A" }, "cost": ["colorless"], "damage": 10, "text": {}, "effects": [ { "type": "FlipCoins", "id": "f", "coins": 3 }, {{variable}} ] } ] } },
          { "id": "Foe", "name": "Foe", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 300, "types": ["colorless"], "weakness": "fire", "retreatCost": 1, "abilities": [], "attacks": [] } },
          { "id": "Big", "name": "Big", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 300, "types": ["colorless"], "retreatCost": 1, "abilities": [], "attacks": [] } } ] }
        """;

    private const string Table = """{ "type": "VariableDamage", "target": "self", "amounts": [0, 20, 50, 120], "per": { "ref": "f", "of": "count" } }""";

    private static string? Load(string variable)
    {
        var path = Path.GetTempFileName(); File.WriteAllText(path, Set(variable));
        try { new CardDatabase().LoadSetFile(path); return null; } catch (Exception ex) { return ex.Message.Replace("\n", " | "); } finally { File.Delete(path); }
    }

    private static int Damage(string variable, bool weak, params bool[] coins)
    {
        var path = Path.GetTempFileName(); File.WriteAllText(path, Set(variable));
        var w = new World(db => db.LoadSetFile(path)); File.Delete(path);
        foreach (var c in coins) ((ScriptedRng)w.Rng).Coins.Enqueue(c);
        CardInstance Make(string n, string o) => new(w.Db.All().First(d => d.Name == n).Key, o);
        var me = Make("Gust", "p1"); me.AttachedEnergy.Add("fire"); var foe = Make(weak ? "Foe" : "Big", "p2");
        w.P1.Active = me; w.P2.Active = foe; w.P1.Bench.Add(Make("Gust", "p1")); w.P2.Bench.Add(Make("Gust", "p2")); w.Engine.RebaselineInvariants();
        w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        w.Engine.Act(new AttackAction("p1", "a"));
        return foe.Damage;
    }

    public static void RegisterAll()
    {
        Test("VariableDamage table: the bonus is the entry for the count (none, one, two, three heads)", () =>
        {
            Assert.Equal(10, Damage(Table, false, false, false, false), "no heads: the printed 10 only");
            Assert.Equal(30, Damage(Table, false, false, true, false), "one head: +20");
            Assert.Equal(60, Damage(Table, false, true, true, false), "two heads: +50");
            Assert.Equal(130, Damage(Table, false, true, true, true), "three heads: +120");
        });

        Test("VariableDamage table: the bonus is part of the attack's damage, so weakness (a flat +20) applies to the total, bonus included", () =>
        {
            Assert.Equal(50, Damage(Table, true, false, true, false), "one head: 10 + 20, then +20 weakness");
        });

        Test("VariableDamage table: a count past the end of the table uses the last entry", () =>
        {
            const string Short = """{ "type": "VariableDamage", "target": "self", "amounts": [0, 20], "per": { "ref": "f", "of": "count" } }""";
            Assert.Equal(30, Damage(Short, false, true, true, true), "three heads on a two-entry table: the last entry (20)");
        });

        Test("VariableDamage table: a table needs a `per`, can't be combined with `amount`, and can't be empty or negative", () =>
        {
            Assert.True(Load(Table) == null, "the plain table loads");
            Assert.True(Load("""{ "type": "VariableDamage", "target": "self", "amounts": [0, 20] }""")?.Contains("needs a `per`") == true, "no per");
            Assert.True(Load("""{ "type": "VariableDamage", "target": "self", "amount": 10, "amounts": [0, 20], "per": { "ref": "f", "of": "count" } }""")?.Contains("not both") == true, "amount and amounts");
            Assert.True(Load("""{ "type": "VariableDamage", "target": "self", "amounts": [], "per": { "ref": "f", "of": "count" } }""")?.Contains("is empty") == true, "empty");
            Assert.True(Load("""{ "type": "VariableDamage", "target": "self", "amounts": [0, -20], "per": { "ref": "f", "of": "count" } }""")?.Contains("negative") == true, "negative");
        });
    }
}
