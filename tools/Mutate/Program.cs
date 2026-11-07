using Mutate;

return Cli.Run(args);

internal static class Cli
{
    private const string Usage = """
        Mutation testing without packages: make one small deliberate fault at a time in a source file, and see whether the tests notice.

          dotnet run -c Release --project tools/Mutate -- FILE [FILE...] [options] [-- test options]

        FILE is relative to the repo root (src/PocketEngine/Engine/Legality.cs). Options:
          --max N           run a random sample of N mutants (default: all; a file has hundreds, each costs a build and a test run)
          --seed N          seed for the sample (default 1)
          --lines A-B       only mutants on those lines
          --timeout SEC     per-mutant limit for the test run (default 300); a run that hangs counts as noticed
          --report PATH     also write the report (markdown) to PATH
          --list            show the mutants that would run, and stop
          --keep            keep the working copy (a temporary copy of the repo, where all the mutating happens)
          --self-test       check the scanner itself, and stop
        Everything after a lone `--` is passed to the test runner, e.g.  -- --filter core-rules --skip mcts
        With no test options the slow whole-game tests are skipped (c1-search, mcts, arena, refusal sweeps).
        The real repository is never modified: every mutant is made in a temporary copy.
        """;

    public static int Run(string[] args)
    {
        var files = new List<string>();
        var testArgs = new List<string>();
        int max = 0, seed = 1, timeout = 300;
        (int, int)? lines = null;
        string? report = null;
        bool list = false, keep = false;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--": testArgs.AddRange(args[(i + 1)..]); i = args.Length; break;
                case "--max" when i + 1 < args.Length: max = int.Parse(args[++i]); break;
                case "--seed" when i + 1 < args.Length: seed = int.Parse(args[++i]); break;
                case "--timeout" when i + 1 < args.Length: timeout = int.Parse(args[++i]); break;
                case "--lines" when i + 1 < args.Length: { var p = args[++i].Split('-'); lines = (int.Parse(p[0]), int.Parse(p[^1])); break; }
                case "--report" when i + 1 < args.Length: report = args[++i]; break;
                case "--list": list = true; break;
                case "--keep": keep = true; break;
                case "--self-test": return SelfTest.Run();
                case "-h" or "--help": Console.WriteLine(Usage); return 0;
                default:
                    if (args[i].StartsWith("--", StringComparison.Ordinal)) { Console.Error.WriteLine($"Unknown option {args[i]}\n\n{Usage}"); return 2; }
                    files.Add(args[i].Replace('\\', '/'));
                    break;
            }
        }
        if (files.Count == 0) { Console.WriteLine(Usage); return 2; }
        if (testArgs.Count == 0) testArgs.AddRange(new[] { "--skip", "c1-search", "--skip", "mcts", "--skip", "arena", "--skip", "refusal: thousands" });
        var root = FindRoot();
        if (root == null) { Console.Error.WriteLine("Run this from inside the repository (a folder with PocketEngine.sln)."); return 2; }
        return Runner.Run(new RunOptions(root, files, testArgs, max, seed, lines, timeout, list, report, keep));
    }

    private static string? FindRoot()
    {
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "PocketEngine.sln"))) dir = dir.Parent;
        return dir?.FullName;
    }
}
