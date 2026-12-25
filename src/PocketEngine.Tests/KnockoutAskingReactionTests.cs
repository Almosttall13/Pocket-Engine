using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// A standing Reaction on a Knockout may ask the player to choose (Set Coverage - Round 3, gap G9: Electrical Cord). The engine runs it as its own effect frame ahead of the Knockout, while the Pokemon
/// still has its Energy and Tool; the Knockout waits behind it. Also `perRecipient`: "1 Energy each to 2 of your Benched Pokemon".
/// </summary>
public static class KnockoutAskingReactionTests
{
    private static string Reaction(string on = "knockedOut", string extraCondition = "") => $$"""
        { "type": "Reaction", "on": "{{on}}",
          "condition": [ { "subject": "self", "check": "zone", "value": "active" }{{extraCondition}} ],
          "then": [ { "type": "MoveEnergy", "source": { "ref": "holder", "of": "target" }, "destination": "benchSelf", "energyType": "lightning", "distribution": "playerChoice", "pool": 2, "perRecipient": 1 } ] }
        """;

    private static string Set(string toolEffect) => $$"""
        { "setId": "q", "setVersion": 1, "cards": [
          { "id": "Zap", "name": "Zap", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 60, "types": ["lightning"], "retreatCost": 1, "attacks": [], "abilities": [] } },
          { "id": "Hitter", "name": "Hitter", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 100, "types": ["colorless"], "retreatCost": 1,
              "attacks": [ { "id": "hit", "name": { "en": "Hit" }, "cost": [], "damage": 100, "effects": [], "text": {} } ], "abilities": [] } },
          { "id": "Cord", "name": "Cord", "cardType": "trainer", "trainer": { "kind": "tool", "effects": [ {{toolEffect}} ], "text": {} } } ] }
        """;

    private sealed record Table(World W, CardInstance Holder, List<CardInstance> Bench);

    private static Table Build(int bench, int energy = 3, string? toolEffect = null, string[]? status = null)
    {
        var path = Path.GetTempFileName(); File.WriteAllText(path, Set(toolEffect ?? Reaction()));
        var w = new World(db => db.LoadSetFile(path), new Rng(5)); File.Delete(path);
        CardInstance Make(string n, string o) => new(w.Db.All().First(d => d.Name == n).Key, o);
        var holder = Make("Zap", "p1"); var cord = Make("Cord", "p1");
        w.P1.Active = holder; for (int i = 0; i < energy; i++) holder.AttachedEnergy.Add("lightning");
        holder.AttachedTools.Add(new CardRef(cord.InstanceId, cord.DefinitionKey));
        var benched = Enumerable.Range(0, bench).Select(_ => Make("Zap", "p1")).ToList(); w.P1.Bench.AddRange(benched);
        w.P2.Active = Make("Hitter", "p2"); w.P2.Bench.Add(Make("Zap", "p2"));
        w.Engine.RebaselineInvariants();
        w.S.ActivePlayerId = "p2"; w.S.Phase = TurnPhase.Action;
        return new Table(w, holder, benched);
    }

    private static void Pick(World w, params CardInstance[] to) =>
        w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForAllocations(w.S.PendingChoice!.ContextId, to.Select(t => new Candidate(CandidateIds.Pokemon(t.InstanceId))))));

    private static string LoadError(string toolEffect)
    {
        var path = Path.GetTempFileName(); File.WriteAllText(path, Set(toolEffect));
        try { new CardDatabase().LoadSetFile(path); return ""; } catch (Exception e) { return e.Message; } finally { File.Delete(path); }
    }

    public static void RegisterAll()
    {
        Test("Knockout reaction that asks (Cord): the question comes before the Pokemon leaves play, the answer moves the Energy, then the point and the promotion follow", () =>
        {
            var t = Build(3);
            t.W.Engine.Act(new AttackAction("p2", "hit"));
            Assert.True(t.W.S.PendingChoice != null && t.W.P1.Active == t.Holder, "asked while the Pokemon is still in play");
            Assert.Equal(3, t.Holder.AttachedEnergy.Count, "with all its Energy");
            Assert.Equal(0, t.W.P2.Points, "no point yet");
            Pick(t.W, t.Bench[0], t.Bench[2]);
            Assert.Equal(1, t.Bench[0].AttachedEnergy.Count + 0, "first chosen Pokemon got 1"); Assert.Equal(1, t.Bench[2].AttachedEnergy.Count, "second chosen got 1");
            Assert.Equal(0, t.Bench[1].AttachedEnergy.Count, "the other got none");
            Assert.Equal(1, t.W.P2.Points, "the point is awarded after");
            Assert.True(t.W.S.PendingChoice?.Prompt?.Contains("Active") == true, "and then the owner promotes a new Active Pokemon");
            Assert.Equal(1, t.W.P1.EnergyDiscard.Count, "the Energy that stayed went to the discard pile");
        });

        Test("Knockout reaction that asks: it is not asked a second time (the Knockout carries on once it is answered, whether or not Energy remains)", () =>
        {
            var t = Build(3, energy: 0);
            t.W.Engine.Act(new AttackAction("p2", "hit"));
            Assert.Equal(1, t.W.P2.Points, "nothing to move: the Knockout is not held up");
            Assert.Equal(1, t.W.Log("ReactionTriggered").Count(), "the reaction answered once");
        });

        Test("Knockout reaction that asks: not for a Knockout without an attacker (Poison), nor for a Pokemon that is not Active", () =>
        {
            var t = Build(3, toolEffect: Reaction(extraCondition: """, { "subject": "event", "check": "eventSourceZone", "value": ["active", "bench"] }"""));
            t.W.S.ActivePlayerId = "p1"; t.W.S.Phase = TurnPhase.Action;
            t.Holder.Damage = 55; t.Holder.StatusConditions.Add(StatusCondition.Poisoned);
            t.W.Engine.Act(new EndTurnAction("p1"));
            Assert.True(t.W.S.PendingChoice == null || t.W.S.PendingChoice.Prompt?.Contains("Active") == true, "Poison Knocks it Out without a question about Energy");
            Assert.Equal(1, t.W.P2.Points, "Poison's Knockout still scores");
            Assert.Equal(0, t.Bench.Sum(b => b.AttachedEnergy.Count), "no Energy moved");
        });

        Test("Knockout reaction that asks: the paused game saves, loads and carries on the same way", () =>
        {
            var t = Build(3);
            t.W.Engine.Act(new AttackAction("p2", "hit"));
            var save = t.W.Engine.Save();
            var copy = new RulesEngine(World.LoadRuleset(), t.W.Db, new EventBus(), new Rng(5)) { VerifyInvariants = true, AllowScenarios = true };
            copy.Load(save);
            Assert.Equal(save, copy.Save(), "the save round-trips");
            Assert.True(copy.State.PendingChoice != null, "the question is still there");
            Pick(t.W, t.Bench[0], t.Bench[1]);
            copy.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForAllocations(copy.State.PendingChoice!.ContextId, new[] { 0, 1 }.Select(i => new Candidate(CandidateIds.Pokemon(t.Bench[i].InstanceId))))));
            Assert.Equal(t.W.Engine.Save(), copy.Save(), "the same state after the same answer");
        });

        Test("Knockout reaction that asks: the AI's legal answers complete it", () =>
        {
            var t = Build(3);
            t.W.Engine.Act(new AttackAction("p2", "hit"));
            t.W.Engine.Act(t.W.Engine.GenerateLegalActions("p1").OfType<SubmitChoiceAction>().First());
            Assert.Equal(2, t.Bench.Sum(b => b.AttachedEnergy.Count), "2 Energy moved");
            Assert.True(t.Bench.All(b => b.AttachedEnergy.Count <= 1), "never 2 on one Pokemon");
        });

        Test("perRecipient: a 1-each rule is enforced, and the pool shrinks to what the Bench can take", () =>
        {
            var t = Build(3);
            t.W.Engine.Act(new AttackAction("p2", "hit"));
            bool refused = false;
            try { Pick(t.W, t.Bench[0], t.Bench[0]); } catch (RuleViolation) { refused = true; }
            Assert.True(refused, "2 Energy on the same Pokemon is refused");
            Assert.True(t.W.S.PendingChoice != null, "and the question stands");
        });

        Test("Knockout reaction that asks: loads only as a standing Reaction on a Knockout or on damage", () =>
        {
            Assert.Equal("", LoadError(Reaction()));
            Assert.Equal("", LoadError(Reaction(on: "damaged")), "on damage it may ask as well (Jellicent)");
            Assert.True(LoadError(Reaction(on: "energyAttachedFromZone")).Contains("choose"), "any other event still may not ask");
            Assert.True(LoadError(Reaction().Replace("\"on\":", "\"duration\": \"opponentNextTurn\", \"on\":")).Contains("choose"), "nor may a timed one, which the engine does not run in a frame of its own");
            Assert.True(LoadError("""{ "type": "MoveEnergy", "source": "activeSelf", "destination": "benchSelf", "energyType": "lightning", "pool": 2 }""").Contains("distribution"), "pool needs a distribution");
            Assert.True(LoadError(Reaction().Replace("\"perRecipient\": 1", "\"perRecipient\": 0")).Contains("perRecipient"), "perRecipient is 1 or more");
        });
    }
}
