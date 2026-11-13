using PocketEngine.App.Presentation;

namespace PocketEngine.Client;

internal sealed class MatchCues : UserControl
{
    private readonly Label _text = new() { Name = "MatchCue", Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ArtworkPreview _status = new("MatchStatusIcon") { Dock = DockStyle.Left, Width = 22 };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1200 };
    private readonly ICardArtwork? _artwork;
    private TurnPresentation? _previousTurn;
    private int? _cueSequence;

    public MatchCues(ICardArtwork? artwork)
    {
        _artwork = artwork;
        Dock = DockStyle.Fill;
        Height = 26;
        Padding = new Padding(4, 2, 4, 2);
        Controls.Add(_text);
        Controls.Add(_status);
        _timer.Tick += (_, _) => Clear();
        _status.Hide();
    }

    public void ShowMatch(BattlefieldPresentation? match, bool animate)
    {
        var previous = _previousTurn;
        _previousTurn = match?.Turn;
        int? last = _cueSequence;
        var cue = match?.Events.Cue;
        _cueSequence = cue?.EventSequence;
        if (!animate || match == null || match.Result != null)
        {
            Clear();
            return;
        }

        string? transition = previous != match.Turn ? MatchRenderer.TurnTitle(match.Turn) : null;
        if (previous != null && cue != null && last != cue.EventSequence)
        {
            Color color = cue.Kind switch
            {
                MatchCueKind.Damage or MatchCueKind.Knockout => Color.FromArgb(250, 226, 219),
                MatchCueKind.Energy or MatchCueKind.Point => Color.FromArgb(226, 243, 219),
                _ => Color.FromArgb(245, 236, 210),
            };
            ShowCue(transition == null ? cue.Text : $"{transition}  •  {cue.Text}", color, cue.Status);
        }
        else if (transition != null) ShowCue(transition, Color.FromArgb(220, 235, 246));
    }

    private void ShowCue(string text, Color color, string? status = null)
    {
        _timer.Stop();
        _text.Text = text;
        _text.ForeColor = SystemColors.ControlText;
        BackColor = SystemInformation.HighContrast ? SystemColors.Control : color;
        _status.Visible = status != null && _artwork != null;
        _ = _status.ShowAsync(status == null || _artwork == null ? null : token => _artwork.LoadStatusAsync(status, token));
        _timer.Start();
    }

    public void Clear()
    {
        _timer.Stop();
        _text.Text = "";
        BackColor = SystemColors.Control;
        _status.Hide();
        _ = _status.ShowAsync(null);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed class BattlefieldMat : TableLayoutPanel
{
    public BattlefieldMat()
    {
        Dock = DockStyle.Fill;
        ColumnCount = 1;
        Padding = new Padding(10, 8, 10, 8);
        DoubleBuffered = true;
        RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        RowStyles.Add(new RowStyle(SizeType.Absolute, 8));
        RowStyles.Add(new RowStyle(SizeType.Percent, 50));
    }

    public void AddBoards(Control opponent, Control player)
    {
        Controls.Add(opponent, 0, 0);
        Controls.Add(player, 0, 2);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (SystemInformation.HighContrast || ClientSize.Width < 1 || ClientSize.Height < 1)
        {
            base.OnPaintBackground(e);
            return;
        }
        int midline = Height / 2;
        using var opponentSide = new SolidBrush(Color.FromArgb(44, 75, 101));
        using var playerSide = new SolidBrush(Color.FromArgb(35, 86, 79));
        e.Graphics.FillRectangle(opponentSide, 0, 0, Width, midline);
        e.Graphics.FillRectangle(playerSide, 0, midline, Width, Height - midline);
        using var divider = new Pen(Color.FromArgb(188, 216, 207), 2);
        e.Graphics.DrawLine(divider, 0, midline, Width, midline);
    }
}
