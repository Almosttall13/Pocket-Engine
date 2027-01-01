using PocketEngine.Ai.Mcts;
using PocketEngine.Cli;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Simulation;

namespace PocketEngine.Tests;

/// <summary>Agent specs: what a result names as "who played". Strict to read, stable to hash, and the same agents the arena plays.</summary>
public static class AgentSpecTests
{
    private static string AgentsDir => Path.Combine(World.RepoRoot(), "data", "ai", "agents");

    private static string Fail(string json)
    {
        var e = Check.Throws<InvalidDataException>(() => AgentSpec.Parse(json, "test.json"));
        Check.True(e.Message.Contains("test.json"), "the message names the source: " + e.Message);
        return e.Message;
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Agent specs: every shipped spec loads, matches its file name and builds an agent", () =>
        {
            var specs = AgentSpecs.LoadDirectory(AgentsDir);
            Check.Eq("effects,heuristic,mcts-1040-board,mcts-1040-deals16,mcts-1040-deep,mcts-1040-effects,mcts-1040-shared1,mcts-1040-shared1-round16,mcts-1040-shared1-round8,mcts-1040-shared1-round8-short,mcts-1040-shared4,mcts-1040-tactical-short,mcts-1040-wide,mcts-16-prior-choices,mcts-16-tactical,mcts-200,mcts-200-board-10,mcts-200-board-20,mcts-200-board-40,mcts-200-choices,mcts-200-open,mcts-200-prior,mcts-200-prior-choices,mcts-200-tactical,mcts-200-tactical-firm,mcts-200-tactical-guess,mcts-200-tactical-playouts,mcts-200-tactical-short,mcts-200-wide,mcts-260-effects,mcts-260-shared1,mcts-260-tactical-short,mcts-260-tactical-short-deals4,mcts-260-tactical-short-sharp,mcts-40-prior-choices,mcts-50,mcts-520-shared1-round8,mcts-8-tactical,mcts-8-tactical-short,mcts-800-prior-choices,tactical,uniform", string.Join(",", specs.Select(s => s.Id)));
            foreach (var s in specs) Check.True(s.ToFactory(TestData.All) != null, s.Id);
            Check.Eq(specs.Count, specs.Select(s => s.BehaviorHash()).Distinct().Count(), "each a behaviour of its own");
        });

        yield return ("Agent specs: mcts-200 is the arena's default search player, and a bare mcts spec is the same agent", () =>
        {
            var spec = AgentSpecs.LoadDirectory(AgentsDir).Single(s => s.Id == "mcts-200").Resolved().Mcts!;
            var d = new MctsOptions();
            Check.Eq((d.Iterations, d.Determinizations, d.RolloutDepth, d.Exploration, d.Rollout),
                (spec.Iterations, spec.Determinizations, spec.Depth, spec.Exploration, RolloutPolicy.Heuristic));
            Check.Eq(AgentSpec.Parse("{\"id\":\"x\",\"kind\":\"mcts\"}", "t").BehaviorHash(), AgentSpec.Parse("{\"id\":\"y\",\"kind\":\"mcts\",\"mcts\":{\"iterations\":200}}", "t").BehaviorHash(),
                "left-out settings are the defaults");
            Check.Eq(AgentSpecs.LoadDirectory(AgentsDir).Single(s => s.Id == "mcts-200").BehaviorHash(), AgentSpec.Parse("{\"id\":\"x\",\"kind\":\"mcts\"}", "t").BehaviorHash());
        });

        yield return ("Agent specs: the canonical form and its hash are pinned, and id, description and key order do not change them", () =>
        {
            var mcts = AgentSpec.Parse("{\"description\":\"d\",\"mcts\":{\"exploration\":1.0,\"rollout\":\"heuristic\"},\"kind\":\"mcts\",\"id\":\"anything\"}", "t");
            Check.Eq("{\"kind\":\"mcts\",\"mcts\":{\"iterations\":200,\"determinizations\":8,\"depth\":40,\"rollout\":\"heuristic\",\"exploration\":1}}", mcts.CanonicalBehavior());
            // Hashes computed independently (python hashlib) from the canonical text above and below.
            Check.Eq("a4a47d6efc91f94de546ae4c0ed92ac3f1af613ce9e1883341744f86abc927b6", mcts.BehaviorHash());
            var h = AgentSpec.Parse("{\"id\":\"h\",\"kind\":\"heuristic\"}", "t");
            Check.Eq("{\"kind\":\"heuristic\",\"mcts\":null}", h.CanonicalBehavior());
            Check.Eq("186a13c68158d8081d77c9d5da467748949f70c2b4ea0b19a1eeb1b78ef06255", h.BehaviorHash());
        });

        yield return ("Agent specs: any behavioural setting changes the hash", () =>
        {
            string Hash(string mcts) => AgentSpec.Parse("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{" + mcts + "}}", "t").BehaviorHash();
            var baseline = Hash("");
            foreach (var change in new[] { "\"iterations\":201", "\"determinizations\":4", "\"depth\":39", "\"rollout\":\"uniform\"", "\"exploration\":1.5" })
                Check.True(Hash(change) != baseline, change);
        });

        yield return ("Agent specs: a spec that is wrong in any way is refused, naming its source", () =>
        {
            Fail("{\"id\":\"x\",\"kind\":\"heuristic\",\"speed\":3}");                                     // unknown member
            Fail("{\"id\":\"x\",\"kind\":\"minimax\"}");                                                    // unknown kind
            Fail("{\"id\":\"x\",\"kind\":1}");                                                              // a number for a kind
            Fail("{\"id\":\"x\",\"kind\":\"heuristic\",\"mcts\":{\"iterations\":10}}");                    // settings on an agent that does not search
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"iterations\":0}}");
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"iterations\":10,\"determinizations\":11}}"); // each sample would get no iterations
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"depth\":0}}");
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"exploration\":0}}");
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"rollout\":\"greedy\"}}");
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"threads\":4}}");                             // not part of a spec: runs must be reproducible
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"timeBudget\":\"00:00:01\"}}");
            Fail("{\"kind\":\"heuristic\"}");                                                               // no id
            Fail("{\"id\":\"Has Space\",\"kind\":\"heuristic\"}");
            Fail("{\"id\":\"a|b\",\"kind\":\"heuristic\"}");                                                // the separator of matchup ids
            Fail("{\"id\":\"-x\",\"kind\":\"heuristic\"}");
            Fail("not json");
            Fail("{\"id\":\"x\",\"kind\":\"heuristic\",}");                                                 // trailing comma
        });

        yield return ("Agent specs: a file's id must match its name, and a bad file fails the whole directory", () =>
        {
            var dir = Directory.CreateTempSubdirectory("agents").FullName;
            try
            {
                File.WriteAllText(Path.Combine(dir, "alpha.json"), "{\"id\":\"alpha\",\"kind\":\"uniform\"}");
                File.WriteAllText(Path.Combine(dir, "beta.json"), "{\"id\":\"beta\",\"kind\":\"heuristic\"}");
                Check.Eq("alpha,beta", string.Join(",", AgentSpecs.LoadDirectory(dir).Select(s => s.Id)));
                File.WriteAllText(Path.Combine(dir, "gamma.json"), "{\"id\":\"delta\",\"kind\":\"heuristic\"}");
                var e = Check.Throws<InvalidDataException>(() => AgentSpecs.LoadDirectory(dir));
                Check.True(e.Message.Contains("gamma.json") && e.Message.Contains("delta"), e.Message);
            }
            finally { Directory.Delete(dir, true); }
        });
    }
}

/// <summary>Schedules: which games a run plays, and why their seeds never depend on what else is in the run.</summary>
public static class ScheduleTests
{
    private static readonly string[] Decks = { "d1", "d2", "d3" };

    private static readonly Lazy<List<DeckList>> RealDecks = new(() =>
        Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToList());

    private static Ruleset V2() => Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "rulesets", "pocket-v2.json"));

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Schedule: a round robin plays every agent pair over every deck pair, mirrors included", () =>
        {
            var s = Schedule.RoundRobin(new[] { "a", "b", "c" }, Decks, DeckPairs.Unordered, 4, 1);
            Check.Eq(3 * 6, s.Matchups.Count, "3 agent pairs x 6 unordered deck pairs of 3 decks (mirrors included)");
            Check.Eq(3 * 6 * 4 * 2, s.GameCount);
            Check.Eq(s.GameCount, s.Games().Count());
            var o = Schedule.RoundRobin(new[] { "a", "b", "c" }, Decks, DeckPairs.Ordered, 1, 1);
            Check.Eq(3 * 9, o.Matchups.Count, "ordered: 3 agent pairs x 9 ordered deck pairs");
            Check.Eq(9, o.Matchups.Count(m => m.DeckA == m.DeckB), "3 mirrors per agent pair");
        });

        yield return ("Schedule: the round robin includes every shipped deck pairing and mirror", () =>
        {
            var ids = RealDecks.Value.Select(d => d.DeckId).ToList();
            Check.Eq(ids.Count * (ids.Count + 1) / 2, Schedule.Gauntlet("x", new[] { "y" }, ids, DeckPairs.Unordered, 1, 1).Matchups.Count);
            Check.Eq(ids.Count * ids.Count, Schedule.Gauntlet("x", new[] { "y" }, ids, DeckPairs.Ordered, 1, 1).Matchups.Count);
        });

        yield return ("Schedule: a gauntlet plays the challenger against each of the field and the field never against itself", () =>
        {
            var s = Schedule.Gauntlet("c", new[] { "f1", "f2" }, Decks, DeckPairs.Unordered, 1, 1);
            Check.Eq(2 * 6, s.Matchups.Count);
            Check.True(s.Matchups.All(m => m.AgentA == "c"));
            Check.Eq(6, s.Matchups.Count(m => m.AgentB == "f1"));
        });

        yield return ("Schedule: a pair is two games of one seed with the seats swapped and the decks kept in their seats", () =>
        {
            var g = Schedule.RoundRobin(new[] { "a", "b" }, new[] { "d1", "d2" }, DeckPairs.Unordered, 2, 7).Games().Take(4).ToList();
            Check.Eq(("a", "b"), (g[0].SeatAAgent, g[0].SeatBAgent));
            Check.Eq(("b", "a"), (g[1].SeatAAgent, g[1].SeatBAgent));
            Check.Eq(g[0].Seed, g[1].Seed, "both games of a pair share the seed");
            Check.True(g[0].Seed != g[2].Seed, "the next pair has its own");
            Check.True(g.All(x => (x.DeckA, x.DeckB) == ("d1", "d1")), "the first matchup is the d1 mirror");
            Check.Seq(new[] { (0, 0), (0, 1), (1, 0), (1, 1) }, g.Select(x => (x.Pair, x.Game)));
            Check.Eq("a|b|d1|d1#0.0", g[0].Id);
        });

        yield return ("Schedule: game seeds are pinned (and were computed independently of the C# code)", () =>
        {
            Check.Eq(5535606256062935L, SeedDerivation.GameSeed(1, "mcts-200|heuristic|honey-gather|honey-gather", 0));
            Check.Eq(6298916057626609L, SeedDerivation.GameSeed(1, "mcts-200|heuristic|honey-gather|honey-gather", 1));
            Check.Eq(394617714087311L, SeedDerivation.GameSeed(42, "heuristic|uniform|pikachu-ex|rabbit-jumping", 3));
            Check.Eq(2429838645342019L, SeedDerivation.GameSeed(0, "a|b|c|d", 0));
        });

        yield return ("Schedule: a matchup's seeds do not change when other matchups are added, removed or reordered", () =>
        {
            var m1 = new Matchup("a", "b", "d1", "d2"); var m2 = new Matchup("a", "c", "d1", "d1");
            var alone = new Schedule(new[] { m1 }, 3, 9).Games().ToList();
            var withOther = new Schedule(new[] { m2, m1 }, 3, 9).Games().Where(g => g.MatchupId == m1.Id).ToList();
            Check.Seq(alone, withOther);
            var other = new Schedule(new[] { m1 }, 3, 10).Games().Select(g => g.Seed).ToList();
            Check.True(!alone.Select(g => g.Seed).SequenceEqual(other), "another master seed gives other games");
        });

        yield return ("Schedule: seeds are distinct across a large schedule and fit in a double", () =>
        {
            var s = Schedule.RoundRobin(new[] { "a", "b", "c" }, new[] { "d1", "d2", "d3", "d4", "d5", "d6" }, DeckPairs.Ordered, 50, 1);
            var seeds = s.Games().Where(g => g.Game == 0).Select(g => g.Seed).ToList();
            Check.Eq(3 * 36 * 50, seeds.Count);
            Check.Eq(seeds.Count, seeds.Distinct().Count(), "no two pairs share a seed");
            Check.True(seeds.All(x => x >= 0 && x < (1L << 53)));
        });

        yield return ("Schedule: nonsense is refused when it is built", () =>
        {
            Check.Throws<ArgumentException>(() => Schedule.RoundRobin(new[] { "a" }, Decks, DeckPairs.Unordered, 1, 1));
            Check.Throws<ArgumentException>(() => Schedule.RoundRobin(new[] { "a", "a" }, Decks, DeckPairs.Unordered, 1, 1));
            Check.Throws<ArgumentException>(() => Schedule.RoundRobin(new[] { "a", "b" }, Array.Empty<string>(), DeckPairs.Unordered, 1, 1));
            Check.Throws<ArgumentException>(() => Schedule.RoundRobin(new[] { "a", "b" }, new[] { "d", "d" }, DeckPairs.Unordered, 1, 1));
            Check.Throws<ArgumentOutOfRangeException>(() => Schedule.RoundRobin(new[] { "a", "b" }, Decks, DeckPairs.Unordered, 0, 1));
            Check.Throws<ArgumentException>(() => Schedule.Gauntlet("a", new[] { "a" }, Decks, DeckPairs.Unordered, 1, 1));
            Check.Throws<ArgumentException>(() => Schedule.Gauntlet("a", Array.Empty<string>(), Decks, DeckPairs.Unordered, 1, 1));
            Check.Throws<ArgumentException>(() => new Schedule(Array.Empty<Matchup>(), 1, 1));
            Check.Throws<ArgumentException>(() => new Schedule(new[] { new Matchup("a", "a", "d", "d") }, 1, 1));
            Check.Throws<ArgumentException>(() => new Schedule(new[] { new Matchup("a", "b", "d", "d"), new Matchup("a", "b", "d", "d") }, 1, 1));
        });

        yield return ("Schedule: the player says which agents and decks a schedule needs that it does not have", () =>
        {
            var db = TestData.All;
            var player = new GamePlayer(AgentSpecs.LoadDirectory(Path.Combine(World.RepoRoot(), "data", "ai", "agents")), RealDecks.Value, V2(), db);
            var ids = RealDecks.Value.Select(d => d.DeckId).ToList();
            Check.Eq(0, player.Missing(Schedule.RoundRobin(new[] { "heuristic", "uniform" }, ids, DeckPairs.Unordered, 1, 1)).Count);
            var missing = player.Missing(Schedule.RoundRobin(new[] { "heuristic", "nobody" }, new[] { ids[0], "no-deck" }, DeckPairs.Unordered, 1, 1));
            Check.Eq("agent nobody,deck no-deck", string.Join(",", missing.OrderBy(x => x, StringComparer.Ordinal)));
        });

        yield return ("Schedule: a planned game plays the same game as the arena does for the same seed, and the same again on a second run", () =>
        {
            var db = TestData.All; var rules = V2(); var decks = RealDecks.Value;
            var player = new GamePlayer(AgentSpecs.LoadDirectory(Path.Combine(World.RepoRoot(), "data", "ai", "agents")), decks, rules, db, maxSteps: 600);
            // The arena's game for (seed 5, pair p) is heuristic (challenger) vs uniform over decks 0 and 4; play the same two games through the planner.
            const long arenaSeed = 5; var arena = MctsArena.PlayMatchups(MctsArena.Heuristic(db), MctsArena.UniformRandom(db), new[] { new ArenaMatchup(0, 4) }, 2, arenaSeed, rules, db, decks, maxSteps: 600);
            for (int i = 0; i < arena.Games.Count; i++)
            {
                var rec = arena.Games[i];
                bool heuristicInA = rec.ChallengerIsA;
                var planned = new PlannedGame("m", rec.Seed >= 0 ? (int)(rec.Seed - arenaSeed * 7919L) : 0, i % 2, rec.Seed,
                    heuristicInA ? "heuristic" : "uniform", heuristicInA ? "uniform" : "heuristic", decks[0].DeckId, decks[4].DeckId);
                var r1 = player.Play(planned); var r2 = player.Play(planned);
                Check.Eq(r1, r2, "a game is reproducible");
                int outcome = r1.WinnerAgent == null ? (r1.Finished ? 0 : 2) : r1.WinnerAgent == "heuristic" ? 1 : -1;
                Check.Eq(rec.Outcome, outcome, $"game {i}: same result as the arena");
                Check.Eq(rec.Turns, r1.Outcome.Turns);
            }
        });

        yield return ("Schedule: a whole tiny schedule plays, a search player included, and the winner is named by agent, not by seat", () =>
        {
            var db = TestData.All; var rules = V2(); var decks = RealDecks.Value;
            var specs = new[]
            {
                AgentSpec.Parse("{\"id\":\"mcts-tiny\",\"kind\":\"mcts\",\"mcts\":{\"iterations\":8,\"determinizations\":2,\"depth\":10}}", "t"),
                AgentSpec.Parse("{\"id\":\"heuristic\",\"kind\":\"heuristic\"}", "t"),
            };
            var player = new GamePlayer(specs, decks, rules, db, maxSteps: 600);
            var schedule = new Schedule(new[] { new Matchup("mcts-tiny", "heuristic", decks[1].DeckId, decks[2].DeckId) }, 1, 3);
            var results = schedule.Games().Select(g => player.Play(g)).ToList();
            Check.Eq(2, results.Count);
            foreach (var r in results)
            {
                Check.True(r.WinnerAgent is null or "mcts-tiny" or "heuristic");
                if (r.Outcome.WinnerSeat == "A") Check.Eq(r.Game.SeatAAgent, r.WinnerAgent);
                if (r.Outcome.WinnerSeat == "B") Check.Eq(r.Game.SeatBAgent, r.WinnerAgent);
                Check.True(r.Outcome.Turns > 0);
            }
            Check.Seq(results.Select(r => r.WithoutTiming()), schedule.Games().Select(g => player.Play(g).WithoutTiming()), "the schedule plays the same games again, search counts included (only the clock differs)");
        });

        yield return ("Tournament command: `agents` lists the specs and `plan` shows a schedule without playing it", () =>
        {
            var root = World.RepoRoot();
            var o = new StringWriter();
            Check.Eq(0, TournamentCommand.Run(new[] { "agents" }, root, o));
            Check.True(o.ToString().Contains("mcts-200") && o.ToString().Contains("heuristic"), o.ToString());

            o = new StringWriter();
            Check.Eq(0, TournamentCommand.Run(new[] { "plan", "--agents", "mcts-200,heuristic,uniform", "--pairs", "4" }, root, o));
            int deckCount = RealDecks.Value.Count;
            int roundRobin = 3 * deckCount * (deckCount + 1) / 2;
            Check.True(o.ToString().Contains($"{roundRobin} matchups x 4 pairs x 2 = {roundRobin * 8} games"), o.ToString());

            o = new StringWriter();
            Check.Eq(0, TournamentCommand.Run(new[] { "plan", "--gauntlet", "mcts-200", "--agents", "heuristic", "--deck-pairs", "ordered" }, root, o));
            int gauntlet = deckCount * deckCount;
            Check.True(o.ToString().Contains($"gauntlet of mcts-200: {gauntlet} matchups x 1 pairs x 2 = {gauntlet * 2} games"), o.ToString());

            o = new StringWriter();
            Check.Eq(1, TournamentCommand.Run(new[] { "plan", "--agents", "heuristic,nope" }, root, o));
            Check.True(o.ToString().Contains("unknown agent nope"), o.ToString());
            Check.Eq(1, TournamentCommand.Run(new[] { "bogus" }, root, new StringWriter()));
        });
    }
}
