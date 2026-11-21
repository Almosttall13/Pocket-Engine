using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// New conditions and measures for Dual Fusion (docs/examples/dual-fusion.json): `stadiumInPlay` (Mega Mewtwo X ex's Dual Impact) and the `distinctTypes` player measure (Rising Star).
/// </summary>
public static class C1ConditionTests
{
    private static World Table() => new(db => db.LoadSetFile(Path.Combine(World.RepoRoot(), "docs", "cards", "examples", "dual-fusion.json")));
    private static CardInstance Place(World w, string owner, string name, string zone = "active")
    {
        var c = new CardInstance(w.Db.All().First(d => d.Name == name).Key, owner);
        var p = w.S.Player(owner);
        if (zone == "active") p.Active = c; else p.Bench.Add(c);
        w.Engine.RebaselineInvariants();
        return c;
    }
    private static int Hit(World w, CardInstance foe, string attack)
    {
        w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        var turn = w.S.TurnNumber; foe.Damage = 0;
        w.Engine.Act(new AttackAction("p1", attack));
        var dealt = foe.Damage; w.S.TurnNumber = turn; return dealt;
    }
    private static void SetStadium(World w, string? owner)
    {
        w.S.StadiumInPlay = owner == null ? null : new StadiumInPlay { InstanceId = "stad-1", OwnerId = owner, DefinitionKey = w.Db.All().First(d => d.Name == "Plain Stadium").Key };
        w.Engine.RebaselineInvariants();
    }
    private static string TryLoad(string condition)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "q", "setVersion": 1, "cards": [ { "id": "Q", "name": "Q", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 60, "types": ["fire"], "retreatCost": 1, "abilities": [], "attacks": [ { "id": "a", "name": { "en": "A" }, "cost": [], "damage": 10, "effects": [ { "type": "DamageModifier", "direction": "outgoing", "binding": "instance", "target": "self", "amount": 10, "duration": "instant", "condition": [ {{condition}} ] } ], "text": {} } ] } } ] }""");
        try { new CardDatabase().LoadSetFile(path); return ""; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
    }

    public static void RegisterAll()
    {
        // ---------------------------------------------------------------- stadiumInPlay
        Test("stadiumInPlay (Mega Mewtwo X ex): +40 only while a Stadium is in play, whoever played it", () =>
        {
            var w = Table();
            Place(w, "p1", "Stadium Striker"); var foe = Place(w, "p2", "Weak To Fire");
            Assert.Equal(100, Hit(w, foe, "any-stadium"), "no Stadium: base damage");
            SetStadium(w, "p1"); Assert.Equal(140, Hit(w, foe, "any-stadium"), "your Stadium");
            SetStadium(w, "p2"); Assert.Equal(140, Hit(w, foe, "any-stadium"), "your opponent's Stadium");
            SetStadium(w, null); Assert.Equal(100, Hit(w, foe, "any-stadium"), "the Stadium left play");
        });

        Test("stadiumInPlay: \"own\" asks whose Stadium it is; the subject is the side that is asked about", () =>
        {
            var w = Table();
            Place(w, "p1", "Stadium Striker"); var foe = Place(w, "p2", "Weak To Fire");
            SetStadium(w, "p1");
            Assert.Equal(140, Hit(w, foe, "own-stadium"), "p1 played it: yours");
            Assert.Equal(100, Hit(w, foe, "opp-stadium"), "p1 played it: not your opponent's");
            SetStadium(w, "p2");
            Assert.Equal(100, Hit(w, foe, "own-stadium"), "p2 played it: not yours");
            Assert.Equal(140, Hit(w, foe, "opp-stadium"), "p2 played it: your opponent's");
        });

        Test("stadiumInPlay: `value: false` means NO Stadium is in play", () =>
        {
            var w = Table();
            Place(w, "p1", "Stadium Striker"); var foe = Place(w, "p2", "Weak To Fire");
            Assert.Equal(140, Hit(w, foe, "no-stadium"), "none in play");
            SetStadium(w, "p2");
            Assert.Equal(100, Hit(w, foe, "no-stadium"), "one in play");
        });

        Test("stadiumInPlay: the loader refuses a bad `value` and an `operator`", () =>
        {
            Assert.Equal("", TryLoad("""{ "subject": "player", "check": "stadiumInPlay" }"""), "plain form loads");
            Assert.Equal("", TryLoad("""{ "subject": "opponent", "check": "stadiumInPlay", "value": "own" }"""), "own form loads");
            Assert.Equal("", TryLoad("""{ "subject": "player", "check": "stadiumInPlay", "value": false }"""), "no-Stadium form loads");
            Assert.True(TryLoad("""{ "subject": "player", "check": "stadiumInPlay", "value": "everyone" }""").Contains("stadiumInPlay"), "unknown word refused");
            Assert.True(TryLoad("""{ "subject": "player", "check": "stadiumInPlay", "value": 3 }""").Contains("stadiumInPlay"), "number refused");
            Assert.True(TryLoad("""{ "subject": "player", "check": "stadiumInPlay", "operator": ">=" }""").Contains("operator"), "operator refused");
        });

        // ---------------------------------------------------------------- distinctTypes
        Test("distinctTypes (Rising Star): counts the distinct types over Active and Bench, both types of a dual-type Pokemon", () =>
        {
            var w = Table();
            Place(w, "p1", "Type Counter"); var foe = Place(w, "p2", "Weak To Fire");
            Assert.Equal(20, Hit(w, foe, "count"), "Water/Darkness alone: 2");
            Place(w, "p1", "Fire Friend", "bench");
            Assert.Equal(30, Hit(w, foe, "count"), "plus Fire: 3");
            Place(w, "p1", "Fire Friend", "bench");
            Assert.Equal(30, Hit(w, foe, "count"), "a second Fire Pokemon adds nothing");
            Place(w, "p1", "Grass Friend", "bench");
            Assert.Equal(40, Hit(w, foe, "count"), "plus Grass: 4");
        });

        Test("distinctTypes: counts only the named side, and a condition can compare it (3 or more)", () =>
        {
            var w = Table();
            Place(w, "p1", "Type Counter"); var foe = Place(w, "p2", "Weak To Fire");
            Assert.Equal(10, Hit(w, foe, "star"), "2 types: the +50 does not apply");
            Place(w, "p1", "Fire Friend", "bench");
            Assert.Equal(60, Hit(w, foe, "star"), "3 types: +50");
            Assert.Equal(10, Hit(w, foe, "foe-count"), "the opponent has one type (Colorless): 10");
            Place(w, "p2", "Mono Water", "bench");
            Assert.Equal(20, Hit(w, foe, "foe-count"), "the opponent now has 2 types");
        });

        Test("distinctTypes: the loader accepts the check with a number and refuses a missing one", () =>
        {
            Assert.Equal("", TryLoad("""{ "subject": "player", "check": "distinctTypes", "operator": ">=", "value": 3 }"""));
            Assert.True(TryLoad("""{ "subject": "player", "check": "distinctTypes" }""").Contains("distinctTypes"), "a numeric value is required");
        });
    }
}
