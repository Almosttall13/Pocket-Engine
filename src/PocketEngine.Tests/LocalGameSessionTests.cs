using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Ai.Mcts;
using PocketEngine.App;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;

namespace PocketEngine.Tests;

public static class LocalGameSessionTests
{
    private const string First = "Player 1";
    private const string Second = "Player 2";
    private const long Seed = 1122;

    public static IEnumerable<(string Name, Action Body)> All()
    {
        foreach (var mode in Enum.GetValues<SeatController>())
            yield return ($"Local session: human versus {mode} completes a match with private seat views and a verified replay",
                () => CompleteMatch(mode).GetAwaiter().GetResult());
    }

    private static async Task CompleteMatch(SeatController opponent)
    {
        var cards = TestData.Released;
        string data = Path.Combine(World.RepoRoot(), "data");
        var rules = Ruleset.LoadFromFile(Path.Combine(data, "rulesets", "pocket-v2.json"));
        LocalSeat Seat(string deckId, string player, SeatController controller)
        {
            var deck = DeckList.LoadFromFile(Path.Combine(data, "decks", deckId + ".json"));
            return new(new PlayerSetup(player, deck.EnergyTypes, deck.Resolve(cards)), controller);
        }

        await using var session = new LocalGameSession(rules, cards, $"local-gate-{opponent}", Seed,
            Seat("honey-gather", First, SeatController.Human), Seat("mega-greninja-ex", Second, opponent),
            new MctsOptions { Seed = Seed, Iterations = 24, Determinizations = 4, RolloutDepth = 12 });
        var rng = GameDriver.AgentRng(Seed);
        var scripts = new Dictionary<string, HeuristicAgent>
        {
            [First] = new(First, cards, rng),
            [Second] = new(Second, cards, rng),
        };

        int handoffs = 0;
        int outOfTurnChoices = 0;
        string? previousSeat = null;
        for (int step = 0; step < 400; step++)
        {
            var progress = await session.AdvanceAsync();
            if (progress.Status == GameStatus.Finished) break;
            if (progress.WaitingPlayerId is not { } viewer) continue;
            if (opponent != SeatController.Human) Check.Eq(First, viewer, "the AI never waits for human input");
            string other = viewer == First ? Second : First;
            var update = await session.ReadSeatAsync(viewer);
            var outsider = await session.ReadSeatAsync(other);
            Check.Eq(viewer, update.View.ViewerId);
            Check.Eq(other, outsider.View.ViewerId);
            Check.True(outsider.Decision == null, "the other seat cannot see the request");
            Check.Eq(0, outsider.View.Player(viewer).Hand.Count);
            Check.True(update.View.Players.Values.All(player => player.Deck.Count == 0), "neither deck order is visible");
            if (progress.Status == GameStatus.Setup)
                Check.Eq(0, update.View.Player(other).AllBoardPokemon().Count, "the opponent's opening placement stays hidden");

            var request = update.Decision ?? throw new InvalidOperationException("The waiting seat has no request.");
            Check.Eq(viewer, request.Request.View.ViewerId);
            var script = scripts[viewer];
            var action = request.Request.Kind switch
            {
                DecisionKind.Setup => script.DecideSetup(update.View),
                DecisionKind.PendingChoice => script.DecidePendingChoice(update.View, request.Request.Legal.OfType<SubmitChoiceAction>().ToArray()),
                _ => script.DecideAction(update.View, request.Request.Legal) ?? new EndTurnAction(viewer),
            };

            if (step == 0) await CheckRefusals(session, viewer, other, update, request, action);
            if (request.Request.Kind == DecisionKind.PendingChoice && update.View.ActivePlayerId != viewer)
                outOfTurnChoices++;
            if (viewer != previousSeat) handoffs++;
            previousSeat = viewer;
            Check.Eq<string?>(null, await session.SubmitAsync(request.Token with { ViewerId = viewer }, action));
        }

        var end = await session.ReadSeatAsync(First);
        var otherEnd = await session.ReadSeatAsync(Second);
        Check.Eq(GameStatus.Finished, end.View.Status);
        Check.True(end.View.WinReason != null);
        Check.Eq(end.View.WinnerId, otherEnd.View.WinnerId);
        Check.Eq(end.View.WinReason, otherEnd.View.WinReason);
        Check.True(end.Decision == null && otherEnd.Decision == null);
        if (opponent == SeatController.Human)
        {
            Check.True(handoffs > 2, "both humans received decisions after opening placement");
            Check.True(outOfTurnChoices > 0, "a pending choice reached a human outside their own turn");
        }

        var recording = (await session.CaptureAsync()).ReadRecording();
        Check.True(recording.Actions.Any(action => action.PlayerId == Second && action is not SetupPlacementAction));
        var replay = new LocalMatchReplay(recording, rules, cards, First);
        var replayed = replay.Read();
        var events = replayed.Events.ToList();
        while (!replay.AtEnd)
        {
            replayed = replay.Next();
            events.AddRange(replayed.Events);
        }
        Check.Eq(ViewJson(end.View), ViewJson(replayed.View));
        Check.Seq(end.Events.Select(EventJson), events.Select(EventJson), "the replay reconstructs the same projected history");
    }

    private static async Task CheckRefusals(LocalGameSession session, string viewer, string other,
        SeatUpdate before, LocalDecision request, PlayerAction valid)
    {
        Check.True(await session.SubmitAsync(request.Token with { ViewerId = other }, valid) != null, "the other seat cannot answer");
        Check.True((await session.SubmitDecisionAsync(request.Token with { ViewerId = viewer, DecisionId = request.Id + 1 }, valid))?.IsStale == true, "a stale request cannot answer");
        var impossible = new SetupPlacementAction(viewer, "missing-card", []);
        Check.True((await session.SubmitDecisionAsync(request.Token with { ViewerId = viewer }, impossible))?.IsStale == false,
            "engine admission refuses an invalid placement without replacing the current request");
        var after = await session.ReadSeatAsync(viewer, before.NextEventSequence);
        Check.Eq(ViewJson(before.View), ViewJson(after.View));
        Check.Eq(request.Id, after.Decision!.Id, "the human can retry the same request");
        Check.Eq(0, after.Events.Count, "refused actions never enter the event history");
    }

    private static string ViewJson(GameView view) => JsonSerializer.Serialize(view, ActionJson.Options);
    private static string EventJson(GameEvent evt) => JsonSerializer.Serialize(new { evt.Seq, evt.Type, evt.Payload });
}
