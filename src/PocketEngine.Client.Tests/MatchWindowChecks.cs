using System.Diagnostics;
using System.Runtime.ExceptionServices;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;

namespace PocketEngine.Client.Tests;

internal static partial class MatchWindowChecks
{
    private const long WorkflowSeed = 4085175208534514763;
    private static TimeSpan _workflowTimeout = TimeSpan.FromSeconds(10);
    public static void Run(CardDatabase cards, BattlefieldProfile? profile = null, bool quickFixesOnly = false, bool closeSpikeChecksOnly = false, bool imageMemoryOnly = false, bool gdiInspectionOnly = false)
    {
        // Keep the WinForms synchronization context installed while the workflows pump nested messages.
        using var context = new ApplicationContext();
        ExceptionDispatchInfo? failure = null;
        void OnIdle(object? sender, EventArgs args)
        {
            Application.Idle -= OnIdle;
            try
            {
                if (gdiInspectionOnly) CheckGdiInspection(cards);
                else if (imageMemoryOnly) CheckArtworkMemory();
                else if (closeSpikeChecksOnly) CheckDetachedLateResult(cards);
                else if (quickFixesOnly)
                {
                    CheckQuickFixes(cards);
                    var rules = Ruleset.LoadFromFile(Path.Combine("data", "rulesets", "pocket-v3.json"));
                    var decks = new[] { "honey-gather", "mega-greninja-ex" }
                        .Select(id => DeckList.LoadFromFile(Path.Combine("data", "decks", id + ".json"))).ToArray();
                    CheckLifecycle(cards, rules, decks);
                }
                else if (profile == null) RunWorkflows(cards);
                else
                {
                    _workflowTimeout = TimeSpan.FromSeconds(60); // profiling reports slow work rather than imposing the normal CI watchdog
                    try { RunBattlefieldProfile(cards, profile); }
                    finally { _workflowTimeout = TimeSpan.FromSeconds(10); }
                }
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
        CheckProcessShutdown(cards);
        CheckPreferencePurity(cards);
        CheckDetachedLateResult(cards);
        CheckPublicationArtwork();
        CheckOutcomeRecovery(cards);
        CheckArtworkMemory();
        CheckQuickFixes(cards);
        CheckFieldFeedback(cards);
        Console.WriteLine("ok - " + QuickFixCatalog.FieldFeedback);
        var rules = Ruleset.LoadFromFile(Path.Combine("data", "rulesets", "pocket-v2.json"));
        var decks = new[] { "honey-gather", "mega-greninja-ex" }
            .Select(id => DeckList.LoadFromFile(Path.Combine("data", "decks", id + ".json"))).ToArray();
        RunWindow(cards, rules, decks, PlayOpeningAndAction);
        Console.WriteLine("ok - match window starts a match, places an Active, and plays a legal action");
        var currentRules = Ruleset.LoadFromFile(Path.Combine("data", "rulesets", "pocket-v3.json"));
        var playableDecks = Directory.GetFiles(Path.Combine("data", "decks"), "*.json")
            .Order(StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToArray();
        RunWindow(cards, currentRules, playableDecks, form =>
        {
            Select(Find<ComboBox>(form, "PlayerDeck"), "Blastoise & Lapras");
            OpenBattlefield(form);
            var active = Find<BoardCardList>(form, "PlayerBoardActive");
            Require(ContainsRow(active, "Active: Lapras") || ContainsRow(active, "Active: Squirtle"),
                "the selected deck opens with one of its Basic Pokémon");
        });
        Console.WriteLine("ok - the match window starts a Pocket v3 match with Blastoise & Lapras");
        RunWindow(cards, rules, decks, CheckCardActions);
        Console.WriteLine("ok - battlefield keyboard navigation and card actions submit a legal action");
        CheckNamedMoveRouting(cards, rules);
        Console.WriteLine("ok - named moves route attack, retreat, and Energy attachment independently of target cards");
        CheckSingleCardChoice(cards, rules);
        Console.WriteLine("ok - promotion picks a named Bench Pokémon and submits the canonical response");
        CheckHandChoiceTray(cards, rules);
        Console.WriteLine("ok - the card tray accepts drops and keeps duplicate copies distinct");
        CheckStadiumAndTools(cards, rules);
        Console.WriteLine("ok - Stadium and Tool names appear on the board and clear with the snapshot");
        CheckArtwork(cards, rules, decks);
        Console.WriteLine("ok - " + QuickFixCatalog.MissingArt);
        CheckShippedArtwork(cards);
        Console.WriteLine("ok - the match window loads credited card art, scales it, and falls back for damaged or missing art");
        CheckResponsivePresentation(cards, rules, decks);
        Console.WriteLine("ok - delayed artwork and cosmetic cues leave the current decision available");
        RunWindow(cards, rules, decks, CheckCardDrop);
        Console.WriteLine("ok - hand drops accept a legal Bench target and reject occupied, opponent, and stale targets");
        RunWindow(cards, rules, decks, CheckDirectBoardMoves);
        Console.WriteLine("ok - INT-1 INT-8 clicking and dropping use issued targets and retain selection/targeting across re-render");
        CheckOpeningAndTrainerDrops(cards);
        Console.WriteLine("ok - setup drops, first-turn Wynaut, and Item, Supporter, and Tool drops reach the engine");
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
        Console.WriteLine("ok - " + QuickFixCatalog.Handoff);
        Console.WriteLine("ok - a stale hot-seat response returns to handoff and clears private feedback");
        CheckChoiceRoutes(cards, rules);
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
            var endTurn = Find<Button>(form, "EndTurn");
            endTurn.PerformClick();
            Require(prompts == 1 && ReferenceEquals(request, controller.Presentation?.Decision) && endTurn.Enabled,
                "cancel keeps the current turn available");
            confirm = true;
            endTurn.PerformClick();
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
        WaitFor(() => Find<Button>(form, "EndTurn").Enabled && Find<ListBox>(form, "LegalActions").Items.Count > 0,
            "ordinary actions");
    }

    private static void CheckCardActions(MatchForm form)
    {
        form.Size = form.MinimumSize;
        OpenBattlefield(form);
        var hand = Find<HandControl>(form, "Hand");
        var board = Find<PlayerBoardControl>(form, "PlayerBoard");
        var context = Find<ContextualActionPanel>(form, "ContextActions");
        var full = Find<ListBox>(form, "LegalActions");
        Require(form.FocusBattlefieldArea(Keys.F2), "the hand shortcut focuses a visible hand");
        Require(hand.GetItemRectangle(0).X < hand.GetItemRectangle(1).X, "hand cards share a horizontal strip at minimum size");
        var active = Find<BoardCardList>(form, "PlayerBoardActive");
        var bench = Find<BoardCardList>(form, "PlayerBoardBench");
        Require(context.Visible && board.Width > form.ClientSize.Width / 2 && !full.Visible && Find<Button>(form, "EndTurn").Visible
            && active.PointToScreen(Point.Empty).X < bench.PointToScreen(Point.Empty).X
            && active.Items.Count == 1 && bench.Items.Count == 3
            && bench.GetItemRectangle(2).Right <= bench.ClientSize.Width,
            $"separate Active and Bench zones fit at minimum size with the full action list closed "
            + $"(board {board.Width}/{form.ClientSize.Width}, Bench right {bench.GetItemRectangle(2).Right}/{bench.ClientSize.Width}, "
            + $"moves visible {context.Visible}, full list visible {full.Visible})");
        int boardWidth = board.Width;
        int benchLeft = bench.PointToScreen(Point.Empty).X;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            ClickSlot(active, 0);
            ClickSlot(bench, 0);
            Require(active.Selection == null && bench.Selection is { BenchNumber: 1 } && context.Visible
                && board.Width == boardWidth && bench.PointToScreen(Point.Empty).X == benchLeft,
                "selecting Active and then the empty Bench slot keeps the board and moves panel stable");
        }
        var combee = hand.Items.Cast<CardRow>().First(row => row.Card?.Name == "Combee");
        var trainer = hand.Items.Cast<CardRow>().First(row => row.Card?.Name == "Serena's Choice");
        Require(combee.Label.Contains("Actions"), "an offered hand action is marked on its source");
        hand.SelectedItem = trainer;
        var oldMove = Program.Children<Button>(context).Single();
        Require(oldMove.Text == "Play Serena's Choice", "the Trainer selection shows its own move");
        hand.SelectedItem = combee;
        Require(oldMove.IsDisposed, "changing cards removes the previous card's command");
        var target = board.Rows.Single(row => row.IsNextBench);
        Require(board.IsHighlightedTarget?.Invoke(target) == true, "selecting Combee highlights the next legal Bench slot");
        Require(form.FocusBattlefieldArea(Keys.F6) && Find<TextBox>(form, "CardInspector").Text.Contains("Combee"),
            "the inspection shortcut opens the selected hand card");
        Require(form.FocusBattlefieldArea(Keys.F6), "the inspector can close while the card stays selected");
        var benchMove = Program.Children<Button>(context).Single();
        Require(form.FocusBattlefieldArea(Keys.F4) && benchMove.Text == "Bench Combee" && benchMove.Focused,
            "the card actions shortcut focuses the named move for the current card");
        Require(form.FocusBattlefieldArea(Keys.F5) && full.Visible && ContainsRow(full, "End turn"),
            "the full action list can be opened on demand");
        Find<CheckBox>(form, "ShowLegalActions").Checked = false;
        Require(context.RectangleToScreen(context.ClientRectangle).Contains(benchMove.RectangleToScreen(benchMove.ClientRectangle)),
            "the move button fits inside the panel at the minimum window size");
        benchMove.PerformClick();
        WaitFor(() => ContainsRow(bench, "Bench 1: Combee"), "contextual Bench action");
        Require(form.FocusBattlefieldArea(Keys.F3), "the battlefield shortcut moves focus to the board");
        ClickSlot(active, 0);
        ClickSlot(bench, 0);
        Require(active.Selection == null && bench.Selection?.Card?.Name == "Combee",
            "selecting Active and then an occupied Bench slot picks the correct Pokémon");
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendWindowMessage(nint hwnd, uint message, nint wParam, nint lParam);

    private static void ClickSlot(BoardCardList slots, int index)
    {
        var bounds = slots.GetItemRectangle(index);
        int location = ((bounds.Top + 6) << 16) | (bounds.Left + 6);
        SendWindowMessage(slots.Handle, 0x0201, 1, location); // WM_LBUTTONDOWN with MK_LBUTTON
        SendWindowMessage(slots.Handle, 0x0202, 0, location); // WM_LBUTTONUP
    }

    private static void CheckSingleCardChoice(CardDatabase cards, Ruleset rules)
    {
        CardView Pokemon(string id, string name) => new(id, cards.All().First(card => card.Name == name).Key,
            "A", 0, [], [], [], []);
        var first = Pokemon("first", "Combee");
        var second = Pokemon("second", "Cutiefly");
        var candidates = new[] { new Candidate(CandidateIds.Pokemon(first.InstanceId)), new Candidate(CandidateIds.Pokemon(second.InstanceId)) };
        var choice = new PendingChoiceView("A", "promotion", ChoiceKind.Select, "Choose a new Active Pokemon",
            [first.InstanceId, second.InstanceId], 1, 1, candidates, new PlayerChoiceCardinality(1, 1));
        var view = Program.View("A", choice);
        var player = view.Player("A") with { Bench = [first, second] };
        view = view with { Players = new Dictionary<string, PlayerView> { ["A"] = player, ["B"] = view.Player("B") } };
        var decision = new LocalDecision(new DecisionToken(new SessionId(1), 1, view.ViewerId!), new DecisionRequest(DecisionKind.PendingChoice, view, []));
        var snapshot = new BattlefieldProjector(cards, rules.Board.BenchSize).Project(new SeatUpdate(view, [], 0, decision));
        using var form = new Form { ShowInTaskbar = false, Location = new Point(-32000, -32000), StartPosition = FormStartPosition.Manual };
        var panel = new DecisionPanel();
        var validate = DecisionPanelFixture.Bind(panel, snapshot.Decision!);
        form.Controls.Add(panel);
        form.Show();
        panel.ShowUpdate(snapshot, faulted: false);
        validate();
        var editor = Find<ChoiceEditor>(panel, "ChoiceEditor");
        var tray = Find<CardChoiceTray>(editor, "CardChoiceTray");
        var submit = Find<Button>(panel, "Submit");
        Require(!Program.Children<ChoiceAmount>(editor).Any() && Find<Button>(tray, candidates[0].Id).Text.Contains("Combee")
            && Find<Button>(tray, candidates[1].Id).Text.Contains("Cutiefly")
            && !submit.Enabled && !panel.PickCard("invalid"), "promotion starts with named candidates and no selected response");
        AnswerChoiceIntent? sent = null;
        panel.Submitted += (_, intent) => sent = intent as AnswerChoiceIntent;
        Require(panel.PickCard(second.InstanceId) && tray.IsSelected(second.InstanceId) && submit.Enabled && sent == null,
            "picking a Bench Pokémon selects the named option and waits for confirmation");
        submit.PerformClick();
        Require((sent == null ? null : PresentationAdapter.ToEngine(sent.Response).Selected)?.SequenceEqual([candidates[1]]) == true,
            "promotion submits the selected canonical candidate, with its original count");
    }

    private static void CheckHandChoiceTray(CardDatabase cards, Ruleset rules)
    {
        var pokemon = cards.All().First(card => card.Name == "Combee");
        CardView Card(string id) => new(id, pokemon.Key, "A", 0, [], [], [], []);
        CardView[] hand = [Card("first"), Card("second"), Card("third")];
        var candidates = hand.Select(card => new Candidate(CandidateIds.Card(card.InstanceId))).ToArray();
        var choice = new PendingChoiceView("A", "may", ChoiceKind.Select, "Choose two Pokémon to shuffle into your deck",
            hand.Select(card => card.InstanceId).ToArray(), 2, 2, candidates, new PlayerChoiceCardinality(2, 2));
        var view = Program.View("A", choice, hand);
        var request = new LocalDecision(new DecisionToken(new SessionId(1), 1, view.ViewerId!), new DecisionRequest(DecisionKind.PendingChoice, view, []));
        var snapshot = new BattlefieldProjector(cards, rules.Board.BenchSize).Project(new SeatUpdate(view, [], 0, request));
        using var form = new Form { ShowInTaskbar = false, Location = new Point(-32000, -32000), StartPosition = FormStartPosition.Manual };
        using var panel = new DecisionPanel(readChoiceDrag: data => data?.GetData("ChoiceCard", false) as string);
        var validate = DecisionPanelFixture.Bind(panel, snapshot.Decision!);
        form.Controls.Add(panel);
        form.Show();
        panel.ShowUpdate(snapshot, faulted: false);
        validate();
        var tray = Find<CardChoiceTray>(panel, "CardChoiceTray");
        var submit = Find<Button>(panel, "Submit");
        Require(snapshot.Decision!.Choice!.Candidates.All(candidate => candidate.ArtworkKey == pokemon.Key),
            "offered copies carry the viewer-visible artwork key");
        var drop = new DataObject();
        drop.SetData("ChoiceCard", false, hand[0].InstanceId);
        var target = Find<FlowLayoutPanel>(tray, "SelectedCards");
        var args = new DragEventArgs(drop, 0, 0, 0, DragDropEffects.Move, DragDropEffects.None);
        typeof(Control).GetMethod("OnDragDrop", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(target, [args]);
        Require(tray.IsSelected(hand[0].InstanceId) && !submit.Enabled, "the drop places the first copy in the tray");
        Find<Button>(tray, candidates[1].Id).PerformClick();
        Require(tray.IsSelected(hand[1].InstanceId) && submit.Enabled && !Find<Button>(tray, candidates[2].Id).Enabled,
            "a second copy fills the tray and disables extra picks");
        var selectedTile = Find<Button>(tray, $"Picked:{candidates[0].Id}");
        selectedTile.PerformClick();
        Require(!tray.IsSelected(hand[0].InstanceId) && tray.IsSelected(hand[1].InstanceId) && !submit.Enabled,
            "clicking a selected tile removes only that copy");
        Find<Button>(tray, candidates[2].Id).PerformClick();
        AnswerChoiceIntent? answer = null;
        panel.Submitted += (_, intent) => answer = intent as AnswerChoiceIntent;
        submit.PerformClick();
        Require((answer == null ? null : PresentationAdapter.ToEngine(answer.Response).Selected)?.SequenceEqual(candidates.Skip(1)) == true, "the submitted choice uses the two exact instance IDs");
    }

    private static void CheckStadiumAndTools(CardDatabase cards, Ruleset rules)
    {
        var pokemon = cards.All().First(card => card.Name == "Combee");
        var tool = cards.All().First(card => card.Name == "Giant Cape");
        var stadium = cards.All().First(card => card.Name == "Training Area");
        var active = new CardView("active", pokemon.Key, "A", 0, [], [tool.Key], [], []) { MaxHp = 50 };
        var view = Program.View("A", null, active: active) with { Stadium = new StadiumView("stadium", "B", stadium.Key, new Dictionary<string, int>()) };
        var snapshot = new BattlefieldProjector(cards, rules.Board.BenchSize).Project(new SeatUpdate(view, [], 0, null));
        using var form = new Form { ShowInTaskbar = false, Location = new Point(-32000, -32000), StartPosition = FormStartPosition.Manual };
        var mat = new BattlefieldMat();
        var board = new PlayerBoardControl("PlayerBoard", "Your", false, rules.Board.BenchSize);
        board.UseArtwork(null);
        mat.AddBoards(new Panel(), new Label { Text = "Your turn" }, board);
        form.Controls.Add(mat);
        form.Show();
        board.ShowBoard(snapshot.Player, _ => null);
        mat.ShowStadium(snapshot.Stadium);
        var stadiumButton = Find<Button>(mat, "BattlefieldStadium");
        Require(stadiumButton.Visible && stadiumButton.Text == "Stadium: Training Area" && stadiumButton.AccessibleDescription!.Contains("B"),
            "the shared Stadium is visible even when played by the opponent");
        string? selectedStadium = null;
        mat.StadiumSelected += card => selectedStadium = card.Name;
        stadiumButton.PerformClick();
        Require(selectedStadium == stadium.Name && board.Rows.Any(row => row.Label.Contains("Tools Giant Cape")),
            "the Stadium can be inspected and the attached Tool is named on its slot");
        board.ShowBoard(null, _ => null);
        mat.ShowStadium(null);
        Require(!stadiumButton.Visible && stadiumButton.Text.Length == 0 && !board.Rows.Any(),
            "clearing the match snapshot removes Stadium and Tool information");
    }

    private static void CheckNamedMoveRouting(CardDatabase cards, Ruleset rules)
    {
        CardView Card(string id, string name) => new(id, cards.All().First(card => card.Name == name).Key, "A", 0, [], [], [], []);
        var suicune = Card("active", "Suicune ex");
        var frogadier = Card("bench", "Frogadier");
        var greninja = Card("ability-source", "Greninja");
        var froakie = Card("basic", "Froakie");
        var may = Card("trainer", "May");
        var view = Program.View("A", null, [may, froakie], suicune);
        var player = view.Player("A") with { Bench = [frogadier, greninja], NextEnergy = EnergyType.Water };
        view = view with { Players = new Dictionary<string, PlayerView> { ["A"] = player, ["B"] = view.Player("B") } };
        var attack = new AttackAction("A", cards.Get(suicune.DefinitionKey).InPlayPokemon!.Attacks.Single().Id);
        var retreat = new RetreatAction("A", frogadier.InstanceId, ["Water"]);
        var attach = new AttachEnergyAction("A", suicune.InstanceId);
        var ability = new UseAbilityAction("A", greninja.InstanceId, cards.Get(greninja.DefinitionKey).InPlayPokemon!.Abilities.Single().Id);
        PlayerAction[] legal = [retreat, new PlayTrainerAction("A", may.InstanceId), attach, attack, new PlayBasicPokemonAction("A", froakie.InstanceId),
            new AttachEnergyAction("A", greninja.InstanceId), ability];
        var request = new LocalDecision(new DecisionToken(new SessionId(1), 1, view.ViewerId!), new DecisionRequest(DecisionKind.Action, view, legal));
        var match = new BattlefieldProjector(cards, rules.Board.BenchSize).Project(new SeatUpdate(view, [], 0, request));
        var decision = match.Decision!;
        var active = new CardRow("Active", match.Player.Active.Pokemon, IsSlot: true);
        var moves = MatchForm.CardActions(decision, active, ownBoard: true);
        Require(moves.Select(move => legal.Single(action => ActionIdentity.For(action) == move.Id)).SequenceEqual(new PlayerAction[] { retreat, attach, attack }),
            "Suicune's moves contain its attack and retreat plus its separate Energy attachment");
        var hand = match.Hand.Cards.Single(card => card.InstanceId == froakie.InstanceId);
        Require(MatchForm.CardActions(decision, new CardRow(hand.Name, hand), ownBoard: false).Single().Label == "Bench Froakie",
            "Froakie offers its own Bench move without May");
        var bench = new CardRow("Bench", match.Player.Bench[0].Pokemon, 1, IsSlot: true);
        Require(MatchForm.CardActions(decision, bench, ownBoard: true).Length == 0, "a retreat destination does not offer the Active's move");
        var abilitySource = new CardRow("Bench", match.Player.Bench[1].Pokemon, 2, IsSlot: true);
        Require(MatchForm.CardActions(decision, abilitySource, ownBoard: true).Any(move => move.Label.Contains("Water Shuriken")),
            "Greninja's ability remains available when Greninja is also an Energy target");

        using var form = new Form
        {
            ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-32000, -32000),
            ClientSize = new Size(300, 250),
        };
        var context = new ContextualActionPanel();
        form.Controls.Add(context);
        form.Show();
        var sent = new List<PlayerAction>();
        context.Submitted += (actual, intent) =>
        {
            Require(ReferenceEquals(actual, decision), "the named move carries the displayed decision");
            sent.Add(legal.Single(action => ActionIdentity.For(action) == intent.Id));
        };
        context.ShowActions(decision, moves);
        var buttons = Program.Children<Button>(context).ToArray();
        Require(buttons.Length == 3 && buttons.All(button => context.ClientRectangle.Contains(button.Bounds)),
            "attack, retreat, and Energy attachment have fully visible buttons");
        buttons.Single(button => button.Text.Contains("Crystal Waltz")).PerformClick();
        buttons.Single(button => button.Text.StartsWith("Attach Water")).PerformClick();
        buttons.Single(button => button.Text == "Retreat").PerformClick();
        Require(sent.Count == 2, "opening the retreat menu does not commit a move");
        Program.Children<Button>(context).Single(button => button.Text.StartsWith("Retreat to Frogadier")).PerformClick();
        Require(sent.SequenceEqual(new PlayerAction[] { attack, attach, retreat }), "each named button sends exactly its advertised action");
    }

    private static void CheckCardDrop(MatchForm form)
    {
        OpenBattlefield(form);
        var hand = Find<HandControl>(form, "Hand");
        var board = Find<PlayerBoardControl>(form, "PlayerBoard");
        var opponent = Find<PlayerBoardControl>(form, "OpponentBoard");
        string card = hand.Items.Cast<CardRow>().First(row => row.Card?.Name == "Combee").Card!.InstanceId;
        var drag = hand.BeginCardDrag?.Invoke(card) ?? throw new InvalidOperationException("Combee should be available to drag.");
        var active = board.Rows.Single(row => row.IsSlot && row.BenchNumber == null);
        var empty = board.Rows.Single(row => row.IsSlot && row.BenchNumber == 1);
        var later = board.Rows.Single(row => row.IsSlot && row.BenchNumber == 2);
        var opposingSlot = opponent.Rows.First(row => row.IsSlot);
        Require(!board.TryDrop(drag, active) && !board.TryDrop(drag, later) && !opponent.TryDrop(drag, opposingSlot),
            "a Basic can only be dropped on the next open slot on your own Bench");
        Require(board.TryDrop(drag, empty), "an offered Bench action can be submitted by dropping");
        var bench = Find<BoardCardList>(form, "PlayerBoardBench");
        WaitFor(() => ContainsRow(bench, "Bench 1: Combee") && Find<Button>(form, "Submit").Enabled, "Bench drop to reach the engine");
        var nextEmpty = board.Rows.Single(row => row.IsSlot && row.BenchNumber == 2);
        Require(!board.TryDrop(drag, nextEmpty), "a drag from the previous request cannot submit in the next request");
    }

    private static void CheckDirectBoardMoves(MatchForm form)
    {
        OpenBattlefield(form);
        var hand = Find<HandControl>(form, "Hand");
        var board = Find<PlayerBoardControl>(form, "PlayerBoard");
        var opponent = Find<PlayerBoardControl>(form, "OpponentBoard");
        var bench = Find<BoardCardList>(form, "PlayerBoardBench");
        var active = Find<BoardCardList>(form, "PlayerBoardActive");
        var token = Find<EnergyZoneToken>(form, "EnergyZoneToken");
        hand.SelectedItem = hand.Items.Cast<CardRow>().First(row => row.Card?.Name == "Combee");
        string selectedId = ((CardRow)hand.SelectedItem!).Card!.InstanceId;
        RenderSameFrame(form);
        Require(((CardRow?)hand.SelectedItem)?.Card?.InstanceId == selectedId
            && board.IsHighlightedTarget?.Invoke(bench.Items.Cast<CardRow>().First(row => row.IsNextBench)) == true,
            "rendering the same decision retains its selected source and Bench targeting");
        ClickSlot(bench, 0);
        WaitFor(() => ContainsRow(bench, "Bench 1: Combee") && Find<Button>(form, "EndTurn").Enabled,
            "clicking the highlighted Bench slot to place Combee");
        if (!token.Enabled)
        {
            Find<Button>(form, "EndTurn").PerformClick();
            WaitFor(() => token.Enabled, "a turn with a legal Energy attachment");
        }
        var energy = token.BeginDrag?.Invoke() ?? throw new InvalidOperationException("the legal Energy token must be draggable");
        var recipient = bench.Items.Cast<CardRow>().First(row => row.Card != null);
        var empty = bench.Items.Cast<CardRow>().First(row => row.IsNextBench);
        var foe = opponent.Rows.First(row => row.IsSlot);
        token.PerformClick();
        RenderSameFrame(form);
        Require(board.IsHighlightedTarget?.Invoke(recipient) == true && board.IsHighlightedTarget?.Invoke(empty) == false
            && opponent.IsHighlightedTarget?.Invoke(foe) == false, "the token highlights only offered recipients on your board");
        Require(!board.TryDrop(energy, empty) && !opponent.TryDrop(energy, foe), "Energy drops reject empty and opposing slots");
        Require(Find<Label>(form, "DecisionFeedback").Text.Length > 0, "a rejected drop explains why it was ignored");
        int before = recipient.Card!.AttachedEnergy.Length;
        Require(board.TryDrop(energy, recipient), "the Energy drop accepts the selected recipient");
        WaitFor(() => bench.Items.Cast<CardRow>().Any(row => row.Card?.InstanceId == recipient.Card.InstanceId
            && row.Card.AttachedEnergy.Length == before + 1) && Find<Button>(form, "EndTurn").Enabled,
            "the targeted Bench Pokémon to gain one Energy");
        Require(!board.TryDrop(energy, active.Items.Cast<CardRow>().First()), "a used Energy drag is stale after the attachment");
        Find<Button>(form, "EndTurn").PerformClick();
        WaitFor(() => token.Enabled, "Energy to become available again");
        int priorActive = active.Items.Cast<CardRow>().First().Card!.AttachedEnergy.Length;
        token.PerformClick();
        ClickSlot(active, 0);
        WaitFor(() => active.Items.Cast<CardRow>().FirstOrDefault()?.Card?.AttachedEnergy.Length == priorActive + 1,
            "selecting the Energy token and clicking Active to attach");
    }

    private static void RenderSameFrame(MatchForm form)
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        // Permit an actual rebuild of the already approved frame; do not forge a newer engine publication.
        var gate = (ViewPublicationGate)typeof(MatchForm).GetField("_publications", flags)!.GetValue(form)!;
        gate.Reset(default);
        typeof(MatchForm).GetMethod("Render", flags)!.Invoke(form, null);
    }

    private static void CheckOpeningAndTrainerDrops(CardDatabase cards)
    {
        var rules = Ruleset.LoadFromFile(Path.Combine("data", "rulesets", "pocket-v3.json"));
        var classic = Ruleset.LoadFromFile(Path.Combine("data", "rulesets", "pocket-v2.json"));
        rules.Deck.StartingHandSize = 16;
        rules.Hand!.MaxSize = 20;
        DeckCardEntry Entry(string name, string? set = null)
        {
            var card = cards.All().First(card => card.Name == name && (set == null || card.SetId == set));
            return new DeckCardEntry { Set = card.SetId, Name = name, Id = card.Id, Count = 2 };
        }
        var deck = new DeckList
        {
            DeckId = "drag-fixture", DisplayName = "Drag fixture", EnergyTypes = ["psychic"],
            Cards = [Entry("Wynaut"), Entry("Combee"), Entry("Poké Ball"), Entry("Professor's Research"),
                Entry("Giant Cape"), Entry("Cutiefly"), Entry("Ribombee"), Entry("Vespiquen"), Entry("Fragrant Forest"), Entry("Serena's Choice")],
        };
        // The first-turn rules apply to the actual opening player, so pick a seed that gives that seat to the human.
        long seed;
        for (seed = 0; seed < 200; seed++)
        {
            var probe = new RulesEngine(rules, cards, new EventBus(), new Rng(seed));
            probe.StartGame("drag-seed", [
                new PlayerSetup("Player 1", deck.EnergyTypes, deck.Resolve(cards)),
                new PlayerSetup("Player 2", deck.EnergyTypes, deck.Resolve(cards))
            ], seed);
            var opening = probe.ViewFor("Player 1");
            if (opening.TurnOrder[0] != "Player 1") continue;
            var firstHand = opening.Player("Player 1").Hand;
            if (!new[] { "Wynaut", "Combee", "Poké Ball", "Giant Cape", "Professor's Research" }.All(name =>
                firstHand.Any(card => cards.Get(card.DefinitionKey).Name == name))) continue;
            var foeBasic = probe.ViewFor("Player 2").Player("Player 2").Hand.First(card =>
                cards.Get(card.DefinitionKey).Pokemon?.Stage == PokemonStage.Basic);
            string firstBasic = firstHand.First(card => cards.Get(card.DefinitionKey).Name == "Wynaut").InstanceId;
            probe.PerformAction(new SetupPlacementAction("Player 1", firstBasic, []));
            probe.PerformAction(new SetupPlacementAction("Player 2", foeBasic.InstanceId, []));
            if (probe.GenerateLegalActions("Player 1").OfType<PlayTrainerAction>().Any(action =>
                cards.Get(probe.ViewFor("Player 1").Player("Player 1").Find(action.HandCardInstanceId)!.DefinitionKey).Name == "Poké Ball"))
                break;
        }
        Require(seed < 200, "a first-turn fixture offers all three Trainer kinds and Wynaut");
        var controller = new MatchController(cards, rules, () => seed, previousRuleset: classic);
        RunWindow(cards, rules, [deck], form =>
        {
            var hand = Find<HandControl>(form, "Hand");
            var board = Find<PlayerBoardControl>(form, "PlayerBoard");
            var active = Find<BoardCardList>(form, "PlayerBoardActive");
            var bench = Find<BoardCardList>(form, "PlayerBoardBench");
            var submit = Find<Button>(form, "Submit");
            BattlefieldDrag Drag(string name)
            {
                string id = hand.Items.Cast<CardRow>().First(row => row.Card?.Name == name).Card!.InstanceId;
                return hand.BeginCardDrag?.Invoke(id) ?? throw new InvalidOperationException($"Expected to drag {name}.");
            }
            Find<Button>(form, "NewMatch").PerformClick();
            WaitFor(() => controller.Presentation?.Decision?.Opening != null && !controller.Busy, "opening drag fixture");
            var wynaut = Drag("Wynaut");
            Require(board.TryDrop(wynaut, active.Items.Cast<CardRow>().Single()), "Wynaut drops into the opening Active slot");
            Require(board.TryDrop(Drag("Combee"), board.Rows.First(row => row.IsNextBench)), "Combee drops onto the opening Bench");
            Require(!board.TryDrop(wynaut, board.Rows.First(row => row.IsNextBench)), "one instance cannot occupy two opening slots");
            Require(controller.Presentation?.Turn.Status == MatchStatusView.Setup && active.Selection == null
                && ContainsRow(active, "Wynaut") && ContainsRow(bench, "Combee"), "the opening draft previews both drops without submitting");
            submit.PerformClick();
            WaitFor(() => !controller.Busy && controller.Presentation?.Decision is { Opening: null, Choice: null }, "turn one");
            Require(controller.Presentation!.Turn.Number == 1 && controller.Presentation.Player.EnergyZone.Next == null
                && controller.Presentation.Decision!.Actions.Any(action => action.Label == "Attack with Stompy Jammer"),
                "Wynaut can attack on turn one without generated Energy");
            var cape = Drag("Giant Cape");
            var combee = bench.Items.Cast<CardRow>().First(row => row.Card != null);
            Require(board.TryDrop(cape, combee), "Giant Cape drops directly onto Combee");
            WaitFor(() => !controller.Busy && bench.Items.Cast<CardRow>().Any(row => row.Card?.AttachedTools.Contains("Giant Cape") == true), "the dropped Tool to attach");
            Require(controller.Presentation!.Player.Active.Pokemon!.AttachedTools.IsEmpty, "the Tool attached to the chosen Bench target");
            Require(!board.TryDrop(cape, bench.Items.Cast<CardRow>().First(row => row.Card != null)), "a stale Tool drop cannot repeat the attachment");
            var ball = Drag("Poké Ball");
            var trainerZone = Find<Label>(form, "TrainerDropZone");
            Require(trainerZone.Visible && trainerZone.AllowDrop, "the live match shows a Trainer drop target");
            WaitForTask(form.PlayTrainerDropAsync(ball), "the Item drop");
            Require(!controller.Presentation.Hand.Cards.Any(card => card.InstanceId == ball.CardId), "the Trainer zone plays the selected Item");
            var research = Drag("Professor's Research");
            WaitForTask(form.PlayTrainerDropAsync(research), "the Supporter drop");
            Require(!controller.Presentation!.Hand.Cards.Any(card => card.InstanceId == research.CardId),
                "the Trainer zone plays the selected Supporter");
            Require(!controller.Presentation.Decision!.Actions.Any(action => action.Label == "Play Professor's Research"),
                "a second Supporter is unavailable on the same turn");
            ClickSlot(active, 0);
            var context = Find<ContextualActionPanel>(form, "ContextActions");
            Program.Children<Button>(context).Single(button => button.Text.StartsWith("Attack with Stompy Jammer")).PerformClick();
            WaitFor(() => !controller.Busy && controller.Update?.Events.Any(e => e.Data is AttackDeclared { AttackId: "stompy-jammer" }) == true
                || !controller.Busy && ContainsRow(Find<ListBox>(form, "History"), "Stompy Jammer"), "Wynaut to resolve Stompy Jammer");
        }, controller: controller);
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
            Require(form.FocusBattlefieldArea(Keys.F5), "the full action list opens before choosing a Trainer");
            actions.ClearSelected();
            WaitFor(() => controller.Interaction.State != InteractionState.Validating, "explicitly cleared action draft to settle");
            Require(controller.Interaction.Draft == null && !submit.Enabled, "clearing the offered-action selection leaves an empty draft");
            RenderSameFrame(form);
            controller.Interaction.SuspendValidation();
            RenderSameFrame(form);
            WaitFor(() => controller.Interaction.State != InteractionState.Validating, "empty action draft render to settle");
            Require(controller.Interaction.DraftState == DraftLifecycle.Edited && controller.Interaction.Draft == null && actions.SelectedIndex == -1 && !submit.Enabled,
                "INT-8 rendering must not initialize an explicitly cleared draft from a default widget selection");
            controller.Interaction.Cancel();
            RenderSameFrame(form);
            Require(controller.Interaction.IsDraftCancelled && controller.Interaction.Draft == null && actions.SelectedIndex == -1 && !submit.Enabled,
                "action-list rendering cannot reselect and bootstrap an offer after cancellation");
            Select(actions, "Play Serena's Choice");
            var allMoves = Find<CheckBox>(form, "ShowLegalActions");
            submit.PerformClick();
            WaitFor(() => form.Controls.Find("ChoiceEditor", true).Length == 1 && !controller.Busy, "Serena's Choice");

            var request = controller.Update!.Decision!;
            var choice = controller.Update.View.PendingChoice!;
            var editor = Find<ChoiceEditor>(form, "ChoiceEditor");
            var options = Find<ListBox>(editor, "ChoiceOptions");
            var instruction = Find<Label>(editor, "ChoiceInstruction");
            Require(editor.Visible && !allMoves.Visible && !submit.Enabled && instruction.Text.Contains("Choose one option."),
                "the required choice opens automatically and an incomplete answer gets guidance");
            options.SelectedIndex = 0;
            Require(submit.Enabled && editor.ReadResponse()?.ContextId == choice.ContextId, "a complete answer can be sent");

            if (stale)
            {
                // The host advances while the window still has the old decision.
                var accepted = session!.SubmitDecisionAsync(request.Token with { ViewerId = viewer }, new SubmitChoiceAction(viewer, PresentationAdapter.ToEngine(editor.ReadResponse()!)));
                WaitForTask(accepted, "the host to consume the old choice");
                Require(accepted.Result == null, "the competing response is accepted by the host");
                options.SelectedIndex = 1; // A pure validation query detects staleness before another submit.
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
            Require(feedback.Visible && feedback.Text.Contains("Response refused.")
                && controller.LastOutcome?.Validation is { Status: ResponseStatus.Illegal, Code: "response.selection" },
                "the editor renders the engine's typed refusal rather than parsing diagnostic prose");
            Require(Find<Label>(editor, "ChoiceValidation").Visible && Find<Label>(editor, "ChoiceValidation").Text.StartsWith("Invalid answer:"),
                "the live session refusal identifies the affected choice field");
            controller.Interaction.Cancel();
            Require(controller.Interaction.Draft == null && Find<Label>(editor, "ChoiceValidation").Text.Length == 0
                && Find<Label>(editor, "ChoiceValidation").AccessibleDescription?.Length == 0,
                "a retained host refusal cannot restore field feedback after model cancellation");
            for (int repeat = 0; repeat < 2; repeat++) RenderSameFrame(form);
            controller.Interaction.SuspendValidation();
            RenderSameFrame(form);
            WaitFor(() => controller.Interaction.State != InteractionState.Validating, "cancelled decision re-render to settle");
            Require(controller.Interaction.IsDraftCancelled && controller.Interaction.Draft == null && options.SelectedIndex == -1 && !submit.Enabled,
                "INT-7 cancellation remains final across a same-token re-render; rendering must not restore the cancelled draft or re-enable submission");
            var panel = Find<DecisionPanel>(form, "Decisions");
            Require(panel.HandleChoiceShortcut(Keys.Control | Keys.Back), "the reset shortcut reaches the active choice");
            Require(controller.DecisionRefusal == null && feedback.Visible && !submit.Enabled
                && controller.Interaction.Validation?.Status == ResponseStatus.Incomplete, "editing clears the refusal and restores engine incomplete-input guidance");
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
            var accepted = session!.SubmitDecisionAsync(request.Token with { ViewerId = viewer },
                new SetupPlacementAction(viewer, request.Opening!.Candidates[0].InstanceId, []));
            WaitForTask(accepted, "the host to consume the first opening");
            Require(accepted.Result == null, "the competing opening is accepted by the host");
            submit.PerformClick();
            WaitFor(() => ready.Visible && ready.Enabled, "stale opening to return to handoff");
            Require(controller.NextViewer == "Player 2" && Find<ListBox>(form, "Hand").Items.Count == 0 && feedback.Text.Length == 0
                && Find<Label>(form, "MatchMessage").Text.Length == 0 && !submit.Enabled,
                "handoff clears the former seat's hand, request, and messages");
            foreach (string name in new[] { "OpeningActiveValidation", "OpeningBenchValidation" })
                Require(Find<Label>(form, name).Text.Length == 0 && Find<Label>(form, name).AccessibleDescription?.Length == 0,
                    "live stale handoff clears field feedback and accessibility text");
            ready.PerformClick();
            WaitFor(() => submit.Enabled && controller.Update?.View.ViewerId == "Player 2", "second seat to reveal its decision");
            Require(!feedback.Visible, "the second seat does not see the first seat's refusal");
        }, controller: controller);
    }

    private static void RunWindow(CardDatabase cards, Ruleset rules, DeckList[] decks, Action<MatchForm> workflow,
        Func<string?>? pickMatchFile = null, Func<bool>? confirmReplacement = null, MatchController? controller = null,
        Func<long, string?>? pickSaveFile = null, Func<bool>? confirmEndTurn = null, ICardArtwork? artwork = null,
        Func<bool>? readSystemReduceMotion = null, Func<Task>? closeMatch = null, Action<Exception, string>? reportError = null)
    {
        using var form = new MatchForm(new ContentCatalog(cards, rules, decks), () => WorkflowSeed, pickMatchFile, confirmReplacement, controller, pickSaveFile,
            confirmEndTurn ?? (() => true), artwork, readSystemReduceMotion, closeMatch, reportError)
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
        var current = Ruleset.LoadFromFile(Path.Combine("data", "rulesets", "pocket-v3.json"));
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
        var controller = new MatchController(cards, current, () => WorkflowSeed, session =>
        {
            if (!failPreparation) return session.AdvanceAsync();
            rejectedSession = session;
            return Task.FromException<SessionProgress>(new InvalidOperationException("Injected restore preparation fault"));
        }, previousRuleset: rules);
        try
        {
            RunWindow(cards, current, decks, form =>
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
                Require(OpenReplayAndClose(openReplay), "the current client opens a replay under the original v2 rules");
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
                WaitForTask(controller.DrainRetiredSessionsAsync(), "rejected candidate cleanup");
                VerifyDisposed(rejectedSession!);
                failPreparation = false;
                resume.PerformClick();
                WaitFor(() => submit.Enabled && board.Text.Contains(savedPlayer), "the v2 save to restore to opening placement");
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
        var active = Find<BoardCardList>(form, "PlayerBoardActive");
        var bench = Find<BoardCardList>(form, "PlayerBoardBench");
        Find<Button>(form, "NewMatch").PerformClick();
        WaitFor(() => submit.Enabled && submit.Text.Contains("placement", StringComparison.Ordinal), "opening placement");
        submit.PerformClick();
        WaitFor(() => submit.Enabled && actions.Items.Count > 0, "first action");
        Require(ContainsRow(active, "Active: Cutiefly"), "the opening Active appears in its own zone");
        if (!SystemInformation.HighContrast)
        {
            var mat = Program.Children<BattlefieldMat>(form).Single();
            using var rendered = new Bitmap(mat.Width, mat.Height);
            mat.DrawToBitmap(rendered, mat.ClientRectangle);
            int x = mat.Width / 2;
            var turn = Find<Label>(form, "MatchTurn");
            Require(rendered.GetPixel(x, 3).ToArgb() == Color.FromArgb(44, 75, 101).ToArgb()
                && rendered.GetPixel(x, mat.Height - 4).ToArgb() == Color.FromArgb(35, 86, 79).ToArgb()
                && turn.Parent == mat && turn.Top < mat.Height / 2 && turn.Bottom > mat.Height / 2,
                "the turn indicator sits between the two sides of the mat");
        }
        Require(form.FocusBattlefieldArea(Keys.F5), "the full action list opens on demand");
        Select(actions, "Bench Combee");
        submit.PerformClick();
        WaitFor(() => submit.Enabled && ContainsRow(bench, "Bench 1: Combee"), "Combee to appear on the Bench");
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
        Require(inspector.Text.Length == 0 && !Find<ContextualActionPanel>(form, "ContextActions").HasActions,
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
            if (timeout.Elapsed >= _workflowTimeout)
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
