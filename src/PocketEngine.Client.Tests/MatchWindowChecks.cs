using System.Diagnostics;
using System.Runtime.ExceptionServices;
using PocketEngine.Actions;
using PocketEngine.App;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Client.Tests;

internal static partial class MatchWindowChecks
{
    private const long WorkflowSeed = 4085175208534514763;
    public static void Run(CardDatabase cards, BattlefieldProfile? profile = null)
    {
        // Keep the WinForms synchronization context installed while the workflows pump nested messages.
        using var context = new ApplicationContext();
        ExceptionDispatchInfo? failure = null;
        void OnIdle(object? sender, EventArgs args)
        {
            Application.Idle -= OnIdle;
            try
            {
                if (profile == null) RunWorkflows(cards);
                else RunBattlefieldProfile(cards, profile);
            }
            catch (Exception error) { failure = ExceptionDispatchInfo.Capture(error); }
            finally { context.ExitThread(); }
        }

        Application.Idle += OnIdle;
        Application.Run(context);
        failure?.Throw();
    }

    private static void RunWorkflows(CardDatabase cards)
    {
        var rules = Ruleset.LoadFromFile(Path.Combine("data", "rulesets", "pocket-v2.json"));
        var decks = new[] { "honey-gather", "mega-greninja-ex" }
            .Select(id => DeckList.LoadFromFile(Path.Combine("data", "decks", id + ".json"))).ToArray();
        RunWindow(cards, rules, decks, PlayOpeningAndAction);
        Console.WriteLine("ok - match window starts a match, places an Active, and plays a legal action");
        RunWindow(cards, rules, decks, CheckCardActions);
        Console.WriteLine("ok - battlefield keyboard navigation and card actions submit a legal action");
        CheckArtwork(cards, rules, decks);
        CheckShippedArtwork(cards);
        Console.WriteLine("ok - the match window loads credited card art, scales it, and falls back for damaged or missing art");
        CheckResponsivePresentation(cards, rules, decks);
        Console.WriteLine("ok - delayed artwork and cosmetic cues leave the current decision available");
        RunWindow(cards, rules, decks, CheckCardDrop);
        Console.WriteLine("ok - hand drops accept a legal Bench target and reject occupied, opponent, and stale targets");
        CheckEndTurnConfirmation(cards, rules, decks);
        Console.WriteLine("ok - End turn confirmation can be canceled and accepted");
        using (var artwork = new DelayedPreview())
            RunWindow(cards, rules, decks, form => CheckHandoff(form, artwork), artwork: artwork);
        Console.WriteLine("ok - match window clears the hand and history until the next seat is ready");
        CheckFileCommands(cards, rules, decks);
        Console.WriteLine("ok - match window resumes and replays a valid file and preserves live play when a file is rejected");
        CheckLifecycle(cards, rules, decks);
        CheckLiveChoiceFeedback(cards, rules, decks, stale: false);
        Console.WriteLine("ok - match window preserves a refused choice draft and submits the corrected answer");
        CheckLiveChoiceFeedback(cards, rules, decks, stale: true);
        Console.WriteLine("ok - a stale pending choice refreshes the live match to the current decision");
        CheckStaleHandoff(cards, rules, decks);
        Console.WriteLine("ok - a stale hot-seat response returns to handoff and clears private feedback");
        CheckChoiceRoutes(cards, rules, decks);
        CheckCompleteMatches(cards, decks);
    }

    private static void CheckEndTurnConfirmation(CardDatabase cards, Ruleset rules, DeckList[] decks)
    {
        bool confirm = false;
        int prompts = 0;
        var controller = new MatchController(cards, rules, () => WorkflowSeed);
        RunWindow(cards, rules, decks, form =>
        {
            OpenBattlefield(form);
            var request = controller.Presentation!.Decision;
            var actions = Find<ListBox>(form, "LegalActions");
            var submit = Find<Button>(form, "Submit");
            Select(actions, "End turn");
            submit.PerformClick();
            Require(prompts == 1 && ReferenceEquals(request, controller.Presentation?.Decision) && submit.Enabled
                && actions.SelectedItem?.ToString() == "End turn", "cancel keeps the current action available");
            confirm = true;
            submit.PerformClick();
            WaitFor(() => !controller.Busy && !ReferenceEquals(request, controller.Presentation?.Decision), "confirmed End turn");
            Require(prompts == 2 && ContainsRow(Find<ListBox>(form, "History"), "Player 1 ended their turn"),
                "the accepted confirmation submits the offered action");
        }, controller: controller, confirmEndTurn: () => { prompts++; return confirm; });
    }

    private static void OpenBattlefield(MatchForm form)
    {
        var submit = Find<Button>(form, "Submit");
        Find<Button>(form, "NewMatch").PerformClick();
        WaitFor(() => submit.Enabled && submit.Text.Contains("placement"), "opening placement");
        var openingHand = Find<HandControl>(form, "Hand");
        Require(openingHand.Items.Cast<CardRow>().Any(row => row.Label.Contains("Opening candidate")),
            "the opening hand marks host-provided placement candidates");
        submit.PerformClick();
        WaitFor(() => submit.Enabled && Find<ListBox>(form, "LegalActions").Items.Count > 0, "ordinary actions");
    }

    private static void CheckCardActions(MatchForm form)
    {
        form.Size = form.MinimumSize;
        OpenBattlefield(form);
        var hand = Find<HandControl>(form, "Hand");
        var board = Find<PlayerBoardControl>(form, "PlayerBoard");
        var context = Find<ListBox>(form, "ContextActions");
        var full = Find<ListBox>(form, "LegalActions");
        Require(form.FocusBattlefieldArea(Keys.F2), "the hand shortcut focuses a visible hand");
        Require(hand.GetItemRectangle(0).X < hand.GetItemRectangle(1).X, "hand cards share a horizontal strip at minimum size");
        Require(board.Width > form.ClientSize.Width / 2 && full.Height > 0 && Find<Button>(form, "Submit").Visible,
            "the battlefield and decision controls fit at minimum size");
        var combee = hand.Items.Cast<CardRow>().First(row => row.Card?.Name == "Combee");
        Require(combee.Label.Contains("Actions"), "an offered hand action is marked on its source");
        hand.SelectedItem = combee;
        var target = board.Items.Cast<CardRow>().Single(row => row.IsNextBench);
        Require(board.IsHighlightedTarget?.Invoke(target) == true, "selecting Combee highlights the next legal Bench slot");
        Require(form.FocusBattlefieldArea(Keys.F6) && Find<TextBox>(form, "CardInspector").Text.Contains("Combee"),
            "the inspection shortcut opens the selected hand card");
        Require(form.FocusBattlefieldArea(Keys.F6), "the inspector can close while the card stays selected");
        Require(form.FocusBattlefieldArea(Keys.F4) && ContainsRow(context, "Bench Combee"), "the card actions shortcut opens its choices");
        Require(ContainsRow(full, "End turn"), "the full action list is still available");
        Select(context, "Bench Combee");
        Find<Button>(form, "UseContextAction").PerformClick();
        WaitFor(() => ContainsRow(board, "Bench 1: Combee"), "contextual Bench action");
        Require(form.FocusBattlefieldArea(Keys.F3), "the battlefield shortcut moves focus to the board");
    }

    private static void CheckCardDrop(MatchForm form)
    {
        OpenBattlefield(form);
        var hand = Find<HandControl>(form, "Hand");
        var board = Find<PlayerBoardControl>(form, "PlayerBoard");
        var opponent = Find<PlayerBoardControl>(form, "OpponentBoard");
        string card = hand.Items.Cast<CardRow>().First(row => row.Card?.Name == "Combee").Card!.InstanceId;
        var drag = hand.BeginCardDrag?.Invoke(card) ?? throw new InvalidOperationException("Combee should be available to drag.");
        var active = board.Items.Cast<CardRow>().Single(row => row.IsSlot && row.BenchNumber == null);
        var empty = board.Items.Cast<CardRow>().Single(row => row.IsSlot && row.BenchNumber == 1);
        var later = board.Items.Cast<CardRow>().Single(row => row.IsSlot && row.BenchNumber == 2);
        var opposingSlot = opponent.Items.Cast<CardRow>().First(row => row.IsSlot);
        Require(!board.TryDrop(drag, active) && !board.TryDrop(drag, later) && !opponent.TryDrop(drag, opposingSlot),
            "a Basic can only be dropped on the next open slot on your own Bench");
        Require(board.TryDrop(drag, empty), "an offered Bench action can be submitted by dropping");
        WaitFor(() => ContainsRow(board, "Bench 1: Combee") && Find<Button>(form, "Submit").Enabled, "Bench drop to reach the engine");
        var nextEmpty = board.Items.Cast<CardRow>().Single(row => row.IsSlot && row.BenchNumber == 2);
        Require(!board.TryDrop(drag, nextEmpty), "a drag from the previous request cannot submit in the next request");
    }

    private static void CheckLiveChoiceFeedback(CardDatabase cards, Ruleset rules, DeckList[] decks, bool stale)
    {
        IMatchSession? session = null;
        var controller = new MatchController(cards, rules, () => WorkflowSeed, active =>
        {
            session = active;
            return active.AdvanceAsync();
        });
        RunWindow(cards, rules, decks, form =>
        {
            const string viewer = "Player 1";
            var submit = Find<Button>(form, "Submit");
            var actions = Find<ListBox>(form, "LegalActions");
            var feedback = Find<Label>(form, "DecisionFeedback");
            Find<Button>(form, "NewMatch").PerformClick();
            WaitFor(() => submit.Enabled, "opening placement");
            submit.PerformClick();
            WaitFor(() => submit.Enabled && actions.Items.Count > 0, "first action");
            Select(actions, "Play Serena's Choice");
            submit.PerformClick();
            WaitFor(() => form.Controls.Find("ChoiceEditor", true).Length == 1 && !controller.Busy, "Serena's Choice");

            var request = controller.Update!.Decision!;
            var choice = controller.Update.View.PendingChoice!;
            var editor = Find<ChoiceEditor>(form, "ChoiceEditor");
            var options = Find<ListBox>(editor, "ChoiceOptions");
            var instruction = Find<Label>(editor, "ChoiceInstruction");
            Require(!submit.Enabled && instruction.Text.Contains("Choose one option."), "an incomplete answer gets guidance");
            options.SelectedIndex = 0;
            Require(submit.Enabled && editor.ReadResponse()?.ContextId == choice.ContextId, "a complete answer can be sent");

            if (stale)
            {
                // The host advances while the window still has the old decision.
                var accepted = session!.SubmitDecisionAsync(viewer, request.Id, new SubmitChoiceAction(viewer, editor.ReadResponse()!));
                WaitForTask(accepted, "the host to consume the old choice");
                Require(accepted.Result == null, "the competing response is accepted by the host");
                submit.PerformClick();
                WaitFor(() => !controller.Busy && controller.Update?.Decision is { } current && current.Id != request.Id,
                    "the old choice to refresh to the current decision");
                Require(editor.IsDisposed && submit.Enabled && !feedback.Visible
                    && Find<Label>(form, "MatchMessage").Text.Contains("no longer available"), "a stale draft is replaced with current controls and distinct feedback");
                return;
            }

            // Send a well-counted but unavailable candidate to exercise real engine refusal outside editor guidance.
            var invalid = new SubmitChoiceAction(viewer, ChoiceResponse.ForInstance(choice.ContextId, "unavailable"));
            WaitForTask(controller.RunAsync(() => controller.SubmitAsync(request, invalid)), "the engine to refuse the response");
            Require(ReferenceEquals(editor, Find<ChoiceEditor>(form, "ChoiceEditor")) && options.SelectedIndex == 0 && submit.Enabled,
                "the refusal keeps the same decision editor and draft");
            Require(feedback.Visible && feedback.Text.Contains("Response refused.") && feedback.Text.Contains("offered options"),
                "the editor displays the engine's reason");
            var panel = Find<DecisionPanel>(form, "Decisions");
            Require(panel.HandleChoiceShortcut(Keys.Control | Keys.Back), "the reset shortcut reaches the active choice");
            Require(!feedback.Visible && !submit.Enabled, "editing clears the refusal and restores incomplete-input guidance");
            options.SelectedIndex = 1;
            Require(panel.HandleChoiceShortcut(Keys.Control | Keys.Enter), "the submit shortcut reaches the active choice");
            WaitFor(() => editor.IsDisposed && submit.Enabled && actions.Items.Count > 0, "the corrected response to advance play");
            Require(!feedback.Visible && controller.Update?.View.PendingChoice == null, "feedback clears once the choice resolves");
        }, controller: controller);
    }

    private static void CheckStaleHandoff(CardDatabase cards, Ruleset rules, DeckList[] decks)
    {
        IMatchSession? session = null;
        var controller = new MatchController(cards, rules, () => WorkflowSeed, active =>
        {
            session = active;
            return active.AdvanceAsync();
        });
        RunWindow(cards, rules, decks, form =>
        {
            const string viewer = "Player 1";
            Select(Find<ComboBox>(form, "PlayMode"), "Two humans");
            var ready = Find<Button>(form, "Ready");
            var submit = Find<Button>(form, "Submit");
            var feedback = Find<Label>(form, "DecisionFeedback");
            Find<Button>(form, "NewMatch").PerformClick();
            WaitFor(() => ready.Visible && ready.Enabled, "first hot-seat handoff");
            ready.PerformClick();
            WaitFor(() => submit.Enabled, "first seat's opening decision");
            var request = controller.Update!.Decision!;
            var invalid = new SetupPlacementAction(viewer, "unavailable", []);
            WaitForTask(controller.RunAsync(() => controller.SubmitAsync(request, invalid)), "the opening to be refused");
            Require(feedback.Visible, "the first seat sees its refusal");
            var accepted = session!.SubmitDecisionAsync(viewer, request.Id,
                new SetupPlacementAction(viewer, request.Opening!.Candidates[0].InstanceId, []));
            WaitForTask(accepted, "the host to consume the first opening");
            Require(accepted.Result == null, "the competing opening is accepted by the host");
            submit.PerformClick();
            WaitFor(() => ready.Visible && ready.Enabled, "stale opening to return to handoff");
            Require(controller.NextViewer == "Player 2" && Find<ListBox>(form, "Hand").Items.Count == 0 && feedback.Text.Length == 0
                && Find<Label>(form, "MatchMessage").Text.Length == 0 && !submit.Enabled,
                "handoff clears the former seat's hand, request, and messages");
            ready.PerformClick();
            WaitFor(() => submit.Enabled && controller.Update?.View.ViewerId == "Player 2", "second seat to reveal its decision");
            Require(!feedback.Visible, "the second seat does not see the first seat's refusal");
        }, controller: controller);
    }

    private static void RunWindow(CardDatabase cards, Ruleset rules, DeckList[] decks, Action<MatchForm> workflow,
        Func<string?>? pickMatchFile = null, Func<bool>? confirmReplacement = null, MatchController? controller = null,
        Func<long, string?>? pickSaveFile = null, Func<bool>? confirmEndTurn = null, ICardArtwork? artwork = null)
    {
        using var form = new MatchForm(cards, rules, decks, () => WorkflowSeed, pickMatchFile, confirmReplacement, controller, pickSaveFile,
            confirmEndTurn ?? (() => true), artwork)
        {
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-32000, -32000),
        };
        form.Show();
        try { workflow(form); }
        finally
        {
            if (!form.IsDisposed) form.Close();
            WaitFor(() => form.IsDisposed, "window to close");
        }
    }

    private static void CheckFileCommands(CardDatabase cards, Ruleset rules, DeckList[] decks)
    {
        var engine = new RulesEngine(rules, cards, new EventBus(), new Rng(19)) { RecordActions = true };
        const string savedPlayer = "Saved player";
        engine.StartGame("file-workflow", [
            new(savedPlayer, decks[0].EnergyTypes, decks[0].Resolve(cards)),
            new("Saved opponent", decks[1].EnergyTypes, decks[1].Resolve(cards)),
        ], 19);
        var recording = engine.ExportRecording();
        var file = new LocalMatchFile(LocalMatchFile.CurrentVersion, [SeatController.Human, SeatController.Heuristic],
            null, recording.ToJson());
        var incompatible = recording with { Compatibility = recording.Compatibility with { RulesetId = "other-rules" } };
        var tampered = recording with { Actions = [new EndTurnAction(savedPlayer)] };
        var rejected = new (string Json, string Message)[]
        {
            ("{", "invalid JSON"),
            ((file with { RecordingJson = incompatible.ToJson() }).ToJson(), "Use the engine, rules, and card data"),
            ((file with { RecordingJson = tampered.ToJson() }).ToJson(), "diverged after 0 verified actions"),
        };

        string path = Path.GetTempFileName();
        bool confirm = true;
        bool failPreparation = false;
        IMatchSession? rejectedSession = null;
        var controller = new MatchController(cards, rules, () => WorkflowSeed, session =>
        {
            if (!failPreparation) return session.AdvanceAsync();
            rejectedSession = session;
            return Task.FromException<SessionProgress>(new InvalidOperationException("Injected restore preparation fault"));
        });
        try
        {
            RunWindow(cards, rules, decks, form =>
            {
                var start = Find<Button>(form, "NewMatch");
                var resume = Find<Button>(form, "ResumeMatch");
                var openReplay = Find<Button>(form, "OpenReplay");
                var submit = Find<Button>(form, "Submit");
                var message = Find<Label>(form, "MatchMessage");
                var board = Find<Label>(form, "PlayerSummary");
                start.PerformClick();
                WaitFor(() => submit.Enabled, "original opening placement");
                Require(board.Text.Contains("Player 1"), "the original match is visible");

                foreach (var (json, expectedMessage) in rejected)
                {
                    File.WriteAllText(path, json);
                    resume.PerformClick();
                    WaitFor(() => resume.Enabled, "resume to reject the file");
                    Require(message.Text.Contains(expectedMessage, StringComparison.Ordinal), message.Text);
                    Require(!OpenReplayAndClose(openReplay), "a rejected replay must not open its window");
                    Require(message.Text.Contains(expectedMessage, StringComparison.Ordinal), message.Text);
                    Require(submit.Enabled && board.Text.Contains("Player 1"),
                        $"Expected the original match and decision after '{expectedMessage}'. Submit enabled: {submit.Enabled}. "
                        + $"Board: {board.Text}. Message: {message.Text}");
                }

                File.WriteAllText(path, file.ToJson());
                Require(OpenReplayAndClose(openReplay), "the valid file opens a replay window");
                Require(submit.Enabled && board.Text.Contains("Player 1"), "replay leaves the original match available");
                var original = controller.Update?.Decision;
                confirm = false;
                resume.PerformClick();
                Require(ReferenceEquals(controller.Update?.Decision, original) && submit.Enabled,
                    "declining resume keeps the original decision");
                confirm = true;
                failPreparation = true;
                resume.PerformClick();
                WaitFor(() => resume.Enabled, "resume preparation to fail");
                Require(message.Text.Contains("Could not prepare the next decision")
                    && ReferenceEquals(controller.Update?.Decision, original) && submit.Enabled,
                    "a restore that fails before its first decision preserves the live match");
                VerifyDisposed(rejectedSession!);
                failPreparation = false;
                resume.PerformClick();
                WaitFor(() => submit.Enabled && board.Text.Contains(savedPlayer), "the saved player's opening placement");
                submit.PerformClick();
                WaitFor(() => Find<ListBox>(form, "LegalActions").Items.Count > 0 && submit.Enabled, "play to advance after resume");
            }, () => path, () => confirm, controller);
        }
        finally { File.Delete(path); }
    }

    private static bool OpenReplayAndClose(Button openReplay)
    {
        bool opened = false;
        using var timer = new System.Windows.Forms.Timer { Interval = 20 };
        timer.Tick += (_, _) =>
        {
            if (Application.OpenForms.OfType<ReplayForm>().FirstOrDefault() is not { } replay) return;
            opened = true;
            replay.Close();
        };
        timer.Start();
        openReplay.PerformClick();
        WaitFor(() => openReplay.Enabled, "the replay command to finish");
        return opened;
    }

    private static void PlayOpeningAndAction(MatchForm form)
    {
        var submit = Find<Button>(form, "Submit");
        var actions = Find<ListBox>(form, "LegalActions");
        var board = Find<ListBox>(form, "PlayerBoard");
        Find<Button>(form, "NewMatch").PerformClick();
        WaitFor(() => submit.Enabled && submit.Text.Contains("placement", StringComparison.Ordinal), "opening placement");
        submit.PerformClick();
        WaitFor(() => submit.Enabled && actions.Items.Count > 0, "first action");
        Require(ContainsRow(board, "Active: Cutiefly"), "the opening Active appears on the board");
        if (!SystemInformation.HighContrast)
        {
            var mat = Program.Children<BattlefieldMat>(form).Single();
            using var rendered = new Bitmap(mat.Width, mat.Height);
            mat.DrawToBitmap(rendered, mat.ClientRectangle);
            int x = mat.Width / 2;
            Require(rendered.GetPixel(x, 3).ToArgb() == Color.FromArgb(44, 75, 101).ToArgb()
                && rendered.GetPixel(x, mat.Height - 4).ToArgb() == Color.FromArgb(35, 86, 79).ToArgb()
                && rendered.GetPixel(x, mat.Height / 2).ToArgb() == Color.FromArgb(188, 216, 207).ToArgb(),
                "the battlefield mat remains visible above, between, and below the board controls");
        }
        Select(actions, "Bench Combee");
        submit.PerformClick();
        WaitFor(() => submit.Enabled && ContainsRow(board, "Bench 1: Combee"), "Combee to appear on the Bench");
        Require(ContainsRow(Find<ListBox>(form, "History"), "put Combee into play"), "the played card appears in history");
    }

    private static void CheckHandoff(MatchForm form, DelayedPreview artwork)
    {
        Select(Find<ComboBox>(form, "PlayMode"), "Two humans");
        var ready = Find<Button>(form, "Ready");
        var submit = Find<Button>(form, "Submit");
        var hand = Find<ListBox>(form, "Hand");
        var history = Find<ListBox>(form, "History");
        var actions = Find<ListBox>(form, "LegalActions");
        Find<Button>(form, "NewMatch").PerformClick();
        WaitFor(() => ready.Visible && ready.Enabled, "first seat handoff");
        Require(hand.Items.Count == 0, "the first hand is private before Ready");
        ready.PerformClick();
        WaitFor(() => submit.Enabled && hand.Items.Count > 0, "first seat opening");
        Require(ContainsRow(hand, "Cutiefly"), "Player 1 sees the Honey Gather hand");
        hand.SelectedIndex = 0;
        Find<CheckBox>(form, "ShowInspector").Checked = true;
        var inspector = Find<TextBox>(form, "CardInspector");
        Require(inspector.Text.Length > 0, "the current player can inspect their hand");
        Require(artwork.Pending, "the private card artwork is still loading");
        submit.PerformClick();
        WaitFor(() => ready.Visible && ready.Enabled, "second seat handoff");
        Require(hand.Items.Count == 0 && history.Items.Count == 0 && actions.Items.Count == 0 && !submit.Enabled,
            "private controls clear during handoff");
        Require(inspector.Text.Length == 0 && Find<ListBox>(form, "ContextActions").Items.Count == 0,
            "handoff clears the inspector and card actions");
        Require(hand.AccessibilityObject.GetChildCount() <= 0
            && Find<Label>(form, "PlayerSummary").Text.Length == 0,
            "the handoff clears accessibility items and the seat summary");
        Require(artwork.FirstToken.IsCancellationRequested, "handoff cancels the previous seat's card preview");
        artwork.Release();
        ready.PerformClick();
        WaitFor(() => submit.Enabled && hand.Items.Count > 0, "second seat opening");
        Require(!ContainsRow(hand, "Cutiefly"), "Player 2 sees only their own deck's cards");
        Require(Find<PictureBox>(form, "CardArtworkPreview").Image == null, "a late image from the previous seat stays hidden");
    }

    private static void WaitFor(Func<bool> condition, string description)
    {
        var timeout = Stopwatch.StartNew();
        while (!condition())
        {
            if (timeout.Elapsed >= TimeSpan.FromSeconds(10))
                throw new InvalidOperationException($"Timed out waiting for {description}.");
            Application.DoEvents();
            Thread.Sleep(5);
        }
    }

    private static T Find<T>(Control root, string name) where T : Control =>
        (T)root.Controls.Find(name, searchAllChildren: true).Single();

    private static bool ContainsRow(ListBox list, string text) =>
        list.Items.Cast<object>().Any(item => item.ToString()!.Contains(text, StringComparison.Ordinal));

    private static void Select(ListControl control, string label)
    {
        int index = control switch
        {
            ListBox list => list.FindStringExact(label),
            ComboBox combo => combo.FindStringExact(label),
            _ => -1,
        };
        Require(index >= 0, $"Expected option '{label}'.");
        control.SelectedIndex = index;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
