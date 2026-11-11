using PocketEngine.App;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Client;

internal sealed class ReplayForm : Form
{
    private readonly RecordedGame _recording;
    private readonly Ruleset _ruleset;
    private readonly CardDatabase _cards;
    private readonly string _viewer;
    private readonly Label _position = new() { AutoSize = true };
    private readonly TextBox _board = new() { Dock = DockStyle.Fill, ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical };
    private readonly ListBox _history = new() { Dock = DockStyle.Fill, HorizontalScrollbar = true, IntegralHeight = false };
    private readonly Button _next = new() { Text = "&Next action", AutoSize = true };
    private readonly Button _restart = new() { Text = "&Restart", AutoSize = true };
    private readonly Button _play = new() { Text = "&Play", AutoSize = true };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 400 };
    private LocalMatchReplay _replay;
    private MatchHistory _log;

    public ReplayForm(RecordedGame recording, Ruleset ruleset, CardDatabase cards, string viewer)
    {
        _recording = recording;
        _ruleset = ruleset;
        _cards = cards;
        _viewer = viewer;
        _replay = Begin();
        _log = new MatchHistory(cards);
        Text = "Match replay";
        ClientSize = new Size(780, 590);
        MinimumSize = new Size(520, 420);
        StartPosition = FormStartPosition.CenterParent;

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        buttons.Controls.AddRange([_restart, _next, _play, _position]);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(10) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        layout.Controls.Add(buttons, 0, 0);
        layout.Controls.Add(_board, 0, 1);
        layout.Controls.Add(_history, 0, 2);
        Controls.Add(layout);
        _next.Click += (_, _) => UpdateReplay(() => _replay.Next());
        _timer.Tick += (_, _) => UpdateReplay(() => _replay.Next());
        _play.Click += (_, _) => SetPlaying(!_timer.Enabled);
        _restart.Click += (_, _) => UpdateReplay(() =>
        {
            SetPlaying(false);
            _replay = Begin();
            _log = new MatchHistory(_cards);
            _history.Items.Clear();
            return _replay.Read();
        });
        ShowFrame(_replay.Read());
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }

    private LocalMatchReplay Begin() => new(_recording, _ruleset, _cards, _viewer);

    private void SetPlaying(bool playing)
    {
        _timer.Enabled = playing;
        _play.Text = playing ? "&Pause" : "&Play";
        _next.Enabled = !playing && !_replay.AtEnd;
    }

    private void UpdateReplay(Func<SeatUpdate> advance)
    {
        try { ShowFrame(advance()); }
        catch (Exception error)
        {
            SetPlaying(false);
            _position.Text = error.Message;
            _next.Enabled = false;
            _play.Enabled = false;
            _restart.Select();
        }
    }

    private void ShowFrame(SeatUpdate update)
    {
        var view = update.View;
        int priorCount = _log.Entries.Count;
        _log.Add(update);
        foreach (string line in _log.Entries.Skip(priorCount)) _history.Items.Add(line);
        if (_history.Items.Count > 0) _history.TopIndex = _history.Items.Count - 1;
        _position.Text = $"Action {_replay.Position} of {_replay.Count}   •   Viewing {_viewer}"
            + (_replay.AtEnd ? "   •   End of recording" : "");
        if (_replay.AtEnd) SetPlaying(false);
        _next.Enabled = !_timer.Enabled && !_replay.AtEnd;
        _play.Enabled = !_replay.AtEnd;
        if (_replay.AtEnd) _restart.Select();

        var lines = new List<string>
        {
            view.Status == GameStatus.Finished
                ? view.IsDraw ? $"Draw ({view.WinReason})" : $"{view.WinnerId} wins ({view.WinReason})"
                : $"Turn {view.TurnNumber}   {view.ActivePlayerId}   {view.Status}",
        };
        foreach (var player in view.Players.Values)
        {
            lines.Add("");
            lines.Add($"{player.PlayerId}   {player.Points} points   Hand: {player.HandCount}   Deck: {player.DeckCount}");
            lines.Add($"Active: {(player.Active is { } active ? BoardCard(active) : "—")}");
            lines.Add($"Bench: {MatchText.Join(player.Bench.Select(BoardCard))}");
            if (player.PlayerId == _viewer) lines.Add($"Hand: {MatchText.Join(player.Hand.Select(card => CardName(card.DefinitionKey)))}");
        }
        if (view.Stadium is { } stadium) lines.Add($"Stadium: {CardName(stadium.DefinitionKey)}");
        _board.Lines = lines.ToArray();
    }

    private string CardName(string key) => _cards.Get(key).Name;
    private string BoardCard(CardView card) =>
        $"{CardName(card.DefinitionKey)} ({card.Damage} damage, Energy: {MatchText.Join(card.AttachedEnergy)}, Status: {MatchText.Join(card.StatusConditions)})";
}
