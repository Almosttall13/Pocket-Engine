using System.Globalization;
using System.Text.Json;
using PocketEngine.Ai.Mcts;
using PocketEngine.Cli;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Simulation;

namespace PocketEngine.Tests;

/// <summary>The statistics under the reports: intervals, quantiles, a fixed random generator, Bradley-Terry ratings and the sequential test.</summary>
public static class SimulationStatsTests
{
    private static void Near(double expected, double actual, double tolerance, string what = "") =>
        Check.True(Math.Abs(expected - actual) <= tolerance, $"{what}: expected {expected} +/- {tolerance}, got {actual}");

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Stats: the Wilson interval is the arena's, and a tally scores a draw as half a win", () =>
        {
            foreach (var (w, l, d) in new[] { (7, 3, 2), (48, 23, 1), (64, 36, 0), (0, 10, 0), (10, 0, 0) })
            {
                var arena = new ArenaResult(w, l, d, 0, TimeSpan.Zero);
                var t = Tally.Of(w, l, d);
                Near(arena.Score, t.Score, 1e-12, "score");
                Near(arena.Interval95().Low, t.Low, 1e-12, "low"); Near(arena.Interval95().High, t.High, 1e-12, "high");
            }
            var none = Tally.Of(0, 0, 0);
            Check.True(double.IsNaN(none.Score) && none.Games == 0);
            Check.Eq(Tally.Of(2, 1, 1), Tally.OfScores(new[] { 1.0, 0.0, 0.5, 1.0 }));
        });

        yield return ("Stats: mean, variance and quantiles", () =>
        {
            var x = new double[] { 1, 2, 3, 4 };
            Near(2.5, Stats.Mean(x), 1e-12); Near(5.0 / 3, Stats.Variance(x), 1e-12);
            Near(2.5, Stats.Quantile(x, 0.5), 1e-12); Near(1, Stats.Quantile(x, 0), 1e-12); Near(4, Stats.Quantile(x, 1), 1e-12); Near(1.3, Stats.Quantile(x, 0.1), 1e-12);
            Near(10, Stats.Quantile(new double[] { 10 }, 0.9), 1e-12);
            Check.True(double.IsNaN(Stats.Quantile(Array.Empty<double>(), 0.5)) && double.IsNaN(Stats.Mean(Array.Empty<double>())));
            Check.Eq(0.0, Stats.Variance(new double[] { 5 }));
        });

        yield return ("Stats: the resampling generator's numbers are pinned (the standard SplitMix64 sequence) and stay in range", () =>
        {
            var g = new SplitMix64(1234567);
            Check.Eq(6457827717110365317UL, g.Next()); Check.Eq(3203168211198807973UL, g.Next()); Check.Eq(9817491932198370423UL, g.Next());
            var h = new SplitMix64(7);
            for (int i = 0; i < 10000; i++) { Check.True(h.NextInt(13) is >= 0 and < 13); var d = h.NextDouble(); Check.True(d >= 0 && d < 1); }
        });

        yield return ("Bradley-Terry: matches an independent fit, is symmetric, recovers known strengths, and refuses what cannot be compared", () =>
        {
            // Reference values from a separate implementation (python), pseudo-game included.
            var r = BradleyTerry.Fit(new double[,] { { 0, 7, 9 }, { 3, 0, 6 }, { 1, 4, 0 } })!;
            Near(144.116642, r[0], 1e-4); Near(-24.297495, r[1], 1e-4); Near(-119.819147, r[2], 1e-4); Near(0, r.Sum(), 1e-9, "ratings average 0");
            var w = BradleyTerry.Fit(new double[,] { { 0, 10 }, { 0, 0 } })!;
            Near(264.443859, w[0], 1e-4, "an agent that won everything has a finite rating"); Near(-264.443859, w[1], 1e-4);
            var s = BradleyTerry.Fit(new double[,] { { 0, 5 }, { 5, 0 } })!;
            Near(0, s[0], 1e-9); Near(0, s[1], 1e-9);
            // Expected points from known strengths 0, 100, 200 over 10,000 games per pair: the fit gives them back (mean 0).
            double[] truth = { 0, 100, 200 }; var p = new double[3, 3];
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) if (i != j) p[i, j] = 10000 / (1 + Math.Pow(10, (truth[j] - truth[i]) / 400));
            var f = BradleyTerry.Fit(p)!;
            Near(-100, f[0], 0.5); Near(0, f[1], 0.5); Near(100, f[2], 0.5);
            Check.True(BradleyTerry.Fit(new double[,] { { 0, 3, 0, 0 }, { 2, 0, 0, 0 }, { 0, 0, 0, 4 }, { 0, 0, 1, 0 } }) == null, "two groups that never met");
            Check.True(BradleyTerry.Fit(new double[,] { { 0, 3, 0 }, { 2, 0, 0 }, { 0, 0, 0 } }) == null, "an agent with no games");
        });

        yield return ("Sequential test: bounds, the log-likelihood ratio and parameter checks", () =>
        {
            var p = new SprtParameters();
            Near(Math.Log(0.95 / 0.05), p.UpperBound, 1e-12); Near(-Math.Log(0.95 / 0.05), p.LowerBound, 1e-12);
            Check.Eq((0.5, 0.55), (p.Mu0, p.Mu1));
            var nw = new SprtParameters(SprtTest.NotWorse, 0.1);
            Near(0.4, nw.Mu0, 1e-12); Near(0.5, nw.Mu1, 1e-12);
            Near(2.5, Sprt.Llr(100, 0.55, 0.05, p), 1e-9, "100 pairs, mean .55, variance .05: 100 x .05 x (.55 - .525) / .05");
            Near(-2.5, Sprt.Llr(100, 0.50, 0.05, p), 1e-9);
            Check.True(Sprt.Llr(10, 0.7, 0, p) < double.PositiveInfinity, "a zero variance does not divide by zero");
            Check.Throws<ArgumentException>(() => new SprtParameters(Margin: 0).Validate());
            Check.Throws<ArgumentException>(() => new SprtParameters(Margin: 0.5).Validate());
            Check.Throws<ArgumentException>(() => new SprtParameters(Alpha: 0).Validate());
            Check.Throws<ArgumentException>(() => new SprtParameters(Beta: 0.6).Validate());
            Check.Throws<ArgumentException>(() => new SprtParameters(MinRounds: 0).Validate());
            Check.Throws<ArgumentException>(() => new SprtParameters(MinRounds: 5, MaxRounds: 4).Validate());
            new SprtParameters().Validate();
        });

        yield return ("Sequential test: no decision before the minimum round, the first crossing decides, and the rounds can run out", () =>
        {
            IReadOnlyList<double> Round(double v, int n = 3) => Enumerable.Repeat(v, n).ToList();
            var p = new SprtParameters(Margin: 0.1, MinRounds: 2, MaxRounds: 5);
            // Every pair won: LLR is huge from the first look, but the first look is at round 2.
            var win = Sprt.Evaluate(new[] { Round(1), Round(1), Round(1) }, p);
            Check.Eq(SprtDecision.AcceptH1, win.Decision); Check.Eq(1, win.Looks.Count); Check.Eq(2, win.Looks[0].Round); Check.Eq(6, win.Looks[0].Pairs);
            Check.Eq(SprtDecision.AcceptH0, Sprt.Evaluate(new[] { Round(0), Round(0) }, p).Decision);
            Check.Eq(SprtDecision.Continue, Sprt.Evaluate(new[] { Round(1) }, p).Decision);
            Check.Eq(0, Sprt.Evaluate(new[] { Round(1) }, p).Looks.Count);
            // Scores that sit between the hypotheses never cross; after MaxRounds the answer is inconclusive.
            var mixed = new[] { new List<double> { 1, 0.5, 0.5 }, new List<double> { 0.5, 0.5, 0.5 } };
            Check.Eq(SprtDecision.Continue, Sprt.Evaluate(mixed, p).Decision);
            var long5 = Enumerable.Range(0, 5).Select(i => (IReadOnlyList<double>)new List<double> { 1, 0, 0.5 }).ToList();
            var inconclusive = Sprt.Evaluate(long5, p);
            Check.Eq(SprtDecision.Inconclusive, inconclusive.Decision); Check.Eq(4, inconclusive.Looks.Count);
            Check.True(Sprt.Evaluate(long5.Concat(new[] { (IReadOnlyList<double>)Round(1) }).ToList(), p).Decision == SprtDecision.Inconclusive, "rounds past the maximum are not looked at");
        });

        yield return ("Sequential test: error rates are near the nominal ones (simulated pairs of games, 21 pairs a round)", () =>
        {
            SprtDecision Once(SprtParameters sp, double winChance, SplitMix64 rng)
            {
                var rounds = new List<IReadOnlyList<double>>();
                for (int r = 0; r < sp.MaxRounds; r++)
                    rounds.Add(Enumerable.Range(0, 21).Select(_ => ((rng.NextDouble() < winChance ? 1 : 0) + (rng.NextDouble() < winChance ? 1 : 0)) / 2.0).ToList());
                return Sprt.Evaluate(rounds, sp).Decision;
            }
            double Rate(SprtParameters sp, double winChance, SprtDecision what, ulong seed)
            {
                var rng = new SplitMix64(seed); int n = 400, hit = 0;
                for (int i = 0; i < n; i++) if (Once(sp, winChance, rng) == what) hit++;
                return hit / (double)n;
            }
            var better = new SprtParameters(Margin: 0.05, MinRounds: 2, MaxRounds: 30);
            double typeOne = Rate(better, 0.50, SprtDecision.AcceptH1, 1);
            double power = Rate(better, 0.55, SprtDecision.AcceptH1, 2);
            double reject = Rate(better, 0.45, SprtDecision.AcceptH0, 3);
            Check.True(typeOne <= 0.10, $"H1 accepted when the candidate is only equal: {typeOne:P1} (nominal 5%)");
            Check.True(power >= 0.80, $"H1 accepted when the candidate is 5 points better: {power:P1}");
            Check.True(reject >= 0.80, $"H0 accepted when the candidate is 5 points worse: {reject:P1}");
        });
    }
}

/// <summary>Reports from records: every number checked against games whose results are written out by hand, then against a real run.</summary>
public static class RunReportTests
{
    private static readonly Lazy<List<DeckList>> RealDecks = new(() =>
        Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToList());

    private static AgentSpec Spec(string id, string kind) => AgentSpec.Parse($"{{\"id\":\"{id}\",\"kind\":\"{kind}\"}}", "t");

    private static SimulationEnvironment Env(params AgentSpec[] specs) =>
        new(specs.Length > 0 ? specs : new[] { Spec("heuristic", "heuristic"), Spec("uniform", "uniform") }, RealDecks.Value, Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "rulesets", "pocket-v2.json")), TestData.All);

    private static GameRecord Rec(PlannedGame g, string? winnerSeat, int turns, string reason = "Points", string? first = "A", RecordStatus status = RecordStatus.Finished) => new()
    {
        Id = g.Id, Matchup = g.MatchupId, Pair = g.Pair, Game = g.Game, Seed = g.Seed, SeatA = g.SeatAAgent, SeatB = g.SeatBAgent, DeckA = g.DeckA, DeckB = g.DeckB,
        Status = status, WinnerSeat = winnerSeat, Winner = winnerSeat == "A" ? g.SeatAAgent : winnerSeat == "B" ? g.SeatBAgent : null, Turns = turns,
        Reason = status == RecordStatus.Finished ? reason : null, FirstSeat = first, PointsA = 0, PointsB = 0,
    };

    /// <summary>heuristic (agent A) against uniform over (deck 0, deck 1), two pairs: four games with outcomes chosen so every table can be worked out on paper.</summary>
    private static (RunManifest Manifest, List<GameRecord> Records, string D0, string D1) Fixture()
    {
        string d0 = RealDecks.Value[0].DeckId, d1 = RealDecks.Value[1].DeckId;
        var schedule = new Schedule(new[] { new Matchup("heuristic", "uniform", d0, d1) }, 2, 1);
        var g = schedule.Games().ToList();
        var records = new List<GameRecord>
        {
            Rec(g[0], "A", 10, first: "A"),                        // heuristic (seat A, deck 0) wins
            Rec(g[1], "A", 12, first: "B"),                        // uniform (seat A, deck 0) wins
            Rec(g[2], null, 30, "TurnLimit", first: "A"),          // a draw
            Rec(g[3], "B", 20, first: "B"),                        // heuristic (seat B, deck 1) wins
        };
        return (RunManifest.Create(schedule, "fixture", Env(), 600), records, d0, d1);
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Report: every table of a hand-made run is the number worked out on paper", () =>
        {
            var (m, recs, d0, d1) = Fixture();
            var r = RunReport.Build(m, recs, bootstrap: 0);
            Check.Eq((4, 4, 0), (r.GamesRecorded, r.GamesPlanned, r.Errors));
            var h = r.Agents.Single(a => a.Agent == "heuristic"); var u = r.Agents.Single(a => a.Agent == "uniform");
            Check.Eq((2, 1, 1), (h.Overall.Wins, h.Overall.Losses, h.Overall.Draws)); Check.Eq((1, 2, 1), (u.Overall.Wins, u.Overall.Losses, u.Overall.Draws));
            Check.Eq(0.625, h.Overall.Score); Check.Eq(0.375, u.Overall.Score);
            Check.True(h.Rating > 0 && Math.Abs(h.Rating!.Value + u.Rating!.Value) < 1e-9, "two agents rate as opposites around 0");
            Check.True(h.RatingLow == null, "no bootstrap, no interval");

            var pair = r.AgentPairs.Single();
            Check.Eq(("heuristic", "uniform"), (pair.AgentA, pair.AgentB)); Check.Eq(0.625, pair.ScoreOfA.Score);
            Check.Eq((4, 18.0, 16.0, 10, 30), (pair.Length.Games, pair.Length.Mean, pair.Length.Median, pair.Length.Min, pair.Length.Max));
            Check.Eq(10.6, Math.Round(pair.Length.P10, 6)); Check.Eq(27.0, pair.Length.P90);

            var byDeck = r.AgentDecks.Where(d => d.Agent == "heuristic").ToDictionary(d => d.Deck);
            Check.Eq((1, 0, 1), (byDeck[d0].Overall.Wins, byDeck[d0].Overall.Losses, byDeck[d0].Overall.Draws));
            Check.Eq((1, 1, 0), (byDeck[d1].Overall.Wins, byDeck[d1].Overall.Losses, byDeck[d1].Overall.Draws));

            var cells = r.DeckMatrices.Single().Cells.ToDictionary(c => (c.DeckA, c.DeckB));
            Check.Eq(2, cells.Count);
            Check.Eq((1, 0, 1), (cells[(d0, d1)].ScoreOfA.Wins, cells[(d0, d1)].ScoreOfA.Losses, cells[(d0, d1)].ScoreOfA.Draws));
            Check.Eq((1, 1, 0), (cells[(d1, d0)].ScoreOfA.Wins, cells[(d1, d0)].ScoreOfA.Losses, cells[(d1, d0)].ScoreOfA.Draws));

            // First mover: won, lost, drew, won.
            Check.Eq((4, 0), (r.FirstMover.KnownGames, r.FirstMover.UnknownGames));
            Check.Eq((2, 1, 1), (r.FirstMover.FirstMover.Wins, r.FirstMover.FirstMover.Losses, r.FirstMover.FirstMover.Draws));

            Check.Seq(new[] { ("Points", 3), ("draw (TurnLimit)", 1) }, r.Endings.Select(e => (e.Ending, e.Games)), "endings");
            Check.Seq(new[] { ("1-5", 0), ("6-10", 1), ("11-15", 1), ("16-20", 1), ("21-25", 0), ("26-30", 1) }, r.TurnHistogram.Select(x => (x.Turns, x.Games)), "histogram");
        });

        yield return ("Report: games that threw are counted and left out, step-limit games are draws, and records without a first seat are said not to have one", () =>
        {
            var (m, recs, _, _) = Fixture();
            var g = m.ToSchedule().Games().ToList();
            var withError = recs.Take(3).Append(GameRecord.Failed(g[3], new InvalidOperationException("boom"), TimeSpan.Zero)).ToList();
            var r = RunReport.Build(m, withError, 0);
            Check.Eq((4, 1), (r.GamesRecorded, r.Errors)); Check.Eq(3, r.Agents.Sum(a => a.Overall.Games) / 2);
            var limit = recs.Select((x, i) => i == 2 ? x with { Status = RecordStatus.StepLimit, Reason = null } : x).ToList();
            var rl = RunReport.Build(m, limit, 0);
            Check.Eq(1, rl.StepLimitGames); Check.True(rl.Endings.Any(e => e.Ending == "step limit")); Check.Eq(1, rl.Agents.First(a => a.Agent == "heuristic").Overall.Draws);
            var old = recs.Select(x => x with { FirstSeat = null, PointsA = null, PointsB = null }).ToList();
            var ro = RunReport.Build(m, old, 0);
            Check.Eq((0, 4), (ro.FirstMover.KnownGames, ro.FirstMover.UnknownGames));
            Check.True(ReportWriter.Markdown(ro).Contains("do not say who moved first"));
        });

        yield return ("Report: ratings can be anchored, an unknown anchor is refused, and agents that never met are said to be incomparable", () =>
        {
            var (m, recs, _, _) = Fixture();
            var anchored = RunReport.Build(m, recs, 0, "uniform");
            Check.Eq(0.0, Math.Round(anchored.Agents.Single(a => a.Agent == "uniform").Rating!.Value, 9));
            Check.True(anchored.Agents.Single(a => a.Agent == "heuristic").Rating > 0);
            Check.Throws<ArgumentException>(() => RunReport.Build(m, recs, 0, "ghost"));

            var env = Env(Spec("a", "heuristic"), Spec("b", "uniform"), Spec("c", "heuristic"), Spec("d", "uniform"));
            string d = RealDecks.Value[0].DeckId;
            var schedule = new Schedule(new[] { new Matchup("a", "b", d, d), new Matchup("c", "d", d, d) }, 1, 1);
            var games = schedule.Games().ToList();
            var split = RunReport.Build(RunManifest.Create(schedule, "split", env, 600), games.Select(g => Rec(g, "A", 10)).ToList(), 0);
            Check.True(split.RatingsNote != null && split.Agents.All(a => a.Rating == null));
            Check.True(ReportWriter.Markdown(split).Contains("never met"));
        });

        yield return ("Report: rating intervals come from resampling whole pairs, are reproducible, and contain the rating", () =>
        {
            var (m, recs, _, _) = Fixture();
            var a = RunReport.Build(m, recs, 100); var b = RunReport.Build(m, recs, 100);
            Check.Eq(ReportWriter.Json(a), ReportWriter.Json(b));
            foreach (var l in a.Agents) Check.True(l.RatingLow <= l.Rating && l.Rating <= l.RatingHigh, $"{l.Agent}: {l.RatingLow} <= {l.Rating} <= {l.RatingHigh}");
            Check.Eq(100, a.Bootstrap);
        });

        yield return ("Report: a real run's tables add up, and the report is the same whatever number of threads played it", () =>
        {
            var dir = Directory.CreateTempSubdirectory("rep").FullName;
            try
            {
                var env = Env(); var player = env.Player(600);
                var schedule = Schedule.RoundRobin(new[] { "heuristic", "uniform" }, RealDecks.Value.Take(3).Select(d => d.DeckId).ToList(), DeckPairs.Unordered, 2, 5);
                string Report(string name, int threads)
                {
                    var store = RunStore.Create(Path.Combine(dir, name), RunManifest.Create(schedule, "t", env, 600, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)));
                    TournamentRunner.Run(store, player, new RunOptions(threads));
                    var rep = RunReport.Build(store.ReadManifest(), store.ReadRecords(), 50);
                    int n = rep.GamesRecorded;
                    Check.Eq(24, n);
                    Check.Eq(n * 2, rep.Agents.Sum(a => a.Overall.Games), "each game counts for both agents");
                    Check.Eq(n, rep.AgentPairs.Sum(p => p.ScoreOfA.Games));
                    Check.Eq(n * 2, rep.AgentDecks.Sum(x => x.Overall.Games));
                    Check.Eq(n, rep.DeckMatrices.SelectMany(x => x.Cells).Sum(c => c.ScoreOfA.Games));
                    Check.Eq(n, rep.Endings.Sum(e => e.Games)); Check.Eq(n, rep.TurnHistogram.Sum(x => x.Games));
                    Check.Eq((n, 0), (rep.FirstMover.KnownGames, rep.FirstMover.UnknownGames));
                    Check.True(rep.Agents.All(a => a.Overall.Wins + a.Overall.Losses + a.Overall.Draws == a.Overall.Games));
                    Check.Eq(rep.Agents.Single(a => a.Agent == "heuristic").Overall.Wins, rep.Agents.Single(a => a.Agent == "uniform").Overall.Losses, "one agent's win is the other's loss");
                    return ReportWriter.Markdown(rep) + ReportWriter.Json(rep);
                }
                Check.Eq(Report("one", 1), Report("four", 4));
            }
            finally { Directory.Delete(dir, true); }
        });

        yield return ("Report writer: markdown has every section in any culture, CSV quotes properly, JSON parses (even with no games), and the files are written", () =>
        {
            var (m, recs, _, _) = Fixture();
            var report = RunReport.Build(m, recs, 20);
            var saved = Thread.CurrentThread.CurrentCulture;
            string md, mdGerman;
            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture; md = ReportWriter.Markdown(report);
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE"); mdGerman = ReportWriter.Markdown(report);
            }
            finally { Thread.CurrentThread.CurrentCulture = saved; }
            Check.Eq(md, mdGerman, "numbers are written the same in every culture");
            foreach (var s in new[] { "# Run report", "## Agents", "## Agent against agent", "## Each agent with each deck", "## Who moves first", "## How games ended", "## Game length", "62.5%", "`heuristic`" })
                Check.True(md.Contains(s), "missing: " + s);

            var csv = ReportWriter.CsvFiles(report);
            Check.Eq("agents.csv,agent-pairs.csv,agent-decks.csv,deck-matrices.csv,endings.csv,turns.csv", string.Join(",", csv.Keys));
            Check.Eq(3, csv["agents.csv"].TrimEnd('\n').Split('\n').Length, "a header and two agents");
            Check.True(csv["agents.csv"].StartsWith("agent,games,wins,losses,draws,score,low,high,rating,ratingLow,ratingHigh\n"));
            Check.True(csv["endings.csv"].Contains("\"draw (TurnLimit)\"") == false && csv["endings.csv"].Contains("draw (TurnLimit),1"), "no comma, no quotes");
            var odd = report with { Endings = new() { new EndingLine("a, \"b\"", 1) } };
            Check.True(ReportWriter.CsvFiles(odd)["endings.csv"].Contains("\"a, \"\"b\"\"\",1"), "a comma and a quote are escaped");

            using (var doc = JsonDocument.Parse(ReportWriter.Json(report)))
            {
                Check.Eq(2, doc.RootElement.GetProperty("agents").GetArrayLength());
                Check.Eq("fixture", doc.RootElement.GetProperty("description").GetString());
            }
            var empty = RunReport.Build(RunManifest.Create(m.ToSchedule(), "none yet", Env(), 600), new List<GameRecord>(), 0);
            JsonDocument.Parse(ReportWriter.Json(empty)).Dispose();
            Check.True(ReportWriter.Markdown(empty).Contains("0 of 4 games"));

            var dir = Directory.CreateTempSubdirectory("repfiles").FullName;
            try { Check.Eq(8, ReportWriter.WriteFiles(report, Path.Combine(dir, "a", "b")).Count); Check.True(File.Exists(Path.Combine(dir, "a", "b", "report.md"))); }
            finally { Directory.Delete(dir, true); }
        });
    }
}

/// <summary>Sequential comparisons: the decision records give, rounds, resuming, and the command.</summary>
public static class ComparisonTests
{
    private static readonly Lazy<List<DeckList>> RealDecks = new(() =>
        Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToList());

    private static SimulationEnvironment Env() =>
        new(new[] { AgentSpec.Parse("{\"id\":\"heuristic\",\"kind\":\"heuristic\"}", "t"), AgentSpec.Parse("{\"id\":\"uniform\",\"kind\":\"uniform\"}", "t") }, RealDecks.Value,
            Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "rulesets", "pocket-v2.json")), TestData.All);

    private static ComparisonSpec HandSpec(int min = 2, int max = 5) => new("base", "cand", new[] { "d1", "d2" }, 1, new SprtParameters(Margin: 0.1, MinRounds: min, MaxRounds: max));

    /// <summary>Records for the hand spec: for each round, one pair per matchup with the given candidate pair scores (1: both won, 0: both lost, 0.5: one each). `missing` leaves out some games of the last round.</summary>
    private static List<GameRecord> HandRecords(ComparisonSpec spec, IReadOnlyList<double[]> rounds, int missingGamesInLastRound = 0, Func<int, int, bool>? fail = null)
    {
        var schedule = Comparison.BuildSchedule(spec); var list = new List<GameRecord>();
        for (int r = 0; r < rounds.Count; r++)
        {
            int k = 0;
            foreach (var m in schedule.Matchups)
            {
                double s = rounds[r][k++];
                for (int game = 0; game < 2; game++)
                {
                    var planned = schedule.Games().First(g => g.MatchupId == m.Id && g.Pair == r && g.Game == game);
                    bool candWins = s == 1 || (s == 0.5 && game == 0);
                    bool draw = false;
                    var rec = new GameRecord
                    {
                        Id = planned.Id, Matchup = m.Id, Pair = r, Game = game, Seed = planned.Seed, SeatA = planned.SeatAAgent, SeatB = planned.SeatBAgent, DeckA = planned.DeckA, DeckB = planned.DeckB,
                        Status = RecordStatus.Finished, Winner = draw ? null : candWins ? spec.Candidate : spec.Baseline, Turns = 10,
                    };
                    if (fail?.Invoke(r, game) == true) rec = rec with { Status = RecordStatus.Error, Winner = null, Error = "boom" };
                    list.Add(rec);
                }
            }
        }
        if (missingGamesInLastRound > 0) list.RemoveRange(list.Count - missingGamesInLastRound, missingGamesInLastRound);
        return list;
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Comparison: a round is a pair of every deck pairing, and only complete rounds count", () =>
        {
            var spec = HandSpec();
            Check.Eq(3, Comparison.BuildSchedule(spec).Matchups.Count, "(d1,d1), (d1,d2), (d2,d2)");
            Check.Eq(5, Comparison.BuildSchedule(spec).PairsPerMatchup);
            var mixed = new[] { new[] { 1.0, 0.5, 0.5 } };
            var one = Comparison.Evaluate(spec, HandRecords(spec, mixed));
            Check.Eq((1, SprtDecision.Continue, 3), (one.RoundsComplete, one.Decision, one.Pairs));
            var partial = Comparison.Evaluate(spec, HandRecords(spec, new[] { new[] { 1.0, 0.5, 0.5 }, new[] { 1.0, 1.0, 1.0 } }, missingGamesInLastRound: 1));
            Check.Eq(1, partial.RoundsComplete); Check.Eq(3, partial.Pairs);
        });

        yield return ("Comparison: the first look that crosses a bound decides, and later rounds do not change the decision or the numbers", () =>
        {
            var spec = HandSpec();
            var wins = HandRecords(spec, Enumerable.Range(0, 4).Select(_ => new[] { 1.0, 1.0, 1.0 }).ToList());
            var r = Comparison.Evaluate(spec, wins);
            Check.Eq((SprtDecision.AcceptH1, 2, 4, 6), (r.Decision, r.RoundsUsed, r.RoundsComplete, r.Pairs));
            Check.Eq((12, 0, 0), (r.Candidate.Wins, r.Candidate.Losses, r.Candidate.Draws));
            Check.Eq(1.0, r.Mean);
            var loses = Comparison.Evaluate(spec, HandRecords(spec, Enumerable.Range(0, 3).Select(_ => new[] { 0.0, 0.0, 0.0 }).ToList()));
            Check.Eq((SprtDecision.AcceptH0, 2, 6), (loses.Decision, loses.RoundsUsed, loses.Pairs));
            var undecided = Comparison.Evaluate(spec, HandRecords(spec, Enumerable.Range(0, 5).Select(_ => new[] { 1.0, 0.0, 0.5 }).ToList()));
            Check.Eq((SprtDecision.Inconclusive, 5, 15), (undecided.Decision, undecided.RoundsUsed, undecided.Pairs));
            Check.True(!undecided.Decided);
        });

        yield return ("Comparison: a game that threw stops an undecided comparison, but not one that was already decided", () =>
        {
            var spec = HandSpec();
            var rounds = Enumerable.Range(0, 4).Select(_ => new[] { 1.0, 1.0, 1.0 }).ToList();
            var late = Comparison.Evaluate(spec, HandRecords(spec, rounds, fail: (r, g) => r == 3 && g == 0));
            Check.Eq(SprtDecision.AcceptH1, late.Decision); Check.True(late.Error == null, "decided at round 2, before the failure");
            var early = Comparison.Evaluate(spec, HandRecords(spec, new[] { new[] { 1.0, 0.5, 0.5 }, new[] { 1.0, 0.5, 0.5 } }, fail: (r, g) => r == 1 && g == 1));
            Check.Eq(SprtDecision.Continue, early.Decision); Check.True(early.Error!.Contains("boom"), early.Error);
            Check.Eq(1, early.RoundsComplete);
        });

        yield return ("Comparison: a directory keeps its comparison: the same settings reopen it, other settings are refused", () =>
        {
            var dir = Directory.CreateTempSubdirectory("cmp").FullName;
            try
            {
                var env = Env(); string a = RealDecks.Value[0].DeckId, b = RealDecks.Value[1].DeckId;
                var spec = new ComparisonSpec("uniform", "heuristic", new[] { a, b }, 1, new SprtParameters(Margin: 0.1, MaxRounds: 6));
                var run = Path.Combine(dir, "c");
                var store = Comparison.OpenOrCreate(run, spec, env, 600);
                Check.True(File.Exists(Path.Combine(run, Comparison.SpecFile)));
                Check.Eq(store.Directory, Comparison.OpenOrCreate(run, spec, env, 600).Directory);
                foreach (var other in new[]
                {
                    spec with { Sprt = spec.Sprt with { Margin = 0.2 } }, spec with { Sprt = spec.Sprt with { Alpha = 0.01 } }, spec with { Sprt = spec.Sprt with { MaxRounds = 7 } },
                    spec with { MasterSeed = 2 }, spec with { Decks = new[] { a } }, spec with { Candidate = "uniform", Baseline = "heuristic" },
                })
                {
                    var e = Check.Throws<InvalidOperationException>(() => Comparison.OpenOrCreate(run, other, env, 600));
                    Check.True(e.Message.Contains("other settings") || e.Message.Contains("cannot change"), e.Message);
                }
            }
            finally { Directory.Delete(dir, true); }
        });

        yield return ("Comparison: it plays whole rounds until the test decides, stops there, and answers the same when asked again", () =>
        {
            var dir = Directory.CreateTempSubdirectory("cmp").FullName;
            try
            {
                var env = Env(); string a = RealDecks.Value[0].DeckId, b = RealDecks.Value[1].DeckId;
                var spec = new ComparisonSpec("uniform", "heuristic", new[] { a, b }, 1, new SprtParameters(Margin: 0.1, MinRounds: 2, MaxRounds: 8));
                var store = Comparison.OpenOrCreate(Path.Combine(dir, "c"), spec, env, 600);
                var seen = new List<int>();
                var result = Comparison.Run(store, env.Player(600), spec, new RunOptions(2), r => seen.Add(r.RoundsComplete));
                Check.Eq(SprtDecision.AcceptH1, result.Decision, "the heuristic is clearly better than random play: " + result);
                Check.True(result.RoundsUsed <= 8 && result.Pairs == result.RoundsUsed * 3);
                Check.Eq(result.RoundsUsed * 6, store.ReadRecords().Count, "it stopped at the end of the round that decided");
                Check.Seq(Enumerable.Range(1, result.RoundsUsed), seen, "told after each complete round");
                Check.True(File.Exists(Path.Combine(store.Directory, Comparison.ResultFile)));
                var again = Comparison.Run(store, env.Player(600), spec, new RunOptions(2));
                Check.Eq(result.RoundsUsed * 6, store.ReadRecords().Count, "a decided comparison plays nothing more");
                Check.Eq(result.Decision, again.Decision); Check.Eq(result.Mean, again.Mean); Check.Seq(result.Looks, again.Looks);
            }
            finally { Directory.Delete(dir, true); }
        });

        yield return ("Comparison: stopped part way and resumed it gives the same decision and the same games as an uninterrupted one", () =>
        {
            var dir = Directory.CreateTempSubdirectory("cmp").FullName;
            try
            {
                var env = Env(); string a = RealDecks.Value[0].DeckId, b = RealDecks.Value[1].DeckId;
                var spec = new ComparisonSpec("uniform", "heuristic", new[] { a, b }, 3, new SprtParameters(Margin: 0.1, MinRounds: 2, MaxRounds: 8));
                var whole = Comparison.OpenOrCreate(Path.Combine(dir, "whole"), spec, env, 600);
                var expected = Comparison.Run(whole, env.Player(600), spec, new RunOptions(1));

                var cut = Comparison.OpenOrCreate(Path.Combine(dir, "cut"), spec, env, 600);
                using var cts = new CancellationTokenSource();
                var first = Comparison.Run(cut, env.Player(600), spec, new RunOptions(1, null, cts.Token, p => { if (p.Done == 4) cts.Cancel(); }));
                Check.True(!first.Decided && cut.ReadRecords().Count >= 4, "stopped before deciding");
                Check.True(cut.ReadRecords().Max(r => r.Pair) <= first.RoundsComplete, "no game of a later round was started");
                var resumed = Comparison.Run(Comparison.OpenOrCreate(Path.Combine(dir, "cut"), spec, env, 600), env.Player(600), spec, new RunOptions(3));
                Check.Eq(expected.Decision, resumed.Decision); Check.Eq(expected.RoundsUsed, resumed.RoundsUsed); Check.Eq(expected.Mean, resumed.Mean);
                Check.Eq(expected.Candidate, resumed.Candidate);
                var a1 = whole.ReadRecords().Select(r => r.WithoutTiming()).OrderBy(r => r.Id, StringComparer.Ordinal).ToList();
                var b1 = cut.ReadRecords().Select(r => r.WithoutTiming()).OrderBy(r => r.Id, StringComparer.Ordinal).ToList();
                Check.Seq(a1, b1);
            }
            finally { Directory.Delete(dir, true); }
        });

        yield return ("Tournament command: report prints and writes the tables, an anchor moves the ratings, and a bad one is refused", () =>
        {
            var dir = Directory.CreateTempSubdirectory("cli").FullName;
            try
            {
                var root = World.RepoRoot(); var d = RealDecks.Value;
                var run = Path.Combine(dir, "r");
                Check.Eq(0, TournamentCommand.Run(new[] { "run", "--agents", "heuristic,uniform", "--decks", $"{d[0].DeckId},{d[1].DeckId}", "--pairs", "3", "--out", run, "--games-parallel", "2" }, root, new StringWriter()));
                var o = new StringWriter();
                Check.Eq(0, TournamentCommand.Run(new[] { "report", run, "--anchor", "uniform", "--bootstrap", "20" }, root, o));
                Check.True(o.ToString().Contains("# Run report") && o.ToString().Contains("## Decks: `heuristic` (rows) against `uniform` (columns)") && o.ToString().Contains("Wrote report.md"), o.ToString());
                using (var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(run, "report", "report.json"))))
                {
                    var u = doc.RootElement.GetProperty("agents").EnumerateArray().Single(x => x.GetProperty("agent").GetString() == "uniform");
                    Check.Eq(0.0, Math.Round(u.GetProperty("rating").GetDouble(), 9));
                    Check.Eq("uniform", doc.RootElement.GetProperty("ratingAnchor").GetString());
                }
                var plain = new StringWriter();
                Check.Eq(0, TournamentCommand.Run(new[] { "report", run, "--no-files", "--out", Path.Combine(dir, "nowhere") }, root, plain));
                Check.True(!Directory.Exists(Path.Combine(dir, "nowhere")) && !plain.ToString().Contains("Wrote "), "--no-files writes nothing");
                Check.Eq(1, TournamentCommand.Run(new[] { "report", run, "--anchor", "ghost" }, root, new StringWriter()));
                Check.Eq(1, TournamentCommand.Run(new[] { "report" }, root, new StringWriter()));
            }
            finally { Directory.Delete(dir, true); }
        });

        yield return ("Tournament command: compare accepts a clearly better candidate (0), rejects a clearly worse one (4), resumes, and refuses changed settings", () =>
        {
            var dir = Directory.CreateTempSubdirectory("cli").FullName;
            try
            {
                var root = World.RepoRoot(); var d = RealDecks.Value;
                string decks = $"{d[0].DeckId},{d[1].DeckId}";
                var good = Path.Combine(dir, "good");
                string[] args = { "compare", "uniform", "heuristic", "--decks", decks, "--margin", "0.1", "--max-rounds", "8", "--games-parallel", "2", "--out", good };
                var o = new StringWriter();
                Check.Eq(0, TournamentCommand.Run(args, root, o));
                Check.True(o.ToString().Contains("ACCEPTED") && o.ToString().Contains("lead"), o.ToString());
                int games = RunStore.Open(good).ReadRecords().Count;
                o = new StringWriter();
                Check.Eq(0, TournamentCommand.Run(args, root, o));
                Check.Eq(games, RunStore.Open(good).ReadRecords().Count);
                var changed = args.Select(x => x == "0.1" ? "0.2" : x).ToArray();
                o = new StringWriter();
                Check.Eq(1, TournamentCommand.Run(changed, root, o));
                Check.True(o.ToString().Contains("other settings"), o.ToString());

                o = new StringWriter();
                Check.Eq(4, TournamentCommand.Run(new[] { "compare", "heuristic", "uniform", "--test", "not-worse", "--decks", decks, "--margin", "0.1", "--max-rounds", "8", "--games-parallel", "2", "--out", Path.Combine(dir, "bad") }, root, o));
                Check.True(o.ToString().Contains("REJECTED"), o.ToString());

                Check.Eq(1, TournamentCommand.Run(new[] { "compare", "uniform", "ghost", "--out", Path.Combine(dir, "x") }, root, new StringWriter()));
                Check.Eq(1, TournamentCommand.Run(new[] { "compare", "uniform", "heuristic", "--test", "nonsense", "--out", Path.Combine(dir, "y") }, root, new StringWriter()));
                Check.Eq(1, TournamentCommand.Run(new[] { "compare", "uniform" }, root, new StringWriter()));
            }
            finally { Directory.Delete(dir, true); }
        });
    }
}
