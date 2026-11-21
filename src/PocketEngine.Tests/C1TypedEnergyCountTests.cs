using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>`per.filter` on `energyAttached` (Espeon's Brainwave: 20 more damage for each [P] Energy attached to this Pokemon).</summary>
public static class C1TypedEnergyCountTests
{
    private static int Hit(string attack, params string[] energy)
    {
        var w = new World(db => db.LoadSetFile(Path.Combine(World.RepoRoot(), "docs", "cards", "examples", "dual-fusion.json")));
        var me = new CardInstance(w.Db.All().First(d => d.Name == "Typed Counter").Key, "p1"); me.AttachedEnergy.AddRange(energy);
        var foe = new CardInstance(w.Db.All().First(d => d.Name == "Plain Target").Key, "p2");
        w.S.Player("p1").Active = me; w.S.Player("p2").Active = foe; w.Engine.RebaselineInvariants();
        w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        w.Engine.Act(new AttackAction("p1", attack));
        return foe.Damage;
    }

    public static void RegisterAll()
    {
        Test("per.filter on energyAttached: only Energy of the named type is counted", () =>
        {
            Assert.Equal(10, Hit("psy"), "no Energy: the base damage");
            Assert.Equal(50, Hit("psy", "psychic", "psychic", "fire", "water"), "two [P] of four: 10 + 2 x 20");
            Assert.Equal(10, Hit("psy", "fire", "water"), "none of the type");
        });
        Test("per.filter on energyAttached: a list of types counts any of them", () =>
        {
            Assert.Equal(70, Hit("multi", "psychic", "fire", "fire", "water"), "three of four: 10 + 3 x 20");
        });
        Test("per.filter: refused on other counts, other keys and unknown Energy types", () =>
        {
            string Load(string per)
            {
                var path = Path.GetTempFileName();
                File.WriteAllText(path, "{ \"setId\": \"q\", \"setVersion\": 1, \"cards\": [ { \"id\": \"Q\", \"name\": \"Q\", \"cardType\": \"pokemon\", \"pokemon\": { \"stage\": \"basic\", \"hp\": 60, \"types\": [\"fire\"], \"retreatCost\": 1, \"abilities\": [], \"attacks\": [ { \"id\": \"a\", \"name\": { \"en\": \"A\" }, \"cost\": [], \"damage\": 0, \"effects\": [ { \"type\": \"VariableDamage\", \"target\": \"activeOpponent\", \"amount\": 10, \"per\": " + per + " } ], \"text\": {} } ] } } ] }");
                try { new CardDatabase().LoadSetFile(path); return ""; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
            }
            Assert.True(Load("{ \"subject\": \"self\", \"count\": \"energyAttached\", \"filter\": { \"type\": \"psychic\" } }") == "", "the real shape loads");
            Assert.True(Load("{ \"subject\": \"self\", \"count\": \"damage\", \"filter\": { \"type\": \"psychic\" } }") != "", "another count is refused");
            Assert.True(Load("{ \"subject\": \"self\", \"count\": \"energyAttached\", \"filter\": { \"name\": \"x\" } }") != "", "another key is refused");
            Assert.True(Load("{ \"subject\": \"self\", \"count\": \"energyAttached\", \"filter\": { \"type\": \"plasma\" } }") != "", "an unknown Energy type is refused");
        });
    }
}
