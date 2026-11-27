using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Client.Tests;

internal static partial class MatchWindowChecks
{
    private static void CheckFieldFeedback(CardDatabase cards)
    {
        var rules = Ruleset.LoadFromFile(Path.Combine("data", "rulesets", "pocket-v3.json"));
        rules.Deck = new() { Size = 4, MaxCopiesPerCard = 4, StartingHandSize = 4 };
        string basic = cards.All().First(card => card.Pokemon?.Stage == PokemonStage.Basic).Key;
        var engine = new RulesEngine(rules, cards, new EventBus(), new Rng(17));
        engine.StartGame("fields", [new("A", ["fire"], [new(basic, 4)]), new("B", ["fire"], [new(basic, 4)])], 17);
        var projector = new BattlefieldProjector(cards, 3);
        var model = new InteractionModel();
        var resolver = new EnglishTextResolver(System.Globalization.CultureInfo.InvariantCulture);
        using var form = new Form { ClientSize = new Size(340, 620), ShowInTaskbar = false, Location = new Point(-32000, -32000), StartPosition = FormStartPosition.Manual };
        var panel = new DecisionPanel(); form.Controls.Add(panel); panel.BindInteraction(model, resolver.Resolve);
        form.Show();
        try
        {
            DecisionToken token = new(new(100), 1, "A");
            BattlefieldPresentation OpeningFrame()
            {
                var view = engine.ViewFor(token.ViewerId);
                var decision = new LocalDecision(token, new(DecisionKind.Setup, view, []), new(view.Player(token.ViewerId).Hand, 3));
                return projector.Project(new(view, [], 0, decision));
            }
            void Validate()
            {
                var ticket = model.Edit(token, panel.CurrentDraft);
                if (ticket is { } request) model.Apply(request, ResponseValidationAdapter.ToView(engine.DryRun(token.ViewerId,
                    ResponseValidationAdapter.Action(token.ViewerId, panel.CurrentDraft))));
            }
            panel.DraftChanged += Validate;
            var frame = OpeningFrame(); model.Publish(frame.Decision); panel.ShowUpdate(frame, false); Validate();
            var active = Find<ComboBox>(panel, "OpeningActive"); var bench = Find<CheckedListBox>(panel, "OpeningBench");
            var activeMark = Find<Label>(panel, "OpeningActiveValidation"); var benchMark = Find<Label>(panel, "OpeningBenchValidation");
            bench.SetItemChecked(1, true); active.SelectedIndex = -1;
            Require(activeMark.Visible && activeMark.Text.StartsWith("Incomplete answer:") && !benchMark.Visible
                && active.SelectedIndex == -1 && bench.GetItemChecked(1), "missing Active marks only Active and preserves the Bench draft");
            active.SelectedIndex = 0;
            Require(!activeMark.Visible && activeMark.Text.Length == 0 && benchMark.Text.Length == 0, "correcting Active clears field feedback");
            bench.SetItemChecked(0, true);
            string invalid = DraftText(model);
            panel.ShowUpdate(frame, false);
            Require(activeMark.Visible && benchMark.Visible && activeMark.Text.StartsWith("Invalid answer:")
                && invalid == DraftText(model) && bench.GetItemChecked(0), "duplicate opening marks both fields without losing or resetting the draft on render");
            model.Cancel();
            Require(model.Draft == null && active.SelectedIndex == -1 && bench.CheckedItems.Count == 0
                && activeMark.Text.Length == 0 && benchMark.Text.Length == 0, "cancellation clears visible input and all field indications without publishing an edit");
            active.SelectedIndex = 0; bench.SetItemChecked(1, true); Validate();
            string good = DraftText(model);
            var hand = engine.ViewFor("A").Player("A").Hand;
            foreach (var rejected in new SetupPlacementAction[] { new("A", "", []), new("A", hand[0].InstanceId, hand.Select(card => card.InstanceId).ToArray()) })
            {
                Require(model.BeginSubmit(token), "the corrected opening can start submission");
                // Exercise refusal presentation with real engine validation data, without mutating the fixture game.
                var validation = ResponseValidationAdapter.ToView(engine.DryRun("A", rejected));
                model.Complete(token, new(OutcomeKind.Refused, "response.refused", FailureDomain.Request, StateChange.Unchanged, TokenValidity.Valid, false, validation.Message) { Validation = validation });
                Require(good == DraftText(model) && active.SelectedIndex == 0 && bench.GetItemChecked(1), "both typed refusal categories preserve model and visible opening draft");
                bool incomplete = validation.Status == ResponseStatus.Incomplete;
                Require(incomplete ? activeMark.Visible && !benchMark.Visible : benchMark.Visible && !activeMark.Visible,
                    "typed refusal moves its indication to the affected field");
                if (!incomplete) CaptureFieldFeedback(form, "opening");
                model.SuspendValidation(); Validate();
                Require(activeMark.Text.Length == 0 && benchMark.Text.Length == 0, "fresh successful validation clears the refusal indication");
            }
            Require(model.BeginSubmit(token), "valid opening can submit once"); model.Complete(token, SessionResults.Success());
            Require(activeMark.Text.Length == 0 && benchMark.Text.Length == 0, "acceptance clears feedback before the next publication");
            model.Publish(null); panel.ShowUpdate(null, false);
            Require(activeMark.Text.Length == 0 && benchMark.Text.Length == 0 && activeMark.AccessibleDescription?.Length == 0
                && benchMark.AccessibleDescription?.Length == 0 && !Find<Label>(panel, "DecisionFeedback").Visible, "handoff clears private field text and accessibility descriptions");
            token = token with { DecisionId = 2, ViewerId = "B" }; frame = OpeningFrame();
            model.Publish(frame.Decision); panel.ShowUpdate(frame, false); Validate();
            Require(activeMark.Text.Length == 0 && benchMark.Text.Length == 0, "the next seat inherits no field feedback");
            Require(model.BeginSubmit(token), "the next seat can submit");
            model.Complete(token, new(OutcomeKind.StaleToken, "decision.stale", FailureDomain.Request, StateChange.Unchanged, TokenValidity.Invalid, false));
            Require(model.Token == null && activeMark.Text.Length == 0 && benchMark.Text.Length == 0, "stale submission clears indications");
            panel.DraftChanged -= Validate;
            CheckChoiceFieldFeedback(panel, model, projector, cards, form);
        }
        finally { form.Close(); }
    }

    private static void CheckChoiceFieldFeedback(DecisionPanel panel, InteractionModel model, BattlefieldProjector projector, CardDatabase cards, Form form)
    {
        var definitions = cards.All().Where(card => card.Pokemon?.Attacks.Count > 0).Take(3).ToArray();
        var (choice, pending) = ChoiceFixtures.Create(ChoiceKind.Mode, definitions);
        var view = Program.View("A", choice); var token = new DecisionToken(new(101), 1, "A");
        var frame = projector.Project(new(view, [], 0, new(token, new(DecisionKind.PendingChoice, view, []))));
        model.Publish(frame.Decision); panel.ShowUpdate(frame, false);
        void Validate()
        {
            var ticket = model.Edit(token, panel.CurrentDraft);
            if (ticket is { } request) model.Apply(request, ResponseValidationAdapter.ToView(ChoiceResolver.DryRun(pending,
                panel.CurrentDraft is AnswerChoiceIntent answer ? PresentationAdapter.ToEngine(answer.Response) : null)));
        }
        panel.DraftChanged += Validate; Validate();
        var marker = Find<Label>(panel, "ChoiceValidation"); var options = Find<ListBox>(panel, "ChoiceOptions");
        Require(marker.Visible && marker.Text.StartsWith("Incomplete answer:"), "incomplete choice identifies the answer field");
        options.SelectedIndex = 0;
        Require(!marker.Visible && marker.Text.Length == 0, "corrected choice clears the field indication");
        string draft = DraftText(model);
        Require(model.BeginSubmit(token), "the choice can submit");
        var refusal = ResponseValidationAdapter.ToView(ChoiceResolver.DryRun(pending, ChoiceResponse.ForInstance(choice.ContextId, "unavailable")));
        model.Complete(token, new(OutcomeKind.Refused, "response.illegal", FailureDomain.Request, StateChange.Unchanged, TokenValidity.Valid, false, refusal.Message) { Validation = refusal });
        Require(marker.Visible && marker.Text.StartsWith("Invalid answer:") && options.SelectedIndex == 0
            && draft == DraftText(model) && marker.AccessibleDescription == marker.Text, "illegal choice marks the answer without resetting the draft and exposes explanatory text");
        CaptureFieldFeedback(form, "choice");
        options.SelectedIndex = 1;
        Require(marker.Text.Length == 0, "editing reassigns and clears the old choice indication");
        options.SelectedIndex = -1; Require(marker.Visible, "incomplete edit receives fresh field feedback");
        model.Cancel(); Require(marker.Text.Length == 0, "cancel clears choice field feedback");
        Validate(); Require(marker.Visible, "a new query can restore feedback for the current draft");
        model.Publish(null); panel.ShowUpdate(null, false);
        Require(marker.IsDisposed && marker.Text.Length == 0 && marker.AccessibleDescription?.Length == 0, "handoff clears text and accessibility description before retiring the old choice control");
        panel.DraftChanged -= Validate;
    }

    private static string DraftText(InteractionModel model) => JsonSerializer.Serialize(model.Draft, model.Draft?.GetType() ?? typeof(MatchIntent));

    private static void CaptureFieldFeedback(Form form, string name)
    {
        form.PerformLayout();
        string directory = Path.Combine("TestResults", "phase3-field-feedback"); Directory.CreateDirectory(directory);
        var surface = form.Controls.OfType<DecisionPanel>().Single();
        using var bitmap = new Bitmap(surface.Width, surface.Height);
        surface.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
        bitmap.Save(Path.Combine(directory, name + ".png"));
    }
}
