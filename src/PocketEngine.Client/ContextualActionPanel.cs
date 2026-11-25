using PocketEngine.App.Presentation;

namespace PocketEngine.Client;

internal sealed class ContextualActionPanel : UserControl
{
    private readonly FlowLayoutPanel _moves = new()
    {
        Dock = DockStyle.Fill, AutoScroll = true, WrapContents = false, FlowDirection = FlowDirection.TopDown,
    };
    private readonly Label _hint = new()
    {
        Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(3),
    };
    private DecisionPresentation? _request;

    public event Action<DecisionPresentation, SelectActionIntent>? Submitted;

    public ContextualActionPanel()
    {
        Name = "ContextActions";
        AccessibleName = "Moves for the selected card";
        Dock = DockStyle.Fill;
        Controls.Add(_moves);
        Controls.Add(_hint);
        _moves.SizeChanged += (_, _) => SizeMoves();
        _moves.FontChanged += (_, _) => SizeMoves();
        SizeChanged += (_, _) => _hint.MaximumSize = new Size(Width, 0);
    }

    public bool HasActions => _request != null;

    public void ShowActions(DecisionPresentation? request, IReadOnlyList<ActionPresentation> actions, string? cardName = null)
    {
        _moves.SuspendLayout();
        try
        {
            _request = null;
            ClearMoves();
            _hint.Visible = request == null || actions.Count == 0;
            _hint.Text = request == null ? "Waiting for your next decision."
                : cardName == null ? "Select a card to see its moves."
                : actions.Count == 0 ? "No moves available for this card."
                : "";
            if (request == null || actions.Count == 0) return;

            _request = request;
            var attacks = actions.Where(action => action.Role == ActionRole.Attack).ToArray();
            if (attacks.Length == 1) AddMove(request, attacks[0]);
            else if (attacks.Length > 1) AddMoveGroup(request, "Attack", "Choose an attack", attacks, actions, cardName);

            var retreats = actions.Where(action => action.Role == ActionRole.Retreat).ToArray();
            if (retreats.Length > 0) AddMoveGroup(request, "Retreat", "Choose a Benched Pokémon", retreats, actions, cardName);

            foreach (var action in actions.Where(action => action.Role != ActionRole.AttachEnergy && action.Role != ActionRole.Retreat && action.Role != ActionRole.Attack))
                AddMove(request, action);

            if (actions.Any(action => action.Role == ActionRole.AttachEnergy))
            {
                _moves.Controls.Add(new Label { Text = "Energy Zone", AutoSize = true });
                foreach (var action in actions.Where(action => action.Role == ActionRole.AttachEnergy))
                    AddMove(request, action);
            }
            SizeMoves();
        }
        finally { _moves.ResumeLayout(); }
    }

    private void AddMoveGroup(DecisionPresentation request, string label, string prompt,
        IReadOnlyList<ActionPresentation> options, IReadOnlyList<ActionPresentation> allMoves, string? cardName)
    {
        AddButton(label, () =>
        {
            _moves.SuspendLayout();
            try
            {
                ClearMoves();
                _hint.Text = prompt;
                _hint.Visible = true;
                foreach (var option in options) AddMove(request, option);
                AddButton("Back to card moves", () =>
                {
                    ShowActions(request, allMoves, cardName);
                    FocusActions();
                });
                SizeMoves();
            }
            finally { _moves.ResumeLayout(); }
            FocusActions();
        });
    }

    private void ClearMoves()
    {
        while (_moves.Controls.Count > 0) _moves.Controls[0].Dispose();
        _moves.AutoScrollPosition = Point.Empty;
    }

    private void AddMove(DecisionPresentation request, ActionPresentation action)
    {
        AddButton(new DecisionPanel.ActionRow(action).ToString(),
            () =>
            {
                if ((request.Token == _request?.Token)) Submitted?.Invoke(request, new SelectActionIntent(action.Index));
            });
    }

    private void AddButton(string label, Action selected)
    {
        var button = new Button
        {
            Text = label,
            TextAlign = ContentAlignment.MiddleLeft,
            UseMnemonic = false,
        };
        button.Click += (_, _) =>
        {
            if (_moves.Enabled && button.Parent == _moves) selected();
        };
        _moves.Controls.Add(button);
    }

    private void SizeMoves()
    {
        // Reserve space for the vertical scrollbar even when the list is short.
        int width = _moves.Width - SystemInformation.VerticalScrollBarWidth - _moves.Padding.Horizontal;
        int inset = 12 * DeviceDpi / 96;
        foreach (var button in _moves.Controls.OfType<Button>())
        {
            button.Width = Math.Max(1, width - button.Margin.Horizontal);
            int textHeight = TextRenderer.MeasureText(button.Text, button.Font,
                new Size(Math.Max(1, button.Width - inset), int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
            button.Height = Math.Max(36 * DeviceDpi / 96, textHeight + inset);
        }
    }

    public void SetBlocked(bool blocked) => _moves.Enabled = !blocked;

    public bool FocusActions() => _moves.Controls.OfType<Button>().FirstOrDefault()?.Focus() == true;
}
