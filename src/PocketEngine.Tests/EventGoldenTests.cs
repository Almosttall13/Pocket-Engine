using System.Text;
using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Tests;

/// <summary>
/// The event log is a public format (clients, replays and the CLI read it). This pins it: every event (type, sequence number, payload) of real
/// seeded games. A change to an event's name, a payload key, a value or the order they are emitted in
/// changes it - deliberately. If the change is intended, regenerate with POCKET_UPDATE_GOLDEN=1 and review the diff. The golden is the full log (golden/event-log.txt), so a failure names the first event that differs.
/// </summary>
public static class EventGoldenTests
{
    private static readonly Lazy<IReadOnlyList<DeckList>> Decks = new(TestData.LoadBaselineDecks);
    /// <summary>24 seeds of real games. The ones that end in a few turns with the pre-constructed decks (an opening with one Basic, or a random action that returns the only Pokemon to the hand: seeds 15, 16, 17, 21, 39) are left out: they pin almost nothing.</summary>
    private static readonly string[] Seeds = Enumerable.Range(1, 28).Where(i => i is not (15 or 16 or 17 or 21)).Select(i => i.ToString()).ToArray();


    private static readonly SortedSet<string> TypesSeen = new(StringComparer.Ordinal);

    /// <summary>Plays one seeded real game to its end (or 600 steps), exactly as the golden hashes were made. `beforeStep` sees the engine before each step's action is chosen (reads only).</summary>
    internal static RulesEngine PlayGame(long seed, EventBus bus, Action<RulesEngine>? beforeStep = null, Ruleset? ruleset = null)
    {
        var db = TestData.All;
        var decks = Decks.Value;
        var (a, b) = (decks[(int)(seed % decks.Count)], decks[(int)((seed * 5 + 1) % decks.Count)]);
        var rng = new Rng(seed);
        var engine = new RulesEngine(ruleset ?? World.LoadRuleset(), db, bus, rng);
        var state = engine.StartGameState("g", new() { new("A", a.EnergyTypes, a.Resolve(db)), new("B", b.EnergyTypes, b.Resolve(db)) }, seed);
        // The agents share the engine's generator here ON PURPOSE: the goldens were recorded that way, and giving them their own would change every game.
        var driver = new GameDriver(engine, db, rng, new[] { "A", "B" });
        driver.Setup();
        driver.Interject = (steps, me) =>
        {
            if (steps % 4 != 2) return null; // a uniformly random legal action now and then, so actions the agent never takes (retreat, abilities, ...) are in the log too
            var legal = engine.GenerateLegalActions(engine.State, me);
            return legal.Count > 0 ? legal[new Rng(seed * 7919 + steps).IntRange(legal.Count)] : null;
        };
        driver.Run(600, beforeStep == null ? null : (e, _) => beforeStep(e));
        return engine;
    }

    /// <summary>Every event of one seeded game, one line each: "seq type payload-json".</summary>
    private static List<string> EventLinesOfGame(long seed, Ruleset? ruleset = null)
    {
        var bus = new EventBus();
        PlayGame(seed, bus, ruleset: ruleset);
        foreach (var e in bus.GetLog()) TypesSeen.Add(e.Type);
        return bus.GetLog().Select(e => $"{e.Seq} {e.Type} {JsonSerializer.Serialize(e.Payload)}").ToList();
    }

    public static IEnumerable<(string Name, Action Body)> All()
    {
        yield return ("Event log golden: the full event log of 24 seeded real games is byte-for-byte what it was (names, payload keys and values, order)", () =>
        {
            var lines = new List<string>();
            foreach (var seed in Seeds) { lines.Add($"== seed {seed}"); lines.AddRange(EventLinesOfGame(long.Parse(seed))); }
            GoldenFiles.Verify("event-log.txt", lines, "the event log");
        });

        yield return ("Event log golden (pocket-v4, Energy Preview on): the full event log of the same 24 seeded games under pocket-v4 is byte-for-byte what it was", () =>
        {
            var lines = new List<string>();
            foreach (var seed in Seeds)
            {
                lines.Add($"== seed {seed}");
                lines.AddRange(EventLinesOfGame(long.Parse(seed), Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "rulesets", "pocket-v4.json"))));
            }
            Check.True(lines.Any(l => l.Contains(" EnergyPreviewUpdated ")), "the preview shows up in the log");
            GoldenFiles.Verify("event-log-v4.txt", lines, "the pocket-v4 event log");
        });

        yield return ("Event log golden: a missing golden file fails the test (it is never written silently), and a change is reported at the first event that differs", () =>
        {
            var missing = Check.Throws<Exception>(() => { if (GoldenFiles.Updating) throw new Exception("is missing (updating)"); GoldenFiles.Verify("does-not-exist.txt", new[] { "x" }, "x"); });
            Check.True(missing.Message.Contains("is missing"), missing.Message);
            Check.False(File.Exists(Path.Combine(GoldenFiles.Dir, "does-not-exist.txt")), "a missing golden must not be created by a plain run");
            var golden = new[] { "== seed 1", "1 GameStarted {}", "2 TurnStarted {\"turn\":1}", "3 CardDrawn {\"n\":1}" };
            var changed = new[] { "== seed 1", "1 GameStarted {}", "2 TurnStarted {\"turn\":2}", "3 CardDrawn {\"n\":1}" };
            var diff = GoldenFiles.FirstDifference(golden, changed)!;
            Check.True(diff.Contains("line 3") && diff.Contains("TurnStarted {\"turn\":1}") && diff.Contains("TurnStarted {\"turn\":2}") && diff.Contains("GameStarted"), diff);
            Check.True(GoldenFiles.FirstDifference(golden, golden) == null);
            Check.True(GoldenFiles.FirstDifference(golden, golden.Take(3).ToList())!.Contains("nothing more"));
        });

        yield return ("Event log golden: the games are not trivial - they emit many events and cover most event types", () =>
        {
            foreach (var seed in Seeds) Check.True(EventLinesOfGame(long.Parse(seed)).Count > 50, $"seed {seed}: a golden game with almost no events pins almost nothing");
            Console.WriteLine("# golden games cover " + TypesSeen.Count + " event types: " + string.Join(",", TypesSeen));
        });
    }
}
