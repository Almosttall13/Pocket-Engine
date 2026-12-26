using System.Security.Cryptography;
using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.App;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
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
await PrepareNewMatch();
await PrepareYesNo();
await PrepareBoardPick();
// The kinds of question no match above asks (Milestone 6 G0), each from a released card in a deck that holds two of it.
var fire = DeckWith("charizard-ex-moltres-ex", ("Potion", "A3:A3-145"), ("Sabrina", "A3:A3-145"), ("Growlithe", "A1:A1-205"), ("Arcanine ex", "A1:A1-205"));
var fighting = DeckWith("lycanroc-ex", ("Rika", "A4:A4-161"));
await PrepareQuestion("06-attack-choice", fire, choice => choice.Kind == ChoiceKind.Attack && choice.Options?.Count >= 2);                        // Ditto: Copy Anything
await PrepareQuestion("07-mode", fire, choice => choice.Kind == ChoiceKind.Mode);                                                                // Rotom Dex: shuffle or not
await PrepareQuestion("08-energy-division", fire, choice => choice is { Kind: ChoiceKind.Distribute, MaxCount: >= 2, Candidates.Count: >= 2 });  // Moltres ex: Inferno Dance
await PrepareQuestion("09-ordering", fighting, choice => choice.Kind == ChoiceKind.Order && choice.Options?.Count >= 3);                         // Hiker: the top of the deck
await PrepareReveal();
var darkness = DeckWith("grimsley");
await PrepareQuestion("11-ability-coins", darkness, choice => choice is { Kind: ChoiceKind.Confirm, AbilityOffer: not null });                     // Gholdengo: Luxury Coin
await PrepareRetreat();
await PrepareTableContract();
await File.WriteAllTextAsync(Path.Combine(directory, "manifest.json"), JsonSerializer.Serialize(prepared, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"Prepared {prepared.Count} pocket-v4 fixtures: replay, production restore, intended human decisions and both public Energy previews verified.");


// A new match at its setup: the decks are shuffled and the opening hands dealt, and nothing else has happened, so the human places
// their own opening Active and Bench from whatever Basics they drew (the client's opening surface). Saved before any placement.
async Task PrepareNewMatch()
{
    const string name = "00-new-match";
    for (long seed = 1; seed <= 64; seed++)
    {
        var engine = new RulesEngine(rules, cards, new EventBus(), new Rng(seed)) { RecordActions = true };
        engine.StartGame("avalonia-new-match-" + seed,
            [new("Player 1", decks[0].EnergyTypes, decks[0].Resolve(cards)), new("Player 2", decks[1].EnergyTypes, decks[1].Resolve(cards))], seed);
        var file = new LocalMatchFile(LocalMatchFile.CurrentVersion, [SeatController.Human, SeatController.Heuristic], null, engine.ExportRecording().ToJson());
        await using (var probe = LocalGameSession.Restore(rules, cards, file))
        {
            var progress = await probe.AdvanceResultAsync();
            var update = await probe.ReadResultAsync("Player 1");
            // A real choice: at least three Basics in the opening hand, so the Active and the Bench are both the player's to pick.
            if (!progress.Outcome.Succeeded || progress.Value?.WaitingPlayerId != "Player 1" || !update.Outcome.Succeeded
                || update.Value?.Decision?.Opening is not { Candidates.Count: >= 3 }) continue;
        }
        string path = Path.Combine(directory, name + ".pocketmatch");
        await file.WriteAsync(path);
        await using var restored = LocalGameSession.Restore(rules, cards, await LocalMatchFile.ReadAsync(path));
        var restoredProgress = await restored.AdvanceResultAsync();
        var restoredUpdate = await restored.ReadResultAsync("Player 1");
        if (!restoredProgress.Outcome.Succeeded || restoredProgress.Value?.WaitingPlayerId != "Player 1" || restoredUpdate.Value?.Decision?.Opening == null)
            throw new InvalidOperationException("New match fixture did not restore at the human's opening placement.");
        prepared[name] = new
        {
            File = name + ".pocketmatch", SHA256 = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(path))).ToLowerInvariant(),
            Seed = seed, Step = 0, Turn = 0, Human = "Player 1", Choice = "Opening", Ruleset = rules.RulesetId,
            BothPublicPreviewsPresent = false, ReplayAndProductionRestoreVerified = true,
        };
        return;
    }
    throw new InvalidOperationException("Could not deal Player 1 an opening hand with three Basics.");
}


// A yes/no prompt (choice kind "confirm"): Player 1 plays the Mega Greninja ex deck, whose Frogadier offers its Sudden Duplication
// ability when it evolves. The match is saved at that offer, so the client's Confirm treatment (G1) can be tried on a device.
async Task PrepareYesNo()
{
    const string name = "04-yes-no";
    for (long seed = 1; seed <= 64; seed++)
    {
        var engine = new RulesEngine(rules, cards, new EventBus(), new Rng(seed)) { RecordActions = true };
        engine.StartGame("avalonia-yes-no-" + seed,
            [new("Player 1", decks[1].EnergyTypes, decks[1].Resolve(cards)), new("Player 2", decks[0].EnergyTypes, decks[0].Resolve(cards))], seed);
        var driver = new GameDriver(engine, cards, GameDriver.AgentRng(seed));
        driver.Setup();
        for (int step = 0; step < 300; step++)
        {
            var view = engine.ViewFor("Player 1");
            if (view.Status != GameStatus.InProgress) break;
            if (view.PendingChoice is { Kind: ChoiceKind.Confirm, PlayerId: "Player 1" } confirm)
            {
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
                if (!progress.Outcome.Succeeded || progress.Value?.WaitingPlayerId != "Player 1" || !update.Outcome.Succeeded
                    || update.Value?.View.PendingChoice is not { Kind: ChoiceKind.Confirm } restoredChoice
                    || restoredChoice.Options?.OrderBy(o => o, StringComparer.Ordinal).SequenceEqual([RulesEngine.ConfirmNo, RulesEngine.ConfirmYes]) != true)
                    throw new InvalidOperationException("Yes/No fixture did not restore at the human's yes/no question.");
                prepared[name] = new
                {
                    File = name + ".pocketmatch", SHA256 = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(path))).ToLowerInvariant(),
                    Seed = seed, Step = step, Turn = view.TurnNumber, Human = "Player 1",
                    Choice = confirm.Kind.ToString(), Ruleset = rules.RulesetId,
                    BothPublicPreviewsPresent = true, ReplayAndProductionRestoreVerified = true,
                };
                return;
            }
            if (!driver.Step(step)) break;
        }
    }
    throw new InvalidOperationException("Could not record a yes/no question for Player 1.");
}


// A board pick: the engine asks Player 1 for one Pokémon in play (a select of one-unit Pokémon candidates, such as "Choose 1 of your
// Grass Pokémon in play" or a new Active), with at least two to choose from. The client draws it on the board, where a tap answers it.
async Task PrepareBoardPick()
{
    const string name = "05-board-pick";
    for (long seed = 1; seed <= 64; seed++)
    {
        var engine = new RulesEngine(rules, cards, new EventBus(), new Rng(seed)) { RecordActions = true };
        engine.StartGame("avalonia-board-pick-" + seed,
            [new("Player 1", decks[0].EnergyTypes, decks[0].Resolve(cards)), new("Player 2", decks[1].EnergyTypes, decks[1].Resolve(cards))], seed);
        var driver = new GameDriver(engine, cards, GameDriver.AgentRng(seed));
        driver.Setup();
        for (int step = 0; step < 300; step++)
        {
            var view = engine.ViewFor("Player 1");
            if (view.Status != GameStatus.InProgress) break;
            if (view.PendingChoice is { Kind: ChoiceKind.Select, PlayerId: "Player 1", MinCount: 1, MaxCount: 1 } pick && OnBoard(view, pick))
            {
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
                if (!progress.Outcome.Succeeded || progress.Value?.WaitingPlayerId != "Player 1" || !update.Outcome.Succeeded
                    || update.Value?.View.PendingChoice is not { Kind: ChoiceKind.Select } restoredPick || !OnBoard(update.Value.View, restoredPick))
                    throw new InvalidOperationException("Board pick fixture did not restore at the human's board pick.");
                prepared[name] = new
                {
                    File = name + ".pocketmatch", SHA256 = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(path))).ToLowerInvariant(),
                    Seed = seed, Step = step, Turn = view.TurnNumber, Human = "Player 1",
                    Choice = pick.Kind.ToString(), Ruleset = rules.RulesetId,
                    BothPublicPreviewsPresent = true, ReplayAndProductionRestoreVerified = true,
                };
                return;
            }
            if (!driver.Step(step)) break;
        }
    }
    throw new InvalidOperationException("Could not record a board pick for Player 1.");

    // Every candidate is a Pokémon in play, taken once, and there are at least two.
    static bool OnBoard(GameView view, PendingChoiceView choice)
    {
        var board = view.Players.Values.SelectMany(p => p.Bench.Prepend(p.Active)).OfType<CardView>().Select(c => c.InstanceId).ToHashSet(StringComparer.Ordinal);
        return choice.Candidates is { Count: >= 2 } candidates
            && candidates.All(c => c.Count == 1 && CandidateIds.TryPokemon(c.Id, out var id) && board.Contains(id));
    }
}


// A packaged deck with some of its cards changed for others: every copy of the named card becomes the card with that key.
(List<string> Energy, List<DeckListEntry> Cards) DeckWith(string deckId, params (string Name, string Key)[] changes)
{
    var deck = DeckList.LoadFromFile(Path.Combine(root, "data/decks/" + deckId + ".json"));
    var entries = deck.Resolve(cards);
    foreach (var (name, key) in changes)
    {
        int at = entries.FindIndex(e => cards.Get(e.Key).Name == name);
        if (at < 0) throw new InvalidOperationException($"Deck {deckId} has no {name} to change.");
        entries[at] = new DeckListEntry(key, entries[at].Count);
    }
    return (deck.EnergyTypes, [.. entries.GroupBy(e => e.Key).Select(g => new DeckListEntry(g.Key, g.Sum(e => e.Count)))]);
}


// One kind of question: Player 1 plays the deck until the engine asks them a question that fits, and the match is saved there.
async Task PrepareQuestion(string name, (List<string> Energy, List<DeckListEntry> Cards) deck, Func<PendingChoiceView, bool> fits)
{
    for (long seed = 1; seed <= 64; seed++)
    {
        var engine = new RulesEngine(rules, cards, new EventBus(), new Rng(seed)) { RecordActions = true };
        engine.StartGame("avalonia-" + name + "-" + seed,
            [new("Player 1", deck.Energy, deck.Cards), new("Player 2", decks[1].EnergyTypes, decks[1].Resolve(cards))], seed);
        var driver = new GameDriver(engine, cards, GameDriver.AgentRng(seed));
        driver.Setup();
        for (int step = 0; step < 300; step++)
        {
            var view = engine.ViewFor("Player 1");
            if (view.Status != GameStatus.InProgress) break;
            if (view.PendingChoice is { PlayerId: "Player 1" } choice && fits(choice))
            {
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
                if (!progress.Outcome.Succeeded || progress.Value?.WaitingPlayerId != "Player 1" || !update.Outcome.Succeeded
                    || update.Value?.View.PendingChoice is not { } again || !fits(again))
                    throw new InvalidOperationException("Fixture did not restore at the human's question: " + name);
                prepared[name] = new
                {
                    File = name + ".pocketmatch", SHA256 = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(path))).ToLowerInvariant(),
                    Seed = seed, Step = step, Turn = view.TurnNumber, Human = "Player 1",
                    Choice = choice.Kind.ToString(), Ruleset = rules.RulesetId,
                    BothPublicPreviewsPresent = true, ReplayAndProductionRestoreVerified = true,
                };
                return;
            }
            if (!driver.Step(step)) break;
        }
    }
    throw new InvalidOperationException("Could not record a question for Player 1: " + name);
}


// Cards to show (Milestone 6 G2): Player 1's turn with Hand Scope in hand, which shows them the opponent's hand. Both discard piles
// hold a card, so the piles can be opened too.
async Task PrepareReveal()
{
    const string name = "10-revealed-cards", handScope = "P-A:P-A-003";
    var deck = DeckWith("charizard-ex-moltres-ex", ("Potion", handScope), ("Sabrina", handScope));
    for (long seed = 1; seed <= 64; seed++)
    {
        var engine = new RulesEngine(rules, cards, new EventBus(), new Rng(seed)) { RecordActions = true };
        engine.StartGame("avalonia-" + name + "-" + seed,
            [new("Player 1", deck.Energy, deck.Cards), new("Player 2", decks[1].EnergyTypes, decks[1].Resolve(cards))], seed);
        var driver = new GameDriver(engine, cards, GameDriver.AgentRng(seed));
        driver.Setup();
        for (int step = 0; step < 300; step++)
        {
            var view = engine.ViewFor("Player 1");
            if (view.Status != GameStatus.InProgress) break;
            if (Fits(view, engine.GenerateLegalActions("Player 1")))
            {
                var file = new LocalMatchFile(LocalMatchFile.CurrentVersion, [SeatController.Human, SeatController.Heuristic], null, engine.ExportRecording().ToJson());
                string path = Path.Combine(directory, name + ".pocketmatch");
                await file.WriteAsync(path);
                await using var restored = LocalGameSession.Restore(rules, cards, await LocalMatchFile.ReadAsync(path));
                var progress = await restored.AdvanceResultAsync();
                var update = await restored.ReadResultAsync("Player 1");
                if (!progress.Outcome.Succeeded || progress.Value?.WaitingPlayerId != "Player 1" || !update.Outcome.Succeeded
                    || update.Value is not { Decision: { } decision } now || !Fits(now.View, decision.Request.Legal))
                    throw new InvalidOperationException("Fixture did not restore with Hand Scope to play: " + name);
                if (now.View.Players.Values.Any(player => player.EnergyPreview == null))
                    throw new InvalidOperationException("Restored fixture lost a public preview: " + name);
                prepared[name] = new
                {
                    File = name + ".pocketmatch", SHA256 = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(path))).ToLowerInvariant(),
                    Seed = seed, Step = step, Turn = view.TurnNumber, Human = "Player 1",
                    Choice = (string?)null, Ruleset = rules.RulesetId,
                    BothPublicPreviewsPresent = true, ReplayAndProductionRestoreVerified = true,
                };
                return;
            }
            if (!driver.Step(step)) break;
        }
    }
    throw new InvalidOperationException("Could not record a turn with Hand Scope to play.");

    static bool Fits(GameView view, IReadOnlyList<PlayerAction> legal) => view is { PendingChoice: null, ActivePlayerId: "Player 1" }
        && view.Players["Player 1"].Hand is { } hand && legal.OfType<PlayTrainerAction>().Any(play => hand.Any(c => c.InstanceId == play.HandCardInstanceId && c.DefinitionKey == handScope))
        && view.Players["Player 2"].HandCount >= 3 && view.Players.Values.All(p => p.Discard.Count > 0);
}


// A retreat with more than one place to go and more than one way to pay (Milestone 8 B1): Player 1's Active has Energy of two types and at
// least two Benched Pokémon can take its place, so the client asks both questions on the board.
async Task PrepareRetreat()
{
    const string name = "12-retreat-payments";
    foreach (string deckId in new[] { "dragapult", "giratina-ex", "hariyama-hala" })
        for (long seed = 1; seed <= 64; seed++)
        {
            var deck = DeckWith(deckId);
            var engine = new RulesEngine(rules, cards, new EventBus(), new Rng(seed)) { RecordActions = true };
            engine.StartGame("avalonia-" + name + "-" + seed,
                [new("Player 1", deck.Energy, deck.Cards), new("Player 2", decks[1].EnergyTypes, decks[1].Resolve(cards))], seed);
            var driver = new GameDriver(engine, cards, GameDriver.AgentRng(seed));
            driver.Setup();
            for (int step = 0; step < 300; step++)
            {
                var view = engine.ViewFor("Player 1");
                if (view.Status != GameStatus.InProgress) break;
                if (view is { PendingChoice: null, ActivePlayerId: "Player 1" } && engine.RetreatPayments("Player 1").Count >= 2 && Fits(engine.GenerateLegalActions("Player 1"), ways: 1))
                {
                    var file = new LocalMatchFile(LocalMatchFile.CurrentVersion, [SeatController.Human, SeatController.Heuristic], null, engine.ExportRecording().ToJson());
                    string path = Path.Combine(directory, name + ".pocketmatch");
                    await file.WriteAsync(path);
                    await using var restored = LocalGameSession.Restore(rules, cards, await LocalMatchFile.ReadAsync(path));
                    var progress = await restored.AdvanceResultAsync();
                    var update = await restored.ReadResultAsync("Player 1");
                    if (!progress.Outcome.Succeeded || progress.Value?.WaitingPlayerId != "Player 1" || !update.Outcome.Succeeded
                        || update.Value is not { Decision: { } decision } now || !Fits(decision.Request.Legal, ways: 2))
                        throw new InvalidOperationException("Fixture did not restore with a retreat to pay in two ways: " + name);
                    if (now.View.Players.Values.Any(player => player.EnergyPreview == null))
                        throw new InvalidOperationException("Restored fixture lost a public preview: " + name);
                    prepared[name] = new
                    {
                        File = name + ".pocketmatch", SHA256 = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(path))).ToLowerInvariant(),
                        Seed = seed, Step = step, Turn = view.TurnNumber, Human = "Player 1",
                        Choice = (string?)null, Ruleset = rules.RulesetId,
                        BothPublicPreviewsPresent = true, ReplayAndProductionRestoreVerified = true,
                    };
                    return;
                }
                if (!driver.Step(step)) break;
            }
        }
    throw new InvalidOperationException("Could not record a retreat with two places to go and two ways to pay.");

    static bool Fits(IReadOnlyList<PlayerAction> legal, int ways) => legal.OfType<RetreatAction>().GroupBy(r => r.BenchInstanceId).ToArray() is { Length: >= 2 } places
        && places.All(p => p.Count() >= ways);
}


// The client's table contract: a ruleset the client does not ship (Bench 5, 4 points to win) and a match recorded under it, laid out
// as a local content folder (rulesets/, matches/). The client smoke check points POCKET_ENGINE_CONTENT here and expects the table
// to follow the ruleset with no code change.
async Task PrepareTableContract()
{
    const string id = "contract-bench5-points4";
    var contract = Path.Combine(directory, "table-contract");
    Directory.CreateDirectory(Path.Combine(contract, "rulesets")); Directory.CreateDirectory(Path.Combine(contract, "matches")); Directory.CreateDirectory(Path.Combine(contract, "decks"));
    // Two decks the client does not ship: one playable (a renamed packaged deck), one a card short, which the deck list must show with its reason.
    var deckJson = new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    async Task WriteContractDeck(string deckId, string displayName, bool shortOne)
    {
        var deck = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(root, "data/decks/pikachu-ex.json")))!.AsObject();
        deck["deckId"] = deckId; deck["displayName"] = displayName;
        if (shortOne)
        {
            var entry = deck["cards"]!.AsArray().First(c => (int)c!["count"]! > 1)!;
            entry["count"] = (int)entry["count"]! - 1;
        }
        await File.WriteAllTextAsync(Path.Combine(contract, "decks", deckId + ".json"), deck.ToJsonString(deckJson) + "\n");
    }
    await WriteContractDeck("contract-deck", "Table contract deck", false);
    await WriteContractDeck("contract-short", "Table contract deck (19 cards)", true);
    var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(root, "data/rulesets/pocket-v4.json")))!.AsObject();
    node["rulesetId"] = id; node["displayName"] = "Table contract: Bench 5, 4 points";
    node["description"] = "pocket-v4 with a five-slot Bench and a four-point target. Test data for the client's data-driven table; not a playable ruleset.";
    node["board"]!["benchSize"] = 5; node["win"]!["pointsToWin"] = 4;
    string rulesPath = Path.Combine(contract, "rulesets", id + ".json");
    await File.WriteAllTextAsync(rulesPath, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
    var contractRules = Ruleset.LoadFromFile(rulesPath);
    for (long seed = 1; seed <= 32; seed++)
    {
        var engine = new RulesEngine(contractRules, cards, new EventBus(), new Rng(seed)) { RecordActions = true };
        engine.StartGame("table-contract-" + seed,
            [new("Player 1", decks[0].EnergyTypes, decks[0].Resolve(cards)), new("Player 2", decks[1].EnergyTypes, decks[1].Resolve(cards))], seed);
        var driver = new GameDriver(engine, cards, GameDriver.AgentRng(seed));
        driver.Setup();
        for (int step = 0; step < 200; step++)
        {
            var view = engine.ViewFor("Player 1");
            if (view.Status != GameStatus.InProgress) break;
            if (view.PendingChoice == null && view.ActivePlayerId == "Player 1" && view.Players.Values.Any(p => p.Bench.Count > 0))
            {
                var file = new LocalMatchFile(LocalMatchFile.CurrentVersion, [SeatController.Human, SeatController.Heuristic], null, engine.ExportRecording().ToJson());
                string path = Path.Combine(contract, "matches", "contract-bench5.pocketmatch");
                await file.WriteAsync(path);
                await using var restored = LocalGameSession.Restore(contractRules, cards, await LocalMatchFile.ReadAsync(path));
                var progress = await restored.AdvanceResultAsync();
                if (!progress.Outcome.Succeeded || progress.Value?.WaitingPlayerId != "Player 1")
                    throw new InvalidOperationException("Table contract match did not restore at the human decision.");
                Console.WriteLine($"Prepared the table contract: {id} (Bench 5, 4 points) and a match at seed {seed}, step {step}.");
                return;
            }
            if (!driver.Step(step)) break;
        }
    }
    throw new InvalidOperationException("Could not record the table contract match.");
}
