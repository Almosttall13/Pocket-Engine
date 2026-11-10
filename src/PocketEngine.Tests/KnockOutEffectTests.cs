using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>The `KnockOut` effect (Set Coverage - Round 3, gap G3): Bewear's Superpowered Hug and Raging Bolt's Baneful Boom, "your opponent's Active Pokemon is Knocked Out".</summary>
public static class KnockOutEffectTests
{
    private const string Shield = """{ "id": "sh", "name": { "en": "Shield" }, "usage": "passive", "effects": [ { "type": "EffectPrevention", "direction": "incoming", "target": "self" } ], "text": {} }""";

    private static string Mon(string name, int points = 1, string abilities = "", string attacks = "") =>
        $$"""{ "id": "{{name}}", "name": "{{name}}", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 100, "types": ["colorless"], "retreatCost": 1, "knockoutPoints": {{points}}, "attacks": [ {{attacks}} ], "abilities": [ {{abilities}} ] } }""";

    private const string Hug = """{ "id": "a", "name": { "en": "Hug" }, "cost": [], "damage": 0, "effects": [ { "type": "KnockOut", "target": "activeOpponent" } ], "text": {} }""";

    private static World Table(bool bench, string foe = "Foe")
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""{ "setId": "q", "setVersion": 1, "cards": [ {{Mon("Bear", attacks: Hug)}}, {{Mon("Foe")}}, {{Mon("FoeEx", 2)}}, {{Mon("Wall", abilities: Shield)}} ] }""");
        var w = new World(db => db.LoadSetFile(path));
        File.Delete(path);
        CardInstance Make(string n, string o) => new(w.Db.All().First(d => d.Name == n).Key, o);
        w.P1.Active = Make("Bear", "p1"); w.P2.Active = Make(foe, "p2");
        if (bench) { w.P2.Bench.Add(Make("Foe", "p2")); w.P2.Bench.Add(Make("Foe", "p2")); } // two, so the owner has a real choice to make
        w.P1.Bench.Add(Make("Foe", "p1"));
        w.Engine.RebaselineInvariants();
        w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        return w;
    }

    public static void RegisterAll()
    {
        Test("KnockOut: the Active Pokemon is Knocked Out for real: a point, the discard pile, no damage, and the owner promotes", () =>
        {
            var w = Table(bench: true);
            var foe = w.P2.Active!;
            w.Engine.Act(new AttackAction("p1", "a"));
            Assert.Equal(1, w.P1.Points, "one point for an ordinary Pokemon");
            Assert.True(w.P2.Discard.Contains(foe), "it is in its owner's discard pile");
            Assert.Equal(0, w.Log("DamageApplied").Count(), "nothing was damage");
            Assert.Equal(1, w.Log("PokemonKnockedOut").Count(), "announced as a Knock Out");
            Assert.True(w.S.PendingChoice is { } pc && pc.PlayerId == "p2", "p2 is asked for a replacement");
        });

        Test("KnockOut: an ex is worth its two points", () =>
        {
            var w = Table(bench: true, foe: "FoeEx");
            w.Engine.Act(new AttackAction("p1", "a"));
            Assert.Equal(2, w.P1.Points, "two points");
        });

        Test("KnockOut: with nothing on the Bench the owner has lost their last Pokemon and the game is over", () =>
        {
            var w = Table(bench: false);
            w.Engine.Act(new AttackAction("p1", "a"));
            Assert.True(w.S.Status == GameStatus.Finished, "the game ended");
            Assert.Equal("p1", w.S.WinnerId, "the attacker wins");
        });

        Test("KnockOut: a Pokemon that prevents effects of attacks is not Knocked Out", () =>
        {
            var w = Table(bench: true, foe: "Wall");
            var wall = w.P2.Active!;
            w.Engine.Act(new AttackAction("p1", "a"));
            Assert.True(w.P2.Active == wall, "still in play");
            Assert.Equal(0, w.P1.Points, "no point");
        });
    }
}
