using System.Text;
using PocketEngine.Ai.Mcts;
using PocketEngine.Cli;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Simulation;

namespace PocketEngine.Tests;

/// <summary>Search telemetry: what a search agent reports about each decision, that reporting it changes nothing, and how it reaches the records, the log and the report.</summary>
public static class SearchTelemetryTests
{
    private static readonly Lazy<List<DeckList>> RealDecks = new(() =>
        Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToList());

    private static Ruleset V2() => Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "rulesets", "pocket-v2.json"));

    private static MctsOptions Tiny(int iterations = 40, int determinizations = 4, int depth = 15, int threads = 1) =>
        new() { Iterations = iterations, Determinizations = determinizations, RolloutDepth = depth, Threads = threads };

    /// <summary>Plays one game of the search agent (seat A) against the heuristic and returns what the search agent reported, in order, with the outcome.</summary>
    private static (List<MctsDecisionRecord> Decisions, GameOutcome Outcome) Play(MctsOptions options, long seed, int deckA = 0, int deckB = 1, bool observe = true)
    {
        var db = TestData.All; var list = new List<MctsDecisionRecord>();
        var outcome = MctsArena.PlayGame(MctsArena.Mcts(db, options, observe ? list.Add : null), MctsArena.Heuristic(db), seed, RealDecks.Value[deckA], RealDecks.Value[deckB], V2(), db, 600);
        return (list, outcome);
    }

    private static AgentSpec Tiny(string id) => AgentSpec.Parse($"{{\"id\":\"{id}\",\"kind\":\"mcts\",\"mcts\":{{\"iterations\":8,\"determinizations\":2,\"depth\":10}}}}", "t");

    private static SimulationEnvironment Env() => new(new[] { AgentSpec.Parse("{\"id\":\"heuristic\",\"kind\":\"heuristic\"}", "t"), Tiny("mcts-tiny") }, RealDecks.Value, V2(), TestData.All);

    private static Schedule TinySchedule(int pairs = 1) =>
        Schedule.Gauntlet("mcts-tiny", new[] { "heuristic" }, RealDecks.Value.Take(2).Select(d => d.DeckId).ToList(), DeckPairs.Unordered, pairs, 4);

    private static string Temp() => Directory.CreateTempSubdirectory("tele").FullName;

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Search telemetry: every searched decision's numbers add up and stay in range", () =>
        {
            var (decisions, outcome) = Play(Tiny(), 11);
            Check.True(outcome.Turns > 0 && decisions.Count > 5);
            Check.Seq(Enumerable.Range(0, decisions.Count), decisions.Select(d => d.Decision), "decisions are numbered from 0 with no gaps");
            int searched = 0, forced = 0;
            foreach (var d in decisions)
            {
                Check.True(d.Source is "action" or "choice");
                Check.True((d.Source == "choice") == (d.ChoiceKind != null), "only a choice has a choice kind");
                Check.True(d.Chosen != null);
                if (d.Report == null) { forced++; Check.Eq(1, d.Legal); continue; }
                searched++;
                var r = d.Report; var st = r.Stats!;
                Check.True(d.Legal >= 2 && ReferenceEquals(d.Chosen, r.Chosen));
                Check.Eq(4, st.Determinizations); Check.Eq(r.Iterations + r.Failed, 40, "every iteration is finished or failed");
                Check.True(st.RootTried >= 1 && st.RootTried <= d.Legal);
                Check.Eq((long)r.Iterations, st.ExpansionIterations + st.TerminalInTree, "an iteration either adds a node or reaches a finished game");
                Check.True(st.RootExpansionIterations <= st.ExpansionIterations && st.RootExpansionIterations <= 4L * d.Legal, "root first visits: at most one per root action per tree");
                Check.Eq((long)r.Iterations, st.RolloutCutoffs + st.RolloutTerminals, "every iteration ends cut off or finished");
                Check.True(st.ExpansionDepthSum >= 0 && st.ExpansionDepthSum <= (long)st.MaxDepth * st.ExpansionIterations);
                Check.True(st.BranchingCount >= st.ExpansionIterations && st.BranchingSum >= st.BranchingCount, "at least one legal action at every position visited");
                Check.True(st.RolloutSteps <= 15L * r.Iterations && st.RolloutBranchingCount == st.RolloutSteps);
                Check.True(st.ChosenShare > 0 && st.ChosenShare <= 1 && st.VisitEntropy >= 0 && st.VisitEntropy <= 1 && st.Agreement >= 0 && st.Agreement <= 1);
                Check.True(st.ChosenMean >= 0 && st.ChosenMean <= 1 && st.ValueGap >= 0 && st.ResultSum >= 0 && st.ResultSum <= r.Iterations);
                Check.True(st.Time.WallMs >= st.Time.SamplingMs && st.Time.SamplingMs >= 0 && st.Time.ForkMs >= 0 && st.Time.TreeMs >= 0 && st.Time.RolloutMs >= 0 && st.Time.EvaluationMs >= 0);
                long rootVisits = r.Root.Sum(x => (long)x.Visits);
                Check.True(rootVisits <= r.Iterations && rootVisits >= r.Iterations - st.TerminalInTree, "each finished iteration visits one root action, unless it never left the root position");
            }
            Check.True(searched > 3, "the game had decisions to search");
        });

        yield return ("Search telemetry: with fewer iterations than root actions, every iteration is a root first visit and the tree is one action deep", () =>
        {
            var (decisions, _) = Play(Tiny(iterations: 3, determinizations: 1), 5);
            var wide = decisions.Where(d => d.Report != null && d.Legal >= 4).ToList();
            Check.True(wide.Count > 0, "the game had a decision with four or more legal actions");
            foreach (var d in wide)
            {
                var st = d.Report!.Stats!;
                Check.Eq(3L, st.RootExpansionIterations); Check.Eq(3L, st.ExpansionIterations); Check.Eq(0L, st.ExpansionDepthSum); Check.Eq(1, st.MaxDepth); Check.Eq(3, st.RootTried);
            }
        });

        yield return ("Search telemetry: when the budget covers the root, the rest of it goes deeper (the first visits are one per root action per tree)", () =>
        {
            var (decisions, _) = Play(Tiny(iterations: 160, determinizations: 2, depth: 12), 9);
            var some = decisions.Where(d => d.Report != null).ToList();
            Check.True(some.Count > 0);
            foreach (var d in some)
            {
                var st = d.Report!.Stats!;
                Check.Eq(2L * d.Legal, st.RootExpansionIterations, "each tree tried each root action once");
                Check.Eq(d.Legal, st.RootTried);
            }
            Check.True(some.Any(d => d.Report!.Stats!.MaxDepth >= 2), "with 80 iterations a tree gets past one action");
        });

        yield return ("Search telemetry: reporting it changes no decision, and its counts are the same on one thread and on several", () =>
        {
            var seen = Play(Tiny(), 21, observe: true); var unseen = Play(Tiny(), 21, observe: false);
            Check.Eq(seen.Outcome, unseen.Outcome, "an observed game is the same game as an unobserved one");
            var threaded = Play(Tiny(threads: 3), 21);
            Check.Eq(seen.Outcome, threaded.Outcome);
            Check.Eq(seen.Decisions.Count, threaded.Decisions.Count);
            for (int i = 0; i < seen.Decisions.Count; i++)
            {
                Check.Eq(seen.Decisions[i].Legal, threaded.Decisions[i].Legal); Check.Eq(seen.Decisions[i].Turn, threaded.Decisions[i].Turn);
                Check.Eq(seen.Decisions[i].Report?.Stats?.WithoutTiming(), threaded.Decisions[i].Report?.Stats?.WithoutTiming(), $"decision {i}: the same counts on 1 and 3 threads");
            }
            var again = Play(Tiny(), 21);
            Check.Seq(seen.Decisions.Select(d => d.Report?.Stats?.WithoutTiming()), again.Decisions.Select(d => d.Report?.Stats?.WithoutTiming()), "the same counts on a second run");
        });

        yield return ("Search summary: a game's summary adds its decisions, adding two summaries adds their fields, and without timing two plays agree", () =>
        {
            var (decisions, _) = Play(Tiny(), 3);
            var summary = SearchSummary.From(decisions);
            var searched = decisions.Where(d => d.Report != null).ToList();
            Check.Eq((long)searched.Count, summary.Decisions); Check.Eq((long)(decisions.Count - searched.Count), summary.Forced);
            Check.Eq(searched.Sum(d => (long)d.Report!.Iterations), summary.Iterations);
            Check.Eq(searched.Sum(d => d.Report!.Stats!.RootExpansionIterations), summary.RootExpansionIterations);
            Check.Eq(searched.Count(d => d.Source == "choice"), (int)summary.ChoiceDecisions);
            Check.Eq(searched.Max(d => d.Report!.Stats!.MaxDepth), summary.MaxDepth);
            var doubled = summary.Plus(summary);
            Check.Eq(summary.Iterations * 2, doubled.Iterations); Check.Eq(summary.MaxDepth, doubled.MaxDepth, "a maximum stays a maximum");
            Check.Eq(summary.WallMs * 2, doubled.WallMs);
            Check.True(summary.WallMs > 0);
            Check.Eq(0.0, summary.WithoutTiming().WallMs);
            Check.Eq(summary.WithoutTiming(), SearchSummary.From(Play(Tiny(), 3).Decisions).WithoutTiming());
        });

        yield return ("Search log: a log line round-trips, keeps the most visited root actions, and a forced decision has no search", () =>
        {
            // A game that has a decision with one legal answer (most do): look for one.
            List<MctsDecisionRecord> decisions = null!;
            for (long seed = 1; seed < 40 && (decisions == null || !decisions.Any(d => d.Report == null)); seed++) decisions = Play(Tiny(), seed).Decisions;
            var searched = decisions.First(d => d.Report != null); var forced = decisions.First(d => d.Report == null);
            var line = SearchLogLine.From("g1", "A", "mcts-tiny", searched);
            Check.Eq(line, SearchLogLine.Parse(line.ToJsonLine()));
            Check.True(line.Stats != null && line.Chosen!.Contains("\"type\"") && line.Top.Count == Math.Min(SearchLogLine.TopRoots, searched.Legal));
            Check.True(line.Top.Zip(line.Top.Skip(1)).All(p => p.First.Visits >= p.Second.Visits), "most visited first");
            Check.Eq(line.Top[0].Visits, searched.Report!.Root.Max(r => r.Visits));
            var f = SearchLogLine.From("g1", "A", "mcts-tiny", forced);
            Check.True(f.Stats == null && f.Top.Count == 0 && f.Legal == 1 && f.Chosen != null);
            Check.Throws<System.Text.Json.JsonException>(() => SearchLogLine.Parse(line.ToJsonLine().Replace("}", ",\"extra\":1}")));
        });

        yield return ("Search telemetry in a game: the search seat has a summary and a log, the heuristic seat has neither, and asking for the log changes nothing else", () =>
        {
            var env = Env(); var player = env.Player(600);
            foreach (var game in TinySchedule().Games())
            {
                var plain = player.Play(game); var logged = player.Play(game, searchLog: true);
                bool searchIsA = game.SeatAAgent == "mcts-tiny";
                Check.True(plain.Log == null && logged.Log != null);
                Check.True((searchIsA ? plain.SearchA : plain.SearchB) != null && (searchIsA ? plain.SearchB : plain.SearchA) == null);
                Check.Eq(plain.WithoutTiming() with { Log = null }, logged.WithoutTiming() with { Log = null }, "the log is the only difference");
                var s = searchIsA ? logged.SearchA! : logged.SearchB!;
                Check.Eq((int)(s.Decisions + s.Forced), logged.Log!.Count, "one line per decision");
                Check.True(logged.Log.All(l => l.Seat == (searchIsA ? "A" : "B") && l.Agent == "mcts-tiny" && l.Game == game.Id));
                Check.Seq(logged.WithoutTiming().Log!, player.Play(game, true).WithoutTiming().Log!, "the same log on a second play");
            }
        });

        yield return ("Search telemetry in a run: records carry the summaries, the log is written, deduplicated and repaired, and none of it depends on threads", () =>
        {
            var dir = Temp();
            try
            {
                var env = Env(); var player = env.Player(600); var schedule = TinySchedule(2);
                RunStore Fresh(string name) => RunStore.Create(Path.Combine(dir, name), RunManifest.Create(schedule, "t", env, 600));
                var one = Fresh("one"); var four = Fresh("four");
                TournamentRunner.Run(one, player, new RunOptions(1, SearchLog: true));
                TournamentRunner.Run(four, player, new RunOptions(4, SearchLog: true));
                var a = one.ReadRecords(); var b = four.ReadRecords();
                Check.Seq(a.Select(r => r.WithoutTiming()).OrderBy(r => r.Id, StringComparer.Ordinal), b.Select(r => r.WithoutTiming()).OrderBy(r => r.Id, StringComparer.Ordinal), "records, search summaries included");
                Check.True(a.All(r => (r.SeatA == "mcts-tiny" ? r.SearchA : r.SearchB) != null && (r.SeatA == "mcts-tiny" ? r.SearchB : r.SearchA) == null));
                var rec = a[0];
                Check.Eq(rec, GameRecord.Parse(rec.ToJsonLine()), "a record with a search summary round-trips");
                var logA = one.ReadSearchLog(); var logB = four.ReadSearchLog();
                int expected = a.Sum(r => (int)((r.SearchA ?? r.SearchB)!.Decisions + (r.SearchA ?? r.SearchB)!.Forced));
                Check.Eq(expected, logA.Count); Check.Eq(expected, logB.Count);
                Check.Eq(logA.Count, logA.Select(l => (l.Game, l.Seat, l.Decision)).Distinct().Count());
                Check.Seq(logA.OrderBy(l => l.Game, StringComparer.Ordinal).ThenBy(l => l.Decision).Select(l => l.WithoutTiming()), logB.OrderBy(l => l.Game, StringComparer.Ordinal).ThenBy(l => l.Decision).Select(l => l.WithoutTiming()));

                // Without the flag no log is written, and the records are the same.
                var quiet = Fresh("quiet"); TournamentRunner.Run(quiet, player, new RunOptions(2));
                Check.True(!File.Exists(quiet.SearchLogPath));
                Check.Seq(a.Select(r => r.WithoutTiming()).OrderBy(r => r.Id, StringComparer.Ordinal), quiet.ReadRecords().Select(r => r.WithoutTiming()).OrderBy(r => r.Id, StringComparer.Ordinal));

                // A crash after a game's log lines but before its record: the game is played again, its lines are there twice, and a read gives each once.
                var lines = File.ReadAllLines(one.GamesPath);
                File.WriteAllLines(one.GamesPath, lines.Take(lines.Length - 1));
                var again = TournamentRunner.Run(one, player, new RunOptions(1, SearchLog: true));
                Check.Eq(1, again.PlayedNow);
                Check.True(File.ReadAllLines(one.SearchLogPath).Length > expected, "the replayed game's lines are in the file twice");
                Check.Eq(expected, one.ReadSearchLog().Count, "and read once");

                // A torn last line is not a line, and repair cuts it off; a damaged complete line is refused.
                long whole = new FileInfo(one.SearchLogPath).Length;
                File.AppendAllText(one.SearchLogPath, "{\"game\":\"x\",\"seat\":\"A\"", new UTF8Encoding(false));
                Check.Eq(expected, one.ReadSearchLog().Count);
                Check.Eq(expected, one.ReadSearchLog(repair: true).Count);
                Check.Eq(whole, new FileInfo(one.SearchLogPath).Length);
                File.AppendAllText(one.SearchLogPath, "not a line\n");
                var e = Check.Throws<InvalidDataException>(() => one.ReadSearchLog());
                Check.True(e.Message.Contains("is not a search log line"), e.Message);
            }
            finally { Directory.Delete(dir, true); }
        });

        yield return ("Search report: the ratios are the sums divided, the section appears only when a search agent played, and the CSV follows", () =>
        {
            var s = new SearchSummary
            {
                Decisions = 10, Forced = 2, ChoiceDecisions = 3, Iterations = 2000, Determinizations = 80, RootLegalSum = 60, RootTriedSum = 60, ExpansionIterations = 1900, RootExpansionIterations = 480,
                TerminalInTree = 100, ExpansionDepthSum = 1900, MaxDepth = 4, BranchingSum = 8000, BranchingCount = 2000, RolloutSteps = 40000, RolloutCutoffs = 500, RolloutTerminals = 1500,
                RolloutBranchingSum = 200000, RolloutBranchingCount = 40000, States = 800, Merges = 20, ChosenShareSum = 3, VisitEntropySum = 9, AgreementSum = 5, ChosenMeanSum = 6, ValueGapSum = 0.5, ResultSum = 1200,
                SamplingMs = 10, ForkMs = 30, TreeMs = 160, RolloutMs = 790, EvaluationMs = 10, WallMs = 500,
            };
            var line = SearchLine.From("a", 3, s);
            Check.Eq((3, 10L, 2L), (line.Games, line.Decisions, line.Forced));
            Check.Eq(0.3, line.ChoiceShare); Check.Eq(6.0, line.LegalMean); Check.Eq(200.0, line.IterationsPerDecision); Check.Eq(25.0, line.IterationsPerTree);
            Check.Eq(1.0, line.RootTriedShare); Check.Eq(0.24, line.RootExpansionShare); Check.Eq(0.95, line.ExpansionShare); Check.Eq(0.05, line.TerminalShare);
            Check.Eq(1.0, line.ExpansionDepthMean); Check.Eq(4, line.MaxDepth); Check.Eq(4.0, line.BranchingMean); Check.Eq(20.0, line.RolloutLengthMean); Check.Eq(0.25, line.CutoffShare);
            Check.Eq(5.0, line.RolloutBranchingMean); Check.Eq(0.3, line.ChosenShareMean); Check.Eq(0.9, line.VisitEntropyMean); Check.Eq(0.5, line.AgreementMean); Check.Eq(0.05, line.ValueGapMean);
            Check.Eq(0.6, line.ResultMean); Check.Eq(10.0, line.StatesPerTree); Check.Eq(0.01, line.MergeShare);
            Check.Eq(50.0, line.DecisionMs); Check.Eq(0.01, line.SamplingShare); Check.Eq(0.03, line.ForkShare); Check.Eq(0.16, line.TreeShare); Check.Eq(0.79, line.RolloutShare); Check.Eq(0.01, line.EvaluationShare);
            Check.Eq(495.0, line.IterationMicros, "(30 + 160 + 790 + 10) ms = 990 ms over 2000 iterations");
            Check.True(double.IsNaN(SearchLine.From("b", 0, new SearchSummary()).RootExpansionShare), "nothing searched, nothing to divide");

            var env = Env(); var schedule = TinySchedule();
            var manifest = RunManifest.Create(schedule, "fixture", env, 600);
            var player = env.Player(600);
            var records = schedule.Games().Select(g => GameRecord.From(player.Play(g), TimeSpan.Zero)).ToList();
            var report = RunReport.Build(manifest, records, 0);
            Check.Eq(1, report.Search.Count); Check.Eq("mcts-tiny", report.Search[0].Agent); Check.Eq(records.Count, report.Search[0].Games);
            Check.Eq(records.Sum(r => (r.SearchA ?? r.SearchB)!.Decisions), report.Search[0].Decisions);
            var md = ReportWriter.Markdown(report);
            Check.True(md.Contains("## How the search agents searched") && md.Contains("`mcts-tiny`") && md.Contains("Root first visits"));
            Check.True(ReportWriter.CsvFiles(report).ContainsKey("search.csv") && ReportWriter.CsvFiles(report)["search.csv"].Split('\n')[0].StartsWith("agent,games,decisions"));
            Check.Eq(2, ReportWriter.CsvFiles(report)["search.csv"].TrimEnd('\n').Split('\n').Length, "a header and one agent");
            var plain = RunReport.Build(manifest, records.Select(r => r with { SearchA = null, SearchB = null }).ToList(), 0);
            Check.Eq(0, plain.Search.Count);
            Check.True(!ReportWriter.Markdown(plain).Contains("How the search agents searched") && !ReportWriter.CsvFiles(plain).ContainsKey("search.csv"));
            System.Text.Json.JsonDocument.Parse(ReportWriter.Json(report)).Dispose();
        });

        yield return ("Tournament command: --search-log writes the log and status and report show it", () =>
        {
            var dir = Temp();
            try
            {
                var root = World.RepoRoot();
                var agents = Path.Combine(dir, "agents"); Directory.CreateDirectory(agents);
                File.WriteAllText(Path.Combine(agents, "heuristic.json"), "{\"id\":\"heuristic\",\"kind\":\"heuristic\"}");
                File.WriteAllText(Path.Combine(agents, "mcts-tiny.json"), "{\"id\":\"mcts-tiny\",\"kind\":\"mcts\",\"mcts\":{\"iterations\":8,\"determinizations\":2,\"depth\":10}}");
                string decks = $"{RealDecks.Value[0].DeckId},{RealDecks.Value[1].DeckId}";
                string[] common = { "--gauntlet", "mcts-tiny", "--agents", "heuristic", "--decks", decks, "--agents-dir", agents, "--games-parallel", "2" };
                var logged = Path.Combine(dir, "logged"); var plain = Path.Combine(dir, "plain");
                Check.Eq(0, TournamentCommand.Run(new[] { "run" }.Concat(common).Concat(new[] { "--out", logged, "--search-log" }).ToArray(), root, new StringWriter()));
                Check.Eq(0, TournamentCommand.Run(new[] { "run" }.Concat(common).Concat(new[] { "--out", plain }).ToArray(), root, new StringWriter()));
                Check.True(File.Exists(Path.Combine(logged, RunStore.SearchLogFile)) && !File.Exists(Path.Combine(plain, RunStore.SearchLogFile)));
                var o = new StringWriter();
                Check.Eq(0, TournamentCommand.Run(new[] { "status", logged }, root, o));
                Check.True(o.ToString().Contains("search log:") && o.ToString().Contains("decisions in search.jsonl"), o.ToString());
                o = new StringWriter();
                Check.Eq(0, TournamentCommand.Run(new[] { "status", plain }, root, o));
                Check.True(!o.ToString().Contains("search log:"));
                o = new StringWriter();
                Check.Eq(0, TournamentCommand.Run(new[] { "report", plain, "--bootstrap", "0", "--no-files" }, root, o));
                Check.True(o.ToString().Contains("## How the search agents searched"), "the summaries are in the records whether or not the log was asked for");
                var files = new StringWriter();
                Check.Eq(0, TournamentCommand.Run(new[] { "report", logged, "--bootstrap", "0" }, root, files));
                Check.True(File.Exists(Path.Combine(logged, "report", "search.csv")));
            }
            finally { Directory.Delete(dir, true); }
        });
    }
}
