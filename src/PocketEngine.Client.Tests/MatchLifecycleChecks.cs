using PocketEngine.Actions;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Client.Tests;

internal static partial class MatchWindowChecks
{
    private static void CheckLifecycle(CardDatabase cards, Ruleset rules, DeckList[] decks)
    {
        CheckReplacement(cards, rules, decks);
        Console.WriteLine("ok - replacement can be canceled, rejects a broken deck, and ignores the old decision after success");
        CheckAdvanceFailure(cards, rules, decks);
        Console.WriteLine("ok - a failed AI advance disables live controls and permits a fresh match");
        CheckCloseDuringAdvance(cards, rules, decks, replace: false);
        CheckCloseDuringAdvance(cards, rules, decks, replace: true);
        Console.WriteLine("ok - LIF-8 interim close retires live and preparing sessions, then observes cleanup");
        CheckCloseDuringHumanRequest(cards, rules, decks);
        Console.WriteLine("ok - closing with an outstanding human decision disposes the waiting session");
        CheckReplayFailure(cards, rules, decks);
        Console.WriteLine("ok - replay stops at the failed action, preserves its last frame, and can restart");
        CheckStartupDataFailure();
        Console.WriteLine("ok - missing installed card data reports how to recover");
    }

    private static void CheckReplacement(CardDatabase cards, Ruleset rules, DeckList[] decks)
    {
        var broken = new DeckList
        {
            DeckId = "broken-deck", DisplayName = "Broken Deck", EnergyTypes = ["grass"],
            Cards = [new DeckCardEntry { Set = "missing-set", Name = "Missing card" }],
        };
        bool replace = false;
        int confirmations = 0;
        var sessions = new HashSet<IMatchSession>();
        var controller = new MatchController(cards, rules, () => WorkflowSeed, session =>
        {
            sessions.Add(session);
            return session.AdvanceAsync();
        });
        RunWindow(cards, rules, [..decks, broken], form =>
        {
            var start = Find<Button>(form, "NewMatch");
            var submit = Find<Button>(form, "Submit");
            var message = Find<Label>(form, "MatchMessage");
            start.PerformClick();
            WaitFor(() => submit.Enabled, "first opening decision");
            var original = controller.Update!.Decision!;
            var originalPresentation = controller.Presentation!.Decision!;
            var originalSession = sessions.Single();
            Require(confirmations == 0, "starting the first match does not require confirmation");
            start.PerformClick();
            Require(confirmations == 1 && sessions.Count == 1 && ReferenceEquals(controller.Update?.Decision, original),
                "canceling leaves the opening decision available");

            replace = true;
            var playerDeck = Find<ComboBox>(form, "PlayerDeck");
            Select(playerDeck, broken.DisplayName);
            start.PerformClick();
            WaitFor(() => start.Enabled, "broken deck to be rejected");
            Require(message.Text.Contains("Broken Deck") && message.Text.Contains("missing-set/Missing card"),
                "the error identifies the selected deck and missing card");
            Require(submit.Enabled && ReferenceEquals(controller.Update?.Decision, original), "the original remains playable");

            playerDeck.SelectedIndex = 0;
            start.PerformClick();
            WaitFor(() => start.Enabled, "new match to replace the original");
            var current = controller.Update!.Decision!;
            Require(confirmations == 3 && sessions.Count == 2 && current.Id == original.Id
                && current.Token.SessionId != original.Token.SessionId,
                "the new session may reuse the old numeric request ID");
            WaitForTask(controller.DrainRetiredSessionsAsync(), "replaced session cleanup");
            VerifyDisposed(originalSession);
            var stale = new PlaceOpeningIntent(originalPresentation.Opening!.Candidates[0].InstanceId, []);
            WaitForTask(controller.RunAsync(() => controller.SubmitIntentAsync(originalPresentation, stale)), "old response to be rejected");
            Require(message.Text.Contains("no longer available") && ReferenceEquals(controller.Update?.Decision, current) && submit.Enabled,
                "a late response cannot submit the new session's opening action");
            submit.PerformClick();
            WaitFor(() => Find<ListBox>(form, "LegalActions").Items.Count > 0 && submit.Enabled, "new match to advance");
        }, confirmReplacement: () =>
        {
            confirmations++;
            return replace;
        }, controller: controller);
    }

    private static void CheckAdvanceFailure(CardDatabase cards, Ruleset rules, DeckList[] decks)
    {
        int advances = 0;
        var controller = new MatchController(cards, rules, () => WorkflowSeed, session =>
            ++advances == 2 ? Task.FromException<SessionProgress>(new InvalidOperationException("Injected opponent decision fault"))
                : session.AdvanceAsync());
        RunWindow(cards, rules, decks, form =>
        {
            var start = Find<Button>(form, "NewMatch");
            var submit = Find<Button>(form, "Submit");
            start.PerformClick();
            WaitFor(() => submit.Enabled, "opening before the AI advance");
            submit.PerformClick();
            WaitFor(() => controller.Faulted && start.Enabled, "match to enter the faulted state");
            Require(advances == 2 && !submit.Enabled && !Find<Button>(form, "SaveMatch").Enabled
                && !Find<Button>(form, "Ready").Enabled && Find<Button>(form, "ResumeMatch").Enabled,
                "only recovery commands are available after the AI fault");
            Require(Find<Label>(form, "MatchMessage").Text.Contains("AI decision"), "the failure identifies the operation");
            start.PerformClick();
            WaitFor(() => submit.Enabled && !controller.Faulted, "fresh match after AI failure");
        }, controller: controller);
    }

    private static void CheckCloseDuringAdvance(CardDatabase cards, Ruleset rules, DeckList[] decks, bool replace)
    {
        int advances = 0;
        var sessions = new HashSet<IMatchSession>();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var controller = new MatchController(cards, rules, () => WorkflowSeed, async session =>
        {
            sessions.Add(session);
            var progress = session.AdvanceAsync();
            if (++advances == 2) await release.Task;
            return await progress;
        });
        RunWindow(cards, rules, decks, form =>
        {
            var start = Find<Button>(form, "NewMatch");
            var submit = Find<Button>(form, "Submit");
            start.PerformClick();
            WaitFor(() => submit.Enabled, "opening before the held operation");
            (replace ? start : submit).PerformClick();
            try
            {
                WaitFor(() => advances == 2, "advance to be held");
                long priorGeneration = controller.ViewScope.Generation;
                form.Close();
                WaitFor(() => form.IsDisposed, "bounded close while the UI command is held");
                Require(controller.Closing && controller.Busy && form.IsDisposed,
                    "close finishes while the command remains held");
                Require(controller.ViewScope.Generation > priorGeneration && controller.Presentation == null,
                    "close invalidates private-view completions before waiting for work");
                bool submittedWhileClosing = false;
                WaitForTask(controller.RunAsync(() => { submittedWhileClosing = true; return Task.CompletedTask; }), "closing command rejection");
                Require(!submittedWhileClosing,
                    "input during closing is visibly rejected without running a command");
                form.Close();
                release.SetResult();
                WaitFor(() => form.IsDisposed, "queued close to finish");
                Require(advances == 2 && controller.Update == null && controller.Presentation == null,
                    "closing clears the private view and accepts no late publication or further step");
            }
            finally { release.TrySetResult(); }
        }, confirmReplacement: () => true, controller: controller);
        Require(sessions.Count == (replace ? 2 : 1), "expected sessions were opened before closing");
        WaitForTask(controller.DrainRetiredSessionsAsync(), "retired session cleanup");
        foreach (var session in sessions) VerifyDisposed(session);
    }

    private static void CheckCloseDuringHumanRequest(CardDatabase cards, Ruleset rules, DeckList[] decks)
    {
        IMatchSession? waiting = null;
        var controller = new MatchController(cards, rules, () => WorkflowSeed, session =>
        {
            waiting = session;
            return session.AdvanceAsync();
        });
        RunWindow(cards, rules, decks, form =>
        {
            Find<Button>(form, "NewMatch").PerformClick();
            WaitFor(() => Find<Button>(form, "Submit").Enabled, "a human decision to be waiting");
            form.Close();
            WaitFor(() => form.IsDisposed, "window to close with a pending request");
        }, controller: controller);
        WaitForTask(controller.DrainRetiredSessionsAsync(), "waiting session cleanup");
        VerifyDisposed(waiting!);
    }

    private static void VerifyDisposed(IMatchSession session)
    {
        try { WaitForTask(session.AdvanceAsync(), "disposed session to reject commands"); }
        catch (ObjectDisposedException) { return; }
        throw new InvalidOperationException("A retired session still accepts commands.");
    }

    private static void CheckReplayFailure(CardDatabase cards, Ruleset rules, DeckList[] decks)
    {
        var engine = new RulesEngine(rules, cards, new EventBus(), new Rng(WorkflowSeed)) { RecordActions = true };
        engine.StartGame("replay-failure", [
            new("A", decks[0].EnergyTypes, decks[0].Resolve(cards)),
            new("B", decks[1].EnergyTypes, decks[1].Resolve(cards)),
        ], WorkflowSeed);
        var placement = engine.ViewFor("A").Player("A").Hand
            .Select(card => new SetupPlacementAction("A", card.InstanceId, []))
            .First(action => engine.WouldAdmit(action, out _));
        var recording = engine.ExportRecording() with { Actions = [placement, new EndTurnAction("A")] };
        using var replay = new ReplayForm(new ReplayContent(recording, rules, cards, "A")) { ShowInTaskbar = false };
        replay.Show();
        var next = Find<Button>(replay, "ReplayNext");
        var play = Find<Button>(replay, "ReplayPlay");
        var board = Find<PlayerBoardControl>(replay, "PlayerBoard");
        var position = Find<Label>(replay, "ReplayPosition");
        string[] initial = board.Rows.Select(row => row.Label).ToArray();
        next.PerformClick();
        string[] verified = board.Rows.Select(row => row.Label).ToArray();
        Require(!initial.SequenceEqual(verified) && position.Text.Contains("Action 1 of 2"), "the first action was rendered");
        play.PerformClick();
        WaitFor(() => position.Text.Contains("diverged at action 2"), "replay timer to reach the refused action");
        Require(!next.Enabled && !play.Enabled && board.Rows.Select(row => row.Label).SequenceEqual(verified),
            "failure stops playback at the last verified board");
        Find<Button>(replay, "ReplayRestart").PerformClick();
        Require(next.Enabled && play.Enabled && board.Rows.Select(row => row.Label).SequenceEqual(initial),
            "restart restores the first frame and controls");
    }

    private static void CheckStartupDataFailure()
    {
        string missingData = Path.Combine(Path.GetTempPath(), $"pocket-engine-missing-{Guid.NewGuid():N}");
        try { Client.Program.LoadCards(missingData); }
        catch (InvalidDataException error)
        {
            Require(error.Message.Contains(Path.Combine(missingData, "cards")) && error.Message.Contains("then relaunch"),
                "startup reports the affected folder and a recovery step");
            return;
        }
        throw new InvalidOperationException("Missing installed card data was accepted.");
    }

    private static void WaitForTask(Task task, string description)
    {
        WaitFor(() => task.IsCompleted, description);
        task.GetAwaiter().GetResult();
    }
}
