using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Util;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>`AttachEnergy` from the Energy Zone with `energyType: "random"` (Set Coverage - Round 3, gap G13: Sableye's Jeweled Gift). The engine draws one of the eight Energy types, once per Energy attached.</summary>
public static class RandomEnergyFromZoneTests
{
    private static readonly string[] Eight = { "grass", "fire", "water", "lightning", "psychic", "fighting", "darkness", "metal" };

    private static string Set(int amount) => $$"""
        { "setId": "q", "setVersion": 1, "cards": [
          { "id": "Mon", "name": "Mon", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 100, "types": ["colorless"], "retreatCost": 1, "attacks": [], "abilities": [] } },
          { "id": "Helper", "name": "Helper", "cardType": "trainer", "trainer": { "kind": "supporter", "effects": [ { "type": "AttachEnergy", "target": "activeSelf", "energyType": "random", "amount": {{amount}}, "source": "energyZone" } ], "text": {} } } ] }
        """;

    /// <summary>Plays the Helper `times` times, each on a fresh table, and returns every Energy type that came out of the zone.</summary>
    private static List<string> Draw(int amount, int times, long seedStart = 1)
    {
        var all = new List<string>();
        for (int i = 0; i < times; i++)
        {
            var path = Path.GetTempFileName(); File.WriteAllText(path, Set(amount));
            var w = new World(db => db.LoadSetFile(path), new Rng(seedStart + i)); File.Delete(path);
            CardInstance Make(string n, string o) => new(w.Db.All().First(d => d.Name == n).Key, o);
            var active = Make("Mon", "p1"); var card = Make("Helper", "p1");
            w.P1.Active = active; w.P2.Active = Make("Mon", "p2"); w.P1.Hand.Add(card); w.Engine.RebaselineInvariants();
            w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
            w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
            Assert.Equal(amount, active.AttachedEnergy.Count, "the amount that was asked for is attached");
            all.AddRange(active.AttachedEnergy);
        }
        return all;
    }

    public static void RegisterAll()
    {
        Test("random Energy from the Energy Zone: always one of the eight producible types, and over many draws every one of them comes up", () =>
        {
            var drawn = Draw(1, 160);
            Assert.True(drawn.All(Eight.Contains), "only G R W L P F D M: " + string.Join(",", drawn.Distinct()));
            Assert.Equal(8, drawn.Distinct().Count(), "all eight types appear in 160 draws");
        });

        Test("random Energy from the Energy Zone: each Energy of `amount` is its own draw (two Energy are not always the same type)", () =>
        {
            var drawn = Draw(2, 60);
            int differing = Enumerable.Range(0, 60).Count(i => drawn[2 * i] != drawn[2 * i + 1]);
            Assert.True(differing > 20 && differing < 60, $"the two Energy of one play differ in most plays, but not all ({differing} of 60)");
        });

        Test("random Energy from the Energy Zone: the same seed gives the same Energy (replay-stable)", () =>
        {
            Assert.True(Draw(2, 10, seedStart: 7).SequenceEqual(Draw(2, 10, seedStart: 7)), "same seeds, same draws");
        });
    }
}
