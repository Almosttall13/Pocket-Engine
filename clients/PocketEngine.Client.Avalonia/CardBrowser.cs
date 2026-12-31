using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The card browser (Milestone 8 B3): every released card, without reprints (<see cref="CardFinder"/>), read by tapping it. It belongs to no match, so a match that goes on underneath
/// leaves it as it is. Back goes one step: the card being read, the filters, the browser.
/// </summary>
internal sealed class CardBrowser : Grid, IOverlayScreen
{
    private readonly bool _spanish;
    private readonly double _scale;
    private readonly CardFinder _finder;
    private readonly CardReader _reader;

    public CardBrowser(TableContext table, Action close)
    {
        _spanish = table.Spanish; _scale = table.TextScale;
        Name = "card_browser";
        var page = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 6, Margin = new Thickness(8) };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var title = SceneText.Name(table.T("cards"), 16 * _scale); title.Name = "cards_title"; title.VerticalAlignment = VerticalAlignment.Center; title.Margin = new Thickness(4, 0);
        var done = ScreenParts.Button("cards_close", table.T("close"), _scale);
        done.Click += (_, _) => close();
        SetColumn(done, 1); header.Children.Add(title); header.Children.Add(done);
        page.Children.Add(header);
        _reader = new CardReader(table);
        _finder = new CardFinder(table, (card, _) => { _finder!.LeaveSearch(); _reader.Open(card); });
        _finder.Listed += () => title.Text = ScreenParts.Counted(_spanish, "cards-count", _finder.Shown.Count);
        SetRow(_finder, 1); page.Children.Add(_finder);
        Children.Add(page); Children.Add(_reader);
    }

    public CardFilter Filter => _finder.Filter;
    /// <summary>The cards listed now.</summary>
    public IReadOnlyList<LibraryCard> Shown => _finder.Shown;
    public bool FiltersShown => _finder.FiltersShown;
    /// <summary>The card being read, or null.</summary>
    public CardInspection? Reading => _reader.Reading;
    /// <summary>Where it is read.</summary>
    internal SheetLayer Reader => _reader.Layer;
    public bool Fits(TableContext table) => _spanish == table.Spanish && _scale == table.TextScale;
    public bool Back() => _reader.Back() || _finder.Back();
    public void Pause() { }
}
