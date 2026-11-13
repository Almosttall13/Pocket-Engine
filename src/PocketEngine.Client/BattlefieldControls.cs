using PocketEngine.App.Presentation;

namespace PocketEngine.Client;

internal abstract class BattlefieldCardList : ListBox
{
    protected BattlefieldCardList(string name, string accessibleName)
    {
        Name = name;
        AccessibleName = accessibleName;
        Dock = DockStyle.Fill;
        HorizontalScrollbar = true;
        IntegralHeight = false;
    }

    public CardRow? Selection => SelectedItem as CardRow;

    protected void ShowRows(CardRow[] rows, Func<CardRow, string?> cue)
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
        return index < 0 || !GetItemRectangle(index).Contains(location) ? null : Items[index] as CardRow;
    }
}

internal sealed record HandDrag(DecisionPresentation Request, string CardId);

internal sealed class HandControl() : BattlefieldCardList("Hand", "Your hand")
{
    private const string DragFormat = "PocketEngine.HandCard";
    private Point? _dragStart;
    private HandDrag? _drag;
    private (string Token, HandDrag Drag)? _activeDrag;
    public Func<string, HandDrag?>? BeginCardDrag { get; set; }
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
        if (row.Cue != null) TextRenderer.DrawText(e.Graphics, row.Cue, Font, cue, e.ForeColor, flags);
        e.DrawFocusRectangle();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        Preview(null);
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        if (SelectedIndex < 0 && Items.Count > 0) SelectedIndex = 0;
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
        _drag = null;
        _activeDrag = null;
        _hover = null;
        _details.SetToolTip(this, null);
        _tiles.Keep(hand?.Cards.Select(card => card.ArtworkKey) ?? []);
        ShowRows(hand == null ? [] : MatchRenderer.Hand(hand), cue);
    }

    public HandDrag? ReadDrag(IDataObject? data) => _activeDrag is { } active
        && data?.GetData(DragFormat, autoConvert: false) is string token && token == active.Token ? active.Drag : null;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        _drag = e.Button == MouseButtons.Left && RowAt(e.Location)?.Card is { } card
            ? BeginCardDrag?.Invoke(card.InstanceId) : null;
        _dragStart = _drag == null ? null : e.Location;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (e.Button == MouseButtons.None) Preview(RowAt(e.Location));
        if (e.Button != MouseButtons.Left || _dragStart is not { } start || _drag is not { } drag) return;
        Size threshold = SystemInformation.DragSize;
        var still = new Rectangle(start.X - threshold.Width / 2, start.Y - threshold.Height / 2, threshold.Width, threshold.Height);
        if (still.Contains(e.Location)) return;
        _dragStart = null;
        _drag = null;
        string token = Guid.NewGuid().ToString("N");
        var data = new DataObject();
        data.SetData(DragFormat, autoConvert: false, token);
        _activeDrag = (token, drag);
        try { DoDragDrop(data, DragDropEffects.Move); }
        finally { _activeDrag = null; }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        _dragStart = null;
        _drag = null;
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

internal sealed class PlayerBoardControl(string name, string accessibleName, bool acceptsDrops)
    : BattlefieldCardList(name, accessibleName)
{
    private readonly TileArtwork _tiles = new();
    private readonly ToolTip _tooltip = new();
    private CardRow? _pointed;
    public Func<HandDrag, CardRow, bool>? CanDropCard { get; set; }
    public Func<IDataObject?, HandDrag?>? ReadDrag { get; set; }
    public Action<HandDrag, CardRow>? CardDropped { get; set; }
    public Func<CardRow, bool>? IsHighlightedTarget { get; set; }

    public void UseArtwork(ICardArtwork? artwork)
    {
        _tiles.Provider = artwork;
        DrawMode = DrawMode.OwnerDrawFixed;
        MultiColumn = true;
        FitTiles();
    }

    public void ShowBoard(PlayerBoardPresentation? board, StadiumPresentation? stadium, Func<CardRow, string?> cue)
    {
        AllowDrop = acceptsDrops && board != null;
        var rows = board == null ? [] : MatchRenderer.Board(board, stadium)
            .Where(row => !row.IsDetail && (row.IsSlot || row.Card != null || board.OpeningHidden && row.Label.Contains("opening", StringComparison.OrdinalIgnoreCase)))
            .Select(row => row.IsSlot && row.Card is { } card ? row with
            {
                Label = $"{row.Label} · Damage {card.Damage} · Energy {MatchRenderer.Join(card.AttachedEnergy)} · Status {MatchRenderer.Join(card.StatusConditions)}",
            } : row)
            .ToArray();
        _tiles.Keep(rows.Where(row => row.Card != null).Select(row => row.Card!.ArtworkKey));
        _pointed = null;
        _tooltip.SetToolTip(this, null);
        ShowRows(rows, cue);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        FitTiles();
    }

    private void FitTiles()
    {
        ColumnWidth = Math.Max(Font.Height * 8, (ClientSize.Width - 4) / 4);
        ItemHeight = Math.Clamp(ClientSize.Height - SystemInformation.HorizontalScrollBarHeight, 24, 255);
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= Items.Count || Items[e.Index] is not CardRow row) return;
        e.DrawBackground();
        var tile = Rectangle.Inflate(e.Bounds, -4, -3);
        if (tile.Width < 8 || tile.Height < Font.Height * 2) return;
        bool target = IsHighlightedTarget?.Invoke(row) == true;
        string heading = row.IsSlot ? row.BenchNumber is int n ? $"Bench {n}" : "Active" : row.Label;
        if (target) heading += row.Cue == "Choice" ? " · Choice target" : " · Target";
        else if (row.Cue == "Actions") heading += " · Actions";
        int line = Font.Height;
        DrawText(e, heading, new Rectangle(tile.X, tile.Y, tile.Width, line), Font);
        if (row.Card is { } card)
        {
            bool active = row.IsSlot && row.BenchNumber == null;
            int details = card.MaxHp.HasValue ? line * 2 + 2 : 0;
            var art = new Rectangle(tile.X, tile.Y + line, tile.Width, tile.Height - line * 2 - details);
            if (!active) art.Inflate(-Math.Min(16, art.Width / 8), -Math.Max(0, art.Height / 9));
            _tiles.Draw(this, e.Graphics, card.ArtworkKey, art);
            int nameY = tile.Bottom - line - details;
            DrawText(e, card.Name, new Rectangle(tile.X, nameY, tile.Width, line), Font);
            if (card.MaxHp is int hp)
            {
                using var bold = new Font(Font.FontFamily, Font.SizeInPoints + 1, FontStyle.Bold);
                DrawText(e, $"{Math.Max(0, hp - card.Damage)}/{hp} HP" + (card.Damage > 0 ? $" · −{card.Damage}" : ""),
                    new Rectangle(tile.X, nameY + line, tile.Width, line + 2), bold);
                BoardSymbols.Draw(e.Graphics, Font, e.ForeColor, new Rectangle(tile.X, tile.Bottom - line, tile.Width, line), card);
            }
        }
        else if (row.IsSlot)
            DrawText(e, "Empty", new Rectangle(tile.X, tile.Y + line, tile.Width, line), Font);
        if (target)
        {
            using var border = new Pen(e.ForeColor) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
            e.Graphics.DrawRectangle(border, Rectangle.Inflate(tile, -1, -1));
        }
        e.DrawFocusRectangle();
    }

    private static void DrawText(DrawItemEventArgs e, string text, Rectangle bounds, Font font) =>
        TextRenderer.DrawText(e.Graphics, text, font, bounds, e.ForeColor, TextFormatFlags.HorizontalCenter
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

    internal bool TryDrop(HandDrag drag, CardRow row)
    {
        if (!Accepts(drag, row)) return false;
        CardDropped?.Invoke(drag, row);
        return true;
    }

    private bool Accepts(HandDrag drag, CardRow row) => AllowDrop && Items.Contains(row) && CanDropCard?.Invoke(drag, row) == true;

}
