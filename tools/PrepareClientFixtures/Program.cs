using System.Security.Cryptography;
using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.App;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

var root = Directory.GetCurrentDirectory();
if (!File.Exists(Path.Combine(root, "data/rulesets/pocket-v4.json")))
    throw new InvalidOperationException("Run from the repository root.");
var cards = CardDatabase.FromDirectory(Path.Combine(root, "data/cards"));
var rules = Ruleset.LoadFromFile(Path.Combine(root, "data/rulesets/pocket-v4.json"));
if (!rules.Turn.EnergyPreview) throw new InvalidOperationException("Fixtures require Energy Preview.");
var decks = new[] { "honey-gather", "mega-greninja-ex" }
    .Select(id => DeckList.LoadFromFile(Path.Combine(root, "data/decks/" + id + ".json"))).ToArray();
var directory = Path.Combine(root, "data/client-fixtures");
Directory.CreateDirectory(directory);
var prepared = new Dictionary<string, object>();
for (long seed = 1; seed <= 64 && prepared.Count < 3; seed++)
{
    var engine = new RulesEngine(rules, cards, new EventBus(), new Rng(seed)) { RecordActions = true };
    engine.StartGame("avalonia-fixture-" + seed,
        [new("Player 1", decks[0].EnergyTypes, decks[0].Resolve(cards)), new("Player 2", decks[1].EnergyTypes, decks[1].Resolve(cards))], seed);
    var driver = new GameDriver(engine, cards, GameDriver.AgentRng(seed));
    driver.Setup();
    for (int step = 0; step < 300 && prepared.Count < 3; step++)
    {
        var view = engine.ViewFor("Player 1");
        if (view.Status != GameStatus.InProgress) break;
        string actor = view.PendingChoice?.PlayerId ?? view.ActivePlayerId!;
        var legal = engine.GenerateLegalActions(actor);
        if (actor == "Player 1")
        {
            if (view.PendingChoice == null && legal.Any(action => action is AttachEnergyAction)) await Save("01-card-energy");
            if (view.PendingChoice == null && legal.Any(action => action is AttackAction)) await Save("02-attack");
            if (view.PendingChoice is { } choice && choice.Options?.Count > 1) await Save("03-choice");
        }
        if (!driver.Step(step)) break;

        async Task Save(string name)
        {
            if (prepared.ContainsKey(name)) return;
            var file = new LocalMatchFile(LocalMatchFile.CurrentVersion, [SeatController.Human, SeatController.Heuristic], null, engine.ExportRecording().ToJson());
            string path = Path.Combine(directory, name + ".pocketmatch");
            await file.WriteAsync(path);
            var read = await LocalMatchFile.ReadAsync(path);
            var replay = GameReplay.Begin(read.ReadRecording(), rules, cards).Finish();
            if (replay.ViewFor("Player 1").Players.Values.Any(player => player.EnergyPreview == null))
                throw new InvalidOperationException("Both public previews must survive replay: " + name);
            await using var restored = LocalGameSession.Restore(rules, cards, read);
            var progress = await restored.AdvanceResultAsync();
            var update = await restored.ReadResultAsync("Player 1");
            if (!progress.Outcome.Succeeded || progress.Value?.WaitingPlayerId != "Player 1"
                || !update.Outcome.Succeeded || update.Value?.Decision == null)
                throw new InvalidOperationException("Fixture did not restore at the human decision: " + name);
            if (update.Value.View.Players.Values.Any(player => player.EnergyPreview == null))
                throw new InvalidOperationException("Restored fixture lost a public preview: " + name);
            var actions = update.Value.Decision.Request.Legal;
            bool expected = name switch
            {
                "01-card-energy" => actions.Any(action => action is AttachEnergyAction),
                "02-attack" => actions.Any(action => action is AttackAction),
                _ => update.Value.View.PendingChoice is { } pending && pending.Options?.Count > 1,
            };
            if (!expected) throw new InvalidOperationException("Fixture action unavailable after production restore: " + name);
            prepared[name] = new
            {
                File = name + ".pocketmatch", SHA256 = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(path))).ToLowerInvariant(),
                Seed = seed, Step = step, Turn = view.TurnNumber, Human = actor,
                Choice = view.PendingChoice?.Kind.ToString(), Ruleset = rules.RulesetId,
                BothPublicPreviewsPresent = true, ReplayAndProductionRestoreVerified = true,
            };
        }
    }
}
if (prepared.Count != 3) throw new InvalidOperationException("Could not prepare all three real-match tasks.");
await File.WriteAllTextAsync(Path.Combine(directory, "manifest.json"), JsonSerializer.Serialize(prepared, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine("Prepared three pocket-v4 fixtures: replay, production restore, intended human decisions and both public Energy previews verified.");
