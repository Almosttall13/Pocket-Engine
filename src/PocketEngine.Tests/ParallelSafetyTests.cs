using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Tests;

/// <summary>
/// What may run at the same time. The rule (architecture.md, "The boundary"): ONE engine is one game on one thread at a time; the card database and ruleset are shared and read-only; so a search
/// or a batch of simulations gives every thread its own engine (<c>Fork()</c>, or a game of its own) over the shared cards. These tests hold the engine to that - the parallel runs must
/// come out exactly as the same runs one after another, the shared data must come out unchanged, and a thread that breaks the rule must be told so.
/// </summary>
public static class ParallelSafetyTests
{
    private static readonly Lazy<List<DeckList>> Decks = new(() =>
        Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToList());

    private static RulesEngine NewGame(long seed, bool verify = false, EventBus? bus = null)
    {
        var db = TestData.All;
        var (a, b) = (Decks.Value[(int)(seed % Decks.Value.Count)], Decks.Value[(int)((seed * 5 + 1) % Decks.Value.Count)]);
        var engine = new RulesEngine(World.LoadRuleset(), db, bus ?? new EventBus(), new Rng(seed)) { VerifyInvariants = verify };
        engine.StartGame("g", new() { new("A", a.EnergyTypes, a.Resolve(db)), new("B", b.EnergyTypes, b.Resolve(db)) }, seed);
        return engine;
    }

    /// <summary>Plays `engine` on with uniformly random agents (their own generator, from `salt`) and returns a fingerprint of where it ended up and how many events it made.</summary>
    private static string Rollout(RulesEngine engine, EventBus bus, long salt, int steps = 2500)
    {
        var db = TestData.All;
        var driver = new GameDriver(engine, new IAgent[] { new UniformRandomAgent("A", db, new Rng(salt)), new UniformRandomAgent("B", db, new Rng(salt + 1)) });
        driver.Setup();
        driver.Run(steps);
        return $"{RecordedOutcome.Hash(engine.Save())}/{bus.Count}";
    }

    /// <summary>A game still in progress after `steps` decisions: a seed whose game is already over (the pre-constructed decks can end one in a few turns) is replaced by seed + 1000, + 2000 ...</summary>
    private static RulesEngine MidGame(long seed, int steps)
    {
        for (int attempt = 0; ; attempt++)
        {
            var e = MidGameOf(seed + attempt * 1000L, steps);
            if (e.State.Status == GameStatus.InProgress || attempt >= 30) return e;
        }
    }

    private static RulesEngine MidGameOf(long seed, int steps)
    {
        var engine = NewGame(seed);
        var driver = new GameDriver(engine, TestData.All, GameDriver.AgentRng(seed));
        driver.Setup();
        driver.Run(steps);
        return engine;
    }

    public static IEnumerable<(string Name, Action Body)> All()
    {
        yield return ("Parallel: forks of one position, played on many threads at once, end exactly as the same forks played one after another - and the original, the cards and the rules are untouched", () =>
        {
            var db = TestData.All; var rules = World.LoadRuleset();
            var cardsBefore = db.ComputeIdentity(); var rulesBefore = rules.Identity;
            foreach (var seed in new long[] { 5, 23, 61 })
            {
                var origin = MidGame(seed, 45);
                var originBefore = origin.Save();
                var jobs = Enumerable.Range(0, 16).ToList();

                string Run(int job) { var bus = new EventBus(); var fork = origin.Fork(bus); return Rollout(fork, bus, seed * 100 + job); }
                var alone = jobs.Select(Run).ToList();

                var together = new string[jobs.Count];
                Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = 8 }, job => together[job] = Run(job));

                Check.Seq(alone, together, $"seed {seed}: parallel rollouts differ from sequential ones");
                Check.True(alone.Distinct().Count() > 4, "the rollouts really are different games");
                Check.Eq(originBefore, origin.Save(), "the engine the forks came from was not touched");
            }
            Check.Eq(cardsBefore, db.ComputeIdentity(), "playing games changed the shared card database");
            Check.Eq(rulesBefore, rules.Identity, "playing games changed the ruleset");
        });

        yield return ("Parallel: whole games started on many threads over one shared card database play exactly as they do one at a time, with invariants checked", () =>
        {
            var seeds = Enumerable.Range(1, 24).Select(i => (long)i).ToList();
            string Play(long seed)
            {
                var bus = new EventBus(); var engine = NewGame(seed, verify: true, bus);
                var driver = new GameDriver(engine, TestData.All, GameDriver.AgentRng(seed));
                driver.Setup(); driver.Run(2000);
                return $"{RecordedOutcome.Hash(engine.Save())}/{bus.Count}";
            }
            var alone = seeds.Select(Play).ToList();
            var together = new string[seeds.Count];
            Parallel.For(0, seeds.Count, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i => together[i] = Play(seeds[i]));
            Check.Seq(alone, together);
        });

        yield return ("Parallel: reading or changing an engine from a second thread while it is in the middle of an action is refused, not answered with a half-changed game", () =>
        {
            var bus = new EventBus();
            var engine = NewGame(3, bus: bus);
            var driver = new GameDriver(engine, TestData.All, GameDriver.AgentRng(3));
            driver.Setup();
            var other = new List<(string Call, Exception? Error)>();
            bool probed = false;
            // A listener runs inside the action, with the game half-changed: from there another thread tries every entry point.
            using var sub = bus.OnAny(evt =>
            {
                if (probed) return; probed = true;
                var me = engine.State.ActivePlayerId!;
                var calls = new (string, Action)[]
                {
                    ("ViewFor", () => engine.ViewFor(me)),
                    ("GenerateLegalActions", () => engine.GenerateLegalActions(me)),
                    ("WouldAdmit", () => engine.WouldAdmit(new EndTurnAction(me), out _)),
                    ("PerformAction", () => engine.PerformAction(new EndTurnAction(me))),
                    ("TryPerformAction", () => engine.TryPerformAction(new EndTurnAction(me), out _, out _)),
                    ("Save", () => engine.Save()),
                    ("Fork", () => engine.Fork()),
                };
                foreach (var (name, call) in calls)
                {
                    Exception? error = null;
                    var t = new Thread(() => { try { call(); } catch (Exception ex) { error = ex; } });
                    t.Start(); t.Join();
                    other.Add((name, error));
                }
                // The thread that IS changing the game may still read it (that is what listeners are for).
                engine.ViewFor(me);
            });
            driver.Run(20);
            Check.True(probed, "an event fired during an action");
            Check.Eq(7, other.Count);
            foreach (var (call, error) in other)
                Check.True(error is InvalidOperationException && error.Message.Contains("another thread"), $"{call} from a second thread during an action must be refused, got: {error?.GetType().Name ?? "no error"} {error?.Message}");
            // and once the action is over, a second thread may use the engine like any other (it is one thread at a time, not one thread for ever)
            Exception? later = null;
            var after = new Thread(() => { try { engine.ViewFor(null); engine.GenerateLegalActions(engine.State.ActivePlayerId!); engine.Save(); } catch (Exception ex) { later = ex; } });
            after.Start(); after.Join();
            Check.True(later == null, later?.Message);
        });

        yield return ("Parallel: cards built by hand on many threads get distinct ids", () =>
        {
            var ids = new System.Collections.Concurrent.ConcurrentBag<string>();
            var key = TestData.All.All().First().Key;
            Parallel.For(0, 400, new ParallelOptions { MaxDegreeOfParallelism = 8 }, _ => ids.Add(new CardInstance(key, "A").InstanceId));
            Check.Eq(400, ids.Distinct().Count(), "hand-built ids collided");
        });
    }
}
