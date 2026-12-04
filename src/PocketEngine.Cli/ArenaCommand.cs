using PocketEngine.Ai.Mcts;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Cli;

/// <summary>`arena`: plays one kind of agent against another over many seeded games (each pair of games swaps the seats) and reports the challenger's score. The tool for measuring the search player.</summary>
public static class ArenaCommand
{
    public const string Usage = @"Measure one AI against another over many games:

  dotnet run -c Release --project src/PocketEngine.Cli -- arena [options]

Options:
  --challenger <mcts|heuristic|uniform>   the AI being measured (default mcts)
  --opponent   <mcts|heuristic|uniform>   what it plays against (default heuristic)
  --pairs <n>          pairs of games; each pair plays one seed and set of decks twice, swapping seats (default 20). With --matchups all: pairs PER matchup
  --matchups <legacy|all>   legacy: the original seed-derived pairing (only 3 distinct deck pairs for 6 decks, no mirrors; kept so old results compare). all: every ordered
                       pair of decks, mirrors included, each played --pairs times, with a breakdown by challenger deck and by matchup (default legacy)
  --records <file>     with --matchups all: also write one CSV line per game
  --seed <n>           the seed the games derive from (default 1)
  --games-parallel <n> games played at the same time (default: the number of cores)
  --ruleset <id>       pocket-v1 | pocket-v2 | pocket-v3 | pocket-v4 (default pocket-v2: it has a turn limit, so no game goes on for ever)
  --max-steps <n>      decisions after which a game counts as a draw (default 1500)
  Search settings of the challenger (and, with an `opp-` prefix, of an mcts opponent):
  --iterations <n> (200)   --determinizations <n> (8)   --rollout <uniform|heuristic> (heuristic)   --depth <n> (40)   --exploration <x> (1.0)";

    private static string? Arg(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static MctsOptions Options(string[] args, string prefix) => new()
    {
        Iterations = int.Parse(Arg(args, $"--{prefix}iterations") ?? "200"),
        Determinizations = int.Parse(Arg(args, $"--{prefix}determinizations") ?? "8"),
        RolloutDepth = int.Parse(Arg(args, $"--{prefix}depth") ?? "40"),
        Exploration = double.Parse(Arg(args, $"--{prefix}exploration") ?? "1.0", System.Globalization.CultureInfo.InvariantCulture),
        Rollout = (Arg(args, $"--{prefix}rollout") ?? "heuristic") switch { "uniform" => RolloutPolicy.UniformRandom, "heuristic" => RolloutPolicy.Heuristic, var x => throw new ArgumentException($"Unknown rollout '{x}': uniform or heuristic") },
    };

    private static AgentFactory Factory(string kind, string[] args, string prefix, CardDatabase db) => kind switch
    {
        "mcts" => MctsArena.Mcts(db, Options(args, prefix)),
        "heuristic" => MctsArena.Heuristic(db),
        "uniform" => MctsArena.UniformRandom(db),
        _ => throw new ArgumentException($"Unknown agent '{kind}': mcts, heuristic or uniform"),
    };

    public static int Run(string[] args, string repoRoot, TextWriter output)
    {
        if (args.Contains("--help") || args.Contains("-h")) { output.WriteLine(Usage); return 0; }
        var db = CardDatabase.FromDirectory(Path.Combine(repoRoot, "data", "cards"));
        var rulesetId = Arg(args, "--ruleset") ?? "pocket-v2";
        var ruleset = Ruleset.LoadFromFile(Path.Combine(repoRoot, "data", "rulesets", rulesetId + ".json"));
        var decks = Directory.GetFiles(Path.Combine(repoRoot, "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToList();
        string challenger = Arg(args, "--challenger") ?? "mcts", opponent = Arg(args, "--opponent") ?? "heuristic";
        int pairs = int.Parse(Arg(args, "--pairs") ?? "20");
        long seed = long.Parse(Arg(args, "--seed") ?? "1");
        int parallel = int.Parse(Arg(args, "--games-parallel") ?? Environment.ProcessorCount.ToString());
        int maxSteps = int.Parse(Arg(args, "--max-steps") ?? "1500");
        string matchups = Arg(args, "--matchups") ?? "legacy";
        if (matchups is not ("legacy" or "all")) throw new ArgumentException($"Unknown --matchups '{matchups}': legacy or all");
        if (matchups == "legacy")
        {
            output.WriteLine($"{challenger} vs {opponent}: {pairs * 2} games ({pairs} pairs, seed {seed}, {rulesetId}, {parallel} at a time, legacy deck pairing)");
            var cover = ArenaPairing.LegacyCoverage(seed * 7919L, pairs, decks.Count);
            output.WriteLine($"  deck pairs reached: {cover.Count} of {decks.Count * (decks.Count + 1) / 2} unordered (mirrors included)");
            output.WriteLine(MctsArena.Play(Factory(challenger, args, "", db), Factory(opponent, args, "opp-", db), pairs, seed, ruleset, db, decks, maxSteps, parallel));
            return 0;
        }
        var list = ArenaPairing.AllOrdered(decks.Count);
        output.WriteLine($"{challenger} vs {opponent}: {list.Count * pairs * 2} games ({list.Count} matchups x {pairs} pairs, seed {seed}, {rulesetId}, {parallel} at a time)");
        var report = MctsArena.PlayMatchups(Factory(challenger, args, "", db), Factory(opponent, args, "opp-", db), list, pairs, seed, ruleset, db, decks, maxSteps, parallel);
        output.WriteLine(report.Total);
        string Name(int i) => decks[i].DeckId;
        ArenaResult Of(IEnumerable<ArenaGameRecord> g) { var a = g.ToList(); return new(a.Count(x => x.Outcome == 1), a.Count(x => x.Outcome == -1), a.Count(x => x.Outcome is 0 or 2), a.Count(x => x.Outcome == 2), TimeSpan.Zero); }
        output.WriteLine();
        output.WriteLine("By the deck the challenger played:");
        for (int d = 0; d < decks.Count; d++) { var r = Of(report.Games.Where(g => g.ChallengerDeck == d)); output.WriteLine($"  {Name(d),-20} {r.Wins}-{r.Losses}-{r.Draws}  score {r.Score:P0}  ({r.Interval95().Low:P0}..{r.Interval95().High:P0})"); }
        output.WriteLine("By the deck it played against:");
        for (int d = 0; d < decks.Count; d++) { var r = Of(report.Games.Where(g => g.OpponentDeck == d)); output.WriteLine($"  {Name(d),-20} {r.Wins}-{r.Losses}-{r.Draws}  score {r.Score:P0}"); }
        var avg = report.Games.Average(g => (double)g.Turns);
        output.WriteLine($"Games ended by: {string.Join(", ", report.Games.GroupBy(g => g.Reason ?? "step limit").OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}"))}; mean {avg:F1} turns");
        if (Arg(args, "--records") is { } path)
        {
            var lines = new List<string> { "matchup,seed,deckA,deckB,challengerIsA,outcome,turns,reason" };
            lines.AddRange(report.Games.Select(g => $"{g.Matchup},{g.Seed},{Name(g.DeckA)},{Name(g.DeckB)},{g.ChallengerIsA},{g.Outcome},{g.Turns},{g.Reason}"));
            File.WriteAllLines(path, lines);
            output.WriteLine($"Wrote {report.Games.Count} game records to {path}");
        }
        return 0;
    }
}
