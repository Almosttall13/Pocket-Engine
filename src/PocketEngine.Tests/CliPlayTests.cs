using System.Text;
using System.Text.RegularExpressions;
using PocketEngine.Cli;
using static PocketEngine.Tests.TestRunner;

namespace PocketEngine.Tests;

/// <summary>
/// A person at the keyboard, as a script: reads the PROMPT the CLI just wrote and answers it - the opening placement, the turn menu, every kind of choice. The
/// answers are random (seeded) but always well-formed, with the occasional deliberate mistake and the always-available commands mixed in, so a whole interactive game
/// runs unattended. It plays badly on purpose: the point is to reach every screen and to prove the CLI never hands the engine something it refuses, never loops, and
/// never shows the person what the AI is holding.
/// </summary>
internal sealed class ScriptedPlayer : TextReader
{
    private readonly StringWriter _out;
    private readonly Random _rnd;
    private int _consumed;
    private int _reads;
    private int _basicsInHand;
    private string? _activeChoice;
    public Dictionary<string, int> PromptsSeen { get; } = new();
    private int _menus;

    /// <summary>
    /// True once the script has given up on a game that is not going anywhere. With the turn limit in the ruleset that should never happen (two decks that cannot hurt
    /// each other draw at the limit), so the tests assert it stays false; it is a backstop so a bug cannot hang the suite.
    /// </summary>
    public bool Conceding { get; private set; }

    public ScriptedPlayer(StringWriter output, int seed) { _out = output; _rnd = new Random(seed); }

    private static readonly Regex Numbered = new(@"^\s+(\d+)\) (.*?)\r?$", RegexOptions.Multiline); // \r?: the CLI writes CRLF on Windows, and "." would swallow the \r into the label

    public override string? ReadLine()
    {
        if (++_reads > 30000) throw new Exception("The scripted player was asked 30000 questions in one game: the CLI is looping.\n" + Tail());
        var all = _out.ToString();
        var fresh = all[_consumed..];
        _consumed = all.Length;
        var prompt = fresh[(fresh.LastIndexOf('\n') + 1)..];
        string Seen(string answer, string kind) { PromptsSeen[kind] = PromptsSeen.GetValueOrDefault(kind) + 1; return answer; }

        if (prompt.StartsWith("Choose your Active", StringComparison.Ordinal))
        {
            var basicsLine = fresh.Split('\n').Last(l => l.Contains("Basic Pokemon in your hand:", StringComparison.Ordinal));
            var hs = Regex.Matches(basicsLine, @"H(\d+) ").Select(m => m.Groups[1].Value).ToList();
            _basicsInHand = hs.Count;
            _activeChoice = hs[_rnd.Next(hs.Count)];
            _lastBasics = hs;
            return Seen("H" + _activeChoice, "active");
        }
        if (prompt.StartsWith("Bench up to", StringComparison.Ordinal))
        {
            var rest = _lastBasics.Where(h => h != _activeChoice).OrderBy(_ => _rnd.Next()).Take(_rnd.Next(0, 4));
            return Seen(string.Join(" ", rest.Select(h => "H" + h)), "bench");
        }
        if (prompt.StartsWith("> ", StringComparison.Ordinal)) return Seen(MenuAnswer(fresh), "menu");
        if (prompt.StartsWith("You can still attack", StringComparison.Ordinal)) return Seen(_rnd.Next(2) == 0 ? "y" : "n", "confirmEnd");
        if (prompt.StartsWith("Really quit", StringComparison.Ordinal)) return Seen(Conceding ? "y" : "n", "quit");
        if (prompt.StartsWith("Choose a type", StringComparison.Ordinal)) return Seen("1", "energyType");
        if (prompt.StartsWith("Choose an attack", StringComparison.Ordinal)) return Seen("1", "attack");
        if (prompt.StartsWith("Put them in order", StringComparison.Ordinal))
        {
            var count = Numbered.Matches(fresh).Count;
            return Seen(_rnd.Next(2) == 0 ? "" : string.Join(" ", Enumerable.Range(1, count).Reverse()), "order");
        }
        if (prompt.Contains("Which to discard?", StringComparison.Ordinal)) return Seen("", "retreatPayment");
        if (prompt.Contains("how many?", StringComparison.Ordinal))
        {
            var m = Regex.Match(prompt, @"\(0-(\d+), (\d+) left");
            return Seen(_rnd.Next(1, int.Parse(m.Groups[1].Value) + 1).ToString(), "distribute");
        }
        if (prompt.StartsWith("Choose ", StringComparison.Ordinal) && prompt.Contains("(numbers", StringComparison.Ordinal)) return Seen(SelectAnswer(prompt, fresh), "select");
        if (prompt.StartsWith("Play again", StringComparison.Ordinal)) return Seen("n", "again");
        if (prompt.Contains("Yes or no?", StringComparison.Ordinal)) return Seen(_rnd.Next(2) == 0 ? "y" : "n", "confirm"); // a triggered ability on offer (a Pokemon evolved by a card, a Bench entry)
        throw new Exception($"The scripted player does not know how to answer the prompt \"{prompt}\".\n" + Tail());
    }

    private List<string> _lastBasics = new();
    private List<(string N, string Label)> _menu = new();

    private string Tail() { var t = _out.ToString(); return t[Math.Max(0, t.Length - 1500)..]; }

    private string MenuAnswer(string fresh)
    {
        if (++_menus > 300) { Conceding = true; return "q"; }
        // The menu is printed once; after a command (board, hand...) only the prompt comes back, so remember the last menu.
        // "Your turn (" and not "Your turn": a card text in the hand view can say "Your turn ends." (Kiawe), which is no menu.
        int turnAt = fresh.LastIndexOf("Your turn (", StringComparison.Ordinal);
        if (turnAt >= 0) _menu = Numbered.Matches(fresh[turnAt..]).Select(m => (N: m.Groups[1].Value, Label: m.Groups[2].Value)).ToList();
        // Now and then: a command that must not cost a move, a nonsense answer, or a bad card reference.
        int dice = _rnd.Next(40);
        if (dice == 0) return "b";
        if (dice == 1) return "h";
        if (dice == 2) return "i A";
        if (dice == 3) return "i OB1";
        if (dice == 4) return "d";
        if (dice == 5) return "?";
        if (dice == 6) return "banana";
        if (dice == 7) return "999";
        if (dice == 8) return "i zz";

        var items = _menu;
        var attacks = items.Where(i => i.Label.StartsWith("Attack:", StringComparison.Ordinal)).ToList();
        var others = items.Where(i => i.Label != "End turn" && !i.Label.StartsWith("Attack:", StringComparison.Ordinal)).ToList();
        if (attacks.Count > 0 && _rnd.Next(10) < 6) return attacks[_rnd.Next(attacks.Count)].N;
        if (others.Count > 0 && _rnd.Next(10) < 8) return others[_rnd.Next(others.Count)].N;
        return items.FirstOrDefault(i => i.Label == "End turn").N ?? throw new Exception("No End turn in the menu the script last saw.\n" + Tail());
    }

    private string SelectAnswer(string prompt, string fresh)
    {
        int n = Numbered.Matches(fresh).Count;
        int min, max;
        var exactly = Regex.Match(prompt, @"exactly (\d+)");
        var range = Regex.Match(prompt, @"(\d+) to (\d+)");
        var atLeast = Regex.Match(prompt, @"at least (\d+)");
        if (exactly.Success) min = max = int.Parse(exactly.Groups[1].Value);
        else if (range.Success) { min = int.Parse(range.Groups[1].Value); max = int.Parse(range.Groups[2].Value); }
        else if (atLeast.Success) { min = int.Parse(atLeast.Groups[1].Value); max = n; }
        else { min = 0; max = n; }
        int k = _rnd.Next(min, max + 1);
        var pool = Enumerable.Range(1, n).OrderBy(_ => _rnd.Next()).ToList();
        var picks = new List<int>();
        for (int i = 0; i < k; i++) picks.Add(pool[i % pool.Count]); // wraps (repeats a number) only when the choice asks for more units than candidates
        return string.Join(" ", picks);
    }
}

public static class CliPlayTests
{
    /// <summary>One whole game, played by <see cref="ScriptedPlayer"/> through the real PlayCommand. Returns what the person saw.</summary>
    internal static (int ExitCode, string Transcript, Dictionary<string, int> Prompts) PlayScripted(string deck, string opponent, long seed, int scriptSeed)
    {
        var output = new StringWriter { NewLine = "\r\n" }; // CRLF on purpose: that is what Windows writes, and the script must read it (this failed on the Windows runner)
        var player = new ScriptedPlayer(output, scriptSeed);
        int code = PlayCommand.Run(new[] { "--deck", deck, "--opponent", opponent, "--seed", seed.ToString(), "--no-color" }, World.RepoRoot(), player, output);
        return (code, output.ToString(), player.PromptsSeen);
    }

    /// <summary>Adds a copy unless the deck is full or already has two of that name. (A helper method, not a local function next to the list: one SDK's UseCollectionInitializer analyzer crashes on that shape.)</summary>
    private static void TryAdd(List<Model.CardDefinition> deck, Model.CardDefinition card)
    {
        if (deck.Count < 20 && deck.Count(x => x.Name == card.Name) < 2) deck.Add(card);
    }

    /// <summary>A random legal deck from EVERY released card (every set, Stadiums, Tools, Fossils, Moltres ex, Ditto ...), written as a deck file; returns its path. A few Basics are guaranteed.</summary>
    private static string WriteRandomDeck(string dir, Random rnd, string id)
    {
        var db = TestData.Released;
        var all = db.All().ToList();
        var basics = all.Where(c => c.Pokemon?.Stage == Model.PokemonStage.Basic).ToList();
        var chosen = new List<Model.CardDefinition>();
        while (chosen.Count(c => c.Pokemon?.Stage == Model.PokemonStage.Basic) < 6) TryAdd(chosen, basics[rnd.Next(basics.Count)]);
        while (chosen.Count < 20) TryAdd(chosen, all[rnd.Next(all.Count)]);
        var types = chosen.Where(c => c.Pokemon != null).SelectMany(c => c.Pokemon!.Types).Where(t => t != "colorless").GroupBy(t => t)
            .OrderByDescending(g => g.Count()).Take(rnd.Next(1, 3)).Select(g => g.Key).ToList();
        if (types.Count == 0) types.Add("fire");
        return WriteDeck(Path.Combine(dir, id + ".json"), id, chosen, types);
    }

    private static string WriteDeck(string path, string id, IReadOnlyList<Model.CardDefinition> cards, IReadOnlyList<string> energyTypes)
    {
        var deck = new
        {
            deckId = id, displayName = id, energyTypes,
            cards = cards.GroupBy(c => c.Key).Select(g => new { set = g.First().SetId, id = g.First().Id, name = g.First().Name, count = g.Count() }).ToList(),
        };
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(deck));
        return path;
    }

    private static readonly string[] Decks = { "pikachu-ex", "mega-greninja-ex", "mega-mewtwo-x-ex", "mega-tyranitar-ex", "honey-gather", "rabbit-jumping" };

    public static void RegisterAll()
    {
        Test("cli play: scripted people finish whole games against the AI with every deck, and nothing the opponent holds is shown", () =>
        {
            var dump = Environment.GetEnvironmentVariable("POCKET_CLI_TRANSCRIPTS");
            var promptsSeen = new Dictionary<string, int>();
            int finished = 0;
            for (int i = 0; i < 40; i++)
            {
                string mine = Decks[i % Decks.Length], theirs = Decks[(i / Decks.Length + i + 1) % Decks.Length];
                var (code, text, prompts) = PlayScripted(mine, theirs, 1000 + i, i);
                if (dump != null) { Directory.CreateDirectory(dump); File.WriteAllText(Path.Combine(dump, $"game-{i:D2}-{mine}-vs-{theirs}.txt"), text); }
                Assert.Equal(0, code, $"game {i} ({mine} vs {theirs}) exit code\n{text[Math.Max(0, text.Length - 1500)..]}");
                Assert.True(Regex.IsMatch(text, @"\*\*\* GAME OVER: (CPU|Player) wins|a draw"), $"game {i} did not finish\n{text[Math.Max(0, text.Length - 1500)..]}");
                Assert.True(text.Contains("Final score:"), $"game {i} printed no result");
                finished++;
                foreach (var (k, v) in prompts) promptsSeen[k] = promptsSeen.GetValueOrDefault(k) + v;

                // Hidden information: the opponent's draws and searches are never named, nor its opening board before the reveal.
                var leaks = Regex.Matches(text, @"^CPU draws (?!a card\.).*$|^  -> CPU finds (?!\d+ card|nothing).*$|^CPU places .*$", RegexOptions.Multiline);
                Assert.Equal(0, leaks.Count, $"game {i} showed what the opponent holds: {(leaks.Count > 0 ? leaks[0].Value : "")}");
            }
            Assert.Equal(40, finished);
            foreach (var kind in new[] { "active", "menu" }) Assert.True(promptsSeen.GetValueOrDefault(kind) > 0, $"the script never saw a '{kind}' prompt");
        });

        Test("cli play: scripted games with random decks drawn from every released card, and the choice screens they reach", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "pe-cli-decks-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var dump = Environment.GetEnvironmentVariable("POCKET_CLI_TRANSCRIPTS");
            var rnd = new Random(2024);
            var promptsSeen = new Dictionary<string, int>();
            try
            {
                for (int i = 0; i < 60; i++)
                {
                    var mine = WriteRandomDeck(dir, rnd, $"rand-{i}-a");
                    var theirs = WriteRandomDeck(dir, rnd, $"rand-{i}-b");
                    if (Environment.GetEnvironmentVariable("POCKET_CLI_ONLY") is { } only && only != i.ToString()) continue;
                    var output = new StringWriter { NewLine = "\r\n" }; // CRLF on purpose: that is what Windows writes, and the script must read it (this failed on the Windows runner)
                    var player = new ScriptedPlayer(output, 500 + i);
                    // A game that does not end in 60 seconds is a hang: say where it was instead of waiting for ever.
                    var run = Task.Run(() => PlayCommand.Run(new[] { "--deck", mine, "--opponent", theirs, "--seed", (9000 + i).ToString(), "--no-color" }, World.RepoRoot(), player, output));
                    if (!run.Wait(TimeSpan.FromSeconds(60))) { var t = output.ToString(); throw new Exception($"random game {i} hung ({t.Length} chars of output so far). Tail:\n{t[Math.Max(0, t.Length - 2500)..]}"); }
                    int code = run.Result;
                    var text = output.ToString();
                    if (dump != null) { Directory.CreateDirectory(dump); File.WriteAllText(Path.Combine(dump, $"random-{i:D2}.txt"), text); }
                    Assert.Equal(0, code, $"random game {i} exit code\n{text[Math.Max(0, text.Length - 1500)..]}");
                    Assert.True(Regex.IsMatch(text, @"GAME OVER") && !player.Conceding, $"random game {i} did not finish by the rules (the turn limit ends a stalemate)\n{text[Math.Max(0, text.Length - 1500)..]}");
                    Assert.Equal(0, Regex.Matches(text, @"^CPU draws (?!a card\.).*$|^  -> CPU finds (?!\d+ card|nothing).*$|^CPU places .*$", RegexOptions.Multiline).Count, $"random game {i} showed what the opponent holds");
                    foreach (var (k, v) in player.PromptsSeen) promptsSeen[k] = promptsSeen.GetValueOrDefault(k) + v;
                }
            }
            finally { Directory.Delete(dir, true); }
            Console.WriteLine("# cli random-deck prompts seen: " + string.Join(", ", promptsSeen.OrderBy(p => p.Key).Select(p => $"{p.Key}={p.Value}")));
        });

        Test("cli play: fixed decks reach and answer select, distribute, and attack choices", () =>
        {
            string path = Path.Combine(Path.GetTempPath(), $"pe-cli-choice-{Guid.NewGuid():N}.json");
            try
            {
                // Moltres ex has Fire Bench targets for Inferno Dance. Ditto and Mew ex can copy attacks.
                // A fixed mirror match keeps the required prompts independent of the released pool size.
                var keys = new[] { "A1:A1-047", "A1:A1-044", "A1:A1-033", "A1:A1-037", "A1:A1-042",
                    "A1:A1-039", "A1:A1-048", "A1:A1-051", "A1:A1-205", "A1a:A1a-032" };
                var cards = keys.SelectMany(key => Enumerable.Repeat(TestData.Released.Get(key), 2)).ToArray();
                WriteDeck(path, "cli-choice-fixture", cards, ["fire"]);
                var (code, text, prompts) = PlayScripted(path, path, seed: 12, scriptSeed: 12);
                string tail = text[Math.Max(0, text.Length - 1500)..];
                Assert.Equal(0, code, $"choice fixture exit code\n{tail}");
                Assert.True(text.Contains("GAME OVER", StringComparison.Ordinal), $"choice fixture did not finish\n{tail}");
                foreach (var kind in new[] { "select", "distribute", "attack" })
                    Assert.True(prompts.GetValueOrDefault(kind) > 0, $"choice fixture did not reach a '{kind}' prompt\n{tail}");
            }
            finally { File.Delete(path); }
        });

        Test("cli play: the same seed and the same answers give the identical game", () =>
        {
            var a = PlayScripted("pikachu-ex", "mega-greninja-ex", 77, 5);
            var b = PlayScripted("pikachu-ex", "mega-greninja-ex", 77, 5);
            Assert.Equal(a.Transcript, b.Transcript, "two runs with one seed differ");
        });

        Test("cli play: the player can concede, and an ended input stream leaves cleanly", () =>
        {
            var quit = new StringWriter();
            int code = PlayCommand.Run(new[] { "--deck", "pikachu-ex", "--opponent", "pikachu-ex", "--seed", "3", "--no-color" }, World.RepoRoot(),
                new StringReader("H1\n\nquit\ny\n"), quit);
            Assert.Equal(0, code, "conceding should exit 0");
            Assert.True(quit.ToString().Contains("You conceded"), "no concession message");

            var eof = new StringWriter();
            int eofCode = PlayCommand.Run(new[] { "--deck", "pikachu-ex", "--opponent", "pikachu-ex", "--seed", "3", "--no-color" }, World.RepoRoot(), new StringReader("H1\n"), eof);
            Assert.Equal(1, eofCode, "running out of input should exit 1");
            Assert.True(eof.ToString().Contains("Input ended"), "no input-ended message");
        });

        Test("cli play: a bad deck name is reported with the decks that exist", () =>
        {
            string? message = null;
            try { PlayCommand.Run(new[] { "--deck", "no-such-deck" }, World.RepoRoot(), new StringReader(""), new StringWriter()); }
            catch (FileNotFoundException ex) { message = ex.Message; }
            Assert.True(message != null && message.Contains("pikachu-ex"), "the error should name the decks that exist");
        });
    }
}
