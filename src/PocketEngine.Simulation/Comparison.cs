using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PocketEngine.Simulation;

/// <summary>What a sequential comparison is: the baseline, the candidate, the decks it is played over, the master seed and the test.</summary>
public sealed record ComparisonSpec(string Baseline, string Candidate, IReadOnlyList<string> Decks, long MasterSeed, SprtParameters Sprt);

/// <param name="Candidate">The candidate's wins, losses and draws over the games of the rounds used.</param>
/// <param name="Mean">The candidate's mean pair score over the pairs used, with a 95% normal interval (`Low`..`High`) that accounts for the pairing.</param>
/// <param name="Error">Set when the comparison could not be decided because games threw.</param>
public sealed record ComparisonResult(SprtDecision Decision, int RoundsComplete, int RoundsUsed, int Pairs, Tally Candidate, double Mean, double Low, double High, IReadOnlyList<SprtLook> Looks, string? Error = null)
{
    public bool Decided => Decision is SprtDecision.AcceptH1 or SprtDecision.AcceptH0;
}

/// <summary>
/// "Is this agent better than that one?", answered with as few games as the evidence allows. A round is one pair of games (both seats, one seed) of every deck pairing, so the deck mix is the same at every look;
/// the test looks only after a complete round (<see cref="Sprt"/>), and stops at the first look that crosses a bound. It runs as an ordinary run in a directory, so it can be stopped and resumed:
/// resuming first reads the games already played and takes the decision they give, so a run killed after it had decided answers the same on restart.
/// Take the estimate at the stopping point as a lead, not a measurement: stopping because the score looks good makes the score look better than it is. To report a number, play a fixed sample.
/// </summary>
public static class Comparison
{
    public const string SpecFile = "comparison.json";
    public const string ResultFile = "comparison-result.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    /// <summary>One matchup for each unordered pair of decks (mirrors included), baseline as agent A, with as many pairs per matchup as the test has rounds.</summary>
    public static Schedule BuildSchedule(ComparisonSpec spec)
    {
        spec.Sprt.Validate();
        return Schedule.Gauntlet(spec.Baseline, new[] { spec.Candidate }, spec.Decks, DeckPairs.Unordered, spec.Sprt.MaxRounds, spec.MasterSeed);
    }

    /// <summary>Starts a comparison in `directory`, or opens the one already there. An existing one must be the same comparison, test parameters included: changing the test in the middle of a sequential test would invalidate it.</summary>
    public static RunStore OpenOrCreate(string directory, ComparisonSpec spec, SimulationEnvironment env, int maxSteps)
    {
        var schedule = BuildSchedule(spec);
        string specPath = Path.Combine(Path.GetFullPath(directory), SpecFile);
        string json = JsonSerializer.Serialize(spec, Options);
        if (File.Exists(specPath))
        {
            var store = RunStore.Open(directory);
            var had = JsonSerializer.Deserialize<ComparisonSpec>(File.ReadAllText(specPath), Options) ?? throw new InvalidDataException($"{specPath} is empty");
            if (JsonSerializer.Serialize(had, Options) != json)
                throw new InvalidOperationException($"{directory} holds a comparison with other settings (baseline, candidate, decks, seed or test). A sequential test cannot change its settings part way: use another directory, or repeat the original settings.\n  it has: {JsonSerializer.Serialize(had, Options).Replace("\n", " ")}\n  asked:  {json.Replace("\n", " ")}");
            store.ReadManifest().RequireCompatible(env);
            return store;
        }
        var created = RunStore.Create(directory, RunManifest.Create(schedule, $"comparison: `{spec.Candidate}` against baseline `{spec.Baseline}` ({spec.Sprt.Test}, margin {spec.Sprt.Margin}, alpha {spec.Sprt.Alpha}, beta {spec.Sprt.Beta}); decks {string.Join(", ", spec.Decks)}; master seed {spec.MasterSeed}", env, maxSteps));
        File.WriteAllText(specPath, json + "\n", new UTF8Encoding(false));
        return created;
    }

    /// <summary>The decision the records give: the first look after a complete round that crosses a bound, or where things stand.</summary>
    public static ComparisonResult Evaluate(ComparisonSpec spec, IReadOnlyList<GameRecord> records)
    {
        var schedule = BuildSchedule(spec);
        var byId = records.ToDictionary(r => r.Id);
        var failed = records.FirstOrDefault(r => r.Status == RecordStatus.Error);
        var rounds = new List<List<double>>();
        var roundGames = new List<List<double>>();
        for (int round = 0; round < spec.Sprt.MaxRounds; round++)
        {
            var pairScores = new List<double>(); var gameScores = new List<double>(); bool complete = true;
            foreach (var m in schedule.Matchups)
            {
                double sum = 0; int found = 0;
                for (int game = 0; game < 2; game++)
                {
                    if (!byId.TryGetValue($"{m.Id}#{round}.{game}", out var r) || r.Status == RecordStatus.Error) continue;
                    double s = r.Winner == spec.Candidate ? 1 : r.Winner == null ? 0.5 : 0;
                    sum += s; found++; gameScores.Add(s);
                }
                if (found < 2) { complete = false; break; }
                pairScores.Add(sum / 2);
            }
            if (!complete) break;
            rounds.Add(pairScores); roundGames.Add(gameScores);
        }
        var outcome = Sprt.Evaluate(rounds, spec.Sprt);
        int used = outcome.Decision is SprtDecision.AcceptH1 or SprtDecision.AcceptH0 ? outcome.Looks[^1].Round : rounds.Count;
        var pairs = rounds.Take(used).SelectMany(x => x).ToList();
        double mean = Stats.Mean(pairs), half = pairs.Count < 2 ? double.NaN : 1.96 * Math.Sqrt(Math.Max(Stats.Variance(pairs), Sprt.VarianceFloor) / pairs.Count);
        var tally = Tally.OfScores(roundGames.Take(used).SelectMany(x => x));
        var decision = outcome.Decision;
        string? error = failed == null || decision != SprtDecision.Continue ? null : $"game {failed.Id} threw ({failed.Error}); a comparison needs every game of a round";
        return new ComparisonResult(decision, rounds.Count, used, pairs.Count, tally, mean, mean - half, mean + half, outcome.Looks, error);
    }

    /// <summary>
    /// Plays rounds until the test decides, the rounds run out, a game throws, or it is asked to stop. `afterRound` is told the state after each complete round.
    /// Writes `comparison-result.json` when it finishes.
    /// </summary>
    public static ComparisonResult Run(RunStore store, GamePlayer player, ComparisonSpec spec, RunOptions options, Action<ComparisonResult>? afterRound = null)
    {
        var result = Evaluate(spec, store.ReadRecords());
        while (!result.Decided && result.Decision != SprtDecision.Inconclusive && result.Error == null && !options.Cancel.IsCancellationRequested)
        {
            int round = result.RoundsComplete;
            var summary = TournamentRunner.Run(store, player, options with { Where = g => g.Pair <= round, Progress = options.Progress });
            result = Evaluate(spec, store.ReadRecords());
            if (result.RoundsComplete > round) afterRound?.Invoke(result);
            if (summary.Cancelled) break;
            if (result.RoundsComplete <= round && summary.PlayedNow == 0) break; // nothing more to play for this round (a game threw)
        }
        File.WriteAllText(Path.Combine(store.Directory, ResultFile), JsonSerializer.Serialize(result, Options) + "\n", new UTF8Encoding(false));
        return result;
    }
}
