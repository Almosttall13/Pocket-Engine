using PocketEngine.App;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Client;

internal sealed class MatchForm : Form
{
    private const string MatchFiles = "Pocket Engine match (*.pocketmatch)|*.pocketmatch|All files (*.*)|*.*";

    private readonly CardDatabase _cards;
    private readonly Ruleset _ruleset;
    private readonly MatchController _controller;
    private readonly MatchRenderer _renderer;
    private readonly DecisionPanel _decision;
    private readonly Func<string?> _pickMatchFile;
    private readonly Func<long, string?> _pickSaveFile;
    private readonly Func<bool> _confirmReplacement;
    private readonly ComboBox _playerDeck = DeckPicker();
    private readonly ComboBox _opponentDeck = DeckPicker();
    private readonly ComboBox _mode = new() { Name = "PlayMode", DropDownStyle = ComboBoxStyle.DropDownList, Width = 135 };
    private readonly Button _start = new() { Name = "NewMatch", Text = "&New match", AutoSize = true };
    private readonly Button _save = new() { Name = "SaveMatch", Text = "Save &game…", AutoSize = true };
    private readonly Button _load = new() { Name = "ResumeMatch", Text = "&Resume match…", AutoSize = true };
    private readonly Button _replay = new() { Name = "OpenReplay", Text = "Open re&play…", AutoSize = true };
    private readonly Label _turn = new() { Name = "MatchTurn", AutoSize = true, Padding = new Padding(0, 5, 0, 5) };
    private readonly Label _message = new() { Name = "MatchMessage", AutoSize = true, Padding = new Padding(0, 5, 0, 5) };
    private readonly ListBox _opponentBoard = CardList();
    private readonly ListBox _playerBoard = CardList("PlayerBoard");
    private readonly ListBox _hand = CardList("Hand");
    private readonly ListBox _history = CardList("History");
    private readonly Label _recent = new() { AutoSize = true, Padding = new Padding(3) };
    private readonly TextBox _inspect = new()
    {
        Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
    };
    private readonly Panel _matchArea = new() { Dock = DockStyle.Fill };
    private readonly FlowLayoutPanel _handoff = new() { Dock = DockStyle.Fill, Visible = false, FlowDirection = FlowDirection.TopDown, Padding = new Padding(20) };
    private readonly Label _handoffText = new() { AutoSize = true };
    private readonly Button _ready = new() { Name = "Ready", Text = "&Ready", AutoSize = true };
    private bool _rendering;
    private bool _shutdownComplete;
    private LocalDecision? _focusedDecision;
    private string? _focusedRefusal;

    private sealed record PlayMode(string Label, SeatController Controller)
    {
        public override string ToString() => Label;
    }

    public MatchForm(CardDatabase cards, Ruleset ruleset, IReadOnlyList<DeckList> decks, Func<long>? nextSeed = null,
        Func<string?>? pickMatchFile = null, Func<bool>? confirmReplacement = null, MatchController? controller = null,
        Func<long, string?>? pickSaveFile = null)
    {
        _cards = cards;
        _ruleset = ruleset;
        _pickMatchFile = pickMatchFile ?? PickMatchFile;
        _pickSaveFile = pickSaveFile ?? PickSaveFile;
        _confirmReplacement = confirmReplacement ?? ConfirmReplacement;
        var text = new MatchText(cards);
        _controller = controller ?? new MatchController(cards, ruleset, nextSeed ?? Random.Shared.NextInt64);
        _renderer = new MatchRenderer(text, ruleset.Board.BenchSize);
        _decision = new DecisionPanel(text);
        Text = "Pocket Engine";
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
        _ready.Click += async (_, _) => await _controller.RunAsync(_controller.RevealAsync);
        _decision.Submitted += async (decision, action) => await _controller.RunAsync(() => _controller.SubmitAsync(decision, action));
        _decision.DraftChanged += () =>
        {
            if (!_rendering) _controller.ClearDecisionRefusal();
        };
        foreach (var list in new[] { _opponentBoard, _playerBoard, _hand })
            list.SelectedIndexChanged += (_, _) =>
            {
                if (_rendering) return;
                if (list.SelectedItem is CardRow { Key: not null } row) _inspect.Text = _renderer.Inspect(row);
                if (list == _hand) _decision.SelectHandCard((list.SelectedItem as CardRow)?.Card?.InstanceId);
            };
        FormClosing += OnClosing;
        UpdateControls();
    }

    private Control BuildLayout()
    {
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        toolbar.Controls.AddRange([Caption("Play &mode"), _mode, Caption("Player 1 deck"), _playerDeck, Caption("Player 2 deck"), _opponentDeck, _start]);
        var files = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        files.Controls.AddRange([_save, _load, _replay]);

        var content = Grid(3);
        foreach (int width in new[] { 35, 35, 30 }) content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, width));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var boards = Grid(1);
        boards.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        boards.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        boards.Controls.Add(Section("Opponent board and discard", _opponentBoard), 0, 0);
        boards.Controls.Add(Section("Your board and discard", _playerBoard), 0, 1);
        content.Controls.Add(boards, 0, 0);

        var cards = Grid(1);
        cards.RowStyles.Add(new RowStyle(SizeType.Percent, 38));
        cards.RowStyles.Add(new RowStyle(SizeType.Percent, 62));
        cards.Controls.Add(Section("Your hand", _hand), 0, 0);
        cards.Controls.Add(Section("Card details", _inspect), 0, 1);
        content.Controls.Add(cards, 1, 0);
        content.Controls.Add(Section("Decisions and legal actions", _decision), 2, 0);

        var root = Grid(1);
        root.Padding = new Padding(10);
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(toolbar, 0, 0);
        root.Controls.Add(files, 0, 1);
        root.Controls.Add(_turn, 0, 2);
        _handoff.Controls.AddRange([_handoffText, _ready]);
        var matchLayout = Grid(1);
        matchLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 76));
        matchLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 24));
        var historyLayout = Grid(1);
        historyLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        historyLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        historyLayout.Controls.Add(_recent, 0, 0);
        historyLayout.Controls.Add(_history, 0, 1);
        matchLayout.Controls.Add(content, 0, 0);
        matchLayout.Controls.Add(Section("Match history", historyLayout), 0, 1);
        _matchArea.Controls.Add(matchLayout);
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
        using var replay = new ReplayForm(recording, _ruleset, _cards, viewer);
        replay.ShowDialog(this);
    }

    private void Render()
    {
        _rendering = true;
        try
        {
            var update = _controller.Update;
            _matchArea.Visible = _controller.NextViewer == null;
            _handoff.Visible = _controller.NextViewer != null;
            _handoffText.Text = _controller.NextViewer is { } next ? $"Pass the device to {next}. Select Ready to reveal your hand." : "";
            _playerBoard.Items.Clear();
            _opponentBoard.Items.Clear();
            _hand.Items.Clear();
            _inspect.Clear();
            _history.Items.Clear();
            _recent.Text = "";
            _turn.Text = "";
            _decision.ShowUpdate(update, _controller.Faulted);
            if (update is not { View: var view }) return;

            string viewer = view.ViewerId!;
            _turn.Text = MatchRenderer.Turn(view, _controller.Seed);
            _opponentBoard.Items.AddRange(_renderer.Board(view, view.OpponentOf(viewer)));
            _playerBoard.Items.AddRange(_renderer.Board(view, view.Player(viewer)));
            _hand.Items.AddRange(_renderer.Hand(view));
            if (_controller.VisibleHistory is { } history)
            {
                _history.Items.AddRange(history.Entries.ToArray());
                if (_history.Items.Count > 0) _history.TopIndex = _history.Items.Count - 1;
                _recent.Text = history.Recent;
            }
        }
        finally { _rendering = false; }
    }

    private void UpdateControls()
    {
        bool blocked = _controller.Busy || _controller.Closing;
        _start.Enabled = _load.Enabled = _replay.Enabled = !blocked;
        _save.Enabled = !blocked && _controller.CanSave;
        _ready.Enabled = !blocked && _controller.NextViewer != null;
        _decision.SetBlocked(blocked);
        string? refusal = _controller.DecisionRefusal;
        _decision.ShowRefusal(refusal);
        _message.Text = _controller.Message;
        if (refusal == null) _focusedRefusal = null;
        if (blocked) return;

        if (_controller.NextViewer != null) _ready.Select();
        else if (_controller.Update?.Decision is { } decision
            && (!ReferenceEquals(_focusedDecision, decision) || _focusedRefusal != refusal))
        {
            _focusedDecision = decision;
            _focusedRefusal = refusal;
            _decision.FocusDecision();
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

    private static ComboBox DeckPicker() => new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 235 };
    private static ListBox CardList(string name = "") => new() { Name = name, Dock = DockStyle.Fill, HorizontalScrollbar = true, IntegralHeight = false };
    private static Label Caption(string title) => new() { Text = title, AutoSize = true, Padding = new Padding(0, 5, 0, 0) };
    private static TableLayoutPanel Grid(int columns) => new() { Dock = DockStyle.Fill, ColumnCount = columns };
    private static GroupBox Section(string title, Control content)
    {
        var box = new GroupBox { Text = title, Dock = DockStyle.Fill, Padding = new Padding(8) };
        box.Controls.Add(content);
        return box;
    }
}
