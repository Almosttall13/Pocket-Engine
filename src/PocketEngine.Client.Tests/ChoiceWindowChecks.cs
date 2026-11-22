using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Engine;
using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.Client.Tests;

internal static partial class MatchWindowChecks
{
    private static void CheckChoiceRoutes(CardDatabase cards, Ruleset rules)
    {
        var definitions = cards.All().Where(card => card.Pokemon?.Attacks.Count > 0).Take(3).ToArray();
        var projector = new BattlefieldProjector(cards, rules.Board.BenchSize);
        var cases = Enum.GetValues<ChoiceKind>().Select(kind => (Kind: kind, Optional: false)).Append((ChoiceKind.Instance, true));
        foreach (var (kind, optional) in cases)
        {
            var (choice, pending) = ChoiceFixtures.Create(kind, definitions, optional);
            var response = kind switch
            {
                ChoiceKind.Select => ChoiceResponse.ForSelected(choice.ContextId, [choice.Candidates![1], choice.Candidates[2]]),
                ChoiceKind.Distribute => ChoiceResponse.ForAllocations(choice.ContextId,
                    [choice.Candidates![0], new Candidate(choice.Candidates[1].Id, 2)]),
                ChoiceKind.Instance => ChoiceResponse.ForInstances(choice.ContextId, optional ? [] : ["c1", "c3"]),
                ChoiceKind.Order => ChoiceResponse.ForInstances(choice.ContextId, ["c3", "c1", "c2"]),
                ChoiceKind.EnergyType => ChoiceResponse.ForEnergyType(choice.ContextId, "water"),
                ChoiceKind.Confirm => ChoiceResponse.ForInstance(choice.ContextId, "no"),
                ChoiceKind.Attack => ChoiceResponse.ForInstance(choice.ContextId, choice.Options![0]),
                ChoiceKind.Mode => ChoiceResponse.ForInstance(choice.ContextId, "heal"),
                _ => throw new InvalidOperationException($"Missing workflow fixture for {kind}."),
            };
            using var form = new Form
            {
                ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-32000, -32000),
                ClientSize = new Size(320, 400),
            };
            var panel = new DecisionPanel();
            form.Controls.Add(panel);
            form.Show();
            try
            {
                var submit = Find<Button>(form, "Submit");
                var view = Program.View(choice.PlayerId, choice);
                var decision = new LocalDecision(new DecisionToken(new SessionId(1), 42, view.ViewerId!), new DecisionRequest(DecisionKind.PendingChoice, view, []));
                var presentation = projector.Project(new SeatUpdate(view, [], 0, decision));
                panel.ShowUpdate(presentation, faulted: false);
                var editor = Find<ChoiceEditor>(form, "ChoiceEditor");
                if (optional)
                    Require(!submit.Enabled && Find<ListBox>(editor, "ChoiceOptions").Items[0]!.ToString() == "Choose none",
                        "an optional single choice offers an explicit empty answer");
                panel.Submitted += (request, intent) =>
                {
                    Require(ReferenceEquals(request, presentation.Decision) && request.ViewerId == choice.PlayerId
                        && request.RequestId == decision.Id && intent is AnswerChoiceIntent,
                        $"{kind} routes the submission to the waiting seat and request");
                    var accepted = ChoiceResolver.Validate(pending, PresentationAdapter.ToEngine(((AnswerChoiceIntent)intent).Response));
                    Require(ActionJson.Serialize(new SubmitChoiceAction(choice.PlayerId, accepted)) ==
                        ActionJson.Serialize(new SubmitChoiceAction(choice.PlayerId, ChoiceResolver.Validate(pending, response))),
                        $"{kind} submits the draft entered in the window");
                    var next = view with { PendingChoice = null };
                    var nextDecision = new LocalDecision(new DecisionToken(new SessionId(1), 43, next.ViewerId!), new DecisionRequest(DecisionKind.Action, next, [new EndTurnAction(choice.PlayerId)]));
                    panel.ShowUpdate(projector.Project(new SeatUpdate(next, [], 0, nextDecision)), faulted: false);
                };
                EnterChoice(editor, choice, response);
                string draft = System.Text.Json.JsonSerializer.Serialize(editor.ReadResponse());
                presentation = presentation with { Decision = presentation.Decision! with { } };
                panel.ShowUpdate(presentation, faulted: false);
                Require(ReferenceEquals(editor, Find<ChoiceEditor>(form, "ChoiceEditor"))
                    && draft == System.Text.Json.JsonSerializer.Serialize(editor.ReadResponse()),
                    "a copied decision with an equal token preserves the existing editor and draft");
                Require(submit.Enabled && submit.Text.Contains("answer"), $"{kind} enables Submit answer");
                submit.PerformClick();
                Require(editor.IsDisposed && submit.Enabled && ContainsRow(Find<ListBox>(form, "LegalActions"), "End turn"),
                    $"{kind} gives way to the next decision");
            }
            finally { form.Close(); }
            string label = optional ? $"optional {kind}" : kind.ToString();
            Console.WriteLine($"ok - decision panel {label} fixture routes an answer and shows the next decision");
        }
    }

    private static void EnterChoice(ChoiceEditor editor, PendingChoiceView choice, ChoiceResponse response)
    {
        var ids = choice.Options!.ToArray();
        if (editor.UsesCardTray)
        {
            foreach (var candidate in response.Selected!)
                Find<Button>(editor, candidate.Id).PerformClick();
            return;
        }
        if (choice.Kind == ChoiceKind.Select && choice.MaxCount == 1
            && choice.Candidates is { Count: > 0 } candidates && candidates.All(candidate => candidate.Count == 1))
        {
            var list = Find<ListBox>(editor, "ChoiceOptions");
            var pick = response.Selected!.SingleOrDefault();
            int offset = choice.MinCount == 0 ? 1 : 0;
            list.SelectedIndex = pick.Count == 0 ? 0 : candidates.ToList().FindIndex(candidate => candidate.Id == pick.Id) + offset;
            return;
        }
        if (choice.Kind is ChoiceKind.Select or ChoiceKind.Distribute)
        {
            var picks = choice.Kind == ChoiceKind.Distribute ? response.Allocations! : response.Selected!;
            var amounts = Program.Children<ChoiceAmount>(editor).ToArray();
            for (int i = 0; i < amounts.Length; i++)
                for (int count = picks.FirstOrDefault(pick => pick.Id == choice.Candidates![i].Id).Count; count > 0; count--)
                    Find<Button>(amounts[i], "AddUnit").PerformClick();
            return;
        }

        var selected = response.GetInstanceIds();
        if (choice.Kind == ChoiceKind.Instance && choice.MaxCount != 1)
        {
            var list = Program.Children<CheckedListBox>(editor).Single();
            for (int i = 0; i < ids.Length; i++) list.SetItemChecked(i, selected.Contains(ids[i]));
            return;
        }

        var options = Find<ListBox>(editor, "ChoiceOptions");
        if (choice.Kind == ChoiceKind.Order)
        {
            var up = Program.Children<Button>(editor).Single(button => button.Text == "Move up");
            for (int index = 0; index < selected.Count; index++)
            {
                options.SelectedIndex = Array.IndexOf(ids, selected[index]);
                while (options.SelectedIndex > index)
                {
                    int from = options.SelectedIndex;
                    up.PerformClick();
                    Require(options.SelectedIndex == from - 1, "the order control moved the selected item");
                    (ids[from - 1], ids[from]) = (ids[from], ids[from - 1]);
                }
            }
            return;
        }

        if (choice.Kind == ChoiceKind.EnergyType)
            options.SelectedIndex = Array.IndexOf(ids, response.EnergyType);
        else if (choice.MinCount == 0)
            options.SelectedIndex = selected.Count == 0 ? 0 : 1 + Array.IndexOf(ids, selected[0]);
        else
            options.SelectedIndex = Array.IndexOf(ids, selected.Single());
    }
}
