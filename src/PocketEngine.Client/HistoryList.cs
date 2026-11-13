using PocketEngine.App.Presentation;

namespace PocketEngine.Client;

internal sealed class HistoryList : ListBox
{
    public void ShowSnapshot(IReadOnlyList<HistoryRowPresentation> rows)
    {
        int existing = Items.Count;
        bool append = existing > 0 && existing <= rows.Count && ReferenceEquals(Items[existing - 1], rows[existing - 1]);
        ShowRows(append ? rows.Skip(existing) : rows, reset: !append);
    }

    public HistoryList()
    {
        Name = "History";
        AccessibleName = "Match history";
        Dock = DockStyle.Fill;
        HorizontalScrollbar = true;
        IntegralHeight = false;
        DrawMode = DrawMode.OwnerDrawFixed;
        ItemHeight = Font.Height + 4;
    }

    public void ShowRows(IEnumerable<HistoryRowPresentation> rows, bool reset)
    {
        var additions = rows.ToArray();
        if (!reset && additions.Length == 0) return;
        BeginUpdate();
        try
        {
            if (reset)
            {
                Items.Clear();
                HorizontalExtent = 0;
            }
            Items.AddRange(additions);
            if (additions.Length == 0) return;
            HorizontalExtent = Math.Max(HorizontalExtent, additions.Max(row => TextRenderer.MeasureText(row.Text, Font).Width) + 25);
            TopIndex = Items.Count - 1;
        }
        finally { EndUpdate(); }
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        ItemHeight = Font.Height + 4;
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= Items.Count) return;
        e.DrawBackground();
        if (Items[e.Index] is HistoryRowPresentation row)
        {
            string icon = row.Kind switch
            {
                MatchCueKind.Energy => "⚡",
                MatchCueKind.Played => "▣",
                MatchCueKind.Attack => "⚔",
                MatchCueKind.Damage => "−",
                MatchCueKind.Knockout => "×",
                MatchCueKind.Point => "★",
                _ => "·",
            };
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(e.Graphics, icon, Font, new Rectangle(e.Bounds.X, e.Bounds.Y, 25, e.Bounds.Height),
                e.ForeColor, flags | TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(e.Graphics, row.Text, Font, new Rectangle(e.Bounds.X + 25, e.Bounds.Y,
                Math.Max(0, e.Bounds.Width - 25), e.Bounds.Height), e.ForeColor, flags);
        }
        e.DrawFocusRectangle();
    }
}
