using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;

namespace PocketEngine.Client.Smoke;

/// <summary>
/// The decks (Milestone 8 B4): the menu lists them; a new deck is named, given its Energy and filled card by card, by tap, minus and hold, until it can be played; it is
/// copied, deleted, chosen in New match and dealt. A built-in deck can only be looked at and copied, a damaged one only deleted, and an unfinished one says what is missing.
/// Run in English at 1x by mouse and in Spanish at 1.5x by touch on a 360 x 640 phone, and once on a wide window.
/// </summary>
public static class DeckChecks
{
    public static void Run(PreparedScenes scenes)
    {
        SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext(Dispatcher.UIThread, DispatcherPriority.Normal));
        Directory.CreateDirectory("artifacts");
        string folder = Path.Combine(Path.GetTempPath(), "pocket-decks-" + Guid.NewGuid().ToString("N"));
        string? previous = NewMatchPreferences.Folder;
        try
        {
            NewMatchPreferences.Folder = Path.Combine(folder, "en"); Check(scenes, spanish: false, scale: 1, 360, 640, touch: false, "decks-en-360x640");
            NewMatchPreferences.Folder = Path.Combine(folder, "es"); Check(scenes, spanish: true, scale: 1.5, 360, 640, touch: true, "decks-es-150-360x640");
            NewMatchPreferences.Folder = Path.Combine(folder, "wide"); Check(scenes, spanish: false, scale: 1, 1366, 768, touch: false, "decks-1366x768");
        }
        finally { NewMatchPreferences.Folder = previous; try { Directory.Delete(folder, true); } catch (IOException) { } }
        Console.WriteLine("Decks (M8 B4): a deck is made, named, given its Energy and filled by tap, minus and hold, with the engine's findings worded; it is copied, deleted, chosen in New match and dealt; built-in, damaged and unfinished decks offer what they can (EN 1x, ES 1.5x, desktop).");
    }

    private static void Check(PreparedScenes scenes, bool spanish, double scale, double width, double height, bool touch, string capture)
    {
        var session = new ClientSession(scenes.Catalog!, nextSeed: () => 900) { DeckFiles = SavedDeckFiles.OnDevice() };
        string damaged = ClientStorage.PathOf(Path.Combine("my-decks", "broken.json"))!;
        Directory.CreateDirectory(Path.GetDirectoryName(damaged)!); File.WriteAllText(damaged, "{ not json");
        var view = new BattlefieldView(scenes, spanish, scale, liveFactory: _ => session);
        var host = new Window { Width = width, Height = height, Content = view }; host.Show(); Pump();
        Until(() => view.Stage?.MenuButton != null);
        string T(string key) => SceneText.T(spanish, key);
        string ruleset = session.DefaultRulesetId;

        // The list, from the menu.
        Tap(view.Stage!.MenuButton!);
        Until(() => Named<Button>("menu_decks") != null);
        Tap(Named<Button>("menu_decks")!);
        Until(() => view.Decks != null && Named<Button>("deck_new") != null);
        var screen = view.Decks!;
        foreach (var deck in session.Decks) Require(Named<Button>("deck_row_" + deck.Id) is { IsEnabled: true }, "The decks do not list " + deck.Id + ".");
        Save(host, capture);

        // A damaged deck: its reason, and nothing but Delete.
        Require(Reason("broken") == T("deck-damaged"), "A damaged deck does not say so.");
        Tap(Named<Button>("deck_row_broken")!);
        Require(screen.Viewing != null && Named<Button>("deck_copy") == null, "A damaged deck can be copied.");
        Save(host, capture + "-damaged");
        Tap(Named<Button>("deck_delete")!);
        Require(screen.Viewing == null && Named<Button>("deck_row_broken") == null && !File.Exists(damaged), "The damaged deck was not deleted.");
        Require(Named<TextBlock>("decks_none") != null, "Nothing says that the player has no decks.");

        // A new deck opens on its name and Energy. It is saved with its first change.
        Tap(Named<Button>("deck_new")!);
        var editor = screen.Editing!;
        Require(editor.DetailsShown && !session.Decks.Any(d => d.IsSaved), "A new deck does not open on Details, or is saved before anything is changed.");
        Type("deck_rename", "Storm"); Tap(Named<Button>("deck_energy_lightning")!);
        Require(session.Decks[0] is { IsSaved: true, DisplayName: "Storm" } made && made.EnergyTypes.SequenceEqual(["lightning"]), "The name and the Energy were not saved.");
        string id = session.Decks[0].Id;
        Tap(Named<Button>("deck_energy_fire")!); Tap(Named<Button>("deck_energy_water")!);
        Require(!Named<Button>("deck_energy_grass")!.IsEnabled, "A fourth Energy type can be chosen.");
        Save(host, capture + "-details");
        Tap(Named<Button>("deck_energy_fire")!); Tap(Named<Button>("deck_energy_water")!);
        Tap(Named<Button>("deck_cards")!);
        Until(() => editor.Finder.All.Length > 0 && Named<CardGrid>("card_grid") is { DrawnCount: > 0 });
        Require(Named<TextBlock>("deck_empty") != null && editor.Status.Contains(T("deck-no-basic"), StringComparison.Ordinal), "An empty deck does not say what it needs.");
        Save(host, capture + "-empty");

        // Holding a card reads it, and adds nothing.
        var grid = Named<CardGrid>("card_grid")!; var list = Named<ScrollViewer>("cards_list")!;
        var first = grid.Children.OfType<CardThumb>().First(t => t.Bounds.X < 20 && t.Bounds.Y < 20);
        Hold(first);
        Require(screen.Reading?.Card.Face?.Name == first.Card!.Face!.Name && editor.Deck.Count == 0, "Holding a card did not open it alone.");
        Save(host, capture + "-reading");
        Back(); Require(screen.Reading == null && screen.Editing == editor, "Back did not close the card alone.");

        // Every card of a built-in deck, found by name and tapped in.
        var library = editor.Finder.All.ToDictionary(c => c.Key, StringComparer.Ordinal);
        var target = session.DeckContents("pikachu-ex")!;
        foreach (var card in target.Cards)
        {
            Type("cards_search", library[card.Key].Card.Face!.Name);
            var tile = Find(card.Key);
            for (int copy = 1; copy <= card.Count; copy++) { Tap(tile, Middle(tile, .3)); Require(editor.Deck.Copies(card.Key) == copy && tile.Copies == copy, "A tap did not add " + card.Name + "."); }
            if (card == target.Cards[0])
            {
                Require(editor.Status.Contains(T("deck-size").Replace("{0}", card.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal).Replace("{1}", "20", StringComparison.Ordinal), StringComparison.Ordinal), "The status does not count the cards: " + editor.Status);
                while (editor.Deck.Copies(card.Key) < editor.Deck.Limits.MaxCopies) Tap(tile, Middle(tile, .3));
                Tap(tile, Middle(tile, .3));
                Require(editor.Deck.Copies(card.Key) == editor.Deck.Limits.MaxCopies && editor.Status.Contains(library[card.Key].Card.Face!.Name, StringComparison.Ordinal), "A copy too many was added, or nothing says why not.");
                Save(host, capture + "-refused");
                Tap(tile, new Point(20, tile.Bounds.Height - 20));
                Require(editor.Deck.Copies(card.Key) == editor.Deck.Limits.MaxCopies - 1, "The minus did not take a copy out.");
                while (editor.Deck.Copies(card.Key) < card.Count) Tap(tile, Middle(tile, .3));
            }
        }
        Type("cards_search", "");
        Until(() => grid.Unfinished == 0);
        Require(editor.Deck.Problems.IsEmpty && editor.Status.StartsWith(T("deck-ready"), StringComparison.Ordinal) && editor.Strip.Cards.Count == target.Cards.Length, "The finished deck is not ready to play: " + editor.Status);
        Require(Named<TextBlock>("deck_hint")?.Text == T("deck-hint-mouse"), "Nothing says that holding a card opens it.");
        Save(host, capture + "-ready");
        var other = grid.Children.OfType<CardThumb>().First(t => t.Copies == 0 && t.Bounds.Y < 20);
        Tap(other, Middle(other, .3));
        Require(editor.Deck.Count == 20 && editor.Status == T("deck-full").Replace("{0}", "20", StringComparison.Ordinal), "A full deck takes another card, or does not say that it is full.");
        // In the row at the top: the minus takes a copy out, a tap puts it back, and a hold reads.
        editor.Strip.Offset = default; Wait(350);
        var (inDeck, small) = editor.Strip.Cards[0];
        int had = editor.Deck.Copies(inDeck.Key);
        Tap(small, new Point(20, small.Bounds.Height - 20)); Require(editor.Deck.Copies(inDeck.Key) == had - 1, "The minus at the top did not take a copy out.");
        if (had == 1) Tap(Find(inDeck.Key, search: library[inDeck.Key].Card.Face!.Name)); else Tap(small, Middle(small, .25));
        Require(editor.Deck.Copies(inDeck.Key) == had, "The card taken out could not be put back.");
        editor.Strip.Offset = default; Wait(350);
        Hold(editor.Strip.Cards[0].Tile); Require(screen.Reading != null && editor.Deck.Count == 20, "Holding a card of the deck did not open it alone."); Back();
        if (!touch) ScrollByMouse();
        // The filters give the deck's row their room, and Back closes them alone.
        Tap(Named<Button>("cards_filters")!); Require(!editor.Strip.IsEffectivelyVisible && editor.Finder.FiltersShown && Named<TextBlock>("deck_hint") == null, "The filters did not open over the deck.");
        Save(host, capture + "-filters");
        Back(); Require(editor.Strip.IsEffectivelyVisible && screen.Editing == editor, "Back did not close the filters alone.");
        Back(); Require(screen.Editing == null && view.Decks == screen, "Back did not return to the decks.");
        Require(session.DeckContents(id)!.Cards.OrderBy(c => c.Key, StringComparer.Ordinal).SequenceEqual(target.Cards.OrderBy(c => c.Key, StringComparer.Ordinal)), "The saved deck is not the one that was built.");

        // A copy, then its deletion, which asks first.
        Tap(Named<Button>("deck_row_" + id)!); Tap(Named<Button>("deck_details")!);
        Bring("deck_copy"); Tap(Named<Button>("deck_copy")!);
        string copied = screen.Editing!.Deck.Id!;
        Require(copied != id && session.Decks.Count(d => d.IsSaved) == 2, "The copy is not a deck of its own.");
        // Left unfinished, for New match.
        Tap(screen.Editing.Strip.Cards[0].Tile, new Point(20, screen.Editing.Strip.Cards[0].Tile.Bounds.Height - 20));
        Tap(Named<Button>("deck_details")!); Type("deck_rename", "Half");
        Back(); Require(!screen.Editing.DetailsShown && session.Decks.Single(d => d.Id == copied).DisplayName == "Half", "Back from Details lost the name being typed.");
        Tap(Named<Button>("deck_done")!);
        // A built-in deck: to look at and copy.
        Bring("deck_row_honey-gather"); Tap(Named<Button>("deck_row_honey-gather")!);
        Until(() => screen.Viewing?.Grid is { Cards.Count: 20, DrawnCount: > 0, Unfinished: 0 });
        Save(host, capture + "-built-in");
        Tap(Named<Button>("deck_copy")!);
        string honey = screen.Editing!.Deck.Id!;
        Tap(Named<Button>("deck_details")!); Bring("deck_delete"); Tap(Named<Button>("deck_delete")!);
        Require(Named<Button>("deck_delete_confirm") != null && session.Decks.Any(d => d.Id == honey), "Deleting a deck does not ask first.");
        Save(host, capture + "-delete");
        Back(); Require(Named<Button>("deck_delete_confirm") == null && screen.Editing != null && screen.Editing.DetailsShown, "Back from the question did not keep the deck.");
        Bring("deck_delete"); Tap(Named<Button>("deck_delete")!); Tap(Named<Button>("deck_delete_confirm")!);
        Require(!session.Decks.Any(d => d.Id == honey) && Named<Button>("deck_new") != null, "The deck was not deleted.");
        Back(); Require(view.Decks == null, "Back from the list did not close the decks.");

        // New match: the decks open to choose from, and come back with one.
        view.OpenNewMatch(); Until(() => Named<Button>("newmatch_player") is { IsArrangeValid: true });
        Tap(Named<Button>("newmatch_player")!);
        Until(() => Named<Button>("deck_row_" + copied) != null);
        screen = view.Decks!;
        Require(Named<Button>("deck_row_" + copied) is { IsEnabled: false } && Reason(copied)!.StartsWith("19", StringComparison.Ordinal), "An unfinished deck can be chosen, or does not say what is missing: " + Reason(copied));
        Save(host, capture + "-choose");
        Tap(Named<Button>("deck_open_" + copied)!); Require(screen.Editing?.Deck.Id == copied, "An unfinished deck cannot be opened from New match.");
        Back(); Back(); Until(() => view.NewMatchShown); Require(view.Decks == null, "Back from the decks did not return to New match.");
        Tap(Named<Button>("newmatch_player")!); Until(() => Named<Button>("deck_row_" + id) != null);
        Tap(Named<Button>("deck_row_" + id)!); Until(() => view.NewMatchShown && Named<Button>("newmatch_opponent") is { IsArrangeValid: true });
        Tap(Named<Button>("newmatch_opponent")!); Until(() => Named<Button>("deck_random") != null);
        Require(Named<Button>("deck_random")!.Classes.Contains("primary"), "Random is not the AI's default deck.");
        Tap(Named<Button>("deck_row_" + id)!); Until(() => view.NewMatchShown && Named<Button>("newmatch_start") is { IsEnabled: true, IsArrangeValid: true });
        Save(host, capture + "-new-match");
        Tap(Named<Button>("newmatch_start")!);
        Until(() => session.Started && view.Presentation is { Decision.Opening: not null });
        Require(session.LastDecks is { } dealt && dealt.PlayerDeck == id && dealt.OpponentDeck == id && dealt.RulesetId == ruleset, "The match was not dealt from the deck built by hand.");
        host.Close(); Pump();
        Complete(session.CloseAsync());

        // The wheel and a drag reach the row's last card and come back; neither changes the deck or opens a card.
        void ScrollByMouse()
        {
            var strip = editor.Strip;
            double end = strip.Extent.Width - strip.Viewport.Width;
            Require(end > 0, "The finished deck fits its row, so scrolling it is not checked.");
            var middle = strip.TranslatePoint(new Point(strip.Bounds.Width / 2, strip.Bounds.Height * .3), host)!.Value;
            void Wheel(double turn) { host.MouseWheel(middle, new Vector(0, turn)); Pump(); }
            var contents = editor.Deck.Contents;
            strip.Offset = default; Pump();
            Wheel(-1); Require(strip.Offset.X > 0, "The wheel does not scroll the deck's row.");
            for (int i = 0; i < 30; i++) Wheel(-1);
            Require(Math.Abs(strip.Offset.X - end) < 1, "The wheel does not reach the deck's last card.");
            for (int i = 0; i < 30; i++) Wheel(1);
            Require(strip.Offset.X == 0, "The wheel does not come back to the deck's first card.");
            double way = Math.Min(end, 60);
            Point To(double left) => middle.WithX(middle.X - left);
            void Press() { host.MouseDown(middle, MouseButton.Left); host.MouseMove(To(10)); host.MouseMove(To(way)); Pump(); Require(Math.Abs(strip.Offset.X - way) < 1, "The deck's row does not follow the mouse that drags it: " + strip.Offset.X + "."); }
            // Held still in the middle of a drag, the card under the mouse is not opened.
            Press(); Wait(700); host.MouseUp(To(way), MouseButton.Left); host.MouseMove(middle); Pump();
            Require(Math.Abs(strip.Offset.X - way) < 1, "The drag of the deck's row did not end with the button.");
            // Dragged past its start it stays there. Escape ends a drag and leaves the editor open.
            host.MouseDown(middle, MouseButton.Left); host.MouseMove(To(-10)); host.MouseMove(To(-way * 2)); Pump(); host.MouseUp(To(-way * 2), MouseButton.Left); Pump();
            Require(strip.Offset.X == 0, "The deck's row does not stop at its first card.");
            Press(); Back(); host.MouseMove(middle); host.MouseUp(middle, MouseButton.Left); Pump();
            Require(Math.Abs(strip.Offset.X - way) < 1 && screen.Editing == editor, "Escape did not end the drag alone.");
            Require(editor.Deck.Contents == contents && screen.Reading == null, "Scrolling the deck's row changed the deck or opened a card.");
            strip.Offset = default; Wait(350);
        }
        string? Reason(string deck) => Named<Button>("deck_row_" + deck)!.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Name == "deck_reason")?.Text;
        CardThumb Find(string key, string? search = null)
        {
            if (search != null) Type("cards_search", search);
            int index = grid.Cards.ToList().FindIndex(c => c.Key == key);
            Require(index >= 0, "The search did not find " + key + ".");
            double y = Math.Max(0, grid.Layout.At(index).Y - 8);
            if (list.Offset.Y != y) { list.Offset = new Vector(0, y); Pump(); Pump(); }
            Wait(350); // a tap that stops a moving list is not for a card
            var (x, top) = grid.Layout.At(index);
            return grid.Children.OfType<CardThumb>().Single(t => Math.Abs(t.Bounds.X - x) < 1 && Math.Abs(t.Bounds.Y - top) < 1);
        }
        void Bring(string name) { Named<Button>(name)!.BringIntoView(); Pump(); Pump(); }
        void Type(string name, string text)
        {
            var box = Named<TextBox>(name)!;
            Tap(box); box.SelectAll();
            if (text.Length == 0) { host.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null); } else host.KeyTextInput(text);
            Until(() => box.Text == text); Pump();
        }
        Point Middle(Control control, double down) => new(control.Bounds.Width / 2, control.Bounds.Height * down);
        void Back() { host.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Pump(); Pump(); }
        void Hold(Control control)
        {
            var point = control.TranslatePoint(Middle(control, .3), host)!.Value;
            if (touch) { var finger = host.TouchBegin(point); Wait(700); host.TouchEnd(finger, point); finger.Dispose(); }
            else { host.MouseDown(point, MouseButton.Left); Wait(700); host.MouseUp(point, MouseButton.Left); }
            Pump(); Pump();
        }
        void Tap(Control control, Point? at = null)
        {
            var point = control.TranslatePoint(at ?? new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), host)!.Value;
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
        while (!predicate()) { Pump(); if (timer.ElapsedMilliseconds > 15000) throw new InvalidOperationException("The deck check timed out."); }
    }
    private static void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Thread.Sleep(5); }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
