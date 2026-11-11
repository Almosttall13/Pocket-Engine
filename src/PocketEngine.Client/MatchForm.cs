using PocketEngine.Actions;
using PocketEngine.Ai.Mcts;
using PocketEngine.App;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Client;

internal sealed class MatchForm : Form
{
    private const string FirstPlayer = "Player 1";
    private const string SecondPlayer = "Player 2";

    private readonly CardDatabase _cards;
    private readonly Ruleset _ruleset;
    private readonly MatchText _text;
    private readonly ComboBox _playerDeck = DeckPicker();
    private readonly ComboBox _opponentDeck = DeckPicker();
    private readonly ComboBox _mode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 135 };
    private readonly Button _start = new() { Text = "&New match", AutoSize = true };
    private readonly Button _save = new() { Text = "Save &game…", AutoSize = true, Enabled = false };
    private readonly Button _load = new() { Text = "&Resume match…", AutoSize = true };
    private readonly Button _replay = new() { Text = "Open re&play…", AutoSize = true };
    private readonly Label _turn = new() { AutoSize = true, Padding = new Padding(0, 5, 0, 5) };
    private readonly Label _message = new() { AutoSize = true, Padding = new Padding(0, 5, 0, 5) };
    private readonly ListBox _opponentBoard = CardList();
    private readonly ListBox _playerBoard = CardList();
    private readonly ListBox _hand = CardList();
    private readonly ListBox _actions = CardList();
    private readonly ListBox _history = CardList();
    private readonly Label _recent = new() { AutoSize = true, Padding = new Padding(3) };
    private readonly Button _submit = new() { Text = "&Submit action", AutoSize = true, Enabled = false };
    private readonly CheckBox _filter = new() { Text = "Only actions for selected hand card", AutoSize = true };
    private readonly Label _prompt = new() { AutoSize = true, MaximumSize = new Size(290, 0) };
    private readonly TextBox _inspect = new()
    {
        Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
    };
    private readonly Panel _openingPanel = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly Panel _choicePanel = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly Panel _matchArea = new() { Dock = DockStyle.Fill };
    private readonly FlowLayoutPanel _handoff = new() { Dock = DockStyle.Fill, Visible = false, FlowDirection = FlowDirection.TopDown, Padding = new Padding(20) };
    private readonly Label _handoffText = new() { AutoSize = true };
    private readonly Button _ready = new() { Text = "&Ready", AutoSize = true };
    private readonly ComboBox _openingActive = DeckPicker();
    private readonly CheckedListBox _openingBench = new() { Dock = DockStyle.Fill, CheckOnClick = true };
    private LocalGameSession? _session;
    private SeatUpdate? _update;
    private ChoiceEditor? _choiceEditor;
    private long? _choiceRequestId;
    private readonly Dictionary<string, int> _eventCursors = new();
    private readonly Dictionary<string, MatchHistory> _histories = new();
    private string? _viewer;
    private string? _nextViewer;
    private string _firstSeatId = FirstPlayer;
    private bool _hotSeat;
    private bool _busy;
    private bool _closing;
    private bool _rendering;
    private long _seed;

    private sealed record PlayMode(string Label, SeatController Controller)
    {
        public override string ToString() => Label;
    }

    private sealed record CardRow(string Label, string? Key = null, CardView? Card = null)
    {
        public override string ToString() => Label;
    }

    private sealed record ActionRow(string Label, PlayerAction Action)
    {
        public override string ToString() => Label;
    }

    public MatchForm(CardDatabase cards, Ruleset ruleset, IReadOnlyList<DeckList> decks)
    {
        _cards = cards;
        _ruleset = ruleset;
        _text = new MatchText(cards);
        Text = "Pocket Engine";
        ClientSize = new Size(1210, 780);
        MinimumSize = new Size(980, 640);
        StartPosition = FormStartPosition.CenterScreen;
        _playerDeck.DisplayMember = _opponentDeck.DisplayMember = nameof(DeckList.DisplayName);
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
        _start.Click += async (_, _) => await WithBusyAsync(StartMatchAsync);
        _save.Click += async (_, _) => await WithBusyAsync(SaveMatchAsync);
        _load.Click += async (_, _) => await WithBusyAsync(LoadMatchAsync);
        _replay.Click += async (_, _) => await WithBusyAsync(OpenReplayAsync);
        _ready.Click += async (_, _) => await WithBusyAsync(RevealSeatAsync);
        _submit.Click += async (_, _) => await WithBusyAsync(SubmitAsync);
        _actions.DoubleClick += async (_, _) => await WithBusyAsync(SubmitAsync);
        _actions.SelectedIndexChanged += (_, _) => UpdateSubmit();
        _filter.CheckedChanged += (_, _) => RenderActions();
        _openingActive.SelectedIndexChanged += (_, _) => UpdateSubmit();
        foreach (var list in new[] { _opponentBoard, _playerBoard, _hand })
            list.SelectedIndexChanged += (_, _) =>
            {
                if (_rendering) return;
                if (list.SelectedItem is CardRow { Key: { } key } row) _inspect.Text = _text.Describe(key, row.Card);
                if (list == _hand && _filter.Checked) RenderActions();
            };
        FormClosing += OnClosing;
        _message.Text = "Choose a play mode and two decks.";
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

        var opening = Grid(1);
        opening.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        opening.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        opening.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        opening.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _openingActive.Dock = DockStyle.Top;
        opening.Controls.Add(Caption("Active Pokémon"), 0, 0);
        opening.Controls.Add(_openingActive, 0, 1);
        opening.Controls.Add(Caption("Bench Pokémon"), 0, 2);
        opening.Controls.Add(_openingBench, 0, 3);
        _openingPanel.Controls.Add(opening);

        var actionBody = new Panel { Dock = DockStyle.Fill };
        actionBody.Controls.Add(_actions);
        actionBody.Controls.Add(_openingPanel);
        actionBody.Controls.Add(_choicePanel);
        var controls = Grid(1);
        controls.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        controls.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        controls.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        controls.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        controls.Controls.Add(_prompt, 0, 0);
        controls.Controls.Add(_filter, 0, 1);
        controls.Controls.Add(actionBody, 0, 2);
        controls.Controls.Add(_submit, 0, 3);
        content.Controls.Add(Section("Decisions and legal actions", controls), 2, 0);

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

    private async Task StartMatchAsync()
    {
        if (_session != null) await _session.DisposeAsync();
        _session = null;
        _update = null;
        _eventCursors.Clear();
        _histories.Clear();
        var mode = (PlayMode)_mode.SelectedItem!;
        _hotSeat = mode.Controller == SeatController.Human;
        _firstSeatId = FirstPlayer;
        _viewer = _hotSeat ? null : FirstPlayer;
        _nextViewer = null;
        _message.Text = "";
        Render();
        _seed = Random.Shared.NextInt64();
        var player = (DeckList)_playerDeck.SelectedItem!;
        var opponent = (DeckList)_opponentDeck.SelectedItem!;
        _session = await Task.Run(() => new LocalGameSession(_ruleset, _cards, $"local-{_seed}", _seed,
            Seat(player, FirstPlayer, SeatController.Human), Seat(opponent, SecondPlayer, mode.Controller),
            new MctsOptions { Seed = _seed }));
        await ReachDecisionAsync();
    }

    private const string MatchFiles = "Pocket Engine match (*.pocketmatch)|*.pocketmatch|All files (*.*)|*.*";

    private async Task SaveMatchAsync()
    {
        if (_session == null) return;
        using var dialog = new SaveFileDialog { Filter = MatchFiles, DefaultExt = "pocketmatch", FileName = $"match-{_seed}" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        var file = await _session.CaptureAsync();
        await file.WriteAsync(dialog.FileName);
        _message.Text = "Match saved.";
    }

    private async Task<LocalMatchFile?> OpenMatchFileAsync()
    {
        using var dialog = new OpenFileDialog { Filter = MatchFiles };
        return dialog.ShowDialog(this) == DialogResult.OK
            ? await LocalMatchFile.ReadAsync(dialog.FileName)
            : null;
    }

    private async Task LoadMatchAsync()
    {
        if (await OpenMatchFileAsync() is not { } file) return;
        var recording = file.ReadRecording();
        var restored = await Task.Run(() => LocalGameSession.Restore(_ruleset, _cards, file));
        if (_session != null) await _session.DisposeAsync();
        _session = restored;
        _seed = recording.Seed;
        _firstSeatId = recording.Players![0].PlayerId;
        _hotSeat = file.Controllers.All(controller => controller == SeatController.Human);
        int humanIndex = Array.IndexOf(file.Controllers, SeatController.Human);
        _viewer = _hotSeat ? null : recording.Players![Math.Max(0, humanIndex)].PlayerId;
        _nextViewer = null;
        _update = null;
        _eventCursors.Clear();
        _histories.Clear();
        Render();
        await ReachDecisionAsync();
    }

    private async Task OpenReplayAsync()
    {
        if (await OpenMatchFileAsync() is not { } file) return;
        var recording = file.ReadRecording();
        int humanIndex = Array.IndexOf(file.Controllers, SeatController.Human);
        string viewer = recording.Players![Math.Max(0, humanIndex)].PlayerId;
        using var replay = new ReplayForm(recording, _ruleset, _cards, viewer);
        replay.ShowDialog(this);
    }

    private LocalSeat Seat(DeckList deck, string id, SeatController controller) =>
        new(new PlayerSetup(id, deck.EnergyTypes, deck.Resolve(_cards)), controller);

    private async Task ReachDecisionAsync()
    {
        var session = _session!;
        _message.Text = "Advancing match…";
        while (true)
        {
            var progress = await session.AdvanceAsync();
            if (progress.WaitingPlayerId is { } waiting && waiting != _viewer)
            {
                _nextViewer = waiting;
                _viewer = null;
                _update = null;
                _message.Text = "";
                Render();
                return;
            }

            if (_viewer != null || progress.Status == GameStatus.Finished)
            {
                if (_viewer == null)
                {
                    // A saved shared match still needs a handoff before revealing the final view.
                    _nextViewer = _firstSeatId;
                    _message.Text = "";
                    Render();
                    return;
                }
                _update = await ReadSeatAsync(_viewer);
                Render();
            }
            if (progress.WaitingPlayerId != null || progress.Status == GameStatus.Finished)
            {
                _message.Text = "";
                return;
            }
        }
    }

    private async Task<SeatUpdate> ReadSeatAsync(string viewer)
    {
        var update = await _session!.ReadSeatAsync(viewer, _eventCursors.GetValueOrDefault(viewer));
        _eventCursors[viewer] = update.NextEventSequence;
        if (!_histories.TryGetValue(viewer, out var history))
            _histories[viewer] = history = new MatchHistory(_cards);
        history.Add(update);
        return update;
    }

    private async Task RevealSeatAsync()
    {
        if (_nextViewer is not { } next) return;
        _update = await ReadSeatAsync(next);
        _viewer = next;
        _nextViewer = null;
        _message.Text = "";
        Render();
    }

    private async Task SubmitAsync()
    {
        if (_viewer is not { } viewer || _update?.Decision is not { } decision) return;
        PlayerAction? action;
        if (decision.Opening != null)
        {
            if (_openingActive.SelectedItem is not CardRow { Card: { } active }) return;
            var bench = _openingBench.CheckedItems.Cast<CardRow>().Select(row => row.Card!.InstanceId).ToArray();
            action = new SetupPlacementAction(viewer, active.InstanceId, bench);
        }
        else if (_choiceEditor != null)
        {
            var response = _choiceEditor.ReadResponse();
            action = response == null ? null : new SubmitChoiceAction(viewer, response);
        }
        else action = (_actions.SelectedItem as ActionRow)?.Action;
        if (action == null) return;
        string? refusal = await _session!.SubmitAsync(viewer, decision.Id, action);
        if (refusal != null)
        {
            _message.Text = refusal;
            return;
        }
        _message.Text = "";
        if (_hotSeat)
        {
            _update = null;
            Render();
        }
        await ReachDecisionAsync();
    }

    private void Render()
    {
        _rendering = true;
        try
        {
            _matchArea.Visible = _nextViewer == null;
            _handoff.Visible = _nextViewer != null;
            _handoffText.Text = _nextViewer is { } next ? $"Pass the device to {next}. Select Ready to reveal your hand." : "";
            _playerBoard.Items.Clear();
            _opponentBoard.Items.Clear();
            _hand.Items.Clear();
            _inspect.Clear();
            _history.Items.Clear();
            _recent.Text = "";
            _openingActive.Items.Clear();
            _openingBench.Items.Clear();
            RenderChoice();
            _openingPanel.Visible = _update?.Decision?.Opening != null;
            _actions.Visible = !_openingPanel.Visible && !_choicePanel.Visible;
            _filter.Visible = _update?.Decision?.Request.Kind == PocketEngine.Ai.DecisionKind.Action;
            _submit.Text = _openingPanel.Visible ? "&Submit placement" : _choicePanel.Visible ? "&Submit answer" : "&Submit action";
            if (_update is not { View: var view })
            {
                _turn.Text = "";
                _prompt.Text = "";
                RenderActions();
                return;
            }
            string viewer = view.ViewerId!;
            if (_histories.TryGetValue(viewer, out var history))
            {
                _history.Items.AddRange(history.Entries.ToArray());
                if (_history.Items.Count > 0) _history.TopIndex = _history.Items.Count - 1;
                _recent.Text = history.Recent;
            }
            _turn.Text = $"Viewing {viewer}  •  " + (view.Status switch
            {
                GameStatus.Setup => $"Opening placement  •  First turn: {view.TurnOrder[0]}  •  Seed {_seed}",
                GameStatus.Finished => $"{(view.IsDraw ? "Draw" : $"{view.WinnerId} wins")}  •  {view.WinReason}  •  Turn {view.TurnNumber}  •  Seed {_seed}",
                _ => $"Turn {view.TurnNumber}  •  {view.ActivePlayerId}  •  {view.Phase}  •  Seed {_seed}",
            });
            RenderBoard(_opponentBoard, view, view.OpponentOf(viewer));
            RenderBoard(_playerBoard, view, view.Player(viewer));
            foreach (var card in view.Player(viewer).Hand) _hand.Items.Add(new CardRow(_text.Name(card.DefinitionKey), card.DefinitionKey, card));

            _prompt.Text = view.Status == GameStatus.Finished ? "Match finished"
                : _update.Decision == null ? "Opponent is playing…"
                : _update.Decision.Opening is { } placement ? $"Choose your Active and up to {placement.BenchLimit} on the Bench."
                : view.PendingChoice is { } choice ? (string.IsNullOrWhiteSpace(choice.Prompt) ? "Choose an answer." : choice.Prompt)
                : "Select an action to play.";
            if (_update.Decision?.Opening is { } opening)
            {
                var options = opening.Candidates.Select(card => new CardRow(_text.Name(card.DefinitionKey), card.DefinitionKey, card)).ToArray();
                _openingActive.Items.AddRange(options);
                _openingBench.Items.AddRange(options);
                if (options.Length > 0) _openingActive.SelectedIndex = 0;
            }
            RenderActions();
        }
        finally { _rendering = false; }
    }

    private void RenderChoice()
    {
        var request = _update?.Decision;
        long? id = request?.Request.Kind == PocketEngine.Ai.DecisionKind.PendingChoice ? request.Id : null;
        if (_choiceRequestId == id) return;
        _choiceEditor?.Dispose();
        _choiceEditor = null;
        _choiceRequestId = id;
        if (id != null && request!.Request.View is { PendingChoice: { } choice } view)
        {
            _choiceEditor = new ChoiceEditor(view, choice, _text);
            _choiceEditor.ResponseChanged += (_, _) => UpdateSubmit();
            _choicePanel.Controls.Add(_choiceEditor);
        }
        _choicePanel.Visible = _choiceEditor != null;
    }

    private void RenderBoard(ListBox list, GameView view, PlayerView player)
    {
        list.Items.Add(new CardRow($"{player.PlayerId}  •  {player.Points} points"));
        list.Items.Add(new CardRow($"Hand {player.HandCount}  •  Deck {player.DeckCount}"));
        list.Items.Add(new CardRow($"Energy Zone: {player.NextEnergy?.ToString() ?? "—"}  •  Queue: {MatchText.Join(player.QueuedEnergy)}"));
        foreach (var effect in player.StandingEffects) list.Items.Add(new CardRow(MatchText.Effect(effect)));
        if (view.Stadium is { } stadium && player.PlayerId == view.ViewerId)
        {
            list.Items.Add(new CardRow($"Stadium: {_text.Name(stadium.DefinitionKey)} ({stadium.OwnerId})", stadium.DefinitionKey));
            var used = stadium.AbilityUsedOnTurn.Where(entry => entry.Value == view.TurnNumber).Select(entry => entry.Key).ToArray();
            if (used.Length > 0) list.Items.Add(new CardRow($"    Ability used this turn: {MatchText.Join(used)}", stadium.DefinitionKey));
        }
        if (view.Status == GameStatus.Setup && player.PlayerId != view.ViewerId)
            list.Items.Add(new CardRow(player.SetupReady ? "Opening board is face down" : "Waiting for opening placement"));
        else
        {
            AddBoardCard("Active", player.Active);
            for (int i = 0; i < _ruleset.Board.BenchSize; i++)
                AddBoardCard($"Bench {i + 1}", player.Bench.ElementAtOrDefault(i));
        }
        list.Items.Add(new CardRow($"Energy discard: {MatchText.Join(player.EnergyDiscard)}"));
        list.Items.Add(new CardRow($"Card discard ({player.Discard.Count})"));
        foreach (var card in player.Discard) list.Items.Add(new CardRow($"    {_text.Name(card.DefinitionKey)}", card.DefinitionKey, card));

        void AddBoardCard(string slot, CardView? card)
        {
            if (card == null) { list.Items.Add(new CardRow($"{slot}: —")); return; }
            string hp = card.MaxHp is int max ? $"  •  HP {Math.Max(0, max - card.Damage)}/{max}" : "";
            list.Items.Add(new CardRow($"{slot}: {_text.Name(card.DefinitionKey)}{hp}", card.DefinitionKey, card));
            list.Items.Add(new CardRow($"    Damage {card.Damage}  •  Energy {MatchText.Join(card.AttachedEnergy)}", card.DefinitionKey, card));
            if (card.StatusConditions.Count > 0 || card.AttachedTools.Count > 0)
                list.Items.Add(new CardRow($"    Status {MatchText.Join(card.StatusConditions)}  •  Tools {MatchText.Join(card.AttachedTools.Select(_text.Name))}", card.DefinitionKey, card));
            foreach (var effect in card.StandingEffects)
                list.Items.Add(new CardRow($"    {MatchText.Effect(effect)}", card.DefinitionKey, card));
        }
    }

    private void RenderActions()
    {
        _actions.Items.Clear();
        if (_update?.Decision is { Request.Kind: PocketEngine.Ai.DecisionKind.Action } decision)
        {
            string? selected = (_hand.SelectedItem as CardRow)?.Card?.InstanceId;
            foreach (var action in decision.Request.Legal)
            {
                if (_filter.Visible && _filter.Checked && selected != null && !MatchText.UsesCard(action, selected)) continue;
                _actions.Items.Add(new ActionRow(_text.Action(_update.View, action), action));
            }
            if (_actions.Items.Count > 0) _actions.SelectedIndex = 0;
        }
        UpdateSubmit();
    }

    private async Task WithBusyAsync(Func<Task> work)
    {
        if (_busy || _closing) return;
        var previousDecision = _update?.Decision;
        _busy = true;
        _start.Enabled = false;
        _save.Enabled = false;
        _load.Enabled = false;
        _replay.Enabled = false;
        _ready.Enabled = false;
        UpdateSubmit();
        try { await work(); }
        catch (Exception error) { _message.Text = error.Message; }
        finally
        {
            _busy = false;
            _start.Enabled = true;
            _save.Enabled = _session != null;
            _load.Enabled = true;
            _replay.Enabled = true;
            _ready.Enabled = _nextViewer != null;
            UpdateSubmit();
            if (_nextViewer != null) _ready.Select();
            else if (_update?.Decision is { } decision && !ReferenceEquals(previousDecision, decision))
            {
                if (decision.Opening != null) _openingActive.Select();
                else if (_choiceEditor != null) _choiceEditor.SelectNextControl(null, true, true, true, false);
                else _actions.Select();
            }
        }
    }

    private void UpdateSubmit() => _submit.Enabled = !_busy && !_closing && _update?.Decision != null
        && (_update.Decision.Opening != null ? _openingActive.SelectedItem != null
            : _choiceEditor != null ? _choiceEditor.ReadResponse() != null : _actions.SelectedItem != null);

    private async void OnClosing(object? sender, FormClosingEventArgs e)
    {
        if (_busy) { e.Cancel = true; return; }
        if (_closing || _session == null) return;
        e.Cancel = true;
        _closing = true;
        try { await _session.DisposeAsync(); }
        finally { BeginInvoke(Close); }
    }

    private static ComboBox DeckPicker() => new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 235 };
    private static ListBox CardList() => new() { Dock = DockStyle.Fill, HorizontalScrollbar = true, IntegralHeight = false };
    private static Label Caption(string title) => new() { Text = title, AutoSize = true, Padding = new Padding(0, 5, 0, 0) };
    private static TableLayoutPanel Grid(int columns) => new() { Dock = DockStyle.Fill, ColumnCount = columns };
    private static GroupBox Section(string title, Control content)
    {
        var box = new GroupBox { Text = title, Dock = DockStyle.Fill, Padding = new Padding(8) };
        box.Controls.Add(content);
        return box;
    }
}
