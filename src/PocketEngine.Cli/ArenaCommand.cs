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
  --pairs <n>          pairs of games; each pair plays one seed and set of decks twice, swapping seats (default 20)
  --seed <n>           the seed the games derive from (default 1)
  --games-parallel <n> games played at the same time (default: the number of cores)
  --ruleset <id>       pocket-v1 | pocket-v2 (default pocket-v2: it has a turn limit, so no game goes on for ever)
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
        output.WriteLine($"{challenger} vs {opponent}: {pairs * 2} games ({pairs} pairs, seed {seed}, {rulesetId}, {parallel} at a time)");
        var result = MctsArena.Play(Factory(challenger, args, "", db), Factory(opponent, args, "opp-", db), pairs, seed, ruleset, db, decks, maxSteps, parallel);
        output.WriteLine(result);
        return 0;
    }
}
