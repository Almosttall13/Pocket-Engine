using System.Collections.Concurrent;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Tests;

public static class ControllerHostTests
{
    public static IEnumerable<(string, Action)> All()
    {
        yield return ("APP-6 portable controller host plays a match through offered intents and verifies its saved replay", () => Complete(PlayMatch()));
        yield return ("SES-2 SES-3 controller accepts copied tokens, uses current offers and rejects tokens from a replaced match", () => Complete(CheckTokens()));
        yield return ("APP-8 worker commands and delayed host completions publish on the captured serialized context", () => Complete(CheckAffinity()));
        yield return ("APP-8 busy rejection and close interleave safely while a host command is awaiting completion", () => Complete(CheckClose()));
        yield return ("APP-8 missing and plain synchronization contexts are rejected", CheckMissingContext);
        yield return ("APP-8 a host that dispatches on a foreign thread fails before controller mutation", () => Complete(CheckInvalidDispatch()));
        yield return ("APP-8 an asynchronously failed command clears busy and reports on its owner context", () => Complete(CheckCommandFailure()));
        yield return ("OFR-13 every decision and choice enum member has an explicit App renderer treatment", () =>
        {
            Check.True(Enum.GetValues<DecisionKind>().ToHashSet().SetEquals(DecisionTreatments.Decisions.Keys));
            Check.True(Enum.GetValues<ChoiceKind>().ToHashSet().SetEquals(DecisionTreatments.Choices.Keys));
            foreach (var entry in DecisionTreatments.Decisions.Values.Concat(DecisionTreatments.Choices.Values))
                Check.True(Enum.IsDefined(entry.Treatment) && !string.IsNullOrWhiteSpace(entry.Renderer));
            Check.Eq(RendererTreatment.Dedicated, DecisionTreatments.Decisions[DecisionKind.Setup].Treatment);
            Check.Eq(RendererTreatment.Generic, DecisionTreatments.Decisions[DecisionKind.PendingChoice].Treatment);
        });
    }

    private static void Complete(Task task) => task.WaitAsync(TimeSpan.FromSeconds(40)).GetAwaiter().GetResult();
    private static async Task CheckTokens()
    {
        using var host = new SingleThreadHost();
        var (cards, rules, decks) = Fixture();
        var controller = await host.On(() => new MatchController(cards, rules, () => 1122));
        try
        {
            await controller.RunAsync(() => controller.StartAsync(decks[0], decks[1], SeatController.Heuristic));
            var old = await host.On(() => controller.Presentation!.Decision!);
            await controller.RunAsync(() => controller.StartAsync(decks[0], decks[1], SeatController.Heuristic));
            var current = await host.On(() => controller.Presentation!.Decision!);
            Check.Eq(old.RequestId, current.RequestId);
            Check.True(old.Token.SessionId != current.Token.SessionId);
            string CurrentState() => System.Text.Json.JsonSerializer.Serialize(new { controller.Update!.View, Token = controller.Update.Decision!.Token, controller.Update.NextEventSequence });
            var before = await host.On(CurrentState);
            await controller.RunAsync(() => controller.SubmitIntentAsync(old, new PlaceOpeningIntent(old.Opening!.Candidates[0].InstanceId, [])));
            Check.Eq(before, await host.On(CurrentState));
            Check.True(await host.On(() => controller.MessageReference.Key == "controller.stale.current" && !controller.Faulted));
            // Copied presentation metadata is not authoritative; the controller resolves the current decision by token.
            var copy = current with { Opening = null, Actions = [] };
            await controller.RunAsync(() => controller.SubmitIntentAsync(copy, new PlaceOpeningIntent(current.Opening!.Candidates[0].InstanceId, [])));
            Check.True(await host.On(() => controller.Presentation?.Decision?.Token != current.Token && !controller.Faulted));
        }
        finally { await controller.CloseAsync(); }
    }
    private static (CardDatabase Cards, Ruleset Rules, DeckList[] Decks) Fixture()
    {
        string root = World.RepoRoot();
        return (CardDatabase.FromDirectory(Path.Combine(root, "data/cards")),
            Ruleset.LoadFromFile(Path.Combine(root, "data/rulesets/pocket-v2.json")),
            new[] { "honey-gather", "mega-greninja-ex" }.Select(id =>
                DeckList.LoadFromFile(Path.Combine(root, "data/decks", id + ".json"))).ToArray());
    }

    private static async Task PlayMatch()
    {
        using var host = new SingleThreadHost();
        var (cards, rules, decks) = Fixture();
        var controller = await host.On(() => new MatchController(cards, rules, () => 1122));
        var publications = new List<int>();
        await host.On(() => { controller.ViewChanged += () => publications.Add(Environment.CurrentManagedThreadId); return true; });
        string path = Path.Combine(Path.GetTempPath(), "pocket-controller-" + Guid.NewGuid().ToString("N") + ".pocketmatch");
        try
        {
            await controller.RunAsync(() => controller.StartAsync(decks[0], decks[1], SeatController.Human));
            var rng = GameDriver.AgentRng(1122);
            var players = new Dictionary<string, HeuristicAgent>
            {
                ["Player 1"] = new("Player 1", cards, rng), ["Player 2"] = new("Player 2", cards, rng),
            };
            bool finished = false, saved = false;
            int submits = 0, choices = 0;
            for (int step = 0; step < 400; step++)
            {
                var state = await host.On(() => (controller.NextViewer, controller.Update, controller.Presentation));
                if (state.NextViewer != null) { await controller.RunAsync(controller.RevealAsync); continue; }
                var update = state.Update ?? throw new Exception("Expected a seat publication");
                if (update.View.Status == GameStatus.Finished)
                {
                    Check.True(state.Presentation?.Result != null);
                    finished = true;
                    break;
                }
                var request = update.Decision ?? throw new Exception("Expected an offered decision");
                var decision = state.Presentation!.Decision!;
                var script = players[update.View.ViewerId!];
                PlayerAction action = request.Request.Kind switch
                {
                    DecisionKind.Setup => script.DecideSetup(update.View),
                    DecisionKind.PendingChoice => script.DecidePendingChoice(update.View, request.Request.Legal.OfType<SubmitChoiceAction>().ToArray()),
                    _ => script.DecideAction(update.View, request.Request.Legal) ?? new EndTurnAction(update.View.ViewerId!),
                };
                MatchIntent intent = action switch
                {
                    SetupPlacementAction setup => new PlaceOpeningIntent(setup.ActiveInstanceId, [.. setup.BenchInstanceIds]),
                    SubmitChoiceAction choice => new AnswerChoiceIntent(PresentationAdapter.ToView(choice.Response)),
                    _ => new SelectActionIntent(request.Request.Legal.ToList().FindIndex(offered => offered == action)),
                };
                int before = await host.On(() => publications.Count);
                await controller.RunAsync(() => controller.SubmitIntentAsync(decision, intent));
                Check.True(await host.On(() => publications.Count > before && !controller.Faulted));
                submits++;
                if (intent is AnswerChoiceIntent) choices++;
                if (!saved)
                {
                    await controller.RunAsync(() => controller.SaveAsync(path));
                    await controller.RunAsync(() => controller.RestoreAsync(path));
                    saved = true;
                }
            }
            Check.True(finished && saved && submits > 10 && choices > 0, "host covers setup, actions, choices, save/resume and completion");
            await controller.RunAsync(() => controller.SaveAsync(path));
            var replay = await controller.ReadReplayAsync(path);
            Check.True(replay.Recording.Actions.Count > 10);
            await host.On(() => { Check.True(publications.All(id => id == host.ThreadId)); return true; });
        }
        finally { await controller.CloseAsync(); File.Delete(path); }
    }

    private static async Task CheckAffinity()
    {
        using var host = new SingleThreadHost();
        var (cards, rules, decks) = Fixture();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var events = new List<(int Thread, bool Current)>();
        var controller = await host.On(() => new MatchController(cards, rules, () => 1122, async session =>
        {
            entered.TrySetResult();
            await release.Task.ConfigureAwait(false);
            return await session.AdvanceAsync().ConfigureAwait(false);
        }));
        await host.On(() =>
        {
            void Observe() => events.Add((Environment.CurrentManagedThreadId, controller.ExecutionContext.IsCurrent));
            controller.ViewChanged += Observe; controller.CommandStateChanged += Observe;
            return true;
        });
        Task start = Task.Run(() => controller.RunAsync(() => controller.StartAsync(decks[0], decks[1], SeatController.Human)));
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Task.Run(() => controller.RunAsync(() => throw new Exception("busy command must not execute")));
            Check.True(await host.On(() => controller.Busy && controller.Message.Contains("Another command")));
        }
        finally { release.TrySetResult(); await start; }
        await controller.RunAsync(controller.RevealAsync);
        Check.True(await host.On(() => !controller.Busy && controller.Presentation != null
            && events.Count > 3 && events.All(e => e.Thread == host.ThreadId && e.Current)));
        await controller.CloseAsync();
    }

    private static async Task CheckClose()
    {
        using var host = new SingleThreadHost();
        var (cards, rules, decks) = Fixture();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        IMatchSession? candidate = null;
        var controller = await host.On(() => new MatchController(cards, rules, () => 1122, async session =>
        {
            candidate = session; entered.TrySetResult();
            await release.Task.ConfigureAwait(false);
            return await session.AdvanceAsync().ConfigureAwait(false);
        }));
        Task start = controller.RunAsync(() => controller.StartAsync(decks[0], decks[1], SeatController.Human));
        Task? close = null;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            close = controller.CloseAsync(); // already off-owner; enqueue before the following observation
            await host.On(() => { Check.True(controller.Closing); return true; });
            Check.True(!close.IsCompleted, "close yields the context while the command drains");
        }
        finally { release.TrySetResult(); await start; if (close != null) await close; else await controller.CloseAsync(); }
        Check.True(await host.On(() => controller.Closing && !controller.Busy && controller.Presentation == null));
        bool disposed = false;
        try { await candidate!.CaptureAsync(); } catch (ObjectDisposedException) { disposed = true; }
        Check.True(disposed, "the unpublished candidate was disposed after close");
    }

    private static void CheckMissingContext()
    {
        var original = SynchronizationContext.Current;
        try
        {
            foreach (var context in new SynchronizationContext?[] { null, new() })
            {
                SynchronizationContext.SetSynchronizationContext(context);
                bool rejected = false;
                try { ControllerExecutionContext.CaptureCurrent(); } catch (InvalidOperationException) { rejected = true; }
                Check.True(rejected);
            }
        }
        finally { SynchronizationContext.SetSynchronizationContext(original); }
    }

    private static async Task CheckCommandFailure()
    {
        using var host = new SingleThreadHost();
        var (cards, rules, _) = Fixture();
        var controller = await host.On(() => new MatchController(cards, rules, () => 1122));
        var events = new List<bool>();
        await host.On(() => { controller.CommandStateChanged += () => events.Add(controller.ExecutionContext.IsCurrent); return true; });
        await controller.RunAsync(() => Task.Run(() => throw new InvalidOperationException("expected command failure")));
        Check.True(await host.On(() => !controller.Busy && controller.Message == "expected command failure"
            && events.Count >= 3 && events.All(current => current)));
        await controller.CloseAsync();
    }

    private sealed class ForeignThreadContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state) => ThreadPool.QueueUserWorkItem(_ => callback(state));
    }
    private static async Task CheckInvalidDispatch()
    {
        var original = SynchronizationContext.Current;
        ControllerExecutionContext execution;
        try { SynchronizationContext.SetSynchronizationContext(new ForeignThreadContext()); execution = ControllerExecutionContext.CaptureCurrent(); }
        finally { SynchronizationContext.SetSynchronizationContext(original); }
        bool ran = false, rejected = false;
        try { await Task.Run(() => execution.InvokeAsync(() => { ran = true; return Task.CompletedTask; })); }
        catch (InvalidOperationException) { rejected = true; }
        Check.True(rejected && !ran);
    }

    private sealed class SingleThreadHost : IDisposable
    {
        private sealed class HostContext(BlockingCollection<Action> queue) : SynchronizationContext
        {
            public override void Post(SendOrPostCallback callback, object? state) => queue.Add(() => callback(state));
        }
        private readonly BlockingCollection<Action> _queue = new();
        private readonly Thread _thread;
        private readonly ControllerExecutionContext _execution;
        public int ThreadId => _thread.ManagedThreadId;
        public SingleThreadHost()
        {
            var ready = new TaskCompletionSource<ControllerExecutionContext>(TaskCreationOptions.RunContinuationsAsynchronously);
            _thread = new Thread(() =>
            {
                SynchronizationContext.SetSynchronizationContext(new HostContext(_queue));
                ready.SetResult(ControllerExecutionContext.CaptureCurrent());
                foreach (var action in _queue.GetConsumingEnumerable()) action();
            }) { IsBackground = true, Name = "Portable controller host" };
            _thread.Start();
            _execution = ready.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        }
        public Task<T> On<T>(Func<T> read) => _execution.InvokeAsync(() => Task.FromResult(read()));
        public void Dispose()
        {
            _queue.CompleteAdding();
            if (!_thread.Join(TimeSpan.FromSeconds(5))) throw new Exception("Controller host did not drain");
            _queue.Dispose();
        }
    }
}
