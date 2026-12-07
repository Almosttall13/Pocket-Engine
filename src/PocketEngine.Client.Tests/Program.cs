using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Events;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.Client.Tests;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        Control.CheckForIllegalCrossThreadCalls = true;
        if (args.FirstOrDefault() is "--battlefield-profile" or "--machine-info" or "--gdi-inspection-checks" or "--bounded-close-checks" or "--close-spike-child" or "--shutdown-acceptance" or "--shutdown-child") Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        if (args.Length == 2 && args[0] == "--machine-info") return ReferenceMachineInfo.Write(args[1]);
        if (args.SequenceEqual(new[] { "--shutdown-acceptance" })) return ShutdownAcceptanceChecks.Run(nativeCpu: false);
        if (args.SequenceEqual(new[] { "--shutdown-acceptance", "--native-cpu" })) return ShutdownAcceptanceChecks.Run(nativeCpu: true);
        if (args.Length == 3 && args[0] == "--shutdown-child")
        {
            using var shutdownContext = new WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(shutdownContext);
            return ShutdownAcceptanceChecks.Child(args[1], args[2]);
        }
        if (args.SequenceEqual(new[] { "--interim-close-checks" })) return CloseLatencySpike.RunParent(production: true);
        if (args.SequenceEqual(new[] { "--bounded-close-checks" })) return CloseLatencySpike.RunParent(bounded: true);
        if (args.SequenceEqual(new[] { "--bounded-close-checks", "--native-cpu" })) return CloseLatencySpike.RunParent(bounded: true, nativeCpu: true);
        if (args.SequenceEqual(new[] { "--close-latency-spike" })) return CloseLatencySpike.RunParent();
        if (args.Length == 3 && args[0] == "--close-spike-child")
        {
            using var uiContext = new WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(uiContext);
            return CloseLatencySpike.RunChild(args[1], args[2]);
        }
        if (args.SequenceEqual(new[] { "--mcts-workflow-report" }))
        {
            using var profile = new BattlefieldProfile(SeatController.Mcts, shortWorkflow: true);
            MatchWindowChecks.Run(CardDatabase.FromDirectory(Path.Combine("data", "cards")), profile);
            profile.Completed = true;
            return 0;
        }
        if (args.FirstOrDefault() == "--battlefield-profile")
        {
            if (args.Length > 2 || (args.Length == 2 && !Enum.GetNames<SeatController>().Contains(args[1], StringComparer.OrdinalIgnoreCase)))
            {
                Console.Error.WriteLine("Usage: --battlefield-profile [Human|Heuristic|Mcts]");
                return 2;
            }
            using var profile = new BattlefieldProfile(args.Length == 2 ? Enum.Parse<SeatController>(args[1], true) : null);
            MatchWindowChecks.Run(CardDatabase.FromDirectory(Path.Combine("data", "cards")), profile);
            profile.Completed = true;
            return 0;
        }
        var cards = CardDatabase.FromDirectory(Path.Combine("data", "cards"));
        if (args.SequenceEqual(new[] { "--gdi-inspection-checks" }))
        {
            try { MatchWindowChecks.Run(cards, gdiInspectionOnly: true); return 0; }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
        if (args.SequenceEqual(new[] { "--image-memory-checks" }))
        {
            try { MatchWindowChecks.Run(cards, imageMemoryOnly: true); return 0; }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
        if (args.SequenceEqual(new[] { "--quick-fixes" }))
        {
            try { MatchWindowChecks.Run(cards, quickFixesOnly: true); return 0; }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
        var definitions = cards.All().Where(card => card.Pokemon?.Attacks.Count > 0).Take(3).ToArray();
        foreach (var kind in Enum.GetValues<ChoiceKind>())
        {
            CheckChoice(kind, cards, definitions);
            Console.WriteLine($"ok - desktop {kind} choice produces an engine-accepted response");
        }
        CheckOptionalChoices(cards);
        CheckUnsupportedChoice();
        Console.WriteLine("ok - desktop choice guidance shows explicit ways to skip and counts optional allocations");
        CheckPresentation(cards, definitions[0]);
        Console.WriteLine("ok - desktop presentation uses the viewer's snapshot and projected history");
        try
        {
            MatchWindowChecks.Run(cards);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static void CheckChoice(ChoiceKind kind, CardDatabase cards, CardDefinition[] definitions)
    {
        string attackId = definitions[0].Pokemon!.Attacks[0].Id;
        var (choice, pending) = ChoiceFixtures.Create(kind, definitions);
        var projector = new BattlefieldProjector(cards, 3);
        var presentation = projector.ProjectChoice(View("A", choice))!;
        if (kind == ChoiceKind.Mode)
            Require(presentation.Options.Select(option => option.Label).SequenceEqual(choice.OptionLabels!), "mode choices show the card's option text");
        using var editor = new ChoiceEditor(presentation);
        switch (kind)
        {
            case ChoiceKind.Select:
                var tray = Children<CardChoiceTray>(editor).Single();
                var picks = choice.Candidates!.Select(candidate => (Button)tray.Controls.Find(candidate.Id, true).Single()).ToArray();
                Require(!EngineCanSubmit(editor, pending), "required selection must begin incomplete");
                picks[1].PerformClick();
                Require(!EngineCanSubmit(editor, pending) && ChoiceProgress(editor).Contains("Choose 1 more."), "guidance shows the shortfall");
                picks[2].PerformClick();
                picks[0].PerformClick();
                Require(Answer(editor).Selected!.Count == 2, "a full tray does not accept an extra card");
                break;
            case ChoiceKind.Distribute:
                var amounts = Children<ChoiceAmount>(editor).ToArray();
                AddUnit(amounts[0]);
                AddUnit(amounts[1]);
                Require(!EngineCanSubmit(editor, pending) && ChoiceProgress(editor).Contains("1 still required."), "an incomplete exact allocation cannot be submitted");
                AddUnit(amounts[0]);
                AddUnit(amounts[1]);
                Require(!EngineCanSubmit(editor, pending) && ChoiceProgress(editor).Contains("Remove 1"), "an over-allocation cannot be submitted");
                RemoveUnit(amounts[0]);
                break;
            case ChoiceKind.Instance:
                var checks = Children<CheckedListBox>(editor).Single();
                checks.SetItemChecked(0, true);
                Require(!EngineCanSubmit(editor, pending) && ChoiceProgress(editor).Contains("Choose 1 more."), "one checked item is incomplete");
                checks.SetItemChecked(2, true);
                break;
            case ChoiceKind.Order:
                Children<ListBox>(editor).Single().SelectedIndex = 1;
                Children<Button>(editor).Single(button => button.Text == "Move up").PerformClick();
                break;
            default:
                Children<ListBox>(editor).Single().SelectedIndex = kind == ChoiceKind.Attack ? 0 : 1;
                break;
        }

        var response = ChoiceResolver.Validate(pending, Answer(editor));
        bool expected = kind switch
        {
            ChoiceKind.Select => response.GetInstanceIds().SequenceEqual(["c2", "c3"]),
            ChoiceKind.Distribute => response.Allocations!.SequenceEqual([
                new Candidate(CandidateIds.Pokemon("c1"), 1), new Candidate(CandidateIds.Pokemon("c2"), 2)]),
            ChoiceKind.Instance => response.GetInstanceIds().SequenceEqual(["c1", "c3"]),
            ChoiceKind.Order => response.GetInstanceIds().SequenceEqual(["c2", "c1", "c3"]),
            ChoiceKind.Confirm => response.GetInstanceIds().SequenceEqual(["no"]),
            ChoiceKind.EnergyType => response.EnergyType == "water",
            ChoiceKind.Attack => response.GetInstanceIds().SequenceEqual([attackId]),
            ChoiceKind.Mode => response.GetInstanceIds().SequenceEqual(["heal"]),
            _ => false,
        };
        Require(expected, $"wrong {kind} response");
        Require(projector.ProjectChoice(View("B", choice)) == null, "the other seat must not get a choice editor");
    }

    private static void CheckUnsupportedChoice()
    {
        var valid = new ChoicePresentation("context", ChoiceKindView.Confirm, "Question", 1, 1,
            [new("yes", "Yes", null)], [], null);
        foreach (var invalid in new[] { valid with { Kind = (ChoiceKindView)999 }, valid with { MinCount = -1 },
            valid with { MaxCount = 0 }, valid with { ContextId = "" }, valid with { Options = default },
            valid with { Options = [new("yes", "Yes", null), new("yes", "Duplicate", null)] },
            valid with { Options = [null!] }, valid with { Candidates = [null!] },
            valid with { Allocation = new AllocationView(-1) } })
        {
            using var editor = new ChoiceEditor(invalid);
            Require(editor.ReadResponse() == null && editor.Controls.OfType<Label>().Any(), "unsupported request shows guidance and supplies no answer");
        }
        Console.WriteLine("ok - " + QuickFixCatalog.Unsupported);
    }

    private static void CheckOptionalChoices(CardDatabase cards)
    {
        var projector = new BattlefieldProjector(cards, 3);
        var single = new PendingChoiceView("A", "optional", ChoiceKind.Instance, null, ["c1"], 0, 1);
        using var singleEditor = new ChoiceEditor(projector.ProjectChoice(View("A", single))!);
        Require(singleEditor.ReadResponse() == null, "an optional single selection waits for an explicit answer");
        var options = Children<ListBox>(singleEditor).Single();
        Require(options.Items[0]!.ToString() == "Choose none", "an optional single selection offers Choose none");
        options.SelectedIndex = 0;
        Require(Answer(singleEditor).GetInstanceIds().Count == 0, "Choose none submits an empty selection");

        var multi = single with { Options = ["c1", "c2"], MaxCount = 2 };
        using var multiEditor = new ChoiceEditor(projector.ProjectChoice(View("A", multi))!);
        Require(Answer(multiEditor).GetInstanceIds().Count == 0 && ChoiceProgress(multiEditor).Contains("Submit to skip"),
            "an optional multi-selection explains the empty answer");

        var empty = single with { Kind = ChoiceKind.Select, Options = [], MaxCount = 0 };
        using var emptyEditor = new ChoiceEditor(projector.ProjectChoice(View("A", empty))!);
        Require(Answer(emptyEditor).Selected?.Count == 0 && ChoiceProgress(emptyEditor).Contains("Submit to skip"),
            "the view may omit candidates for an empty canonical selection");

        var candidate = new Candidate(CandidateIds.Pokemon("c1"));
        var allocation = single with
        {
            Kind = ChoiceKind.Distribute, Candidates = [candidate], Cardinality = new DistributeCardinality(3, 2, Exact: false),
        };
        using var allocationEditor = new ChoiceEditor(projector.ProjectChoice(View("A", allocation))!);
        Require(Answer(allocationEditor).Allocations?.Count == 0 && ChoiceProgress(allocationEditor).Contains("Submit to skip"),
            "an up-to allocation permits skipping");
        var amount = Children<ChoiceAmount>(allocationEditor).Single();
        Require(amount.Maximum == 2 && Children<Label>(allocationEditor).Any(label => label.Text.Contains("(up to 2)")),
            "the editor shows the engine-supplied per-target cap");
        AddUnit(amount);
        AddUnit(amount);
        AddUnit(amount);
        Require(amount.Value == 2 && !Children<TextBox>(amount).Any(), "the plus button stops at the target limit");
        RemoveUnit(amount);
        Require(Answer(allocationEditor).Allocations!.SequenceEqual([candidate]) && ChoiceProgress(allocationEditor).Contains("1 of 3"),
            "a partial optional allocation is ready to submit");

        var fireFirst = new Candidate(CandidateIds.EnergyAssign("c1", "fire"));
        var fireSecond = new Candidate(CandidateIds.EnergyAssign("c2", "fire"));
        var waterSecond = new Candidate(CandidateIds.EnergyAssign("c2", "water"));
        var distinct = allocation with
        {
            Candidates = [fireFirst, fireSecond, waterSecond],
            Cardinality = new DistributeCardinality(2, 1, DistinctTypes: true),
        };
        using var distinctEditor = new ChoiceEditor(projector.ProjectChoice(View("A", distinct))!);
        var targets = Children<ChoiceAmount>(distinctEditor).ToArray();
        Require(targets[0].AccessibleName!.Contains("Fire Energy to"), "assignment labels show the Energy type");
        AddUnit(targets[0]);
        AddUnit(targets[1]);
        Require(!EngineCanSubmit(distinctEditor, Pending(distinct)),
            "a complete allocation still shows duplicate-type feedback");
        RemoveUnit(targets[1]);
        AddUnit(targets[2]);
        Require(Answer(distinctEditor).Allocations!.SequenceEqual([fireFirst, waterSecond]), "the corrected allocation preserves candidate IDs");
        distinctEditor.ClearDraft();
        Require(!EngineCanSubmit(distinctEditor, Pending(distinct)) && targets.All(target => target.Value == 0), "reset clears each allocation");
    }

    private static void AddUnit(ChoiceAmount amount) => ((Button)amount.Controls["AddUnit"]!).PerformClick();
    private static void RemoveUnit(ChoiceAmount amount) => ((Button)amount.Controls["RemoveUnit"]!).PerformClick();
    private static string ChoiceProgress(ChoiceEditor editor) => editor.Controls.Find("ChoiceProgress", true).Single().Text;

    private static void CheckPresentation(CardDatabase cards, CardDefinition definition)
    {
        var drawn = new CardView("drawn-card", definition.Key, "A", 0, [], [], [], []);
        var active = new CardView("active-card", definition.Key, "A", 20, [EnergyType.Grass], [], [StatusCondition.Poisoned], [])
        {
            MaxHp = 80,
        };
        var first = View("A", null, [drawn], active);
        var second = View("B", null, [], active);
        string before = JsonSerializer.Serialize(first, ActionJson.Options);
        var events = new EventBus();
        events.Emit(CardDrawn.Of("A", drawn.InstanceId));
        events.Emit(new DamageApplied("A", active.InstanceId, 20, null, DamageReason.Other));
        var firstHistory = new MatchHistory(cards);
        var secondHistory = new MatchHistory(cards);
        firstHistory.Add(new SeatUpdate(first, events.GetLogFor("A"), events.Count, null));
        secondHistory.Add(new SeatUpdate(second, events.GetLogFor("B"), events.Count, null));
        Require(firstHistory.Entries[0] == $"A drew {definition.Name}.", "the drawing seat sees its card");
        Require(secondHistory.Entries[0] == "A drew a card.", "the other seat sees only the draw");
        Require(firstHistory.Recent.Contains("20 damage", StringComparison.Ordinal), "damage drives the event cue");
        Require(firstHistory.Snapshot().Cue is { Kind: MatchCueKind.Damage, EventSequence: 1 },
            "the transient cue identifies the projected event and can be deduplicated");
        var restored = JsonSerializer.Deserialize<GameView>(before, ActionJson.Options)!;
        var projector = new BattlefieldProjector(cards, benchSize: 3);
        var initial = projector.Project(new SeatUpdate(first, [], 0, null), firstHistory.Snapshot());
        var reconstructed = projector.Project(new SeatUpdate(restored, [], 0, null));
        var other = projector.Project(new SeatUpdate(second, [], 0, null));
        var initialBoard = MatchRenderer.Board(initial.Player);
        var restoredBoard = MatchRenderer.Board(reconstructed.Player);
        Require(initialBoard.Select(row => row.Label).SequenceEqual(restoredBoard.Select(row => row.Label)),
            "the board is reconstructed from the view");
        Require(MatchRenderer.Hand(reconstructed.Hand).Single().Label == definition.Name && MatchRenderer.Hand(other.Hand).Length == 0,
            "only the viewer's hand is rendered");
        Require(MatchRenderer.Turn(initial, 42) == MatchRenderer.Turn(reconstructed, 42), "the turn display is reconstructed from the view");
        string initialDetails = initialBoard.First(row => row.Card?.InstanceId == active.InstanceId).Card!.Description;
        string restoredDetails = restoredBoard.First(row => row.Card?.InstanceId == active.InstanceId).Card!.Description;
        Require(restoredDetails == initialDetails && restoredDetails.Contains("HP 60/80", StringComparison.Ordinal)
            && restoredDetails.Contains("Poisoned", StringComparison.Ordinal), "card display is reconstructed from the view");
        Require(before == JsonSerializer.Serialize(first, ActionJson.Options), "presentation must not change the snapshot");
    }

    internal static GameView View(string viewer, PendingChoiceView? choice, IReadOnlyList<CardView>? hand = null, CardView? active = null) =>
        new("desktop-check", viewer, GameStatus.InProgress, TurnPhase.Action, 1, "A", null, null, ["A", "B"], null,
            new Dictionary<string, PlayerView>
            {
                ["A"] = new("A", [EnergyType.Grass], 0, active, [], hand ?? [], 1, 19, [], [], null, true, []),
                ["B"] = new("B", [EnergyType.Grass], 0, null, [], [], 0, 20, [], [], null, true, []),
            }, choice);

    internal static bool EngineCanSubmit(ChoiceEditor editor, PendingChoice pending) =>
        ChoiceResolver.DryRun(pending, editor.ReadResponse() is { } draft ? PresentationAdapter.ToEngine(draft) : null).Status == ValidationStatus.Ok;

    internal static PendingChoice Pending(PendingChoiceView choice) => new()
    {
        PlayerId = choice.PlayerId, ContextId = choice.ContextId,
        Kind = choice.Kind == ChoiceKind.EnergyType ? "energyType" : choice.Kind.ToString().ToLowerInvariant(),
        Options = choice.Options ?? [], Candidates = choice.Candidates ?? [], MinCount = choice.MinCount, MaxCount = choice.MaxCount, Cardinality = choice.Cardinality,
    };

    private static ChoiceResponse Answer(ChoiceEditor editor) =>
        PresentationAdapter.ToEngine(editor.ReadResponse() ?? throw new InvalidOperationException("The editor did not produce an answer."));

    internal static IEnumerable<T> Children<T>(Control root) where T : Control =>
        root.Controls.Cast<Control>().SelectMany(child => child is T match ? new[] { match } : Children<T>(child));

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
