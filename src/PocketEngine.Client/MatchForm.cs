using PocketEngine.App;
using PocketEngine.App.Presentation;
using Microsoft.Win32;
using System.Diagnostics;

namespace PocketEngine.Client;

internal sealed class MatchForm : Form
{
    private const string MatchFiles = "Pocket Engine match (*.pocketmatch)|*.pocketmatch|All files (*.*)|*.*";

    private readonly MatchController _controller;
    private readonly ICardArtwork? _artwork;
    private readonly ViewPublicationGate _publications = new();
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
    private readonly Button _retry = new() { Name = "RetryOperation", Text = "&Retry", AutoSize = true, Visible = false };
    private readonly Button _load = new() { Name = "ResumeMatch", Text = "&Resume match…", AutoSize = true };
    private readonly Button _replay = new() { Name = "OpenReplay", Text = "Open re&play…", AutoSize = true };
    private readonly Label _turn = new()
    {
        Name = "MatchTurn", AutoSize = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter,
        BackColor = SystemColors.Control, ForeColor = SystemColors.ControlText, Padding = new Padding(4),
    };
    private readonly Label _message = new() { Name = "MatchMessage", AutoSize = true, Padding = new Padding(0, 5, 0, 5) };
    private readonly Label _saveState = Caption("");
    private readonly Label _thinking = new() { Name = "AiThinking", Text = "AI is thinking…", AutoSize = true, Visible = false, Padding = new Padding(0, 5, 0, 0) };
    private readonly System.Windows.Forms.Timer _thinkingTimer = new() { Interval = 100 };
    private readonly CheckBox _reduceMotion = new() { Name = "ReduceMotion", Text = "Reduce motion", AutoSize = true, Padding = new Padding(0, 2, 0, 0) };
    private readonly Button _systemMotion = new() { Name = "UseSystemMotion", Text = "Use system motion", AutoSize = true };
    private readonly Func<bool> _readSystemReduceMotion;
    private readonly Func<Task> _closeMatch;
    private readonly Action<Exception, string> _reportError;
    private bool _motionOverride;
    private bool _applyingSystemMotion;
    private Task? _shutdownTask;
    private readonly PlayerBoardControl _opponentBoard;
    private readonly PlayerBoardControl _playerBoard;
    private readonly HandControl _hand = new();
    private readonly ContextualActionPanel _context = new();
    private readonly CheckBox _allMoves = new() { Name = "ShowLegalActions", Text = "All &moves (F5)", Appearance = Appearance.Button, AutoSize = true };
    private readonly Button _endTurn = new() { Name = "EndTurn", Text = "&End turn", AutoSize = true };
    private readonly Label _trainerZone = new()
    {
        Name = "TrainerDropZone", Text = "Drop Trainer here", AccessibleName = "Trainer zone. Drop an Item, Supporter, or Stadium here",
        AutoSize = true, AllowDrop = true, BorderStyle = BorderStyle.FixedSingle, Padding = new Padding(6),
    };
    private readonly ColumnStyle _decisionColumn = new(SizeType.Absolute, 0);
    private readonly GroupBox _decisionDrawer;
    private readonly GroupBox _cardMoves;
    private readonly BattlefieldMat _boards = new();
    private readonly ToolTip _turnDetails = new();
    private readonly HistoryList _history = new();
    private readonly Label _recent = new() { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(3) };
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
    private DecisionPresentation? EnergyRequest => _controller.Interaction.EnergyTargeting ? _controller.Presentation?.Decision : null;
    private BattlefieldDrag? BenchSource => _controller.Interaction.BenchSourceId is { } id && _controller.Presentation?.Decision is { } decision
        ? new BattlefieldDrag(decision, id) : null;
    private bool _shutdownComplete;
    private DecisionToken? _focusedDecisionToken;
    private string? _focusedRefusal;
    private readonly BattlefieldCardList[] _cardLists;

    private sealed record PlayMode(string Label, SeatController Controller)
    {
        public override string ToString() => Label;
    }

    public MatchForm(ContentCatalog content, Func<long>? nextSeed = null,
        Func<string?>? pickMatchFile = null, Func<bool>? confirmReplacement = null, MatchController? controller = null,
        Func<long, string?>? pickSaveFile = null, Func<bool>? confirmEndTurn = null, ICardArtwork? artwork = null,
        Func<bool>? readSystemReduceMotion = null, Func<Task>? closeMatch = null, Action<Exception, string>? reportError = null)
    {
        var decks = content.Decks;
        _pickMatchFile = pickMatchFile ?? PickMatchFile;
        _pickSaveFile = pickSaveFile ?? PickSaveFile;
        _confirmReplacement = confirmReplacement ?? ConfirmReplacement;
        _confirmEndTurn = confirmEndTurn ?? ConfirmEndTurn;
        _controller = controller ?? content.CreateController(nextSeed ?? Random.Shared.NextInt64);
        _readSystemReduceMotion = readSystemReduceMotion ?? WindowsMotionPreference.ReadReduceMotion;
        _closeMatch = closeMatch ?? _controller.CloseAsync;
        _reportError = reportError ?? ((error, operation) => Trace.TraceError("Client failure while {0}: {1}", operation, error));
        _artwork = artwork;
        if (artwork != null) artwork = new ViewScopedArtwork(artwork, _publications);
        _opponentBoard = new PlayerBoardControl("OpponentBoard", "Opponent", acceptsDrops: false, benchSize: content.BenchSize);
        _playerBoard = new PlayerBoardControl("PlayerBoard", "Your", acceptsDrops: true, benchSize: content.BenchSize);
        _cardLists = [_hand, .. _playerBoard.CardLists, .. _opponentBoard.CardLists];
        foreach (var list in _cardLists) list.Metrics = _controller.ClientMetrics;
        _inspect = new CardInspector(artwork);
        _inspect.Visible = false;
        _history.Visible = false;
        _cues = new MatchCues(artwork);
        _hand.UseArtwork(artwork);
        _playerBoard.UseArtwork(artwork);
        _opponentBoard.UseArtwork(artwork);
        ApplySystemMotion();
        _saveState.Name = "SaveAvailability";
        _decision = new DecisionPanel(artwork, ReadChoiceDrag);
        var textResolver = new EnglishTextResolver(_controller.Culture);
        _decision.BindInteraction(_controller.Interaction, textResolver.Resolve);
        _decisionDrawer = Section("Decision", _decision);
        _cardMoves = Section("Card moves", _context);
        _turn.Font = new Font(Font.FontFamily, Font.SizeInPoints + 2, FontStyle.Bold);
        Text = "Pocket Engine";
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        ClientSize = new Size(1210, 780);
        MinimumSize = new Size(980, 640);
        StartPosition = FormStartPosition.CenterScreen;
        _playerDeck.DisplayMember = _opponentDeck.DisplayMember = nameof(DeckHandle.DisplayName);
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
        _controller.Interaction.Changed += UpdateControls;
        _start.Click += async (_, _) => await _controller.RunAsync(StartMatchAsync);
        _save.Click += async (_, _) => await _controller.RunAsync(SaveMatchAsync);
        _retry.Click += async (_, _) => await _controller.RunAsync(_controller.RecoverAsync);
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
        _boards.StadiumSelected += card => SelectCard(null, new CardRow(card.Name, card));
        _reduceMotion.CheckedChanged += (_, _) =>
        {
            if (!_applyingSystemMotion) _motionOverride = true;
            _systemMotion.Enabled = _motionOverride;
            _reduceMotion.AccessibleDescription = _motionOverride ? "Application override; system changes will not change this preference" : "Following system animation effects";
            _cues.Clear();
        };
        _systemMotion.Click += (_, _) => { _motionOverride = false; ApplySystemMotion(); };
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        Shown += (_, _) => RefreshSystemMotionPreference();
        Deactivate += (_, _) => _cues.Clear();
        _thinkingTimer.Tick += (_, _) => RefreshThinking();
        _ready.Click += async (_, _) => await _controller.RunAsync(_controller.RevealAsync);
        _decision.Submitted += async (decision, intent) => await SubmitDecisionAsync(decision, intent);
        _context.Submitted += async (decision, intent) => await SubmitDecisionAsync(decision, intent);
        _allMoves.CheckedChanged += (_, _) => UpdateDecisionDrawer();
        _endTurn.Click += async (_, _) =>
        {
            if (_controller.Presentation?.Decision is { } request &&
                request.Actions.FirstOrDefault(action => action.Role == ActionRole.EndTurn) is { } end)
                await SubmitDecisionAsync(request, new SelectActionIntent(end.Id));
        };
        _hand.BeginCardDrag = StartCardDrag;
        _hand.IsInChoiceTray = _decision.IsInTray;
        _playerBoard.IsInChoiceTray = _opponentBoard.IsInChoiceTray = _decision.IsInTray;
        _hand.MouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Left && _hand.CardAt(e.Location)?.Card is { } card)
            {
                SetEnergyTargeting(null);
                SetBenchSource(card.InstanceId);
            }
        };
        var energyToken = _playerBoard.EnergyToken!;
        energyToken.BeginDrag = StartEnergyDrag;
        energyToken.DragStarted = drag => SetEnergyTargeting(drag.Request);
        energyToken.DragEnded = drag =>
        {
            if ((EnergyRequest?.Token == drag.Request.Token)) SetEnergyTargeting(null);
        };
        energyToken.Click += (_, _) =>
        {
            var request = StartEnergyDrag()?.Request;
            SetEnergyTargeting((request?.Token == EnergyRequest?.Token) ? null : request);
        };
        _playerBoard.ReadDrag = data => _hand.ReadDrag(data) ?? energyToken.ReadDrag(data);
        _playerBoard.CanDropCard = (drag, row) => CanDropOpening(drag, row) || DropActions(drag, row).Length > 0;
        _playerBoard.CardDropped = async (drag, row) => await DropCardAsync(drag, row);
        _playerBoard.DropRejected = _opponentBoard.DropRejected = drag => _controller.Interaction.Explain(
            _controller.Busy || _controller.InputBlocked ? "interaction.busy"
            : drag.Request.Token != _controller.Presentation?.Decision?.Token ? "interaction.stale" : "interaction.no-offer");
        _playerBoard.DirectMove = DirectMove;
        _trainerZone.DragEnter += TrainerDragOver;
        _trainerZone.DragOver += TrainerDragOver;
        _trainerZone.DragDrop += async (_, e) =>
        {
            if (_hand.ReadDrag(e.Data) is { } drag) await PlayTrainerDropAsync(drag);
        };
        _decision.DraftChanged += async () =>
        {
            if (_rendering) return;
            _hand.Invalidate();
            InvalidateBoardTargets();
            await RefreshDraftAsync();
        };
        _decision.OpeningPreviewChanged += () =>
        {
            if (!_rendering) ShowOpeningDraft();
        };
        foreach (var list in _cardLists)
        {
            list.SelectedIndexChanged += (_, _) => SelectCard(list, list.Selection);
            if (list is BoardCardList || list == _hand)
                list.MouseClick += (_, e) =>
                {
                    if (e.Button == MouseButtons.Left && list.CardAt(e.Location)?.Card is { } card)
                        _decision.PickCard(card.InstanceId);
                };
            list.DoubleClick += (_, _) =>
            {
                if (list.Selection?.Card is { } card && _decision.FocusCard(card.InstanceId)) return;
                FocusCardMoves();
            };
            list.KeyDown += (_, e) =>
            {
                if (e.KeyCode != Keys.Enter || e.Modifiers != Keys.None || list.Selection is not { } row) return;
                e.Handled = e.SuppressKeyPress = true;
                if (list is BoardCardList && _playerBoard.CardLists.Contains(list) && DirectMove(row) is { } move)
                {
                    move();
                    return;
                }
                if (row.Card is { } card && (_decision.PickCard(card.InstanceId) || _decision.FocusCard(card.InstanceId))) return;
                FocusCardMoves();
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
        files.Controls.AddRange([_save, _load, _replay, _retry, _inspectToggle, _historyToggle, _saveState, _thinking, _reduceMotion, _systemMotion]);

        var content = Grid(2);
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        content.ColumnStyles.Add(_decisionColumn);
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _boards.AddBoards(_opponentBoard, _turn, _playerBoard);
        content.Controls.Add(_boards, 0, 0);
        var drawer = new Panel { Dock = DockStyle.Fill };
        drawer.Controls.AddRange([_decisionDrawer, _cardMoves]);
        content.Controls.Add(drawer, 1, 0);

        var root = _layout;
        root.Padding = new Padding(10);
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(toolbar, 0, 0);
        root.Controls.Add(files, 0, 1);
        _handoff.Controls.AddRange([_handoffText, _ready]);
        var battlefield = Grid(1);
        battlefield.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        battlefield.RowStyles.Add(new RowStyle(SizeType.Absolute, _cues.Height));
        battlefield.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        battlefield.RowStyles.Add(new RowStyle(SizeType.Absolute, 136));
        battlefield.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        battlefield.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _resultBar.Controls.AddRange([_result, _showHistory, _replayResult]);
        battlefield.Controls.Add(_resultBar, 0, 0);
        battlefield.Controls.Add(_cues, 0, 1);
        battlefield.Controls.Add(content, 0, 2);
        battlefield.Controls.Add(Section("Your hand", _hand), 0, 3);
        var commands = Grid(2);
        commands.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        commands.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        commands.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var moveButtons = new FlowLayoutPanel { Anchor = AnchorStyles.None, AutoSize = true, WrapContents = false };
        moveButtons.Controls.AddRange([_trainerZone, _allMoves, _endTurn]);
        commands.Controls.Add(_recent, 0, 0);
        commands.Controls.Add(moveButtons, 1, 0);
        battlefield.Controls.Add(commands, 0, 4);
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
        root.Controls.Add(matchRow, 0, 2);
        root.Controls.Add(_message, 0, 3);
        return root;
    }

    private Task StartMatchAsync() => CanReplace()
        ? _controller.StartAsync((DeckHandle)_playerDeck.SelectedItem!, (DeckHandle)_opponentDeck.SelectedItem!,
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
        var scope = _controller.ViewScope;
        var replay = await _controller.OpenReplayAsync(path);
        if (_controller.Closing || IsDisposed || !_publications.IsCurrent(scope) || _controller.ViewScope != scope) return;
        ShowReplay(replay);
    }

    private async Task OpenFinishedReplayAsync()
    {
        var scope = _controller.ViewScope;
        if (await _controller.OpenFinishedReplayAsync() is { } match && !_controller.Closing && !IsDisposed
            && _publications.IsCurrent(scope) && _controller.ViewScope == scope)
            ShowReplay(match);
    }

    private void ShowReplay(ReplayContent content)
    {
        using var replay = new ReplayForm(content, _artwork);
        replay.ShowDialog(this);
    }

    private void Render()
    {
        if (IsDisposed || Disposing) return;
        if (InvokeRequired) throw new InvalidOperationException("Apply publications on the UI thread.");
        if (_controller.Closing)
        {
            // Retired views cannot apply art/completions. Dispose will release controls and owned images;
            // rebuilding an empty battlefield here would force layout while the window is closing.
            _publications.Dispose();
            _inspect.ShowCard(null);
            _thinkingTimer.Stop();
            Enabled = false;
            Hide();
            return;
        }
        _publications.Reset(_controller.ViewScope);
        var publication = _controller.Presentation;
        if (publication != null && !_publications.TryApply(publication)) return;
        using var timing = _controller.ClientMetrics?.Measure("ui.render_layout") ?? default;
        _rendering = true;
        _layout.SuspendLayout();
        try
        {
            var update = _controller.Presentation;
            _trainerZone.BackColor = SystemColors.Control;
            _matchArea.Visible = _controller.NextViewer == null;
            _handoff.Visible = _controller.NextViewer != null;
            _handoffText.Text = _controller.NextViewer is { } next ? $"Pass the device to {next}. Select Ready to reveal your hand." : "";
            _playerBoard.ShowBoard(update?.Player, row => CardCue(update?.Decision, row, ownBoard: true));
            _opponentBoard.ShowBoard(update?.Opponent, row => CardCue(update?.Decision, row, ownBoard: false));
            _boards.ShowStadium(update?.Stadium);
            _hand.ShowHand(update?.Hand, row => CardCue(update?.Decision, row, ownBoard: false));
            foreach (var list in _cardLists)
            {
                int selectedIndex = list.Items.Cast<CardRow>().ToList().FindIndex(row => !row.IsDetail && row.Card?.InstanceId == _controller.Interaction.SelectedSourceId);
                if (selectedIndex >= 0) list.SelectedIndex = selectedIndex;
            }
            var selected = SelectedCard;
            ShowCardMoves(update?.Decision, selected?.Name, selected == null ? [] : update!.Decision?.Actions.Where(action => action.SourceCardId == selected.InstanceId).ToArray() ?? []);
            _inspect.ShowCard(SelectedCard);
            _history.ShowSnapshot(update?.Events.Rows ?? []);
            _recent.Text = "";
            _turn.Text = "";
            _turnDetails.SetToolTip(_turn, null);
            _decision.ShowUpdate(update, _controller.Faulted);
            ShowOpeningDraft();
            RefreshEnergyToken();
            if (update == null || update.Result != null) _allMoves.Checked = false;
            UpdateDecisionDrawer();
            _cues.ShowMatch(update, animate: !_reduceMotion.Checked && Form.ActiveForm == this);
            _resultBar.Visible = update?.Result != null;
            _result.Text = update?.Result is { } result ? MatchRenderer.Result(result) : "";
            if (update == null) return;

            _turn.Text = update.Result is { } outcome ? MatchRenderer.Result(outcome)
                : update.Turn.Status == MatchStatusView.Setup ? $"Opening placement · First turn: {update.Turn.FirstPlayerId}"
                : $"Turn {update.Turn.Number} · "
                    + (update.Turn.ActivePlayerId == update.ViewerId ? "Your turn" : $"{update.Turn.ActivePlayerId}'s turn")
                    + $" · {update.Turn.Phase}";
            _turnDetails.SetToolTip(_turn, MatchRenderer.Turn(update, _controller.Seed));
            _recent.Text = update.Events.Recent.Length == 0 && update.Decision is { Opening: null, Choice: null }
                ? "Select a card to see its moves."
                : update.Events.Recent;
            if (update.IsStale) _turn.Text = "View out of date — gameplay input paused";
        }
        finally
        {
            _layout.ResumeLayout();
            _rendering = false;
        }
        _ = RefreshDraftAsync(retainModel: true);
    }

    private void UpdateControls()
    {
        if (IsDisposed || Disposing) return;
        if (_controller.Closing) { Render(); return; }
        bool blocked = _controller.Busy || _controller.Closing;
        bool inputBlocked = blocked || _controller.InputBlocked;
        _retry.Visible = _controller.CanRetry;
        _retry.Enabled = !blocked && _controller.CanRetry;
        _retry.Text = _controller.ProjectionStale ? "&Retry view" : "&Continue";
        _start.Enabled = _load.Enabled = _replay.Enabled = !blocked;
        _save.Enabled = !blocked && _controller.CanSave;
        _saveState.Text = _save.Enabled
            ? _controller.Presentation?.Result != null ? "Completed match can be saved" : "Save available at this decision"
            : _controller.HasActiveMatch && blocked && !_controller.Closing ? "Save available at the next decision" : "";
        _replayResult.Enabled = !blocked && _controller.Presentation?.Result != null;
        _thinkingTimer.Enabled = blocked && !_controller.Closing;
        RefreshThinking();
        _ready.Enabled = !inputBlocked && _controller.NextViewer != null;
        _decision.SetBlocked(inputBlocked);
        _context.SetBlocked(inputBlocked);
        RefreshEnergyToken();
        _allMoves.Enabled = !inputBlocked && _controller.Presentation?.Decision is { Opening: null, Choice: null };
        _endTurn.Enabled = !inputBlocked && _controller.Presentation?.Decision?.Actions.Any(action => action.Role == ActionRole.EndTurn) == true;
        string? refusal = _controller.DecisionRefusal;
        _decision.ShowRefusal(refusal, _controller.LastOutcome?.Validation);
        UpdateDecisionDrawer();
        _message.Text = _controller.Message;
        _message.Visible = _message.Text.Length > 0;
        if (refusal == null) _focusedRefusal = null;
        if (inputBlocked) return;

        if (_controller.NextViewer != null) _ready.Select();
        else if (_controller.Presentation?.Decision is { } decision
            && (!(_focusedDecisionToken == decision.Token) || _focusedRefusal != refusal))
        {
            _focusedDecisionToken = decision.Token;
            _focusedRefusal = refusal;
            if (_decisionDrawer.Visible) _decision.FocusDecision();
            else if (!_matchArea.ContainsFocus) _hand.Select();
        }
    }

    private void RefreshThinking() => _thinking.Visible = _controller.IsAiThinking;

    private void UpdateDecisionDrawer()
    {
        var request = _controller.Presentation?.Decision;
        bool required = request is { Opening: not null } or { Choice: not null };
        bool ordinary = request is { Opening: null, Choice: null };
        bool showDecision = required || ordinary && (_allMoves.Checked || _controller.DecisionRefusal != null);
        bool inPlay = _controller.Presentation?.Turn.Status == MatchStatusView.InProgress;
        bool showCardMoves = inPlay && !showDecision;
        _decisionDrawer.Text = required ? "Your decision" : "All moves";
        _decisionColumn.Width = showDecision || showCardMoves ? 320f * DeviceDpi / 96 : 0;
        _decisionDrawer.Visible = showDecision;
        _cardMoves.Visible = showCardMoves;
        _allMoves.Visible = ordinary;
        _endTurn.Visible = ordinary;
        _trainerZone.Visible = ordinary;
    }

    private void SelectCard(BattlefieldCardList? list, CardRow? row)
    {
        if (_rendering) return;
        _rendering = true;
        try
        {
            foreach (var other in _cardLists)
                if (other != list) other.ClearSelected();
        }
        finally { _rendering = false; }

        _controller.Interaction.SelectSource(row?.Card?.InstanceId, fromHand: list == _hand, fromBoard: list is BoardCardList);
        if (_inspectToggle.Checked) _inspect.ShowCard(row?.Card);
        _decision.SelectHandCard(list == _hand ? row?.Card?.InstanceId : null);
        var request = _controller.Presentation?.Decision;
        ShowCardMoves(request, row?.Card?.Name,
            row == null ? [] : CardActions(request, row, ownBoard: list != null && _playerBoard.CardLists.Contains(list)));
        _trainerZone.BackColor = list == _hand && row?.Card is { } handCard
            && request?.Actions.Any(action => action.HandCardId == handCard.InstanceId && action.Role == ActionRole.PlayTrainer) == true
            ? SystemColors.Info : SystemColors.Control;
        InvalidateBoardTargets();
    }

    private CardPresentation? SelectedCard => _cardLists.SelectMany(list => list.Items.Cast<CardRow>()).Select(row => row.Card)
        .FirstOrDefault(card => card != null && card.InstanceId == _controller.Interaction.SelectedSourceId);

    private bool IsTarget(CardRow row, bool ownBoard)
    {
        if (!row.IsSlot || _controller.Presentation?.Decision is not { } request) return false;
        if (request.Choice != null) return row.Cue == "Choice";
        if (ownBoard && request.Opening != null && SelectedCard is { } basic)
            return CanDropOpening(new BattlefieldDrag(request, basic.InstanceId), row);
        if ((request.Token == EnergyRequest?.Token))
            return ownBoard && row.Card is { } recipient
                && request.Actions.Any(action => action.Role == ActionRole.AttachEnergy && action.TargetCardId == recipient.InstanceId);
        if (ownBoard && row.IsNextBench && BenchSource is { } bench && (bench.Request.Token == request.Token)) return true;
        var source = SelectedCard;
        if (source == null) return false;
        return row.Card is { } target && request.Actions.Any(action => action.SourceCardId == source.InstanceId
            && (action.TargetCardId == target.InstanceId));
    }

    internal static ActionPresentation[] CardActions(DecisionPresentation? request, CardRow row, bool ownBoard) =>
        row.Card is { } card && request != null
            ? request.Actions.Where(action => action.SourceCardId == card.InstanceId
                || (ownBoard && row.IsSlot && action.Role == ActionRole.AttachEnergy && action.TargetCardId == card.InstanceId)).ToArray()
            : [];

    private static string? CardCue(DecisionPresentation? request, CardRow row, bool ownBoard)
    {
        if (row.IsDetail || request == null) return null;
        if (row.Card is { } card)
        {
            if (request.Opening?.Candidates.Any(candidate => candidate.InstanceId == card.InstanceId) == true)
                return "Opening candidate";
            if (request.Choice is { } choice && (choice.Candidates.Any(candidate => candidate.CardId == card.InstanceId)
                || choice.Options.Any(option => option.CardId == card.InstanceId))) return "Choice";
        }
        return CardActions(request, row, ownBoard).Length > 0 ? "Actions" : null;
    }

    private void ShowCardMoves(DecisionPresentation? request, string? cardName, IReadOnlyList<ActionPresentation> actions)
    {
        _cardMoves.Text = cardName == null ? "Card moves" : $"{cardName} moves";
        _context.ShowActions(request, actions, cardName);
        UpdateDecisionDrawer();
    }

    private bool FocusCardMoves()
    {
        if (!_context.HasActions) return false;
        _allMoves.Checked = false;
        return _cardMoves.Visible && _context.FocusActions();
    }

    private BattlefieldDrag? StartCardDrag(string cardId)
    {
        var request = _controller.Presentation?.Decision;
        return !_controller.Busy && !_controller.Closing && request != null
            && (request.Actions.Any(action => action.HandCardId == cardId
                    && (action.TargetCardId != null || action.TargetsEmptyBench || action.Role == ActionRole.PlayTrainer))
                || request.Opening?.Candidates.Any(card => card.InstanceId == cardId) == true
                || _decision.CanDragCard(cardId))
            ? new BattlefieldDrag(request, cardId) : null;
    }

    private string? ReadChoiceDrag(IDataObject? data) =>
        !_controller.Busy && !_controller.Closing && !_controller.InputBlocked && _hand.ReadDrag(data) is { CardId: { } id } drag
        && (drag.Request.Token == _controller.Presentation?.Decision?.Token) && _decision.CanDragCard(id) ? id : null;

    private BattlefieldDrag? StartEnergyDrag() =>
        !_controller.Busy && !_controller.Closing && !_controller.InputBlocked && _controller.Presentation?.Decision is { } request
        && request.Actions.Any(action => action.Role == ActionRole.AttachEnergy)
            ? new BattlefieldDrag(request, null) : null;

    private void SetBenchSource(string? cardId)
    {
        if (cardId == null) _controller.Interaction.ClearBenchSource();
        else _controller.Interaction.SelectSource(cardId, fromHand: true);
        InvalidateBoardTargets();
    }

    private void SetEnergyTargeting(DecisionPresentation? request)
    {
        if ((request?.Token == EnergyRequest?.Token)) return;
        _controller.Interaction.SetEnergyTargeting(request != null);
        RefreshEnergyToken();
        InvalidateBoardTargets();
    }

    private void RefreshEnergyToken()
    {
        var energy = _controller.Presentation?.Player.EnergyZone.Next;
        bool available = StartEnergyDrag() != null;
        _playerBoard.EnergyToken!.ShowEnergy(energy, available, available && EnergyRequest != null);
    }

    private void InvalidateBoardTargets()
    {
        foreach (var boardList in _playerBoard.CardLists.Concat(_opponentBoard.CardLists)) boardList.Invalidate();
    }

    private Action? DirectMove(CardRow row)
    {
        if (_controller.Presentation?.Decision is not { } request || request.Choice != null || request.Opening != null)
            return null;
        BattlefieldDrag? drag = (EnergyRequest?.Token == request.Token) ? new BattlefieldDrag(request, null)
            : row.IsNextBench ? BenchSource : null;
        if (drag == null || DropActions(drag, row).Length != 1) return null;
        return async () => await DropCardAsync(drag, row);
    }

    private ActionPresentation[] DropActions(BattlefieldDrag drag, CardRow row)
    {
        if (_controller.Busy || _controller.Closing || _controller.InputBlocked || !row.IsSlot
            || !(_controller.Presentation?.Decision?.Token == drag.Request.Token)) return [];
        return _controller.Interaction.DropOffers(drag.Request.Token, drag.CardId, drag.IsEnergy, row.Card?.InstanceId, row.IsNextBench ? row.BenchNumber : null).ToArray();
    }

    private void ShowOpeningDraft()
    {
        if (_controller.Presentation?.Decision?.Opening is { } opening)
            _playerBoard.ShowOpening(opening, _decision.OpeningDraft);
    }

    private bool CanDropOpening(BattlefieldDrag drag, CardRow row) =>
        !_controller.Busy && !_controller.Closing && !_controller.InputBlocked && (drag.Request.Token == _controller.Presentation?.Decision?.Token)
        && drag.CardId is { } id && row.IsSlot && (row.BenchNumber == null || row.IsNextBench)
        && _decision.CanPlaceOpening(drag.Request, id, active: row.BenchNumber == null);

    private ActionPresentation? TrainerDropAction(BattlefieldDrag drag) =>
        !_controller.Busy && !_controller.Closing && !_controller.InputBlocked && (drag.Request.Token == _controller.Presentation?.Decision?.Token)
        && drag.CardId != null
            ? drag.Request.Actions.SingleOrDefault(action => action.HandCardId == drag.CardId && action.Role == ActionRole.PlayTrainer)
            : null;

    private void TrainerDragOver(object? sender, DragEventArgs e) =>
        e.Effect = _hand.ReadDrag(e.Data) is { } drag && TrainerDropAction(drag) != null
            ? DragDropEffects.Move : DragDropEffects.None;

    internal async Task PlayTrainerDropAsync(BattlefieldDrag drag)
    {
        if (TrainerDropAction(drag) is { } action)
            await SubmitDecisionAsync(drag.Request, new SelectActionIntent(action.Id));
        else _controller.Interaction.Explain("interaction.no-offer");
    }

    private async Task DropCardAsync(BattlefieldDrag drag, CardRow row)
    {
        if (CanDropOpening(drag, row))
        {
            _decision.PlaceOpening(drag.Request, drag.CardId!, active: row.BenchNumber == null);
            ShowOpeningDraft();
            return;
        }
        var actions = DropActions(drag, row);
        if (actions.Length == 1)
        {
            var action = actions[0];
            MatchIntent intent = new SelectActionIntent(action.Id);
            await SubmitDecisionAsync(drag.Request, intent);
        }
        else if (actions.Length > 1)
        {
            _controller.Interaction.Explain("interaction.ambiguous");
            var source = _hand.Items.Cast<CardRow>().SingleOrDefault(item => item.Card?.InstanceId == drag.CardId);
            if (source == null) return;
            _hand.SelectedItem = source;
            ShowCardMoves(drag.Request, source.Card!.Name, actions);
            FocusCardMoves();
        }
        else _controller.Interaction.Explain("interaction.no-offer");
    }

    private async Task RefreshDraftAsync(bool retainModel = false)
    {
        try
        {
            if (!IsDisposed && !_rendering && !_controller.Closing && _controller.Presentation?.Decision is { } decision)
            {
                if (retainModel) await _controller.RefreshDraftAsync(decision.Token, _decision.CurrentDraft);
                else await _controller.UpdateDraftAsync(decision.Token, _decision.CurrentDraft);
            }
        }
        catch (Exception error)
        {
            if (!IsDisposed && !_controller.Closing) _reportError(error, "validating the response");
        }
    }

    private Task SubmitDecisionAsync(DecisionPresentation request, MatchIntent intent) => _controller.RunAsync(() =>
    {
        if ((request.Token == _controller.Presentation?.Decision?.Token) && intent is SelectActionIntent selection
            && request.Actions.Any(action => action.Id == selection.Id && action.Role == ActionRole.EndTurn) && !_confirmEndTurn())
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
            case Keys.F3:
                if (BenchSource != null)
                    return _playerBoard.FocusBench();
                return _playerBoard.FocusSlots();
            case Keys.F8: return _playerBoard.EnergyToken!.Focus();
            case Keys.Escape when EnergyRequest != null:
                SetEnergyTargeting(null);
                return true;
            case Keys.Escape when BenchSource != null:
                SetBenchSource(null);
                return true;
            case Keys.F4: return FocusCardMoves();
            case Keys.F5:
                if (_allMoves.Visible) _allMoves.Checked = true;
                if (!_decisionDrawer.Visible) return false;
                _decision.FocusDecision();
                return true;
            case Keys.F6: _inspectToggle.Checked = !_inspectToggle.Checked; return true;
            case Keys.F7:
                _historyToggle.Checked = !_historyToggle.Checked;
                if (_historyToggle.Checked) _history.Focus();
                return true;
            default: return false;
        }
    }

    private void FitMessage() => _message.MaximumSize = new Size(Math.Max(1, ClientSize.Width - 26), 0);

    private void OnClosing(object? sender, FormClosingEventArgs e)
    {
        if (_shutdownComplete) return;
        e.Cancel = true;
        _shutdownTask ??= CloseWindowAsync();
    }

    private async Task CloseWindowAsync()
    {
        try { await _closeMatch(); }
        catch (Exception error) { ReportCloseError(error); }
        finally
        {
            _shutdownComplete = true;
            try { if (!IsDisposed && IsHandleCreated) BeginInvoke(FinishClose); }
            catch (Exception error) { ReportCloseError(error); }
        }
    }

    private void FinishClose()
    {
        try { if (!IsDisposed) Close(); }
        catch (Exception error) { ReportCloseError(error); }
    }

    private void ReportCloseError(Exception error)
    {
        try { _reportError(error, "closing the match"); }
        catch (Exception) { /* Reporting must not escape the shutdown boundary. */ }
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs args) => RefreshSystemMotionPreference();

    internal void RefreshSystemMotionPreference()
    {
        if (IsDisposed || Disposing || !IsHandleCreated) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(RefreshSystemMotionPreference); }
            catch (InvalidOperationException) when (IsDisposed || Disposing || !IsHandleCreated) { }
            return;
        }
        if (!_motionOverride) ApplySystemMotion();
    }

    private void ApplySystemMotion()
    {
        _applyingSystemMotion = true;
        try { _reduceMotion.Checked = _readSystemReduceMotion(); }
        finally { _applyingSystemMotion = false; }
        _systemMotion.Enabled = _motionOverride;
        _reduceMotion.AccessibleDescription = "Following system animation effects";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _publications.Dispose();
            _controller.ViewChanged -= Render;
            _controller.CommandStateChanged -= UpdateControls;
            _controller.Interaction.Changed -= UpdateControls;
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            _thinkingTimer.Dispose();
            _turnDetails.Dispose();
            _turn.Font.Dispose();
        }
        base.Dispose(disposing);
    }

    private static ComboBox DeckPicker() => new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 235 };
    private static Label Caption(string title) => new() { Text = title, AutoSize = true, Padding = new Padding(0, 5, 0, 0) };
    internal static TableLayoutPanel Grid(int columns) => new() { Dock = DockStyle.Fill, ColumnCount = columns };
    internal static GroupBox Section(string title, Control content)
    {
        var box = new GroupBox { Text = title, Dock = DockStyle.Fill, Padding = new Padding(8) };
        box.Controls.Add(content);
        return box;
    }
}
