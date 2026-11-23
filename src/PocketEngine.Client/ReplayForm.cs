using System.Diagnostics;
using PocketEngine.App;
using PocketEngine.App.Presentation;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Client;

internal sealed class ReplayForm : Form
{
    private readonly RecordedGame _recording;
    private readonly Ruleset _ruleset;
    private readonly CardDatabase _cards;
    private readonly string _viewer;
    private readonly BattlefieldProjector _projector;
    private readonly Label _position = new() { Name = "ReplayPosition", AutoSize = true };
    private readonly ProgressBar _progress = new() { Name = "ReplayProgress", Dock = DockStyle.Fill, Height = 10 };
    private readonly Label _outcome = new()
    {
        Name = "ReplayOutcome", AutoSize = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter,
        BackColor = SystemColors.Control, ForeColor = SystemColors.ControlText, Padding = new Padding(4),
    };
    private readonly PlayerBoardControl _playerBoard;
    private readonly PlayerBoardControl _opponentBoard;
    private readonly BattlefieldMat _boards = new();
    private readonly HandControl _hand = new();
    private readonly HistoryList _history = new();
    private readonly Button _next = new() { Name = "ReplayNext", Text = "&Step", AutoSize = true };
    private readonly Button _restart = new() { Name = "ReplayRestart", Text = "&Restart", AutoSize = true };
    private readonly Button _play = new() { Name = "ReplayPlay", Text = "&Play", AutoSize = true };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 400 };
    private readonly CardInspector _inspector;
    private LocalMatchReplay _replay;
    private MatchHistory _log;
    private int _verifiedPosition;
    private bool _updatingCards;
    private bool _failed;
    private readonly ViewPublicationGate _publications = new();

    public ReplayForm(RecordedGame recording, Ruleset ruleset, CardDatabase cards, string viewer, ICardArtwork? artwork = null)
    {
        _recording = recording;
        _ruleset = ruleset;
        _cards = cards;
        _viewer = viewer;
        if (artwork != null) artwork = new ViewScopedArtwork(artwork, _publications);
        _playerBoard = new PlayerBoardControl("PlayerBoard", "Viewer", acceptsDrops: false, benchSize: ruleset.Board.BenchSize);
        _opponentBoard = new PlayerBoardControl("OpponentBoard", "Opponent", acceptsDrops: false, benchSize: ruleset.Board.BenchSize);
        _inspector = new CardInspector(artwork);
        _hand.UseArtwork(artwork);
        _playerBoard.UseArtwork(artwork);
        _opponentBoard.UseArtwork(artwork);
        _projector = new BattlefieldProjector(cards, ruleset.Board.BenchSize);
        _replay = Begin();
        _publications.Advance(_replay.SessionId, _viewer);
        _log = new MatchHistory(cards);
        Text = "Match replay";
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        ClientSize = new Size(1100, 740);
        MinimumSize = new Size(980, 640);
        StartPosition = FormStartPosition.CenterParent;

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        buttons.Controls.AddRange([_restart, _next, _play, _position]);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4, Padding = new Padding(10) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 284));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 15));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 136));
        layout.Controls.Add(buttons, 0, 0);
        layout.SetColumnSpan(buttons, 2);
        layout.Controls.Add(_progress, 0, 1);
        layout.SetColumnSpan(_progress, 2);
        _boards.AddBoards(_opponentBoard, _outcome, _playerBoard);
        _boards.StadiumSelected += card => _inspector.ShowCard(card);
        layout.Controls.Add(_boards, 0, 2);
        layout.Controls.Add(MatchForm.Section("Viewer hand", _hand), 0, 3);
        layout.Controls.Add(MatchForm.Section("Match history", _history), 1, 2);
        layout.Controls.Add(MatchForm.Section("Card details", _inspector), 1, 3);
        Controls.Add(layout);
        BattlefieldCardList[] lists = [_hand, .. _playerBoard.CardLists, .. _opponentBoard.CardLists];
        foreach (var list in lists)
            list.SelectedIndexChanged += (_, _) =>
            {
                if (_updatingCards) return;
                _updatingCards = true;
                try
                {
                    foreach (var other in lists)
                        if (other != list) other.ClearSelected();
                    _inspector.ShowCard(list.Selection?.Card);
                }
                finally { _updatingCards = false; }
            };
        _hand.PreviewChanged += row => _inspector.ShowCard((row ?? _hand.Selection)?.Card);
        _next.Click += (_, _) => UpdateReplay(() => _replay.Next(), _replay.Position + 1);
        _timer.Tick += (_, _) => UpdateReplay(() => _replay.Next(), _replay.Position + 1);
        _play.Click += (_, _) => SetPlaying(!_timer.Enabled);
        Deactivate += (_, _) => { if (_timer.Enabled) SetPlaying(false); };
        _restart.Click += (_, _) => UpdateReplay(() =>
        {
            _timer.Stop();
            _publications.Advance(_replay.SessionId, _viewer);
            _inspector.ShowCard(null);
            _replay = Begin();
            _publications.Advance(_replay.SessionId, _viewer);
            return _replay.Read();
        }, restart: true);
        ShowFrame(_replay.Read());
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _publications.Dispose(); _timer.Dispose(); }
        base.Dispose(disposing);
    }

    private LocalMatchReplay Begin() => new(_recording, _ruleset, _cards, _viewer);

    private void SetPlaying(bool playing)
    {
        _timer.Enabled = playing && !_failed && !_replay.AtEnd;
        RefreshPosition();
    }

    private void RefreshPosition()
    {
        bool playing = _timer.Enabled;
        _play.Text = playing ? "&Pause" : "&Play";
        _next.Enabled = !playing && !_replay.AtEnd && !_failed;
        _play.Enabled = !_replay.AtEnd && !_failed;
        _position.Text = $"Action {_verifiedPosition} of {_replay.Count}   •   Viewing {_viewer}   •   "
            + (_replay.AtEnd ? "End of recording" : playing ? "Playing" : "Paused");
    }

    private void UpdateReplay(Func<SeatUpdate> advance, int? actionNumber = null, bool restart = false)
    {
        try { ShowFrame(advance(), restart); }
        catch (Exception error)
        {
            Trace.TraceError("Replay failed after displaying action {0}: {1}", _verifiedPosition, error);
            _failed = true;
            SetPlaying(false);
            _position.Text = error is ReplayDivergedException divergence
                ? divergence.ActionIndex == _replay.Count
                    ? $"Replay final state did not match after action {divergence.ActionIndex}."
                    : $"Replay diverged at action {divergence.ActionIndex + 1}."
                : actionNumber is { } number ? $"Replay stopped at action {number}." : "Replay could not restart.";
            _next.Enabled = false;
            _play.Enabled = false;
            _restart.Select();
        }
    }

    private void ShowFrame(SeatUpdate update, bool restart = false)
    {
        if (IsDisposed || Disposing) return;
        if (InvokeRequired) throw new InvalidOperationException("Apply replay publications on the UI thread.");
        var view = _projector.Project(update, EventCuePresentation.Empty, viewGeneration: _publications.Current.Generation);
        if (!_publications.TryApply(view)) return;
        _outcome.Text = view.Result is { } result ? MatchRenderer.Result(result) : MatchRenderer.TurnTitle(view.Turn);

        var log = restart ? new MatchHistory(_cards) : _log;
        int priorCount = log.Entries.Count;
        log.Add(update);
        if (restart) _log = log;
        _history.ShowRows(log.Rows.Skip(priorCount), reset: restart);
        ShowCards(view);
        _verifiedPosition = _replay.Position;
        _failed = false;
        _progress.Maximum = Math.Max(1, _replay.Count);
        _progress.Value = _verifiedPosition;
        SetPlaying(_timer.Enabled);
        if (_replay.AtEnd) _restart.Select();
    }

    private void ShowCards(BattlefieldPresentation view)
    {
        _updatingCards = true;
        try
        {
            _playerBoard.ShowBoard(view.Player, _ => null);
            _opponentBoard.ShowBoard(view.Opponent, _ => null);
            _boards.ShowStadium(view.Stadium);
            _hand.ShowHand(view.Hand, _ => null);
        }
        finally { _updatingCards = false; }
        _inspector.ShowCard(null);
    }
}
