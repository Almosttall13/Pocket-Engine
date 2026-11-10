using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>`AttachEnergy` from the Energy Discard Pile with `energyType: "random"` to a CHOSEN Pokemon (Set Coverage - Round 3, gap G8: Lusamine). Only the Pokemon is a decision; the Energy is drawn.</summary>
public static class RandomEnergyFromDiscardTests
{
    private const string Own1 = """{ "query": { "entity": "pokemon", "zone": { "location": ["active", "bench"] }, "owner": "self" }, "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller" } }""";

    private static string Set(string effect) =>
        $$"""{ "setId": "q", "setVersion": 1, "cards": [ { "id": "Mon", "name": "Mon", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 100, "types": ["colorless"], "retreatCost": 1, "attacks": [], "abilities": [] } }, { "id": "Helper", "name": "Helper", "cardType": "trainer", "trainer": { "kind": "supporter", "effects": [ {{effect}} ], "text": {} } } ] }""";

    private static string Effect(string energy = "\"random\"", int amount = 2) =>
        $$"""{ "type": "AttachEnergy", "target": {{Own1}}, "energyType": {{energy}}, "amount": {{amount}}, "source": "discardPile" }""";

    private static string? Load(string effect)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, Set(effect));
        try { new CardDatabase().LoadSetFile(path); return null; } catch (Exception ex) { return ex.Message; } finally { File.Delete(path); }
    }

    private static (World w, CardInstance active, CardInstance bench, CardInstance card) Table(string effect, params string[] pile)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, Set(effect));
        var w = new World(db => db.LoadSetFile(path));
        File.Delete(path);
        CardInstance Make(string n, string o) => new(w.Db.All().First(d => d.Name == n).Key, o);
        var active = Make("Mon", "p1"); var bench = Make("Mon", "p1"); var card = Make("Helper", "p1");
        w.P1.Active = active; w.P1.Bench.Add(bench); w.P2.Active = Make("Mon", "p2"); w.P1.Hand.Add(card);
        w.P1.EnergyDiscard.AddRange(pile);
        w.Engine.RebaselineInvariants();
        w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        return (w, active, bench, card);
    }

    public static void RegisterAll()
    {
        Test("random Energy from the discard pile: one decision (the Pokemon), then the Energy is drawn without asking", () =>
        {
            var (w, active, bench, card) = Table(Effect(), "fire", "water", "grass");
            w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
            var pending = w.S.PendingChoice!;
            Assert.True(pending != null, "asked which Pokemon");
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(pending!.ContextId, bench.InstanceId)));
            Assert.True(w.S.PendingChoice == null, "no second question about which Energy");
            Assert.Equal(2, bench.AttachedEnergy.Count, "two Energy attached to the chosen Pokemon");
            Assert.Equal(0, active.AttachedEnergy.Count, "none on the other one");
            Assert.Equal(1, w.P1.EnergyDiscard.Count, "the pile lost exactly those two");
            Assert.Equal(3, bench.AttachedEnergy.Count + w.P1.EnergyDiscard.Count, "no Energy created or lost");
        });

        Test("random Energy from the discard pile: a pile with fewer Energy than `amount` attaches what there is; an empty pile attaches nothing", () =>
        {
            var (w, _, bench, card) = Table(Effect(amount: 3), "fire");
            w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, bench.InstanceId)));
            Assert.Equal(1, bench.AttachedEnergy.Count, "the one Energy there was");
            Assert.Equal(0, w.P1.EnergyDiscard.Count, "pile spent");
        });

        Test("random Energy from the discard pile: loads (the old refusal still applies to an unnamed 'any' type)", () =>
        {
            Assert.True(Load(Effect()) == null, "random loads");
            Assert.True(Load(Effect("\"any\"", 1)) != null, "'any' to a chosen Pokemon is still refused (U04)");
            Assert.True(Load(Effect("\"fire\"", 1)) == null, "a named type still loads");
        });
    }
}
