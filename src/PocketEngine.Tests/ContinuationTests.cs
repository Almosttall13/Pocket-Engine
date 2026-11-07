using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Continuations;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>The continuation stack: what is pending is plain data, waits behind choices in the right order, and survives a trip through JSON.</summary>
public static class ContinuationTests
{
    private static AttackDefinition Atk(string id, int? damage, params EffectData[] effects) =>
        new() { Id = id, Cost = new(), Damage = damage, Effects = effects.ToList() };

    /// <summary>The state the engine must be in whenever PerformAction hands control back.</summary>
    private static void AssertConsistent(World w)
    {
        var c = w.S.Continuations;
        Check.Eq(w.S.PendingChoice != null, c.Awaiting != null, "a frame awaits an answer exactly when a choice is pending");
        Check.Eq(0, c.Deferred.Count, "no step-local frames are left behind");
        if (w.S.PendingChoice == null) Check.Eq(0, c.Frames.Count, "nothing is waiting when nothing is pending");
    }

    private static string LogText(World w) =>
        string.Join("\n", w.Events.GetLog().Select(e => e.Seq + " " + e.Type + " " + JsonSerializer.Serialize(e.Payload)));

    /// <summary>A lethal hit with two Benched Pokemon: the promotion is pending, the attack's later effects and the end of the turn wait behind it.</summary>
    private static World KnockoutScenario(bool viaJson)
    {
        var w = new World(db => db.Add(Mon("Sniper", "fire", 100, new() { Atk("kill", 500, E("ApplyStatus", status: "poisoned")) })));
        w.Put("p1", "Sniper", "active");
        w.Put("p2", "Fire", "active"); w.Put("p2", "Water", "bench"); w.Put("p2", "Grass", "bench");
        w.Engine.Act(new AttackAction("p1", "kill"));
        AssertConsistent(w);
        if (viaJson) w.S.Continuations = ContinuationJson.Deserialize(ContinuationJson.Serialize(w.S.Continuations));
        w.Engine.Act(new SubmitChoiceAction("p2", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, w.S.PendingChoice!.Options[1])));
        AssertConsistent(w);
        return w;
    }

    /// <summary>A Trainer whose second effect asks for a choice, with a result recorded by the first and read by the third.</summary>
    private static World PausedTrainerScenario(bool viaJson)
    {
        var w = new World(db => db.Add(Mon("Medic", "fire", 100)).Add(new CardDefinition
        {
            Id = "Triage", Name = "Triage", CardType = CardType.Trainer,
            Trainer = new TrainerDefinition
            {
                Kind = TrainerKind.Item,
                Effects = new() { E("Damage", "activeOpponent", amount: 10, id: "hit"), E("Heal", "chooseOwn", amount: 10), E("ApplyStatus", "ref:hit", status: "poisoned") },
            },
        }));
        w.Put("p1", "Medic", "active"); var b = w.Put("p1", "Fire", "bench"); b.Damage = 30;
        w.Put("p2", "Fire", "active");
        var card = w.Put("p1", "Triage", "hand");
        w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
        AssertConsistent(w);
        Check.True(w.S.PendingChoice != null, "the Heal needs a choice");
        Check.True(w.S.Continuations.Awaiting is EffectsFrame, "the effect list is what waits for the answer");
        if (viaJson) w.S.Continuations = ContinuationJson.Deserialize(ContinuationJson.Serialize(w.S.Continuations));
        w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, b.InstanceId)));
        AssertConsistent(w);
        return w;
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Checkup: two Knockouts that each need a promotion are answered one after the other, and the next turn starts only after both", () =>
        {
            var w = new World();
            var a = w.Put("p1", "Frail", "active"); a.StatusConditions.Add(StatusCondition.Poisoned);
            var b = w.Put("p2", "Frail", "active"); b.StatusConditions.Add(StatusCondition.Poisoned);
            w.Put("p1", "Fire", "bench"); w.Put("p1", "Water", "bench"); w.Put("p2", "Fire", "bench"); w.Put("p2", "Water", "bench");

            w.Engine.Act(new EndTurnAction("p1"));
            Check.Eq("p1", w.S.PendingChoice!.PlayerId);
            Check.Eq(3, w.S.TurnNumber, "no new turn while a promotion is pending");
            AssertConsistent(w);

            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, w.S.PendingChoice!.Options[0])));
            Check.Eq("p2", w.S.PendingChoice!.PlayerId, "the second knockout's promotion is raised once the first is answered");
            Check.Eq(3, w.S.TurnNumber, "still no new turn: p2 has no Active Pokemon yet");
            Check.True(w.P2.Active == null);
            AssertConsistent(w);

            w.Engine.Act(new SubmitChoiceAction("p2", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, w.S.PendingChoice!.Options[0])));
            Check.True(w.S.PendingChoice == null);
            Check.Eq(4, w.S.TurnNumber);
            Check.Eq("p2", w.S.ActivePlayerId);
            Check.True(w.P1.Active != null && w.P2.Active != null);
            Check.Eq(1, w.Log("TurnStarted").Count());
            AssertConsistent(w);
        });

        yield return ("Frames: a lethal attack leaves the promotion awaiting and the rest of the attack waiting as data", () =>
        {
            var w = new World(db => db.Add(Mon("Sniper", "fire", 100, new() { Atk("kill", 500, E("ApplyStatus", status: "poisoned")) })));
            w.Put("p1", "Sniper", "active");
            w.Put("p2", "Fire", "active"); w.Put("p2", "Water", "bench"); w.Put("p2", "Grass", "bench");
            w.Engine.Act(new AttackAction("p1", "kill"));

            var c = w.S.Continuations;
            Check.True(c.Awaiting is PromotionFrame { PlayerId: "p2" });
            Check.Eq(1, c.Frames.Count);
            var after = (EffectsFrame)c.Frames[0];
            Check.Eq(EffectListKind.AttackAfterDamage, after.List.Kind);
            Check.Eq(FollowUpKind.AttackEndTurn, after.FollowUp.Kind);
            Check.True(after.Context.Outcome.DefenderKnockedOut, "the damage step's outcome travels with the frame");
        });

        yield return ("Frames: pausing and resuming through JSON gives exactly the same game as never pausing in between (knockout promotion)", () =>
        {
            Check.Eq(LogText(KnockoutScenario(false)), LogText(KnockoutScenario(true)));
        });

        yield return ("Frames: pausing and resuming through JSON gives exactly the same game as never pausing in between (effect list, recorded results, follow-up discard)", () =>
        {
            var plain = PausedTrainerScenario(false);
            var viaJson = PausedTrainerScenario(true);
            Check.Eq(LogText(plain), LogText(viaJson));
            Check.True(viaJson.P2.Active!.StatusConditions.Contains(StatusCondition.Poisoned), "the third effect still found the Pokemon the first one hit, by its recorded id");
            Check.Eq(1, viaJson.P1.Discard.Count(c => c.DefinitionKey == K("Triage")), "the played card reached the discard pile");
        });

        yield return ("Frames: the stack serializes to JSON and back unchanged", () =>
        {
            var w = new World(db => db.Add(Mon("Sniper", "fire", 100, new() { Atk("kill", 500, E("ApplyStatus", status: "poisoned")) })));
            w.Put("p1", "Sniper", "active");
            w.Put("p2", "Fire", "active"); w.Put("p2", "Water", "bench"); w.Put("p2", "Grass", "bench");
            w.Engine.Act(new AttackAction("p1", "kill"));
            var json = ContinuationJson.Serialize(w.S.Continuations);
            Check.Eq(json, ContinuationJson.Serialize(ContinuationJson.Deserialize(json)));
            Check.True(json.Contains("\"frame\":\"promotion\"") && json.Contains("\"frame\":\"effects\""));
        });

        yield return ("Game over: a game won while work is waiting drops that work, and leaves no choice pending", () =>
        {
            var w = new World();
            var a = w.Put("p1", "Frail", "active"); a.StatusConditions.Add(StatusCondition.Poisoned);
            var b = w.Put("p2", "Frail", "active"); b.StatusConditions.Add(StatusCondition.Poisoned);
            w.Put("p1", "Fire", "bench"); w.Put("p1", "Water", "bench"); w.Put("p2", "Fire", "bench");
            w.P2.Points = 2; // p1's Pokemon is knocked out by poison first: p2 wins on points while p2's own Knockout is still queued
            w.Engine.Act(new EndTurnAction("p1"));
            Check.Eq(GameStatus.Finished, w.S.Status);
            Check.True(w.S.PendingChoice == null && w.S.Continuations.IsEmpty, "nothing is left pending after the game ends");
        });
    }
}
