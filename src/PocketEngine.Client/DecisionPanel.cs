using System.Collections.Immutable;
using PocketEngine.App.Presentation;
using PocketEngine.Model;

namespace PocketEngine.Client;

internal sealed class DecisionPanel : UserControl
{
    private readonly ListBox _actions = new()
    {
        Name = "LegalActions", Dock = DockStyle.Fill, HorizontalScrollbar = true, IntegralHeight = false,
    };
    private readonly Button _submit = new() { Name = "Submit", Text = "&Submit action", AutoSize = true, Enabled = false };
    private readonly CheckBox _filter = new() { Text = "Only actions for selected hand card", AutoSize = true };
    private readonly Label _prompt = new() { Name = "DecisionPrompt", AutoSize = true, MaximumSize = new Size(290, 0) };
    private readonly Label _feedback = new() { Name = "DecisionFeedback", AutoSize = true, MaximumSize = new Size(290, 0), Visible = false };
    private readonly Panel _openingPanel = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly Panel _choicePanel = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly TableLayoutPanel _layout = Grid();
    private readonly ComboBox _openingActive = new() { Name = "OpeningActive", Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly CheckedListBox _openingBench = new() { Name = "OpeningBench", Dock = DockStyle.Fill, CheckOnClick = true };
    private readonly ICardArtwork? _artwork;
    private readonly Func<IDataObject?, string?>? _readChoiceDrag;
    private DecisionPresentation? _decision;
    private ChoiceEditor? _choiceEditor;
    private string? _selectedHandCard;
    private bool _blocked;

    internal sealed record ActionRow(ActionPresentation Action)
    {
        public override string ToString() => Action.EnergyCost is { } cost ? $"{Action.Label} · Energy: {cost}" : Action.Label;
    }

    public event Action<DecisionPresentation, MatchIntent>? Submitted;
    public event Action? DraftChanged;
    public event Action? OpeningPreviewChanged;

    public DecisionPanel(ICardArtwork? artwork = null, Func<IDataObject?, string?>? readChoiceDrag = null)
    {
        _artwork = artwork;
        _readChoiceDrag = readChoiceDrag;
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
        var layout = _layout;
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
        _openingActive.SelectedIndexChanged += (_, _) =>
        {
            OnDraftChanged();
            OpeningPreviewChanged?.Invoke();
        };
        _openingBench.ItemCheck += (_, _) =>
        {
            OnDraftChanged();
            // CheckedItems changes after ItemCheck returns.
            if (IsHandleCreated) BeginInvoke(new Action(() => OpeningPreviewChanged?.Invoke()));
        };
        _filter.CheckedChanged += (_, _) => RenderActions();
    }

    public void ShowUpdate(BattlefieldPresentation? update, bool faulted)
    {
        _layout.SuspendLayout();
        _choicePanel.SuspendLayout();
        try { RenderUpdate(update, faulted); }
        finally
        {
            _choicePanel.ResumeLayout();
            _layout.ResumeLayout();
        }
    }

    private void RenderUpdate(BattlefieldPresentation? update, bool faulted)
    {
        var previous = _decision;
        _selectedHandCard = null;
        var request = _decision = update?.Decision;
        var placement = request?.Opening;
        if (!ReferenceEquals(previous, request))
        {
            _choiceEditor?.Dispose();
            _choiceEditor = null;
            if (request?.Choice is { } choice)
            {
                _choiceEditor = new ChoiceEditor(choice, _artwork, _readChoiceDrag);
                _choiceEditor.ResponseChanged += (_, _) => OnDraftChanged();
                _choicePanel.Controls.Add(_choiceEditor);
            }
            _openingActive.Items.Clear();
            _openingBench.Items.Clear();
            if (placement != null)
            {
                var options = placement.Candidates.Select(card => new CardRow(card.Name, card)).ToArray();
                _openingActive.Items.AddRange(options);
                _openingBench.Items.AddRange(options);
                if (options.Length > 0) _openingActive.SelectedIndex = 0;
            }
        }

        _openingPanel.Visible = placement != null;
        _choicePanel.Visible = _choiceEditor != null;
        _actions.Visible = placement == null && _choiceEditor == null;
        _filter.Visible = request is { Opening: null, Choice: null };
        _submit.Text = placement != null ? "&Submit placement" : _choiceEditor != null ? "&Submit answer" : "&Submit action";
        _prompt.Text = faulted ? "Match stopped"
            : update == null ? ""
            : update.Turn.Status == GameStatus.Finished ? "Match finished"
            : placement != null ? $"{request!.Prompt} Drag Basics onto your board, then submit."
            : request?.Choice != null ? request.Prompt
            : request?.Prompt ?? "Opponent is playing…";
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
        _choicePanel.Enabled = !blocked;
        UpdateSubmit();
    }

    public void ShowRefusal(string? message)
    {
        _feedback.Text = message == null ? "" : $"Response refused. {message} Edit your answer and try again.";
        _feedback.Visible = message != null;
    }

    public void FocusDecision()
    {
        if (_decision?.Opening != null) _openingActive.Select();
        else if (_choiceEditor != null)
        {
            if (!_choiceEditor.FocusInput()) _submit.Select();
        }
        else _actions.Select();
    }

    public bool PickCard(string instanceId) => !_blocked && _choiceEditor?.PickCard(instanceId) == true;
    public bool CanDragCard(string instanceId) => !_blocked && _choiceEditor?.CanDragCard(instanceId) == true;
    public bool IsInTray(string instanceId) => _choiceEditor?.IsInTray(instanceId) == true;

    public PlaceOpeningIntent? OpeningDraft => _decision?.Opening == null ? null : ReadIntent() as PlaceOpeningIntent;

    public bool CanPlaceOpening(DecisionPresentation request, string cardId, bool active) =>
        !_blocked && ReferenceEquals(_decision, request) && request.Opening is { } opening
        && opening.Candidates.Any(card => card.InstanceId == cardId)
        && (active || _openingActive.SelectedItem is CardRow { Card.InstanceId: var activeId } && activeId != cardId
            && !_openingBench.CheckedItems.Cast<CardRow>().Any(row => row.Card!.InstanceId == cardId)
            && _openingBench.CheckedItems.Count < opening.BenchLimit);

    public void PlaceOpening(DecisionPresentation request, string cardId, bool active)
    {
        if (!CanPlaceOpening(request, cardId, active)) return;
        int index = request.Opening!.Candidates.IndexOf(request.Opening.Candidates.First(card => card.InstanceId == cardId));
        if (active)
        {
            _openingBench.SetItemChecked(index, false);
            _openingActive.SelectedIndex = index;
        }
        else _openingBench.SetItemChecked(index, true);
    }

    public bool FocusCard(string instanceId)
    {
        if (_blocked) return false;
        if (_decision?.Opening is not { } opening) return _choiceEditor?.FocusCard(instanceId) == true;
        for (int index = 0; index < opening.Candidates.Length; index++)
        {
            if (opening.Candidates[index].InstanceId != instanceId) continue;
            _openingActive.SelectedIndex = index;
            _openingActive.Focus();
            return true;
        }
        return false;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) =>
        HandleChoiceShortcut(keyData) || base.ProcessCmdKey(ref msg, keyData);

    internal bool HandleChoiceShortcut(Keys keys)
    {
        if (_blocked || _choiceEditor == null) return false;
        switch (keys)
        {
            case Keys.Control | Keys.Enter:
                Submit();
                return true;
            case Keys.Control | Keys.Back:
                _choiceEditor.ClearDraft();
                return true;
            default:
                return false;
        }
    }

    private void OnDraftChanged()
    {
        UpdateSubmit();
        DraftChanged?.Invoke();
    }

    private void RenderActions()
    {
        _actions.BeginUpdate();
        try
        {
            _actions.Items.Clear();
            if (_decision is { Opening: null, Choice: null } decision)
            {
                var actions = decision.Actions.Where(action =>
                    !_filter.Checked || _selectedHandCard == null || action.HandCardId == _selectedHandCard);
                _actions.Items.AddRange(actions.Select(action => new ActionRow(action)).ToArray());
                if (_actions.Items.Count > 0) _actions.SelectedIndex = 0;
            }
        }
        finally { _actions.EndUpdate(); }
        UpdateSubmit();
    }

    private void Submit()
    {
        if (!_blocked && _decision is { } decision && ReadIntent() is { } action)
            Submitted?.Invoke(decision, action);
    }

    private MatchIntent? ReadIntent()
    {
        if (_decision == null) return null;
        if (_decision.Opening != null)
        {
            if (_openingActive.SelectedItem is not CardRow { Card: { } active }) return null;
            var bench = _openingBench.CheckedItems.Cast<CardRow>().Select(row => row.Card!.InstanceId).ToImmutableArray();
            return new PlaceOpeningIntent(active.InstanceId, bench);
        }
        if (_choiceEditor != null)
            return _choiceEditor.ReadResponse() is { } response ? new AnswerChoiceIntent(response) : null;
        return _actions.SelectedItem is ActionRow row ? new SelectActionIntent(row.Action.Index) : null;
    }

    private void UpdateSubmit() => _submit.Enabled = !_blocked && ReadIntent() != null;

    private static TableLayoutPanel Grid() => new() { Dock = DockStyle.Fill, ColumnCount = 1 };
}
