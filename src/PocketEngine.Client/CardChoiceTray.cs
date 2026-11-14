using PocketEngine.App.Presentation;

namespace PocketEngine.Client;

internal sealed class CardChoiceTray : UserControl
{
    private readonly ChoicePresentation _choice;
    private readonly HashSet<string> _selected = new(StringComparer.Ordinal);
    private readonly TileArtwork _artwork = new();
    private readonly FlowLayoutPanel _cards = new()
    {
        Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, AutoScroll = true, WrapContents = false,
    };
    private readonly FlowLayoutPanel _tray = new()
    {
        Name = "SelectedCards",
        Dock = DockStyle.Bottom, AutoScroll = true, WrapContents = false, Height = 82,
        BackColor = SystemColors.Window, BorderStyle = BorderStyle.FixedSingle,
    };
    private readonly Label _progress = new()
    {
        Name = "ChoiceProgress", Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(3),
    };
    private readonly Dictionary<string, Button> _buttons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ChosenCard> _tiles = new(StringComparer.Ordinal);
    private readonly Func<IDataObject?, string?>? _readDrag;

    public CardChoiceTray(ChoicePresentation choice, ICardArtwork? artwork, Func<IDataObject?, string?>? readDrag)
    {
        _choice = choice;
        _readDrag = readDrag;
        Name = "CardChoiceTray";
        Dock = DockStyle.Fill;
        _artwork.Provider = artwork;
        _artwork.Keep(choice.Candidates.Select(candidate => candidate.ArtworkKey).OfType<string>());
        _cards.SizeChanged += (_, _) => SizeOptions();
        SizeChanged += (_, _) => _tray.Height = Math.Min(82 * DeviceDpi / 96, ClientSize.Height / 2);
        _tray.SizeChanged += (_, _) =>
        {
            foreach (var tile in _tiles.Values) SizeTile(tile);
        };
        Controls.AddRange([_cards, _tray, _progress]);
        _tray.AccessibleName = "Selected cards. Choose a card to remove it.";
        MakeDropTarget(_tray);
        foreach (var candidate in choice.Candidates)
        {
            var button = new Button { Name = candidate.Id, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft };
            button.Click += (_, _) => Toggle(candidate);
            _buttons.Add(candidate.Id, button);
            _cards.Controls.Add(button);
            var tile = new ChosenCard(candidate, _artwork) { Name = $"Picked:{candidate.Id}", Visible = false };
            tile.Click += (_, _) =>
            {
                Toggle(candidate);
                button.Focus();
            };
            MakeDropTarget(tile);
            _tiles.Add(candidate.Id, tile);
            _tray.Controls.Add(tile);
        }
        RefreshTray();
    }

    public event Action? Changed;
    public IEnumerable<ChoiceCandidatePresentation> Selected => _choice.Candidates.Where(candidate => _selected.Contains(candidate.Id));

    public bool IsSelected(string id) => FindCard(id) is { } candidate && _selected.Contains(candidate.Id);
    public bool CanPick(string id) => FindCard(id) is { } candidate && CanAdd(candidate);
    public bool FocusFirst() => _buttons.Values.FirstOrDefault()?.Focus() == true;

    public bool PickCard(string id)
    {
        if (FindCard(id) is not { } candidate) return false;
        Toggle(candidate);
        return true;
    }

    public void Clear()
    {
        _selected.Clear();
        RefreshTray();
    }

    private ChoiceCandidatePresentation? FindCard(string id) => _choice.Candidates.FirstOrDefault(candidate => candidate.CardId == id);

    private bool CanAdd(ChoiceCandidatePresentation candidate) =>
        !_selected.Contains(candidate.Id) && (_selected.Count < _choice.MaxCount || _choice.MaxCount == 1);

    private void SetDropEffect(object? sender, DragEventArgs e) =>
        e.Effect = _readDrag?.Invoke(e.Data) is { } cardId && CanPick(cardId) ? DragDropEffects.Move : DragDropEffects.None;

    private void MakeDropTarget(Control target)
    {
        target.AllowDrop = _readDrag != null;
        target.DragEnter += SetDropEffect;
        target.DragOver += SetDropEffect;
        target.DragDrop += (_, e) =>
        {
            if (_readDrag?.Invoke(e.Data) is { } cardId && FindCard(cardId) is { } candidate && CanAdd(candidate))
                Toggle(candidate);
        };
    }

    private void Toggle(ChoiceCandidatePresentation candidate)
    {
        if (!_selected.Remove(candidate.Id))
        {
            if (!CanAdd(candidate)) return;
            if (_choice.MaxCount == 1) _selected.Clear();
            _selected.Add(candidate.Id);
        }
        RefreshTray();
    }

    private void RefreshTray()
    {
        _tray.SuspendLayout();
        try
        {
            if (_tray.Controls["EmptyChoiceTray"] is { } placeholder) placeholder.Dispose();
            foreach (var candidate in _choice.Candidates)
            {
                var option = _buttons[candidate.Id];
                bool selected = _selected.Contains(candidate.Id);
                option.Text = selected ? $"✓ {candidate.Label}" : candidate.Label;
                option.AccessibleName = selected ? $"Remove {candidate.Label} from choice" : $"Choose {candidate.Label}";
                option.Enabled = selected || CanAdd(candidate);
                var tile = _tiles[candidate.Id];
                SizeTile(tile);
                tile.Visible = selected;
            }
            if (_selected.Count == 0)
            {
                var empty = new Label
                {
                    Name = "EmptyChoiceTray", Text = "Selected cards appear here", AutoSize = true, Padding = new Padding(6),
                };
                MakeDropTarget(empty);
                _tray.Controls.Add(empty);
            }
            _progress.Text = $"{_selected.Count} of {_choice.MaxCount} selected";
            if (_selected.Count < _choice.MinCount) _progress.Text += $" · Choose {_choice.MinCount - _selected.Count} more.";
            else if (_selected.Count == 0) _progress.Text += " · Submit to skip";
            SizeOptions();
        }
        finally { _tray.ResumeLayout(); }
        Changed?.Invoke();
    }

    private void SizeTile(ChosenCard tile) => tile.Size = new Size(74 * DeviceDpi / 96,
        Math.Max(24 * DeviceDpi / 96, _tray.ClientSize.Height - SystemInformation.HorizontalScrollBarHeight - tile.Margin.Vertical));

    private void SizeOptions()
    {
        foreach (var option in _buttons.Values)
        {
            option.Width = Math.Max(1, _cards.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - option.Margin.Horizontal);
            int inset = 12 * DeviceDpi / 96;
            int height = TextRenderer.MeasureText(option.Text, option.Font, new Size(Math.Max(1, option.Width - inset), int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
            option.Height = Math.Max(30 * DeviceDpi / 96, height + inset);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _artwork.Dispose();
        base.Dispose(disposing);
    }

    private sealed class ChosenCard : Button
    {
        private readonly ChoiceCandidatePresentation _card;
        private readonly TileArtwork _artwork;

        public ChosenCard(ChoiceCandidatePresentation card, TileArtwork artwork)
        {
            _card = card;
            _artwork = artwork;
            Text = card.Label;
            AccessibleName = $"Remove {card.Label} from choice";
            UseMnemonic = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (_card.ArtworkKey == null) return;
            var area = Rectangle.Inflate(ClientRectangle, -4, -4);
            if (area.Width < 1 || area.Height <= Font.Height) return;
            e.Graphics.FillRectangle(SystemBrushes.Control, area);
            _artwork.Draw(this, e.Graphics, _card.ArtworkKey, new Rectangle(area.X, area.Y, area.Width, area.Height - Font.Height));
            TextRenderer.DrawText(e.Graphics, _card.Label, Font, new Rectangle(area.X, area.Bottom - Font.Height, area.Width, Font.Height),
                SystemColors.ControlText, TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            if (Focused) ControlPaint.DrawFocusRectangle(e.Graphics, area);
        }
    }
}
