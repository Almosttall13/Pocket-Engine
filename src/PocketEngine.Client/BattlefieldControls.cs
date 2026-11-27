using PocketEngine.App.Presentation;
using PocketEngine.App;

namespace PocketEngine.Client;

internal class BattlefieldCardList : ListBox
{
    internal ClientMetrics? Metrics { get; set; }
    public BattlefieldCardList(string name, string accessibleName)
    {
        Name = name;
        AccessibleName = accessibleName;
        Dock = DockStyle.Fill;
        HorizontalScrollbar = true;
        IntegralHeight = false;
    }

    public CardRow? Selection
    {
        get
        {
            int index = SelectedIndex;
            return index >= 0 && index < Items.Count ? Items[index] as CardRow : null;
        }
    }

    internal void ShowRows(CardRow[] rows, Func<CardRow, string?> cue)
    {
        BeginUpdate();
        try
        {
            Items.Clear();
            Items.AddRange(rows.Select(row => cue(row) is { } hint ? row with { Label = $"{row.Label}  ·  {hint}", Cue = hint } : row).ToArray());
        }
        finally { EndUpdate(); }
    }

    protected CardRow? RowAt(Point location)
    {
        int index = IndexFromPoint(location);
        return index >= 0 && index < Items.Count && GetItemRectangle(index).Contains(location)
            ? Items[index] as CardRow : null;
    }

    internal CardRow? CardAt(Point location) => RowAt(location);
}

internal sealed record BattlefieldDrag(DecisionPresentation Request, string? CardId)
{
    public bool IsEnergy => CardId == null;
}

internal sealed class BattlefieldDragSource
{
    private const string Format = "PocketEngine.BattlefieldDrag";
    private Point _origin;
    private BattlefieldDrag? _pending;
    private (string Token, BattlefieldDrag Drag)? _active;

    public void Arm(Point origin, BattlefieldDrag? drag)
    {
        _origin = origin;
        _pending = drag;
    }

    public void Clear() => _pending = null;

    public BattlefieldDrag? Read(IDataObject? data) => _active is { } active
        && data?.GetData(Format, autoConvert: false) is string token && token == active.Token ? active.Drag : null;

    public void Move(Control owner, MouseEventArgs e, Action<BattlefieldDrag>? started = null, Action<BattlefieldDrag>? ended = null)
    {
        if (e.Button != MouseButtons.Left || _pending is not { } drag) return;
        Size threshold = SystemInformation.DragSize;
        var still = new Rectangle(_origin.X - threshold.Width / 2, _origin.Y - threshold.Height / 2, threshold.Width, threshold.Height);
        if (still.Contains(e.Location)) return;

        Clear();
        string token = Guid.NewGuid().ToString("N");
        var data = new DataObject();
        data.SetData(Format, autoConvert: false, token);
        _active = (token, drag);
        try
        {
            started?.Invoke(drag);
            owner.DoDragDrop(data, DragDropEffects.Move);
        }
        finally
        {
            _active = null;
            ended?.Invoke(drag);
        }
    }
}

internal sealed class HandControl() : BattlefieldCardList("Hand", "Your hand")
{
    private readonly BattlefieldDragSource _dragSource = new();
    public Func<string, BattlefieldDrag?>? BeginCardDrag { get; set; }
    public Func<string, bool>? IsInChoiceTray { get; set; }
    private readonly TileArtwork _tiles = new();
    private readonly ToolTip _details = new();
    private CardRow? _hover;
    public event Action<CardRow?>? PreviewChanged;

    public void UseArtwork(ICardArtwork? artwork)
    {
        _tiles.Provider = artwork;
        DrawMode = DrawMode.OwnerDrawFixed;
        MultiColumn = true;
        HorizontalScrollbar = true;
        FitTiles();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        FitTiles();
    }

    private void FitTiles()
    {
        ColumnWidth = Math.Max(100, Font.Height * 9);
        ItemHeight = Math.Clamp(ClientSize.Height - SystemInformation.HorizontalScrollBarHeight, 24, 255);
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        using var timing = Metrics?.Measure("ui.hand_card_paint") ?? default;
        if (e.Index < 0 || e.Index >= Items.Count || Items[e.Index] is not CardRow { Card: { } card } row) return;
        e.DrawBackground();
        var tile = Rectangle.Inflate(e.Bounds, -5, -3);
        if (tile.Width <= 0 || tile.Height <= Font.Height * 2) return;
        var art = new Rectangle(tile.X, tile.Y, tile.Width, tile.Height - Font.Height * 2);
        _tiles.Draw(this, e.Graphics, card.ArtworkKey, art);
        var name = new Rectangle(tile.X, art.Bottom, tile.Width, Font.Height);
        var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(e.Graphics, card.Name, Font, name, e.ForeColor, flags);
        var cue = new Rectangle(tile.X, name.Bottom, tile.Width, Font.Height);
        string? hint = IsInChoiceTray?.Invoke(card.InstanceId) == true ? "In choice tray" : row.Cue;
        if (hint != null) TextRenderer.DrawText(e.Graphics, hint, Font, cue, e.ForeColor, flags);
        e.DrawFocusRectangle();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        Preview(null);
    }

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) is Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Modifiers == Keys.None && Items.Count > 0 && e.KeyCode is Keys.Left or Keys.Right)
        {
            SelectedIndex = Math.Clamp(SelectedIndex + (e.KeyCode == Keys.Left ? -1 : 1), 0, Items.Count - 1);
            e.SuppressKeyPress = true;
        }
        base.OnKeyDown(e);
    }

    private void Preview(CardRow? row)
    {
        if (ReferenceEquals(_hover, row)) return;
        _hover = row;
        _details.SetToolTip(this, row?.Card?.Description);
        PreviewChanged?.Invoke(row);
    }

    public void ShowHand(HandPresentation? hand, Func<CardRow, string?> cue)
    {
        _dragSource.Clear();
        _hover = null;
        _details.SetToolTip(this, null);
        _tiles.Keep(hand?.Cards.Select(card => card.ArtworkKey) ?? []);
        ShowRows(hand == null ? [] : MatchRenderer.Hand(hand), cue);
    }

    public BattlefieldDrag? ReadDrag(IDataObject? data) => _dragSource.Read(data);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        _dragSource.Arm(e.Location, e.Button == MouseButtons.Left && RowAt(e.Location)?.Card is { } card
            ? BeginCardDrag?.Invoke(card.InstanceId) : null);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (e.Button == MouseButtons.None) Preview(RowAt(e.Location));
        _dragSource.Move(this, e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        _dragSource.Clear();
        base.OnMouseUp(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tiles.Dispose();
            _details.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal sealed class PlayerBoardControl : UserControl
{
    private readonly BoardCardList _active;
    private readonly BoardCardList _bench;
    private readonly BattlefieldCardList _zoneCards;
    private readonly Label _summary;
    private readonly EnergyZoneToken? _energy;
    private readonly ToolTip _details = new();
    private readonly bool _acceptsDrops;

    public PlayerBoardControl(string name, string seat, bool acceptsDrops, int benchSize)
    {
        Name = name;
        AccessibleName = $"{seat} battlefield";
        Dock = DockStyle.Fill;
        _acceptsDrops = acceptsDrops;
        _active = new BoardCardList($"{name}Active", $"{seat} Active Pokémon", 1);
        _bench = new BoardCardList($"{name}Bench", $"{seat} Bench Pokémon", benchSize);
        foreach (var slots in new[] { _active, _bench })
        {
            slots.ReadDrag = data => ReadDrag?.Invoke(data);
            slots.CanDropCard = (drag, row) => CanDropCard?.Invoke(drag, row) == true;
            slots.CardDropped = (drag, row) => CardDropped?.Invoke(drag, row);
            slots.DropRejected = drag => DropRejected?.Invoke(drag);
            slots.IsHighlightedTarget = row => IsHighlightedTarget?.Invoke(row) == true;
            if (acceptsDrops) slots.DirectMove = row => DirectMove?.Invoke(row);
        }
        _zoneCards = new BattlefieldCardList($"{name}Zones", $"{seat} discard cards");
        CardLists = [_active, _bench, _zoneCards];
        _summary = new Label
        {
            Name = acceptsDrops ? "PlayerSummary" : $"{name}Summary",
            AccessibleName = $"{seat} match statistics",
            Dock = DockStyle.Top, AutoSize = true, MaximumSize = new Size(150, 0), Padding = new Padding(2),
        };
        var stats = new Panel { Dock = DockStyle.Fill };
        stats.Controls.Add(_zoneCards);
        if (acceptsDrops)
        {
            _energy = new EnergyZoneToken();
            stats.Controls.Add(_energy);
        }
        stats.Controls.Add(_summary);
        var layout = MatchForm.Grid(3);
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 72));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 168));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(MatchForm.Section($"{seat} Active", _active), 0, 0);
        layout.Controls.Add(MatchForm.Section($"{seat} Bench", _bench), 1, 0);
        layout.Controls.Add(MatchForm.Section($"{seat} zones", stats), 2, 0);
        Controls.Add(layout);
    }

    public IReadOnlyList<BattlefieldCardList> CardLists { get; }
    public IEnumerable<CardRow> Rows => CardLists.SelectMany(list => list.Items.Cast<CardRow>());
    public Func<BattlefieldDrag, CardRow, bool>? CanDropCard { get; set; }
    public Func<IDataObject?, BattlefieldDrag?>? ReadDrag { get; set; }
    public Action<BattlefieldDrag, CardRow>? CardDropped { get; set; }
    public Action<BattlefieldDrag>? DropRejected { get; set; }
    public Func<CardRow, bool>? IsHighlightedTarget { get; set; }
    public Func<CardRow, Action?>? DirectMove { get; set; }
    public Func<string, bool>? IsInChoiceTray
    {
        set
        {
            _active.IsInChoiceTray = value;
            _bench.IsInChoiceTray = value;
        }
    }
    public EnergyZoneToken? EnergyToken => _energy;

    public bool FocusSlots() => _active.Items.Count > 0 && _active.Focus();

    public bool FocusBench()
    {
        if (_bench.Items.Cast<CardRow>().FirstOrDefault(row => row.IsNextBench) is not { } target || !_bench.Focus()) return false;
        _bench.SelectedItem = target;
        return true;
    }

    public void UseArtwork(ICardArtwork? artwork)
    {
        _active.UseArtwork(artwork);
        _bench.UseArtwork(artwork);
    }

    public void ShowBoard(PlayerBoardPresentation? board, Func<CardRow, string?> cue)
    {
        var rows = board == null ? [] : MatchRenderer.Board(board);
        bool allowDrop = _acceptsDrops && board is { OpeningHidden: false };
        _active.AllowDrop = _bench.AllowDrop = allowDrop;
        var active = board is { OpeningHidden: true }
            ? new[] { new CardRow(board.SetupReady ? "Opening board is face down" : "Waiting for opening placement") }
            : rows.Where(row => row.IsSlot && row.BenchNumber == null).ToArray();
        _active.ShowSlots(active, cue);
        _bench.ShowSlots(rows.Where(row => row.IsSlot && row.BenchNumber != null).ToArray(), cue);
        _zoneCards.ShowRows(rows.Where(row => !row.IsSlot && !row.IsDetail && row.Card != null).ToArray(), cue);
        _summary.Text = board == null ? "" :
            $"{board.PlayerId}   ·   {board.Points} points\nHand {board.HandCount}   ·   Deck {board.DeckCount}   ·   Discard {board.Discard.Length}"
            + (_energy == null ? $"\nEnergy: {board.EnergyZone.Next?.ToString() ?? "—"}" : "");
        _energy?.ShowEnergy(board?.EnergyZone.Next, available: false, armed: false);
        _details.SetToolTip(_summary, board == null ? null :
            $"Next Energy: {board.EnergyZone.Next?.ToString() ?? "—"}\nQueue: {MatchRenderer.Join(board.EnergyZone.Queue)}"
            + $"\nEnergy discard: {MatchRenderer.Join(board.EnergyZone.Discard)}"
            + (board.StandingEffects.IsEmpty ? "" : $"\n{MatchRenderer.Join(board.StandingEffects)}"));
    }

    public void ShowOpening(OpeningPresentation opening, PlaceOpeningIntent? draft)
    {
        var active = opening.Candidates.FirstOrDefault(card => card.InstanceId == draft?.ActiveId);
        _active.ShowSlots([new CardRow(active?.Name ?? "Active: —", active, IsSlot: true)], _ => "Opening slot");
        var bench = draft?.BenchIds.Select(id => opening.Candidates.First(card => card.InstanceId == id)).ToArray() ?? [];
        _bench.ShowSlots(Enumerable.Range(0, opening.BenchLimit).Select(index =>
        {
            var card = index < bench.Length ? bench[index] : null;
            return new CardRow(card?.Name ?? $"Bench {index + 1}: —", card, BenchNumber: index + 1,
                IsSlot: true, IsNextBench: index == bench.Length);
        }).ToArray(), _ => null);
    }

    public bool TryDrop(BattlefieldDrag drag, CardRow row) => _active.TryDrop(drag, row) || _bench.TryDrop(drag, row);

    protected override void Dispose(bool disposing)
    {
        if (disposing) _details.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed class BoardCardList(string name, string accessibleName, int columns)
    : BattlefieldCardList(name, accessibleName)
{
    private readonly TileArtwork _tiles = new();
    private readonly ToolTip _tooltip = new();
    private CardRow? _pointed;
    private (CardRow Row, Action Move)? _directClick;
    public Func<BattlefieldDrag, CardRow, bool>? CanDropCard { get; set; }
    public Func<IDataObject?, BattlefieldDrag?>? ReadDrag { get; set; }
    public Action<BattlefieldDrag, CardRow>? CardDropped { get; set; }
    public Action<BattlefieldDrag>? DropRejected { get; set; }
    public Func<CardRow, bool>? IsHighlightedTarget { get; set; }
    public Func<CardRow, Action?>? DirectMove { get; set; }
    public Func<string, bool>? IsInChoiceTray { get; set; }

    public void UseArtwork(ICardArtwork? artwork)
    {
        _tiles.Provider = artwork;
        DrawMode = DrawMode.OwnerDrawFixed;
        MultiColumn = true;
        FitTiles();
    }

    public void ShowSlots(CardRow[] rows, Func<CardRow, string?> cue)
    {
        _directClick = null;
        var cards = rows.Select(row => row.Card is { } card ? row with
            {
                Label = $"{row.Label} · Damage {card.Damage} · Energy {MatchRenderer.Join(card.AttachedEnergy)}"
                    + $" · Status {MatchRenderer.Join(card.StatusConditions)} · Tools {MatchRenderer.Join(card.AttachedTools)}",
            } : row)
            .ToArray();
        _tiles.Keep(rows.Where(row => row.Card != null).Select(row => row.Card!.ArtworkKey));
        _pointed = null;
        _tooltip.SetToolTip(this, null);
        ShowRows(cards, cue);
    }

    protected override void WndProc(ref Message message)
    {
        const int leftDown = 0x0201, leftUp = 0x0202, leftDoubleClick = 0x0203;
        if (message.Msg is leftDown or leftUp or leftDoubleClick)
        {
            long packed = message.LParam.ToInt64();
            var row = RowAt(new Point(unchecked((short)packed), unchecked((short)(packed >> 16))));
            if (message.Msg is leftDown or leftDoubleClick)
            {
                // Capture the move before native selection changes the selected hand card.
                _directClick = row != null && DirectMove?.Invoke(row) is { } move ? (row, move) : null;
            }
            else
            {
                var click = _directClick;
                _directClick = null;
                base.WndProc(ref message);
                if (click is { } captured && ReferenceEquals(captured.Row, row)) captured.Move();
                return;
            }
        }
        base.WndProc(ref message);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        FitTiles();
    }

    private void FitTiles()
    {
        ColumnWidth = Math.Max(Font.Height * 4, (ClientSize.Width - 2) / Math.Max(1, columns));
        ItemHeight = Math.Clamp(ClientSize.Height - SystemInformation.HorizontalScrollBarHeight, 24, 255);
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        using var timing = Metrics?.Measure("ui.board_card_paint") ?? default;
        if (e.Index < 0 || e.Index >= Items.Count || Items[e.Index] is not CardRow row) return;
        e.DrawBackground();
        var tile = Rectangle.Inflate(e.Bounds, -4, -3);
        if (tile.Width < 8 || tile.Height < Font.Height * 2) return;
        bool target = IsHighlightedTarget?.Invoke(row) == true;
        bool picked = row.Card is { } offered && IsInChoiceTray?.Invoke(offered.InstanceId) == true;
        string heading = picked ? "In choice tray"
            : target && row.IsNextBench ? "Bench here"
            : target && row.Cue == "Opening slot" ? "Set Active"
            : row.Cue == "Actions" ? "Actions"
            : target ? row.Cue == "Choice" ? "Choice target" : "Target"
            : !row.IsSlot ? row.Label
            : row.Card == null && row.BenchNumber is int n ? $"Slot {n}"
            : "";
        int line = Font.Height;
        int header = line;
        var headingBounds = new Rectangle(tile.X, tile.Y, tile.Width, header);
        if (row.Cue == "Actions" && !SystemInformation.HighContrast)
        {
            Size size = TextRenderer.MeasureText(heading, Font);
            int width = Math.Min(tile.Width, size.Width + 6);
            headingBounds = new Rectangle(tile.X + (tile.Width - width) / 2, tile.Y, width, header);
            e.Graphics.FillRectangle(SystemBrushes.ControlLight, headingBounds);
            DrawText(e, heading, headingBounds, Font, SystemColors.ControlText);
        }
        else if (heading.Length > 0) DrawText(e, heading, headingBounds, Font);
        if (row.Card is { } card)
        {
            bool active = row.IsSlot && row.BenchNumber == null;
            string? tools = card.AttachedTools.IsEmpty ? null : $"Tool: {MatchRenderer.Join(card.AttachedTools)}";
            int details = (card.MaxHp.HasValue ? line * 2 + 2 : 0) + (tools == null ? 0 : line);
            bool beside = active && tile.Width >= line * 10;
            var art = beside
                ? new Rectangle(tile.X, tile.Y + header, tile.Width / 2, tile.Height - header)
                : new Rectangle(tile.X, tile.Y + header, tile.Width, tile.Height - header - line - details);
            _tiles.Draw(this, e.Graphics, card.ArtworkKey, art);
            int nameY = beside ? tile.Y + header + Math.Max(0, (tile.Height - header - line - details) / 2)
                : tile.Bottom - line - details;
            int textX = beside ? art.Right + 3 : tile.X;
            int textWidth = tile.Right - textX;
            DrawText(e, card.Name, new Rectangle(textX, nameY, textWidth, line), Font);
            if (card.MaxHp is int hp)
            {
                using var bold = new Font(Font.FontFamily, Font.SizeInPoints + 1, FontStyle.Bold);
                DrawText(e, $"{Math.Max(0, hp - card.Damage)}/{hp} HP" + (card.Damage > 0 ? $" · −{card.Damage}" : ""),
                    new Rectangle(textX, nameY + line, textWidth, line + 2), bold);
                BoardSymbols.Draw(e.Graphics, Font, e.ForeColor, new Rectangle(textX, nameY + line * 2 + 2, textWidth, line), card);
            }
            if (tools != null)
                DrawText(e, tools, new Rectangle(textX, nameY + details, textWidth, line), Font);
        }
        else if (row.IsSlot)
        {
            using var border = new Pen(SystemColors.ControlDark) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot };
            e.Graphics.DrawRectangle(border, Rectangle.Inflate(tile, -1, -1));
            DrawText(e, target && row.IsNextBench ? "Click or drop" : "Empty",
                new Rectangle(tile.X, tile.Y + (tile.Height - line) / 2, tile.Width, line), Font);
        }
        if (target)
        {
            using var border = new Pen(e.ForeColor, 2)
            {
                DashStyle = picked ? System.Drawing.Drawing2D.DashStyle.Solid : System.Drawing.Drawing2D.DashStyle.Dash,
            };
            e.Graphics.DrawRectangle(border, Rectangle.Inflate(tile, -1, -1));
        }
        e.DrawFocusRectangle();
    }

    private static void DrawText(DrawItemEventArgs e, string text, Rectangle bounds, Font font, Color? color = null) =>
        TextRenderer.DrawText(e.Graphics, text, font, bounds, color ?? e.ForeColor, TextFormatFlags.HorizontalCenter
            | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var row = RowAt(e.Location);
        if (ReferenceEquals(row, _pointed)) return;
        _pointed = row;
        _tooltip.SetToolTip(this, row?.Card is { } card ? card.Description : row?.Label);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _pointed = null;
        _tooltip.SetToolTip(this, null);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tiles.Dispose();
            _tooltip.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void OnDragEnter(DragEventArgs e) => OnDragOver(e);

    protected override void OnDragOver(DragEventArgs e)
    {
        var row = RowAt(PointToClient(new Point(e.X, e.Y)));
        e.Effect = ReadDrag?.Invoke(e.Data) is { } drag && row != null && Accepts(drag, row)
            ? DragDropEffects.Move : DragDropEffects.None;
    }

    protected override void OnDragDrop(DragEventArgs e)
    {
        var row = RowAt(PointToClient(new Point(e.X, e.Y)));
        if (ReadDrag?.Invoke(e.Data) is { } drag && row != null) TryDrop(drag, row);
    }

    internal bool TryDrop(BattlefieldDrag drag, CardRow row)
    {
        if (!Items.Contains(row)) return false;
        if (!Accepts(drag, row)) { DropRejected?.Invoke(drag); return false; }
        CardDropped?.Invoke(drag, row);
        return true;
    }

    private bool Accepts(BattlefieldDrag drag, CardRow row) => AllowDrop && Items.Contains(row) && CanDropCard?.Invoke(drag, row) == true;

}
