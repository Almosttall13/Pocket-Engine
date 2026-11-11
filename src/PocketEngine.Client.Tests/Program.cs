using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.App;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.Client.Tests;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        Control.CheckForIllegalCrossThreadCalls = true;
        Application.EnableVisualStyles();
        var cards = CardDatabase.FromDirectory(Path.Combine("data", "cards"));
        var definitions = cards.All().Where(card => card.Pokemon?.Attacks.Count > 0).Take(3).ToArray();
        foreach (var kind in Enum.GetValues<ChoiceKind>())
        {
            CheckChoice(kind, cards, definitions);
            Console.WriteLine($"ok - desktop {kind} choice produces an engine-accepted response");
        }
        CheckOptionalChoices(cards);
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
        using var editor = new ChoiceEditor(View("A", choice), choice, new MatchText(cards));
        switch (kind)
        {
            case ChoiceKind.Select:
                var picks = Children<NumericUpDown>(editor).ToArray();
                Require(editor.ReadResponse() == null, "required selection must begin incomplete");
                picks[1].Value = 1;
                Require(editor.ReadResponse() == null && ChoiceProgress(editor).Contains("Choose 1 more."), "guidance shows the shortfall");
                picks[2].Value = 1;
                picks[0].Value = 1;
                Require(editor.ReadResponse() == null && ChoiceProgress(editor).Contains("Remove 1."), "guidance shows an over-selection");
                picks[0].Value = 0;
                break;
            case ChoiceKind.Distribute:
                var amounts = Children<NumericUpDown>(editor).ToArray();
                amounts[0].Value = 1;
                amounts[1].Value = 1;
                Require(editor.ReadResponse() == null && ChoiceProgress(editor).Contains("1 still required."), "an incomplete exact allocation cannot be submitted");
                amounts[0].Value = 2;
                amounts[1].Value = 2;
                Require(editor.ReadResponse() == null && ChoiceProgress(editor).Contains("Remove 1"), "an over-allocation cannot be submitted");
                amounts[0].Value = 1;
                amounts[1].Value = 2;
                break;
            case ChoiceKind.Instance:
                var checks = Children<CheckedListBox>(editor).Single();
                checks.SetItemChecked(0, true);
                Require(editor.ReadResponse() == null && ChoiceProgress(editor).Contains("Choose 1 more."), "one checked item is incomplete");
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
            _ => false,
        };
        Require(expected, $"wrong {kind} response");
        using var otherSeat = new ChoiceEditor(View("B", choice), choice, new MatchText(cards));
        Require(otherSeat.ReadResponse() == null && !Children<ListBox>(otherSeat).Any() && !Children<NumericUpDown>(otherSeat).Any(),
            "the other seat must not get a choice editor");
    }

    private static void CheckOptionalChoices(CardDatabase cards)
    {
        var text = new MatchText(cards);
        var single = new PendingChoiceView("A", "optional", ChoiceKind.Instance, null, ["c1"], 0, 1);
        using var singleEditor = new ChoiceEditor(View("A", single), single, text);
        Require(singleEditor.ReadResponse() == null, "an optional single selection waits for an explicit answer");
        var options = Children<ListBox>(singleEditor).Single();
        Require(options.Items[0]!.ToString() == "Choose none", "an optional single selection offers Choose none");
        options.SelectedIndex = 0;
        Require(Answer(singleEditor).GetInstanceIds().Count == 0, "Choose none submits an empty selection");

        var multi = single with { Options = ["c1", "c2"], MaxCount = 2 };
        using var multiEditor = new ChoiceEditor(View("A", multi), multi, text);
        Require(Answer(multiEditor).GetInstanceIds().Count == 0 && ChoiceProgress(multiEditor).Contains("Submit to skip"),
            "an optional multi-selection explains the empty answer");

        var empty = single with { Kind = ChoiceKind.Select, Options = [], MaxCount = 0 };
        using var emptyEditor = new ChoiceEditor(View("A", empty), empty, text);
        Require(Answer(emptyEditor).Selected?.Count == 0 && ChoiceProgress(emptyEditor).Contains("Submit to skip"),
            "the view may omit candidates for an empty canonical selection");

        var candidate = new Candidate(CandidateIds.Pokemon("c1"));
        var allocation = single with
        {
            Kind = ChoiceKind.Distribute, Candidates = [candidate], Cardinality = new DistributeCardinality(3, 2, Exact: false),
        };
        using var allocationEditor = new ChoiceEditor(View("A", allocation), allocation, text);
        Require(Answer(allocationEditor).Allocations?.Count == 0 && ChoiceProgress(allocationEditor).Contains("Submit to skip"),
            "an up-to allocation permits skipping");
        var amount = Children<NumericUpDown>(allocationEditor).Single();
        Require(amount.Maximum == 2 && Children<Label>(allocationEditor).Any(label => label.Text.Contains("(up to 2)")),
            "the editor shows the engine-supplied per-target cap");
        var amountInput = Children<TextBox>(amount).Single();
        amountInput.Text = "4";
        Require(allocationEditor.ReadResponse() == null && ChoiceProgress(allocationEditor).Contains("within each target's limit"),
            "typed amounts outside the target limit are incomplete");
        amountInput.Text = "1";
        Require(Answer(allocationEditor).Allocations!.SequenceEqual([candidate]) && ChoiceProgress(allocationEditor).Contains("1 of 3"),
            "a partial optional allocation is ready to submit");
    }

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
        events.Emit(new DamageApplied("A", active.InstanceId, 20, null));
        var firstHistory = new MatchHistory(cards);
        var secondHistory = new MatchHistory(cards);
        firstHistory.Add(new SeatUpdate(first, events.GetLogFor("A"), events.Count, null));
        secondHistory.Add(new SeatUpdate(second, events.GetLogFor("B"), events.Count, null));
        Require(firstHistory.Entries[0] == $"A drew {definition.Name}.", "the drawing seat sees its card");
        Require(secondHistory.Entries[0] == "A drew a card.", "the other seat sees only the draw");
        Require(firstHistory.Recent.Contains("20 damage", StringComparison.Ordinal), "damage drives the event cue");
        var restored = JsonSerializer.Deserialize<GameView>(before, ActionJson.Options)!;
        var renderer = new MatchRenderer(new MatchText(cards), benchSize: 3);
        var initialBoard = renderer.Board(first, first.Player("A"));
        var restoredBoard = renderer.Board(restored, restored.Player("A"));
        Require(initialBoard.Select(row => row.Label).SequenceEqual(restoredBoard.Select(row => row.Label)),
            "the board is reconstructed from the view");
        Require(renderer.Hand(restored).Single().Label == definition.Name && renderer.Hand(second).Length == 0,
            "only the viewer's hand is rendered");
        Require(MatchRenderer.Turn(first, 42) == MatchRenderer.Turn(restored, 42), "the turn display is reconstructed from the view");
        string initialDetails = renderer.Inspect(initialBoard.First(row => row.Card?.InstanceId == active.InstanceId));
        string restoredDetails = renderer.Inspect(restoredBoard.First(row => row.Card?.InstanceId == active.InstanceId));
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

    private static ChoiceResponse Answer(ChoiceEditor editor) =>
        editor.ReadResponse() ?? throw new InvalidOperationException("The editor did not produce an answer.");

    internal static IEnumerable<T> Children<T>(Control root) where T : Control =>
        root.Controls.Cast<Control>().SelectMany(child => child is T match ? new[] { match } : Children<T>(child));

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
