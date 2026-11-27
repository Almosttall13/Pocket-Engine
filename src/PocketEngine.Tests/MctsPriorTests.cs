using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PocketEngine.Ai.Mcts;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Simulation;

namespace PocketEngine.Tests;

/// <summary>
/// Priors and heuristic choice answers in the search (Phase 2a). Off by default, and off means exactly what it meant before: the first test holds the default search to games pinned from the build that
/// had neither. The rest hold the new modes to the same accounting as any search, and to the one thing a prior is for: the actions it likes are tried first.
/// </summary>
public static class MctsPriorTests
{
    private static readonly Lazy<List<DeckList>> RealDecks = new(() =>
        Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToList());

    private static Ruleset V2() => Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "rulesets", "pocket-v2.json"));

    private static MctsOptions Options(PriorKind prior = PriorKind.None, ChoicePolicy choices = ChoicePolicy.Random, int iterations = 40, int determinizations = 4, int threads = 1,
        double priorWeight = 1.5, double fpu = 0.1, double temperature = 20) =>
        new() { Iterations = iterations, Determinizations = determinizations, RolloutDepth = 15, Threads = threads, Prior = prior, RolloutChoices = choices, PriorWeight = priorWeight, FirstPlayUrgency = fpu, PriorTemperature = temperature };

    private static (List<MctsDecisionRecord> Decisions, GameOutcome Outcome) Play(MctsOptions options, long seed, int deckA = 0, int deckB = 1)
    {
        var db = TestData.All; var list = new List<MctsDecisionRecord>();
        var outcome = MctsArena.PlayGame(MctsArena.Mcts(db, options, list.Add), MctsArena.Heuristic(db), seed, RealDecks.Value[deckA], RealDecks.Value[deckB], V2(), db, 600);
        return (list, outcome);
    }

    // Stable, discrete search behaviour: includes every chosen action and the reported root visit counts.
    // New telemetry fields and measured timings cannot invalidate the historical behaviour fixture.
    private static string DecisionFingerprint(IReadOnlyList<SearchLogLine> log)
    {
        string transcript = string.Join("\n", log.Select(d => JsonSerializer.Serialize(new
        {
            d.Seat, d.Decision, d.Turn, d.Source, d.ChoiceKind, d.Legal, d.Chosen,
            d.Iterations, d.Failed, d.States, d.Merges,
            Top = d.Top.Select(t => new { t.Action, t.Visits }),
        })));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(transcript))).ToLowerInvariant();
    }
    private static string Fail(string json) => Check.Throws<InvalidDataException>(() => AgentSpec.Parse(json, "test.json")).Message;

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Mcts prior: with the new modes off, 12 games match the pre-prior engine with the approved targeted Tool offers", () =>
        {
            // Independently reproduced from archived source AND data at pre-prior commit
            // ada60e311407651ec45cbb7cb4a09af6a9856788 plus only P3 Tool offer/admission changes.
            // Independently matched against current search; original fixtures remain in git history.
            // See docs/simulation/simulation-baselines.md for the controlled comparison.
            // Gauntlet: mcts-tiny vs heuristic, unordered pikachu-ex/honey-gather/rabbit-jumping,
            // one pair, master seed 9; 16 iterations / 4 determinizations / depth 12 / one thread,
            // maxSteps 1500, pocket-v2, all cards. Fingerprints exclude timing and floating-point values.
            var pinned = new (string Id, long Seed, string Winner, int Turns, int PointsA, int PointsB, string First, int Decisions, string TranscriptSha256)[]
            {
                ("mcts-tiny|heuristic|honey-gather|honey-gather#0.0", 2831969460955879, "heuristic", 19, 1, 3, "B", 48, "4c04b5a30d9a375cecc341bfda0d0e488253e6a6941686da8c0fe4b68a4e20c3"),
                ("mcts-tiny|heuristic|honey-gather|honey-gather#0.1", 2831969460955879, "-", 30, 0, 1, "B", 101, "37d2ea9576102102a2c5199750189ed97224b6c5fd0b1e3a29d3f23d22685c38"),
                ("mcts-tiny|heuristic|honey-gather|rabbit-jumping#0.0", 413390517280657, "heuristic", 19, 0, 3, "B", 42, "ecc76c01ef2131f7345f76e3be3b83e8dc9cd4cd04fed9ed50a37f2b5834eebb"),
                ("mcts-tiny|heuristic|honey-gather|rabbit-jumping#0.1", 413390517280657, "mcts-tiny", 29, 2, 3, "B", 53, "7452558e29606cd0adaf608b384c22ea4139252cbf6372e0b6ddf6d7e565c15d"),
                ("mcts-tiny|heuristic|pikachu-ex|honey-gather#0.0", 6184187600249681, "mcts-tiny", 7, 2, 0, "A", 14, "83407708d535ebf57de6ad3f3a6cac01a1e1183b3ae0ca6a857b8281686af91c"),
                ("mcts-tiny|heuristic|pikachu-ex|honey-gather#0.1", 6184187600249681, "heuristic", 13, 3, 0, "A", 36, "dc3762298ca5cf00730accc4d355f138e224be554e225278968dfa3af8fcbba7"),
                ("mcts-tiny|heuristic|pikachu-ex|pikachu-ex#0.0", 5505441440214852, "heuristic", 8, 0, 3, "A", 13, "8c97ebd3e22aeeb429b3c9ca7410c4fa43c900d3896294d0da57ad7fa324ca36"),
                ("mcts-tiny|heuristic|pikachu-ex|pikachu-ex#0.1", 5505441440214852, "heuristic", 9, 3, 0, "A", 21, "2ec6d097fcfff843d47c1cb8c1de962c97122d532c711ee24bf90b4d7e0591c5"),
                ("mcts-tiny|heuristic|pikachu-ex|rabbit-jumping#0.0", 167903156124630, "heuristic", 7, 1, 2, "B", 12, "84572c06b6afcc6a934561416d0e38aa79af581795672cc2636eb1121766ab22"),
                ("mcts-tiny|heuristic|pikachu-ex|rabbit-jumping#0.1", 167903156124630, "heuristic", 18, 3, 0, "B", 42, "a113e3ffbdaeff6e87eac8789961867c61d032653c3d020281ddfa93e6ac7e0a"),
                ("mcts-tiny|heuristic|rabbit-jumping|rabbit-jumping#0.0", 5400548583488633, "heuristic", 5, 0, 2, "B", 3, "aded877a7434a79cf1517a918dc50f861aea45796b959301ae52b438eae561b3"),
                ("mcts-tiny|heuristic|rabbit-jumping|rabbit-jumping#0.1", 5400548583488633, "mcts-tiny", 23, 2, 3, "B", 48, "cac5dd9c543e199dfce6805c00e7ce16d15e60b744f9615e5ba18a5a339d7aa6"),
            };
            var specs = new[]
            {
                AgentSpec.Parse("{\"id\":\"heuristic\",\"kind\":\"heuristic\"}", "t"),
                AgentSpec.Parse("{\"id\":\"mcts-tiny\",\"kind\":\"mcts\",\"mcts\":{\"iterations\":16,\"determinizations\":4,\"depth\":12}}", "t"),
            };
            var player = new GamePlayer(specs, RealDecks.Value, V2(), TestData.All, 1500);
            var schedule = Schedule.Gauntlet("mcts-tiny", new[] { "heuristic" }, new[] { "pikachu-ex", "honey-gather", "rabbit-jumping" }, DeckPairs.Unordered, 1, 9);
            var played = schedule.Games().Select(g => player.Play(g, searchLog: true)).OrderBy(r => r.Game.Id, StringComparer.Ordinal).ToList();
            Check.Eq(pinned.Length, played.Count);
            for (int i = 0; i < pinned.Length; i++)
            {
                var (r, p) = (played[i], pinned[i]);
                Check.Eq(p.Seed, r.Game.Seed, p.Id);
                Check.Eq(p.Decisions, r.Log!.Count, p.Id);
                Check.Eq(p.TranscriptSha256, DecisionFingerprint(r.Log), p.Id + ": default search decisions changed");
                Check.Eq(p.Id, r.Game.Id);
                Check.Eq((p.Winner, p.Turns, p.PointsA, p.PointsB, p.First), (r.WinnerAgent ?? "-", r.Outcome.Turns, r.Outcome.PointsA, r.Outcome.PointsB, r.Outcome.FirstSeat), p.Id);
            }
        });

        yield return ("Mcts prior: a spec with a prior or heuristic choices has its own canonical form and hash, and leaves the old ones alone", () =>
        {
            var prior = AgentSpec.Parse("{\"id\":\"a\",\"kind\":\"mcts\",\"mcts\":{\"prior\":\"heuristic\"}}", "t");
            Check.Eq("{\"kind\":\"mcts\",\"mcts\":{\"iterations\":200,\"determinizations\":8,\"depth\":40,\"rollout\":\"heuristic\",\"prior\":\"heuristic\",\"priorWeight\":1.5,\"firstPlayUrgency\":0.1,\"priorTemperature\":20}}", prior.CanonicalBehavior(),
                "no exploration with a prior: it is not used");
            Check.Eq("8128bc4aebc4ecbb49da7d067a8bf670ebdd2c19bca44ea1e4e4b1c285eb9e8a", prior.BehaviorHash(), "hash computed independently (python hashlib) from the text above");
            var choices = AgentSpec.Parse("{\"id\":\"b\",\"kind\":\"mcts\",\"mcts\":{\"rolloutChoices\":\"heuristic\"}}", "t");
            Check.Eq("{\"kind\":\"mcts\",\"mcts\":{\"iterations\":200,\"determinizations\":8,\"depth\":40,\"rollout\":\"heuristic\",\"exploration\":1,\"rolloutChoices\":\"heuristic\"}}", choices.CanonicalBehavior());
            Check.Eq("25a196cc2e2177e231e1b6c195f34d836e38dbf3ae295100331293551f01db9a", choices.BehaviorHash());
            var plain = AgentSpec.Parse("{\"id\":\"c\",\"kind\":\"mcts\"}", "t");
            Check.Eq("{\"kind\":\"mcts\",\"mcts\":{\"iterations\":200,\"determinizations\":8,\"depth\":40,\"rollout\":\"heuristic\",\"exploration\":1}}", plain.CanonicalBehavior(), "the form every earlier run was started with");
            Check.Eq(3, new[] { plain, prior, choices }.Select(s => s.BehaviorHash()).Distinct().Count());
            Check.Eq(prior.BehaviorHash(), AgentSpec.Parse("{\"id\":\"z\",\"kind\":\"mcts\",\"mcts\":{\"prior\":\"heuristic\",\"priorWeight\":1.5,\"priorTemperature\":20,\"firstPlayUrgency\":0.1}}", "t").BehaviorHash(), "the defaults spelled out");
            string H(string mcts) => AgentSpec.Parse("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"prior\":\"heuristic\"," + mcts + "}}", "t").BehaviorHash();
            foreach (var change in new[] { "\"priorWeight\":2", "\"firstPlayUrgency\":0.2", "\"priorTemperature\":30", "\"rolloutChoices\":\"heuristic\"" }) Check.True(H(change) != prior.BehaviorHash(), change);
        });

        yield return ("Mcts prior: settings that would do nothing, or contradict each other, are refused", () =>
        {
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"priorWeight\":2}}");                                          // knobs without a prior
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"firstPlayUrgency\":0.3}}");
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"priorTemperature\":5}}");
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"prior\":\"heuristic\",\"exploration\":2}}");                  // PUCT does not use it
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"prior\":\"heuristic\",\"priorWeight\":0}}");
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"prior\":\"heuristic\",\"priorWeight\":101}}");
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"prior\":\"heuristic\",\"firstPlayUrgency\":-0.1}}");
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"prior\":\"heuristic\",\"firstPlayUrgency\":1.5}}");
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"prior\":\"heuristic\",\"priorTemperature\":0}}");
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"prior\":\"magic\"}}");
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"rolloutChoices\":\"clever\"}}");
            Fail("{\"id\":\"x\",\"kind\":\"mcts\",\"mcts\":{\"rollout\":\"uniform\",\"rolloutChoices\":\"heuristic\"}}");  // uniform rollouts answer at random
            Check.Throws<ArgumentOutOfRangeException>(() => new MctsOptions { PriorWeight = 0 }.Validate());
            Check.Throws<ArgumentOutOfRangeException>(() => new MctsOptions { FirstPlayUrgency = -1 }.Validate());
            Check.Throws<ArgumentOutOfRangeException>(() => new MctsOptions { PriorTemperature = 0 }.Validate());
        });

        yield return ("Mcts prior: every mode keeps the search's accounting, and a prior's numbers are a probability that the report agrees with", () =>
        {
            var variants = new (string Name, MctsOptions Options)[]
            {
                ("prior", Options(PriorKind.Heuristic)), ("heuristic choices", Options(choices: ChoicePolicy.Heuristic)),
                ("both", Options(PriorKind.Heuristic, ChoicePolicy.Heuristic)), ("wide prior", Options(PriorKind.Heuristic, priorWeight: 5, fpu: 0, temperature: 40)),
            };
            foreach (var (name, options) in variants)
            {
                var (decisions, outcome) = Play(options, 11);
                Check.True(outcome.Turns > 0 && decisions.Count > 5, name);
                int searched = 0;
                foreach (var d in decisions)
                {
                    Check.True(d.Chosen != null, name);
                    if (d.Report == null) { Check.Eq(1, d.Legal); continue; }
                    searched++;
                    var r = d.Report; var st = r.Stats!;
                    Check.Eq(40, r.Iterations + r.Failed, name + ": every iteration finished or failed");
                    Check.Eq((long)r.Iterations, st.ExpansionIterations + st.TerminalInTree, name + ": an iteration adds a node or reaches a finished game");
                    Check.Eq((long)r.Iterations, st.RolloutCutoffs + st.RolloutTerminals, name);
                    Check.True(st.RootTried >= 1 && st.RootTried <= d.Legal && st.ChosenShare > 0 && st.ChosenShare <= 1 && st.VisitEntropy >= 0 && st.VisitEntropy <= 1, name);
                    if (options.Prior == PriorKind.None)
                    {
                        Check.True(r.Root.All(x => x.Prior == 0) && st.PriorOfChosen == 0 && st.PriorEntropy == 0, name + ": no prior, nothing reported");
                        continue;
                    }
                    Check.True(Math.Abs(r.Root.Sum(x => x.Prior) - 1) < 1e-9 && r.Root.All(x => x.Prior > 0), name + ": the root's priors are a probability");
                    Check.Eq(r.Root.First(x => ReferenceEquals(x.Action, r.Chosen)).Prior, st.PriorOfChosen, name + ": the prior of the chosen action is the one in the report");
                    Check.True(st.PriorEntropy >= 0 && st.PriorEntropy <= 1, name);
                }
                Check.True(searched > 3, name);
            }
        });

        yield return ("Mcts prior: the new modes are the same on one thread and on several, and on a second run", () =>
        {
            foreach (var (name, make) in new (string, Func<int, MctsOptions>)[]
            {
                ("prior", t => Options(PriorKind.Heuristic, threads: t)), ("choices", t => Options(choices: ChoicePolicy.Heuristic, threads: t)), ("both", t => Options(PriorKind.Heuristic, ChoicePolicy.Heuristic, threads: t)),
            })
            {
                var one = Play(make(1), 21); var again = Play(make(1), 21); var three = Play(make(3), 21);
                Check.Eq(one.Outcome, again.Outcome, name); Check.Eq(one.Outcome, three.Outcome, name + ": 3 threads");
                Check.Eq(one.Decisions.Count, three.Decisions.Count, name);
                Check.Seq(one.Decisions.Select(d => d.Report?.Stats?.WithoutTiming()), three.Decisions.Select(d => d.Report?.Stats?.WithoutTiming()), name + ": same counts on 1 and 3 threads");
                Check.Seq(one.Decisions.Select(d => d.Report?.Stats?.WithoutTiming()), again.Decisions.Select(d => d.Report?.Stats?.WithoutTiming()), name + ": same counts on a second run");
            }
        });

        yield return ("Mcts prior: the first iteration tries the action the prior likes best, the first of equals", () =>
        {
            for (long seed = 1; seed <= 4; seed++)
            {
                var (decisions, _) = Play(Options(PriorKind.Heuristic, iterations: 1, determinizations: 1), seed);
                var searched = decisions.Where(d => d.Report != null).ToList();
                Check.True(searched.Count > 3);
                foreach (var d in searched)
                {
                    var root = d.Report!.Root;
                    var visited = root.Select((x, i) => (x, i)).Where(p => p.x.Visits > 0).ToList();
                    Check.Eq(1, visited.Count, "one iteration visits one root action");
                    double max = root.Max(x => x.Prior);
                    Check.Eq(root.ToList().FindIndex(x => x.Prior == max), visited[0].i, "it is the first action with the highest prior");
                }
            }
        });

        yield return ("Mcts prior: a prior concentrates the visits on fewer root actions than trying everything once", () =>
        {
            double TriedShare(MctsOptions o)
            {
                double sum = 0; int n = 0;
                foreach (long seed in new long[] { 2, 4, 6 })
                    foreach (var d in Play(o, seed).Decisions.Where(d => d.Report != null && d.Legal >= 5))
                    { sum += d.Report!.Stats!.RootTried / (double)d.Legal; n++; }
                Check.True(n >= 5, $"decisions with five or more legal actions: {n}");
                return sum / n;
            }
            double without = TriedShare(Options()), with = TriedShare(Options(PriorKind.Heuristic));
            Check.True(with < without, $"root actions tried: {with:P0} with a prior, {without:P0} without");
        });

        yield return ("Mcts prior: the report shows a prior's numbers only when there is one", () =>
        {
            var s = new SearchSummary { Decisions = 10, Iterations = 400, Determinizations = 40, RootLegalSum = 60, PriorDecisions = 4, PriorOfChosenSum = 2.0, PriorEntropySum = 3.0 };
            var line = SearchLine.From("a", 1, s);
            Check.Eq(0.5, line.PriorOfChosenMean); Check.Eq(0.75, line.PriorEntropyMean);
            Check.True(double.IsNaN(SearchLine.From("b", 1, s with { PriorDecisions = 0, PriorOfChosenSum = 0, PriorEntropySum = 0 }).PriorOfChosenMean));
            var (decisions, _) = Play(Options(PriorKind.Heuristic), 5);
            var summary = SearchSummary.From(decisions);
            Check.Eq(summary.Decisions, summary.PriorDecisions, "every searched decision had a prior");
            Check.True(summary.PriorOfChosenSum > 0 && summary.PriorEntropySum > 0);
            Check.Eq(0L, SearchSummary.From(Play(Options(), 5).Decisions).PriorDecisions);
        });
    }
}
