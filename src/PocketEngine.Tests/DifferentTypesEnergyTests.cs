using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>`AttachEnergy` with `differentTypes: true` (Set Coverage - Round 3, gap G2: Professor Sada). One decision names both the type and the Pokemon; no two chosen pairs share a type.</summary>
public static class DifferentTypesEnergyTests
{
    private const string Set = """
        { "setId": "q", "setVersion": 1, "cards": [
          { "id": "Old", "name": "Old", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 100, "types": ["colorless"], "tags": ["ancient"], "retreatCost": 1, "attacks": [], "abilities": [] } },
          { "id": "New", "name": "New", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 100, "types": ["colorless"], "retreatCost": 1, "attacks": [], "abilities": [] } },
          { "id": "Sada", "name": "Sada", "cardType": "trainer", "trainer": { "kind": "supporter", "effects": [ { "type": "AttachEnergy", "target": "allSelf", "filter": { "tag": "ancient" }, "source": "discardPile", "differentTypes": true, "amount": 3 } ], "text": {} } } ] }
        """;

    private sealed record Table(World W, CardInstance Active, CardInstance Bench, CardInstance Plain, CardInstance Card);

    private static Table Play(params string[] pile)
    {
        var path = Path.GetTempFileName(); File.WriteAllText(path, Set);
        var w = new World(db => db.LoadSetFile(path), new Rng(3)); File.Delete(path);
        CardInstance Make(string n, string o) => new(w.Db.All().First(d => d.Name == n).Key, o);
        var active = Make("Old", "p1"); var bench = Make("Old", "p1"); var plain = Make("New", "p1"); var card = Make("Sada", "p1");
        w.P1.Active = active; w.P1.Bench.Add(bench); w.P1.Bench.Add(plain); w.P2.Active = Make("New", "p2");
        w.P1.Hand.Add(card); w.P1.EnergyDiscard.AddRange(pile); w.Engine.RebaselineInvariants();
        w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
        return new Table(w, active, bench, plain, card);
    }

    private static void Answer(Table t, params (CardInstance to, string type)[] parts) =>
        t.W.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForAllocations(t.W.S.PendingChoice!.ContextId, parts.Select(p => new Candidate(CandidateIds.EnergyAssign(p.to.InstanceId, p.type))))));

    private static bool Refused(Table t, params (CardInstance to, string type)[] parts)
    {
        try { Answer(t, parts); return false; } catch (RuleViolation) { return true; }
    }

    public static void RegisterAll()
    {
        Test("differentTypes (Sada): the player splits 3 different types among the Ancient Pokemon in any way, and a Pokemon without the tag is not offered", () =>
        {
            var t = Play("fire", "fire", "water", "grass", "grass", "psychic");
            var offered = t.W.S.PendingChoice!.Candidates.Select(c => c.Id).ToList();
            Assert.True(offered.All(id => !id.Contains(t.Plain.InstanceId)), "the Pokemon that is not Ancient gets nothing offered");
            Assert.Equal(8, offered.Count, "4 types in the pile x 2 Ancient Pokemon");
            Answer(t, (t.Active, "fire"), (t.Active, "water"), (t.Bench, "grass"));
            Assert.Equal("fire,water", string.Join(",", t.Active.AttachedEnergy.OrderBy(x => x)), "two went to the Active Pokemon");
            Assert.Equal("grass", string.Join(",", t.Bench.AttachedEnergy), "one to the Bench");
            Assert.Equal(3, t.W.P1.EnergyDiscard.Count, "three left the pile: one fire, one grass, one psychic of the six remain as the other fire, grass and psychic");
            Assert.Equal(1, t.W.P1.EnergyDiscard.Count(e => e == "fire"), "only ONE fire left the pile");
        });

        Test("differentTypes (Sada): two Energy of the same type are refused, wherever they go", () =>
        {
            var t = Play("fire", "fire", "water", "grass");
            var before = t.W.S.PendingChoice!.ContextId;
            Assert.True(Refused(t, (t.Active, "fire"), (t.Bench, "fire"), (t.Active, "water")), "the engine refuses the answer");
            Assert.True(t.W.S.PendingChoice != null && t.W.S.PendingChoice.ContextId == before, "the choice stands: the answer was refused");
            Assert.Equal(0, t.Active.AttachedEnergy.Count + t.Bench.AttachedEnergy.Count, "nothing was attached");
        });

        Test("differentTypes (Sada): a pile with fewer types than the card asks for attaches what there is, and the total is not optional", () =>
        {
            var t = Play("fire", "fire", "water");
            Assert.True(t.W.S.PendingChoice != null, "a real choice: which Pokemon gets which");
            Assert.True(Refused(t, (t.Active, "fire")), "one pair is not enough while two types are in the pile");
            Assert.True(t.W.S.PendingChoice != null, "and the choice stands");
            Answer(t, (t.Active, "fire"), (t.Bench, "water"));
            Assert.Equal(1, t.W.P1.EnergyDiscard.Count, "the second fire stays in the pile");
            Assert.Equal(2, t.Active.AttachedEnergy.Count + t.Bench.AttachedEnergy.Count, "two types, two Energy");
        });

        Test("differentTypes (Sada): the choice is generated for the AI (one Pokemon per type), and a one-type, one-Pokemon case asks nothing", () =>
        {
            var t = Play("fire", "water", "grass");
            var act = t.W.Engine.GenerateLegalActions("p1").OfType<SubmitChoiceAction>().First();
            t.W.Engine.Act(act);
            Assert.Equal(3, t.Active.AttachedEnergy.Count + t.Bench.AttachedEnergy.Count, "three different types went on");
            Assert.Equal(3, (t.Active.AttachedEnergy.Concat(t.Bench.AttachedEnergy)).Distinct().Count(), "and they differ");
            var u = Play("fire", "fire");
            Assert.True(u.W.S.PendingChoice != null, "even a single type asks which Pokemon, with two Ancient Pokemon in play");
        });

        Test("differentTypes: the loader needs the discard pile, no distribution, no named type, and a whole amount", () =>
        {
            string Try(string effect)
            {
                var path = Path.GetTempFileName();
                File.WriteAllText(path, $$"""{ "setId": "q", "setVersion": 1, "cards": [ { "id": "S", "name": "S", "cardType": "trainer", "trainer": { "kind": "supporter", "effects": [ {{effect}} ], "text": {} } } ] }""");
                try { new CardDatabase().LoadSetFile(path); return ""; } catch (Exception e) { return e.Message; } finally { File.Delete(path); }
            }
            Assert.Equal("", Try("""{ "type": "AttachEnergy", "target": "allSelf", "source": "discardPile", "differentTypes": true, "amount": 3 }"""));
            Assert.True(Try("""{ "type": "AttachEnergy", "target": "allSelf", "source": "energyZone", "differentTypes": true, "amount": 3 }""").Contains("discardPile"), "needs the pile");
            Assert.True(Try("""{ "type": "AttachEnergy", "target": "allSelf", "source": "discardPile", "differentTypes": true, "amount": 3, "distribution": "playerChoice", "pool": 3 }""").Contains("distribution"), "no distribution");
            Assert.True(Try("""{ "type": "AttachEnergy", "target": "allSelf", "source": "discardPile", "differentTypes": true, "amount": 3, "energyType": "fire" }""").Contains("energyType"), "no named type");
            Assert.True(Try("""{ "type": "AttachEnergy", "target": "allSelf", "source": "discardPile", "differentTypes": true }""").Contains("amount"), "needs an amount");
        });
    }
}
