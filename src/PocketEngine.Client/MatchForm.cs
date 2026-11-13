using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Client;

internal sealed class MatchForm : Form
{
    private const string MatchFiles = "Pocket Engine match (*.pocketmatch)|*.pocketmatch|All files (*.*)|*.*";

    private readonly CardDatabase _cards;
    private readonly Ruleset _ruleset;
    private readonly MatchController _controller;
    private readonly ICardArtwork? _artwork;
    private readonly DecisionPanel _decision;
    private readonly Func<string?> _pickMatchFile;
    private readonly Func<long, string?> _pickSaveFile;
    private readonly Func<bool> _confirmReplacement;
    private readonly Func<bool> _confirmEndTurn;
    private readonly ComboBox _playerDeck = DeckPicker();
    private readonly ComboBox _opponentDeck = DeckPicker();
    private readonly ComboBox _mode = new() { Name = "PlayMode", DropDownStyle = ComboBoxStyle.DropDownList, Width = 135 };
    private readonly Button _start = new() { Name = "NewMatch", Text = "&New match", AutoSize = true };
    private readonly Button _save = new() { Name = "SaveMatch", Text = "Save &game…", AutoSize = true };
    private readonly Button _load = new() { Name = "ResumeMatch", Text = "&Resume match…", AutoSize = true };
    private readonly Button _replay = new() { Name = "OpenReplay", Text = "Open re&play…", AutoSize = true };
    private readonly Label _turn = new() { Name = "MatchTurn", AutoSize = true, Padding = new Padding(0, 5, 0, 5) };
    private readonly Label _message = new() { Name = "MatchMessage", AutoSize = true, Padding = new Padding(0, 5, 0, 5) };
    private readonly Label _saveState = Caption("");
    private readonly Label _thinking = new() { Name = "AiThinking", Text = "AI is thinking…", AutoSize = true, Visible = false, Padding = new Padding(0, 5, 0, 0) };
    private readonly System.Windows.Forms.Timer _thinkingTimer = new() { Interval = 100 };
    private readonly CheckBox _reduceMotion = new() { Name = "ReduceMotion", Text = "Reduce motion", AutoSize = true, Padding = new Padding(0, 2, 0, 0) };
    private readonly PlayerBoardControl _opponentBoard = new("OpponentBoard", "Opponent battlefield", acceptsDrops: false);
    private readonly PlayerBoardControl _playerBoard = new("PlayerBoard", "Your battlefield", acceptsDrops: true);
    private readonly HandControl _hand = new();
    private readonly ContextualActionPanel _context = new();
    private readonly HistoryList _history = new();
    private readonly Label _recent = new() { AutoSize = true, Padding = new Padding(3) };
    private readonly Label _opponentSummary = new();
    private readonly Label _playerSummary = new() { Name = "PlayerSummary", AutoSize = true };
    private readonly ToolTip _boardDetails = new();
    private readonly CheckBox _historyToggle = new() { Name = "ShowHistory", Text = "Histor&y", AutoSize = true };
    private readonly CheckBox _inspectToggle = new() { Name = "ShowInspector", Text = "Card &details", AutoSize = true };
    private readonly CardInspector _inspect;
    private readonly MatchCues _cues;
    private readonly Label _result = new() { Name = "MatchResult", AutoSize = true, Padding = new Padding(0, 5, 0, 0) };
    private readonly Button _showHistory = new() { Text = "Match &history", AutoSize = true };
    private readonly Button _replayResult = new() { Name = "ReplayFinishedMatch", Text = "&Replay this match", AutoSize = true };
    private readonly FlowLayoutPanel _resultBar = new() { Dock = DockStyle.Fill, AutoSize = true, Visible = false };
    private readonly Panel _matchArea = new() { Dock = DockStyle.Fill };
    private readonly TableLayoutPanel _layout = Grid(1);
    private readonly FlowLayoutPanel _handoff = new() { Dock = DockStyle.Fill, Visible = false, FlowDirection = FlowDirection.TopDown, Padding = new Padding(20) };
    private readonly Label _handoffText = new() { AutoSize = true };
    private readonly Button _ready = new() { Name = "Ready", Text = "&Ready", AutoSize = true };
    private bool _rendering;
    private bool _shutdownComplete;
    private DecisionPresentation? _focusedDecision;
    private string? _focusedRefusal;

    private sealed record PlayMode(string Label, SeatController Controller)
    {
        public override string ToString() => Label;
    }

    public MatchForm(CardDatabase cards, Ruleset ruleset, IReadOnlyList<DeckList> decks, Func<long>? nextSeed = null,
        Func<string?>? pickMatchFile = null, Func<bool>? confirmReplacement = null, MatchController? controller = null,
        Func<long, string?>? pickSaveFile = null, Func<bool>? confirmEndTurn = null, ICardArtwork? artwork = null)
    {
        _cards = cards;
        _ruleset = ruleset;
        _pickMatchFile = pickMatchFile ?? PickMatchFile;
        _pickSaveFile = pickSaveFile ?? PickSaveFile;
        _confirmReplacement = confirmReplacement ?? ConfirmReplacement;
        _confirmEndTurn = confirmEndTurn ?? ConfirmEndTurn;
        _controller = controller ?? new MatchController(cards, ruleset, nextSeed ?? Random.Shared.NextInt64);
        _artwork = artwork;
        _inspect = new CardInspector(artwork);
        _inspect.Visible = false;
        _history.Visible = false;
        _cues = new MatchCues(artwork);
        _hand.UseArtwork(artwork);
        _playerBoard.UseArtwork(artwork);
        _opponentBoard.UseArtwork(artwork);
        _reduceMotion.Checked = !SystemInformation.IsMenuAnimationEnabled;
        _saveState.Name = "SaveAvailability";
        _decision = new DecisionPanel();
        _turn.Font = new Font(Font.FontFamily, Font.SizeInPoints + 2, FontStyle.Bold);
        _playerSummary.Font = _opponentSummary.Font = _turn.Font;
        Text = "Pocket Engine";
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        ClientSize = new Size(1210, 780);
        MinimumSize = new Size(980, 640);
        StartPosition = FormStartPosition.CenterScreen;
        _playerDeck.DisplayMember = _opponentDeck.DisplayMember = nameof(DeckList.DisplayName);
        _playerDeck.Name = "PlayerDeck";
        _playerDeck.Items.AddRange(decks.ToArray());
        _opponentDeck.Items.AddRange(decks.ToArray());
        _playerDeck.SelectedIndex = 0;
        _opponentDeck.SelectedIndex = Math.Min(1, decks.Count - 1);
        _mode.Items.AddRange([
            new PlayMode("Heuristic AI", SeatController.Heuristic),
            new PlayMode("MCTS AI", SeatController.Mcts),
            new PlayMode("Two humans", SeatController.Human),
        ]);
        _mode.SelectedIndex = 0;

        Controls.Add(BuildLayout());
        SizeChanged += (_, _) => FitMessage();
        FitMessage();
        _controller.ViewChanged += Render;
        _controller.CommandStateChanged += UpdateControls;
        _start.Click += async (_, _) => await _controller.RunAsync(StartMatchAsync);
        _save.Click += async (_, _) => await _controller.RunAsync(SaveMatchAsync);
        _load.Click += async (_, _) => await _controller.RunAsync(LoadMatchAsync);
        _replay.Click += async (_, _) => await _controller.RunAsync(OpenReplayAsync);
        _replayResult.Click += async (_, _) => await _controller.RunAsync(OpenFinishedReplayAsync);
        _showHistory.Click += (_, _) => { _historyToggle.Checked = true; _history.Focus(); };
        _historyToggle.CheckedChanged += (_, _) => _history.Visible = _historyToggle.Checked;
        _inspectToggle.CheckedChanged += (_, _) =>
        {
            _inspect.Visible = _inspectToggle.Checked;
            _inspect.ShowCard(_inspectToggle.Checked ? SelectedCard : null);
        };
        _hand.PreviewChanged += row =>
        {
            if (!_rendering && _inspectToggle.Checked && _matchArea.Visible)
                _inspect.ShowCard(row?.Card ?? SelectedCard);
        };
        _playerBoard.IsHighlightedTarget = row => IsTarget(row, ownBoard: true);
        _opponentBoard.IsHighlightedTarget = row => IsTarget(row, ownBoard: false);
        _reduceMotion.CheckedChanged += (_, _) => _cues.Clear();
        Deactivate += (_, _) => _cues.Clear();
        _thinkingTimer.Tick += (_, _) => RefreshThinking();
        _ready.Click += async (_, _) => await _controller.RunAsync(_controller.RevealAsync);
        _decision.Submitted += async (decision, intent) => await SubmitDecisionAsync(decision, intent);
        _context.Submitted += async (decision, intent) => await SubmitDecisionAsync(decision, intent);
        _hand.BeginCardDrag = StartCardDrag;
        _playerBoard.ReadDrag = _hand.ReadDrag;
        _playerBoard.CanDropCard = (drag, row) => DropActions(drag, row).Length > 0;
        _playerBoard.CardDropped = async (drag, row) => await DropCardAsync(drag, row);
        _decision.DraftChanged += () =>
        {
            if (!_rendering) _controller.ClearDecisionRefusal();
        };
        foreach (var list in new BattlefieldCardList[] { _opponentBoard, _playerBoard, _hand })
        {
            list.SelectedIndexChanged += (_, _) => SelectCard(list);
            list.DoubleClick += (_, _) =>
            {
                if (list.Selection?.Card is { } card && _decision.FocusCard(card.InstanceId)) return;
                _context.FocusActions();
            };
            list.KeyDown += (_, e) =>
            {
                if (e.KeyCode != Keys.Enter || list.Selection == null) return;
                e.SuppressKeyPress = true;
                if (list.Selection.Card is { } card && _decision.FocusCard(card.InstanceId)) return;
                _context.FocusActions();
            };
        }
        FormClosing += OnClosing;
        UpdateControls();
    }

    private Control BuildLayout()
    {
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        toolbar.Controls.AddRange([Caption("Play &mode"), _mode, Caption("Player 1 deck"), _playerDeck, Caption("Player 2 deck"), _opponentDeck, _start]);
        var files = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        files.Controls.AddRange([_save, _load, _replay, _inspectToggle, _historyToggle, _saveState, _thinking, _reduceMotion]);

        var content = Grid(2);
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 284));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var boards = new BattlefieldMat();
        boards.AddBoards(BoardSection("Opponent battlefield", _opponentSummary, _opponentBoard),
            BoardSection("Your battlefield", _playerSummary, _playerBoard));
        content.Controls.Add(boards, 0, 0);

        var actions = Grid(1);
        actions.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        actions.RowStyles.Add(new RowStyle(SizeType.Absolute, 86));
        actions.Controls.Add(Section("Decision and legal actions", _decision), 0, 0);
        actions.Controls.Add(Section("Card actions", _context), 0, 1);
        content.Controls.Add(actions, 1, 0);

        var root = _layout;
        root.Padding = new Padding(10);
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(toolbar, 0, 0);
        root.Controls.Add(files, 0, 1);
        var turnBar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        turnBar.Controls.Add(_turn);
        root.Controls.Add(turnBar, 0, 2);
        _handoff.Controls.AddRange([_handoffText, _ready]);
        var battlefield = Grid(1);
        battlefield.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        battlefield.RowStyles.Add(new RowStyle(SizeType.Absolute, _cues.Height));
        battlefield.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        battlefield.RowStyles.Add(new RowStyle(SizeType.Absolute, 125));
        battlefield.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        battlefield.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _resultBar.Controls.AddRange([_result, _showHistory, _replayResult]);
        battlefield.Controls.Add(_resultBar, 0, 0);
        battlefield.Controls.Add(_cues, 0, 1);
        battlefield.Controls.Add(content, 0, 2);
        battlefield.Controls.Add(Section("Your hand", _hand), 0, 3);
        battlefield.Controls.Add(_recent, 0, 4);
        var details = Grid(2);
        details.AutoSize = true;
        details.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        details.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        details.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _inspect.MinimumSize = new Size(0, 122);
        _history.MinimumSize = new Size(0, 105);
        details.Controls.Add(_inspect, 0, 0);
        details.Controls.Add(_history, 1, 0);
        battlefield.Controls.Add(details, 0, 5);
        _matchArea.Controls.Add(battlefield);
        var matchRow = new Panel { Dock = DockStyle.Fill };
        matchRow.Controls.Add(_matchArea);
        matchRow.Controls.Add(_handoff);
        root.Controls.Add(matchRow, 0, 3);
        root.Controls.Add(_message, 0, 4);
        return root;
    }

    private Task StartMatchAsync() => CanReplace()
        ? _controller.StartAsync((DeckList)_playerDeck.SelectedItem!, (DeckList)_opponentDeck.SelectedItem!,
            ((PlayMode)_mode.SelectedItem!).Controller)
        : Task.CompletedTask;

    private bool CanReplace() => (!_controller.HasActiveMatch || _confirmReplacement()) && !_controller.Closing;

    private bool ConfirmReplacement() => MessageBox.Show(this,
        "Replace the current match? Unsaved progress will be lost.", Text,
        MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    private bool ConfirmEndTurn() => MessageBox.Show(this,
        "End your turn with the current board and hand?", "End turn",
        MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    private async Task SaveMatchAsync()
    {
        if (_pickSaveFile(_controller.Seed) is { } path && !_controller.Closing)
            await _controller.SaveAsync(path);
    }

    private string? PickSaveFile(long seed)
    {
        using var dialog = new SaveFileDialog { Filter = MatchFiles, DefaultExt = "pocketmatch", FileName = $"match-{seed}" };
        return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
    }

    private string? PickMatchFile()
    {
        using var dialog = new OpenFileDialog { Filter = MatchFiles };
        return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
    }

    private async Task LoadMatchAsync()
    {
        if (_pickMatchFile() is { } path && CanReplace())
            await _controller.RestoreAsync(path);
    }

    private async Task OpenReplayAsync()
    {
        if (_pickMatchFile() is not { } path || _controller.Closing) return;
        var (recording, viewer) = await _controller.ReadReplayAsync(path);
        if (_controller.Closing) return;
        ShowReplay(recording, viewer);
    }

    private async Task OpenFinishedReplayAsync()
    {
        if (await _controller.ReadFinishedMatchAsync() is { } match && !_controller.Closing)
            ShowReplay(match.Recording, match.Viewer);
    }

    private void ShowReplay(RecordedGame recording, string viewer)
    {
        using var replay = new ReplayForm(recording, _ruleset, _cards, viewer, _artwork);
        replay.ShowDialog(this);
    }

    private void Render()
    {
        _rendering = true;
        _layout.SuspendLayout();
        try
        {
            var update = _controller.Presentation;
            _matchArea.Visible = _controller.NextViewer == null;
            _handoff.Visible = _controller.NextViewer != null;
            _handoffText.Text = _controller.NextViewer is { } next ? $"Pass the device to {next}. Select Ready to reveal your hand." : "";
            _playerBoard.ShowBoard(update?.Player, update?.Stadium, row => CardCue(update?.Decision, row, ownBoard: true));
            _opponentBoard.ShowBoard(update?.Opponent, null, row => CardCue(update?.Decision, row, ownBoard: false));
            _hand.ShowHand(update?.Hand, row => CardCue(update?.Decision, row, ownBoard: false));
            _opponentSummary.Text = BoardSummary(update?.Opponent);
            _playerSummary.Text = BoardSummary(update?.Player);
            _boardDetails.SetToolTip(_opponentSummary, _opponentSummary.Text);
            _boardDetails.SetToolTip(_playerSummary, _playerSummary.Text);
            _context.ShowActions(update?.Decision, []);
            _inspect.ShowCard(null);
            _history.ShowSnapshot(update?.Events.Rows ?? []);
            _recent.Text = "";
            _turn.Text = "";
            _decision.ShowUpdate(update, _controller.Faulted);
            _cues.ShowMatch(update, animate: !_reduceMotion.Checked && Form.ActiveForm == this);
            _resultBar.Visible = update?.Result != null;
            _result.Text = update?.Result is { } result ? MatchRenderer.Result(result) : "";
            if (update == null) return;

            _turn.Text = MatchRenderer.Turn(update, _controller.Seed);
            _recent.Text = update.Events.Recent;
        }
        finally
        {
            _layout.ResumeLayout();
            _rendering = false;
        }
    }

    private void UpdateControls()
    {
        bool blocked = _controller.Busy || _controller.Closing;
        _start.Enabled = _load.Enabled = _replay.Enabled = !blocked;
        _save.Enabled = !blocked && _controller.CanSave;
        _saveState.Text = _save.Enabled
            ? _controller.Presentation?.Result != null ? "Completed match can be saved" : "Save available at this decision"
            : _controller.HasActiveMatch && blocked && !_controller.Closing ? "Save available at the next decision" : "";
        _replayResult.Enabled = !blocked && _controller.Presentation?.Result != null;
        _thinkingTimer.Enabled = blocked && !_controller.Closing;
        RefreshThinking();
        _ready.Enabled = !blocked && _controller.NextViewer != null;
        _decision.SetBlocked(blocked);
        _context.SetBlocked(blocked);
        string? refusal = _controller.DecisionRefusal;
        _decision.ShowRefusal(refusal);
        _message.Text = _controller.Message;
        if (refusal == null) _focusedRefusal = null;
        if (blocked) return;

        if (_controller.NextViewer != null) _ready.Select();
        else if (_controller.Presentation?.Decision is { } decision
            && (!ReferenceEquals(_focusedDecision, decision) || _focusedRefusal != refusal))
        {
            _focusedDecision = decision;
            _focusedRefusal = refusal;
            _decision.FocusDecision();
        }
    }

    private void RefreshThinking() => _thinking.Visible = _controller.IsAiThinking;

    private void SelectCard(BattlefieldCardList list)
    {
        if (_rendering) return;
        _rendering = true;
        try
        {
            foreach (var other in new BattlefieldCardList[] { _hand, _playerBoard, _opponentBoard })
                if (other != list) other.ClearSelected();
        }
        finally { _rendering = false; }

        var row = list.Selection;
        if (_inspectToggle.Checked) _inspect.ShowCard(row?.Card);
        _decision.SelectHandCard(list == _hand ? row?.Card?.InstanceId : null);
        var request = _controller.Presentation?.Decision;
        _context.ShowActions(request, row == null ? [] : CardActions(request, row, ownBoard: list == _playerBoard),
            hasSelection: row?.Card != null || row?.IsSlot == true);
        _playerBoard.Invalidate();
        _opponentBoard.Invalidate();
    }

    private CardPresentation? SelectedCard => (_hand.Selection ?? _playerBoard.Selection ?? _opponentBoard.Selection)?.Card;

    private bool IsTarget(CardRow row, bool ownBoard)
    {
        if (!row.IsSlot || _controller.Presentation?.Decision is not { } request) return false;
        if (request.Choice != null) return row.Cue == "Choice";
        var source = _hand.Selection?.Card ?? _playerBoard.Selection?.Card ?? _opponentBoard.Selection?.Card;
        if (source == null) return false;
        return request.Actions.Any(action => action.SourceCardId == source.InstanceId &&
            (row.Card is { } target ? action.TargetCardId == target.InstanceId : ownBoard && row.IsNextBench && action.TargetsEmptyBench));
    }

    private static ActionPresentation[] CardActions(DecisionPresentation? request, CardRow row, bool ownBoard) =>
        request?.Actions.Where(action => row.Card is { } card
            ? action.SourceCardId == card.InstanceId || action.TargetCardId == card.InstanceId
            : ownBoard && row.IsNextBench && action.TargetsEmptyBench).ToArray() ?? [];

    private static string? CardCue(DecisionPresentation? request, CardRow row, bool ownBoard)
    {
        if (row.IsDetail || request == null) return null;
        if (row.Card is { } card)
        {
            if (request.Opening?.Candidates.Any(candidate => candidate.InstanceId == card.InstanceId) == true)
                return "Opening candidate";
            if (request.Choice is { } choice && (choice.Candidates.Any(candidate => candidate.CardId == card.InstanceId)
                || choice.Options.Any(option => option.CardId == card.InstanceId))) return "Choice";
            if (request.Actions.Any(action => action.TargetCardId == card.InstanceId)) return "Action target";
        }
        if (row.IsNextBench) return null;
        return CardActions(request, row, ownBoard).Length > 0 ? "Actions" : null;
    }

    private HandDrag? StartCardDrag(string cardId)
    {
        var request = _controller.Presentation?.Decision;
        return !_controller.Busy && !_controller.Closing && request != null
            && request.Actions.Any(action => action.HandCardId == cardId && (action.TargetCardId != null || action.TargetsEmptyBench))
            ? new HandDrag(request, cardId) : null;
    }

    private ActionPresentation[] DropActions(HandDrag drag, CardRow row)
    {
        if (_controller.Busy || _controller.Closing || !row.IsSlot
            || !ReferenceEquals(_controller.Presentation?.Decision, drag.Request)) return [];
        return drag.Request.Actions.Where(action => action.HandCardId == drag.CardId && (row.Card is { } target
            ? action.TargetCardId == target.InstanceId
            : row.IsNextBench && action.TargetsEmptyBench)).ToArray();
    }

    private async Task DropCardAsync(HandDrag drag, CardRow row)
    {
        var actions = DropActions(drag, row);
        if (actions.Length == 1) await SubmitDecisionAsync(drag.Request, new SelectActionIntent(actions[0].Index));
        else if (actions.Length > 1)
        {
            _context.ShowActions(drag.Request, actions, hasSelection: true);
            _context.FocusActions();
        }
    }

    private Task SubmitDecisionAsync(DecisionPresentation request, MatchIntent intent) => _controller.RunAsync(() =>
    {
        if (ReferenceEquals(request, _controller.Presentation?.Decision) && intent is SelectActionIntent selection
            && request.Actions.Any(action => action.Index == selection.Index && action.ConfirmsEndTurn) && !_confirmEndTurn())
            return Task.CompletedTask;
        return _controller.SubmitIntentAsync(request, intent);
    });

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) =>
        FocusBattlefieldArea(keyData) || base.ProcessCmdKey(ref msg, keyData);

    internal bool FocusBattlefieldArea(Keys key)
    {
        if (_controller.Presentation == null || !_matchArea.Visible || _controller.Busy || _controller.Closing) return false;
        switch (key)
        {
            case Keys.F2: return _hand.Focus();
            case Keys.F3: return _playerBoard.Focus();
            case Keys.F4: return _context.FocusActions();
            case Keys.F5: _decision.FocusDecision(); return true;
            case Keys.F6: _inspectToggle.Checked = !_inspectToggle.Checked; return true;
            case Keys.F7:
                _historyToggle.Checked = !_historyToggle.Checked;
                if (_historyToggle.Checked) _history.Focus();
                return true;
            default: return false;
        }
    }

    private void FitMessage() => _message.MaximumSize = new Size(Math.Max(1, ClientSize.Width - 26), 0);

    private async void OnClosing(object? sender, FormClosingEventArgs e)
    {
        if (_shutdownComplete) return;
        e.Cancel = true;
        if (_controller.Closing) return;
        await _controller.CloseAsync();
        _shutdownComplete = true;
        if (!IsDisposed) BeginInvoke(Close);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _controller.ViewChanged -= Render;
            _controller.CommandStateChanged -= UpdateControls;
            _thinkingTimer.Dispose();
            _boardDetails.Dispose();
            _turn.Font.Dispose();
        }
        base.Dispose(disposing);
    }

    private static ComboBox DeckPicker() => new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 235 };
    private static Label Caption(string title) => new() { Text = title, AutoSize = true, Padding = new Padding(0, 5, 0, 0) };
    internal static TableLayoutPanel Grid(int columns) => new() { Dock = DockStyle.Fill, ColumnCount = columns };
    internal static string BoardSummary(PlayerBoardPresentation? board) => board == null ? "" :
        $"{board.PlayerId}   ·   {board.Points} points   ·   Hand {board.HandCount}   ·   Deck {board.DeckCount}   ·   Discard {board.Discard.Length}"
        + $"   ·   Energy Zone {board.EnergyZone.Next ?? "—"}   ·   Queue {MatchRenderer.Join(board.EnergyZone.Queue)}"
        + $"   ·   Energy discard {MatchRenderer.Join(board.EnergyZone.Discard)}"
        + (board.StandingEffects.IsEmpty ? "" : $"   ·   {MatchRenderer.Join(board.StandingEffects)}");

    internal static Control BoardSection(string title, Label summary, Control board)
    {
        var layout = Grid(1);
        summary.AutoSize = false;
        summary.Dock = DockStyle.Fill;
        summary.AutoEllipsis = true;
        summary.Height = summary.Font.Height + 2;
        summary.AccessibleName = $"{title} summary";
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(summary, 0, 0);
        layout.Controls.Add(board, 0, 1);
        return Section(title, layout);
    }
    internal static GroupBox Section(string title, Control content)
    {
        var box = new GroupBox { Text = title, Dock = DockStyle.Fill, Padding = new Padding(8) };
        box.Controls.Add(content);
        return box;
    }
}
