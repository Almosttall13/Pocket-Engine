using PocketEngine.App.Presentation;

namespace PocketEngine.Client;

internal sealed class CardInspector : UserControl
{
    private readonly TextBox _details = new()
    {
        Name = "CardInspector", AccessibleName = "Card details", Dock = DockStyle.Fill,
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
    };
    private readonly ArtworkPreview _preview = new("CardArtworkPreview", showFallback: true);
    private readonly Label _credit = new() { Name = "ArtworkCredit", AutoSize = true };
    private readonly Button _enlarge = new() { Name = "EnlargeCardArtwork", Text = "&View card…", AutoSize = true, Enabled = false };
    private readonly ICardArtwork? _artwork;
    private CardPresentation? _card;
    private Form? _expanded;

    public CardInspector(ICardArtwork? artwork)
    {
        _artwork = artwork;
        Dock = DockStyle.Fill;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 92));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(_preview, 0, 0);
        layout.Controls.Add(_details, 1, 0);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        actions.Controls.AddRange([_enlarge, _credit]);
        layout.Controls.Add(actions, 0, 1);
        layout.SetColumnSpan(actions, 2);
        Controls.Add(layout);
        _enlarge.Click += (_, _) => OpenCard();
    }

    public void ShowCard(CardPresentation? card)
    {
        if (card == null) _expanded?.Close();
        string? previousKey = _card?.ArtworkKey;
        _card = card;
        _details.Text = card?.Description ?? "";
        _enlarge.Enabled = card != null;
        if (card?.ArtworkKey == previousKey) return;
        _credit.Text = card == null ? "" : _artwork?.Credit(card.ArtworkKey) ?? "";
        _ = _preview.ShowAsync(card == null || _artwork == null ? null
            : cancellation => _artwork.LoadAsync(card.ArtworkKey, new Size(96, 136), cancellation), card?.Name, ArtworkScope.Capture(_artwork));
    }

    private void OpenCard()
    {
        if (_card is not { } card) return;
        var owner = FindForm();
        var area = Screen.FromControl(this).WorkingArea;
        using var dialog = new Form
        {
            Text = card.Name, Name = "CardArtworkWindow", StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(Math.Min(960, area.Width - 32), Math.Min(520, area.Height - 64)),
            ShowInTaskbar = false,
        };
        var preview = new ArtworkPreview("FullCardArtwork", showFallback: true);
        var valid = ArtworkScope.Capture(_artwork);
        var description = new TextBox
        {
            Dock = DockStyle.Fill, AccessibleName = "Card details", Text = card.Description,
            ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical,
        };
        var credit = new Label { Dock = DockStyle.Fill, AutoSize = true, Text = _artwork?.Credit(card.ArtworkKey) ?? "" };
        var close = new Button { Text = "&Close", DialogResult = DialogResult.OK, AutoSize = true, Anchor = AnchorStyles.Right };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, Padding = new Padding(8) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 66));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(preview, 0, 0);
        layout.Controls.Add(description, 1, 0);
        layout.Controls.Add(credit, 0, 1);
        layout.Controls.Add(close, 1, 2);
        dialog.Controls.Add(layout);
        dialog.CancelButton = close;
        dialog.Shown += (_, _) => _ = preview.ShowAsync(_artwork == null ? null :
            cancellation => _artwork.LoadAsync(card.ArtworkKey, new Size(744, 1039), cancellation), card.Name, valid);
        _expanded = dialog;
        try { dialog.ShowDialog(owner); }
        finally { _expanded = null; }
    }
}

internal sealed class ArtworkPreview : PictureBox
{
    private OwnedArtwork? _ownedImage;
    private CancellationTokenSource? _request;
    private string? _fallback;
    private readonly bool _showFallback;

    public ArtworkPreview(string name, bool showFallback = false)
    {
        Name = name;
        _showFallback = showFallback;
        SizeMode = PictureBoxSizeMode.Zoom;
        Dock = DockStyle.Fill;
    }

    public async Task ShowAsync(Func<CancellationToken, Task<OwnedArtwork?>>? load, string? fallback = null, Func<bool>? isCurrent = null)
    {
        _request?.Cancel();
        _request = null;
        _fallback = fallback;
        AccessibleName = fallback;
        ReplaceImage(null);
        if (load == null) return;

        using var request = new CancellationTokenSource();
        _request = request;
        try
        {
            var image = await load(request.Token);
            if (_request == request && !IsDisposed && (isCurrent?.Invoke() ?? true)) ReplaceImage(image);
            else image?.Dispose();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        finally { if (_request == request) _request = null; }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (!_showFallback || Image != null || _fallback == null || Width < 4 || Height < 4) return;
        var frame = Rectangle.Inflate(ClientRectangle, -2, -2);
        e.Graphics.FillRectangle(SystemBrushes.Control, frame);
        e.Graphics.DrawRectangle(SystemPens.ControlDark, frame);
        TextRenderer.DrawText(e.Graphics, _fallback, Font, frame, SystemColors.ControlText,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
    }

    private void ReplaceImage(OwnedArtwork? image)
    {
        var previous = _ownedImage;
        Image = image?.Bitmap;
        _ownedImage = image;
        previous?.Dispose();
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _request?.Cancel();
            _request = null;
            ReplaceImage(null);
        }
        base.Dispose(disposing);
    }
}
