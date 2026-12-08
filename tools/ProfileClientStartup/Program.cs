using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using PocketEngine.App;
using PocketEngine.Engine;
using PocketEngine.Model;

if (args.Length != 2 || args[0] != "--output")
    throw new ArgumentException("Run from the repository root: --output <diagnostic.json>");
string root = Directory.GetCurrentDirectory();
if (!File.Exists(Path.Combine(root, "data/rulesets/pocket-v4.json")))
    throw new InvalidOperationException("Run from the repository root.");
var stages = new List<object>();
T Measure<T>(string name, Func<T> operation)
{
    long allocation = GC.GetTotalAllocatedBytes(precise: true);
    long start = Stopwatch.GetTimestamp();
    T value = operation();
    stages.Add(new { Stage = name, Milliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds,
        ProcessAllocatedBytes = GC.GetTotalAllocatedBytes(precise: true) - allocation });
    return value;
}

var cards = Measure("cards.read-parse-validate", () => CardDatabase.FromDirectory(Path.Combine(root, "data/cards")));
var rules = Measure("rules.read-parse-validate", () => Ruleset.LoadFromFile(Path.Combine(root, "data/rulesets/pocket-v4.json")));
var file = Measure("fixture.read-outer-json", () => LocalMatchFile.FromJson(File.ReadAllText(Path.Combine(root, "data/client-fixtures/01-card-energy.pocketmatch"))));
var recording = Measure("fixture.recording-json-first", file.ReadRecording);
var cardIdentity = Measure("cards.identity-first", () => cards.Identity);
var cachedCardIdentity = Measure("cards.identity-cached", () => cards.Identity);
if (cardIdentity != cachedCardIdentity) throw new InvalidOperationException("Cached card identity changed.");
var ruleIdentity = Measure("rules.identity-first", () => rules.Identity);
var repeatedRuleIdentity = Measure("rules.identity-repeat", () => rules.Identity);
if (ruleIdentity != repeatedRuleIdentity) throw new InvalidOperationException("Rules identity changed.");
var replay = Measure("replay.begin-after-identity", () => GameReplay.Begin(recording, rules, cards, recordActions: true));
Measure("replay.actions-and-final-hash", replay.Finish);
await using var session = Measure("app.restore-after-replay-warmup", () => LocalGameSession.Restore(rules, cards, file));
var progress = await session.AdvanceResultAsync();
if (!progress.Outcome.Succeeded || progress.Value?.WaitingPlayerId is not { } viewer)
    throw new InvalidDataException("Restored fixture has no human decision.");
var update = await session.ReadResultAsync(viewer);
if (!update.Outcome.Succeeded || update.Value?.View.Players.Values.Any(player => player.EnergyPreview == null) != false)
    throw new InvalidDataException("Restored fixture lost a public Energy preview.");
var report = new
{
    UTC = DateTimeOffset.UtcNow.ToString("o"), Runtime = RuntimeInformation.FrameworkDescription,
    OS = RuntimeInformation.OSDescription, Architecture = RuntimeInformation.ProcessArchitecture.ToString(),
    LogicalProcessors = Environment.ProcessorCount, Cards = cards.All().Count, RecordedActions = recording.Actions.Count,
    CardIdentity = cardIdentity, RulesIdentity = ruleIdentity, ReplayAndProductionRestoreVerified = true,
    BothPublicPreviewsPresent = true, Stages = stages,
    Scope = "Host-side diagnostic, not Android or Windows reference acceptance. Each stage runs in the order listed in one new process.",
    Limitations = new[] { "Identity and recording stages deliberately warm metadata before replay; do not sum these into a cold restore or compare warmed restore to native startup",
        "No Avalonia, packaged-resource, device, layout, artwork or live-input timing is included",
        "Allocated bytes are whole-process allocation deltas, not retained memory or the artwork ledger" },
};
string output = Path.GetFullPath(args[1]);
Directory.CreateDirectory(Path.GetDirectoryName(output)!);
await File.WriteAllTextAsync(output, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }) + "\n");
Console.WriteLine(output);
foreach (object stage in stages) Console.WriteLine(JsonSerializer.Serialize(stage));
