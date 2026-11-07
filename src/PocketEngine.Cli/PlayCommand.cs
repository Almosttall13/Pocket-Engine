using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Cli;

/// <summary>
/// `play`: a person against the AI. Parses the arguments, lets the person pick a deck if they did not name one, starts the game(s) and reports how it ended.
/// Input and output are passed in so a script (or a test) can play a whole game.
/// </summary>
public static class PlayCommand
{
    public const string Usage = @"Play a game against the AI:

  dotnet run --project src/PocketEngine.Cli -- play [options]

Options:
  --deck <id|path>       your deck (an id from data/decks, or a deck file); asked for if left out
  --opponent <id|path>   the AI's deck; a random one if left out
  --name <name>          what the log calls you (default: Player)
  --seed <n>             play the exact same game again (the seed is printed at the start)
  --no-color             plain text (colour is also off when the output is not a terminal, or NO_COLOR is set)
  --list-decks           show the available decks and exit
  --help                 this text";

    private static string? GetArg(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    public static string ResolveDeckPath(string decksDir, string nameOrPath)
    {
        var path = nameOrPath.Contains(Path.DirectorySeparatorChar) || nameOrPath.Contains('/') || nameOrPath.EndsWith(".json")
            ? nameOrPath
            : Path.Combine(decksDir, nameOrPath + ".json");
        if (File.Exists(path)) return path;

        var available = Directory.Exists(decksDir)
            ? string.Join(", ", Directory.GetFiles(decksDir, "*.json").Select(f => Path.GetFileNameWithoutExtension(f)).OrderBy(n => n))
            : "(no data/decks folder found)";
        throw new FileNotFoundException($"No deck found for \"{nameOrPath}\" (looked for {path}). Available decks: {available}");
    }

    private static List<(string Path, DeckList Deck)> LoadDecks(string decksDir) =>
        Directory.GetFiles(decksDir, "*.json").OrderBy(f => f).Select(f => (f, DeckList.LoadFromFile(f))).ToList();

    private static string DeckLine(DeckList d, string id) =>
        $"{id,-22} {d.DisplayName,-28} energy: {string.Join("/", d.EnergyTypes)}";

    /// <summary>Returns the process exit code.</summary>
    public static int Run(string[] args, string repoRoot, TextReader input, TextWriter output)
    {
        if (args.Contains("--help") || args.Contains("-h")) { output.WriteLine(Usage); return 0; }

        var decksDir = Path.Combine(repoRoot, "data", "decks");
        var decks = LoadDecks(decksDir);
        if (args.Contains("--list-decks"))
        {
            foreach (var (path, deck) in decks) output.WriteLine(DeckLine(deck, Path.GetFileNameWithoutExtension(path)));
            return 0;
        }

        var style = Style.Detect(args.Contains("--no-color"));
        long seed;
        if (GetArg(args, "--seed") is { } seedArg)
        {
            if (!long.TryParse(seedArg, out seed)) throw new ArgumentException($"--seed needs a whole number, got \"{seedArg}\".");
        }
        else seed = Random.Shared.NextInt64();

        var cardDB = CardDatabase.FromDirectory(Path.Combine(repoRoot, "data", "cards"));
        var ruleset = Ruleset.LoadFromFile(Path.Combine(repoRoot, "data", "rulesets", "pocket-v2.json"));

        output.WriteLine(style.Bold("Pocket Engine - you against the AI"));
        output.WriteLine($"Seed {seed}  (replay this exact game with --seed {seed}; type ? during the game for help)");

        DeckList humanDeck;
        try
        {
            if (GetArg(args, "--deck") is { } deckArg)
            {
                humanDeck = DeckList.LoadFromFile(ResolveDeckPath(decksDir, deckArg));
            }
            else
            {
                output.WriteLine();
                output.WriteLine("Choose your deck:");
                for (int i = 0; i < decks.Count; i++) output.WriteLine($"  {i + 1}) {DeckLine(decks[i].Deck, Path.GetFileNameWithoutExtension(decks[i].Path))}");
                int pick;
                while (true)
                {
                    output.Write("> ");
                    var line = input.ReadLine() ?? throw new InputClosedException();
                    if (int.TryParse(line.Trim(), out pick) && pick >= 1 && pick <= decks.Count) break;
                    output.WriteLine($"  Type a number from 1 to {decks.Count}.");
                }
                humanDeck = decks[pick - 1].Deck;
            }

            DeckList aiDeck;
            if (GetArg(args, "--opponent") is { } oppArg)
                aiDeck = DeckList.LoadFromFile(ResolveDeckPath(decksDir, oppArg));
            else
                aiDeck = decks[(int)((ulong)seed % (ulong)decks.Count)].Deck; // random, but the same for the same seed

            string me = GetArg(args, "--name") ?? "Player";
            string ai = "CPU";
            if (string.Equals(me, ai, StringComparison.OrdinalIgnoreCase)) ai = "CPU (AI)";

            output.WriteLine($"You play {humanDeck.DisplayName}; the AI plays {aiDeck.DisplayName}.");

            // Refuse a bad deck up front with every problem listed, instead of failing inside the game.
            var problems = SetupValidator.Validate(ruleset, cardDB, new List<PlayerSetup>
            {
                new(me, humanDeck.EnergyTypes, humanDeck.Resolve(cardDB)),
                new(ai, aiDeck.EnergyTypes, aiDeck.Resolve(cardDB)),
            }, DeckRules.Standard);
            if (problems.Count > 0)
            {
                output.WriteLine("These decks can't be played:");
                foreach (var p in problems) output.WriteLine($"  - {p.Message}");
                return 1;
            }

            for (int round = 0; ; round++)
            {
                var game = new HumanVsAiGame(cardDB, ruleset, humanDeck, aiDeck, me, ai, seed + round, input, output, style);
                game.Play();
                output.WriteLine();
                output.Write("Play again with the same decks? [y/N] ");
                var again = input.ReadLine();
                if (again == null || !again.Trim().StartsWith('y')) break;
                output.WriteLine($"New game (seed {seed + round + 1}).");
            }
            return 0;
        }
        catch (QuitException)
        {
            output.WriteLine("You conceded. Goodbye!");
            return 0;
        }
        catch (InputClosedException)
        {
            output.WriteLine();
            output.WriteLine("Input ended - leaving the game.");
            return 1;
        }
    }
}
