using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>What the overlay holds: the Battle Log (left panel), match status (right panel), the menu sheet, Settings, Concede's confirmation, New match, the match history, its Clear's confirmation, the card browser, the decks or playing with someone nearby.</summary>
internal enum DrawerKind { None = 0, History = 1, Status = 2, Menu = 3, Settings = 4, Concede = 5, NewMatch = 6, Results = 7, ClearResults = 8, Library = 9, Decks = 10, Nearby = 11 }

/// <summary>One thing open over the table: a drawer, an inspected card or the offer chooser, with the publication it was opened on.</summary>
/// <param name="FromInspection">The offer chooser was opened from an inspected card's row, so Back closes it like the card.</param>
internal sealed record OverlayEntry(DrawerKind Drawer, CardPresentation? Card, ImmutableArray<ActionPresentation> Offers, DisplayStamp? Stamp, bool FromInspection = false)
{
    public static OverlayEntry Of(DrawerKind drawer) => new(drawer, null, [], null);
    public static OverlayEntry Inspecting(CardPresentation card) => new(DrawerKind.None, card, [], null);
    public static OverlayEntry Choosing(ImmutableArray<ActionPresentation> offers, DisplayStamp stamp, bool fromInspection) => new(DrawerKind.None, null, offers, stamp, fromInspection);
}

/// <summary>
/// The overlay over the table (Milestone 4 B4, TD-01): drawers (the menu, Settings, Concede, New match, the match history, the Battle Log and match status), the
/// inspected card and the offer chooser. One entry is open at a time and Back and Escape close it (invariant 3's overlay step); the same
/// publication drawn again opens it again, a new one closes it (invariant 4). The sheets' contents are small builders
/// (<see cref="TableSheets"/>, <see cref="NewMatchSheet"/>, <see cref="ResultHistorySheet"/>, <see cref="SidePanels"/>, <see cref="OfferActions"/>).
/// </summary>
internal sealed class OverlayHost
{
    private readonly TableContext _table;
    private Control? _returnFocus;
    private OverlayEntry? _open;
    private (OverlaySurface Surface, Border Border)? _placed;
    private double _width = TableGeometry.PhoneWidth;

    public OverlayHost(TableContext table)
    {
        _table = table;
        Sheets = new TableSheets(table, this);
        NewMatch = new NewMatchSheet(table, this);
        Nearby = new NearbySheet(table, this);
        History = new ResultHistorySheet(table, this);
        Offers = new OfferActions(table, this);
        // A tap on the scrim itself closes a drawer or inspection, or steps back out of targeting (the table's input and router).
        Layer = new SheetLayer(table);
        Grid.SetRowSpan(Layer, 2);
    }

    public TableSheets Sheets { get; }
    public NewMatchSheet NewMatch { get; }
    public NearbySheet Nearby { get; }
    public ResultHistorySheet History { get; }
    public OfferActions Offers { get; }
    /// <summary>The overlay's layer, over everything else on the table.</summary>
    public SheetLayer Layer { get; }
    /// <summary>The inspected card's view while one is open.</summary>
    public CardInspection? Inspection { get; private set; }
    /// <summary>The screen over the table while one is open: the card browser or the decks.</summary>
    private IOverlayScreen? _screen;
    /// <summary>The card browser while it is open.</summary>
    public CardBrowser? Library => _screen as CardBrowser;
    /// <summary>The decks while they are open.</summary>
    public DeckScreen? Decks => _screen as DeckScreen;
    /// <summary>The open drawer's scroller, so a redraw of New match keeps where it was scrolled to.</summary>
    public ScrollViewer? DrawerScroll { get; private set; }
    public DrawerKind Drawer => _open?.Drawer ?? DrawerKind.None;
    public bool Visible => Layer.IsOpen;
    /// <summary>Whether Back or a tap on the scrim closes what is open (a drawer or an inspected card; the offer chooser cancels targeting instead).</summary>
    public bool Closable => Inspection != null || Drawer != DrawerKind.None || _open?.FromInspection == true;
    public bool NewMatchShown => Drawer == DrawerKind.NewMatch && Visible;

    /// <summary>
    /// A render drew <paramref name="change"/>: the same publication opens what was open again (its content follows the session's state), a new
    /// one closes it (invariant 4).
    /// </summary>
    public void Rendered(PublicationChange change)
    {
        // Such a screen shows no match, so nothing a match does closes it.
        if (_screen?.Fits(_table) == true) return;
        Nearby.Follow();
        var open = _open;
        bool again = change == PublicationChange.Same;
        // Drawn again, it is not seen to come in again. What a new publication closes was not put away by the player.
        if (again && open != null) Unhold(); else Forget(over: true);
        // Someone may be on their way in, whatever the match on the table does meanwhile; the match with them closes it.
        bool stays = open?.Drawer is DrawerKind.Library or DrawerKind.Decks || open?.Drawer == DrawerKind.Nearby && change != PublicationChange.NewScope;
        // A table that was made again finds the invitation still open. One that is being dealt is the match drawn here.
        if (open == null && change == PublicationChange.First && _table.Lan is { Inviting: true, Stage: not LanStage.Dealing }) { Open(DrawerKind.Nearby); return; }
        if (change != PublicationChange.Same && !stays || open == null) return;
        _again = again;
        try
        {
            if (open.Card != null) Inspect(open.Card);
            else if (open.Drawer != DrawerKind.None) Open(open.Drawer);
            else if (!open.Offers.IsEmpty && open.Stamp == _table.Stamp && open.Stamp is { } stamp) ShowOffers(open.Offers, stamp, open.FromInspection);
        }
        finally { _again = false; }
        if (_open == null) Forget(over: true); // it is no longer there to be opened
    }
    /// <summary>What is open is drawn again.</summary>
    private bool _again;

    /// <summary>Drops what was open without drawing (another match, or the table is drawn from scratch).</summary>
    /// <param name="over">It ends by itself: it fades where it is.</param>
    public void Forget(bool over = false) { Unhold(); Layer.Close(over); }
    private void Unhold()
    {
        _open = null; Inspection = null; _screen = null; _placed = null;
        _table.ClearAdmissions(this);
    }

    public void Open(DrawerKind drawer)
    {
        _table.Interaction.HidePreviewAndParked();
        bool again = _again || Visible && _open?.Drawer == drawer;
        // An invitation is only open while its sheet is.
        if (_open?.Drawer == DrawerKind.Nearby && drawer != DrawerKind.Nearby) _table.Lan?.Cancel();
        _open = OverlayEntry.Of(drawer);
        _table.ClearAdmissions(this);
        _returnFocus ??= _table.TopLevel?.FocusManager?.GetFocusedElement() as Control;
        Inspection = null; _screen = null;
        if (drawer == DrawerKind.Library) { ShowScreen("card_browser_sheet", new CardBrowser(_table, Close), again); return; }
        if (drawer == DrawerKind.Decks) { if (_table.Session is { } session) ShowScreen("deck_sheet", new DeckScreen(_table, session, NewMatch.Ruleset(session), _request, LeaveDecks), again); return; }
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        var close = new Button { Content = SceneText.Prose(_table.T("close"), 15), MinHeight = 48, HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => Close(); root.Children.Add(close);
        Button? footer = null;
        Control content = drawer switch
        {
            DrawerKind.Menu => Sheets.Menu(), DrawerKind.Concede => Sheets.Concede(), DrawerKind.Settings => Sheets.Settings(),
            DrawerKind.NewMatch => NewMatch.Content(out footer), DrawerKind.Nearby => Nearby.Content(),
            DrawerKind.Results => History.Content(out footer), DrawerKind.ClearResults => History.Confirm(), _ => _table.Panels.Content(drawer == DrawerKind.History, this),
        };
        var scroll = DrawerScroll = new ScrollViewer { Content = content, Name = "drawer_scroll" }; Grid.SetRow(scroll, 1); root.Children.Add(scroll);
        // New match keeps Start below the list, and the match history Clear, always in reach however far the list is scrolled.
        if (footer != null)
        {
            Grid.SetRow(footer, 2); root.Children.Add(footer);
            // The startup measurement's second step: the sheet Start opened is laid out, its Start in reach.
            if (drawer == DrawerKind.NewMatch && _table.Session?.Started == false) _table.Coordinator.Diagnostics.NewMatchSheetShown(started: false);
        }
        // The Battle Log opens at its newest line.
        if (drawer == DrawerKind.History) SidePanels.ScrollToEndOnce(scroll);
        // The menu is a sheet over the board's lower left, by the menu button; the other panels sit in the middle.
        // New match is a sheet from the bottom edge, only as tall as its list needs.
        var surface = drawer switch { DrawerKind.Menu or DrawerKind.Concede or DrawerKind.ClearResults => OverlaySurface.Menu, DrawerKind.NewMatch or DrawerKind.Nearby => OverlaySurface.NewMatch, _ => OverlaySurface.Drawer };
        var sheet = Placed(surface, new Border { Name = drawer switch { DrawerKind.NewMatch => "new_match_sheet", DrawerKind.Nearby => "nearby_sheet", _ => null }, Background = ClientTheme.Brush("surface"),
            CornerRadius = new CornerRadius(14), Padding = new Thickness(6), Child = root });
        // Each comes from an edge of its own: the menu and the Battle Log from the left, where their buttons are, and New match from the bottom, where it stays.
        if (drawer == DrawerKind.Nearby) Nearby.MakeRoom(sheet);
        Layer.Show(sheet, sheet, drawer switch { DrawerKind.NewMatch or DrawerKind.Nearby => SheetWay.Bottom, DrawerKind.Settings or DrawerKind.Status or DrawerKind.Results => SheetWay.Right, _ => SheetWay.Left }, again: again);
        close.Focus();
    }

    private void ShowScreen<T>(string name, T screen, bool again) where T : Control, IOverlayScreen
    {
        _screen = screen;
        var sheet = Placed(OverlaySurface.Library, new Border { Name = name, Background = ClientTheme.Brush("surface"), Child = screen });
        Layer.Show(sheet, sheet, SheetWay.Rise, again: again);
    }

    /// <summary>Where a card is read on the screen that is open.</summary>
    internal SheetLayer? Reader => Library?.Reader ?? Decks?.Reader;
    /// <summary>Whatever moves over the table is where it goes.</summary>
    public void Settle() { Layer.Settle(); Reader?.Settle(); Decks?.Rides.Stop(); }

    /// <summary>The app goes to the background: true when such a screen is open, which stays.</summary>
    public bool PauseScreen() { _screen?.Pause(); return _screen != null; }

    /// <summary>What New match asked the open decks for; null when they were opened from the menu.</summary>
    private DeckRequest? _request;

    /// <summary>Opens the decks, from the menu or, with a request, to choose one for New match.</summary>
    public void OpenDecks(DeckRequest? request = null) { _request = request; Open(DrawerKind.Decks); }

    /// <summary>The decks close: back to the sheet that asked.</summary>
    private void LeaveDecks() { if (Decks?.Side is null or DeckSide.None) Close(); else Open(_request!.From); }

    /// <summary>A setting changed that the table is not drawn again for: the open Settings sheet shows it, where it was scrolled to.</summary>
    public void SettingsChanged()
    {
        if (Drawer != DrawerKind.Settings || !Visible) return;
        var at = DrawerScroll?.Offset ?? default;
        Open(DrawerKind.Settings);
        if (DrawerScroll is { } scroll) { scroll.UpdateLayout(); scroll.Offset = at; }
    }

    /// <summary>The table is laid out at <paramref name="size"/>: an open sheet gets the width it has in a window like that.</summary>
    public void Follow(Size size)
    {
        _width = size.Width;
        if (_placed is var (surface, border)) border.MaxWidth = surface.MaxWidthIn(_width);
        Nearby.MakeRoom();
    }

    /// <summary>Gives a surface the room <paramref name="surface"/> allows it, which is its rectangle in the table's geometry.</summary>
    private Border Placed(OverlaySurface surface, Border border)
    {
        Place(surface, border, _width);
        _placed = (surface, border);
        return border;
    }

    /// <summary>The margins, width and alignment <paramref name="surface"/> has in a window this wide.</summary>
    internal static void Place(OverlaySurface surface, Border border, double width)
    {
        border.Margin = new Thickness(surface.Margin); border.MinWidth = surface.MinWidth; border.MaxWidth = surface.MaxWidthIn(width);
        border.HorizontalAlignment = surface.Horizontal switch { SurfaceAlign.Start => HorizontalAlignment.Left, SurfaceAlign.End => HorizontalAlignment.Right,
            SurfaceAlign.Centre => HorizontalAlignment.Center, _ => HorizontalAlignment.Stretch };
        border.VerticalAlignment = surface.Vertical switch { SurfaceAlign.Start => VerticalAlignment.Top, SurfaceAlign.End => VerticalAlignment.Bottom,
            SurfaceAlign.Centre => VerticalAlignment.Center, _ => VerticalAlignment.Stretch };
    }

    /// <summary>
    /// Opens a card over the table. Your Active, or a Benched Pokémon with a usable ability, enlarges in place with its actions as rows (C1); any
    /// other card opens read-only in the middle of the board. Either way the board is only lightly dimmed. Only a card on the table opens.
    /// </summary>
    public void Inspect(CardPresentation card)
    {
        if (_table.Scenes == null || _table.Table.FindCard(card.InstanceId, card.DefinitionKey) is not { } visible || _table.Presentation is not { } model) return;
        _table.Interaction.HidePreviewAndParked();
        card = visible;
        _returnFocus = _table.TopLevel?.FocusManager?.GetFocusedElement() as Control;
        var token = _table.Token;
        _open = OverlayEntry.Inspecting(card);
        _table.ClearAdmissions(this);
        var rows = Offers.RowsFor(card);
        Inspection = new CardInspection(card, _table.Spanish, _table.TextScale, _table.Artwork, _table.Art(card),
            () => token.IsLive, Close, Offers.CardActions(card, token), rows: rows, toolArt: _table.Art);
        if (rows != null) Offers.BindRows(Inspection, token);
        string id = card.InstanceId;
        bool inPlace = rows != null && model.Player.Active.Pokemon?.InstanceId == id;
        var anchor = new AnchorPanel(Inspection, inPlace ? () => _table.Table.TileCenter(id, Layer) : null) { Name = "inspection_anchor" };
        Layer.Show(anchor, Inspection, SheetWay.Card, "scrimLight", _again, () => _table.Table.PlaceOf(id, Layer));
    }

    /// <summary>Asks which of several offers to carry out (several plays of one card, or two targets under one drop).</summary>
    public void ShowOffers(ImmutableArray<ActionPresentation> actions, DisplayStamp stamp, bool? fromInspection = null)
    {
        _table.Interaction.HidePreviewAndParked();
        _open = OverlayEntry.Choosing(actions, stamp, fromInspection ?? (Inspection != null || _open?.FromInspection == true));
        _table.ClearAdmissions(this);
        Inspection = null;
        var sheet = Placed(OverlaySurface.Offers, new Border { Background = ClientTheme.Brush("surface"), CornerRadius = new CornerRadius(14),
            Child = new ScrollViewer { Content = Offers.Chooser(actions, stamp) } });
        Layer.Show(sheet, sheet, SheetWay.Rise, again: _again);
    }

    /// <summary>An offer was carried out from the overlay: what was open is forgotten (the next publication closes it).</summary>
    public void Submitted() { _open = null; Inspection = null; _screen = null; }

    /// <summary>Back: one step out of what is open. The card browser first closes the card being read, then its filters; the decks go back to New match when it asked for one.</summary>
    public void Back() { if (_screen?.Back() == true) return; if (Decks != null) LeaveDecks(); else if (Drawer != DrawerKind.Nearby || !Nearby.Back()) Close(); }

    public void Close()
    {
        if (Drawer == DrawerKind.Nearby) Nearby.Closed();
        Forget();
        if (_returnFocus is { } previous && TopLevel.GetTopLevel(previous) == _table.TopLevel) previous.Focus();
        _returnFocus = null;
        _table.Interaction.PositionParked();
    }
}
