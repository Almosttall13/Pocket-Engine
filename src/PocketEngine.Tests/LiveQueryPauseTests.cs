using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Model;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// Target queries read the LIVE game (a filter such as `playedThisTurn` asks about the table as it is), since the Dual Fusion work. A paused effect is re-run from its first line
/// once the answer arrives (docs/continuations.md, "resume equivalence"), so such a query must give the same candidates before and after the pause, and after a save and a load in between.
/// Quick-Grow Extract's "not on a Pokemon put into play this turn" is the real card shape; here it is reduced to a Heal so that the answer is easy to see.
/// </summary>
public static class LiveQueryPauseTests
{
    private const string Set = """
    { "setId": "q", "setVersion": 1, "cards": [ { "id": "Q-1", "name": "Fresh Heal", "cardType": "trainer", "trainer": { "kind": "item", "effects": [
      { "type": "Heal", "amount": 20, "target": { "query": { "entity": "pokemon", "zone": { "location": ["active", "bench"] }, "owner": "self",
          "filters": [ { "check": "playedThisTurn", "negate": true } ] },
        "selection": { "cardinality": { "mode": "exactly", "value": 1 }, "selectionMode": "choose", "chooser": "controller", "prompt": "Choose a Pokemon that was not put into play this turn" } } } ],
      "text": {} } } ] }
    """;

    private static string _path = "";
    private static World Table(out CardInstance item, out CardInstance fresh)
    {
        if (_path == "" || !File.Exists(_path)) { _path = Path.Combine(Path.GetTempPath(), $"live-query-{Environment.ProcessId}.json"); File.WriteAllText(_path, Set); }
        var w = new World(db => db.LoadSetFile(_path));
        w.S.TurnNumber = 4;
        var active = w.Put("p1", "Fire", "active"); var water = w.Put("p1", "Water", "bench"); fresh = w.Put("p1", "Grass", "bench");
        active.TurnPlayed = 1; water.TurnPlayed = 2; fresh.TurnPlayed = w.S.TurnNumber; // the Grass was put into play this turn
        foreach (var mon in new[] { active, water, fresh }) mon.Damage = 40;
        w.Put("p2", "Fire", "active");
        item = new CardInstance(w.Db.All().First(d => d.Name == "Fresh Heal").Key, "p1"); w.P1.Hand.Add(item);
        w.Engine.RebaselineInvariants();
        w.S.ActivePlayerId = "p1"; w.S.Phase = TurnPhase.Action;
        return w;
    }

    public static void RegisterAll()
    {
        Test("live query: a `playedThisTurn` target offers only the Pokemon that were not just put into play, and a refused answer leaves the choice open", () =>
        {
            var w = Table(out var item, out var fresh);
            w.Engine.Act(new PlayTrainerAction("p1", item.InstanceId));
            var pending = w.S.PendingChoice!;
            Assert.Equal(2, pending.Candidates.Count, "the Active and the older Benched Pokemon, not the one just played");
            Assert.True(pending.Candidates.All(c => !c.Id.Contains(fresh.InstanceId)), "the fresh Pokemon is not offered");
            Check.Throws<RuleViolation>(() => w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForSelected(pending.ContextId, new[] { new PocketEngine.Targeting.Candidate($"pokemon:{fresh.InstanceId}") }))));
            Assert.True(w.S.PendingChoice != null, "still asked");
        });

        Test("live query: asking, saving, loading into another engine and answering there ends exactly like answering at once", () =>
        {
            // The game that never stops: answer the moment the question is asked.
            var straight = Table(out var itemA, out _);
            straight.Engine.Act(new PlayTrainerAction("p1", itemA.InstanceId));
            var pickA = straight.S.PendingChoice!.Candidates.Last();
            straight.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForSelected(straight.S.PendingChoice.ContextId, new[] { pickA })));

            // The game that is saved while the question is open, loaded elsewhere, and answered there.
            var first = Table(out var itemB, out _);
            first.Engine.Act(new PlayTrainerAction("p1", itemB.InstanceId));
            var save = first.Engine.Save();
            var second = Table(out _, out _);
            second.Engine.Load(save);
            var pending = second.S.PendingChoice!;
            Assert.Equal(first.S.PendingChoice!.ContextId, pending.ContextId, "the same question");
            Assert.True(first.S.PendingChoice.Candidates.Select(c => c.Id).SequenceEqual(pending.Candidates.Select(c => c.Id)), "the same candidates after the load");
            second.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForSelected(pending.ContextId, new[] { pending.Candidates.Last() })));

            Assert.Equal(straight.Engine.Save(), second.Engine.Save(), "the whole game, RNG position included, is the same");
        });

        Test("live query: the answer is read against the table as it is when it arrives (the same turn), so a Pokemon that stops being 'new' is not a different question", () =>
        {
            // Nothing can run between the question and the answer (frames wait for a choice), so the turn number cannot move; this pins that the query is evaluated for the
            // turn the effect started in: a save taken at the question and loaded in a game that is otherwise identical offers the same candidates.
            var w = Table(out var item, out var fresh);
            w.Engine.Act(new PlayTrainerAction("p1", item.InstanceId));
            var ids = w.S.PendingChoice!.Candidates.Select(c => c.Id).ToList();
            var save = w.Engine.Save();
            var again = Table(out _, out _); again.Engine.Load(save);
            Assert.True(again.S.PendingChoice!.Candidates.Select(c => c.Id).SequenceEqual(ids), "same candidates");
            Assert.Equal(w.S.TurnNumber, again.S.TurnNumber, "same turn");
            Assert.True(again.S.Player("p1").Bench.First(b => b.InstanceId == fresh.InstanceId).TurnPlayed == w.S.TurnNumber, "TurnPlayed travels in the save");
        });
    }
}
