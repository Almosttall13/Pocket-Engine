using System.Diagnostics;
using PocketEngine.Simulation;

namespace PocketEngine.Cli;

/// <summary>`tournament`: the simulation platform's command line. Lists the agent specs, shows a schedule (`plan`), plays one into a run directory (`run`), continues it (`resume`) and summarises it (`status`).</summary>
public static class TournamentCommand
{
    public const string Usage = @"Simulation platform (agent specs, schedules, runs):

  dotnet run -c Release --project src/PocketEngine.Cli -- tournament <command> [options]

Commands:
  agents               list the agent specs (default directory data/ai/agents) with their behaviour hash
  plan                 show the matchups and games a schedule would play, without playing any
  run                  play a schedule into a run directory (manifest.json + games.jsonl); Ctrl-C stops cleanly and the run can be resumed
  resume <dir>         continue a run: plays the games it has not played, refusing if the agents, decks, rules or cards changed since it started
  status <dir>         what a run holds so far: games done, errors and each agent's wins, losses and draws
  report <dir>         the full report of a run: scores with intervals, agent ratings, agent-against-agent and deck tables, who moves first,
                       how games ended and how long they were. Prints markdown and writes report.md, report.json and CSV files
  merge <out> <dir> <dir..>   join the parts of one run that were played with --shard on different machines into a new run directory
  compare <baseline> <candidate>   is the candidate better than the baseline? Plays rounds until a sequential test decides (see below)

Schedule options (plan, run):
    --agents <a,b,..>  agent spec ids (default: every spec in the directory)
    --gauntlet <id>    play this agent against each of --agents instead of a round robin among them
    --pairs <n>        pairs of games per matchup; a pair is one seed played twice with the seats swapped (default 1)
    --deck-pairs <unordered|ordered>   which deck pairs to play, mirrors included (default unordered: 21 for 6 decks; ordered: 36)
    --decks <a,b,..>   deck ids (default: every deck in data/decks)
    --deck-set <name>  the decks of a named set in data/ai/deck-sets.json instead (tuning, held-out). Also for compare
    --seed <n>         master seed every game seed derives from (default 1)
    --agents-dir <dir> where the agent specs are (default data/ai/agents)

Run options (run, resume):
    --out <dir>        run: the run directory (default sim-results/<date-time>; must not already hold a run)
    --games-parallel <n>  games played at the same time (default: the number of cores)
    --limit <n>        play at most n games in this call, then stop (the run can be resumed)
    --shard <i>/<n>    play only the i-th of n equal parts of the schedule (1/8 to 8/8), both games of a pair together; join the parts with merge
    --ruleset <id>     run: pocket-v1 | pocket-v2 | pocket-v3 | pocket-v4 (default pocket-v2: it has a turn limit, so no game goes on for ever)
    --max-steps <n>    run: decisions after which a game counts as a draw (default 1500)
    --search-log       also write every decision of the search agents to search.jsonl (what was asked, the answer, the root actions' visits, how the search went);
                       the per-game search summaries in games.jsonl, and the report's search tables, are always there. Also for compare

Report options:
    --out <dir>        where to write the files (default <run dir>/report); --no-files prints only
    --anchor <id>      the agent whose rating is 0 (default: the ratings average 0)
    --bootstrap <n>    resamples for the rating intervals (default 200; 0 for none)

Compare options (a round is one pair of games of every deck pair, so the deck mix is the same at every look):
    --out <dir>        the comparison's run directory (default sim-results/compare-<date-time>); an existing one is resumed, if the settings are the same
    --test <better|not-worse>   better: accept when the candidate scores about 50% + margin or more; not-worse: accept when it scores 50% or more, reject when 50% - margin or less (default better)
    --margin <x>       the score difference, as a fraction (0.05 = five points; default 0.05)
    --alpha <x> --beta <x>   the two error rates (default 0.05 each)
    --min-rounds <n>   no decision before this many complete rounds (default 2)
    --max-rounds <n>   give up undecided after this many (default 20)
    --decks, --seed, --games-parallel, --ruleset, --max-steps, --agents-dir   as for run
  The estimate at the stopping point is a lead, not a measurement: stopping when the score looks good makes it look better than it is.

Exit codes: 0 done; 1 refused (bad arguments, an incompatible run); 2 done, but some games threw (see status); 3 stopped before the end (Ctrl-C or --limit).
For compare: 0 the test accepted the candidate; 4 it rejected it; 5 undecided after the last round; 1 refused; 2 games threw; 3 stopped before it decided.";

    private static string? Arg(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static string[] List(string? v) => v?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? Array.Empty<string>();

    public static int Run(string[] args, string repoRoot, TextWriter output, CancellationToken cancel = default)
    {
        if (args.Length == 0 || args.Contains("--help") || args.Contains("-h")) { output.WriteLine(Usage); return args.Length == 0 ? 1 : 0; }
        try
        {
            switch (args[0])
            {
                case "agents":
                    foreach (var s in AgentSpecs.LoadDirectory(Arg(args, "--agents-dir") ?? Path.Combine(repoRoot, "data", "ai", "agents")))
                        output.WriteLine($"{s.Id,-16} {s.Kind.ToString().ToLowerInvariant(),-10} {s.BehaviorHash()[..12]}  {s.Description}");
                    return 0;
                case "plan": return Plan(args, repoRoot, output);
                case "run": return Start(args, repoRoot, output, cancel);
                case "resume": return Resume(args, repoRoot, output, cancel);
                case "status": return Status(args, output);
                case "report": return Report(args, output);
                case "merge": return Merge(args, output);
                case "compare": return Compare(args, repoRoot, output, cancel);
                default:
                    output.WriteLine($"Unknown tournament command '{args[0]}'.");
                    output.WriteLine(Usage);
                    return 1;
            }
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or InvalidDataException or IOException or RunIncompatibleException)
        {
            output.WriteLine(e.Message);
            return 1;
        }
    }

    private static (Schedule Schedule, string Description, string[] AgentIds, string[] DeckIds, string? Gauntlet, DeckPairs Pairs) BuildSchedule(string[] args, SimulationEnvironment env)
    {
        var agentIds = List(Arg(args, "--agents")) is { Length: > 0 } a ? a : env.Specs.Select(s => s.Id).ToArray();
        var deckIds = DeckIds(args, env);
        int pairs = int.Parse(Arg(args, "--pairs") ?? "1");
        long seed = long.Parse(Arg(args, "--seed") ?? "1");
        var deckPairs = (Arg(args, "--deck-pairs") ?? "unordered") switch
        {
            "unordered" => DeckPairs.Unordered,
            "ordered" => DeckPairs.Ordered,
            var x => throw new ArgumentException($"Unknown --deck-pairs '{x}': unordered or ordered"),
        };
        var gauntlet = Arg(args, "--gauntlet");
        var schedule = gauntlet != null
            ? Schedule.Gauntlet(gauntlet, agentIds, deckIds, deckPairs, pairs, seed)
            : Schedule.RoundRobin(agentIds, deckIds, deckPairs, pairs, seed);
        string description = $"{(gauntlet != null ? $"gauntlet of {gauntlet} against" : "round robin of")} {string.Join(", ", agentIds)}; decks {string.Join(", ", deckIds)}; {pairs} pairs; {deckPairs.ToString().ToLowerInvariant()} deck pairs; master seed {seed}";
        return (schedule, description, agentIds, deckIds, gauntlet, deckPairs);
    }

    private static string[] DeckIds(string[] args, SimulationEnvironment env)
    {
        var listed = List(Arg(args, "--decks"));
        if (Arg(args, "--deck-set") is not { } name) return listed.Length > 0 ? listed : env.Decks.Select(x => x.DeckId).ToArray();
        if (listed.Length > 0) throw new ArgumentException("Give --decks or --deck-set, not both");
        return env.DeckSets.TryGetValue(name, out var set) ? set.ToArray()
            : throw new ArgumentException($"Unknown --deck-set '{name}': {string.Join(" or ", env.DeckSets.Keys)}");
    }

    /// <summary>`i/n`: which games of the schedule belong to the i-th of n parts. The two games of a pair stay together, so every part is a fair sample of its own.</summary>
    private static Func<PlannedGame, bool>? Shard(string? value, Schedule schedule)
    {
        if (value == null) return null;
        var parts = value.Split('/');
        if (parts.Length != 2 || !int.TryParse(parts[0], out int part) || !int.TryParse(parts[1], out int of) || of < 1 || part < 1 || part > of)
            throw new ArgumentException($"--shard '{value}' is not a part such as 1/8");
        var mine = schedule.Games().Where((_, index) => index / 2 % of == part - 1).Select(g => g.Id).ToHashSet(StringComparer.Ordinal);
        return g => mine.Contains(g.Id);
    }

    private static int Merge(string[] args, TextWriter output)
    {
        if (args.Length < 3 || args.Skip(1).Any(a => a.StartsWith("--"))) { output.WriteLine("merge needs a new directory and the parts: tournament merge <out> <dir> <dir..>"); return 1; }
        var merged = RunStore.Merge(args[1], args.Skip(2).Select(RunStore.Open).ToList());
        int done = merged.ReadRecords().Count, total = merged.ReadManifest().ToSchedule().GameCount;
        output.WriteLine($"{done}/{total} games in {merged.Directory}");
        return done == total ? 0 : 3;
    }

    private static int Plan(string[] args, string repoRoot, TextWriter output)
    {
        var env = SimulationEnvironment.Load(repoRoot, Arg(args, "--ruleset") ?? "pocket-v2", Arg(args, "--agents-dir"));
        var (schedule, _, agentIds, deckIds, gauntlet, deckPairs) = BuildSchedule(args, env);
        var missing = env.Player().Missing(schedule);
        if (missing.Count > 0) { output.WriteLine($"Cannot play this schedule: unknown {string.Join(", ", missing)}"); return 1; }
        output.WriteLine($"{(gauntlet != null ? $"gauntlet of {gauntlet}" : "round robin")}: {schedule.Matchups.Count} matchups x {schedule.PairsPerMatchup} pairs x 2 = {schedule.GameCount} games (master seed {schedule.MasterSeed}, {deckPairs.ToString().ToLowerInvariant()} deck pairs)");
        output.WriteLine($"agents: {string.Join(", ", gauntlet != null ? agentIds.Prepend(gauntlet) : agentIds)}");
        output.WriteLine($"decks:  {string.Join(", ", deckIds)}");
        output.WriteLine("first games:");
        foreach (var g in schedule.Games().Take(6)) output.WriteLine($"  {g.Id}  seed {g.Seed}  seat A {g.SeatAAgent} / seat B {g.SeatBAgent}");
        return 0;
    }

    private static int Start(string[] args, string repoRoot, TextWriter output, CancellationToken cancel)
    {
        string rulesetId = Arg(args, "--ruleset") ?? "pocket-v2";
        int maxSteps = int.Parse(Arg(args, "--max-steps") ?? "1500");
        var env = SimulationEnvironment.Load(repoRoot, rulesetId, Arg(args, "--agents-dir"));
        var (schedule, description, _, _, _, _) = BuildSchedule(args, env);
        var missing = env.Player().Missing(schedule);
        if (missing.Count > 0) { output.WriteLine($"Cannot play this schedule: unknown {string.Join(", ", missing)}"); return 1; }
        string dir = Arg(args, "--out") ?? Path.Combine(repoRoot, "sim-results", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        var store = RunStore.Create(dir, RunManifest.Create(schedule, description, env, maxSteps));
        output.WriteLine($"Run directory: {store.Directory}");
        output.WriteLine($"{schedule.Matchups.Count} matchups x {schedule.PairsPerMatchup} pairs x 2 = {schedule.GameCount} games, {rulesetId}, step limit {maxSteps}");
        return Play(store, env, maxSteps, args, output, cancel);
    }

    private static int Resume(string[] args, string repoRoot, TextWriter output, CancellationToken cancel)
    {
        if (args.Length < 2 || args[1].StartsWith("--")) { output.WriteLine("resume needs a run directory: tournament resume <dir>"); return 1; }
        var store = RunStore.Open(args[1]);
        var manifest = store.ReadManifest();
        var env = SimulationEnvironment.Load(repoRoot, manifest.Ruleset.Id, Arg(args, "--agents-dir"));
        manifest.RequireCompatible(env);
        output.WriteLine($"Resuming {store.Directory}");
        return Play(store, env, manifest.MaxSteps, args, output, cancel);
    }

    private static int Play(RunStore store, SimulationEnvironment env, int maxSteps, string[] args, TextWriter output, CancellationToken cancel)
    {
        int parallel = int.Parse(Arg(args, "--games-parallel") ?? Environment.ProcessorCount.ToString());
        int? limit = Arg(args, "--limit") is { } l ? int.Parse(l) : null;
        var schedule = store.ReadManifest().ToSchedule();
        var shard = Shard(Arg(args, "--shard"), schedule);
        var lastPrint = Stopwatch.StartNew(); int firstDone = -1;
        var summary = TournamentRunner.Run(store, env.Player(maxSteps), new RunOptions(parallel, limit, cancel, p =>
        {
            if (firstDone < 0) firstDone = p.Done - 1;
            if (p.Last.Status == RecordStatus.Error) output.WriteLine($"  error in {p.Last.Id}: {p.Last.Error}"); // here too: the run directory of another machine may be out of reach
            if (lastPrint.Elapsed < TimeSpan.FromSeconds(5) && p.Done < p.Total) return;
            lastPrint.Restart();
            int playedNow = p.Done - firstDone;
            var eta = playedNow > 0 ? TimeSpan.FromSeconds(p.Elapsed.TotalSeconds / playedNow * (p.Total - p.Done)) : TimeSpan.Zero;
            output.WriteLine($"  {p.Done}/{p.Total} games ({100.0 * p.Done / p.Total:F1}%), {p.Errors} errors, {p.Elapsed:hh\\:mm\\:ss} elapsed, about {eta:hh\\:mm\\:ss} left");
        }, shard, args.Contains("--search-log")));
        output.WriteLine($"{summary.Done}/{summary.Total} games done ({summary.PlayedNow} played now, {summary.AlreadyDone} already there), {summary.Errors} errors, {summary.Elapsed:hh\\:mm\\:ss}");
        if (shard != null && !summary.Complete && PartDone(store, schedule, shard))
        {
            output.WriteLine($"Part {Arg(args, "--shard")} is complete. Join the parts with: tournament merge <out> <dir> <dir..>");
            return summary.Errors > 0 ? 2 : 0;
        }
        if (!summary.Complete)
        {
            output.WriteLine($"Stopped with {summary.Remaining} games to go. Continue with: tournament resume {store.Directory}");
            return 3;
        }
        if (summary.Errors > 0) { output.WriteLine($"{summary.Errors} games threw; `tournament status {store.Directory}` lists them."); return 2; }
        output.WriteLine($"Complete. `tournament status {store.Directory}` summarises it.");
        return 0;
    }

    private static bool PartDone(RunStore store, Schedule schedule, Func<PlannedGame, bool> shard)
    {
        var done = store.ReadRecords().Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        return schedule.Games().Where(shard).All(g => done.Contains(g.Id));
    }

    private static int Status(string[] args, TextWriter output)
    {
        if (args.Length < 2 || args[1].StartsWith("--")) { output.WriteLine("status needs a run directory: tournament status <dir>"); return 1; }
        var store = RunStore.Open(args[1]);
        var m = store.ReadManifest();
        var records = store.ReadRecords();
        int total = m.ToSchedule().GameCount;
        output.WriteLine($"{store.Directory}");
        output.WriteLine($"  {m.Description}");
        output.WriteLine($"  ruleset {m.Ruleset.Id}, step limit {m.MaxSteps}, started {m.Created.ToLocalTime():yyyy-MM-dd HH:mm}, fingerprint {m.Fingerprint[..12]}");
        output.WriteLine($"  {records.Count}/{total} games ({100.0 * records.Count / Math.Max(1, total):F1}%): {records.Count(r => r.Status == RecordStatus.Finished)} finished, {records.Count(r => r.Status == RecordStatus.StepLimit)} hit the step limit, {records.Count(r => r.Status == RecordStatus.Error)} errors");
        output.WriteLine($"  played for {TimeSpan.FromMilliseconds(records.Sum(r => r.ElapsedMs)):hh\\:mm\\:ss} of game time");
        if (File.Exists(store.SearchLogPath)) output.WriteLine($"  search log: {store.ReadSearchLog().Count} decisions in {RunStore.SearchLogFile}");
        output.WriteLine();
        output.WriteLine("  agent             games   wins  losses  draws");
        foreach (var a in m.Agents)
        {
            var mine = records.Where(r => r.Status != RecordStatus.Error && (r.SeatA == a.Id || r.SeatB == a.Id)).ToList();
            int wins = mine.Count(r => r.Winner == a.Id), losses = mine.Count(r => r.Winner != null && r.Winner != a.Id);
            output.WriteLine($"  {a.Id,-16} {mine.Count,6} {wins,6} {losses,7} {mine.Count - wins - losses,6}");
        }
        foreach (var e in records.Where(r => r.Status == RecordStatus.Error).Take(5)) output.WriteLine($"  error in {e.Id}: {e.Error}");
        return 0;
    }

    private static int Report(string[] args, TextWriter output)
    {
        if (args.Length < 2 || args[1].StartsWith("--")) { output.WriteLine("report needs a run directory: tournament report <dir>"); return 1; }
        var store = RunStore.Open(args[1]);
        var report = RunReport.Build(store.ReadManifest(), store.ReadRecords(), int.Parse(Arg(args, "--bootstrap") ?? "200"), Arg(args, "--anchor"));
        output.Write(ReportWriter.Markdown(report));
        if (!args.Contains("--no-files"))
        {
            string dir = Arg(args, "--out") ?? Path.Combine(store.Directory, "report");
            var files = ReportWriter.WriteFiles(report, dir);
            output.WriteLine($"Wrote {string.Join(", ", files)} to {dir}");
        }
        return 0;
    }

    private static int Compare(string[] args, string repoRoot, TextWriter output, CancellationToken cancel)
    {
        if (args.Length < 3 || args[1].StartsWith("--") || args[2].StartsWith("--")) { output.WriteLine("compare needs two agents: tournament compare <baseline> <candidate>"); return 1; }
        string rulesetId = Arg(args, "--ruleset") ?? "pocket-v2";
        int maxSteps = int.Parse(Arg(args, "--max-steps") ?? "1500");
        var env = SimulationEnvironment.Load(repoRoot, rulesetId, Arg(args, "--agents-dir"));
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        var sprt = new SprtParameters(
            (Arg(args, "--test") ?? "better") switch { "better" => SprtTest.Better, "not-worse" => SprtTest.NotWorse, var x => throw new ArgumentException($"Unknown --test '{x}': better or not-worse") },
            double.Parse(Arg(args, "--margin") ?? "0.05", ci), double.Parse(Arg(args, "--alpha") ?? "0.05", ci), double.Parse(Arg(args, "--beta") ?? "0.05", ci),
            int.Parse(Arg(args, "--min-rounds") ?? "2"), int.Parse(Arg(args, "--max-rounds") ?? "20"));
        var decks = DeckIds(args, env);
        var spec = new ComparisonSpec(args[1], args[2], decks, long.Parse(Arg(args, "--seed") ?? "1"), sprt);
        var missing = env.Player().Missing(Comparison.BuildSchedule(spec));
        if (missing.Count > 0) { output.WriteLine($"Cannot play this comparison: unknown {string.Join(", ", missing)}"); return 1; }
        string dir = Arg(args, "--out") ?? Path.Combine(repoRoot, "sim-results", "compare-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        var store = Comparison.OpenOrCreate(dir, spec, env, maxSteps);
        var schedule = Comparison.BuildSchedule(spec);
        int perRound = schedule.Matchups.Count * 2;
        output.WriteLine($"Comparison in {store.Directory}");
        output.WriteLine($"`{spec.Candidate}` against baseline `{spec.Baseline}`, test {sprt.Test.ToString().ToLowerInvariant()}: H0 = {sprt.Mu0 * 100:F1}%, H1 = {sprt.Mu1 * 100:F1}% (alpha {sprt.Alpha}, beta {sprt.Beta}); accept H1 at LLR >= {sprt.UpperBound:F2}, H0 at <= {sprt.LowerBound:F2}");
        output.WriteLine($"A round is {perRound} games ({schedule.Matchups.Count} deck pairs x 2); at most {sprt.MaxRounds} rounds, no decision before round {sprt.MinRounds}.");
        int parallel = int.Parse(Arg(args, "--games-parallel") ?? Environment.ProcessorCount.ToString());
        var result = Comparison.Run(store, env.Player(maxSteps), spec, new RunOptions(parallel, null, cancel, null, null, args.Contains("--search-log")), r =>
        {
            var look = r.Looks.LastOrDefault();
            output.WriteLine($"  round {r.RoundsComplete}: {r.Pairs} pairs, candidate scores {r.Mean * 100:F1}%" + (look != null && look.Round == r.RoundsComplete ? $", LLR {look.Llr:F2}" : ", no look yet"));
        });
        output.WriteLine();
        string who = $"`{spec.Candidate}`";
        switch (result.Decision)
        {
            case SprtDecision.AcceptH1:
                output.WriteLine(sprt.Test == SprtTest.Better ? $"ACCEPTED: {who} is better than `{spec.Baseline}` (a score of about {sprt.Mu1 * 100:F0}% or more), decided after {result.RoundsUsed} rounds."
                                                              : $"ACCEPTED: {who} is not worse than `{spec.Baseline}` by the margin, decided after {result.RoundsUsed} rounds.");
                break;
            case SprtDecision.AcceptH0:
                output.WriteLine(sprt.Test == SprtTest.Better ? $"REJECTED: no evidence that {who} is better than `{spec.Baseline}` by the margin, decided after {result.RoundsUsed} rounds."
                                                              : $"REJECTED: {who} is worse than `{spec.Baseline}` (a score of about {sprt.Mu0 * 100:F0}% or less), decided after {result.RoundsUsed} rounds.");
                break;
            case SprtDecision.Inconclusive:
                output.WriteLine($"UNDECIDED after the last of {sprt.MaxRounds} rounds: the evidence did not reach either bound.");
                break;
            default:
                output.WriteLine(result.Error ?? $"Stopped after {result.RoundsComplete} complete rounds without a decision. Continue with the same command and --out {store.Directory}.");
                break;
        }
        output.WriteLine($"Candidate: {result.Candidate.Wins}-{result.Candidate.Losses}-{result.Candidate.Draws} over {result.Candidate.Games} games ({result.Pairs} pairs); mean pair score {result.Mean * 100:F1}% (95% {result.Low * 100:F1} to {result.High * 100:F1}).");
        output.WriteLine("This estimate is where the test stopped: treat it as a lead, and play a fixed sample (tournament run, then report) before quoting a number.");
        return result.Error != null ? 2 : result.Decision switch { SprtDecision.AcceptH1 => 0, SprtDecision.AcceptH0 => 4, SprtDecision.Inconclusive => 5, _ => 3 };
    }
}
