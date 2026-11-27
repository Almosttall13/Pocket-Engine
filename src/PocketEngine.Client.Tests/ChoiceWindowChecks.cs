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
            var interaction = new InteractionModel();
            DecisionPresentation? current = null;
            var resolver = new EnglishTextResolver(System.Globalization.CultureInfo.InvariantCulture);
            panel.BindInteraction(interaction, resolver.Resolve);
            panel.DraftChanged += ValidateDraft;
            void ValidateDraft()
            {
                if (current == null) return;
                var request = interaction.Edit(current.Token, panel.CurrentDraft);
                if (request is not { } ticket) return;
                var validation = panel.CurrentDraft is AnswerChoiceIntent answer
                    ? ChoiceResolver.DryRun(pending, PresentationAdapter.ToEngine(answer.Response))
                    : panel.CurrentDraft is SelectActionIntent selected && current.Actions.Any(action => action.Id == selected.Id)
                        ? ActionValidation.Ok : ActionValidation.Incomplete("response.required");
                interaction.Apply(ticket, ResponseValidationAdapter.ToView(validation));
            }
            void Show(BattlefieldPresentation frame)
            {
                current = frame.Decision;
                interaction.Publish(current);
                panel.ShowUpdate(frame, faulted: false);
                ValidateDraft();
            }
            form.Controls.Add(panel);
            form.Show();
            try
            {
                var submit = Find<Button>(form, "Submit");
                var view = Program.View(choice.PlayerId, choice);
                var decision = new LocalDecision(new DecisionToken(new SessionId(1), 42, view.ViewerId!), new DecisionRequest(DecisionKind.PendingChoice, view, []));
                var presentation = projector.Project(new SeatUpdate(view, [], 0, decision));
                Show(presentation);
                var editor = Find<ChoiceEditor>(form, "ChoiceEditor");
                var marker = Find<Label>(editor, "ChoiceValidation");
                if (interaction.Validation?.Status is ResponseStatus.Incomplete or ResponseStatus.Illegal)
                    Require(marker.Visible && marker.Text.Length > 0, "typed validation identifies the choice answer field");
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
                    Show(projector.Project(new SeatUpdate(next, [], 0, nextDecision)));
                };
                EnterChoice(editor, choice, response);
                string draft = System.Text.Json.JsonSerializer.Serialize(editor.ReadResponse());
                presentation = presentation with { Decision = presentation.Decision! with { } };
                Show(presentation);
                Require(ReferenceEquals(editor, Find<ChoiceEditor>(form, "ChoiceEditor"))
                    && draft == System.Text.Json.JsonSerializer.Serialize(editor.ReadResponse()),
                    "a copied decision with an equal token preserves the existing editor and draft");
                Require(submit.Enabled && submit.Text.Contains("answer"), $"{kind} enables Submit answer");
                Require(!marker.Visible && marker.Text.Length == 0, $"{kind} clears field feedback after a valid correction");
                foreach (var result in new[] { ChoiceResolver.DryRun(pending, null),
                    ChoiceResolver.DryRun(pending, new ChoiceResponse { ContextId = "obsolete-choice" }) })
                {
                    // A late typed refusal must never erase the composed answer, for any supported renderer.
                    string composed = System.Text.Json.JsonSerializer.Serialize(interaction.Draft, interaction.Draft!.GetType());
                    Require(interaction.BeginSubmit(current!.Token), $"{kind} begins a single submission");
                    var validation = ResponseValidationAdapter.ToView(result);
                    interaction.Complete(current.Token, new(OutcomeKind.Refused, "response.refused", FailureDomain.Request,
                        StateChange.Unchanged, TokenValidity.Valid, false, validation.Message) { Validation = validation });
                    Require(marker.Visible && marker.Text == resolver.Resolve(validation.FieldMessage)
                        && composed == System.Text.Json.JsonSerializer.Serialize(interaction.Draft, interaction.Draft!.GetType())
                        && draft == System.Text.Json.JsonSerializer.Serialize(editor.ReadResponse()),
                        $"{kind} identifies the affected field for {validation.Status} without changing model or visible draft");
                    interaction.SuspendValidation(); ValidateDraft();
                    Require(!marker.Visible && marker.Text.Length == 0, $"{kind} clears the {validation.Status} indication after fresh successful validation");
                }
                var empty = interaction.Edit(current!.Token, null)!.Value;
                interaction.Apply(empty, ResponseValidationAdapter.ToView(ChoiceResolver.DryRun(pending, null)));
                panel.ShowUpdate(presentation, faulted: false);
                Require(interaction.DraftState == DraftLifecycle.Edited && interaction.HasInitializedDraft
                    && interaction.Draft == null && !submit.Enabled,
                    $"{kind} rendering preserves an explicitly empty draft even when widgets can compose a non-null default");
                EnterChoice(editor, choice, response);
                Require(submit.Enabled, $"{kind} deliberate input resumes after an explicitly empty draft");
                interaction.Cancel();
                panel.ShowUpdate(presentation, faulted: false);
                Require(interaction.IsDraftCancelled && interaction.Draft == null && !submit.Enabled && marker.Text.Length == 0,
                    $"{kind} rendering cannot turn cleared widgets into a new draft or restore field feedback");
                EnterChoice(editor, choice, response);
                Require(!interaction.IsDraftCancelled && submit.Enabled, $"{kind} explicit input starts a new draft after cancellation");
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
