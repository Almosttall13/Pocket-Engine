using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// A distribution (`distribution: "playerChoice"`) on MoveEnergy / AttachEnergy, in composition: the Pokemon that received the Energy is a result a later effect can read (like the same
/// primitive without a distribution), and a field the distribution does not read is refused at load instead of being accepted and ignored. Both were found by the Milestone 3 probes
/// (docs: the energy-manipulation schema, section 1 and 2; the composition plan, section 7).
/// </summary>
public static class DistributedEnergyResultTests
{
    private static string CardJson(string effects) => $$"""
        { "setId": "q", "setVersion": 1, "cards": [ { "id": "PROBE", "name": "Probe", "cardType": "trainer", "trainer": { "kind": "item", "effects": [ {{effects}} ], "text": {} } } ] }
        """;

    private static T WithCard<T>(string effects, Func<string, T> use)
    {
        var path = Path.GetTempFileName(); File.WriteAllText(path, CardJson(effects));
        try { return use(path); } finally { File.Delete(path); }
    }

    private static string? Rejection(string effects) => WithCard(effects, path => { try { new CardDatabase().LoadSetFile(path); return null; } catch (Exception ex) { return ex.Message.Replace("\n", " | "); } });

    private static World Table(string effects) => WithCard(effects, path => new World(db => db.LoadSetFile(path)));

    private static PlayerAction PlayProbe(World w)
    {
        var c = new CardInstance(w.Db.All().First(d => d.Name == "Probe").Key, "p1");
        w.P1.Hand.Add(c); w.Engine.RebaselineInvariants();
        return new PlayTrainerAction("p1", c.InstanceId);
    }

    private static PlayerAction Divide(World w, params (CardInstance to, int n)[] parts) =>
        new SubmitChoiceAction("p1", ChoiceResponse.ForAllocations(w.S.PendingChoice!.ContextId, parts.Where(p => p.n > 0).Select(p => new Candidate(CandidateIds.Pokemon(p.to.InstanceId), p.n))));

    private const string MoveOneFire = """{ "type": "MoveEnergy", "id": "m", "source": "activeSelf", "destination": "benchSelf", "energyType": "fire", "amount": "all", "pool": 1, "distribution": "playerChoice" }""";

    /// <summary>p1: Fire Active with 2 Fire Energy and two Benched Pokemon; p2: Big Active.</summary>
    private static (World W, CardInstance Active, CardInstance First, CardInstance Second) Board(string effects)
    {
        var w = Table(effects);
        var active = w.Put("p1", "Fire", "active", "fire", "fire"); var first = w.Put("p1", "Water", "bench"); var second = w.Put("p1", "Grass", "bench"); w.Put("p2", "Big", "active");
        return (w, active, first, second);
    }

    public static void RegisterAll()
    {
        Test("distributed MoveEnergy: a later effect can read the Pokemon that received the Energy (`of: target`)", () =>
        {
            var (w, _, first, second) = Board($$"""{{MoveOneFire}}, { "type": "Damage", "amount": 40, "target": { "ref": "m", "of": "target" } }""");
            w.Engine.Act(PlayProbe(w));
            Assert.True(w.S.PendingChoice != null, "the controller divides the Energy");
            w.Engine.Act(Divide(w, (second, 1)));
            Assert.Equal(1, second.AttachedEnergy.Count, "it moved to the second");
            Assert.Equal(40, second.Damage, "the effect that read the result hit the Pokemon that got the Energy");
            Assert.Equal(0, first.Damage, "and not the one that did not");
        });

        Test("distributed MoveEnergy: the result survives a save and load while the division is pending", () =>
        {
            var fx = $$"""{{MoveOneFire}}, { "type": "Damage", "amount": 40, "target": { "ref": "m", "of": "target" } }""";
            var (w, _, _, second) = Board(fx);
            w.Engine.Act(PlayProbe(w));
            var (loaded, _, _, _) = Board(fx);
            loaded.Engine.Load(w.Engine.Save());
            Assert.True(loaded.S.PendingChoice != null, "still asked after Load");
            var target = loaded.P1.Bench.First(c => c.InstanceId == second.InstanceId);
            loaded.Engine.Act(Divide(loaded, (target, 1)));
            Assert.Equal(40, target.Damage, "same result in the loaded game");
        });

        Test("distributed MoveEnergy: `of: count` and `ran` still read the number of Energy moved", () =>
        {
            const string fx = $$"""
                {{MoveOneFire}},
                { "type": "Damage", "amount": 20, "target": "activeOpponent", "condition": [ { "subject": "activeSelf", "check": "energyAttached", "operator": "==", "value": { "ref": "m", "of": "count" } } ] },
                { "type": "Damage", "amount": 10, "target": "activeOpponent", "condition": [ { "check": "ran", "ref": "m" } ] }
                """;
            var (w, _, _, second) = Board(fx);
            w.Engine.Act(PlayProbe(w)); w.Engine.Act(Divide(w, (second, 1)));
            Assert.Equal(30, w.P2.Active!.Damage, "1 moved, 1 left on the Active (count 1), and the effect ran");
        });

        Test("distributed AttachEnergy: a later effect can read the Pokemon that received the Energy, as before", () =>
        {
            const string fx = """
                { "type": "AttachEnergy", "id": "a", "target": "benchSelf", "energyType": "fire", "source": "energyZone", "distribution": "playerChoice", "pool": 1 },
                { "type": "Damage", "amount": 40, "target": { "ref": "a", "of": "target" } }
                """;
            var (w, _, first, _) = Board(fx);
            w.Engine.Act(PlayProbe(w)); w.Engine.Act(Divide(w, (first, 1)));
            Assert.Equal(40, first.Damage, "the parity the MoveEnergy path now has");
        });

        Test("distributed MoveEnergy: a numeric `amount` is refused at load (the number to divide is `pool`)", () =>
        {
            var message = Rejection("""{ "type": "MoveEnergy", "source": "activeSelf", "destination": "benchSelf", "energyType": "fire", "amount": 1, "distribution": "playerChoice" }""");
            Assert.True(message != null, "was accepted, and then ignored: the player would be asked to divide every Fire Energy");
            Assert.True(message!.Contains("pool") && message.Contains("amount"), "the message names both fields: " + message);
        });

        Test("distributed AttachEnergy: a numeric `amount` is refused at load too", () =>
        {
            var message = Rejection("""{ "type": "AttachEnergy", "target": "benchSelf", "energyType": "fire", "source": "energyZone", "amount": 2, "distribution": "playerChoice", "pool": 2 }""");
            Assert.True(message != null && message.Contains("pool") && message.Contains("amount"), "refused, naming `pool`: " + message);
        });

        Test("distributed MoveEnergy: `amount: \"all\"` (Lunala) and `pool` still load and are honoured", () =>
        {
            Assert.True(Rejection("""{ "type": "MoveEnergy", "source": "activeSelf", "destination": "benchSelf", "energyType": "fire", "amount": "all", "distribution": "playerChoice" }""") == null, "Lunala's form loads");
            var (w, _, _, _) = Board(MoveOneFire);
            w.Engine.Act(PlayProbe(w));
            Assert.True(w.S.PendingChoice!.Prompt!.Contains("Divide 1 fire"), "`pool: 1` divides one: " + w.S.PendingChoice.Prompt);
        });

        Test("`amount` without a distribution is unchanged: MoveEnergy still moves that many", () =>
        {
            Assert.True(Rejection("""{ "type": "MoveEnergy", "source": "activeSelf", "destination": "benchSelf", "energyType": "fire", "amount": 1 }""") == null, "loads");
        });
    }
}
