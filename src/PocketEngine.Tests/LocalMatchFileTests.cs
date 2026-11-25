using System.Text.Json;
using System.Text.Json.Nodes;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Ai.Mcts;
using PocketEngine.App;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Tests;

public static class LocalMatchFileTests
{
    public static IEnumerable<(string Name, Action Body)> All()
    {
        yield return ("MFL-8 atomic overwrite and failed replacement preserve existing data and leave no temporary files",
            () => AtomicWrites().GetAwaiter().GetResult());
        yield return ("MFL-1 MFL-14 Local match file: reads, resumes, and replays the version 1 compatibility fixture",
            () => VersionOneFixture().GetAwaiter().GetResult());
        yield return ("MFL-13 Local match file: rejects malformed envelopes, versions, controllers, and search options", InvalidEnvelope);
        yield return ("MFL-2 MFL-7 Local match file: rejects malformed and incomplete recordings", InvalidRecording);
        yield return ("MFL-11 Local match file: distinguishes compatibility failures from replay divergence", CompatibilityAndDivergence);
        yield return ("Local match file: resumes an unanswered private deck choice and replays the continued match",
            () => ResumePendingChoice().GetAwaiter().GetResult());
    }

    private static async Task AtomicWrites()
    {
        string root = Path.Combine(Path.GetTempPath(), "pocket-atomic-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string target = Path.Combine(root, "match.pocketmatch");
        string blocked = Path.Combine(root, "blocked");
        Directory.CreateDirectory(blocked);
        string sentinel = Path.Combine(blocked, "previous.pocketmatch");
        var file = Fixture();
        try
        {
            await File.WriteAllTextAsync(target, "previous content");
            await file.WriteAsync(target);
            Check.Eq(file.ToJson(), await File.ReadAllTextAsync(target));
            await File.WriteAllTextAsync(sentinel, file.ToJson());
            var (rules, cards) = FixtureData();
            await using var session = LocalGameSession.Restore(rules, cards, file);
            string before = (await session.CaptureAsync()).ToJson();
            try { await file.WriteAsync(blocked); throw new Exception("Expected atomic replacement failure"); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            Check.Eq(file.ToJson(), await File.ReadAllTextAsync(sentinel));
            Check.Eq(file.ToJson(), await File.ReadAllTextAsync(target));
            Check.Eq(before, (await session.CaptureAsync()).ToJson());
            Check.Eq(0, Directory.GetFiles(root, "*.tmp").Length);
        }
        finally { File.Delete(target); File.Delete(sentinel); Directory.Delete(blocked); Directory.Delete(root); }
    }

    private static (Ruleset Rules, CardDatabase Cards) FixtureData()
    {
        var rules = new Ruleset
        {
            RulesetId = "match-file-fixture",
            Deck = new DeckConfig { Size = 1, MaxCopiesPerCard = 1, StartingHandSize = 1 },
        };
        return (rules, new CardDatabase().Add(World.Mon("Fixture Basic", "fire", 50)));
    }

    private static LocalMatchFile Fixture()
    {
        var (rules, cards) = FixtureData();
        var engine = new RulesEngine(rules, cards, new EventBus(), new Rng(17)) { RecordActions = true };
        engine.StartGame("version-one-fixture",
            [new("A", ["fire"], [new("t:Fixture Basic", 1)]), new("B", ["fire"], [new("t:Fixture Basic", 1)])], 17);
        return new LocalMatchFile(1, [SeatController.Human, SeatController.Heuristic], null, engine.ExportRecording().ToJson());
    }

    private static async Task VersionOneFixture()
    {
        var (rules, cards) = FixtureData();
        string path = Path.Combine(World.RepoRoot(), "src", "PocketEngine.Tests", "Fixtures", "version-one.pocketmatch");
        var file = await LocalMatchFile.ReadAsync(path);
        Check.Eq(Fixture().ToJson(), file.ToJson(), "the v1 wire format and fixture outcome are stable");
        await using var restored = LocalGameSession.Restore(rules, cards, file);
        Check.Eq(new SessionProgress(GameStatus.Setup, "A"), await restored.AdvanceAsync());
        var live = await restored.ReadSeatAsync("A");
        Check.True(live.Decision?.Opening != null);
        var replay = new LocalMatchReplay(file.ReadRecording(), rules, cards, "A");
        Check.True(replay.AtEnd);
        Check.Eq(ViewJson(live.View), ViewJson(replay.Read().View));
    }

    private static void InvalidEnvelope()
    {
        var file = Fixture();
        foreach (string invalid in new[] { "{", "null", "[]", "{}", """{"version":"1"}""", """{"version":1.5}""", """{"version":2147483648}""" })
            Check.Throws<InvalidDataException>(() => LocalMatchFile.FromJson(invalid));
        Check.True(Check.Throws<InvalidDataException>(() => LocalMatchFile.FromJson("""{"version":99,"future":true}"""))
            .Message.Contains("version 99"));
        var invalidFiles = new (LocalMatchFile File, string Message)[]
        {
            (file with { Version = 99 }, "version 99"),
            (file with { Controllers = null! }, "seat controllers"),
            (file with { Controllers = [SeatController.Human] }, "seat controllers"),
            (file with { Controllers = [SeatController.Human, (SeatController)99] }, "seat controllers"),
            (file with { SearchOptions = new MctsOptions { Iterations = 0 } }, "Iterations"),
            (file with { SearchOptions = new MctsOptions { Threads = 0 } }, "Threads"),
            (file with { SearchOptions = new MctsOptions { Rollout = (RolloutPolicy)99 } }, "Rollout"),
            (file with { SearchOptions = new MctsOptions { TimeBudget = TimeSpan.Zero } }, "TimeBudget"),
            (file with { RecordingJson = "" }, "missing its recording"),
        };
        foreach (var invalid in invalidFiles)
            Check.True(Check.Throws<InvalidDataException>(() => invalid.File.ReadRecording()).Message.Contains(invalid.Message));
        var malformedController = JsonNode.Parse(file.ToJson())!;
        malformedController["controllers"]![1] = "Unknown";
        Check.Throws<InvalidDataException>(() => LocalMatchFile.FromJson(malformedController.ToJsonString()));
    }

    private static void InvalidRecording()
    {
        var (rules, cards) = FixtureData();
        var file = Fixture();
        var edits = new Action<JsonObject>[]
        {
            json => json["version"] = 99,
            json => json["version"] = 1.5,
            json => json["version"] = (long)int.MaxValue + 1,
            json => json.Remove("saveVersion"),
            json => json.Remove("seed"),
            json => json.Remove("rules"),
            json => json.Remove("compatibility"),
            json => json["compatibility"]!.AsObject().Remove("rulesetHash"),
            json => json.Remove("players"),
            json => json["players"] = new JsonArray(json["players"]![0]!.DeepClone()),
            json => json["players"]![0]!.AsObject().Remove("deckList"),
            json => json["players"]![0] = null,
            json => json.Remove("actions"),
            json => json["actions"] = new JsonArray((JsonNode?)null),
            json => json["actions"] = JsonNode.Parse("""[{"playerId":"A"}]"""),
            json => json["actions"] = JsonNode.Parse("""[{"type":"attack","playerId":"A"}]"""),
            json => json.Remove("outcome"),
            json => json["outcome"]!.AsObject().Remove("status"),
            json => json["outcome"]!["finalStateSha256"] = "invalid",
            json => json.Remove("gameId"),
            json => json["rngState"] = "invalid",
            json => json["players"]![1]!["playerId"] = "A",
            json => json["players"]![0]!["deckList"]![0]!["key"] = "missing-card",
            json => json["players"]![0]!["deckList"] = JsonNode.Parse("""[{"key":"t:Fixture Basic","count":2147483647},{"key":"t:Fixture Basic","count":1}]"""),
            json => json["initialSave"] = "{}",
            json => json["rules"] = "Scenario",
        };
        var malformed = edits.Select(edit =>
        {
            var json = JsonNode.Parse(file.RecordingJson)!.AsObject();
            edit(json);
            return json.ToJsonString();
        });
        foreach (string recording in malformed.Append("{"))
        {
            var invalid = file with { RecordingJson = recording };
            Check.Throws<InvalidDataException>(() => LocalGameSession.Restore(rules, cards, invalid));
            Check.Throws<InvalidDataException>(() => Replay(invalid, rules, cards));
        }
    }

    private static void CompatibilityAndDivergence()
    {
        var (rules, cards) = FixtureData();
        var file = Fixture();
        var recording = file.ReadRecording();
        var invalidVersions = new[] { SaveGame.CurrentVersion - 1, SaveGame.CurrentVersion + 1 };
        foreach (int version in invalidVersions)
            RejectCompatibility(file with { RecordingJson = (recording with { SaveVersion = version }).ToJson() }, rules, cards, "save format");
        var changedCards = new CardDatabase().Add(World.Mon("Fixture Basic", "fire", 60));
        RejectCompatibility(file, rules, changedCards, "card changed");
        var (changedRules, _) = FixtureData();
        changedRules.Board.BenchSize++;
        RejectCompatibility(file, changedRules, cards, "rules changed");

        foreach (var tampered in new[]
        {
            recording with { Actions = [new EndTurnAction("A")] },
            recording with { Outcome = recording.Outcome with { FinalStateSha256 = new string('0', 64) } },
        })
        {
            var invalid = file with { RecordingJson = tampered.ToJson() };
            Check.Eq(0, Check.Throws<ReplayDivergedException>(() => LocalGameSession.Restore(rules, cards, invalid)).ActionIndex);
            Check.Eq(0, Check.Throws<ReplayDivergedException>(() => Replay(invalid, rules, cards)).ActionIndex);
        }
    }

    private static void RejectCompatibility(LocalMatchFile file, Ruleset rules, CardDatabase cards, string reason)
    {
        var resume = Check.Throws<SaveIncompatibleException>(() => LocalGameSession.Restore(rules, cards, file));
        var replay = Check.Throws<SaveIncompatibleException>(() => Replay(file, rules, cards));
        Check.Seq(resume.Differences, replay.Differences);
        Check.True(resume.Differences.Any(difference => difference.Contains(reason)), resume.Message);
    }

    private static void Replay(LocalMatchFile file, Ruleset rules, CardDatabase cards)
    {
        var replay = new LocalMatchReplay(file.ReadRecording(), rules, cards, "A");
        while (!replay.AtEnd) replay.Next();
    }

    private static async Task ResumePendingChoice()
    {
        const string viewer = "Player 1";
        const string opponent = "Player 2";
        const long seed = 4085175208534514763;
        string data = Path.Combine(World.RepoRoot(), "data");
        var cards = TestData.Released;
        var rules = Ruleset.LoadFromFile(Path.Combine(data, "rulesets", "pocket-v2.json"));
        LocalSeat Seat(string deckId, string player, SeatController controller)
        {
            var deck = DeckList.LoadFromFile(Path.Combine(data, "decks", deckId + ".json"));
            return new LocalSeat(new PlayerSetup(player, deck.EnergyTypes, deck.Resolve(cards)), controller);
        }

        await using var original = new LocalGameSession(rules, cards, "local-match-test", seed,
            Seat("honey-gather", viewer, SeatController.Human), Seat("mega-greninja-ex", opponent, SeatController.Heuristic));
        await original.AdvanceAsync();
        var opening = (await original.ReadSeatAsync(viewer)).Decision!;
        Check.Eq<string?>(null, await original.SubmitAsync(opening.Token with { ViewerId = viewer },
            new SetupPlacementAction(viewer, opening.Opening!.Candidates[0].InstanceId, [])));
        await original.AdvanceAsync(); // heuristic opening placement
        await original.AdvanceAsync(); // player's first action
        var turn = await original.ReadSeatAsync(viewer);
        var serena = turn.View.Player(viewer).Hand.Single(c => cards.Get(c.DefinitionKey).Name == "Serena's Choice");
        Check.Eq<string?>(null, await original.SubmitAsync(turn.Decision!.Token with { ViewerId = viewer }, new PlayTrainerAction(viewer, serena.InstanceId)));
        await original.AdvanceAsync();
        var paused = await original.ReadSeatAsync(viewer);
        Check.True(paused.View.PendingChoice?.Options?.Count == 3, "the player sees the three offered cards");

        string path = Path.GetTempFileName();
        LocalMatchFile file;
        try
        {
            await (await original.CaptureAsync()).WriteAsync(path);
            file = await LocalMatchFile.ReadAsync(path);
        }
        finally { File.Delete(path); }
        await using var restored = LocalGameSession.Restore(rules, cards, file);
        Check.Eq(new SessionProgress(GameStatus.InProgress, viewer), await restored.AdvanceAsync());
        var resumed = await restored.ReadSeatAsync(viewer);
        Check.Eq(ViewJson(paused.View), ViewJson(resumed.View));
        Check.Eq(EventJson(paused.Events), EventJson(resumed.Events), "resuming should reconstruct the entire projected log");
        Check.True((await restored.ReadSeatAsync(opponent)).View.PendingChoice?.Options == null, "the other seat cannot see the offered cards");

        var response = resumed.Decision!.Request.Legal.OfType<SubmitChoiceAction>().First();
        Check.Eq<string?>(null, await restored.SubmitAsync(resumed.Decision.Token with { ViewerId = viewer }, response));
        Check.True((await restored.ReadSeatAsync(viewer)).View.PendingChoice == null);
        Check.Eq(file.ReadRecording().Actions.Count + 1, (await restored.CaptureAsync()).ReadRecording().Actions.Count);

        var script = new HeuristicAgent(viewer, cards, GameDriver.AgentRng(seed));
        for (int step = 0; step < 300; step++)
        {
            var progress = await restored.AdvanceAsync();
            if (progress.Status == GameStatus.Finished) break;
            if (progress.WaitingPlayerId == null) continue;
            Check.Eq(viewer, progress.WaitingPlayerId);
            var update = await restored.ReadSeatAsync(viewer);
            var decision = update.Decision!;
            var action = decision.Request.Kind == DecisionKind.PendingChoice
                ? script.DecidePendingChoice(update.View, decision.Request.Legal.OfType<SubmitChoiceAction>().ToArray())
                : script.DecideAction(update.View, decision.Request.Legal) ?? new EndTurnAction(viewer);
            Check.Eq<string?>(null, await restored.SubmitAsync(decision.Token with { ViewerId = viewer }, action));
        }
        var after = await restored.ReadSeatAsync(viewer);
        Check.Eq(GameStatus.Finished, after.View.Status);
        var continued = (await restored.CaptureAsync()).ReadRecording();

        var replay = new LocalMatchReplay(continued, rules, cards, viewer);
        var replayed = replay.Read();
        var allEvents = replayed.Events.ToList();
        while (!replay.AtEnd)
        {
            replayed = replay.Next();
            allEvents.AddRange(replayed.Events);
        }
        Check.Eq(ViewJson(after.View), ViewJson(replayed.View));
        Check.Eq(EventJson(after.Events), EventJson(allEvents));
    }

    private static string ViewJson(GameView view) => JsonSerializer.Serialize(view, ActionJson.Options);
    private static string EventJson(IEnumerable<GameEvent> events) =>
        JsonSerializer.Serialize(events.Select(evt => new { evt.Seq, evt.Type, evt.Payload }));
}
