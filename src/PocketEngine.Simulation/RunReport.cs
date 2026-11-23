using System.Globalization;

namespace PocketEngine.Simulation;

public sealed record AgentLine(string Agent, Tally Overall, double? Rating, double? RatingLow, double? RatingHigh);
public sealed record LengthSummary(int Games, double Mean, double Median, double P10, double P90, int Min, int Max);
public sealed record AgentPairLine(string AgentA, string AgentB, Tally ScoreOfA, LengthSummary Length);
public sealed record AgentDeckLine(string Agent, string Deck, Tally Overall);
public sealed record DeckCell(string DeckA, string DeckB, Tally ScoreOfA);
public sealed record DeckMatrix(string AgentA, string AgentB, List<DeckCell> Cells);
public sealed record FirstMoverLine(int KnownGames, int UnknownGames, Tally FirstMover);
public sealed record EndingLine(string Ending, int Games);
public sealed record HistogramBucket(string Turns, int Games);

/// <summary>
/// How a search agent searched, over every decision it made in the run: the ratios of a <see cref="SearchSummary"/>. NaN where there was nothing to divide (no searched decisions). Shares are 0 to 1; times are milliseconds.
/// </summary>
public sealed record SearchLine(string Agent, int Games, long Decisions, long Forced, double ChoiceShare, double LegalMean, double IterationsPerDecision, double IterationsPerTree, double RootTriedShare,
    double RootExpansionShare, double ExpansionShare, double TerminalShare, double ExpansionDepthMean, int MaxDepth, double BranchingMean, double RolloutLengthMean, double CutoffShare, double RolloutBranchingMean,
    double ChosenShareMean, double VisitEntropyMean, double AgreementMean, double ValueGapMean, double ResultMean, double StatesPerTree, double MergeShare, long Failed,
    double DecisionMs, double SamplingShare, double ForkShare, double TreeShare, double RolloutShare, double EvaluationShare, double IterationMicros,
    double PriorOfChosenMean = double.NaN, double PriorEntropyMean = double.NaN)
{
    private static double Div(double a, double b) => b == 0 ? double.NaN : a / b;

    public static SearchLine From(string agent, int games, SearchSummary s)
    {
        double cpu = s.SamplingMs + s.ForkMs + s.TreeMs + s.RolloutMs + s.EvaluationMs, treeCpu = s.ForkMs + s.TreeMs + s.RolloutMs + s.EvaluationMs;
        return new SearchLine(agent, games, s.Decisions, s.Forced, Div(s.ChoiceDecisions, s.Decisions), Div(s.RootLegalSum, s.Decisions), Div(s.Iterations, s.Decisions), Div(s.Iterations, s.Determinizations),
            Div(s.RootTriedSum, s.RootLegalSum), Div(s.RootExpansionIterations, s.Iterations), Div(s.ExpansionIterations, s.Iterations), Div(s.TerminalInTree, s.Iterations),
            Div(s.ExpansionDepthSum, s.ExpansionIterations), s.MaxDepth, Div(s.BranchingSum, s.BranchingCount), Div(s.RolloutSteps, s.Iterations), Div(s.RolloutCutoffs, s.Iterations),
            Div(s.RolloutBranchingSum, s.RolloutBranchingCount), Div(s.ChosenShareSum, s.Decisions), Div(s.VisitEntropySum, s.Decisions), Div(s.AgreementSum, s.Decisions), Div(s.ValueGapSum, s.Decisions),
            Div(s.ResultSum, s.Iterations), Div(s.States, s.Determinizations), Div(s.Merges, s.Iterations), s.Failed,
            Div(s.WallMs, s.Decisions), Div(s.SamplingMs, cpu), Div(s.ForkMs, cpu), Div(s.TreeMs, cpu), Div(s.RolloutMs, cpu), Div(s.EvaluationMs, cpu), Div(treeCpu * 1000, s.Iterations),
            Div(s.PriorOfChosenSum, s.PriorDecisions), Div(s.PriorEntropySum, s.PriorDecisions));
    }
}

/// <summary>
/// What a run's records say, computed from the manifest and the records alone (no clock, no randomness the records do not fix): the same run gives the same report byte for byte.
/// Scores count a draw (and a game that hit the step limit) as half a win. Games that threw are left out of every number and counted separately.
/// </summary>
public sealed record RunReport
{
    public string Description { get; init; } = "";
    public string Fingerprint { get; init; } = "";
    public string Ruleset { get; init; } = "";
    public int GamesPlanned { get; init; }
    public int GamesRecorded { get; init; }
    public int Errors { get; init; }
    public int StepLimitGames { get; init; }
    public List<AgentLine> Agents { get; init; } = new();
    /// <summary>Why `Agents` has no ratings, when it has none.</summary>
    public string? RatingsNote { get; init; }
    public string? RatingAnchor { get; init; }
    public List<AgentPairLine> AgentPairs { get; init; } = new();
    public List<AgentDeckLine> AgentDecks { get; init; } = new();
    public List<DeckMatrix> DeckMatrices { get; init; } = new();
    public FirstMoverLine FirstMover { get; init; } = new(0, 0, Tally.Of(0, 0, 0));
    public List<EndingLine> Endings { get; init; } = new();
    public LengthSummary Length { get; init; } = new(0, double.NaN, double.NaN, double.NaN, double.NaN, 0, 0);
    public List<HistogramBucket> TurnHistogram { get; init; } = new();
    /// <summary>One line per search agent that has search numbers in this run's records (none when no search agent played, or the records predate them).</summary>
    public List<SearchLine> Search { get; init; } = new();
    public int Bootstrap { get; init; }

    private static double ScoreFor(GameRecord r, string agent) => r.Winner == agent ? 1.0 : r.Winner == null ? 0.5 : 0.0;
    private static string DeckOf(GameRecord r, string agent) => r.SeatA == agent ? r.DeckA : r.DeckB;

    /// <param name="bootstrap">Resamples for the rating intervals (0 for none). Resampling is by pair of games, so the intervals respect that the two games of a pair are not independent.</param>
    /// <param name="anchor">The agent whose rating is 0; by default the ratings average 0.</param>
    public static RunReport Build(RunManifest manifest, IReadOnlyList<GameRecord> allRecords, int bootstrap = 200, string? anchor = null)
    {
        var records = allRecords.Where(r => r.Status != RecordStatus.Error).ToList();
        var agentIds = manifest.Agents.Select(a => a.Id).ToList();
        if (anchor != null && !agentIds.Contains(anchor)) throw new ArgumentException($"The anchor '{anchor}' is not an agent of this run ({string.Join(", ", agentIds)})");
        var matchupOrientation = manifest.Schedule.Matchups.ToDictionary(m => m.Id, m => (m.AgentA, m.AgentB));

        // Agents overall, and ratings.
        var (ratings, lows, highs, note) = Ratings(agentIds, records, manifest.Fingerprint, bootstrap, anchor);
        var agents = agentIds.Select((id, i) =>
        {
            var mine = records.Where(r => r.SeatA == id || r.SeatB == id).Select(r => ScoreFor(r, id));
            return new AgentLine(id, Tally.OfScores(mine), ratings?[i], lows?[i], highs?[i]);
        }).ToList();

        // Agent pairs (from the first agent of each matchup's point of view), and their deck matrices.
        var pairs = new List<AgentPairLine>(); var matrices = new List<DeckMatrix>();
        foreach (var grp in records.GroupBy(r => matchupOrientation[r.Matchup]).OrderBy(g => g.Key.Item1, StringComparer.Ordinal).ThenBy(g => g.Key.Item2, StringComparer.Ordinal))
        {
            var (a, b) = grp.Key;
            pairs.Add(new AgentPairLine(a, b, Tally.OfScores(grp.Select(r => ScoreFor(r, a))), SummariseTurns(grp.Select(r => r.Turns))));
            var cells = grp.GroupBy(r => (DeckOf(r, a), DeckOf(r, b))).OrderBy(g => g.Key.Item1, StringComparer.Ordinal).ThenBy(g => g.Key.Item2, StringComparer.Ordinal)
                .Select(g => new DeckCell(g.Key.Item1, g.Key.Item2, Tally.OfScores(g.Select(r => ScoreFor(r, a))))).ToList();
            matrices.Add(new DeckMatrix(a, b, cells));
        }

        // Each agent with each deck it piloted.
        var agentDecks = agentIds.SelectMany(id => records.Where(r => r.SeatA == id || r.SeatB == id).GroupBy(r => DeckOf(r, id)).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new AgentDeckLine(id, g.Key, Tally.OfScores(g.Select(r => ScoreFor(r, id)))))).ToList();

        // Who moved first.
        var known = records.Where(r => r.FirstSeat != null).ToList();
        var firstScores = known.Select(r => r.WinnerSeat == null ? 0.5 : r.WinnerSeat == r.FirstSeat ? 1.0 : 0.0);
        var first = new FirstMoverLine(known.Count, records.Count - known.Count, Tally.OfScores(firstScores));

        // How games ended and how long they were.
        var endings = records.GroupBy(r => r.Status == RecordStatus.StepLimit ? "step limit" : r.Winner == null ? "draw (" + (r.Reason ?? "no reason") + ")" : r.Reason ?? "no reason")
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => new EndingLine(g.Key, g.Count())).ToList();

        // How the search agents searched (their games' summaries added together).
        var search = new List<SearchLine>();
        foreach (var id in agentIds)
        {
            SearchSummary? sum = null; int games = 0;
            foreach (var r in records)
            {
                var mine = r.SeatA == id ? r.SearchA : r.SeatB == id ? r.SearchB : null;
                if (mine == null) continue;
                sum = sum == null ? mine : sum.Plus(mine); games++;
            }
            if (sum != null) search.Add(SearchLine.From(id, games, sum));
        }

        return new RunReport
        {
            Search = search,
            Description = manifest.Description, Fingerprint = manifest.Fingerprint, Ruleset = manifest.Ruleset.Id,
            GamesPlanned = manifest.ToSchedule().GameCount, GamesRecorded = allRecords.Count, Errors = allRecords.Count - records.Count,
            StepLimitGames = records.Count(r => r.Status == RecordStatus.StepLimit),
            Agents = agents, RatingsNote = note, RatingAnchor = ratings == null ? null : anchor ?? "mean of all agents",
            AgentPairs = pairs, AgentDecks = agentDecks, DeckMatrices = matrices, FirstMover = first, Endings = endings,
            Length = SummariseTurns(records.Select(r => r.Turns)), TurnHistogram = Histogram(records.Select(r => r.Turns)), Bootstrap = ratings == null ? 0 : bootstrap,
        };
    }

    private static LengthSummary SummariseTurns(IEnumerable<int> turns)
    {
        var t = turns.OrderBy(x => x).ToList();
        if (t.Count == 0) return new LengthSummary(0, double.NaN, double.NaN, double.NaN, double.NaN, 0, 0);
        var d = t.Select(x => (double)x).ToList();
        return new LengthSummary(t.Count, d.Average(), Stats.Quantile(d, 0.5), Stats.Quantile(d, 0.1), Stats.Quantile(d, 0.9), t[0], t[^1]);
    }

    private static List<HistogramBucket> Histogram(IEnumerable<int> turns)
    {
        var t = turns.ToList();
        if (t.Count == 0) return new();
        int max = t.Max();
        var result = new List<HistogramBucket>();
        for (int lo = 1; lo <= max; lo += 5)
            result.Add(new HistogramBucket($"{lo}-{lo + 4}", t.Count(x => x >= lo && x < lo + 5)));
        return result;
    }

    private static (double[]? Ratings, double[]? Lows, double[]? Highs, string? Note) Ratings(IReadOnlyList<string> agentIds, IReadOnlyList<GameRecord> records, string fingerprint, int bootstrap, string? anchor)
    {
        int k = agentIds.Count;
        var index = agentIds.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i);
        // One unit per pair of games (resampled together); each game is (seat A agent, seat B agent, A's score).
        var units = records.GroupBy(r => (r.Matchup, r.Pair)).OrderBy(g => g.Key.Matchup, StringComparer.Ordinal).ThenBy(g => g.Key.Pair)
            .Select(g => g.Select(r => (A: index[r.SeatA], B: index[r.SeatB], S: ScoreFor(r, r.SeatA))).ToArray()).ToList();
        double[,] Points(IEnumerable<(int A, int B, double S)[]> sample)
        {
            var p = new double[k, k];
            foreach (var u in sample) foreach (var (a, b, s) in u) { p[a, b] += s; p[b, a] += 1 - s; }
            return p;
        }
        double[]? Anchored(double[,] p)
        {
            var r = BradleyTerry.Fit(p);
            if (r == null || anchor == null) return r;
            double shift = r[index[anchor]];
            return r.Select(x => x - shift).ToArray();
        }
        var fit = Anchored(Points(units));
        if (fit == null) return (null, null, null, "Ratings need every agent connected to the others through games; in this run the agents fall into groups that never met, so only scores are shown.");
        if (bootstrap <= 0 || units.Count < 2) return (fit, null, null, null);
        var rng = new SplitMix64(Convert.ToUInt64(fingerprint[..16], 16));
        var reps = new List<double[]>();
        for (int b = 0; b < bootstrap; b++)
        {
            var sample = Enumerable.Range(0, units.Count).Select(_ => units[rng.NextInt(units.Count)]);
            var r = Anchored(Points(sample));
            if (r != null) reps.Add(r);
        }
        if (reps.Count < Math.Max(20, bootstrap / 2)) return (fit, null, null, null);
        var lows = new double[k]; var highs = new double[k];
        for (int i = 0; i < k; i++)
        {
            var col = reps.Select(r => r[i]).OrderBy(x => x).ToList();
            lows[i] = Stats.Quantile(col, 0.025); highs[i] = Stats.Quantile(col, 0.975);
        }
        return (fit, lows, highs, null);
    }
}
