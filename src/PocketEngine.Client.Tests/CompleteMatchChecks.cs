using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.App;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Client.Tests;

internal static partial class MatchWindowChecks
{
    private static void CheckCompleteMatches(CardDatabase cards, DeckList[] decks, BattlefieldProfile? profile = null)
    {
        foreach (var opponent in Enum.GetValues<SeatController>())
        {
            if (profile?.Mode is { } selected && opponent != selected) continue;
            Console.WriteLine($"# match window full workflow: {opponent}");
            var rules = Ruleset.LoadFromFile(Path.Combine("data", "rulesets", "pocket-v2.json"));
            // The released hot-seat fixture reaches an out-of-turn promotion. Shorten the AI fixtures to bound search time.
            if ((profile == null || profile.ShortWorkflow) && opponent != SeatController.Human) rules.Turn.MaxTurns = 4;
            long seed = opponent == SeatController.Human ? 1122 : WorkflowSeed;
            var controller = new MatchController(cards, rules, () => seed) { Metrics = profile?.Metrics };
            long rendering = 0;
            if (profile != null)
            {
                controller.ViewChanged += () => rendering = System.Diagnostics.Stopwatch.GetTimestamp();
                controller.ProfileTiming = profile.ReportSlowWork;
            }
            using var artwork = profile == null ? null : new LocalCardArtwork(Path.Combine("data", "images")) { Metrics = profile.Metrics };
            var timer = System.Diagnostics.Stopwatch.StartNew();
            string path = Path.Combine(Path.GetTempPath(), $"pocket-engine-{Guid.NewGuid():N}.pocketmatch");
            bool cancelSave = true;
            try
            {
                RunWindow(cards, rules, decks, form =>
                {
                    if (profile != null) controller.ViewChanged += () => profile.ReportSlowWork(rendering,
                        $"rendering {controller.Presentation?.Decision?.Choice?.Kind.ToString() ?? "the match view"}");
                    GameView final;
                    using (profile?.Measure($"{opponent}: play through completion and resume a checkpoint"))
                        final = PlayToEnd(form, controller, cards, opponent, seed, path, () => cancelSave = false, profile);
                    using (profile?.Measure($"{opponent}: save the completed match"))
                        SaveThroughWindow(form, controller, path);
                    var file = LocalMatchFile.ReadAsync(path);
                    WaitForTask(file, "reading the completed match file");
                    Require(file.Result.Controllers.SequenceEqual([SeatController.Human, opponent]),
                        $"the completed match retained its Human vs {opponent} controller settings");
                    using (profile?.Measure($"{opponent}: replay the completed match"))
                        VerifyReplayWindow(form, controller, final, fromResult: opponent == SeatController.Human, paced: profile != null);
                }, () => path, () => true, controller, _ => cancelSave ? null : path, artwork: artwork);
            }
            finally { File.Delete(path); }
            if (artwork != null && profile != null) FinishArtworkProfile(opponent + " full workflow", artwork, profile);
            Console.WriteLine($"ok - match window completes, saves, resumes, and replays Human vs {opponent}");
            if (profile != null) Console.WriteLine($"# {opponent} full workflow elapsed {timer.Elapsed.TotalSeconds:F2} s");
        }
    }

    private static GameView PlayToEnd(MatchForm form, MatchController controller, CardDatabase cards, SeatController opponent,
        long seed, string path, Action allowSave, BattlefieldProfile? profile)
    {
        string mode = opponent switch
        {
            SeatController.Human => "Two humans",
            SeatController.Heuristic => "Heuristic AI",
            SeatController.Mcts => "MCTS AI",
            _ => throw new InvalidOperationException($"Unknown mode {opponent}."),
        };
        Select(Find<ComboBox>(form, "PlayMode"), mode);
        var submit = Find<Button>(form, "Submit");
        var rng = GameDriver.AgentRng(seed);
        var players = new Dictionary<string, HeuristicAgent>
        {
            ["Player 1"] = new("Player 1", cards, rng),
            ["Player 2"] = new("Player 2", cards, rng),
        };
        bool saved = false;
        bool playedSerena = false;
        bool sawTurnHandoff = false;
        bool sawOutOfTurnHandoff = false;
        string? previousViewer = null;
        if (profile != null) profile.Activity = "opening the match";
        Find<Button>(form, "NewMatch").PerformClick();
        for (int step = 0; step < 400; step++)
        {
            WaitForMatch(form, controller, $"{mode} decision {step + 1}", profile);
            bool handedOff = controller.NextViewer != null;
            var update = RevealWaitingSeat(form, controller);
            var view = update.View;
            if (view.Status == GameStatus.Finished)
            {
                Require(saved && !submit.Enabled, $"{mode} finished after saving and resuming");
                if (opponent == SeatController.Human)
                    Require(sawTurnHandoff && sawOutOfTurnHandoff, "hot-seat covers turn changes and a choice outside its chooser's turn");
                string result = view.IsDraw ? "Draw" : $"{view.WinnerId} wins";
                Require(Find<Label>(form, "MatchTurn").Text.Contains(result), "the final result appears on the match board");
                Require(Find<Label>(form, "MatchResult").Text.Contains(result) && Find<Button>(form, "ReplayFinishedMatch").Enabled,
                    "the result is readable and offers replay without opening a file");
                return view;
            }

            string viewer = view.ViewerId!;
            var decision = update.Decision ?? throw new InvalidOperationException($"{mode} has no request at step {step + 1}.");
            if (handedOff && previousViewer != null && previousViewer != viewer && view.Status == GameStatus.InProgress)
            {
                sawTurnHandoff |= decision.Request.Kind == DecisionKind.Action && view.ActivePlayerId == viewer;
                sawOutOfTurnHandoff |= decision.Request.Kind == DecisionKind.PendingChoice && view.ActivePlayerId != viewer;
            }
            previousViewer = viewer;

            bool checkpoint = opponent switch
            {
                SeatController.Human => decision.Request.Kind == DecisionKind.Action,
                SeatController.Heuristic => playedSerena && decision.Request.Kind == DecisionKind.PendingChoice,
                SeatController.Mcts => decision.Request.Kind == DecisionKind.Setup,
                _ => false,
            };
            if (!saved && checkpoint)
            {
                if (profile != null) profile.Activity = $"checkpoint at decision {step + 1}";
                CheckSaveResume(form, controller, view, decision, path, allowSave);
                update = controller.Update!;
                view = update.View;
                decision = update.Decision!;
                saved = true;
            }

            var player = players[viewer];
            if (profile != null) profile.Activity = $"preparing {decision.Request.Kind} decision {step + 1}";
            long preparing = System.Diagnostics.Stopwatch.GetTimestamp();
            if (opponent == SeatController.Heuristic && decision.Request.Kind == DecisionKind.Setup)
                CheckOpeningRefusal(form, controller, decision);
            PlayerAction action;
            if (opponent == SeatController.Heuristic && !playedSerena && decision.Request.Kind == DecisionKind.Action)
            {
                string serena = view.Player(viewer).Hand.Single(card => cards.Get(card.DefinitionKey).Name == "Serena's Choice").InstanceId;
                action = decision.Request.Legal.OfType<PlayTrainerAction>().Single(play => play.HandCardInstanceId == serena);
                playedSerena = true;
            }
            else
            {
                action = decision.Request.Kind switch
                {
                    DecisionKind.Setup => player.DecideSetup(view),
                    DecisionKind.PendingChoice => player.DecidePendingChoice(view, decision.Request.Legal.OfType<SubmitChoiceAction>().ToArray()),
                    _ => player.DecideAction(view, decision.Request.Legal) ?? new EndTurnAction(viewer),
                };
            }
            EnterMatchDecision(form, view, decision, action);
            profile?.ReportSlowWork(preparing, "preparing fixture input");
            Require(submit.Enabled, $"{mode} can submit {action.GetType().Name} at step {step + 1}");
            if (profile != null) profile.Activity = $"submitting {action.GetType().Name} at decision {step + 1}";
            long submitting = System.Diagnostics.Stopwatch.GetTimestamp();
            submit.PerformClick();
            profile?.ReportSlowWork(submitting, "submit button handler");
            WaitForMatch(form, controller, $"{mode} to accept {action.GetType().Name}", profile);
            Require(controller.DecisionRefusal == null, $"{mode} refused {action.GetType().Name}: {controller.DecisionRefusal}");
        }
        throw new InvalidOperationException($"{mode} did not finish within 400 human decisions.");
    }

    private static void CheckOpeningRefusal(MatchForm form, MatchController controller, LocalDecision decision)
    {
        var active = Find<ComboBox>(form, "OpeningActive");
        var bench = Find<CheckedListBox>(form, "OpeningBench");
        var submit = Find<Button>(form, "Submit");
        int duplicate = active.SelectedIndex;
        long revision = controller.Presentation!.Revision;
        controller.Interaction.Cancel();
        RenderSameFrame(form);
        Require(controller.Interaction.IsDraftCancelled && controller.Interaction.Draft == null && active.SelectedIndex == -1
            && bench.CheckedItems.Count == 0 && !submit.Enabled, "opening cancellation stays authoritative across rendering");
        active.SelectedIndex = duplicate;
        WaitFor(() => submit.Enabled && !controller.Interaction.IsDraftCancelled, "explicit Active selection after cancellation");
        bench.SetItemChecked(duplicate, true);
        WaitFor(() => controller.Interaction.Validation?.Status == ResponseStatus.Illegal, "engine validation of the duplicate opening draft");
        submit.PerformClick();
        var feedback = Find<Label>(form, "DecisionFeedback");
        Require(controller.Update?.Decision?.Token == decision.Token && controller.Presentation!.Revision == revision
            && active.SelectedIndex == duplicate && bench.GetItemChecked(duplicate) && feedback.Visible && !submit.Enabled,
            "engine validation disables the invalid placement without consuming the token or losing the Active and Bench draft");
        bench.SetItemChecked(duplicate, false);
        WaitFor(() => submit.Enabled && controller.Interaction.Validation?.Status == ResponseStatus.Ok, "corrected opening validation");
        Require(!feedback.Visible && submit.Enabled, "correcting the visible Bench selection clears the refusal");
    }

    private static void EnterMatchDecision(MatchForm form, GameView view, LocalDecision decision, PlayerAction action)
    {
        if (action is SetupPlacementAction setup)
        {
            var active = Find<ComboBox>(form, "OpeningActive");
            var bench = Find<CheckedListBox>(form, "OpeningBench");
            var candidates = active.Items.Cast<CardRow>().ToArray();
            active.SelectedIndex = Array.FindIndex(candidates, row => row.Card?.InstanceId == setup.ActiveInstanceId);
            for (int i = 0; i < candidates.Length; i++)
                bench.SetItemChecked(i, setup.BenchInstanceIds.Contains(candidates[i].Card!.InstanceId));
        }
        else if (action is SubmitChoiceAction choice)
            EnterChoice(Find<ChoiceEditor>(form, "ChoiceEditor"), view.PendingChoice!, choice.Response);
        else
        {
            Require(form.FocusBattlefieldArea(Keys.F5), "the full action list opens for an ordinary action");
            var actions = Find<ListBox>(form, "LegalActions");
            int index = decision.Request.Legal.ToList().FindIndex(offered => offered == action);
            actions.SelectedIndex = Array.FindIndex(actions.Items.Cast<DecisionPanel.ActionRow>().ToArray(), row => row.Action.Id == ActionIdentity.For(decision.Request.Legal[index]));
        }
    }

    private static SeatUpdate RevealWaitingSeat(MatchForm form, MatchController controller)
    {
        if (controller.NextViewer is { } next)
        {
            Require(Find<ListBox>(form, "Hand").Items.Count == 0 && Find<ListBox>(form, "History").Items.Count == 0
                && Find<ListBox>(form, "LegalActions").Items.Count == 0 && !Find<Button>(form, "Submit").Enabled
                && form.Controls.Find("ChoiceEditor", true).Length == 0, $"private controls clear at handoff to {next}");
            Find<Button>(form, "Ready").PerformClick();
            WaitForMatch(form, controller, $"revealing {next}");
            Require(controller.Update?.View.ViewerId == next, $"Ready reveals {next}");
        }
        return controller.Update ?? throw new InvalidOperationException("The match has no visible seat.");
    }

    private static void CheckSaveResume(MatchForm form, MatchController controller, GameView view, LocalDecision decision,
        string path, Action allowSave)
    {
        var history = Find<ListBox>(form, "History");
        var savedHistory = history.Items.Cast<object>().Select(row => row.ToString()).ToArray();
        Find<Button>(form, "SaveMatch").PerformClick();
        Require(!File.Exists(path) && ReferenceEquals(controller.Update?.Decision, decision), "canceling Save leaves the decision available");
        allowSave();
        SaveThroughWindow(form, controller, path);
        Find<Button>(form, "ResumeMatch").PerformClick();
        WaitForMatch(form, controller, "resuming the checkpoint");
        var restored = RevealWaitingSeat(form, controller);
        var sameView = Task.Run(() => JsonSerializer.Serialize(restored.View, ActionJson.Options)
            == JsonSerializer.Serialize(view, ActionJson.Options));
        WaitForTask(sameView, "comparing the live and restored snapshots");
        Require(sameView.Result && restored.Decision?.Request.Kind == decision.Request.Kind,
            "resume restores the checkpoint and its outstanding decision");
        Require(savedHistory.Length > 0 && history.Items.Cast<object>().Select(row => row.ToString()).SequenceEqual(savedHistory),
            "resume restores the visible seat's history");
        if (view.PendingChoice != null)
            Require(form.Controls.Find("ChoiceEditor", true).Length == 1, "the restored private choice is answerable in the match window");
    }

    private static void SaveThroughWindow(MatchForm form, MatchController controller, string path)
    {
        Find<Button>(form, "SaveMatch").PerformClick();
        WaitForMatch(form, controller, "saving the match");
        Require(File.Exists(path) && Find<Label>(form, "MatchMessage").Text == "Match saved.", "Save writes the selected filename");
    }

    private static void WaitForMatch(MatchForm form, MatchController controller, string step, BattlefieldProfile? profile = null)
    {
        long started = profile == null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
        try { WaitFor(() => !controller.Busy, step); }
        catch (InvalidOperationException error)
        {
            throw new InvalidOperationException($"{error.Message} {DescribeState()}", error);
        }
        finally
        {
            profile?.RecordWorkflowWait(step, System.Diagnostics.Stopwatch.GetElapsedTime(started), DescribeState(), controller.Busy);
        }
        Require(!controller.Faulted, $"{step}: {DescribeState()}");

        string DescribeState() =>
            $"{Find<Label>(form, "MatchTurn").Text} | {Find<Label>(form, "MatchMessage").Text}"
            + $" | next seat {controller.NextViewer ?? "none"} | request {controller.Update?.Decision?.Request.Kind}";
    }

    private static void VerifyReplayWindow(MatchForm form, MatchController controller, GameView final, bool fromResult, bool paced)
    {
        bool verified = false;
        Exception? error = null;
        using var timer = new System.Windows.Forms.Timer { Interval = 20 };
        timer.Tick += (_, _) =>
        {
            if (Application.OpenForms.OfType<ReplayForm>().FirstOrDefault() is not { } replay) return;
            timer.Stop();
            try
            {
                var next = Find<Button>(replay, "ReplayNext");
                var position = Find<Label>(replay, "ReplayPosition");
                var hand = Find<HandControl>(replay, "Hand");
                string[] firstFrame = hand.Items.Cast<CardRow>().Select(row => row.Card!.InstanceId).ToArray();
                next.PerformClick();
                Require(position.Text.StartsWith("Action 1 of "), "Next steps through one recorded action");
                Require(Find<ProgressBar>(replay, "ReplayProgress").Value == 1 && position.Text.Contains("Paused"),
                    "a manual step advances the progress bar while playback remains paused");
                Find<Button>(replay, "ReplayRestart").PerformClick();
                Require(position.Text.StartsWith("Action 0 of ")
                    && hand.Items.Cast<CardRow>().Select(row => row.Card!.InstanceId).SequenceEqual(firstFrame), "Restart restores the first frame");
                for (int step = 0; next.Enabled && step < 400; step++)
                {
                    next.PerformClick();
                    Application.DoEvents();
                    if (paced) Thread.Sleep(5);
                }
                string outcome = final.IsDraw ? "Draw" : $"{final.WinnerId} wins";
                Require(position.Text.Contains("End of recording") && Find<Label>(replay, "ReplayOutcome").Text.Contains(outcome),
                    "replay reaches the live outcome");
                string viewer = fromResult ? final.ViewerId! : "Player 1";
                Require(final.ViewerId == viewer && hand.Items.Cast<CardRow>().Select(row => row.Card!.InstanceId)
                    .SequenceEqual(final.Player(viewer).Hand.Select(card => card.InstanceId)),
                    "the visual replay hand matches only the viewer's live hand");
                verified = true;
            }
            catch (Exception failure) { error = failure; }
            finally { replay.Close(); }
        };
        timer.Start();
        Find<Button>(form, fromResult ? "ReplayFinishedMatch" : "OpenReplay").PerformClick();
        WaitForMatch(form, controller, "replaying the completed match");
        if (error != null) throw new InvalidOperationException("Completed match replay failed.", error);
        Require(verified && controller.Update?.View == final, $"replay opens and leaves the finished live match available. {controller.Message}");
    }
}
