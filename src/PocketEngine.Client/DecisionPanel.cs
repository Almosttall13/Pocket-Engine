using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.App;
using PocketEngine.Model;

namespace PocketEngine.Client;

internal sealed class DecisionPanel : UserControl
{
    private readonly MatchText _text;
    private readonly ListBox _actions = new()
    {
        Name = "LegalActions", Dock = DockStyle.Fill, HorizontalScrollbar = true, IntegralHeight = false,
    };
    private readonly Button _submit = new() { Name = "Submit", Text = "&Submit action", AutoSize = true, Enabled = false };
    private readonly CheckBox _filter = new() { Text = "Only actions for selected hand card", AutoSize = true };
    private readonly Label _prompt = new() { AutoSize = true, MaximumSize = new Size(290, 0) };
    private readonly Label _feedback = new() { Name = "DecisionFeedback", AutoSize = true, MaximumSize = new Size(290, 0), Visible = false };
    private readonly Panel _openingPanel = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly Panel _choicePanel = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly ComboBox _openingActive = new() { Name = "OpeningActive", Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly CheckedListBox _openingBench = new() { Name = "OpeningBench", Dock = DockStyle.Fill, CheckOnClick = true };
    private SeatUpdate? _update;
    private ChoiceEditor? _choiceEditor;
    private string? _selectedHandCard;
    private bool _blocked;

    internal sealed record ActionRow(string Label, PlayerAction Action)
    {
        public override string ToString() => Label;
    }

    public event Action<LocalDecision, PlayerAction>? Submitted;
    public event Action? DraftChanged;

    public DecisionPanel(MatchText text)
    {
        _text = text;
        Name = "Decisions";
        Dock = DockStyle.Fill;
        var opening = Grid();
        opening.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        opening.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        opening.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        opening.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        opening.Controls.Add(new Label { Text = "Active Pokémon", AutoSize = true }, 0, 0);
        opening.Controls.Add(_openingActive, 0, 1);
        opening.Controls.Add(new Label { Text = "Bench Pokémon", AutoSize = true }, 0, 2);
        opening.Controls.Add(_openingBench, 0, 3);
        _openingPanel.Controls.Add(opening);

        var body = new Panel { Dock = DockStyle.Fill };
        body.Controls.AddRange([_actions, _openingPanel, _choicePanel]);
        var layout = Grid();
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(_prompt, 0, 0);
        layout.Controls.Add(_filter, 0, 1);
        layout.Controls.Add(body, 0, 2);
        layout.Controls.Add(_feedback, 0, 3);
        layout.Controls.Add(_submit, 0, 4);
        Controls.Add(layout);

        _submit.Click += (_, _) => Submit();
        _actions.DoubleClick += (_, _) => Submit();
        _actions.SelectedIndexChanged += (_, _) => OnDraftChanged();
        _openingActive.SelectedIndexChanged += (_, _) => OnDraftChanged();
        _openingBench.ItemCheck += (_, _) => OnDraftChanged();
        _filter.CheckedChanged += (_, _) => RenderActions();
    }

    public void ShowUpdate(SeatUpdate? update, bool faulted)
    {
        var previous = _update?.Decision;
        _update = update;
        _selectedHandCard = null;
        var request = update?.Decision;
        var placement = request?.Opening;
        if (!ReferenceEquals(previous, request))
        {
            _choiceEditor?.Dispose();
            _choiceEditor = null;
            if (request?.Request.Kind == DecisionKind.PendingChoice && request.Request.View is { PendingChoice: { } choice } view)
            {
                _choiceEditor = new ChoiceEditor(view, choice, _text);
                _choiceEditor.ResponseChanged += (_, _) => OnDraftChanged();
                _choicePanel.Controls.Add(_choiceEditor);
            }
            _openingActive.Items.Clear();
            _openingBench.Items.Clear();
            if (placement != null)
            {
                var options = placement.Candidates.Select(card => new CardRow(_text.Name(card.DefinitionKey), card.DefinitionKey, card)).ToArray();
                _openingActive.Items.AddRange(options);
                _openingBench.Items.AddRange(options);
                if (options.Length > 0) _openingActive.SelectedIndex = 0;
            }
        }

        _openingPanel.Visible = placement != null;
        _choicePanel.Visible = _choiceEditor != null;
        _actions.Visible = placement == null && _choiceEditor == null;
        _filter.Visible = request?.Request.Kind == DecisionKind.Action;
        _submit.Text = placement != null ? "&Submit placement" : _choiceEditor != null ? "&Submit answer" : "&Submit action";
        _prompt.Text = faulted ? "Match stopped"
            : update == null ? ""
            : update.View.Status == GameStatus.Finished ? "Match finished"
            : request == null ? "Opponent is playing…"
            : placement != null ? $"Choose your Active and up to {placement.BenchLimit} on the Bench."
            : update.View.PendingChoice is { } pending ? (string.IsNullOrWhiteSpace(pending.Prompt) ? "Choose an answer." : pending.Prompt)
            : "Select an action to play.";
        RenderActions();
    }

    public void SelectHandCard(string? instanceId)
    {
        _selectedHandCard = instanceId;
        if (_filter.Checked) RenderActions();
    }

    public void SetBlocked(bool blocked)
    {
        _blocked = blocked;
        UpdateSubmit();
    }

    public void ShowRefusal(string? message)
    {
        _feedback.Text = message == null ? "" : $"Response refused. {message} Edit your answer and try again.";
        _feedback.Visible = message != null;
    }

    public void FocusDecision()
    {
        if (_update?.Decision?.Opening != null) _openingActive.Select();
        else if (_choiceEditor != null)
        {
            if (!_choiceEditor.FocusInput()) _submit.Select();
        }
        else _actions.Select();
    }

    private void OnDraftChanged()
    {
        UpdateSubmit();
        DraftChanged?.Invoke();
    }

    private void RenderActions()
    {
        _actions.Items.Clear();
        if (_update?.Decision is { Request.Kind: DecisionKind.Action } decision)
        {
            foreach (var action in decision.Request.Legal)
            {
                if (_filter.Checked && _selectedHandCard is { } id && !MatchText.UsesCard(action, id)) continue;
                _actions.Items.Add(new ActionRow(_text.Action(_update.View, action), action));
            }
            if (_actions.Items.Count > 0) _actions.SelectedIndex = 0;
        }
        UpdateSubmit();
    }

    private void Submit()
    {
        if (!_blocked && _update?.Decision is { } decision && ReadAction() is { } action)
            Submitted?.Invoke(decision, action);
    }

    private PlayerAction? ReadAction()
    {
        if (_update?.View.ViewerId is not { } viewer || _update.Decision == null) return null;
        if (_update.Decision.Opening != null)
        {
            if (_openingActive.SelectedItem is not CardRow { Card: { } active }) return null;
            var bench = _openingBench.CheckedItems.Cast<CardRow>().Select(row => row.Card!.InstanceId).ToArray();
            return new SetupPlacementAction(viewer, active.InstanceId, bench);
        }
        if (_choiceEditor != null)
            return _choiceEditor.ReadResponse() is { } response ? new SubmitChoiceAction(viewer, response) : null;
        return (_actions.SelectedItem as ActionRow)?.Action;
    }

    private void UpdateSubmit() => _submit.Enabled = !_blocked && ReadAction() != null;

    private static TableLayoutPanel Grid() => new() { Dock = DockStyle.Fill, ColumnCount = 1 };
}
