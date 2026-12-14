using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Text.RegularExpressions;
using PocketEngine.App;
using PocketEngine.Client.Core;
using PocketEngine.Presentation;

namespace PocketEngine.Tests;

/// <summary>
/// The client's scene state machine (Milestone 4 B2): the surface, match-phase and admission machines, their transition tables and the
/// published page, and the six lifecycle invariants of the client audit (§4.3). They run in the portable suite with a fake session and a
/// fake clock, and once against a real session playing a seeded match, with no window.
/// </summary>
public static class SceneStateMachineTests
{
    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Scene state (surface): every move in the transition table happens, and every other trigger leaves the state as it is", CheckSurfaceTable);
        yield return ("Scene state (page): the published transition tables match the machine's", CheckPage);
        yield return ("Scene state (match phase): the phase is read from the session's facts in priority order", CheckPhaseRules);
        yield return ("Scene state (match phase): a seeded match from New match to a concede, Play again and close moves only along the table", () => Complete(CheckRealMatch()));
        yield return ("Scene state (renders): a burst of changes posts one render; a render ends the previous render's token; the surface's token ends them all", CheckRenders);
        yield return ("Scene invariant 1: nothing is admitted unless the surface is Ready and the session admits the stamp laid out on screen", () => Complete(CheckAdmissionInvariant()));
        yield return ("Scene invariant 2: leaving Ready or another match cancels gestures and targeting and ends the render on screen", CheckLeavingReady);
        yield return ("Scene invariant 3: Back cancels a gesture, then closes an overlay, then cancels targeting, then leaves peeking, and never abandons a choice", CheckBack);
        yield return ("Scene invariant 4: the same publication keeps the table's local state, across a suspension too; a new stamp or match does not", CheckContinuity);
        yield return ("Scene invariant 5: a feedback cue shows once per match and event, and its time runs on across redraws", CheckFeedbackOnce);
        yield return ("Scene invariant 6: a closed match and a failed load admit nothing", CheckClosedAndFailed);
        yield return ("Scene state (TD-06, TD-11, TD-15): the view declares no lifecycle flags, generation counter or startup trace calls, and App keeps no process state of its own", CheckViewHasNoLifecycle);
    }

    // ----- Tables -----

    private static SceneStateMachine Reach(SurfaceState state, FakeSession? session = null)
    {
        var machine = new SceneStateMachine(session);
        switch (state)
        {
            case SurfaceState.Detached: break;
            case SurfaceState.Loading: machine.Attach(); break;
            case SurfaceState.Ready: machine.Attach(); machine.ContentLoaded(); break;
            case SurfaceState.Suspended: machine.Attach(); machine.ContentLoaded(); machine.Suspend(); break;
            case SurfaceState.LoadFailed: machine.Attach(); machine.ContentFailed(); break;
        }
        Check.Eq(state, machine.Surface, "reached " + state);
        return machine;
    }

    private static bool Fire(SceneStateMachine machine, SurfaceTrigger trigger) => trigger switch
    {
        SurfaceTrigger.Attach => machine.Attach(),
        SurfaceTrigger.ContentLoaded => machine.ContentLoaded(),
        SurfaceTrigger.ContentFailed => machine.ContentFailed(),
        SurfaceTrigger.Suspend => machine.Suspend(),
        SurfaceTrigger.Resume => machine.Resume(),
        SurfaceTrigger.Detach => machine.Detach(),
        _ => throw new ArgumentOutOfRangeException(nameof(trigger)),
    };

    private static void CheckSurfaceTable()
    {
        var table = SceneTransitions.Surface;
        Check.Eq(table.Length, table.Select(t => (t.From, t.Trigger)).Distinct().Count(), "one move per state and trigger");
        foreach (var state in Enum.GetValues<SurfaceState>())
            foreach (var trigger in Enum.GetValues<SurfaceTrigger>())
            {
                var machine = Reach(state, new FakeSession());
                var move = table.Where(t => t.From == state && t.Trigger == trigger).ToList();
                bool fired = Fire(machine, trigger);
                if (move.Count == 1)
                {
                    Check.True(fired, $"{state} --{trigger}--> {move[0].To} fires");
                    Check.Eq(move[0].To, machine.Surface, $"{state} --{trigger}-->");
                }
                else
                {
                    Check.False(fired, $"{state} ignores {trigger}");
                    Check.Eq(state, machine.Surface, $"{state} stays on {trigger}");
                }
            }
        // Every state is reachable from Detached and every state but Detached can get back to it.
        foreach (var state in Enum.GetValues<SurfaceState>().Where(s => s != SurfaceState.Detached))
            Check.True(table.Any(t => t.To == state) && table.Any(t => t.From == state && t.To == SurfaceState.Detached), state + " is entered and can be left by a detach");
        // The match table names every phase and every phase can reach Closed.
        foreach (var phase in Enum.GetValues<MatchPhase>().Where(p => p != MatchPhase.Closed))
            Check.True(SceneTransitions.Expected(phase, MatchPhase.Closed), phase + " can close");
        Check.False(SceneTransitions.Match.Any(m => m.From == MatchPhase.Closed), "Closed is final");
        Check.Eq(SceneTransitions.Match.Length, SceneTransitions.Match.Select(m => (m.From, m.To)).Distinct().Count(), "one row per move");
    }

    private static void CheckPage()
    {
        string page = File.ReadAllText(Path.Combine(World.RepoRoot(), "docs/client/architecture/scene-state-machine.md"));
        var surface = Rows(page, "surface-transitions");
        Check.Seq(SceneTransitions.Surface.Select(t => $"{t.From}|{t.Trigger}|{t.To}"), surface.Select(r => string.Join("|", r.Take(3))),
            "the page's surface table is the machine's, in order");
        var match = Rows(page, "match-transitions");
        Check.Seq(SceneTransitions.Match.Select(t => $"{t.From}|{t.To}").Order(StringComparer.Ordinal),
            match.SelectMany(r => r[0].Split(", ").Select(from => $"{from}|{r[1]}")).Order(StringComparer.Ordinal), "the page's match table is the machine's");
    }

    /// <summary>The rows of the markdown table after the HTML comment marker, each cell trimmed and its backticks removed.</summary>
    private static List<string[]> Rows(string page, string marker)
    {
        int at = page.IndexOf("<!-- " + marker + " -->", StringComparison.Ordinal);
        Check.True(at >= 0, "the page marks its " + marker + " table");
        var rows = new List<string[]>();
        foreach (string line in page[at..].Split('\n').Skip(1).SkipWhile(l => !l.StartsWith('|')))
        {
            if (!line.StartsWith('|')) break;
            var cells = line.Trim().Trim('|').Split('|').Select(c => c.Trim().Replace("`", "")).ToArray();
            if (cells[0] is "From" || cells[0].StartsWith("---", StringComparison.Ordinal)) continue;
            rows.Add(cells);
        }
        return rows;
    }

    private static void CheckPhaseRules()
    {
        var started = new SceneFacts(Started: true, false, false, false, false, false, false, false, false);
        Check.Eq(MatchPhase.NoMatch, MatchPhases.Of(started with { Started = false }), "the start screen");
        Check.Eq(MatchPhase.Starting, MatchPhases.Of(started with { Started = false, Starting = true }), "Start pressed");
        Check.Eq(MatchPhase.Starting, MatchPhases.Of(started with { Starting = true, HasResult = true }), "Play again over a result");
        Check.Eq(MatchPhase.Waiting, MatchPhases.Of(started), "nothing offered: waiting for the opponent");
        Check.Eq(MatchPhase.Opening, MatchPhases.Of(started with { HasOpening = true, HasActions = true }), "the opening placement");
        Check.Eq(MatchPhase.Choosing, MatchPhases.Of(started with { HasChoice = true, HasActions = true }), "a pending choice");
        Check.Eq(MatchPhase.MyTurn, MatchPhases.Of(started with { HasActions = true }), "actions offered");
        Check.Eq(MatchPhase.Targeting, MatchPhases.Of(started with { HasActions = true, Targeting = true }), "a card waits for its target");
        Check.Eq(MatchPhase.Waiting, MatchPhases.Of(started with { HasActions = true, Targeting = true, Sending = true }), "an answer is being sent");
        Check.Eq(MatchPhase.Result, MatchPhases.Of(started with { HasResult = true, HasActions = true }), "the result wins over offers");
        Check.Eq(MatchPhase.Closed, MatchPhases.Of(started with { Closing = true, Starting = true, HasResult = true }), "closing wins over everything");
        Check.Eq(MatchPhase.Waiting, MatchPhases.Of(started with { Targeting = true }), "a selection without offers is not targeting");

        // A move the table does not list is recorded, and the phase still follows the session.
        var session = new FakeSession { Facts = started with { Started = false } };
        var seen = new List<(MatchPhase, MatchPhase, bool)>();
        var watched = new SceneStateMachine(session, new Recorder(seen));
        watched.Attach(); watched.ContentLoaded();
        watched.SessionChanged();
        Check.Eq(MatchPhase.NoMatch, watched.Phase);
        session.Facts = started with { HasResult = true };
        watched.SessionChanged();
        Check.Eq(MatchPhase.Result, watched.Phase, "the phase follows the session");
        Check.Seq([(MatchPhase.NoMatch, MatchPhase.Result)], watched.UnexpectedPhases, "NoMatch -> Result is not in the table");
        Check.True(seen.Count == 1 && seen[0] == (MatchPhase.NoMatch, MatchPhase.Result, false), "the observer is told it was unexpected");
    }

    private static async Task CheckRealMatch()
    {
        using var host = new SingleThreadHost();
        long seed = 4100;
        var session = await host.On(() => new ClientSession(Catalog(), nextSeed: () => seed++) { AiPacing = TimeSpan.Zero });
        var phases = new ConcurrentQueue<MatchPhase>();
        var machine = await host.On(() =>
        {
            var m = new SceneStateMachine(null);
            m.Attach(); m.ContentLoaded(session);
            session.Changed += () => { m.SessionChanged(); m.TakeRender(); if (phases.LastOrDefault() != m.Phase) phases.Enqueue(m.Phase); };
            return m;
        });
        Check.Eq(MatchPhase.NoMatch, await host.On(() => machine.Phase), "the start screen");

        await session.StartNewMatchAsync("pikachu-ex", "honey-gather");
        await Until(host, () => session.Project(false)?.Decision?.Opening != null, "the opening placement");
        Check.Eq(MatchPhase.Opening, await host.On(() => machine.Phase));
        // Place the first Basic as Active and press Ready (the stamp acknowledged as the table does once it is laid out).
        var opening = await host.On(() => session.Project(false)!.Decision!.Opening!);
        var stamp = await Acknowledge(host, machine, session);
        await session.EditOpeningAsync(stamp, new PlaceOpeningIntent(opening.Candidates[0].InstanceId, []));
        stamp = await Acknowledge(host, machine, session);
        Check.True(await session.SubmitOpeningAsync(stamp), "Ready is sent");

        // Three turns: End Turn whenever it is offered, then the opponent moves.
        for (int turn = 0; turn < 3; turn++)
        {
            await Until(host, () => session.Project(false) is { } m && (m.Result != null || m.Decision?.Actions.Any(a => a.Role == ActionRole.EndTurn) == true) && !session.Busy, "your turn " + turn);
            if (await host.On(() => session.Project(false)!.Result != null)) break;
            Check.Eq(MatchPhase.MyTurn, await host.On(() => machine.Phase), "your turn is MyTurn");
            stamp = await Acknowledge(host, machine, session);
            var endTurn = await host.On(() => session.Project(false)!.Decision!.Actions.Single(a => a.Role == ActionRole.EndTurn).Id);
            Check.True(await session.SubmitAsync(stamp, endTurn), "End Turn is sent");
        }
        await Until(host, () => session.CanConcede, "Concede is live");
        await session.ConcedeAsync();
        await Until(host, () => session.Project(false)?.Result != null, "the result");
        Check.Eq(MatchPhase.Result, await host.On(() => machine.Phase), "a concede ends in Result");

        // Play again: the same decks, a new deal.
        await session.StartNewMatchAsync("pikachu-ex", "honey-gather");
        await Until(host, () => session.Project(false)?.Decision?.Opening != null, "the second deal");
        await session.CloseAsync();
        await host.On(() => { machine.SessionChanged(); if (phases.LastOrDefault() != machine.Phase) phases.Enqueue(machine.Phase); return 0; });
        Check.Eq(MatchPhase.Closed, await host.On(() => machine.Phase), "closing ends in Closed");

        var seen = phases.ToList();
        Check.True(seen.Contains(MatchPhase.Starting) && seen.Contains(MatchPhase.Opening) && seen.Contains(MatchPhase.Waiting) && seen.Contains(MatchPhase.MyTurn),
            "the match went through the phases: " + string.Join(" > ", seen));
        Check.True(await host.On(() => machine.UnexpectedPhases.Count == 0), "every move is in the table: " + string.Join(" > ", seen)
            + "; unexpected: " + string.Join(", ", machine.UnexpectedPhases));
        Check.Eq(MatchPhase.Starting, seen[seen.LastIndexOf(MatchPhase.Result) + 1], "Play again leaves Result for Starting");
    }

    private static async Task<DisplayStamp> Acknowledge(SingleThreadHost host, SceneStateMachine machine, ClientSession session) => await host.On(() =>
    {
        var stamp = DisplayStamp.Of(session.Project(false)!);
        machine.Acknowledge(stamp);
        return stamp;
    });

    private static async Task Until(SingleThreadHost host, Func<bool> condition, string what)
    {
        var limit = DateTime.UtcNow.AddSeconds(60);
        while (!await host.On(condition))
        {
            if (DateTime.UtcNow > limit) throw new TimeoutException("Timed out waiting for " + what + ".");
            await Task.Delay(10);
        }
    }

    private static void CheckRenders()
    {
        var session = new FakeSession();
        var machine = Reach(SurfaceState.Ready, session);
        var first = machine.SessionChanged();
        Check.True(first == (SceneUpdate.Render, true), "the first change posts a render");
        Check.True(machine.SessionChanged() == (SceneUpdate.Render, false), "a second change before it runs posts nothing more");
        Check.True(machine.TakeRender() && !machine.RenderPending, "the pending render runs once");
        Check.False(machine.TakeRender(), "and only once");
        Check.Eq(PublicationChange.First, machine.BeginRender(session.Stamp));
        var token = machine.Token;
        Check.True(token.IsLive, "the render's token is live");
        session.Stamp = session.Stamp with { Revision = 2 };
        machine.BeginRender(session.Stamp);
        Check.False(token.IsLive, "the next render ends it");
        var second = machine.Token;
        Check.True(second.IsLive && machine.SurfaceToken.IsLive);
        machine.Detach();
        Check.False(second.IsLive || machine.SurfaceToken.IsLive, "a detach ends the surface's tokens and every render's");
        Check.Eq(1, session.Detached, "the session's surface is detached");
        Check.False(SceneToken.None.IsLive, "a token from before any attach is never live");
    }

    // ----- Invariants -----

    private static async Task CheckAdmissionInvariant()
    {
        var session = new FakeSession { Admits = AdmissionState.Admitted };
        foreach (var state in Enum.GetValues<SurfaceState>())
        {
            var machine = Reach(state, session);
            Check.Eq(state == SurfaceState.Ready, machine.Admits(session.Stamp), state + (state == SurfaceState.Ready ? " admits" : " admits nothing"));
        }
        var ready = Reach(SurfaceState.Ready, session);
        foreach (var rule in new[] { AdmissionState.Blocked, AdmissionState.Unacknowledged })
        {
            session.Admits = rule;
            Check.Eq(rule, ready.Admission(session.Stamp), "the session's rule decides on a Ready surface");
            Check.False(ready.Admits(session.Stamp));
        }
        Check.False(new SceneStateMachine(null).Admits(session.Stamp), "a preview table without a session admits nothing");

        // The real session: nothing is sent for a stamp that is not laid out, or once the surface is suspended.
        using var host = new SingleThreadHost();
        var live = await host.On(() => new ClientSession(Catalog(), startScenario: ClientScenarios.Default));
        await live.StartAsync(ClientScenarios.Default);
        var machine2 = await host.On(() => { var m = new SceneStateMachine(null); m.Attach(); m.ContentLoaded(live); m.SessionChanged(); return m; });
        var stamp = await host.On(() => DisplayStamp.Of(live.Project(false)!));
        var endTurn = await host.On(() => live.Project(false)!.Decision!.Actions.Single(a => a.Role == ActionRole.EndTurn).Id);
        Check.Eq(AdmissionState.Unacknowledged, await host.On(() => machine2.Admission(stamp)), "drawn but not yet laid out");
        Check.False(await live.SubmitAsync(stamp, endTurn), "nothing is sent before the stamp is acknowledged");
        Check.Eq(AdmissionState.Admitted, await host.On(() => machine2.Acknowledge(stamp)), "laid out and acknowledged");
        await host.On(() => machine2.Suspend());
        Check.Eq(AdmissionState.Blocked, await host.On(() => machine2.Admission(stamp)), "a suspended surface");
        Check.False(await live.SubmitAsync(stamp, endTurn), "nothing is sent while suspended");
        await live.CloseAsync();
    }

    private static void CheckLeavingReady()
    {
        var session = new FakeSession { Targeting = true };
        var machine = Reach(SurfaceState.Ready, session);
        int cancelled = 0; machine.GesturesCancelled += () => cancelled++;
        machine.BeginRender(session.Stamp);
        var token = machine.Token;
        Check.True(machine.Suspend());
        Check.True(cancelled == 1 && !token.IsLive, "suspending cancels the gesture and ends the render");
        Check.True(session.CancelTargets == 1 && session.Suspended == 1, "the session is suspended and its targeting cancelled");
        Check.True(machine.SessionChanged() == (SceneUpdate.Ignore, false), "a suspended surface draws nothing");
        Check.True(machine.Resume() && session.Resumed == 1, "resuming resynchronizes the session");

        // Another match: the session's stamp names another scope.
        machine.BeginRender(session.Stamp);
        token = machine.Token;
        session.Stamp = session.Stamp with { Scope = new ViewScope(new SessionId(2), "Player 1", 1) };
        Check.True(machine.SessionChanged() == (SceneUpdate.ScopeChanged, true), "another match shows the loading placeholder and redraws");
        Check.True(cancelled == 2 && !token.IsLive && machine.Rendered == null, "another match cancels the gesture and ends the render");
        // Detaching a Ready surface cancels the gesture too (the session's selection stays with the session, which outlives the view).
        machine.TakeRender(); machine.BeginRender(session.Stamp);
        machine.Detach();
        Check.Eq(3, cancelled, "detaching cancels the gesture");
    }

    private static void CheckBack()
    {
        // The pure order, over every combination.
        foreach (bool gesture in new[] { false, true })
            foreach (bool overlay in new[] { false, true })
                foreach (bool targeting in new[] { false, true })
                    foreach (bool peeking in new[] { false, true })
                        foreach (bool choice in new[] { false, true })
                        {
                            var step = SceneBack.Next(gesture, overlay, targeting, peeking, choice);
                            var expected = gesture ? BackStep.CancelGesture : overlay ? BackStep.CloseOverlay : targeting ? BackStep.CancelTargeting
                                : peeking ? BackStep.LeavePeek : choice ? BackStep.KeepChoice : BackStep.Nothing;
                            Check.Eq(expected, step, $"Back with gesture {gesture}, overlay {overlay}, targeting {targeting}, peeking {peeking}, choice {choice}");
                            Check.True(step != BackStep.Nothing || !choice, "a pending choice is never abandoned");
                        }
        // The machine reads targeting and peeking from the session.
        var session = new FakeSession { Targeting = true, Peek = true };
        var machine = Reach(SurfaceState.Ready, session);
        Check.Eq(BackStep.CancelTargeting, machine.Back(gesture: false, overlay: false, choicePending: true));
        session.Targeting = false;
        Check.Eq(BackStep.LeavePeek, machine.Back(false, false, true), "peeking under a choice: Back shows the choice again");
        session.Peek = false;
        Check.Eq(BackStep.KeepChoice, machine.Back(false, false, true));
        // Android's Back is the table's exactly when Back has a step to take; otherwise it leaves the app. A carried card counts on its own.
        foreach (bool gesture in new[] { false, true })
            foreach (bool overlay in new[] { false, true })
                foreach (bool targeting in new[] { false, true })
                    foreach (bool peeking in new[] { false, true })
                        Check.Eq(SceneBack.Next(gesture, overlay, targeting, peeking, choicePending: false) != BackStep.Nothing,
                            SceneBack.Handles(gesture, overlay, targeting, peeking), $"Handles agrees with Next ({gesture}, {overlay}, {targeting}, {peeking})");
        Check.True(SceneBack.Handles(gesture: true, overlay: false, targeting: false, peeking: false), "a drag with nothing open takes Back");
        Check.False(SceneBack.Handles(false, false, false, false), "nothing open: the platform takes Back");
        session.Peek = true;
        Check.True(machine.HandlesBack(gesture: false, overlay: false), "peeking takes Back, to show the choice again");
        session.Peek = false;
        Check.True(machine.HandlesBack(gesture: true, overlay: false) && !machine.HandlesBack(false, false));
    }

    private static void CheckContinuity()
    {
        var session = new FakeSession();
        var machine = Reach(SurfaceState.Ready, session);
        Check.Eq(PublicationChange.First, machine.BeginRender(session.Stamp));
        Check.Eq(PublicationChange.Same, machine.BeginRender(session.Stamp), "a language change draws the same publication: inspection and drawers stay");
        machine.Suspend(); machine.Resume();
        Check.Eq(PublicationChange.Same, machine.BeginRender(session.Stamp), "a resume to the same publication keeps them");
        session.Stamp = session.Stamp with { Revision = 2, EventCursor = 5 };
        Check.Eq(PublicationChange.NewStamp, machine.BeginRender(session.Stamp), "the opponent's move closes them");
        session.Stamp = session.Stamp with { Token = new DecisionToken(new SessionId(1), 3, "Player 1") };
        Check.Eq(PublicationChange.NewStamp, machine.BeginRender(session.Stamp), "a new decision closes them");
        session.Stamp = session.Stamp with { Scope = new ViewScope(new SessionId(7), "Player 1", 1) };
        Check.Eq(PublicationChange.NewScope, machine.BeginRender(session.Stamp), "another match drops them");
        machine.Detach(); machine.Attach(); machine.ContentLoaded();
        Check.Eq(PublicationChange.Same, machine.BeginRender(session.Stamp), "a view attached again to the same publication keeps them");
    }

    private static void CheckFeedbackOnce()
    {
        var clock = new FakeClock();
        var ledger = new FeedbackLedger(clock);
        var match = new SessionId(1);
        var (start, first) = ledger.Show(match, 10);
        Check.True(first && start == 0, "first shown now");
        clock.Advance(TimeSpan.FromMilliseconds(700));
        Check.True(ledger.Show(match, 10) == (0, false), "a redraw (the opponent's next move, a language change) gets the first time back");
        Check.True(ledger.Live(0, TimeSpan.FromMilliseconds(1800)), "still within its time");
        Check.True(ledger.Show(match, 11) == (700, true), "another event is its own cue");
        clock.Advance(TimeSpan.FromMilliseconds(1100));
        Check.False(ledger.Live(0, TimeSpan.FromMilliseconds(1800)), "its time ran on across the redraws and is up");
        Check.True(ledger.Show(match, 10) == (0, false), "an expired cue is never shown again as new");
        Check.True(ledger.Seen(match, 10) && !ledger.Seen(new SessionId(2), 10));
        Check.True(ledger.Enter(new SessionId(2)) && !ledger.Enter(new SessionId(2)), "another match is entered once");
        Check.True(ledger.Show(new SessionId(2), 10).First, "another match starts a fresh ledger");
        Check.False(ledger.Seen(match, 10), "the old match's cues are forgotten");
        // The machine hands the scene a ledger on its clock.
        var machine = new SceneStateMachine(null, clock: clock);
        Check.True(machine.Feedback.Show(match, 1) == (0, true));
        clock.Advance(TimeSpan.FromSeconds(1));
        Check.Eq(1000L, machine.Feedback.Now);
    }

    private static void CheckClosedAndFailed()
    {
        var session = new FakeSession { Admits = AdmissionState.Admitted };
        var machine = Reach(SurfaceState.Ready, session);
        machine.SessionChanged(); machine.TakeRender(); machine.BeginRender(session.Stamp);
        Check.True(machine.Admits(session.Stamp));
        var token = machine.Token;
        session.Facts = session.Facts with { Closing = true };
        Check.True(machine.SessionChanged() == (SceneUpdate.Closed, false), "closing shows the match ended and posts nothing");
        Check.Eq(MatchPhase.Closed, machine.Phase);
        Check.True(!machine.Admits(session.Stamp) && machine.Admission(session.Stamp) == AdmissionState.Blocked, "Closed admits nothing, whatever the session says");
        Check.False(token.IsLive, "the render on screen ends");
        int unexpected = machine.UnexpectedPhases.Count;
        session.Facts = session.Facts with { Closing = false, Starting = true };
        machine.SessionChanged();
        Check.True(machine.UnexpectedPhases.Count == unexpected + 1 && machine.UnexpectedPhases[^1] == (MatchPhase.Closed, MatchPhase.Starting), "nothing leaves Closed by the table");

        var failed = Reach(SurfaceState.LoadFailed, session);
        Check.False(failed.Admits(session.Stamp), "a failed load admits nothing");
        int acknowledged = session.Acknowledged;
        Check.Eq(AdmissionState.Blocked, failed.Acknowledge(session.Stamp));
        Check.Eq(acknowledged, session.Acknowledged, "a failed load acknowledges nothing to the session");
        Check.True(failed.SessionChanged() == (SceneUpdate.Ignore, false), "and draws nothing");
        Check.False(failed.Resume() || failed.ContentLoaded(), "and never becomes Ready");
    }

    private static void CheckViewHasNoLifecycle()
    {
        string scene = Path.Combine(World.RepoRoot(), "clients/PocketEngine.Client.Avalonia");
        Check.Eq(1, Directory.GetFiles(scene, "BattlefieldView*.cs").Length, "the view is one file (B4)");
        var view = SceneDecompositionTests.SceneFiles.Select(f => Path.Combine(scene, f)).ToArray();
        foreach (string file in view)
        {
            string text = File.ReadAllText(file);
            foreach (string flag in new[] { "_attached", "_suspended", "_renderPending", "_generation", "_loggedReady", "_startupPreviewLogged", "_startupLiveLogged", "_watchdog" })
                Check.False(Regex.IsMatch(text, $@"\b{flag}\b"), Path.GetFileName(file) + " declares or uses " + flag);
            Check.False(text.Contains("StartupTrace.", StringComparison.Ordinal), Path.GetFileName(file) + " calls the startup trace itself");
        }
        string app = File.ReadAllText(Path.Combine(scene, "App.cs"));
        foreach (string state in new[] { "ProcessSession", "ProcessArtwork", "ResourceTimer" })
            Check.False(app.Contains(state, StringComparison.Ordinal), "App keeps " + state);
        Check.False(Regex.IsMatch(app, @"static\s+(?:bool|ClientSession\??|ArtworkCache|DispatcherTimer\??)\s+\w+\s*(?:;|=(?!>)|\{\s*get;\s*(?:private\s+)?set;)"), "App keeps no mutable process state");
        Check.True(File.ReadAllText(Path.Combine(scene, "ClientHost.cs")).Contains("public ClientSession? Session", StringComparison.Ordinal), "ClientHost owns the session");
    }

    // ----- Fakes -----

    private sealed class FakeSession : ISceneSession
    {
        public SceneFacts Facts { get; set; } = new(true, false, false, false, false, false, false, false, true);
        public DisplayStamp Stamp { get; set; } = new(new ViewScope(new SessionId(1), "Player 1", 1), 1, 0, new DecisionToken(new SessionId(1), 1, "Player 1"));
        public DisplayStamp? CurrentStamp => Stamp;
        public AdmissionState Admits { get; set; } = AdmissionState.Admitted;
        public AdmissionState Admission(DisplayStamp stamp) => stamp == Stamp ? Admits : AdmissionState.Unacknowledged;
        public bool Targeting { get; set; }
        public bool IsTargeting => Targeting;
        public bool Peek { get; set; }
        public bool Peeking => Peek;
        public int Attached, Detached, Acknowledged, Suspended, Resumed, CancelTargets;
        public long AttachSurface() => ++Attached;
        public void DetachSurface(long surface) => Detached++;
        public void Acknowledge(long surface, DisplayStamp stamp) => Acknowledged++;
        public void Suspend(long surface) => Suspended++;
        public Task ResumeAsync(long surface) { Resumed++; return Task.CompletedTask; }
        public Task CancelTargetAsync() { CancelTargets++; Targeting = false; return Task.CompletedTask; }
    }

    private sealed class Recorder(List<(MatchPhase, MatchPhase, bool)> seen) : ISceneObserver
    {
        public void PhaseChanged(MatchPhase from, MatchPhase to, bool expected) => seen.Add((from, to, expected));
    }

    private sealed class FakeClock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public void Advance(TimeSpan by) => _ticks += by.Ticks;
    }

    // ----- Real sessions -----

    private static PreparedMatchCatalog? _catalog;
    private static PreparedMatchCatalog Catalog()
    {
        if (_catalog != null) return _catalog;
        string root = World.RepoRoot(), cards = Path.Combine(root, "data/cards");
        var sets = Directory.GetFiles(cards, "*.json", SearchOption.AllDirectories)
            .Where(path => Path.GetRelativePath(cards, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0]
                is not (PocketEngine.Model.CardDatabase.ReviewNeededFolder or PocketEngine.Model.CardDatabase.WorkInProgressFolder))
            .OrderBy(path => path, StringComparer.Ordinal).Select(File.ReadAllText).ToArray();
        var rules = Directory.GetFiles(Path.Combine(root, "data/rulesets"), "*.json").OrderBy(p => p, StringComparer.Ordinal).Select(File.ReadAllText).ToArray();
        var matches = Directory.GetFiles(Path.Combine(root, "data/client-fixtures"), "*.pocketmatch")
            .ToDictionary(path => Path.GetFileNameWithoutExtension(path), File.ReadAllText, StringComparer.Ordinal);
        var decks = Directory.GetFiles(Path.Combine(root, "data/decks"), "*.json")
            .ToDictionary(path => Path.GetFileNameWithoutExtension(path), File.ReadAllText, StringComparer.Ordinal);
        return _catalog = PreparedMatchCatalog.Load(sets, rules, null, matches, decks: decks);
    }

    private static void Complete(Task task) => task.WaitAsync(TimeSpan.FromSeconds(120)).GetAwaiter().GetResult();

    /// <summary>A single-threaded synchronization context like a UI thread's: the controller, the session and the machine live on it.</summary>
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
            }) { IsBackground = true, Name = "Portable scene host" };
            _thread.Start();
            _execution = ready.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        }
        public Task<T> On<T>(Func<T> read) => _execution.InvokeAsync(() => Task.FromResult(read()));
        public void Dispose()
        {
            _queue.CompleteAdding();
            if (!_thread.Join(TimeSpan.FromSeconds(5))) throw new Exception("Scene host did not drain");
            _queue.Dispose();
        }
    }
}
