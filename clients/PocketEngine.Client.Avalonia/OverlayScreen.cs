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
internal sealed class CardReader : Grid
{
    private readonly TableContext _table;
    public CardReader(TableContext table)
    {
        _table = table;
        Name = "cards_reader"; Background = ClientTheme.Brush("scrim"); IsVisible = false;
        InputTargets.Set(this, new InputTarget(TargetKind.Backdrop));
    }

    /// <summary>The card being read, or null.</summary>
    public CardInspection? Reading { get; private set; }

    public void Open(LibraryCard card)
    {
        Reading = new CardInspection(card.Card, _table.Spanish, _table.TextScale, _table.Artwork, _table.Art(card.Card), () => true, () => Back());
        Children.Clear(); Children.Add(new AnchorPanel(Reading, null)); IsVisible = true;
    }

    /// <summary>Closes the card; false when there is none.</summary>
    public bool Back()
    {
        if (Reading == null) return false;
        Reading = null; Children.Clear(); IsVisible = false;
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
