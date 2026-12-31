using System.Collections.Immutable;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using PocketEngine.Client.Core;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// Every released card in a scrolling grid, once however often it was printed, found by name and by filters: what the card browser and the deck editor are built round. What a tap and a hold on a card
/// do is theirs.
/// </summary>
internal sealed class CardFinder : Grid
{
    private readonly TableContext _table;
    private readonly bool _spanish;
    private readonly double _scale;
    private readonly TextBlock _note;
    private readonly TextBox _search;
    private readonly Button _filters, _show, _clear;
    private readonly CardGrid _grid;
    private readonly ScrollViewer _list, _choices;
    private readonly Grid _filterView;
    private CardFacets? _facets;
    private bool _loading;

    /// <param name="tapped">A card was tapped; true when on the minus it has while <paramref name="copies"/> says that the deck holds it.</param>
    /// <param name="held">A card was held.</param>
    public CardFinder(TableContext table, Action<LibraryCard, bool> tapped, Action<LibraryCard>? held = null, Func<LibraryCard, int>? copies = null)
    {
        _table = table; _spanish = table.Spanish; _scale = table.TextScale;
        RowDefinitions = new RowDefinitions("Auto,*"); RowSpacing = 6;
        var find = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
        _search = new TextBox { Name = "cards_search", PlaceholderText = T("cards-search"), FontSize = 15 * _scale, MinHeight = 48, VerticalContentAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(10), IsEnabled = false,
            // The toolkit's own Cut, Copy and Paste menu speaks English only.
            ContextFlyout = null };
        global::Avalonia.Automation.AutomationProperties.SetName(_search, T("cards-search"));
        _search.TextChanged += (_, _) => { if ((_search.Text ?? "") != Filter.Text) Choose(Filter with { Text = _search.Text ?? "" }); };
        _filters = ScreenParts.Button("cards_filters", T("cards-filters"), _scale); _filters.IsEnabled = false;
        _filters.Click += (_, _) => ShowFilters(!FiltersShown);
        SetColumn(_filters, 1); find.Children.Add(_search); find.Children.Add(_filters);
        Children.Add(find);

        _grid = new CardGrid(table.Artwork, table.Art, _scale) { Copies = copies };
        _list = new ScrollViewer { Name = "cards_list", Content = _grid, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        CardTaps.Watch(_grid, _list, _grid.Hit, tapped, held);
        _note = SceneText.Prose(T("cards-loading"), 15 * _scale); _note.Name = "cards_note"; _note.TextWrapping = TextWrapping.Wrap;
        _note.HorizontalAlignment = HorizontalAlignment.Center; _note.VerticalAlignment = VerticalAlignment.Center;
        SetRow(_list, 1); Children.Add(_list);
        SetRow(_note, 1); Children.Add(_note);

        _filterView = new Grid { Name = "cards_filter_view", RowDefinitions = new RowDefinitions("*,Auto"), RowSpacing = 6, IsVisible = false };
        _choices = new ScrollViewer { Name = "cards_choices", HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var footer = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, HorizontalAlignment = HorizontalAlignment.Right };
        _clear = ScreenParts.Button("cards_clear", T("cards-clear"), _scale);
        _clear.Click += (_, _) => Choose(CardFilter.None with { Text = Filter.Text });
        _show = ScreenParts.Button("cards_show", T("cards-loading"), _scale, primary: true);
        _show.Click += (_, _) => ShowFilters(false);
        footer.Children.Add(_clear); footer.Children.Add(_show);
        SetRow(footer, 1); _filterView.Children.Add(_choices); _filterView.Children.Add(footer);
        SetRow(_filterView, 1); Children.Add(_filterView);
        AttachedToVisualTree += (_, _) => { if (All.IsEmpty) _ = LoadAsync(); };
    }

    /// <summary>Every released card, reprints too, once they are there: a deck may hold any of them.</summary>
    public ImmutableArray<LibraryCard> All { get; private set; } = [];
    /// <summary>The cards there are to list: <see cref="All"/> without the reprints.</summary>
    public ImmutableArray<LibraryCard> Listable { get; private set; } = [];
    public CardFilter Filter { get; private set; } = CardFilter.None;
    /// <summary>The cards listed now.</summary>
    public IReadOnlyList<LibraryCard> Shown => _grid.Cards;
    public bool FiltersShown => _filterView.IsVisible;
    /// <summary>Another list is shown, the first one included.</summary>
    public event Action? Listed;
    public event Action? FiltersToggled;

    /// <summary>Closes the filters; false when they are not open.</summary>
    public bool Back()
    {
        if (!FiltersShown) return false;
        ShowFilters(false);
        return true;
    }

    /// <summary>Puts the on-screen keyboard away.</summary>
    public void LeaveSearch() { if (_search.IsFocused) { _search.IsEnabled = false; _search.IsEnabled = true; } }

    /// <summary>The deck's copies changed: the cards drawn say how many.</summary>
    public void CopiesChanged() => _grid.CopiesChanged();

    private async Task LoadAsync()
    {
        if (_loading) return;
        _loading = true;
        try
        {
            if (_table.Scenes is not { Catalog: { } catalog } scenes) throw new InvalidOperationException("The card browser needs the match catalog.");
            var cards = await catalog.LibraryAsync(CultureInfo.GetCultureInfo(SceneText.Locale(_spanish)));
            Listable = await Task.Run(() => scenes.DeckCodes.WithoutReprints(cards));
            All = cards; _facets = CardFacets.Of(Listable);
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
        _grid.Show(Filter.Apply(Listable));
        int count = _grid.Cards.Count;
        _note.Text = T("cards-none"); _note.IsVisible = count == 0 && !FiltersShown;
        ScreenParts.SetLabel(_show, ScreenParts.Counted(_spanish, "cards-show", count));
        _clear.IsEnabled = Filter.Choices > 0;
        ScreenParts.SetLabel(_filters, Filter.Choices == 0 ? T("cards-filters") : T("cards-filters") + " (" + Filter.Choices.ToString(CultureInfo.InvariantCulture) + ")");
        Listed?.Invoke();
    }

    private void ShowFilters(bool shown)
    {
        if (shown) FillFilters();
        _filterView.IsVisible = shown; _list.IsVisible = !shown;
        FiltersToggled?.Invoke();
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
            var chip = icon != null ? ScreenParts.Disc("filter_" + id, label, icon, _scale, chosen) : ScreenParts.Button("filter_" + id, label, _scale, chosen);
            chip.CornerRadius = new CornerRadius(24);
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

    private string T(string key) => SceneText.T(_spanish, key);
}
