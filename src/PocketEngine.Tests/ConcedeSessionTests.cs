using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.App;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Tests;

/// <summary>
/// Concede through the App session (the contract a client uses): a human seat gives up without a decision token, on either turn and while the AI is thinking;
/// the decision it held goes stale; an AI seat and a finished match are refused; and the match it leaves saves, verifies and restores as finished.
/// The engine rule itself is pinned by <see cref="ConcedeTests"/>, the controller command by <see cref="ControllerHostTests"/>.
/// </summary>
public static class ConcedeSessionTests
{
    private const string Human = "Player 1";
    private const string Ai = "Player 2";
    private const long Seed = 1122;

    public static IEnumerable<(string Name, Action Body)> All()
    {
        yield return ("Concede (session): during setup, with the opening placement pending, the AI seat wins and the held decision goes stale", () => Run(DuringSetup()));
        yield return ("Concede (session): on the human's own turn; a second concede and a concede for the AI seat are refused; the match saves, verifies and restores finished", () => Run(OnOwnTurn()));
        yield return ("Concede (session): while the AI is thinking, the AI stops without a move and the match is over at once", () => Run(WhileAiThinks()));
        yield return ("Concede (session): while the AI is still preparing its decision, the preparation stops too", () => Run(WhileAiPrepares()));
    }

    private static void Run(Task task) => task.WaitAsync(TimeSpan.FromSeconds(60)).GetAwaiter().GetResult();

    private static (CardDatabase Cards, Ruleset Rules) Data() => (TestData.Released,
        Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data", "rulesets", "pocket-v2.json")));

    private static LocalGameSession NewSession(CardDatabase cards, Ruleset rules)
    {
        string decks = Path.Combine(World.RepoRoot(), "data", "decks");
        LocalSeat Seat(string deckId, string player, SeatController controller)
        {
            var deck = DeckList.LoadFromFile(Path.Combine(decks, deckId + ".json"));
            return new(new PlayerSetup(player, deck.EnergyTypes, deck.Resolve(cards)), controller);
        }
        return new LocalGameSession(rules, cards, "concede-session", Seed,
            Seat("honey-gather", Human, SeatController.Human), Seat("mega-greninja-ex", Ai, SeatController.Heuristic));
    }

    private static void AssertConceded(GameView view, string winner)
    {
        Check.Eq(GameStatus.Finished, view.Status);
        Check.Eq(winner, view.WinnerId);
        Check.Eq(WinReason.Concede, view.WinReason);
    }

    private static async Task DuringSetup()
    {
        var (cards, rules) = Data();
        await using var session = NewSession(cards, rules);
        var progress = await session.AdvanceAsync();
        Check.Eq(GameStatus.Setup, progress.Status);
        Check.Eq(Human, progress.WaitingPlayerId);
        var held = (await session.ReadSeatAsync(Human)).Decision!;

        var conceded = await session.ConcedeResultAsync(Human);
        Check.True(conceded.Outcome.Succeeded, $"concede failed: {conceded.Outcome.Code}");
        Check.Eq(OutcomeKind.Completed, conceded.Outcome.Kind);
        Check.True(conceded.Value == null);
        Check.Eq(SessionState.Completed, session.State);

        var after = await session.ReadSeatAsync(Human);
        AssertConceded(after.View, Ai);
        Check.True(after.Decision == null, "no decision is left for the seat that conceded");
        Check.True(after.Events.Any(e => e.Type == "GameEnded" && (string?)e.Payload["reason"] == "concede"), "the seat's log carries GameEnded with reason concede");

        var stale = await session.SubmitResultAsync(held.Token, new SetupPlacementAction(Human, held.Opening!.Candidates[0].InstanceId, []));
        Check.Eq(OutcomeKind.StaleToken, stale.Outcome.Kind, "the decision held before the concede is stale");
        Check.Eq(GameStatus.Finished, (await session.AdvanceAsync()).Status);

        // A match given up before anyone placed still records, verifies and restores (players who never finished setup are allowed in a conceded game).
        var file = await session.CaptureAsync();
        LocalMatchReplay.Verify(file.ReadRecording(), rules, cards);
        await using var restored = LocalGameSession.Restore(rules, cards, LocalMatchFile.FromJson(file.ToJson()));
        AssertConceded((await restored.ReadSeatAsync(Human)).View, Ai);
    }

    private static async Task OnOwnTurn()
    {
        var (cards, rules) = Data();
        await using var session = NewSession(cards, rules);
        await ReachHumanAction(session, cards);

        var forAi = await session.ConcedeResultAsync(Ai);
        Check.Eq(OutcomeKind.Refused, forAi.Outcome.Kind);
        Check.Eq("session.concede.seat", forAi.Value!.MessageReference!.Key);
        var unknown = await session.ConcedeResultAsync("nobody");
        Check.Eq(OutcomeKind.Refused, unknown.Outcome.Kind);
        Check.Eq(GameStatus.InProgress, (await session.ReadSeatAsync(Human)).View.Status, "a refused concede changes nothing");

        Check.True((await session.ConcedeResultAsync(Human)).Outcome.Succeeded);
        AssertConceded((await session.ReadSeatAsync(Ai)).View, Ai);

        var again = await session.ConcedeResultAsync(Human);
        Check.Eq(OutcomeKind.Refused, again.Outcome.Kind);
        Check.Eq("session.concede.refused", again.Value!.MessageReference!.Key);

        var file = await session.CaptureAsync();
        var recording = file.ReadRecording();
        Check.True(recording.ToJson().Contains("\"type\":\"concede\""), "the concede is in the recording");
        LocalMatchReplay.Verify(recording, rules, cards);
        await using var restored = LocalGameSession.Restore(rules, cards, LocalMatchFile.FromJson(file.ToJson()));
        Check.Eq(GameStatus.Finished, (await restored.AdvanceAsync()).Status);
        AssertConceded((await restored.ReadSeatAsync(Human)).View, Ai);
    }

    private static async Task WhileAiThinks()
    {
        var (cards, rules) = Data();
        await using var session = NewSession(cards, rules);
        var decision = await ReachHumanAction(session, cards);

        // End the human's turn: the next advance is the AI's. Hold the AI between preparing and deciding.
        Check.True(await session.SubmitDecisionAsync(decision.Token, new EndTurnAction(Human)) == null);
        var thinking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.BeforeAgentDecisionForTest = () => { thinking.TrySetResult(); return release.Task; };
        var advance = session.AdvanceResultAsync();
        await thinking.Task;
        Check.True(session.IsAiThinking);

        var concede = session.ConcedeResultAsync(Human);
        // The AI is never released: giving up stops it.
        Check.True(await Task.WhenAny(concede, Task.Delay(10_000)) == concede, "the concede does not wait for the AI to finish thinking");
        Check.True((await concede).Outcome.Succeeded);
        session.BeforeAgentDecisionForTest = null;
        var advanced = await advance;
        Check.True(advanced.Outcome.Succeeded && advanced.Value!.WaitingPlayerId == null, $"the AI makes no move, and nothing failed ({advanced.Outcome.Code})");
        Check.False(session.IsAiThinking);
        AssertConceded((await session.ReadSeatAsync(Human)).View, Ai);
        var progress = await session.AdvanceAsync();
        Check.Eq(GameStatus.Finished, progress.Status);
        Check.True(progress.WaitingPlayerId == null);
    }

    /// <summary>Prepares until it is cancelled, as a search with many samples to deal does for a while.</summary>
    private sealed class PreparingAgent : ITwoPhaseAgent
    {
        internal readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string PlayerId => Ai;
        public IPreparedAgentDecision Prepare(DecisionRequest request, CancellationToken cancellation = default)
        {
            Entered.TrySetResult();
            cancellation.WaitHandle.WaitOne(TimeSpan.FromSeconds(20));
            cancellation.ThrowIfCancellationRequested();
            throw new InvalidOperationException("Nothing stopped the preparation.");
        }
        public Task<PlayerAction?> DecideAsync(IPreparedAgentDecision prepared, CancellationToken cancellation = default) => throw new InvalidOperationException("Nothing was prepared.");
    }

    private static async Task WhileAiPrepares()
    {
        var (cards, rules) = Data();
        await using var session = NewSession(cards, rules);
        var decision = await ReachHumanAction(session, cards);
        Check.True(await session.SubmitDecisionAsync(decision.Token, new EndTurnAction(Human)) == null);
        var agent = new PreparingAgent();
        session.SetAgentForTest(Ai, agent);
        var advance = session.AdvanceResultAsync();
        await agent.Entered.Task;

        var concede = session.ConcedeResultAsync(Human);
        Check.True(await Task.WhenAny(concede, Task.Delay(10_000)) == concede, "the concede does not wait for the preparation to finish");
        Check.True((await concede).Outcome.Succeeded);
        var advanced = await advance;
        Check.True(advanced.Outcome.Succeeded && advanced.Value!.WaitingPlayerId == null, $"the AI makes no move, and nothing failed ({advanced.Outcome.Code})");
        Check.False(session.IsAiThinking);
        AssertConceded((await session.ReadSeatAsync(Human)).View, Ai);
        Check.Eq(GameStatus.Finished, (await session.AdvanceAsync()).Status);
    }

    /// <summary>Plays both seats' setup (the human's by a scripted heuristic) and stops at the human's first action decision of the game.</summary>
    private static async Task<LocalDecision> ReachHumanAction(LocalGameSession session, CardDatabase cards)
    {
        var script = new HeuristicAgent(Human, cards, GameDriver.AgentRng(Seed));
        for (int step = 0; step < 200; step++)
        {
            var progress = await session.AdvanceAsync();
            Check.Eq(GameStatus.InProgress == progress.Status || GameStatus.Setup == progress.Status, true, "the match is not over yet");
            if (progress.WaitingPlayerId != Human) continue;
            var update = await session.ReadSeatAsync(Human);
            var decision = update.Decision!;
            if (decision.Request.Kind == DecisionKind.Action) return decision;
            PlayerAction action = decision.Request.Kind == DecisionKind.Setup ? script.DecideSetup(update.View)
                : script.DecidePendingChoice(update.View, decision.Request.Legal.OfType<SubmitChoiceAction>().ToArray());
            Check.True(await session.SubmitDecisionAsync(decision.Token, action) == null);
        }
        throw new InvalidOperationException("The human was never asked for an action.");
    }
}
