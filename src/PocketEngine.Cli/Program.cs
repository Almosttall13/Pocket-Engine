using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Cli;

public static class Program
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "data")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Could not locate repo root (a 'data' folder).");
    }

    private static void RunGame(string title, CardDatabase cardDB, Ruleset ruleset, string deckAPath, string deckBPath, string playerAId, string playerBId, long seed)
    {
        Console.WriteLine();
        Console.WriteLine($"==================== {title} (seed {seed}) ====================");

        var events = new EventBus();
        var rng = new Rng(seed);
        var engine = new RulesEngine(ruleset, cardDB, events, rng) { VerifyInvariants = true };
        bool started = false;

        // The log is the host's: it reads the whole table, as the game stands at the moment of each event.
        var narrator = new EventNarrator(cardDB, () => engine.ViewFor(null));
        events.OnAny(evt =>
        {
            if (!started) return;
            var line = narrator.Narrate(evt);
            if (line != null) Console.WriteLine(line);
        });

        var deckA = DeckList.LoadFromFile(deckAPath);
        var deckB = DeckList.LoadFromFile(deckBPath);

        engine.StartGame(
            "sim-" + title,
            new List<PlayerSetup>
            {
                new(playerAId, deckA.EnergyTypes, deckA.Resolve(cardDB)),
                new(playerBId, deckB.EnergyTypes, deckB.Resolve(cardDB)),
            },
            seed);
        started = true;

        // The agents have their own random numbers (derived from the seed), so how they choose never shifts the dice the game rolls. The driver is strict: an
        // action an agent picked from the legal list that the engine then refuses is a bug in the engine, and stops the run with that refusal.
        var driver = new GameDriver(engine, cardDB, GameDriver.AgentRng(seed));
        driver.Setup();
        driver.Run(maxSteps: 500);
        var state = engine.ViewFor(null);

        Console.WriteLine();
        Console.WriteLine("Final score: " + string.Join(", ", state.Players.Values.Select(p => $"{p.PlayerId}={p.Points}")));
    }

    private static void ListDecks(string decksDir)
    {
        Console.WriteLine("Available decks (data/decks/*.json):");
        foreach (var file in Directory.GetFiles(decksDir, "*.json").OrderBy(f => f))
        {
            var deck = DeckList.LoadFromFile(file);
            Console.WriteLine($"  {Path.GetFileNameWithoutExtension(file),-22} {deck.DisplayName,-28} energy: {string.Join("/", deck.EnergyTypes),-20} {deck.TotalCardCount} cards");
        }
    }

    private static string? GetArg(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    public static int Main(string[] args)
    {
        try
        {
            // `play` is the interactive game against the AI; everything else is the original demo-games mode.
            if (args.FirstOrDefault() == "play") return PlayCommand.Run(args.Skip(1).ToArray(), FindRepoRoot(), Console.In, Console.Out);
            if (args.FirstOrDefault() == "arena") return ArenaCommand.Run(args.Skip(1).ToArray(), FindRepoRoot(), Console.Out);
            if (args.FirstOrDefault() == "tournament")
            {
                // Ctrl-C asks a run to stop after the games in progress (they are recorded, the run can be resumed); a second Ctrl-C quits at once.
                using var stop = new CancellationTokenSource();
                Console.CancelKeyPress += (_, e) =>
                {
                    if (stop.IsCancellationRequested) return;
                    e.Cancel = true;
                    stop.Cancel();
                    Console.Error.WriteLine("Stopping after the games in progress (Ctrl-C again to quit at once)...");
                };
                return TournamentCommand.Run(args.Skip(1).ToArray(), FindRepoRoot(), Console.Out, stop.Token);
            }
            if (args.Contains("--help") || args.Contains("-h"))
            {
                Console.WriteLine(PlayCommand.Usage);
                Console.WriteLine();
                Console.WriteLine(ArenaCommand.Usage);
                Console.WriteLine();
                Console.WriteLine(TournamentCommand.Usage);
                Console.WriteLine();
                Console.WriteLine("With no command, the CLI plays demo games between two AI agents and prints the log:");
                Console.WriteLine("  --seed <n>  --listDecks  --deckA <id> --deckB <id>");
                return 0;
            }
            Run(args);
            return 0;
        }
        catch (Exception ex) when (ex is ArgumentException or FileNotFoundException)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return 1;
        }
        catch (RuleViolation ex)
        {
            // The agents only pick actions the engine itself listed as legal: a refusal here is the generator and admission disagreeing.
            Console.Error.WriteLine($"ENGINE BUG: an action the engine offered was refused ({ex.Code}): {ex.Message}");
            return 2;
        }
    }

    private static void Run(string[] args)
    {
        var root = FindRepoRoot();
        var decksDir = Path.Combine(root, "data", "decks");

        if (args.Contains("--listDecks"))
        {
            ListDecks(decksDir);
            return;
        }

        // Randomized by default so repeated runs produce different games, per player feedback -
        // pass --seed <n> to reproduce a specific run for troubleshooting.
        long baseSeed;
        var seedArg = GetArg(args, "--seed");
        if (seedArg != null && long.TryParse(seedArg, out var explicitSeed))
        {
            baseSeed = explicitSeed;
        }
        else
        {
            baseSeed = Random.Shared.NextInt64();
            Console.WriteLine($"No --seed given; using a random seed. Pass '--seed {baseSeed}' to replay this exact set of games.");
        }

        var cardDB = CardDatabase.FromDirectory(Path.Combine(root, "data", "cards"));
        var ruleset = Ruleset.LoadFromFile(Path.Combine(root, "data", "rulesets", "pocket-v2.json"));

        // --deckA/--deckB: run exactly ONE custom matchup between the named decks (an id from
        // data/decks/, e.g. "mega-tyranitar-ex", or a path to any other deck file) instead of the
        // three built-in demo games below. Pass --listDecks to see what's available.
        var deckAArg = GetArg(args, "--deckA");
        var deckBArg = GetArg(args, "--deckB");
        if (deckAArg != null || deckBArg != null)
        {
            if (deckAArg == null || deckBArg == null)
                throw new ArgumentException("Both --deckA and --deckB are required together.");

            var deckAPath = PlayCommand.ResolveDeckPath(decksDir, deckAArg);
            var deckBPath = PlayCommand.ResolveDeckPath(decksDir, deckBArg);
            var deckA = DeckList.LoadFromFile(deckAPath);
            var deckB = DeckList.LoadFromFile(deckBPath);
            var playerAId = string.IsNullOrEmpty(deckA.DisplayName) ? "PlayerA" : deckA.DisplayName;
            var playerBId = string.IsNullOrEmpty(deckB.DisplayName) ? "PlayerB" : deckB.DisplayName;
            // Two decks could share a display name (or a person could pass the same deck twice) -
            // player ids must be distinct, since the engine keys board state by playerId.
            if (playerAId == playerBId) playerBId += " (2)";

            RunGame($"{deckA.DisplayName} vs {deckB.DisplayName}", cardDB, ruleset, deckAPath, deckBPath, playerAId, playerBId, baseSeed);
            return;
        }

        RunGame(
            "Pikachu ex vs Mega Greninja ex",
            cardDB, ruleset,
            Path.Combine(decksDir, "pikachu-ex.json"),
            Path.Combine(decksDir, "mega-greninja-ex.json"),
            "Ash", "Misty",
            seed: baseSeed);

        RunGame(
            "Mega Mewtwo X ex vs Mega Tyranitar ex",
            cardDB, ruleset,
            Path.Combine(decksDir, "mega-mewtwo-x-ex.json"),
            Path.Combine(decksDir, "mega-tyranitar-ex.json"),
            "Sabrina", "Giovanni",
            seed: baseSeed + 1);

        RunGame(
            "Honey Gather vs Pikachu ex (rental cards, a Pokemon that reveals its hand)",
            cardDB, ruleset,
            Path.Combine(decksDir, "honey-gather.json"),
            Path.Combine(decksDir, "pikachu-ex.json"),
            "Red", "Blue",
            seed: baseSeed + 2);
    }
}
