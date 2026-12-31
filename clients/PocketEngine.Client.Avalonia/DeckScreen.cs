using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using PocketEngine.App;

namespace PocketEngine.Client.Avalonia;

/// <summary>Whom New match asked a deck for; nobody when the decks were opened from the menu.</summary>
internal enum DeckSide { None, Player, Opponent }

/// <summary>What New match asked for: whose deck, the one chosen now (null for Random), where the answer goes and the sheet to go back to.</summary>
internal sealed record DeckRequest(DeckSide Side, string? Current, Action<string?> Chosen, DrawerKind From = DrawerKind.NewMatch);

/// <summary>
/// The decks (Milestone 8 B4): the player's first, then the built-in ones. From the menu a tap opens a deck, the player's to change (<see cref="DeckEditorPage"/>) and a
/// built-in one to look at and copy (<see cref="DeckViewPage"/>); from New match it chooses one, and the button beside it opens it. An unfinished deck says what is missing
/// and cannot be chosen. Like the card browser it belongs to no match.
/// </summary>
internal sealed class DeckScreen : Grid, IOverlayScreen
{
    private readonly TableContext _table;
    private readonly ClientSession _session;
    private readonly string _ruleset;
    private readonly DeckRequest? _request;
    private readonly Action _close;
    private readonly bool _spanish;
    private readonly double _scale;
    private readonly CardReader _reader;
    private Control? _page;
    private ScrollViewer? _list;
    private Vector _listed;
    /// <summary>Back from the code being shown: to the deck it is of.</summary>
    private Action? _shared;

    public DeckScreen(TableContext table, ClientSession session, string ruleset, DeckRequest? request, Action close)
    {
        _table = table; _session = session; _ruleset = ruleset; _request = request; _close = close;
        _spanish = table.Spanish; _scale = table.TextScale;
        Name = "deck_screen";
        _reader = new CardReader(table);
        Children.Add(_reader);
        ShowList();
    }

    public DeckSide Side => _request?.Side ?? DeckSide.None;
    /// <summary>The deck being changed, or null.</summary>
    public DeckEditorPage? Editing => _page as DeckEditorPage;
    /// <summary>The deck being looked at, or null.</summary>
    public DeckViewPage? Viewing => _page as DeckViewPage;
    /// <summary>Where a code is scanned or opened, or null.</summary>
    public DeckImportPage? Importing => _page as DeckImportPage;
    /// <summary>The code being shown, or null.</summary>
    public DeckCodePage? Sharing => _page as DeckCodePage;
    public CardInspection? Reading => _reader.Reading;

    public bool Fits(TableContext table) => _spanish == table.Spanish && _scale == table.TextScale;

    public bool Back()
    {
        if (_reader.Back() || Editing?.Back() == true) return true;
        if (Sharing != null) { _shared!(); return true; }
        if (Editing == null && Viewing == null && Importing == null) return false;
        Editing?.Leave();
        ShowList();
        return true;
    }

    public void Pause() => Editing?.Pause();

    private void Show(Control page)
    {
        if (_list != null) _listed = _list.Offset;
        _list = null;
        bool first = _page == null;
        if (_page != null) { Rides.Stop(); Children.Remove(_page); }
        _page = page; page.Margin = new Thickness(8);
        Children.Insert(0, page);
        // The first page comes with the screen. Another one comes in as a screen does, and takes input meanwhile.
        if (first || _table.Glides.Styles?.Menus is not { } styles) return;
        page.LayoutUpdated += LaidOut;
        void LaidOut(object? sender, EventArgs e)
        {
            page.LayoutUpdated -= LaidOut;
            if (_page == page) Rides.Start(page, new(new(0, _table.ReducedMotion ? 0 : styles.Rise), Opacity: 0), SeenAs.Resting, styles.Screen, large: true, fresh: true);
        }
    }
    /// <summary>What moves here, for checks.</summary>
    internal SurfaceRides Rides { get; } = new();
    /// <summary>Where a card is read.</summary>
    internal SheetLayer Reader => _reader.Layer;

    // ---- The list ----

    private void ShowList(string? at = null)
    {
        var page = new Grid { Name = "deck_list", RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 6 };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var title = SceneText.Name(_table.T(Side switch { DeckSide.Player => "your-deck", DeckSide.Opponent => "opponent-deck", _ => "decks" }), 16 * _scale);
        title.Name = "decks_title"; title.TextWrapping = TextWrapping.Wrap; title.TextTrimming = TextTrimming.None; title.VerticalAlignment = VerticalAlignment.Center; title.Margin = new Thickness(4, 0);
        var close = ScreenParts.Button("decks_close", _table.T("close"), _scale);
        close.Click += (_, _) => _close();
        SetColumn(close, 1); header.Children.Add(title); header.Children.Add(close);
        page.Children.Add(header);

        var rows = new StackPanel { Spacing = 8, Margin = new Thickness(4, 0) };
        Control? wanted = null;
        void Heading(string key) { var heading = SceneText.Prose(_table.T(key), 13 * _scale); heading.Margin = new Thickness(0, 6, 0, 0); rows.Children.Add(heading); }
        if (Side == DeckSide.Opponent) rows.Children.Add(Row(null));
        Heading("decks-yours");
        var decks = _session.Decks;
        if (!decks.Any(d => d.IsSaved)) { var none = SceneText.Prose(_table.T("decks-none"), 14 * _scale); none.Name = "decks_none"; rows.Children.Add(none); }
        foreach (var deck in decks.Where(d => d.IsSaved)) { var row = Row(deck); rows.Children.Add(row); if (deck.Id == at) wanted = row; }
        Heading("decks-built-in");
        foreach (var deck in decks.Where(d => !d.IsSaved)) rows.Children.Add(Row(deck));
        var list = new ScrollViewer { Name = "decks_scroll", Content = rows, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        SetRow(list, 1); page.Children.Add(list);

        var fresh = ScreenParts.Button("deck_new", _table.T("deck-new"), _scale, primary: true);
        fresh.MinHeight = 52; fresh.HorizontalAlignment = HorizontalAlignment.Stretch;
        fresh.Click += (_, _) => Edit(new DeckEditor(_session, _ruleset, new(FreeName(_table.T("deck-new-name")), [], []), listed: Codes.Listed), details: true);
        var scanned = ScreenParts.Button("deck_from_code", _table.T("deck-from-code"), _scale);
        scanned.MinHeight = 52; scanned.HorizontalAlignment = HorizontalAlignment.Stretch;
        scanned.Click += (_, _) => Import();
        SetColumn(scanned, 1);
        var make = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 6, Children = { fresh, scanned } };
        SetRow(make, 2); page.Children.Add(make);

        Show(page);
        _list = list;
        // Where the list was, or at the deck that has just been changed.
        var before = _listed;
        Dispatcher.UIThread.Post(() => { if (wanted != null) wanted.BringIntoView(); else list.Offset = before; }, DispatcherPriority.Loaded);
    }

    /// <summary>A deck's row, or Random's without one.</summary>
    private Grid Row(DeckOption? deck)
    {
        bool playable = deck == null || deck.IsPlayableUnder(_ruleset), choosing = Side != DeckSide.None, chosen = choosing && deck?.Id == _request!.Current;
        string name = deck?.DisplayName ?? _table.T("random-deck");
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { SceneText.Name(name, 14 * _scale) } };
        if (!playable)
        {
            var reason = SceneText.Prose(string.Join(" · ", DeckWords.Problems(_table, deck!, _ruleset)), 12 * _scale);
            reason.Name = "deck_reason"; text.Children.Add(reason);
        }
        var content = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8, Children = { text } };
        if (deck != null) { var icons = DeckWords.Icons(deck.EnergyTypes, 20 * _scale); SetColumn(icons, 1); content.Children.Add(icons); }
        var main = new Button { Name = deck == null ? "deck_random" : "deck_row_" + deck.Id, Content = content, MinHeight = 48, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(14, 6), CornerRadius = new CornerRadius(14), IsEnabled = playable || !choosing };
        global::Avalonia.Automation.AutomationProperties.SetName(main, name);
        if (chosen) ClientTheme.Primary(main);
        main.Click += (_, _) => { if (choosing) _request!.Chosen(deck?.Id); else Open(deck!); };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6, Children = { main } };
        if (!choosing || deck == null) return row;
        var open = ScreenParts.Button("deck_open_" + deck.Id, _table.T(deck.IsSaved ? "deck-edit" : "deck-view"), _scale);
        global::Avalonia.Automation.AutomationProperties.SetName(open, _table.T(deck.IsSaved ? "deck-edit" : "deck-view") + ": " + name);
        open.Click += (_, _) => Open(deck);
        SetColumn(open, 1); row.Children.Add(open);
        return row;
    }

    // ---- One deck ----

    private void Open(DeckOption deck)
    {
        var contents = _session.DeckContents(deck.Id);
        if (deck.IsSaved && contents != null) Edit(new DeckEditor(_session, _ruleset, contents, deck.Id, Codes.Listed));
        else Show(new DeckViewPage(_table, deck, contents, _ruleset, _reader.Open, () => ShowList(), () => Copy(contents!), () => Delete(deck.Id), CodeOf(deck, contents) is { } code ? () => Share(deck, code, () => Open(deck)) : null));
    }

    private void Edit(DeckEditor editor, bool details = false, bool imported = false) =>
        Show(new DeckEditorPage(_table, editor, details, _reader.Open, () => ShowList(editor.Id), () => Copy(editor.Contents), () => Delete(editor.Id),
            () => CodeOf(editor.Option, editor.Contents) != null,
            () => { if (CodeOf(editor.Option, editor.Contents) is { } code) { editor.Keep(); Share(editor.Option, code, () => Edit(editor, details: true)); } }, imported));

    // ---- Deck codes (Milestone 8 B5) ----

    private DeckCodeCards Codes => _table.Scenes!.DeckCodes;

    /// <summary>The code of a deck that can be played, or null.</summary>
    private DeckCode? CodeOf(DeckOption deck, DeckContents? contents) => contents != null && deck.IsPlayableUnder(_ruleset) ? Codes.Write(contents) : null;

    private void Share(DeckOption deck, DeckCode code, Action back) { _shared = back; Show(new DeckCodePage(_table, deck, code, back)); }

    private void Import()
    {
        DeckImportPage page = null!;
        page = new(_table, code => { if (Importing == page) Imported(code); }, () => ShowList());
        Show(page);
    }

    /// <summary>A deck that was read opens in the editor, on Details when the code left its Energy out. It is saved when the editor is left, or with its first change.</summary>
    private void Imported(DeckCode code)
    {
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        var editor = new DeckEditor(_session, _ruleset, Codes.Read(code, FreeName(_table.T("deck-code-name"))), listed: Codes.Listed);
        Edit(editor, details: editor.Contents.EnergyTypes.IsEmpty, imported: true);
        Console.WriteLine($"A deck from a code was opened in {System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms.");
    }

    /// <summary>Saves a deck again under a name of its own, and opens it.</summary>
    private bool Copy(DeckContents contents)
    {
        contents = contents with { Name = FreeName(DeckWords.Say(_table, "deck-copy-name", contents.Name)) };
        if (_session.SaveDeck(contents) is not { } copy) return false;
        Edit(new DeckEditor(_session, _ruleset, contents, copy.Id, Codes.Listed));
        return true;
    }

    private bool Delete(string? id)
    {
        if (id != null && !_session.DeleteDeck(id)) return false;
        ShowList();
        return true;
    }

    /// <summary>The name, with a number when another deck has it.</summary>
    private string FreeName(string name)
    {
        var taken = _session.Decks.Select(d => d.DisplayName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string free = name;
        for (int n = 2; taken.Contains(free); n++) free = name + " " + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return free;
    }
}
