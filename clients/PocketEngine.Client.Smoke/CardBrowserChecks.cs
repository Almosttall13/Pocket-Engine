using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;
using PocketEngine.Client.Core;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Smoke;

/// <summary>
/// The card browser (Milestone 8 B3): the menu opens it over the table; scrolling shows every released card but the reprints, and only the rows on screen exist;
/// a name and the filters narrow the list; a tap opens a card to read; Back goes card, filters, browser; a match that goes on leaves it open.
/// Run in English at 1x by mouse and in Spanish at 1.5x by touch on a 360 x 640 phone, and once on a wide window.
/// </summary>
public static class CardBrowserChecks
{
    public static void Run(PreparedScenes scenes)
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        Directory.CreateDirectory("artifacts");
        int cards = Check(scenes, spanish: false, scale: 1, 360, 640, touch: false, "card-browser-en-360x640");
        Check(scenes, spanish: true, scale: 1.5, 360, 640, touch: true, "card-browser-es-150-360x640");
        Check(scenes, spanish: false, scale: 1, 1366, 768, touch: false, "card-browser-1366x768");
        Console.WriteLine($"Card browser (M8 B3): the menu opens it, scrolling shows all {cards} cards, without reprints, with only the rows on screen drawn, search and filters narrow them, a tap opens a card to read, Back steps out one at a time, and a turn that ends underneath leaves it open (EN 1x, ES 1.5x, desktop).");
    }

    private static int Check(PreparedScenes scenes, bool spanish, double scale, double width, double height, bool touch, string capture)
    {
        var session = new ClientSession(scenes.Catalog!);
        var view = new BattlefieldView(scenes, spanish, scale, liveFactory: _ => session);
        var host = new Window { Width = width, Height = height, Content = view }; host.Show(); Pump();
        Complete(session.StartAsync("02-attack"));
        Until(() => view.Presentation is { IsReadOnly: false } p && session.CanAdmit(DisplayStamp.Of(p)) && view.Stage?.IsArrangeValid == true);

        Tap(view.Stage!.MenuButton!);
        Until(() => Named<Button>("menu_cards") != null);
        Tap(Named<Button>("menu_cards")!);
        Until(() => view.CardBrowser is { Shown.Count: > 0 });
        var browser = view.CardBrowser!;
        var grid = Named<CardGrid>("card_grid")!;
        var list = Named<ScrollViewer>("cards_list")!;
        Until(() => grid.DrawnCount > 0 && grid.Unfinished == 0);
        int all = browser.Shown.Count;
        Require(browser.Shown.All(c => scenes.DeckCodes.Listed(c.Key) == c.Key) && all == browser.Shown.Select(c => scenes.DeckCodes.Listed(c.Key)).Distinct().Count(), "The card browser lists a reprint.");
        Require(Texts("cards_title").Contains(all.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo(spanish ? "es" : "en")), StringComparison.Ordinal), "The title does not say how many cards there are.");
        Save(host, capture);

        // Page by page to the end: every card has been drawn, and never more than the rows on screen and one on either side.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (double y = 0; ; y += list.Viewport.Height)
        {
            list.Offset = new Vector(0, y); Pump();
            foreach (var card in OnScreen()) seen.Add(card.Key);
            Require(!grid.NamesCut.Any(), "A name does not fit its card: " + string.Join(", ", grid.NamesCut) + ".");
            int rows = (int)Math.Ceiling(list.Viewport.Height / grid.Layout.CellHeight) + 3;
            Require(grid.DrawnCount <= rows * grid.Layout.Columns, $"{grid.DrawnCount} cards are drawn for at most {rows} rows of {grid.Layout.Columns}.");
            if (y >= list.Extent.Height - list.Viewport.Height) break;
        }
        Require(seen.Count == all, $"Scrolling through the list showed {seen.Count} of {all} cards.");

        // By name: the words in any order, without the accents.
        Type(spanish ? "pocion" : "potion");
        Require(browser.Shown.Count is > 0 and < 20 && browser.Shown.All(c => c.Card.Face!.Name.Contains(spanish ? "oción" : "otion", StringComparison.OrdinalIgnoreCase)), "Searching by name did not list the Potions alone.");
        Require(list.Offset.Y == 0, "A new list does not start at its top.");
        Save(host, capture + "-found");
        Type(spanish ? "del" : "rocket"); Save(host, capture + "-long-names");
        Type("zzz");
        Require(browser.Shown.Count == 0 && Named<TextBlock>("cards_note") != null, "Nothing says that no card matches.");
        Save(host, capture + "-none");
        Type("");
        Require(browser.Shown.Count == all && Named<TextBlock>("cards_note") == null, "An empty search does not list every card again.");

        // By filters.
        Tap(Named<Button>("cards_filters")!);
        Require(browser.FiltersShown, "The Filters button did not open the filters.");
        Save(host, capture + "-filters");
        Press("filter_fire"); Press("filter_basic"); Press("filter_ex");
        Require(browser.Shown.Count > 0 && browser.Shown.All(c => c.Card.Face is { Stage: "Basic" } face && face.Types.Contains(EnergyType.Fire)) && browser.Filter.Choices == 3, "Fire, Basic and ex did not list the Fire Basic Pokémon ex alone.");
        Press("filter_set_" + browser.Shown[^1].SetId);
        Require(browser.Filter.Choices == 4 && browser.Shown.Select(c => c.SetId).Distinct().Count() == 1, "A set did not narrow the list to it.");
        Save(host, capture + "-filters-chosen");
        Tap(Named<Button>("cards_show")!);
        Require(!browser.FiltersShown && Named<ScrollViewer>("cards_list") != null, "Showing the cards did not close the filters.");
        Tap(Named<Button>("cards_filters")!);
        Tap(Named<Button>("cards_clear")!);
        Require(browser.Shown.Count == all && browser.Filter.Choices == 0 && browser.FiltersShown, "Clearing the filters did not list every card again.");
        Back();
        Require(!browser.FiltersShown && view.CardBrowser == browser, "Back did not close the filters alone.");

        // Reading one, somewhere down the list; Back returns to the same place.
        // The list ignores a tap in the 300 ms after it moved (CardTaps). Drawing a screen of art can take this check longer than that, and then the tap is an ordinary one that
        // proves nothing: it is made again, with the art already read, until one was in time. One that was in time must never open a card.
        bool inTime = false;
        for (int attempt = 0; attempt < 10 && !inTime; attempt++)
        {
            if (browser.Reading != null) Back();
            if (attempt > 0) { list.Offset = default; Pump(); }
            long moved = Stopwatch.GetTimestamp();
            list.Offset = new Vector(0, grid.Layout.CellHeight * 20); Pump();
            Tap(host, new Point(width / 2, height / 2));
            inTime = Stopwatch.GetElapsedTime(moved) < TimeSpan.FromMilliseconds(300);
            Require(!inTime || browser.Reading == null, "A tap that stops the moving list opened a card.");
        }
        Require(inTime, "No tap came within 300 ms of the list moving, in ten tries.");
        Wait(400);
        var place = list.Offset;
        var tapped = OnScreen().Skip(grid.Layout.Columns).First();
        var tile = grid.Children[grid.Children.ToList().FindIndex(c => global::Avalonia.Automation.AutomationProperties.GetName(c) == tapped.Card.Face!.Name)];
        Tap(tile);
        Until(() => browser.Reading != null);
        Require(browser.Reading!.Card.Face!.Name == tapped.Card.Face!.Name, "A tap opened another card than the one under it.");
        Until(() => browser.Reading.Face.Artwork?.IsSettled ?? true);
        Save(host, capture + "-reading");
        // The match goes on underneath.
        var before = DisplayStamp.Of(view.Presentation!);
        Complete(session.SubmitAsync(before, view.Presentation!.Decision!.Actions.First(a => a.Role == ActionRole.EndTurn).Id));
        Until(() => DisplayStamp.Of(view.Presentation!) != before);
        Require(view.CardBrowser == browser && browser.Reading != null && Named<CardGrid>("card_grid") == grid, "A turn that ended underneath closed the card browser.");
        Back();
        Require(browser.Reading == null && list.Offset == place && view.CardBrowser == browser, "Back from a card did not return to its place in the list.");
        // Opened again at once, which the toolkit counts as a double tap.
        Tap(tile); Until(() => browser.Reading != null); Back(); Require(browser.Reading == null, "Back did not close the card.");
        Tap(tile); Until(() => browser.Reading != null);
        // Beside the card, on the scrim.
        Tap(host, new Point(2, height - 2));
        Require(browser.Reading == null && view.CardBrowser == browser, "A tap beside the card did not close it alone.");
        Back();
        Require(view.CardBrowser == null && Named<CardGrid>("card_grid") == null, "Back did not close the card browser.");
        host.Close(); Pump();
        Complete(session.CloseAsync());
        return all;

        IEnumerable<LibraryCard> OnScreen()
        {
            var (first, count) = grid.Layout.Shown(list.Offset.Y, list.Viewport.Height);
            for (int i = first; i < first + count; i++)
            {
                var (x, y) = grid.Layout.At(i);
                yield return grid.At(new Point(x + 2, y + 2)) ?? throw new InvalidOperationException("Card " + i + " is on screen but not drawn.");
            }
        }
        void Type(string text)
        {
            var box = Named<TextBox>("cards_search")!;
            Tap(box); box.SelectAll();
            if (text.Length == 0) { host.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null); } else host.KeyTextInput(text);
            Until(() => browser.Filter.Text == text); Pump();
        }
        void Press(string name)
        {
            var chip = Named<Button>(name) ?? throw new InvalidOperationException("There is no " + name + ".");
            chip.BringIntoView(); Pump(); Pump();
            Tap(chip);
            Require(Named<Button>(name)!.Classes.Contains("primary"), name + " is not marked as chosen.");
        }
        void Back() { host.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Pump(); Pump(); }
        string Texts(string name) => Named<TextBlock>(name)?.Text ?? "";
        void Tap(Control control, Point? at = null)
        {
            var point = at ?? control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), host)!.Value;
            if (touch) { var finger = host.TouchBegin(point); host.TouchEnd(finger, point); finger.Dispose(); }
            else { host.MouseDown(point, MouseButton.Left); host.MouseUp(point, MouseButton.Left); }
            Pump(); Pump();
        }
        T? Named<T>(string name) where T : Control => view.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name && c.IsEffectivelyVisible);
    }

    private static void Save(Window host, string name)
    {
        Pump();
        using var frame = host.CaptureRenderedFrame() ?? throw new InvalidOperationException("No rendered frame for " + name + ".");
        frame.Save("artifacts/" + name + ".png", global::Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }
    private static void Wait(int ms)
    {
        var frame = new DispatcherFrame();
        using var timer = new Timer(_ => Dispatcher.UIThread.Post(() => frame.Continue = false), null, ms, Timeout.Infinite);
        Dispatcher.UIThread.PushFrame(frame); Pump();
    }
    private static void Complete(Task task) { Until(() => task.IsCompleted); task.GetAwaiter().GetResult(); }
    private static void Until(Func<bool> predicate)
    {
        var timer = Stopwatch.StartNew();
        while (!predicate()) { Pump(); if (timer.ElapsedMilliseconds > 15000) throw new InvalidOperationException("The card browser check timed out."); }
    }
    private static void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(5); }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
