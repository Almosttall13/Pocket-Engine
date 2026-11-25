using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PocketEngine.Simulation;

/// <summary>Renders a <see cref="RunReport"/> as markdown (for people), CSV (for a spreadsheet) and JSON (for a program). All numbers use the invariant culture: a report reads the same on every machine.</summary>
public static class ReportWriter
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static string Pct(double x) => double.IsNaN(x) ? "-" : (x * 100).ToString("F1", Inv) + "%";
    private static string Interval(Tally t) => t.Games == 0 ? "-" : $"{Pct(t.Score)} ({(t.Low * 100).ToString("F1", Inv)}-{(t.High * 100).ToString("F1", Inv)})";
    private static string Wld(Tally t) => $"{t.Wins}-{t.Losses}-{t.Draws}";
    private static string Num(double x, string f = "F1") => double.IsNaN(x) ? "-" : x.ToString(f, Inv);
    private static string Rating(AgentLine a) => a.Rating == null ? "-" : a.RatingLow == null ? Num(a.Rating.Value, "F0") : $"{Num(a.Rating.Value, "F0")} ({Num(a.RatingLow.Value, "F0")} to {Num(a.RatingHigh!.Value, "F0")})";

    public static string Markdown(RunReport r)
    {
        var sb = new StringBuilder();
        void Line(string s = "") => sb.Append(s).Append('\n');
        void Table(string[] head, IEnumerable<string[]> rows)
        {
            Line("| " + string.Join(" | ", head) + " |");
            Line("|" + string.Join("|", head.Select(_ => "---")) + "|");
            foreach (var row in rows) Line("| " + string.Join(" | ", row) + " |");
            Line();
        }

        Line("# Run report"); Line();
        Line(r.Description); Line();
        Line($"Ruleset `{r.Ruleset}`, run `{r.Fingerprint[..12]}`. {r.GamesRecorded} of {r.GamesPlanned} games recorded" +
             (r.Errors > 0 ? $", **{r.Errors} threw and are left out of everything below**" : "") + (r.StepLimitGames > 0 ? $", {r.StepLimitGames} hit the step limit (counted as draws)" : "") + ".");
        Line();
        Line("A score counts a draw as half a win. The intervals are 95% Wilson intervals and treat games as independent; the two games of a pair share a seed, so they are slightly wider than they need to be.");
        Line();

        Line("## Agents"); Line();
        Table(new[] { "agent", "games", "W-L-D", "score (95%)", "rating (95%)" }, r.Agents.Select(a => new[] { $"`{a.Agent}`", a.Overall.Games.ToString(Inv), Wld(a.Overall), Interval(a.Overall), Rating(a) }));
        if (r.RatingsNote != null) Line(r.RatingsNote);
        else Line($"Ratings are Bradley-Terry strengths in rating points (a difference of 400 is 10 to 1 odds), relative to {(r.RatingAnchor == "mean of all agents" ? "the mean of all agents" : "`" + r.RatingAnchor + "`")}; the intervals come from {r.Bootstrap} resamples of whole pairs of games. " +
                 "A score is only comparable between agents that played the same field; a rating is meant to be.");
        Line();

        Line("## Agent against agent"); Line();
        Table(new[] { "agent A", "agent B", "games", "A's W-L-D", "A's score (95%)", "turns mean / median" },
            r.AgentPairs.Select(p => new[] { $"`{p.AgentA}`", $"`{p.AgentB}`", p.ScoreOfA.Games.ToString(Inv), Wld(p.ScoreOfA), Interval(p.ScoreOfA), $"{Num(p.Length.Mean)} / {Num(p.Length.Median)}" }));

        Line("## Each agent with each deck"); Line();
        Table(new[] { "agent", "deck piloted", "games", "W-L-D", "score (95%)" }, r.AgentDecks.Select(d => new[] { $"`{d.Agent}`", $"`{d.Deck}`", d.Overall.Games.ToString(Inv), Wld(d.Overall), Interval(d.Overall) }));
        Line("Per deck, each row is a handful of games; read it as where to look, not as a result.");
        Line();

        foreach (var m in r.DeckMatrices)
        {
            var rows = m.Cells.Select(c => c.DeckA).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
            var cols = m.Cells.Select(c => c.DeckB).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
            Line($"## Decks: `{m.AgentA}` (rows) against `{m.AgentB}` (columns)"); Line();
            Line("Cell: the score of the row deck as played by `" + m.AgentA + "`, and the number of games.");
            Line();
            Table(new[] { "" }.Concat(cols.Select(c => $"`{c}`")).ToArray(), rows.Select(row => new[] { $"`{row}`" }.Concat(cols.Select(col =>
            {
                var cell = m.Cells.FirstOrDefault(c => c.DeckA == row && c.DeckB == col);
                return cell == null ? "-" : $"{Pct(cell.ScoreOfA.Score)} (n={cell.ScoreOfA.Games})";
            })).ToArray()));
        }

        Line("## Who moves first"); Line();
        if (r.FirstMover.KnownGames == 0) Line("This run's records do not say who moved first (they were written before it was kept).");
        else
        {
            Line($"The player who moved first scored {Interval(r.FirstMover.FirstMover)} over {r.FirstMover.KnownGames} games ({Wld(r.FirstMover.FirstMover)} as first mover)" +
                 (r.FirstMover.UnknownGames > 0 ? $"; {r.FirstMover.UnknownGames} games do not say who moved first and are left out." : "."));
        }
        Line();

        Line("## How games ended"); Line();
        Table(new[] { "ending", "games", "share" }, r.Endings.Select(e => new[] { e.Ending, e.Games.ToString(Inv), Pct(e.Games / (double)Math.Max(1, r.GamesRecorded - r.Errors)) }));

        if (r.Search.Count > 0)
        {
            Line("## How the search agents searched"); Line();
            Line("Over every decision a search agent made in this run (decisions with a single legal answer are counted as forced and not searched). Iterations are counted over all of a decision's trees.");
            Line();
            Table(new[] { "agent", "games", "searched (forced)", "choices", "legal actions", "iterations / tree", "root actions tried", "root first visits", "expansions", "reached a finished game" },
                r.Search.Select(x => new[] { $"`{x.Agent}`", x.Games.ToString(Inv), $"{x.Decisions} ({x.Forced})", Pct(x.ChoiceShare), Num(x.LegalMean), Num(x.IterationsPerTree), Pct(x.RootTriedShare), Pct(x.RootExpansionShare), Pct(x.ExpansionShare), Pct(x.TerminalShare) }));
            Line("**Root first visits** is the share of iterations spent trying a root action for the first time (an iteration that expands ends there): the budget that went to \"try everything once\" before any root action could be tried a second time. **Expansions** is the share of iterations that added a node; the rest reached a finished game inside the tree.");
            Line();
            Table(new[] { "agent", "expansion depth (mean / max)", "tree branching", "rollout length", "rollouts cut off", "rollout branching", "positions / tree", "routes that met" },
                r.Search.Select(x => new[] { $"`{x.Agent}`", $"{Num(x.ExpansionDepthMean, "F2")} / {x.MaxDepth}", Num(x.BranchingMean), Num(x.RolloutLengthMean), Pct(x.CutoffShare), Num(x.RolloutBranchingMean), Num(x.StatesPerTree), Pct(x.MergeShare) }));
            Line("Depth is in actions from the root (0 is the root itself). A **cut off** rollout stopped at the depth limit with the game still going and was judged by the evaluation function; the rest were played to the end of the game.");
            Line();
            Table(new[] { "agent", "chosen share of visits", "visit entropy", "trees agreeing", "value gap", "mean value", "failed" },
                r.Search.Select(x => new[] { $"`{x.Agent}`", Pct(x.ChosenShareMean), Num(x.VisitEntropyMean, "F2"), Pct(x.AgreementMean), Num(x.ValueGapMean, "F3"), Num(x.ResultMean, "F3"), x.Failed.ToString(Inv) }));
            if (r.Search.Any(x => !double.IsNaN(x.PriorOfChosenMean)))
            {
                Table(new[] { "agent", "prior of the chosen action", "prior entropy" }, r.Search.Where(x => !double.IsNaN(x.PriorOfChosenMean)).Select(x => new[] { $"`{x.Agent}`", Pct(x.PriorOfChosenMean), Num(x.PriorEntropyMean, "F2") }));
                Line("With a prior: the probability the prior gave the action the search finally chose (the higher, the more the search agreed with the prior), and the entropy of the prior over the root's actions (0 is all on one action, 1 is even).");
                Line();
            }
            Line("**Visit entropy** runs from 0 (every visit on one action) to 1 (spread evenly). **Trees agreeing** is how many of a decision's trees had the chosen action as their own most visited. **Value gap** is the best mean value among visited root actions minus the second best.");
            Line();
            Table(new[] { "agent", "decision (ms)", "sampling", "fork", "tree", "rollout", "evaluation", "per iteration (µs)" },
                r.Search.Select(x => new[] { $"`{x.Agent}`", Num(x.DecisionMs), Pct(x.SamplingShare), Pct(x.ForkShare), Pct(x.TreeShare), Pct(x.RolloutShare), Pct(x.EvaluationShare), Num(x.IterationMicros, "F0") }));
            Line("The time shares are of the summed time of all the trees' work, so they add up to 100% even when trees ran on several threads; the decision time is wall time.");
            Line();
        }

        Line("## Game length (turns, both players' turns counted)"); Line();
        Line($"Mean {Num(r.Length.Mean)}, median {Num(r.Length.Median)}, 10th to 90th percentile {Num(r.Length.P10)} to {Num(r.Length.P90)}, shortest {r.Length.Min}, longest {r.Length.Max}.");
        Line();
        Table(new[] { "turns", "games" }, r.TurnHistogram.Select(h => new[] { h.Turns, h.Games.ToString(Inv) }));
        return sb.ToString();
    }

    private static string Csv(IEnumerable<string> fields) => string.Join(",", fields.Select(f => f.IndexOfAny(new[] { ',', '"', '\n' }) >= 0 ? "\"" + f.Replace("\"", "\"\"") + "\"" : f));
    private static string D(double x) => double.IsNaN(x) ? "" : x.ToString("0.####", Inv);
    private static IEnumerable<string> TallyFields(Tally t) => new[] { t.Games.ToString(Inv), t.Wins.ToString(Inv), t.Losses.ToString(Inv), t.Draws.ToString(Inv), D(t.Score), D(t.Low), D(t.High) };
    private static string SearchCsvRow(SearchLine x) => Csv(new[]
    {
        x.Agent, x.Games.ToString(Inv), x.Decisions.ToString(Inv), x.Forced.ToString(Inv), D(x.ChoiceShare), D(x.LegalMean), D(x.IterationsPerDecision), D(x.IterationsPerTree), D(x.RootTriedShare),
        D(x.RootExpansionShare), D(x.ExpansionShare), D(x.TerminalShare), D(x.ExpansionDepthMean), x.MaxDepth.ToString(Inv), D(x.BranchingMean), D(x.RolloutLengthMean), D(x.CutoffShare),
        D(x.RolloutBranchingMean), D(x.ChosenShareMean), D(x.VisitEntropyMean), D(x.AgreementMean), D(x.ValueGapMean), D(x.ResultMean), D(x.StatesPerTree), D(x.MergeShare), x.Failed.ToString(Inv),
        D(x.DecisionMs), D(x.SamplingShare), D(x.ForkShare), D(x.TreeShare), D(x.RolloutShare), D(x.EvaluationShare), D(x.IterationMicros), D(x.PriorOfChosenMean), D(x.PriorEntropyMean),
    });
    private const string TallyHead = "games,wins,losses,draws,score,low,high";

    /// <summary>The report's tables as CSV, by file name.</summary>
    public static IReadOnlyDictionary<string, string> CsvFiles(RunReport r)
    {
        string Join(string head, IEnumerable<string> rows) => head + "\n" + string.Concat(rows.Select(x => x + "\n"));
        var files = new Dictionary<string, string>
        {
            ["agents.csv"] = Join("agent," + TallyHead + ",rating,ratingLow,ratingHigh",
                r.Agents.Select(a => Csv(new[] { a.Agent }.Concat(TallyFields(a.Overall)).Concat(new[] { D(a.Rating ?? double.NaN), D(a.RatingLow ?? double.NaN), D(a.RatingHigh ?? double.NaN) })))),
            ["agent-pairs.csv"] = Join("agentA,agentB," + TallyHead + ",turnsMean,turnsMedian",
                r.AgentPairs.Select(p => Csv(new[] { p.AgentA, p.AgentB }.Concat(TallyFields(p.ScoreOfA)).Concat(new[] { D(p.Length.Mean), D(p.Length.Median) })))),
            ["agent-decks.csv"] = Join("agent,deck," + TallyHead, r.AgentDecks.Select(d => Csv(new[] { d.Agent, d.Deck }.Concat(TallyFields(d.Overall))))),
            ["deck-matrices.csv"] = Join("agentA,agentB,deckA,deckB," + TallyHead,
                r.DeckMatrices.SelectMany(m => m.Cells.Select(c => Csv(new[] { m.AgentA, m.AgentB, c.DeckA, c.DeckB }.Concat(TallyFields(c.ScoreOfA)))))),
            ["endings.csv"] = Join("ending,games", r.Endings.Select(e => Csv(new[] { e.Ending, e.Games.ToString(Inv) }))),
            ["turns.csv"] = Join("turns,games", r.TurnHistogram.Select(h => Csv(new[] { h.Turns, h.Games.ToString(Inv) }))),
        };
        if (r.Search.Count > 0)
            files["search.csv"] = Join("agent,games,decisions,forced,choiceShare,legalMean,iterationsPerDecision,iterationsPerTree,rootTriedShare,rootExpansionShare,expansionShare,terminalShare,expansionDepthMean,maxDepth,branchingMean,rolloutLengthMean,cutoffShare,rolloutBranchingMean,chosenShareMean,visitEntropyMean,agreementMean,valueGapMean,resultMean,statesPerTree,mergeShare,failed,decisionMs,samplingShare,forkShare,treeShare,rolloutShare,evaluationShare,iterationMicros,priorOfChosenMean,priorEntropyMean",
                r.Search.Select(SearchCsvRow));
        return files;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public static string Json(RunReport r) => JsonSerializer.Serialize(r, JsonOptions) + "\n";

    /// <summary>Writes `report.md`, `report.json` and the CSV files into `directory` (created if needed) and returns their names.</summary>
    public static IReadOnlyList<string> WriteFiles(RunReport r, string directory)
    {
        Directory.CreateDirectory(directory);
        var files = new Dictionary<string, string> { ["report.md"] = Markdown(r), ["report.json"] = Json(r) };
        foreach (var kv in CsvFiles(r)) files[kv.Key] = kv.Value;
        foreach (var kv in files) File.WriteAllText(Path.Combine(directory, kv.Key), kv.Value, new UTF8Encoding(false));
        return files.Keys.ToList();
    }
}
