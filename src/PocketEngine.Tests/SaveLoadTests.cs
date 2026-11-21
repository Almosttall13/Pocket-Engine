using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Tests;

/// <summary>
/// Saving a game as data (RulesEngine.Save / Load) and the pieces it rests on: a snapshot of the random-number stream and a card-id counter that belongs to the
/// game. The headline test plays seeded games with the real cards and, at many points - above all while a choice is pending - saves, loads into a brand-new
/// engine and plays on: the rest of the game must be event-for-event the game that was never interrupted.
/// </summary>
public static class SaveLoadTests
{
    private static readonly Lazy<CardDatabase> RealDb = new(() => TestData.All);
    // Checkpoint comparisons assume completed games, not arbitrary new deck pairings.
    private static readonly Lazy<IReadOnlyList<DeckList>> Decks = new(TestData.LoadBaselineDecks);

    /// <summary>One game in progress: an engine, its event log and the two agents that drive it (they share the engine's RNG, as in every other test game).</summary>
    private sealed class Session
    {
        public RulesEngine Engine { get; }
        public EventBus Events { get; } = new();
        public Rng Rng { get; }
        public GameDriver Driver { get; }
        public GameState State => Engine.State;

        private Session(long seed)
        {
            Rng = new Rng(seed);
            Engine = new RulesEngine(World.LoadRuleset(), RealDb.Value, Events, Rng) { VerifyInvariants = true, AllowScenarios = true };
            // The agents share the engine's generator ON PURPOSE: a save holds the engine's generator position, so a game resumed from it only plays on identically if the agents' dice are that same stream.
            Driver = new GameDriver(Engine, RealDb.Value, Rng, new[] { "A", "B" });
        }

        /// <summary>A new game of deck a against deck b, set up and ready for the first turn.</summary>
        public static Session Start(int a, int b, long seed)
        {
            var s = new Session(seed);
            var (da, db) = (Decks.Value[a], Decks.Value[b]);
            s.Engine.StartGameState("g", new() { new("A", da.EnergyTypes, da.Resolve(RealDb.Value)), new("B", db.EnergyTypes, db.Resolve(RealDb.Value)) }, seed);
            s.Driver.Setup();
            return s;
        }

        /// <summary>A brand-new engine, event log and RNG (seed irrelevant: Load replaces its position) holding a saved game.</summary>
        public static Session Resume(string save)
        {
            var s = new Session(0);
            s.Engine.Load(save);
            return s;
        }

        /// <summary>One decision: answers the pending choice, or takes the active player's next action. False once the game is over or has run too long.</summary>
        public bool Step(ref int safety)
        {
            if (State.Status != GameStatus.InProgress || safety++ >= 600) return false;
            return Driver.Step();
        }

        /// <summary>The event log without timestamps or sequence numbers, (the log no longer has timestamps).</summary>
        public List<string> Lines() => Events.GetLog().Select(e => e.Type + " " + JsonSerializer.Serialize(e.Payload)).ToList();
    }

    public static IEnumerable<(string, Action)> All()
    {
        // ---------------------------------------------------------------- the RNG stream
        yield return ("RNG: restoring a snapshot continues the same stream", () =>
        {
            var rng = new Rng(12345);
            for (int i = 0; i < 17; i++) rng.Next();
            var snapshot = rng.Snapshot();
            var expected = Enumerable.Range(0, 20).Select(_ => rng.Next()).ToList();
            var other = new Rng(99);
            other.Restore(snapshot);
            Check.Seq(expected, Enumerable.Range(0, 20).Select(_ => other.Next()).ToList());
        });

        yield return ("RNG: shuffles and coin flips continue identically after a restore", () =>
        {
            var rng = new Rng(7);
            rng.Shuffle(Enumerable.Range(0, 30).ToList());
            var snapshot = rng.Snapshot();
            var a = (rng.Shuffle(Enumerable.Range(0, 30).ToList()), rng.Chance(0.5), rng.IntRange(1000));
            var other = new Rng(1); other.Restore(snapshot);
            var b = (other.Shuffle(Enumerable.Range(0, 30).ToList()), other.Chance(0.5), other.IntRange(1000));
            Check.Seq(a.Item1, b.Item1); Check.Eq(a.Item2, b.Item2); Check.Eq(a.Item3, b.Item3);
        });

        yield return ("RNG: a snapshot that is not a snapshot is refused", () =>
        {
            Check.Throws<FormatException>(() => new Rng(1).Restore("not a number"));
            Check.Throws<FormatException>(() => new Rng(1).Restore("-5"));
        });

        yield return ("RNG: the scripted test double snapshots its script too", () =>
        {
            var rng = new ScriptedRng();
            foreach (var c in new[] { true, false, false, true }) rng.Coins.Enqueue(c);
            rng.Chance(0.5);
            var snapshot = rng.Snapshot();
            var copy = new ScriptedRng(); copy.Restore(snapshot);
            Check.Seq(new[] { rng.Chance(0.5), rng.Chance(0.5), rng.Chance(0.5) }, new[] { copy.Chance(0.5), copy.Chance(0.5), copy.Chance(0.5) });
            Check.Eq(rng.ChanceCalls, copy.ChanceCalls);
        });

        // ---------------------------------------------------------------- card ids belong to the game
        yield return ("Card ids: each game numbers its own cards from ci-1, whatever else exists in the process", () =>
        {
            var first = new World();
            var handBuilt = new CardInstance("t:Fire", "p1"); // hand-built cards live in their own id space
            var second = new World();
            Check.Eq(first.P1.Deck.Concat(first.P1.Hand).Select(c => c.InstanceId).OrderBy(x => x).First(), second.P1.Deck.Concat(second.P1.Hand).Select(c => c.InstanceId).OrderBy(x => x).First());
            Check.True(first.P1.Deck.Concat(first.P2.Deck).All(c => c.InstanceId.StartsWith("ci-") && !c.InstanceId.StartsWith("ci-t")), "engine ids are ci-<n>");
            Check.True(handBuilt.InstanceId.StartsWith("ci-t"), "hand-built ids are ci-t<n>");
            Check.Eq(first.S.InstanceSequence, second.S.InstanceSequence);
        });

        yield return ("Card ids: cards the engine creates mid-game continue the game's own numbering", () =>
        {
            var w = new World();
            var before = w.S.InstanceSequence;
            var card = w.S.NewCard("t:Fire", "p1");
            Check.Eq($"ci-{before + 1}", card.InstanceId);
            Check.Eq(before + 1, w.S.InstanceSequence);
        });

        // ---------------------------------------------------------------- Save / Load
        yield return ("Save: a saved game loads back to exactly the same save (nothing is lost or invented)", () =>
        {
            for (int seed = 1; seed <= 4; seed++)
            {
                var s = Session.Start(seed % 3, (seed + 1) % 3, seed);
                int safety = 0, checks = 0;
                while (s.Step(ref safety))
                    if (safety % 3 == 0 || s.State.PendingChoice != null)
                    {
                        var save = s.Engine.Save();
                        var again = Session.Resume(save).Engine.Save();
                        Check.True(save == again, $"seed {seed}, step {safety}: the save changed when loaded and saved again");
                        checks++;
                    }
                Check.True(checks >= 5, $"seed {seed}: only {checks} save points");
            }
        });

        yield return ("Save: loading a save into a new engine and playing on is the game that was never interrupted", () =>
        {
            int resumed = 0, resumedWhilePaused = 0;
            foreach (var (a, b, seed) in new[] { (0, 1, 1), (1, 2, 2), (2, 0, 3), (0, 0, 4), (1, 1, 5), (2, 2, 6) })
            {
                // The uninterrupted game, saved at many points (every pending choice, and every 4th step).
                var original = Session.Start(a, b, seed);
                var saves = new List<(string Save, int EventsSoFar, bool Paused)>();
                int safety = 0;
                while (original.Step(ref safety))
                    if (original.State.PendingChoice != null || safety % 4 == 0)
                        saves.Add((original.Engine.Save(), original.Events.Count, original.State.PendingChoice != null));
                Check.True(original.State.Status == GameStatus.Finished,
                    $"baseline deck {a} v {b}, seed {seed} must finish before the step cap for a complete-game continuation comparison");
                var full = original.Lines();

                foreach (var (save, eventsSoFar, paused) in saves.Where((_, i) => i % 2 == 0).Take(16))
                {
                    var copy = Session.Resume(save);
                    int copySafety = 0;
                    // The original's `safety` counted steps from the start; the 600-step cap is the same either way for these games (they finish well inside it).
                    while (copy.Step(ref copySafety)) { }
                    Check.Seq(full.Skip(eventsSoFar), copy.Lines(), $"deck {a} v {b}, seed {seed}: the resumed game diverged from the original");
                    Check.Eq(original.State.Status, copy.State.Status);
                    Check.Eq(original.State.WinnerId, copy.State.WinnerId);
                    Check.Eq(original.Engine.Save(), copy.Engine.Save()); // and ends in the identical saved state
                    resumed++; if (paused) resumedWhilePaused++;
                }
            }
            Check.True(resumed >= 40, $"only {resumed} resumes were exercised");
            Check.True(resumedWhilePaused >= 10, $"only {resumedWhilePaused} of them were saved while a choice was pending");
        });

        yield return ("Save: a game saved while a choice is pending still asks the same question, and the answer works", () =>
        {
            Session? paused = null;
            for (int seed = 1; seed <= 12 && paused == null; seed++)
            {
                var s = Session.Start(seed % 3, (seed + 1) % 3, seed);
                int safety = 0;
                while (s.State.PendingChoice == null && s.Step(ref safety)) { }
                if (s.State.PendingChoice != null) paused = s;
            }
            Check.True(paused != null, "some game reached a pending choice");
            var question = paused!.State.PendingChoice!;
            var copy = Session.Resume(paused.Engine.Save());
            var asked = copy.State.PendingChoice!;
            Check.Eq(question.ContextId, asked.ContextId);
            Check.Eq(question.PlayerId, asked.PlayerId);
            Check.Eq(question.Kind, asked.Kind);
            Check.Seq(question.Options, asked.Options);
            Check.True(copy.State.Continuations.Awaiting != null, "and what waits on the answer came back too");
            Check.Throws<RuleViolation>(() => copy.Engine.Act(new EndTurnAction(copy.State.ActivePlayerId!))); // only the answer is legal while paused
            int safety2 = 0;
            Check.True(copy.Step(ref safety2));
            Check.True(copy.State.PendingChoice == null || copy.State.PendingChoice.ContextId != question.ContextId, "the question was answered");
        });
    }
}
