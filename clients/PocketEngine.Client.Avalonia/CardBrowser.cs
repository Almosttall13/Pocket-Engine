using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using PocketEngine.Client.Core;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The card browser (Milestone 8 B3): every released card in a scrolling grid, found by name and by filters, and read by tapping it. It belongs
/// to no match, so a match that goes on underneath leaves it as it is. Back goes one step: the card being read, the filters, the browser.
/// </summary>
internal sealed class CardBrowser : Grid
{
    /// <summary>A press this soon after the list last moved stops the list; it does not open the card it landed on.</summary>
    private static readonly TimeSpan Stopping = TimeSpan.FromMilliseconds(100);
    private readonly TableContext _table;
    private readonly bool _spanish;
    private readonly double _scale;
    private readonly TextBlock _title, _note;
    private readonly TextBox _search;
    private readonly Button _filters, _show, _clear;
    private readonly CardGrid _grid;
    private readonly ScrollViewer _list, _choices;
    private readonly Grid _filterView;
    private readonly Grid _reader;
    private ImmutableArray<LibraryCard> _all = [];
    private CardFacets? _facets;
    private long _moved;
    private bool _stops;

    public CardBrowser(TableContext table, Action close)
    {
        _table = table; _spanish = table.Spanish; _scale = table.TextScale;
        Name = "card_browser";
        var page = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), RowSpacing = 6, Margin = new Thickness(8) };
        Children.Add(page);

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        _title = SceneText.Name(T("cards"), 16 * _scale); _title.Name = "cards_title"; _title.VerticalAlignment = VerticalAlignment.Center; _title.Margin = new Thickness(4, 0);
        var done = Labelled("cards_close", T("close"));
        done.Click += (_, _) => close();
        SetColumn(done, 1); header.Children.Add(_title); header.Children.Add(done);
        page.Children.Add(header);

        var find = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
        _search = new TextBox { Name = "cards_search", PlaceholderText = T("cards-search"), FontSize = 15 * _scale, MinHeight = 48, VerticalContentAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(10), IsEnabled = false,
            // The toolkit's own Cut, Copy and Paste menu speaks English only.
            ContextFlyout = null };
        global::Avalonia.Automation.AutomationProperties.SetName(_search, T("cards-search"));
        _search.TextChanged += (_, _) => { if ((_search.Text ?? "") != Filter.Text) Choose(Filter with { Text = _search.Text ?? "" }); };
        _filters = Labelled("cards_filters", T("cards-filters")); _filters.IsEnabled = false;
        _filters.Click += (_, _) => ShowFilters(!FiltersShown);
        SetColumn(_filters, 1); find.Children.Add(_search); find.Children.Add(_filters);
        SetRow(find, 1); page.Children.Add(find);

        _grid = new CardGrid(table.Artwork, table.Art, _spanish, _scale, CardGridStyle.Simple);
        _list = new ScrollViewer { Name = "cards_list", Content = _grid, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        _list.ScrollChanged += (_, e) => { if (e.OffsetDelta != default) _moved = Stopwatch.GetTimestamp(); };
        _list.AddHandler(PointerPressedEvent, (_, _) => _stops = _moved != 0 && Stopwatch.GetElapsedTime(_moved) < Stopping, RoutingStrategies.Tunnel);
        void Tapped(object? sender, TappedEventArgs e) { if (!_stops && _grid.At(e.GetPosition(_grid)) is { } card) Read(card); }
        _grid.Tapped += Tapped;
        // A second tap soon after the first, as when a card is closed and opened again, comes as this alone.
        _grid.DoubleTapped += Tapped;
        _note = SceneText.Prose(T("cards-loading"), 15 * _scale); _note.Name = "cards_note"; _note.TextWrapping = TextWrapping.Wrap;
        _note.HorizontalAlignment = HorizontalAlignment.Center; _note.VerticalAlignment = VerticalAlignment.Center;
        SetRow(_list, 2); page.Children.Add(_list);
        SetRow(_note, 2); page.Children.Add(_note);

        _filterView = new Grid { Name = "cards_filter_view", RowDefinitions = new RowDefinitions("*,Auto"), RowSpacing = 6, IsVisible = false };
        _choices = new ScrollViewer { Name = "cards_choices", HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var footer = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, HorizontalAlignment = HorizontalAlignment.Right };
        _clear = Labelled("cards_clear", T("cards-clear"));
        _clear.Click += (_, _) => Choose(CardFilter.None with { Text = Filter.Text });
        _show = Labelled("cards_show", T("cards-loading"), primary: true);
        _show.Click += (_, _) => ShowFilters(false);
        footer.Children.Add(_clear); footer.Children.Add(_show);
        SetRow(footer, 1); _filterView.Children.Add(_choices); _filterView.Children.Add(footer);
        SetRow(_filterView, 2); page.Children.Add(_filterView);

        // The scrim behind the card being read is a backdrop like the overlay's own: a tap on it is a step back.
        _reader = new Grid { Name = "cards_reader", Background = ClientTheme.Brush("scrim"), IsVisible = false };
        InputTargets.Set(_reader, new InputTarget(TargetKind.Backdrop));
        Children.Add(_reader);
        AttachedToVisualTree += (_, _) => { if (_all.IsEmpty) Load(); };
    }

    public CardFilter Filter { get; private set; } = CardFilter.None;
    /// <summary>The cards listed now.</summary>
    public IReadOnlyList<LibraryCard> Shown => _grid.Cards;
    public bool FiltersShown => _filterView.IsVisible;
    /// <summary>The card being read, or null.</summary>
    public CardInspection? Reading { get; private set; }
    /// <summary>Whether it is drawn as the table's settings have it now.</summary>
    public bool Fits(TableContext table) => _spanish == table.Spanish && _scale == table.TextScale;

    /// <summary>One step back inside the browser; false when only the browser itself is left to close.</summary>
    public bool Back()
    {
        if (Reading != null) { Reading = null; _reader.Children.Clear(); _reader.IsVisible = false; return true; }
        if (!FiltersShown) return false;
        ShowFilters(false);
        return true;
    }

    private bool _loading;
    private async void Load()
    {
        if (_loading) return;
        _loading = true;
        try
        {
            var cards = await (_table.Scenes?.Catalog ?? throw new InvalidOperationException("The card browser needs the match catalog.")).LibraryAsync(CultureInfo.GetCultureInfo(SceneText.Locale(_spanish)));
            _all = cards; _facets = CardFacets.Of(cards);
            _search.IsEnabled = true; _filters.IsEnabled = true;
            List();
        }
        catch (Exception error) { ClientErrors.Report("card browser", error); }
        finally { _loading = false; }
    }

    private void Choose(CardFilter filter)
    {
        Filter = filter;
        List();
        if (FiltersShown) FillFilters();
    }

    private void List()
    {
        _grid.Show(Filter.Apply(_all));
        int count = _grid.Cards.Count;
        _title.Text = Counted("cards-count", count);
        _note.Text = T("cards-none"); _note.IsVisible = count == 0 && !FiltersShown;
        SetLabel(_show, Counted("cards-show", count));
        _clear.IsEnabled = Filter.Choices > 0;
        SetLabel(_filters, Filter.Choices == 0 ? T("cards-filters") : T("cards-filters") + " (" + Filter.Choices.ToString(CultureInfo.InvariantCulture) + ")");
    }

    private void ShowFilters(bool shown)
    {
        if (shown) FillFilters();
        _filterView.IsVisible = shown; _list.IsVisible = !shown;
        _note.IsVisible = !shown && _grid.Cards.Count == 0;
    }

    /// <summary>The choices, each as a button that is filled while it is made. Filled again after every press; the scroller keeps its place.</summary>
    private void FillFilters()
    {
        if (_facets is not { } facets) return;
        var focused = (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Button)?.Name;
        var body = new StackPanel { Spacing = 8, Margin = new Thickness(4, 0) };
        WrapPanel Group(string heading)
        {
            body.Children.Add(SceneText.Prose(T(heading), 13 * _scale));
            var row = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
            body.Children.Add(row);
            return row;
        }
        void Add(WrapPanel row, string id, string label, bool chosen, CardFilter pressed, Control? icon = null)
        {
            var chip = Labelled("filter_" + id, label, chosen);
            chip.CornerRadius = new CornerRadius(24); chip.MinWidth = 48;
            if (icon != null)
            {
                chip.Content = icon; chip.Width = chip.Height = 48; chip.Padding = new Thickness(6);
                if (chosen) { chip.BorderBrush = ClientTheme.Brush("primaryPressed"); chip.BorderThickness = new Thickness(3); chip.Padding = new Thickness(4); }
            }
            chip.Click += (_, _) => Choose(pressed);
            row.Children.Add(chip);
        }
        var kinds = Group("filter-kind");
        foreach (string kind in new[] { CardFacets.Pokemon, CardFacets.Trainer })
            Add(kinds, kind.ToLowerInvariant(), T("filter-kind-" + kind.ToLowerInvariant()), Filter.Kinds.Contains(kind), Filter with { Kinds = CardFilter.Toggle(Filter.Kinds, kind) });
        Add(kinds, "ex", T("trait-ex"), Filter.Ex, Filter with { Ex = !Filter.Ex });
        var types = Group("filter-type");
        foreach (var type in facets.Types)
            Add(types, type.ToString().ToLowerInvariant(), SceneText.Energy(type, _spanish), Filter.Types.Contains(type), Filter with { Types = CardFilter.Toggle(Filter.Types, type) }, SemanticIcons.EnergyDisc(type));
        void Stages(string heading, string label, ImmutableArray<string> stages)
        {
            var row = Group(heading);
            foreach (string stage in stages)
                Add(row, stage.ToLowerInvariant(), T(label + stage.ToLowerInvariant()), Filter.Stages.Contains(stage), Filter with { Stages = CardFilter.Toggle(Filter.Stages, stage) });
        }
        Stages("filter-stage", "filter-stage-", facets.PokemonStages);
        Stages("filter-trainer", "trainer-label-", facets.TrainerKinds);
        var sets = Group("filter-set");
        foreach (string set in facets.Sets)
            Add(sets, "set_" + set, set, Filter.Sets.Contains(set), Filter with { Sets = CardFilter.Toggle(Filter.Sets, set) });
        _choices.Content = body;
        if (focused != null && body.Children.OfType<WrapPanel>().SelectMany(r => r.Children).FirstOrDefault(c => c.Name == focused) is { } again)
            Dispatcher.UIThread.Post(() => again.Focus());
    }

    /// <summary>Opens a card to read over the list, which stays where it was.</summary>
    private void Read(LibraryCard card)
    {
        // The on-screen keyboard would cover the card.
        _search.IsEnabled = false; _search.IsEnabled = true;
        Reading = new CardInspection(card.Card, _spanish, _scale, _table.Artwork, _table.Art(card.Card), () => true, () => Back());
        _reader.Children.Clear(); _reader.Children.Add(new AnchorPanel(Reading, null)); _reader.IsVisible = true;
    }

    private string T(string key) => SceneText.T(_spanish, key);
    private string Counted(string key, int count) => count == 1 ? T(key + "-one") : T(key).Replace("{0}", count.ToString("N0", CultureInfo.GetCultureInfo(SceneText.Locale(_spanish))), StringComparison.Ordinal);
    private Button Labelled(string name, string label, bool primary = false)
    {
        var button = new Button { Name = name, Content = SceneText.Prose(label, 14 * _scale), MinHeight = 48, MinWidth = 48 };
        global::Avalonia.Automation.AutomationProperties.SetName(button, label);
        return primary ? ClientTheme.Primary(button) : button;
    }
    private static void SetLabel(Button button, string label)
    {
        ((TextBlock)button.Content!).Text = label;
        global::Avalonia.Automation.AutomationProperties.SetName(button, label);
    }
}
