using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.App;
using PocketEngine.Client;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Client.Tests;

internal static partial class MatchWindowChecks
{
    private static void CheckDetachedLateResult(CardDatabase cards)
    {
        var rules = Ruleset.LoadFromFile(Path.Combine("data", "rulesets", "pocket-v2.json"));
        var decks = new[] { "honey-gather", "mega-greninja-ex" }.Select(id => DeckList.LoadFromFile(Path.Combine("data", "decks", id + ".json"))).ToArray();
        var controller = new MatchController(cards, rules, () => WorkflowSeed);
        GatedCloseSession? owned = null;
        DetachedMatchSession? retired = null;
        controller.SessionTransformForSpike = session => retired = new(owned = new(session), _ => { });
        bool closed = false;
        int latePublications = 0;
        controller.ViewChanged += () => { if (closed && (controller.Update != null || controller.Presentation != null)) latePublications++; };
        RunWindow(cards, rules, decks, form =>
        {
            WaitForTask(controller.RunAsync(() => controller.StartAsync(decks[0], decks[1], SeatController.Mcts)), "initial human setup");
            var decision = controller.Update!.Decision!;
            var setup = new HeuristicAgent("Player 1", cards, GameDriver.AgentRng(WorkflowSeed)).DecideSetup(decision.Request.View);
            owned!.Hold = true;
            var command = controller.RunAsync(() => controller.SubmitAsync(decision, setup));
            WaitFor(() => owned.Entered.Task.IsCompleted, "in-flight raw session operation");
            try
            {
                closed = true;
                form.Close(); form.Close();
                WaitFor(() => form.IsDisposed, "detached close without waiting for active work");
                Require(owned.Disposals == 0 && !retired!.Cleanup!.IsCompleted, "retirement retains active resources");
                // Replacement uses a new owner while the old session's raw operation is still held.
                var replacement = LocalGameSession.Start(rules, cards, "replacement-check", 1122,
                    new(new("A", decks[0].EnergyTypes, decks[0].Resolve(cards)), SeatController.Human),
                    new(new("B", decks[1].EnergyTypes, decks[1].Resolve(cards)), SeatController.Human));
                try { Require(replacement.AdvanceAsync().GetAwaiter().GetResult().WaitingPlayerId == "A", "new owner remains usable"); }
                finally { replacement.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
            }
            finally { owned.Release.TrySetResult(); }
            WaitForTask(retired!.Cleanup!, "observed detached cleanup");
            WaitForTask(command, "old command UI continuation");
            Require(latePublications == 0 && owned.Disposals == 1, "late completion publishes no private state and resources dispose once");
        }, controller: controller);
        Console.WriteLine("ok - LIF-8 production detached close, live replacement, late UI completion suppression and single resource disposal");
    }

    private sealed class GatedCloseSession(IMatchSession inner) : IMatchSession
    {
        public SessionId SessionId => inner.SessionId;
        internal bool Hold;
        internal int Disposals;
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<SessionResult<SessionProgress>> AdvanceResultAsync()
        {
            var result = await inner.AdvanceResultAsync().ConfigureAwait(false);
            if (Hold) { Entered.TrySetResult(); await Release.Task.ConfigureAwait(false); }
            return result;
        }
        public Task<SessionResult<SeatUpdate>> ReadResultAsync(string playerId, int eventSequence = 0) => inner.ReadResultAsync(playerId, eventSequence);
        public Task<SessionResult<DecisionRefusal?>> SubmitResultAsync(DecisionToken token, PlayerAction action) => inner.SubmitResultAsync(token, action);
        public Task<SessionResult<LocalMatchFile>> CaptureResultAsync() => inner.CaptureResultAsync();
        public ValueTask DisposeAsync() { Disposals++; return inner.DisposeAsync(); }
    }
}
