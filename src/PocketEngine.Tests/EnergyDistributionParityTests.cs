using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// The two divided Energy primitives side by side (Milestone 3, plan step 1.3): AttachEnergy and MoveEnergy with `distribution: "playerChoice"`. Where they differ, the difference is pinned here and
/// explained in docs/energy-manipulation-schema.md ("AttachEnergy and MoveEnergy, side by side"); where they must agree, they are tested to.
/// </summary>
public static class EnergyDistributionParityTests
{
    private static string CardJson(string effects) => $$"""
        { "setId": "q", "setVersion": 1, "cards": [ { "id": "PROBE", "name": "Probe", "cardType": "trainer", "trainer": { "kind": "item", "effects": [ {{effects}} ], "text": {} } } ] }
        """;

    private static string? Rejection(string effects)
    {
        var path = Path.GetTempFileName(); File.WriteAllText(path, CardJson(effects));
        try { new CardDatabase().LoadSetFile(path); return null; } catch (Exception ex) { return ex.Message.Replace("\n", " | "); } finally { File.Delete(path); }
    }

    private static World Table(string effects)
    {
        var path = Path.GetTempFileName(); File.WriteAllText(path, CardJson(effects));
        try { return new World(db => db.LoadSetFile(path)); } finally { File.Delete(path); }
    }

    /// <summary>p1: Fire Active with 2 Fire Energy and two Benched Pokemon; p2: Big Active. The probe card is played.</summary>
    private static (World W, CardInstance Active, CardInstance First, CardInstance Second) Played(string effects)
    {
        var w = Table(effects);
        var active = w.Put("p1", "Fire", "active", "fire", "fire"); var first = w.Put("p1", "Water", "bench"); var second = w.Put("p1", "Grass", "bench"); w.Put("p2", "Big", "active");
        var c = new CardInstance(w.Db.All().First(d => d.Name == "Probe").Key, "p1");
        w.P1.Hand.Add(c); w.Engine.RebaselineInvariants();
        w.Engine.Act(new PlayTrainerAction("p1", c.InstanceId));
        return (w, active, first, second);
    }

    private static void Divide(World w, params (CardInstance to, int n)[] parts) =>
        w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForAllocations(w.S.PendingChoice!.ContextId, parts.Where(p => p.n > 0).Select(p => new Candidate(CandidateIds.Pokemon(p.to.InstanceId), p.n)))));

    private static List<string> EnergyEvents(World w) => w.Events.GetLog().Where(e => e.Type is "EnergyAttached" or "EnergyMoved").Select(e => e.Type).ToList();

    private const string Attach = """{ "type": "AttachEnergy", "target": "benchSelf", "energyType": "fire", "source": "energyZone", "distribution": "playerChoice", "pool": {0} }""";
    private const string Move = """{ "type": "MoveEnergy", "source": "activeSelf", "destination": "benchSelf", "energyType": "fire", "amount": "all", "pool": {0}, "distribution": "playerChoice" }""";

    public static void RegisterAll()
    {
        Test("energy parity: a pool of 0 asks nothing and changes nothing on AttachEnergy; MoveEnergy refuses a literal 0 at load (an Attach pool may come from an earlier result and be 0)", () =>
        {
            var (w, _, _, _) = Played(Attach.Replace("{0}", "0"));
            Assert.True(w.S.PendingChoice == null, "no question for nothing to divide");
            Assert.Equal(0, EnergyEvents(w).Count, "and no Energy events");
            var message = Rejection(Move.Replace("{0}", "0"));
            Assert.True(message != null && message.Contains("`pool`"), "MoveEnergy's pool is \"all\" or 1 or more: " + message);
        });

        Test("energy parity: AttachEnergy divides the pool as written; MoveEnergy clamps it to the Energy that can be moved", () =>
        {
            var (a, _, _, _) = Played(Attach.Replace("{0}", "5"));
            Assert.True(a.S.PendingChoice!.Prompt!.Contains("Divide 5 fire"), "new Energy has no limit: " + a.S.PendingChoice.Prompt);
            var (m, _, _, _) = Played(Move.Replace("{0}", "5"));
            Assert.True(m.S.PendingChoice!.Prompt!.Contains("Divide 2 fire"), "only 2 Fire Energy are on the Active: " + m.S.PendingChoice.Prompt);
            var (all, _, _, _) = Played(Move.Replace("{0}", "\"all\""));
            Assert.True(all.S.PendingChoice!.Prompt!.Contains("Divide 2 fire"), "`pool: \"all\"` is everything that can be moved: " + all.S.PendingChoice.Prompt);
        });

        Test("energy parity: AttachEnergy emits one EnergyAttached per unit; MoveEnergy emits one EnergyMoved per receiving Pokemon, with the count", () =>
        {
            var (a, _, first, _) = Played(Attach.Replace("{0}", "2")); Divide(a, (first, 2));
            Assert.Equal(2, first.AttachedEnergy.Count, "both attached to one Pokemon");
            Assert.True(EnergyEvents(a).SequenceEqual(new[] { "EnergyAttached", "EnergyAttached" }), "one event per unit (a `whenever you attach` reaction sees each): " + string.Join(",", EnergyEvents(a)));
            var (m, active, first2, _) = Played(Move.Replace("{0}", "2")); Divide(m, (first2, 2));
            Assert.Equal(2, first2.AttachedEnergy.Count, "both moved to one Pokemon"); Assert.Equal(0, active.AttachedEnergy.Count, "and taken from the source");
            Assert.True(EnergyEvents(m).SequenceEqual(new[] { "EnergyMoved" }), "one event per receiver: " + string.Join(",", EnergyEvents(m)));
            var moved = m.Events.GetLog().Single(e => e.Type == "EnergyMoved");
            Assert.True(System.Text.Json.JsonSerializer.Serialize(moved.Payload).Contains("\"count\":2"), "carrying how many");
        });

        Test("energy parity: Energy moved is conserved (the Energy on the board is the same before and after); Energy attached is new", () =>
        {
            var (m, active, first, second) = Played(Move.Replace("{0}", "2")); Divide(m, (first, 1), (second, 1));
            Assert.Equal(2, active.AttachedEnergy.Count + first.AttachedEnergy.Count + second.AttachedEnergy.Count, "still 2");
            var (a, active2, first2, second2) = Played(Attach.Replace("{0}", "2")); Divide(a, (first2, 1), (second2, 1));
            Assert.Equal(4, active2.AttachedEnergy.Count + first2.AttachedEnergy.Count + second2.AttachedEnergy.Count, "2 on the Active and 2 new");
        });

        Test("energy parity: a divided AttachEnergy never touches the discard pile (so it is refused with `source: discardPile`, which would have created Energy from nothing)", () =>
        {
            var (a, _, first, _) = Played(Attach.Replace("{0}", "2")); a.P1.EnergyDiscard.Add("fire"); var before = a.P1.EnergyDiscard.Count;
            Divide(a, (first, 2));
            Assert.Equal(before, a.P1.EnergyDiscard.Count, "the pile is as it was");
            var message = Rejection("""{ "type": "AttachEnergy", "target": "benchSelf", "energyType": "fire", "source": "discardPile", "distribution": "playerChoice", "pool": 2 }""");
            Assert.True(message != null && message.Contains("Energy Discard Pile"), "refused: " + message);
        });

        Test("energy parity: a divided effect whose target is one Pokemon (activeSelf) does not ask: with one candidate there is nothing to decide", () =>
        {
            var (a, active, _, _) = Played("""{ "type": "AttachEnergy", "target": "activeSelf", "energyType": "fire", "source": "energyZone", "distribution": "playerChoice", "pool": 1 }""");
            Assert.True(a.S.PendingChoice == null, "no question");
            Assert.Equal(3, active.AttachedEnergy.Count, "it went to the only Pokemon");
        });
    }
}
