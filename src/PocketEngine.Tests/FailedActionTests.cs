using System.Collections.Concurrent;
using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Client.Core;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Presentation;

namespace PocketEngine.Tests;

/// <summary>
/// The whole-action guarantee (Milestone 6 G5): a player never sees or acts on half an action. Matches are played through the client's session until every
/// kind of step has come up: the opening, each kind of action, choices, and a Checkup with damage and a Knock Out. Each of those steps is then played
/// again once per event it raises, the opponent's answer included, with the engine failing at that event. Wherever it fails, the match must stop on the
/// last whole board, take no input, and let a new match start. The engine does not roll a failed action back; the client keeps it out of sight.
/// </summary>
public static class FailedActionTests
{
    /// <summary>What has to fail at least once. A match that no longer brings one of these up fails the test, so the sweep cannot quietly shrink.</summary>
    private static readonly string[] Wanted =
    [
        "opening", "Bench", "Evolve", "AttachEnergy", "PlayTrainer", "Retreat", "Attack", "UseAbility", "EndTurn", "choice", "Knock Out", "Checkup damage", "Checkup Knock Out",
    ];

    private const string You = "Player 1";
    private sealed record Step(string Kind, LocalMatchFile File, MatchIntent Intent);

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Whole actions (M6 G5): the engine failing at any event of any kind of action, choice or Checkup stops the match on the last whole board, with no input and a new match one step away",
            () => Complete(EveryStep()));
        yield return ("Whole actions (M6 G5): a game that fails its checks after the action stops the match the same way", () => Complete(UnsoundGame()));
        yield return ("Whole actions (M6 G5): a match that could not be started says so and leaves the match on screen playable", () => Complete(FailedStart()));
        yield return ("Whole actions (M6 G5): when nothing was lost the match is paused, not stopped, and trying again takes it up where it was", () => Complete(Paused()));
    }

    private static async Task EveryStep()
    {
        var steps = await Record();
        var missing = Wanted.Except(steps.Select(s => s.Kind)).ToArray();
        Check.True(missing.Length == 0, "the recorded matches no longer bring up: " + string.Join(", ", missing));
        var catalog = Catalog(steps.ToDictionary(s => "step " + s.Kind, s => s.File, StringComparer.Ordinal));
        int failures = 0;
        foreach (var step in steps)
        {
            // Unharmed first: how many events the step raises, and that it plays from this file at all.
            int events = await Play(catalog, step, failAt: null);
            Check.True(events > 0, step.Kind + " raised no event");
            for (int at = 1; at <= events; at++, failures++) await Play(catalog, step, at, startAgain: at == events);
        }
        Console.WriteLine($"# whole actions: {failures} failures injected into {steps.Count} kinds of step");
    }

    /// <summary>Plays one step from its file, with the engine failing at event number <paramref name="failAt"/>. Returns how many events it raised.</summary>
    private static async Task<int> Play(PreparedMatchCatalog catalog, Step step, int? failAt, bool startAgain = false)
    {
        string where = step.Kind + (failAt == null ? "" : ", failing at event " + failAt);
        using var host = new SingleThreadHost();
        var table = await host.On(() => new Table(catalog));
        try
        {
            await table.Session.StartAsync("step " + step.Kind);
            await host.On(table.Acknowledge);
            table.Arm(failAt);
            var decision = await host.On(() => table.Session.Controller.Presentation!.Decision!);
            await table.Session.Controller.RunAsync(() => table.Session.Controller.SubmitIntentAsync(decision, step.Intent));
            if (failAt == null)
            {
                Check.Eq(MatchTrouble.None, await host.On(() => table.Session.Trouble), where);
                if (step.Kind.Contains("Knock Out") || step.Kind.Contains("Checkup")) Check.True(Tags("", table.Raised).Contains(step.Kind), where + ": the step plays differently from its file");
                return table.Events;
            }
            await Stopped(host, table, where);
            if (startAgain) await StartsAgain(host, table, where);
            return table.Events;
        }
        finally { await table.Session.CloseAsync(); }
    }

    private static async Task Stopped(SingleThreadHost host, Table table, string where)
    {
        var session = table.Session;
        string Shown() => Board(session.Controller.Presentation!);
        await host.On(() =>
        {
            Check.Eq(MatchTrouble.Stopped, session.Trouble, where);
            var shown = session.Controller.Presentation!;
            Check.Eq(table.LastWhole, Board(shown), where + ": the board is the last whole one");
            Check.Eq(table.ActionStart, shown.EventCursor, where + ": nothing of the failed action is told");
            Check.True(shown is { IsReadOnly: true, Decision: null, Result: null }, where + ": the board asks and offers nothing");
            Check.True(session.Controller.MessageReference.Key == "failure.operation" && session.FeedbackIn(false).Contains("The match stopped", StringComparison.Ordinal), where + ": " + session.FeedbackIn(false));
            table.Acknowledge();
            Check.True(!session.CanAdmit(DisplayStamp.Of(shown)) && !session.CanConcede && session.ChoiceDraftAnswer == null && !session.IsTargeting, where + ": input is still taken");
            var spanish = session.Project(true)!;
            Check.True(spanish is { IsReadOnly: true, Decision: null, Result: null }, where + ": a language switch reopens the board");
            Check.Eq(DisplayStamp.Of(shown), DisplayStamp.Of(spanish), where);
            return 0;
        });
        // Coming back to the app reads the match again, and trying again is only for a paused one: neither may show the half-changed game or go on.
        int events = table.Events;
        await session.ResumeAsync(table.Surface);
        await session.TryAgainAsync();
        Check.Eq(table.LastWhole, await host.On(Shown), where + ": the board after coming back to the app");
        Check.Eq(MatchTrouble.Stopped, await host.On(() => session.Trouble), where);
        Check.Eq(events, table.Events, where + ": the engine went on");
    }

    private static async Task StartsAgain(SingleThreadHost host, Table table, string where)
    {
        table.Arm(null);
        await table.Session.StartNewMatchAsync("pikachu-ex", "honey-gather");
        await host.On(() =>
        {
            table.Acknowledge();
            var model = table.Session.Controller.Presentation!;
            Check.True(table.Session.Trouble == MatchTrouble.None && model is { IsReadOnly: false, Decision.Opening: not null } && table.Session.CanAdmit(DisplayStamp.Of(model)),
                where + ": a new match does not start");
            return 0;
        });
    }

    private static async Task UnsoundGame()
    {
        var catalog = Catalog();
        using var host = new SingleThreadHost();
        var table = await host.On(() => new Table(catalog));
        await table.Session.StartAsync(ClientScenarios.Default);
        await host.On(table.Acknowledge);
        table.Arm(null); table.Unsound = true;
        var decision = await host.On(() => table.Session.Controller.Presentation!.Decision!);
        await table.Session.Controller.RunAsync(() => table.Session.Controller.SubmitIntentAsync(decision, new SelectActionIntent(decision.Actions.First(a => a.Role == ActionRole.AttachEnergy).Id)));
        await Stopped(host, table, "an unsound game");
        table.Unsound = false;
        await StartsAgain(host, table, "an unsound game");
        await table.Session.CloseAsync();
    }

    private static async Task FailedStart()
    {
        var catalog = Catalog();
        using var host = new SingleThreadHost();
        var table = await host.On(() => new Table(catalog));
        await table.Session.StartAsync(ClientScenarios.Default);
        await host.On(table.Acknowledge);
        string before = await host.On(() => Board(table.Session.Controller.Presentation!));
        // The opponent places first, so a new match can fail before the player is asked anything.
        table.Arm(1);
        string? said = null;
        try { await table.Session.StartNewMatchAsync("pikachu-ex", "honey-gather"); } catch (InvalidOperationException error) { said = error.Message; }
        Check.True(said?.Contains("could not be started", StringComparison.Ordinal) == true, "the failed start was not reported");
        await host.On(() =>
        {
            table.Acknowledge();
            var model = table.Session.Controller.Presentation!;
            Check.Eq(before, Board(model), "the match on screen changed");
            Check.True(table.Session.Trouble == MatchTrouble.None && table.Session.CanAdmit(DisplayStamp.Of(model)), "the match on screen is no longer playable");
            return 0;
        });
        await StartsAgain(host, table, "after a failed start");
        await table.Session.CloseAsync();
    }

    private static async Task Paused()
    {
        var catalog = Catalog();
        foreach (bool display in new[] { true, false })
        {
            string where = display ? "a board that could not be drawn" : "an opponent that did not answer";
            using var host = new SingleThreadHost();
            var table = await host.On(() => new Table(catalog));
            var session = table.Session;
            await session.StartAsync(ClientScenarios.Default);
            await host.On(table.Acknowledge);
            await host.On(() =>
            {
                if (display) session.Controller.ProjectForTest = (_, _, _) => throw new InvalidOperationException("injected display failure");
                else table.Local!.BeforeAgentDecisionForTest = () => Task.FromException(new TimeoutException("injected agent failure"));
                return 0;
            });
            var stamp = (await host.On(() => session.CurrentStamp))!.Value;
            var end = await host.On(() => session.Project(false)!.Decision!.Actions.Single(a => a.Role == ActionRole.EndTurn).Id);
            Check.True(await session.SubmitAsync(stamp, end), where);
            await host.On(() =>
            {
                table.Acknowledge();
                Check.Eq(MatchTrouble.Paused, session.Trouble, where);
                Check.True(!session.CanAdmit(session.CurrentStamp!.Value), where + ": input is still taken");
                session.Controller.ProjectForTest = null; table.Local!.BeforeAgentDecisionForTest = null;
                return 0;
            });
            // A board that could not be drawn is drawn by the first try; the match goes on with the next one.
            for (int tries = 0; tries < 2 && await host.On(() => session.Trouble) == MatchTrouble.Paused; tries++) await session.TryAgainAsync();
            await host.On(() =>
            {
                table.Acknowledge();
                Check.True(session.Trouble == MatchTrouble.None && session.Controller.Presentation is { Decision: not null, IsStale: false } model && session.CanAdmit(DisplayStamp.Of(model)), where + ": the match did not go on");
                return 0;
            });
            await session.CloseAsync();
        }
    }

    // ----- Finding the steps -----

    /// <summary>The match-ups played to find the steps, in order, until every kind has come up. The first deck is the player's.</summary>
    private static readonly (string You, string Them)[] MatchUps =
    [
        ("venusaur-ex-exeggutor-ex", "pikachu-ex"), ("mewtwo-ex-gardevoir", "honey-gather"), ("gengar-umbreon", "venusaur-ribombee"), ("mega-victreebel-ex", "pikachu-ex"),
        ("mega-victreebel-ex", "honey-gather"), ("umbreon-pidgeot", "mega-victreebel-ex"), ("dragapult", "mega-victreebel-ex"), ("grimsley", "gengar-umbreon"),
    ];

    /// <summary>Plays matches as the player, preferring a kind of action not seen yet, and keeps the first step of each kind with the match file from just before it.</summary>
    private static async Task<List<Step>> Record()
    {
        var catalog = Catalog();
        var found = new Dictionary<string, Step>(StringComparer.Ordinal);
        for (int round = 0; round < MatchUps.Length * 2 && Wanted.Any(kind => !found.ContainsKey(kind)); round++)
        {
            var (you, them) = MatchUps[round % MatchUps.Length];
            long seed = 5000 + round;
            using var host = new SingleThreadHost();
            var table = await host.On(() => new Table(catalog, seed));
            var session = table.Session;
            await session.StartNewMatchAsync(you, them);
            var script = new HeuristicAgent(You, TestData.Released, GameDriver.AgentRng(seed));
            for (int turn = 0; turn < 300; turn++)
            {
                var (update, decision) = await host.On(() => (session.Controller.Update!, session.Controller.Presentation!.Decision));
                if (decision == null) break;
                var request = update.Decision!.Request;
                var fresh = decision.Actions.FirstOrDefault(a => a.Role != ActionRole.EndTurn && Wanted.Contains(a.Role.ToString()) && !found.ContainsKey(a.Role.ToString()));
                MatchIntent intent = request.Kind switch
                {
                    DecisionKind.Setup when script.DecideSetup(update.View) is var setup => new PlaceOpeningIntent(setup.ActiveInstanceId, [.. setup.BenchInstanceIds]),
                    DecisionKind.PendingChoice => new AnswerChoiceIntent(PresentationAdapter.ToView(((SubmitChoiceAction)script.DecidePendingChoice(update.View, request.Legal.OfType<SubmitChoiceAction>().ToArray())).Response)),
                    _ => new SelectActionIntent(fresh?.Id ?? ActionIdentity.For(script.DecideAction(update.View, request.Legal) ?? new EndTurnAction(You))),
                };
                string kind = request.Kind switch
                {
                    DecisionKind.Setup => "opening", DecisionKind.PendingChoice => "choice",
                    _ => decision.Actions.Single(a => a.Id == ((SelectActionIntent)intent).Id).Role.ToString(),
                };
                var file = await table.Local!.CaptureAsync();
                table.Arm(null);
                await session.Controller.RunAsync(() => session.Controller.SubmitIntentAsync(decision, intent));
                Check.Eq(MatchTrouble.None, await host.On(() => session.Trouble), $"{you} against {them}, step {turn}: {kind}");
                foreach (string tag in Tags(kind, table.Raised)) found.TryAdd(tag, new(tag, file, intent));
            }
            await session.CloseAsync();
        }
        return [.. found.Values.Where(s => Wanted.Contains(s.Kind))];
    }

    /// <summary>The kinds a played step counts as: its own, and a Knock Out or the Checkup's work when it brought them.</summary>
    private static IEnumerable<string> Tags(string kind, IReadOnlyList<GameEvent> events)
    {
        yield return kind;
        // Only the player's own step: the opponent chooses afresh when the step is played again, so what it did then may differ.
        var own = events.TakeWhile(e => e.Data is not TurnStarted).ToList();
        int ended = own.FindIndex(e => e.Data is TurnEnded);
        if (own.Take(ended < 0 ? own.Count : ended).Any(e => e.Data is PokemonKnockedOut)) yield return "Knock Out";
        if (ended < 0) yield break;
        if (own.Skip(ended).Any(e => e.Data is DamageApplied)) yield return "Checkup damage";
        if (own.Skip(ended).Any(e => e.Data is PokemonKnockedOut)) yield return "Checkup Knock Out";
    }

    // ----- The table -----

    /// <summary>What the player sees of a board: everything on it, and every line of the Battle Log.</summary>
    private static string Board(BattlefieldPresentation model) =>
        JsonSerializer.Serialize(new { model.Player, model.Opponent, model.Hand, model.Stadium, model.Turn, History = model.Events.History });

    /// <summary>A client session as the app makes it (each opponent move is shown before the next), whose engine can be told to fail at an event.</summary>
    private sealed class Table
    {
        private RulesEngine? _engine;
        private int _next, _failAt;
        public ClientSession Session { get; }
        public LocalGameSession? Local { get; private set; }
        public long Surface { get; }
        public List<GameEvent> Raised { get; } = [];
        public int Events => Raised.Count;
        /// <summary>The number of the first event of the action being carried out.</summary>
        public int ActionStart { get; private set; }
        public string LastWhole { get; private set; } = "";
        public bool Unsound { get; set; }

        public Table(PreparedMatchCatalog catalog, long seed = 700)
        {
            Session = new ClientSession(catalog, nextSeed: () => seed++) { AiPacing = TimeSpan.FromMilliseconds(1) };
            Session.Controller.SessionTransformForSpike = made =>
            {
                Local = (LocalGameSession)made;
                Local.BeforeSubmissionForTest = () => ActionStart = _next;
                Local.ConfigureEngineForTest(engine => { _engine = engine; engine.VerifyInvariants = true; engine.Observe(You, Raise); });
                return made;
            };
            Session.Controller.ViewChanged += () =>
            {
                if (!Session.Controller.Faulted && Session.Controller.Presentation is { } model) { LastWhole = Board(model); _next = model.EventCursor; }
                // As the app's table does with every board it draws: the opponent's next step waits for it.
                Acknowledge();
            };
            Surface = Session.AttachSurface();
        }

        /// <summary>From here on, events are counted, and the engine fails at number <paramref name="failAt"/>, if any.</summary>
        public void Arm(int? failAt) { Raised.Clear(); _failAt = failAt ?? 0; }

        private void Raise(GameEvent evt)
        {
            Raised.Add(evt); _next = evt.Seq + 1;
            if (Unsound) _engine!.State.Player(You).Points = -1;
            if (Raised.Count == _failAt) throw new InvalidOperationException("injected engine failure");
        }

        public int Acknowledge() { if (Session.CurrentStamp is { } stamp) Session.Acknowledge(Surface, stamp); return 0; }
    }

    /// <summary>The packaged content, as the client loads it, with these prepared matches.</summary>
    private static PreparedMatchCatalog Catalog(IReadOnlyDictionary<string, LocalMatchFile>? steps = null)
    {
        string root = World.RepoRoot(), cards = Path.Combine(root, "data/cards");
        var sets = Directory.GetFiles(cards, "*.json", SearchOption.AllDirectories)
            .Where(path => Path.GetRelativePath(cards, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0]
                is not (CardDatabase.ReviewNeededFolder or CardDatabase.WorkInProgressFolder))
            .OrderBy(path => path, StringComparer.Ordinal).Select(File.ReadAllText);
        var matches = steps?.ToDictionary(s => s.Key, s => s.Value.ToJson(), StringComparer.Ordinal)
            ?? new Dictionary<string, string>(StringComparer.Ordinal) { [ClientScenarios.Default] = File.ReadAllText(Path.Combine(root, "data/client-fixtures", ClientScenarios.Default + ".pocketmatch")) };
        return PreparedMatchCatalog.Load(sets, [File.ReadAllText(Path.Combine(root, "data/rulesets/pocket-v4.json"))], "pocket-v4", matches,
            decks: Directory.GetFiles(Path.Combine(root, "data/decks"), "*.json").ToDictionary(path => Path.GetFileNameWithoutExtension(path), File.ReadAllText, StringComparer.Ordinal));
    }

    private static void Complete(Task task) => task.WaitAsync(TimeSpan.FromMinutes(3)).GetAwaiter().GetResult();

    /// <summary>A single-threaded synchronization context like a UI thread's: the controller and the session live on it.</summary>
    private sealed class SingleThreadHost : IDisposable
    {
        private sealed class HostContext(BlockingCollection<Action> queue) : SynchronizationContext
        {
            public override void Post(SendOrPostCallback callback, object? state) => queue.Add(() => callback(state));
        }
        private readonly BlockingCollection<Action> _queue = new();
        private readonly Thread _thread;
        private readonly ControllerExecutionContext _execution;
        public SingleThreadHost()
        {
            var ready = new TaskCompletionSource<ControllerExecutionContext>(TaskCreationOptions.RunContinuationsAsynchronously);
            _thread = new Thread(() =>
            {
                SynchronizationContext.SetSynchronizationContext(new HostContext(_queue));
                ready.SetResult(ControllerExecutionContext.CaptureCurrent());
                foreach (var action in _queue.GetConsumingEnumerable()) action();
            }) { IsBackground = true, Name = "Failed action host" };
            _thread.Start();
            _execution = ready.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        }
        public Task<T> On<T>(Func<T> read) => _execution.InvokeAsync(() => Task.FromResult(read()));
        public void Dispose()
        {
            _queue.CompleteAdding();
            if (!_thread.Join(TimeSpan.FromSeconds(5))) throw new Exception("Failed action host did not drain");
            _queue.Dispose();
        }
    }
}
