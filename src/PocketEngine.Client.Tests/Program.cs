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
        Application.EnableVisualStyles();
        var cards = CardDatabase.FromDirectory(Path.Combine("data", "cards"));
        var definitions = cards.All().Where(card => card.Pokemon?.Attacks.Count > 0).Take(3).ToArray();
        foreach (var kind in Enum.GetValues<ChoiceKind>())
        {
            CheckChoice(kind, cards, definitions);
            Console.WriteLine($"ok - desktop {kind} choice produces an engine-accepted response");
        }
        CheckPresentation(cards, definitions[0]);
        Console.WriteLine("ok - desktop presentation uses the viewer's snapshot and projected history");
        return 0;
    }

    private static void CheckChoice(ChoiceKind kind, CardDatabase cards, CardDefinition[] definitions)
    {
        string attackId = definitions[0].Pokemon!.Attacks[0].Id;
        string[] options = kind switch
        {
            ChoiceKind.Select or ChoiceKind.Instance or ChoiceKind.Order => ["c1", "c2", "c3"],
            ChoiceKind.Distribute => ["c1", "c2"],
            ChoiceKind.Confirm => ["yes", "no"],
            ChoiceKind.EnergyType => ["fire", "water"],
            ChoiceKind.Attack => [attackId],
            _ => throw new InvalidOperationException($"Missing editor test for {kind}."),
        };
        Candidate[]? candidates = kind switch
        {
            ChoiceKind.Select => options.Select(id => new Candidate(CandidateIds.Card(id))).ToArray(),
            ChoiceKind.Distribute => options.Select(id => new Candidate(CandidateIds.Pokemon(id))).ToArray(),
            _ => null,
        };
        int count = kind switch
        {
            ChoiceKind.Select or ChoiceKind.Instance => 2,
            ChoiceKind.Order or ChoiceKind.Distribute => 0,
            _ => 1,
        };
        Cardinality? cardinality = kind switch
        {
            ChoiceKind.Select => new PlayerChoiceCardinality(2, 2),
            ChoiceKind.Distribute => new DistributeCardinality(3, 2),
            _ => null,
        };
        var choice = new PendingChoiceView("A", $"desktop-{kind}", kind, null, options, count, count, candidates, cardinality,
            definitions.Select((card, index) => (Id: $"c{index + 1}", card.Key)).ToDictionary(entry => entry.Id, entry => entry.Key));
        var pending = new PendingChoice
        {
            ContextId = choice.ContextId,
            PlayerId = choice.PlayerId,
            Kind = kind.Wire(),
            Options = options,
            MinCount = count,
            MaxCount = count,
            Candidates = candidates ?? [],
            Cardinality = cardinality,
        };
        using var editor = new ChoiceEditor(View("A", choice), choice, new MatchText(cards));
        switch (kind)
        {
            case ChoiceKind.Select:
                var picks = Children<NumericUpDown>(editor).ToArray();
                picks[1].Value = 1;
                picks[2].Value = 1;
                break;
            case ChoiceKind.Distribute:
                var amounts = Children<NumericUpDown>(editor).ToArray();
                amounts[0].Value = 1;
                amounts[1].Value = 1;
                Require(ChoiceResolver.Check(pending, Answer(editor)) != null, "engine must refuse an incomplete allocation");
                amounts[1].Value = 2;
                break;
            case ChoiceKind.Instance:
                var checks = Children<CheckedListBox>(editor).Single();
                checks.SetItemChecked(0, true);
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
        Require(before == JsonSerializer.Serialize(first, ActionJson.Options), "event presentation must not change the snapshot");
        var restored = JsonSerializer.Deserialize<GameView>(before, ActionJson.Options)!;
        var text = new MatchText(cards);
        string initialDetails = text.Describe(active.DefinitionKey, active);
        string restoredDetails = text.Describe(active.DefinitionKey, restored.Player("A").Active);
        Require(restoredDetails == initialDetails && restoredDetails.Contains("HP 60/80", StringComparison.Ordinal)
            && restoredDetails.Contains("Poisoned", StringComparison.Ordinal), "card display is reconstructed from the view");
    }

    private static GameView View(string viewer, PendingChoiceView? choice, IReadOnlyList<CardView>? hand = null, CardView? active = null) =>
        new("desktop-check", viewer, GameStatus.InProgress, TurnPhase.Action, 1, "A", null, null, ["A", "B"], null,
            new Dictionary<string, PlayerView>
            {
                ["A"] = new("A", [EnergyType.Grass], 0, active, [], hand ?? [], 1, 19, [], [], null, true, []),
                ["B"] = new("B", [EnergyType.Grass], 0, null, [], [], 0, 20, [], [], null, true, []),
            }, choice);

    private static ChoiceResponse Answer(ChoiceEditor editor) =>
        editor.ReadResponse() ?? throw new InvalidOperationException("The editor did not produce an answer.");

    private static IEnumerable<T> Children<T>(Control root) where T : Control =>
        root.Controls.Cast<Control>().SelectMany(child => child is T match ? new[] { match } : Children<T>(child));

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
