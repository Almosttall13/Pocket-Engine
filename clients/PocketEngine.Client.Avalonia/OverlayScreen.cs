using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>A screen of its own over the table that belongs to no match, so nothing a match does closes it: the card browser and the decks.</summary>
internal interface IOverlayScreen
{
    /// <summary>Whether it is drawn as the table's settings have it now.</summary>
    bool Fits(TableContext table);
    /// <summary>One step back inside the screen; false when only the screen itself is left to close.</summary>
    bool Back();
    /// <summary>The app goes to the background with the screen open. It stays as it is, so whatever is not kept yet is kept now.</summary>
    void Pause();
}

/// <summary>What those screens are made of.</summary>
internal static class ScreenParts
{
    public static Button Button(string name, string label, double scale, bool primary = false)
    {
        var button = new Button { Name = name, Content = SceneText.Prose(label, 14 * scale), MinHeight = 48, MinWidth = 48 };
        global::Avalonia.Automation.AutomationProperties.SetName(button, label);
        return primary ? ClientTheme.Primary(button) : button;
    }

    /// <summary>A round button with an icon, ringed while it is chosen.</summary>
    public static Button Disc(string name, string label, Control icon, double scale, bool chosen)
    {
        var button = Button(name, label, scale, chosen);
        button.Content = icon; button.Width = button.Height = 48; button.Padding = new Thickness(6); button.CornerRadius = new CornerRadius(24);
        if (chosen) { button.BorderBrush = ClientTheme.Brush("primaryPressed"); button.BorderThickness = new Thickness(3); button.Padding = new Thickness(4); }
        return button;
    }

    public static void SetLabel(Button button, string label)
    {
        ((TextBlock)button.Content!).Text = label;
        global::Avalonia.Automation.AutomationProperties.SetName(button, label);
    }

    /// <summary>A text with a number in it, which has a wording of its own ("-one") for 1.</summary>
    public static string Counted(bool spanish, string key, int count) => count == 1 ? SceneText.T(spanish, key + "-one")
        : SceneText.T(spanish, key).Replace("{0}", count.ToString("N0", CultureInfo.GetCultureInfo(SceneText.Locale(spanish))), StringComparison.Ordinal);
}

/// <summary>The card a screen opens to read, over everything else on it. The scrim behind the card is a backdrop like the overlay's own: a tap on it is a step back.</summary>
internal sealed class CardReader : Panel
{
    private readonly TableContext _table;
    private readonly SheetLayer _layer;
    /// <summary>Where the screen was last pressed: a deck shows some cards twice, and the one that was pressed is the one that opens.</summary>
    private Point _pressed;
    private Control? _screen;
    public CardReader(TableContext table)
    {
        _table = table;
        Children.Add(_layer = new SheetLayer(table) { Name = "cards_reader" });
    }
    internal SheetLayer Layer => _layer;

    /// <summary>The card being read, or null.</summary>
    public CardInspection? Reading { get; private set; }

    public void Open(LibraryCard card)
    {
        // Drawing a card at this size takes the UI thread for up to a tenth of a second on a phone. The small card grows meanwhile, and the sharp one takes its place.
        var from = Listed(card);
        var small = from == null || _table.Glides.Styles == null || _table.ReducedMotion ? null : new CardThumb(_table.Artwork, _table.Art, _table.TextScale);
        Reading = new CardInspection(card.Card, _table.Spanish, _table.TextScale, _table.Artwork, _table.Art(card.Card), () => true, () => Back());
        if (small != null) { small.Width = from!.Bounds.Width; small.Height = from.Bounds.Height; small.Show(card.Card, from.Bounds.Size); Reading.Face.StandIn(small); }
        _layer.Show(new AnchorPanel(Reading, null), Reading, SheetWay.Card, place: () =>
            from is { IsEffectivelyVisible: true } && ReferenceEquals(from.Card, card.Card) && InView(from) && from.TranslatePoint(new Point(from.Bounds.Width / 2, from.Bounds.Height / 2), _layer) is { } centre
                ? new(centre, from.Bounds.Width) : null);
    }

    private CardThumb? Listed(LibraryCard card) => (_screen?.GetVisualDescendants() ?? []).OfType<CardThumb>().Where(t => ReferenceEquals(t.Card, card.Card) && !_layer.IsVisualAncestorOf(t) && t.IsEffectivelyVisible && InView(t))
        .MinBy(t => t.TranslatePoint(new Point(t.Bounds.Width / 2, t.Bounds.Height / 2), _screen!) is { } at ? Point.Distance(at, _pressed) : double.MaxValue);
    /// <summary>Whether a card of a list that scrolls is on screen.</summary>
    private static bool InView(CardThumb thumb) => thumb.FindAncestorOfType<ScrollViewer>() is not { } list
        || thumb.TranslatePoint(default, list) is { } corner && new Rect(list.Bounds.Size).Intersects(new Rect(corner, thumb.Bounds.Size));

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _screen = this.GetVisualParent() as Control;
        _screen?.AddHandler(PointerPressedEvent, Pressed, global::Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _screen?.RemoveHandler(PointerPressedEvent, Pressed); _screen = null;
        base.OnDetachedFromVisualTree(e);
    }
    private void Pressed(object? sender, PointerPressedEventArgs e) => _pressed = e.GetPosition(_screen);

    /// <summary>Closes the card; false when there is none.</summary>
    public bool Back()
    {
        if (Reading == null) return false;
        Reading = null; _layer.Close();
        return true;
    }
}

/// <summary>Taps and holds on the cards of a list that scrolls.</summary>
internal static class CardTaps
{
    /// <summary>A tap this soon after the list last moved was the touch that stopped it, and does not count for the card it landed on. A tap takes no longer: held longer, it is no tap.</summary>
    private static readonly TimeSpan Stopping = TimeSpan.FromMilliseconds(300);

    /// <param name="hit">The card at a point of <paramref name="cards"/>, and whether the point is on its minus.</param>
    public static void Watch(Control cards, ScrollViewer list, Func<Point, (LibraryCard Card, bool Minus)?> hit, Action<LibraryCard, bool> tapped, Action<LibraryCard>? held)
    {
        long moved = 0;
        list.ScrollChanged += (_, e) => { if (e.OffsetDelta != default) moved = Stopwatch.GetTimestamp(); };
        void Tapped(object? sender, TappedEventArgs e)
        {
            if ((moved == 0 || Stopwatch.GetElapsedTime(moved) > Stopping) && hit(e.GetPosition(cards)) is var (card, minus)) tapped(card, minus);
        }
        cards.Tapped += Tapped;
        // A second tap soon after the first comes as this alone.
        cards.DoubleTapped += Tapped;
        if (held == null) return;
        cards.Holding += (_, e) =>
        {
            if (e.HoldingState == HoldingState.Started && (e.Source as Visual)?.TranslatePoint(e.Position, cards) is { } at && hit(at) is var (card, _)) held(card);
        };
    }
}
