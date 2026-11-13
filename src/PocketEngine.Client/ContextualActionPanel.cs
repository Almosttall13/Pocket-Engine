using PocketEngine.App.Presentation;

namespace PocketEngine.Client;

internal sealed class ContextualActionPanel : UserControl
{
    private readonly ListBox _actions = new()
    {
        Name = "ContextActions", AccessibleName = "Actions for the selected card",
        Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true,
    };
    private readonly Button _use = new() { Name = "UseContextAction", Text = "Use selected action", AutoSize = true };
    private readonly Label _detail = new() { AutoSize = true, Dock = DockStyle.Fill };
    private DecisionPresentation? _request;
    private bool _hasSelection;
    private bool _blocked;

    public event Action<DecisionPresentation, SelectActionIntent>? Submitted;

    public ContextualActionPanel()
    {
        Dock = DockStyle.Fill;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(_actions, 0, 0);
        layout.Controls.Add(_detail, 0, 1);
        layout.Controls.Add(_use, 0, 2);
        Controls.Add(layout);
        _actions.SelectedIndexChanged += (_, _) => UpdateButton();
        _actions.DoubleClick += (_, _) => Submit();
        _actions.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            Submit();
        };
        _use.Click += (_, _) => Submit();
        UpdateButton();
    }

    public void ShowActions(DecisionPresentation? request, IReadOnlyList<ActionPresentation> actions, bool hasSelection = false)
    {
        _request = request;
        _hasSelection = hasSelection;
        _actions.Items.Clear();
        _actions.Items.AddRange(actions.Select(action => new DecisionPanel.ActionRow(action)).ToArray());
        if (_actions.Items.Count > 0) _actions.SelectedIndex = 0;
        UpdateButton();
    }

    public void SetBlocked(bool blocked)
    {
        _blocked = blocked;
        UpdateButton();
    }

    public bool FocusActions() => _actions.Focus();

    private void Submit()
    {
        if (!_blocked && _request is { } request && _actions.SelectedItem is DecisionPanel.ActionRow row)
            Submitted?.Invoke(request, new SelectActionIntent(row.Action.Index));
    }

    private void UpdateButton()
    {
        var action = (_actions.SelectedItem as DecisionPanel.ActionRow)?.Action;
        _use.Enabled = !_blocked && _request != null && action != null;
        _detail.Text = action == null && _request is { Actions.IsEmpty: false }
            ? _hasSelection ? "No actions for this card or slot." : "Select a card or slot to see its actions."
            : action?.EnergyCost is { } cost ? $"Printed Energy cost: {cost}" : "";
    }
}
