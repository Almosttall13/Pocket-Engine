using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>
/// Concede: a player gives up and the other player wins at once (win reason `concede`). Admitted on either player's turn, while a choice is pending (whoever's it is) and during
/// setup; refused once the game is over; not a legal action an agent is offered; and recorded, saved and replayed like any other action.
/// </summary>
public static class ConcedeTests
{
    /// <summary>p1 (to move) can Knock Out p2's Active with 2 Benched Pokemon behind it: after the attack p2 owes a promotion, a choice pending.</summary>
    private static World PromotionPending()
    {
        var w = new World(db => db.Add(Mon("Striker", "fire", 100, new() { new() { Id = "hit", Cost = new(), Damage = 500, Effects = new() } })));
        w.Put("p1", "Striker", "active");
        w.Put("p2", "Water", "active"); w.Put("p2", "Fire", "bench"); w.Put("p2", "Water", "bench");
        w.Engine.Act(new AttackAction("p1", "hit"));
        Check.True(w.S.PendingChoice != null, "setup of the test: a promotion is pending");
        Check.Eq("p2", w.S.PendingChoice!.PlayerId);
        return w;
    }

    private static World Plain()
    {
        var w = new World();
        w.Put("p1", "Fire", "active"); w.Put("p2", "Water", "active");
        return w;
    }

    private static void AssertConceded(World w, string loser)
    {
        var winner = loser == "p1" ? "p2" : "p1";
        Check.Eq(GameStatus.Finished, w.S.Status);
        Check.Eq(winner, w.S.WinnerId);
        Check.Eq(WinReason.Concede, w.S.WinReason);
        Check.False(w.S.IsDraw, "a concede is never a draw");
        Check.True(w.S.PendingChoice == null && w.S.Continuations.IsEmpty, "nothing is left waiting");
        var ended = w.Log("GameEnded").Single();
        Check.Eq(winner, (string)ended.Payload["winnerId"]!);
        Check.Eq("concede", (string)ended.Payload["reason"]!);
    }

    public static IEnumerable<(string Name, Action Body)> All()
    {
        yield return ("Concede: on its own turn, the other player wins with reason concede and the game is over", () =>
        {
            var w = Plain();
            Check.True(w.Engine.CanConcede("p1"));
            w.Engine.Act(new ConcedeAction("p1"));
            AssertConceded(w, "p1");
            Check.Eq(0, w.Log("TurnEnded").Count(), "no end of turn, no Checkup");
        });

        yield return ("Concede: on the OTHER player's turn is admitted too", () =>
        {
            var w = Plain();
            Check.Eq("p1", w.S.ActivePlayerId);
            Check.True(w.Engine.CanConcede("p2"));
            w.Engine.Act(new ConcedeAction("p2"));
            AssertConceded(w, "p2");
        });

        yield return ("Concede: points are not touched (a concede scores nothing)", () =>
        {
            var w = Plain();
            w.P1.Points = 1; w.P1.PointsConceded = 0; w.P2.Points = 0;
            w.Engine.RebaselineInvariants();
            var (a, b) = (w.P1.Points, w.P2.Points);
            w.Engine.Act(new ConcedeAction("p2"));
            Check.Eq(a, w.P1.Points); Check.Eq(b, w.P2.Points);
        });

        yield return ("Concede: while a choice is pending, by the player who owes it", () =>
        {
            var w = PromotionPending();
            Check.True(w.Engine.CanConcede("p2"));
            w.Engine.Act(new ConcedeAction("p2"));
            AssertConceded(w, "p2");
        });

        yield return ("Concede: while a choice is pending, by the player who does NOT owe it", () =>
        {
            var w = PromotionPending();
            Check.True(w.Engine.CanConcede("p1"));
            w.Engine.Act(new ConcedeAction("p1"));
            AssertConceded(w, "p1");
            Check.Eq(1, w.P1.Points, "the point already scored by the knockout stays");
        });

        yield return ("Concede: a finished game admits nothing more, a second concede included", () =>
        {
            var w = Plain();
            w.Engine.Act(new ConcedeAction("p1"));
            Check.False(w.Engine.CanConcede("p1")); Check.False(w.Engine.CanConcede("p2"));
            Check.False(w.Engine.TryPerformAction(new ConcedeAction("p2"), out var t, out var why));
            Check.True(t == null && why != null);
            Check.False(w.Engine.TryPerformAction(new EndTurnAction("p1"), out _, out _));
            Check.Eq(1, w.Log("GameEnded").Count(), "the game ended once");
        });

        yield return ("Concede: an unknown player is refused with UNKNOWN_PLAYER, and the refusal changes nothing", () =>
        {
            var w = Plain();
            Check.False(w.Engine.TryPerformAction(new ConcedeAction("nobody"), out _, out var why));
            Check.Eq("UNKNOWN_PLAYER", why!.Code);
            Check.Eq(GameStatus.InProgress, w.S.Status);
            Check.False(w.Engine.CanConcede("nobody"));
        });

        yield return ("Concede: is not a legal action - no agent or search is offered it, for either player, on either turn, paused or not", () =>
        {
            foreach (var w in new[] { Plain(), PromotionPending() })
                foreach (var p in new[] { "p1", "p2" })
                    Check.False(w.Engine.GenerateLegalActions(p).Any(a => a is ConcedeAction), $"{p}'s legal actions offer a concede");
        });

        yield return ("Concede: during setup, before either player has placed, the other player wins", () =>
        {
            var db = TestData.All;
            var decks = TestData.LoadBaselineDecks();
            var engine = new RulesEngine(World.LoadRuleset(), db, new EventBus(), new Rng(3)) { VerifyInvariants = true };
            engine.StartGame("g", new() { new("A", decks[0].EnergyTypes, decks[0].Resolve(db)), new("B", decks[1].EnergyTypes, decks[1].Resolve(db)) }, 3);
            Check.Eq(GameStatus.Setup, engine.ViewFor(null).Status);
            Check.True(engine.CanConcede("B"));
            engine.PerformAction(new ConcedeAction("B"));
            var view = engine.ViewFor(null);
            Check.Eq(GameStatus.Finished, view.Status); Check.Eq("A", view.WinnerId); Check.Eq(WinReason.Concede, view.WinReason);
            Check.False(engine.CanConcede("A"));
        });

        yield return ("Concede: both players' logs carry GameEnded with the reason, and the view reports it", () =>
        {
            var w = Plain();
            w.Engine.Act(new ConcedeAction("p2"));
            foreach (var viewer in new[] { "p1", "p2" })
            {
                var ended = w.Events.GetLogFor(viewer).Single(e => e.Type == "GameEnded");
                Check.Eq("concede", (string)ended.Payload["reason"]!);
                var view = w.Engine.ViewFor(viewer);
                Check.Eq(WinReason.Concede, view.WinReason); Check.Eq("p1", view.WinnerId);
            }
        });

        yield return ("Concede: a real game finished by concede saves, loads and reads the same", () =>
        {
            var db = TestData.All; var decks = TestData.LoadBaselineDecks();
            RulesEngine NewEngine() => new(World.LoadRuleset(), db, new EventBus(), new Rng(5)) { VerifyInvariants = true };
            var engine = NewEngine();
            engine.StartGame("g", new() { new("A", decks[0].EnergyTypes, decks[0].Resolve(db)), new("B", decks[1].EnergyTypes, decks[1].Resolve(db)) }, 5);
            var driver = new GameDriver(engine, db, GameDriver.AgentRng(5), new[] { "A", "B" });
            driver.Setup(); driver.Run(15);
            engine.PerformAction(new ConcedeAction("B"));
            var save = engine.Save();
            Check.True(save.Contains("\"concede\""), "the reason is written as a word");
            var other = NewEngine();
            other.Load(save);
            var view = other.ViewFor(null);
            Check.Eq(GameStatus.Finished, view.Status); Check.Eq("A", view.WinnerId); Check.Eq(WinReason.Concede, view.WinReason);
            Check.Eq(save, other.Save(), "saving the loaded game gives the same save");
        });

        yield return ("Concede: wire name `concede`, and a recorded real game that ends in one replays to the same end", () =>
        {
            Check.Eq("{\"type\":\"concede\",\"playerId\":\"A\"}", ActionJson.Serialize(new ConcedeAction("A")));
            Check.Eq(new ConcedeAction("B"), ActionJson.Deserialize("{\"type\":\"concede\",\"playerId\":\"B\"}"));

            var db = TestData.All; var decks = TestData.LoadBaselineDecks();
            var bus = new EventBus();
            var engine = new RulesEngine(World.LoadRuleset(), db, bus, new Rng(11)) { RecordActions = true, VerifyInvariants = true };
            engine.StartGame("g", new() { new("A", decks[0].EnergyTypes, decks[0].Resolve(db)), new("B", decks[1].EnergyTypes, decks[1].Resolve(db)) }, 11);
            var driver = new GameDriver(engine, db, GameDriver.AgentRng(11), new[] { "A", "B" });
            driver.Setup();
            driver.Run(25);
            Check.Eq(GameStatus.InProgress, engine.ViewFor(null).Status, "setup of the test: the game is still going");
            engine.PerformAction(new ConcedeAction("A"));

            var text = engine.ExportRecording().ToJson();
            var replayed = GameReplay.Run(RecordedGame.FromJson(text), World.LoadRuleset(), db, verifyInvariants: true);
            var end = replayed.ViewFor(null);
            Check.Eq(GameStatus.Finished, end.Status); Check.Eq("B", end.WinnerId); Check.Eq(WinReason.Concede, end.WinReason);
        });
    }
}
