using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.App;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;

namespace PocketEngine.Tests;

public static class LocalMatchFileTests
{
    public static IEnumerable<(string Name, Action Body)> All()
    {
        yield return ("Local match file: resumes an unanswered private deck choice and replays the continued match",
            () => ResumePendingChoice().GetAwaiter().GetResult());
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
        Check.Eq<string?>(null, await original.SubmitAsync(viewer, opening.Id,
            new SetupPlacementAction(viewer, opening.Opening!.Candidates[0].InstanceId, [])));
        await original.AdvanceAsync(); // heuristic opening placement
        await original.AdvanceAsync(); // player's first action
        var turn = await original.ReadSeatAsync(viewer);
        var serena = turn.View.Player(viewer).Hand.Single(c => cards.Get(c.DefinitionKey).Name == "Serena's Choice");
        Check.Eq<string?>(null, await original.SubmitAsync(viewer, turn.Decision!.Id, new PlayTrainerAction(viewer, serena.InstanceId)));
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
        Check.Eq<string?>(null, await restored.SubmitAsync(viewer, resumed.Decision.Id, response));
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
            Check.Eq<string?>(null, await restored.SubmitAsync(viewer, decision.Id, action));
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
