using System.Collections.Immutable;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The sheet that shows cards which are not on the table (Milestone 6 G2): those an effect showed the player, and a discard pile that was tapped. A reveal stays,
/// whatever is published behind it, until it is closed; the next one then follows (<see cref="RevealLedger"/>). A pile closes with a new publication, like every
/// drawer (invariant 4). Back, Escape, Close and a tap beside the sheet close it. Its cards take hover, hold and tap like any other card: the previews and the
/// inspected card lie over it.
/// </summary>
internal sealed class CardSheet
{
    private readonly TableContext _table;
    /// <summary>For a table without a session (the start screen's preview).</summary>
    private readonly RevealLedger _own = new();
    private readonly List<CardTile> _tiles = [];
    private RevealPresentation? _reveal;
    /// <summary>The player whose discard pile is open.</summary>
    private string? _pile;
    private string? _drawn;
    private Border? _sheet;
    private Control? _returnFocus;
    private double _width = TableGeometry.PhoneWidth;

    public CardSheet(TableContext table)
    {
        _table = table;
        Layer = new SheetLayer(table) { Name = "card_sheet_layer" };
    }

    /// <summary>The sheet's layer: over the choice and the result, under the read-only preview and the overlay.</summary>
    public SheetLayer Layer { get; }
    public bool Visible => Layer.IsOpen;
    /// <summary>A card on the sheet.</summary>
    public CardTile? TileOf(string id) => _tiles.FirstOrDefault(t => t.Card.InstanceId == id);
    /// <summary>The cards on the sheet, in the order they are drawn.</summary>
    public ImmutableArray<CardPresentation> Cards { get; private set; } = [];
    /// <summary>The reveal on screen, or null.</summary>
    public RevealPresentation? Reveal => Visible ? _reveal : null;
    private RevealLedger Ledger => _table.Session?.Reveals ?? _own;

    /// <summary>Opens a discard pile, its last card first.</summary>
    public void OpenPile(string player) { _pile = player; Show(again: true); }

    /// <summary>A render: a pile closes with a new publication, a reveal stays, and a table drawn from scratch draws the sheet again.</summary>
    public void Rendered(bool newPublication, bool rebuilt)
    {
        if (newPublication) _pile = null;
        Show(rebuilt);
    }

    /// <summary>Closes what is open. The next reveal, if there is one, takes its place.</summary>
    public void Close()
    {
        if (_reveal is { } reveal) Ledger.Close(reveal); else _pile = null;
        Show(again: false);
    }

    private void Show(bool again)
    {
        var model = _table.Model;
        _reveal = model == null ? null : Ledger.Next(model);
        if (_reveal != null) _pile = null;
        string? wanted = _reveal is { } next ? "reveal:" + next.EventSequence.ToString(CultureInfo.InvariantCulture) : _pile;
        if (wanted == null || model == null) { Clear(); return; }
        if (wanted == _drawn && !again) return;
        bool same = wanted == _drawn;
        _drawn = wanted;
        if (_reveal is { } reveal) Draw(reveal.Text, reveal.Cards, null, same);
        else
        {
            var board = model.Player.PlayerId == _pile ? model.Player : model.Opponent;
            Draw(_table.T(ReferenceEquals(board, model.Player) ? "discard-yours" : "discard-opponent"), [.. board.Discard.Reverse()], EnergyLine(board), same);
        }
    }

    private void Clear()
    {
        if (_drawn == null) return;
        _drawn = null; _sheet = null; _tiles.Clear(); Cards = [];
        Layer.Close();
        if (_returnFocus is { } previous && TopLevel.GetTopLevel(previous) == _table.TopLevel) previous.Focus();
        _returnFocus = null;
        _table.Interaction.PositionParked();
    }

    /// <summary>The Energy in a player's discard pile, by type: "Energy: 2 Fire Energy, 1 Water Energy"; null when there is none.</summary>
    private TextBlock? EnergyLine(PlayerBoardPresentation board)
    {
        if (board.EnergyZone.Discard.IsEmpty) return null;
        string text = _table.T("discard-energy") + " " + string.Join(", ", board.EnergyZone.Discard.GroupBy(type => type).OrderBy(g => g.Key)
            .Select(g => string.Format(CultureInfo.InvariantCulture, _table.T("discard-energy-count"), g.Count(), SceneText.Energy(g.Key, _table.Spanish))));
        return ChoiceSurfaces.WithEnergy(SceneText.Prose(text, 14 * _table.TextScale), text, _table.Spanish);
    }

    private void Draw(string title, ImmutableArray<CardPresentation> cards, TextBlock? note, bool again)
    {
        double scale = _table.TextScale;
        _table.Interaction.HidePreviewAndParked();
        if (!Visible) _returnFocus = _table.TopLevel?.FocusManager?.GetFocusedElement() as Control;
        Cards = cards; _tiles.Clear();
        var heading = SceneText.Name(title + " (" + cards.Length.ToString(CultureInfo.InvariantCulture) + ")", 16 * scale);
        heading.Name = "card_sheet_title"; heading.TextWrapping = TextWrapping.Wrap; heading.TextTrimming = TextTrimming.None;
        var body = new StackPanel { Spacing = 12 };
        if (note != null) { note.Name = "card_sheet_note"; body.Children.Add(note); }
        if (cards.IsEmpty) body.Children.Add(SceneText.Prose(_table.T("discard-empty"), 14 * scale));
        var wrap = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, ItemSpacing = Gap, LineSpacing = Gap };
        // The sheet outlives the publication it was opened on, so its art is asked for as long as it is the sheet on screen.
        Border? sheet = null;
        foreach (var card in cards)
        {
            var tile = new CardTile(card, true, scale, _table.Artwork, _table.Art(card), () => ReferenceEquals(sheet, _sheet) && _table.Machine.SurfaceToken.IsLive, _table.Spanish)
                { Kind = TargetKind.ShownCard };
            tile.Name = "shown_" + tile.Name;
            _tiles.Add(tile); wrap.Children.Add(tile);
        }
        body.Children.Add(wrap);
        var scroll = new ScrollViewer { Name = "card_sheet_scroll", Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var close = ClientTheme.Primary(new Button { Name = "card_sheet_close", Content = SceneText.Name(_table.T("close"), 15 * scale), MinHeight = 48, HorizontalAlignment = HorizontalAlignment.Stretch });
        close.Click += (_, _) => { if (ReferenceEquals(sheet, _sheet)) Close(); };
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 12, Margin = new Thickness(Inset) };
        Grid.SetRow(scroll, 1); Grid.SetRow(close, 2);
        root.Children.Add(heading); root.Children.Add(scroll); root.Children.Add(close);
        _sheet = sheet = new Border { Name = "card_sheet", Background = ClientTheme.Brush("surface"), CornerRadius = new CornerRadius(14), Child = root };
        OverlayHost.Place(OverlaySurface.Cards, sheet, _width);
        Size();
        Layer.Show(sheet, sheet, SheetWay.Rise, again: again);
        close.Focus();
    }

    private const double Inset = 14, Gap = 10;

    /// <summary>The table is laid out at this size: the sheet takes the width it has in a window like that, three cards across on a phone.</summary>
    public void Follow(Size size) { _width = size.Width; if (_sheet != null) { OverlayHost.Place(OverlaySurface.Cards, _sheet, _width); Size(); } }

    private void Size()
    {
        double room = OverlaySurface.Cards.Within(_width, 0).Width - 2 * Inset;
        double width = Math.Clamp(Math.Floor((room - 2 * Gap) / 3), 72, 150);
        foreach (var tile in _tiles) { tile.Width = width; tile.Height = width * 1.38; }
    }
}
