using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Client.Core;
using PocketEngine.Engine;
using PocketEngine.Model;
using Host = PocketEngine.Tests.ClientCoreTests.SingleThreadHost;

namespace PocketEngine.Tests;

/// <summary>Two tables, each with its own controller and UI thread, at the two seats of one match (Milestone 11, phase N1).</summary>
public static class SharedMatchTests
{
    internal const int Matches = 200;

    public static IEnumerable<(string, Action)> All()
    {
        yield return ($"Shared match: {Matches} matches between two tables finish, every move is its own update at each table, and each replays to the same result at both", PlayMatches);
        yield return ("Shared match: both players place at once in either order; the other's placement shows face down and keeps the draft, and no table asks for a hand-over", () => Complete(PlaceTogether()));
        yield return ("Shared match: a seat speaks for its own player only, and gives away neither the recording nor the seed", () => Complete(SeatScope()));
        yield return ("Shared match: quick moves wait at the seat, each with its own events, and a paced table shows them one at a time", () => Complete(QuickMoves()));
        yield return ("Shared match: a concede shows at the other table at once, also while that player is deciding", () => Complete(ConcedeOnOtherTurn()));
        yield return ("Shared match: a concede while a table is still catching up leaves every queued move its own update, before the result", () => Complete(ConcedeWhileCatchingUp()));
        yield return ("Shared match: an engine fault stops both tables without a result", () => Complete(FaultStopsBoth()));
        yield return ("Shared match: a board that could not be drawn is drawn again and catches up with the moves made meanwhile", () => Complete(RecoverDisplay()));
        yield return ("Shared match: the match ends with its last seat, and a table that leaves does not end it for the other", () => Complete(Leaving()));
        yield return ("Shared match (client): a session joins a seat, waits for the opponent without being busy, and goes on when they move", () => Complete(JoinFromClient()));
    }

    internal static void Complete(Task test) => test.WaitAsync(TimeSpan.FromSeconds(60)).GetAwaiter().GetResult();
    internal static string Json(object value) => JsonSerializer.Serialize(value, value.GetType(), ActionJson.Options);
    internal static string EventJson(PocketEngine.Events.GameEvent evt) => JsonSerializer.Serialize(new { evt.Seq, evt.Type, evt.Payload });

    private static readonly Lazy<PreparedMatchCatalog> Content = new(() => ClientCoreTests.Catalog());
    private static readonly Lazy<string[]> Decks = new(() => [.. Content.Value.Decks.Where(d => d.IsPlayableUnder(Content.Value.DefaultRulesetId)).Select(d => d.Id)]);
    /// <summary>A match between two decks named here, so that a deck added to the game does not deal these tests another match.</summary>
    internal static Task<SharedMatch> Deal(long seed) => Content.Value.ShareAsync("honey-gather", "mega-greninja-ex", seed: seed);
    /// <summary>A match between two of all the decks the game has, picked by the seed.</summary>
    private static Task<SharedMatch> DealAny(long seed) =>
        Content.Value.ShareAsync(Decks.Value[(int)(seed % Decks.Value.Length)], Decks.Value[(int)((seed * 7 + 3) % Decks.Value.Length)], seed: seed);

    /// <summary>One player's table. Alone it answers nothing; <see cref="PlayAsync"/> lets a simple player answer every decision.</summary>
    internal sealed class Table : IAsyncDisposable
    {
        public Host Host { get; } = new();
        public MatchController Controller { get; private init; } = null!;
        public ISharedSeat Seat { get; private init; } = null!;
        public List<SeatUpdate> Shown { get; } = [];
        private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _handedOver;
        private HeuristicAgent _script = null!;

        public static async Task<Table> SitAsync(ISharedSeat seat, TimeSpan pacing = default, long scriptSeed = 1)
        {
            var host = new Host();
            var controller = await host.On(() => Content.Value.CreateController());
            var table = new Table(host) { Controller = controller, Seat = seat, _script = new(seat.PlayerId, TestData.Released, GameDriver.AgentRng(scriptSeed)) };
            await host.On(() =>
            {
                controller.AiPacing = pacing;
                controller.ViewChanged += () =>
                {
                    table._handedOver |= controller.NextViewer != null;
                    if (controller.Update is { } update && (table.Shown.Count == 0 || table.Shown[^1].Revision < update.Revision)) table.Shown.Add(update);
                };
                controller.CommandStateChanged += table.Signal; controller.ViewChanged += table.Signal;
                return true;
            });
            await controller.JoinAsync(seat);
            return table;
        }
        private Table(Host host) => Host = host;
        private void Signal() { var changed = _changed; _changed = new(TaskCreationOptions.RunContinuationsAsynchronously); changed.TrySetResult(); }

        /// <summary>Waits until the controller is in a state, looking again after each of its changes.</summary>
        public async Task Until(Func<MatchController, bool> state, string what)
        {
            var limit = Task.Delay(TimeSpan.FromSeconds(30));
            while (true)
            {
                var (there, changed) = await Host.On(() => (state(Controller), _changed.Task));
                if (there) return;
                if (await Task.WhenAny(changed, limit) == limit) throw new Exception(Seat.PlayerId + " never reached: " + what);
            }
        }

        public MatchIntent Answer(SeatUpdate update)
        {
            var request = update.Decision!.Request;
            PlayerAction action = request.Kind switch
            {
                DecisionKind.Setup => _script.DecideSetup(update.View),
                DecisionKind.PendingChoice => _script.DecidePendingChoice(update.View, request.Legal.OfType<SubmitChoiceAction>().ToArray()),
                _ => _script.DecideAction(update.View, request.Legal) ?? new EndTurnAction(Seat.PlayerId),
            };
            return action switch
            {
                SetupPlacementAction setup => new PlaceOpeningIntent(setup.ActiveInstanceId, [.. setup.BenchInstanceIds]),
                SubmitChoiceAction choice => new AnswerChoiceIntent(PresentationAdapter.ToView(choice.Response)),
                // The simple player may name the answer to a card's choice along with the card; a table is offered the card, and asked for the choice after.
                PlayTrainerAction trainer => Offer(trainer with { Choice = null }),
                AttackAction attack => Offer(attack with { Choice = null }),
                UseAbilityAction ability => Offer(ability with { Choice = null }),
                _ => Offer(action),
            };
            static SelectActionIntent Offer(PlayerAction action) => new(ActionIdentity.For(action));
        }

        public async Task AnswerAsync()
        {
            var (update, decision) = await Host.On(() => (Controller.Update!, Controller.Presentation!.Decision!));
            var answer = Answer(update);
            await Controller.SubmitIntentAsync(decision, answer);
            Check.True(await Host.On(() => Controller.Presentation?.Decision?.Token != decision.Token && !Controller.InputBlocked), "the answer is accepted: " + Json(answer));
        }

        public async Task PlayAsync()
        {
            for (int step = 0; step < 1500; step++)
            {
                await Until(c => c.Presentation is { Decision: not null } or { Result: not null } || c.InputBlocked, "a decision or the result");
                Check.False(await Host.On(() => Controller.InputBlocked), "the match goes on");
                if (await Host.On(() => Controller.Presentation!.Result != null)) return;
                await AnswerAsync();
            }
            throw new Exception("The match did not finish.");
        }

        public async ValueTask DisposeAsync()
        {
            await Controller.CloseAsync();
            await Controller.DrainShutdownAsync();
            Host.Dispose();
            Check.False(_handedOver, "a shared match never asks to hand the device over");
        }
    }

    /// <summary>How a match ended at each table, without the id that every match has of its own, and whether a table showed the other's opening placement before its own.</summary>
    internal sealed record Ending(string First, string Second, bool SawPlacement);

    /// <summary>The endings of the matches in one program, for the same matches over a connection to be compared with.</summary>
    internal static readonly Lazy<Ending[]> Endings = new(() => PlayAll(seed => PlayMatch(seed)));

    private static void PlayMatches() => Check.True(Endings.Value.Any(ending => ending.SawPlacement), "in some matches a table saw the other's placement before its own");

    internal static Ending[] PlayAll(Func<long, Task<Ending>> play)
    {
        var endings = new Ending[Matches];
        Parallel.For(0, Matches, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 1, 4) }, index =>
        {
            long seed = 9000 + index;
            try { endings[index] = play(seed).WaitAsync(TimeSpan.FromSeconds(120)).GetAwaiter().GetResult(); }
            catch (Exception error) { throw new Exception("seed " + seed + ": " + error.Message, error); }
        });
        return endings;
    }

    /// <summary>Plays the match of a seed to its end. The second table sits at the seat <paramref name="reach"/> makes of the match's own.</summary>
    internal static async Task<Ending> PlayMatch(long seed, Func<ISharedSeat, Task<ISharedSeat>>? reach = null, Action<RecordedGame, Ruleset>? played = null)
    {
        await using var match = await DealAny(seed);
        await using var first = await Table.SitAsync(match.First, scriptSeed: seed);
        await using var second = await Table.SitAsync(reach == null ? match.Second : await reach(match.Second), scriptSeed: seed + 1);
        await Task.WhenAll(first.PlayAsync(), second.PlayAsync());

        var recording = (await match.CaptureResultAsync()).Value!.ReadRecording();
        var rules = await first.Host.On(() => first.Controller.ActiveRuleset);
        bool sawPlacement = false;
        foreach (var table in new[] { first, second })
        {
            string player = table.Seat.PlayerId, other = player == "Player 1" ? "Player 2" : "Player 1";
            var shown = table.Shown;
            var replay = new LocalMatchReplay(recording, rules, TestData.Released, player);
            var step = replay.Read();
            var events = step.Events.ToList();
            var ends = new List<int> { step.NextEventSequence };
            while (!replay.AtEnd) { step = replay.Next(); events.AddRange(step.Events); ends.Add(step.NextEventSequence); }
            Check.Eq(Json(step.View), Json(shown[^1].View), "the table ends on the replayed board");
            Check.Seq(events.Select(EventJson), shown.SelectMany(update => update.Events).Select(EventJson), "each event is shown once, in order");
            // The table that places second may have sent its placement before the other's reached it: that one step can arrive with its own.
            bool merged = shown.Count == ends.Count - 1;
            if (merged) ends.RemoveAt(1); else sawPlacement |= shown[1].Decision?.Opening != null;
            Check.Seq(ends, shown.Select(update => update.NextEventSequence), "one update for each move");
            Check.True(shown.All(update => update.View.Player(other).Hand.Count == 0 && update.View.Players.Values.All(p => p.Deck.Count == 0)),
                "neither the other hand nor a deck's order reaches the table");
        }
        played?.Invoke(recording, rules);
        return new(Last(first), Last(second), sawPlacement);
        static string Last(Table table) => Json(table.Shown[^1].View with { GameId = "" });
    }

    private static async Task PlaceTogether()
    {
        await using var match = await Deal(31);
        await using var first = await Table.SitAsync(match.First);
        await using var second = await Table.SitAsync(match.Second);
        Check.True(await first.Host.On(() => first.Controller.Presentation!.Decision?.Opening != null)
            && await second.Host.On(() => second.Controller.Presentation!.Decision?.Opening != null), "both are asked at the same time");

        // The first seat is still choosing when the second one places.
        var decision = await first.Host.On(() => first.Controller.Presentation!.Decision!);
        var draft = new PlaceOpeningIntent(decision.Opening!.Candidates[0].InstanceId, []);
        await first.Controller.UpdateDraftAsync(decision.Token, draft);
        await second.AnswerAsync();
        Check.True(await second.Host.On(() => second.Controller is { AwaitingOpponent: true, Busy: false, CanConcede: true } && second.Controller.Message == ""), "the second waits");
        await first.Until(c => c.Presentation!.Opponent.SetupReady, "the other placement");
        await first.Host.On(() =>
        {
            var c = first.Controller;
            Check.True(c.Presentation!.Opponent is { OpeningHidden: true, Active.Pokemon: null }, "it lies face down");
            Check.True(c.Presentation.Decision!.Token == decision.Token && c.Interaction.Draft == draft && c.Interaction.CanSubmit && !c.AwaitingOpponent, "the draft stays");
            return true;
        });
        await first.Controller.SubmitIntentAsync(decision, draft);
        foreach (var table in new[] { first, second })
            await table.Until(c => c.Presentation is { Turn.Status: PocketEngine.Presentation.MatchStatusView.InProgress, Opponent.OpeningHidden: false }, "both boards revealed");
        Check.True(await first.Host.On(() => first.Controller.AwaitingOpponent) != await second.Host.On(() => second.Controller.AwaitingOpponent), "one plays, one waits");
    }

    private static async Task SeatScope()
    {
        const long seed = 987654321;
        await using var match = await Deal(seed);
        ISharedSeat first = match.First, second = match.Second;
        var mine = (await first.ReadResultAsync(first.PlayerId)).Value!;
        var theirs = (await second.ReadResultAsync(second.PlayerId)).Value!;
        Check.False(Json(mine.View).Contains(seed.ToString(System.Globalization.CultureInfo.InvariantCulture)) || mine.Events.Any(e => EventJson(e).Contains(seed.ToString(System.Globalization.CultureInfo.InvariantCulture))), "the seed would tell both decks");
        var place = new PlaceOpeningIntent(theirs.Decision!.Opening!.Candidates[0].InstanceId, []);
        Check.Eq(OutcomeKind.Refused, (await first.ReadResultAsync(second.PlayerId)).Outcome.Kind);
        Check.Eq(OutcomeKind.Refused, (await first.SubmitResponseResultAsync(theirs.Decision.Token, place)).Outcome.Kind);
        Check.Eq(OutcomeKind.Refused, (await first.ValidateResponseResultAsync(theirs.Decision.Token, place)).Outcome.Kind);
        Check.Eq(OutcomeKind.StaleToken, (await first.SubmitResponseResultAsync(theirs.Decision.Token with { ViewerId = first.PlayerId }, place)).Outcome.Kind);
        Check.Eq(OutcomeKind.Refused, (await first.ConcedeResultAsync(second.PlayerId)).Outcome.Kind);
        Check.Eq(OutcomeKind.Refused, (await first.CaptureResultAsync()).Outcome.Kind);
        Check.Eq(OutcomeKind.Refused, (await first.ReadResultAsync(first.PlayerId, mine.NextEventSequence + 1)).Outcome.Kind);
        Check.True(!first.HasNews && !second.HasNews, "a refusal is news to nobody");
        Check.True((await second.SubmitResponseResultAsync(theirs.Decision.Token, place)).Outcome.Succeeded, "the seat's own answer still counts");
        Check.Eq(OutcomeKind.StaleToken, (await second.SubmitResponseResultAsync(theirs.Decision.Token, place)).Outcome.Kind);
        await using var table = await Table.SitAsync(first);
        Check.True(await table.Host.On(() => !table.Controller.CanSave && table.Controller.HasActiveMatch && table.Controller.Seed == 0));
    }

    /// <summary>Plays the opening at both tables; returns the table to move and the one that waits.</summary>
    internal static async Task<(Table Playing, Table Waiting)> Open(Table first, Table second)
    {
        await first.AnswerAsync(); await second.AnswerAsync();
        foreach (var table in new[] { first, second }) await table.Until(c => c.Presentation!.Decision is { Opening: null } || c.AwaitingOpponent && c.Presentation.Player.SetupReady && c.Presentation.Opponent.Active.Pokemon != null, "turn 1");
        return await first.Host.On(() => first.Controller.AwaitingOpponent) ? (second, first) : (first, second);
    }

    private static async Task QuickMoves()
    {
        long seed = 77;
        while (!await QuickMovesAt(seed)) Check.True(++seed < 127, "a first turn with several moves");
    }

    private static async Task<bool> QuickMovesAt(long seed)
    {
        var pacing = TimeSpan.FromMilliseconds(150);
        await using var match = await Deal(seed);
        await using var first = await Table.SitAsync(match.First, pacing);
        await using var second = await Table.SitAsync(match.Second, pacing);
        var (playing, waiting) = await Open(first, second);
        var times = new List<long>();
        await waiting.Host.On(() => { waiting.Controller.ViewChanged += () => times.Add(System.Diagnostics.Stopwatch.GetTimestamp()); return true; });
        int before = await waiting.Host.On(() => waiting.Shown.Count), own = await playing.Host.On(() => playing.Shown.Count), moves = 0;
        while (moves < 40 && await playing.Host.On(() => playing.Controller.Presentation!.Decision != null)) { await playing.AnswerAsync(); moves++; }
        if (moves < 2) return false;
        await waiting.Until(c => c.Presentation!.Decision != null, "their turn");
        Check.Eq(moves, await playing.Host.On(() => playing.Shown.Count) - own, "the mover sees each move");
        var late = (await waiting.Host.On(() => waiting.Shown.ToArray()))[before..];
        Check.Eq(moves, late.Length, "and so does the other table");
        Check.True(late.All(update => update.Events.Count > 0) && late[..^1].All(update => update.Decision == null));
        for (int i = 1; i < times.Count; i++)
            Check.True(System.Diagnostics.Stopwatch.GetElapsedTime(times[i - 1], times[i]) > pacing * .8, "each stays on screen for a moment");
        return true;
    }

    private static async Task ConcedeOnOtherTurn()
    {
        await using var match = await Deal(5);
        await using var first = await Table.SitAsync(match.First);
        await using var second = await Table.SitAsync(match.Second);
        var (playing, waiting) = await Open(first, second);
        await waiting.Controller.ConcedeAsync();
        foreach (var table in new[] { playing, waiting })
        {
            await table.Until(c => c.Presentation!.Result != null, "the result");
            Check.True(await table.Host.On(() => table.Controller is { AwaitingOpponent: false, HasActiveMatch: false, CanConcede: false, Faulted: false } c && c.Presentation!.Decision == null
                && c.Presentation.Result!.WinnerId == playing.Seat.PlayerId && c.Presentation.Result.Reason == PocketEngine.Presentation.WinReason.Concede));
        }
        Check.True(await waiting.Controller.ReadFinishedMatchAsync() == null, "a table has no recording to open");
    }

    private static async Task ConcedeWhileCatchingUp()
    {
        // The waiting table is held at its first or second step, with the turn still going on or already handed over (its last queued update then asks it to move).
        foreach (bool handedOver in new[] { false, true })
            foreach (int steps in new[] { 0, 1 })
            {
                long seed = 77;
                while (!await ConcedeAt(seed, handedOver, steps)) Check.True(++seed < 127, "a first turn with several moves");
            }
    }

    /// <summary>False, with nothing checked, when this seed's first turn has too few moves to queue.</summary>
    private static async Task<bool> ConcedeAt(long seed, bool handedOver, int steps)
    {
        await using var match = await Deal(seed);
        await using var first = await Table.SitAsync(match.First, TimeSpan.FromMilliseconds(1));
        await using var second = await Table.SitAsync(match.Second, TimeSpan.FromMilliseconds(1));
        var (playing, waiting) = await Open(first, second);
        using var drawn = new SemaphoreSlim(steps);
        await waiting.Host.On(() => waiting.Controller.ViewSeen = async () => { await drawn.WaitAsync(); return true; });
        int seen = await waiting.Host.On(() => waiting.Shown.Count), own = await playing.Host.On(() => playing.Shown.Count), moves = 0;
        while ((handedOver || moves < 3) && await playing.Host.On(() => playing.Controller.Presentation!.Decision != null)) { await playing.AnswerAsync(); moves++; }
        if (moves < 3) return false;
        await waiting.Until(_ => waiting.Shown.Count == seen + steps, "the step it is held at");
        Check.True(waiting.Seat.HasNews, "the other table is still catching up");
        var conceded = waiting.Controller.ConcedeAsync();
        await playing.Until(c => c.Presentation!.Result != null, "the result, which does not wait for the slower table");
        drawn.Release(100);
        await conceded;
        await waiting.Until(c => c.Presentation!.Result != null, "the result");
        var expected = (await playing.Host.On(() => playing.Shown.ToArray()))[own..];
        var late = (await waiting.Host.On(() => waiting.Shown.ToArray()))[seen..];
        Check.Eq(moves + 1, expected.Length);
        Check.Seq(expected.Select(u => u.NextEventSequence), late.Select(u => u.NextEventSequence), $"each move, then the concede (handed over {handedOver}, held at step {steps})");
        Check.True(late[..^1].All(u => u.View.Status == GameStatus.InProgress) && late[^1].View.Status == GameStatus.Finished && late[^1].Decision == null);
        return true;
    }

    internal static PlayerSetup Setup(string player, string deckId)
    {
        var deck = DeckList.LoadFromFile(Path.Combine(World.RepoRoot(), "data/decks", deckId + ".json"));
        return new(player, deck.EnergyTypes, deck.Resolve(TestData.Released));
    }

    private static async Task FaultStopsBoth()
    {
        var rules = Ruleset.LoadFromFile(Path.Combine(World.RepoRoot(), "data/rulesets/pocket-v4.json"));
        var session = new LocalGameSession(rules, TestData.Released, "shared-fault", 3, new(Setup("Player 1", "honey-gather"), SeatController.Human),
            new(Setup("Player 2", "mega-greninja-ex"), SeatController.Human)) { PeoplePlaceTogether = true };
        await using var match = await SharedMatch.OpenAsync(session, rules.RulesetId, "Player 1", "Player 2");
        await using var first = await Table.SitAsync(match.First);
        await using var second = await Table.SitAsync(match.Second);
        IDisposable? injection = null;
        session.ConfigureEngineForTest(engine => injection = engine.Observe("Player 1", _ => throw new InvalidOperationException("private marker")));
        using (injection)
        {
            var (update, decision) = await second.Host.On(() => (second.Controller.Update!, second.Controller.Presentation!.Decision!));
            await second.Controller.SubmitIntentAsync(decision, second.Answer(update));
            foreach (var table in new[] { first, second })
            {
                await table.Until(c => c.Faulted, "the stop");
                Check.True(await table.Host.On(() => table.Controller is { CanRetry: false, AwaitingOpponent: false } c && c.Presentation is { IsReadOnly: true, Decision: null, Result: null }
                    && !c.Message.Contains("private marker")));
            }
        }
    }

    private static async Task RecoverDisplay()
    {
        await using var match = await Deal(77);
        await using var first = await Table.SitAsync(match.First);
        await using var second = await Table.SitAsync(match.Second);
        var (playing, waiting) = await Open(first, second);
        await waiting.Host.On(() => waiting.Controller.ProjectForTest = (_, _, _) => throw new InvalidOperationException("cannot draw"));
        await playing.AnswerAsync();
        await waiting.Until(c => c.ProjectionStale, "the failed board");
        while (await playing.Host.On(() => playing.Controller.Presentation!.Decision != null)) await playing.AnswerAsync();
        await waiting.Host.On(() => { waiting.Controller.ProjectForTest = null; return true; });
        await waiting.Controller.RecoverAsync();
        await waiting.Until(c => c is { InputBlocked: false, Presentation.Decision: not null }, "their turn after all");
        var all = (await waiting.Seat.ReadResultAsync(waiting.Seat.PlayerId)).Value!.Events;
        Check.Seq(all.Select(EventJson), (await waiting.Host.On(() => waiting.Shown.ToArray())).SelectMany(u => u.Events).Select(EventJson), "nothing lost or shown twice");
    }

    private static async Task Leaving()
    {
        var match = await Deal(12);
        await using (var stays = await Table.SitAsync(match.First))
        {
            await using (var leaves = await Table.SitAsync(match.Second)) { }
            Check.Eq(OutcomeKind.Closed, (await match.Second.AdvanceResultAsync()).Outcome.Kind);
            await stays.AnswerAsync();
            Check.True(await stays.Host.On(() => stays.Controller.AwaitingOpponent), "the one still there waits");
            Check.True((await match.CaptureResultAsync()).Outcome.Succeeded);
        }
        Check.Eq(OutcomeKind.Closed, (await match.CaptureResultAsync()).Outcome.Kind, "nobody is left");
        await match.DisposeAsync();
    }

    private static async Task JoinFromClient()
    {
        await using var match = await Deal(77);
        using var host = new Host();
        var session = await host.On(() => new ClientSession(Content.Value) { AiPacing = TimeSpan.FromMilliseconds(1) });
        await using var other = await Table.SitAsync(match.Second);
        await session.JoinAsync(match.First);
        Check.True(await host.On(() => session is { Started: true, Busy: false, AwaitingOpponent: false, LastDecks: null } && session.Facts.HasOpening));
        await using var mine = await PlaceFor(match.First);
        async Task<IAsyncDisposable> PlaceFor(ISharedSeat seat)
        {
            var decision = await host.On(() => session.Controller.Presentation!.Decision!);
            await session.Controller.SubmitIntentAsync(decision, new PlaceOpeningIntent(decision.Opening!.Candidates[0].InstanceId, []));
            return seat;
        }
        Check.True(await host.On(() => session is { AwaitingOpponent: true, Busy: false, Trouble: MatchTrouble.None } && MatchPhases.Of(session.Facts) == MatchPhase.Waiting));
        await other.AnswerAsync();
        for (int wait = 0; wait < 1000 && !await host.On(() => session.Project(false)!.Turn.Status == PocketEngine.Presentation.MatchStatusView.InProgress); wait++) await Task.Delay(10);
        Check.True(await host.On(() => session.Project(true)!.Turn.Number == 1 && session.AwaitingOpponent == (session.Project(true)!.Decision == null)));
        await session.CloseAsync();
        Check.False(await host.On(() => session.AwaitingOpponent));
    }
}
