using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Rendering.Composition;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;
using PocketEngine.Client.Core;
using PocketEngine.Presentation;
using PocketEngine.Tests;

namespace PocketEngine.Client.Smoke;

/// <summary>
/// Menus, screens, cards that are read, the deck's row and the result (Milestone 9 E4): each takes input from its first frame, and closing it at any moment gives the
/// input back at once and leaves nothing behind.
/// </summary>
public static partial class MotionChecks
{
    private static int Menus(PreparedScenes scenes, string? only = null)
    {
        int seen = 0;
        foreach (var (name, check) in new (string, Func<PreparedScenes, int>)[] { ("sheets", Sheets), ("read", Read), ("decks", Decks), ("results", Results) })
        {
            if (only != null && only != name) continue;
            long held = Art(); seen += check(scenes);
            Require(Art() <= held, $"What was closed still holds {Art() - held} bytes of art: {name}");
        }
        static long Art() => ResourceManager.Snapshot()[ResourceOwner.Artwork].HeldBytes;
        return seen;
    }

    /// <summary>Nothing lies over the table or is on its way, and none of the layers is drawn.</summary>
    private static void Clear(Table table, string what)
    {
        table.Until(() => table.View.Sheets.All(s => !s.IsVisible), 6000, "nothing over the table: " + what);
        foreach (var layer in table.View.Sheets)
            Require(!layer.IsOpen && layer.Leaving == 0 && !layer.Rides.Any && layer.Children.Count == 1, "Something is left on " + layer.Name + ": " + what);
    }
    private static Control SheetOf(Table table) => (Control)Shown<ScrollViewer>(table, "drawer_scroll").GetVisualAncestors().OfType<Border>().First();
    private static SheetLayer Over(Table table) => table.View.Sheets[2];
    /// <summary>What is on the layer is laid out, and has only begun to come in.</summary>
    private static void Begun(Table table, Control surface, string what)
    {
        table.View.UpdateLayout();
        Require(Over(table).IsOpen && Over(table).IsHitTestVisible && Over(table).Rides.Has(surface), "It does not come in: " + what);
    }

    /// <summary>Every sheet, at every size: closed on its way in, by Back, a tap beside it, the background, another sheet or a publication.</summary>
    private static int Sheets(PreparedScenes scenes)
    {
        int seen = 0; string[] items = ["new-match", "concede", "settings", "battle-log", "match-history", "cards", "decks"];
        using var table = new Table(scenes, 40, pace: 0); var view = table.View;
        table.Start(() => table.Session.StartAsync("02-attack"));
        foreach (bool spanish in new[] { false, true })
        {
            table.Host.MotionPace = 0; view.SetLanguage(spanish);
            foreach (var size in LayoutRules.Sizes)
            {
                table.Window.Width = size.Width; table.Window.Height = size.Height; table.Host.MotionPace = 0; Table.Wait(1); table.Settle();
                string item = items[(LayoutRules.Sizes.IndexOf(size) + (spanish ? 3 : 0)) % items.Length], what = $"{item} at {size}, {(spanish ? "Spanish" : "English")}";
                table.Host.MotionPace = Watched;
                view.Stage!.MenuButton!.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                var menu = SheetOf(table); Begun(table, menu, "the menu, " + what);
                Require(Over(table).Rides.Now(menu).By.X < 0, "The menu does not come from the left: " + what);
                // Its place is its own already: a tap there, where it is not seen yet, does not close it as one beside it does.
                var place = menu.Bounds; Pump(); Press(table, new Point(place.Right - 4, place.Bottom - 30)); Require(Over(table).IsOpen, "A tap where the menu is about to be closes it: " + what);
                // An item works as soon as it is seen.
                var button = Shown<Button>(table, "menu_" + item); button.BringIntoView(); Pump();
                table.Until(() => { table.Tap(button); return !button.IsHitTestVisible || !ReferenceEquals(button.FindAncestorOfType<Border>(), menu) || Over(table).Leaving > 0 || !menu.IsAttachedToVisualTree(); }, 3000, "an item of the menu: " + what);
                Require(Over(table).IsOpen, "Nothing opened: " + what);
                table.View.UpdateLayout(); Pump();
                switch (seen % 5)
                {
                    case 0: view.CloseOverlay(); break;
                    case 1: Require(BackKey(table), "Back does nothing: " + what); while (Over(table).IsOpen) BackKey(table); break;
                    case 2: table.Host.SetSurfaceActive(false); Table.Wait(1); Require(view.Sheets.All(s => !s.Rides.Any && s.Leaving == 0), "The background does not end it: " + what); table.Host.SetSurfaceActive(true); Table.Wait(1); view.CloseOverlay(); break;
                    case 3: view.OpenNewMatch(); view.OpenNewMatch(); Require(Over(table).IsOpen, what); view.CloseOverlay(); break;
                    case 4: view.SetLanguage(spanish); Pump(); Require(!Over(table).Rides.Any, "Drawn again, it comes in again: " + what); view.CloseOverlay(); break;
                }
                // The table has the input at once.
                Require(!view.Sheets.Any(s => s.IsOpen || s.IsHitTestVisible && s.IsVisible), "What is closed still takes input: " + what);
                table.Settle(what); view.Stage!.MenuButton!.Focus();
                if (seen % 4 == 0) view.StopMotion();
                Clear(table, what); table.Host.MotionPace = 0;
                if (seen % 6 == 0) table.RequireBoard(what);
                seen++;
            }
        }
        // It moved as a picture; once it is there it is drawn itself again, to the pixel.
        table.Host.MotionPace = 1;
        foreach (var (open, what) in new (Action, string)[] { (view.OpenNewMatch, "a sheet that is there"), (() => view.Inspect(view.Presentation!.Hand.Cards[0]), "a card that is being read") })
        {
            Table.Wait(60); open(); Table.Wait(30); Pictures(table, what); table.Until(() => view.Sheets.All(l => !l.Rides.Any && l.Leaving == 0), what: what); table.RequireBoard(what); view.CloseOverlay(); Clear(table, what);
        }
        // Reduced motion: it only fades.
        view.SetMotion(ClientSettings.ReducedMotion); table.Host.MotionPace = Watched; view.OpenNewMatch(); view.UpdateLayout();
        var sheet = SheetOf(table); Require(Over(table).Rides.Has(sheet) && Over(table).Rides.Now(sheet) is { Scale: 1, Opacity: < 1 } fades && fades.By == default, "With reduced motion a sheet travels.");
        view.CloseOverlay(); Clear(table, "reduced motion");
        // A move that is played ends what is open, and the cards go on their way.
        view.SetMotion(ClientSettings.FullMotion); view.OpenNewMatch(); Pump();
        table.Submit(view.Presentation!.Decision!.Actions.First(a => a.Role == ActionRole.EndTurn).Id);
        table.Until(() => !Over(table).IsOpen, what: "a publication"); table.Host.MotionPace = 0; view.StopMotion(); view.CloseOverlay(); table.Settle(); Clear(table, "a publication");
        return seen;
    }
    /// <summary>
    /// The table and what lies over it are drawn as pictures while something moves. A control that is told to be one can go on being drawn part by part, which looks the
    /// same and takes a phone two frames, so this asks the compositor's own side.
    /// </summary>
    private static void Pictures(Table table, string what)
    {
        var told = table.View.GetVisualDescendants().OfType<Control>().Where(c => c.CacheMode != null && c.IsEffectivelyVisible).ToArray();
        Require(table.View.Sheets.Any(s => s.Rides.Any) && told.Length >= 2, "The table is not a picture while something comes in: " + what);
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (var control in told)
        {
            object server = typeof(CompositionObject).GetProperty("Server", Any)!.GetValue(ElementComposition.GetElementVisual(control))!;
            Require(server.GetType().GetProperty("Cache", Any)!.GetValue(server) != null, $"{control.GetType().Name} is still drawn part by part: {what}");
        }
    }
    private static bool BackKey(Table table)
    {
        bool open = Over(table).IsOpen; var before = table.View.RecentIntents.Count;
        table.Window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null); Pump();
        return open && (!Over(table).IsOpen || table.View.RecentIntents.Count > before || table.View.RecentIntents.Count == 64);
    }

    /// <summary>A card that is read grows from its place and goes back there, on the table, on a discard pile's sheet and in the card browser.</summary>
    private static int Read(PreparedScenes scenes)
    {
        int seen = 0;
        using var table = new Table(scenes, 1, pace: 0); var view = table.View;
        table.Start(() => table.Session.StartAsync("02-attack"));
        foreach (var size in LayoutRules.Sizes)
        {
            table.Window.Width = size.Width; table.Window.Height = size.Height; table.Host.MotionPace = 0; Table.Wait(1); table.Settle();
            var model = view.Presentation!;
            foreach (var card in new[] { model.Hand.Cards[0], model.Player.Active.Pokemon!, model.Opponent.Active.Pokemon! })
            {
                string what = $"{card.Name} at {size}"; table.Host.MotionPace = Watched;
                var place = view.PlaceOf(card.InstanceId)!.Value;
                view.Inspect(card); view.UpdateLayout(); var open = view.Inspection!;
                From(Over(table), open, place, what);
                // It is closed on its way, and turns round where it is.
                Table.Wait(150); var grown = Over(table).Rides.Now(open.CardOnly).Scale;
                view.CloseOverlay(); Require(view.Inspection == null && !Over(table).IsHitTestVisible, "The table has not the input: " + what);
                Require(Math.Abs(Over(table).Rides.Now(open.CardOnly).Scale - grown) < .15, "The card jumps when it turns round: " + what);
                // Opened again before it is back.
                if (seen % 3 == 0) { view.Inspect(card); view.UpdateLayout(); Require(view.Inspection != open && Over(table).IsOpen && Over(table).Leaving == 1, "It cannot be opened again on its way back: " + what); view.CloseOverlay(); }
                Clear(table, what); seen++;
            }
            if (size == LayoutRules.Sizes[0] || size == LayoutRules.Sizes[^1]) { table.Host.MotionPace = 0; table.RequireBoard("cards that were read at " + size); }
        }
        // In the card browser the small card stands in until the large one is drawn.
        table.Window.Width = 360; table.Window.Height = 640; table.Host.MotionPace = 0; Table.Wait(1);
        table.Tap(view.Stage!.MenuButton!); Click(table, "menu_cards");
        table.Until(() => view.CardBrowser is { Shown.Count: > 0 } && Shown<CardGrid>(table, "card_grid") is { DrawnCount: > 0, Unfinished: 0 }, 8000, "the card browser");
        var grid = Shown<CardGrid>(table, "card_grid"); var reader = view.CardBrowser!.Reader; table.Host.MotionPace = Watched;
        foreach (var thumb in grid.Children.OfType<CardThumb>().Where(t => t.Bounds.Y < 200).ToArray())
        {
            var at = thumb.TranslatePoint(new Point(thumb.Bounds.Width / 2, thumb.Bounds.Height / 2), reader)!.Value; string what = thumb.Card!.Name + " in the card browser";
            PrintedCards.Stalled = true;
            Press(table, thumb.TranslatePoint(new Point(thumb.Bounds.Width / 2, 40), table.Window)!.Value); view.UpdateLayout();
            var open = view.CardBrowser.Reading ?? throw new InvalidOperationException("A tap does not open " + what);
            if (open.Face.IsPrinted && open.Face.Bake == null) Require(open.Face.GetVisualDescendants().OfType<CardThumb>().Any(t => ReferenceEquals(t.Card, thumb.Card)), "Nothing is seen until the card is drawn: " + what);
            From(reader, open, new(at, thumb.Bounds.Width), what);
            // Every other one is closed before its large picture was made.
            if (seen % 2 == 0) { PrintedCards.Stalled = false; table.Until(() => !open.Face.IsPrinted || open.Face.Bake != null, 5000, "the sharp card: " + what); Table.Wait(1); Require(!open.Face.GetVisualDescendants().OfType<CardThumb>().Any(), "The small card stays over the sharp one: " + what); }
            Require(BackKey(table) && view.CardBrowser.Reading == null && !reader.IsOpen && Over(table).IsOpen, "Back does not close the card alone: " + what);
            Require(!reader.IsHitTestVisible, "The list has not the input: " + what);
            if (seen % 3 == 0) grid.FindAncestorOfType<ScrollViewer>()!.Offset = new Vector(0, 30); // its place moves meanwhile
            table.Until(() => !reader.IsVisible, 5000, what); Require(reader.Leaving == 0 && reader.Children.Count == 1, "Something is left of " + what); PrintedCards.Stalled = false; grid.FindAncestorOfType<ScrollViewer>()!.Offset = default; Table.Wait(350); seen++;
        }
        view.CloseOverlay(); Clear(table, "the card browser");
        return seen;
    }
    private static void From(SheetLayer layer, CardInspection open, TableGlides.Pose place, string what)
    {
        Require(layer.Rides.Has(open.CardOnly), "The card does not grow: " + what);
        var now = layer.Rides.Now(open.CardOnly); var home = open.TranslatePoint(open.CardBounds.Center, layer)!.Value;
        Require(now.Scale < 1 && now.Scale >= place.Width / open.CardBounds.Width - .001 && Along(home + now.By, place.Centre, home), $"The card is at {home + now.By}, {now.Scale:0.00} of its size, not on its way from {place}: {what}");
    }

    /// <summary>The deck editor: its cards come and go, however fast, and the row is then what a new one shows.</summary>
    private static int Decks(PreparedScenes scenes)
    {
        int seen = 0;
        using var table = new Table(scenes, 1, pace: 0); var view = table.View;
        table.Start(() => table.Session.StartAsync("02-attack"));
        var deck = table.Session.DeckContents("pikachu-ex")!; string id = table.Session.SaveDeck(deck with { Name = "Row", Cards = [.. deck.Cards.Take(7)] })!.Id;
        table.Tap(view.Stage!.MenuButton!); Click(table, "menu_decks"); table.Host.MotionPace = Watched;
        Click(table, "deck_row_" + id); var editor = view.Decks!.Editing!; view.UpdateLayout();
        Require(view.Decks.Rides.Has(editor), "The editor does not come in.");
        table.Until(() => editor.Finder.Shown.Count > 0 && editor.Strip.Cards.Count == 7, 8000, "the editor");
        var strip = editor.Strip;
        void Minus(int at) { var tile = strip.Cards[at].Tile; int had = editor.Deck.Count; Press(table, tile.TranslatePoint(new Point(20, tile.Bounds.Height - 20), table.Window)!.Value); Require(editor.Deck.Count == had - 1, "The minus of a card on its way does not work."); }
        void Rested(string what)
        {
            table.Until(() => !strip.Rides.Any && strip.Going == 0, 5000, what); seen++;
            var row = (Panel)strip.Content!;
            Require(row.Children.Count == strip.Cards.Count && strip.Cards.Select(c => c.Card.Key).SequenceEqual(editor.Deck.Contents.Cards.Where(c => c.Count > 0).Select(c => c.Key).Distinct()), "The row is not the deck: " + what);
            for (int i = 1; i < strip.Cards.Count; i++) Require(strip.Cards[i].Tile.Bounds.X > strip.Cards[i - 1].Tile.Bounds.X, "The row is out of order: " + what);
        }
        Table.Wait(400);
        int first = editor.Deck.Copies(strip.Cards[1].Card.Key), before = strip.Rides.Count;
        for (int i = 0; i < first; i++) { Minus(1); }
        Require(strip.Going == 1 && strip.Rides.Count > before && strip.Cards.Count == 6, "A card that was taken out does not shrink away.");
        Require(strip.Rides.Any, "The others do not close up."); Rested("a card taken out");
        var grid = Shown<CardGrid>(table, "card_grid"); int count = strip.Cards.Count;
        foreach (var thumb in grid.Children.OfType<CardThumb>().OrderBy(t => t.Bounds.Y).ThenBy(t => t.Bounds.X).Take(3).ToArray())
            Press(table, thumb.TranslatePoint(new Point(thumb.Bounds.Width / 2, 30), table.Window)!.Value);
        Require(strip.Cards.Count == count + 3 && strip.Rides.Now(strip.Cards[^1].Tile) is { Scale: < 1.2, Opacity: < 1 }, "A card that was added does not pop in."); Rested("three cards added at once");
        // Leaving it in the middle.
        Minus(strip.Cards.Count - 2); view.CloseOverlay(); Clear(table, "the editor"); table.Until(() => strip.Going == 0, 3000, "a card on its way out of a closed editor");
        Require(table.Session.DeckContents(id)!.Cards.Sum(c => c.Count) == editor.Deck.Count, "The deck was not saved.");
        table.Host.MotionPace = 0; table.RequireBoard("the deck editor");
        // With reduced motion nothing travels.
        view.SetMotion(ClientSettings.ReducedMotion); table.Tap(view.Stage!.MenuButton!); Click(table, "menu_decks"); Click(table, "deck_row_" + id); editor = view.Decks!.Editing!;
        table.Until(() => editor.Strip.Cards.Count > 0, 8000, "the editor"); strip = editor.Strip; Table.Wait(300); table.Host.MotionPace = Watched; before = strip.Rides.Count;
        for (int i = editor.Deck.Copies(strip.Cards[0].Card.Key); i > 0; i--) Minus(0);
        Require(strip.Going == 0 && strip.Rides.Count == before, "With reduced motion the row travels.");
        view.CloseOverlay(); Clear(table, "reduced motion");
        return seen;
    }

    /// <summary>The result: its numbers count up to what the match says, a tap ends that and does what it does anyway, and a win has its burst.</summary>
    private static int Results(PreparedScenes scenes)
    {
        int seen = 0;
        foreach (bool win in new[] { true, false })
        {
            using var table = Finished(scenes, win); var view = table.View; string of = win ? "a win" : "a loss";
            string[] Numbers() => [.. Shown<Grid>(table, "result_facts").Children.OfType<TextBlock>().Where(t => int.TryParse(t.Text, out _)).Select(t => t.Text!)];
            int Streaks() => view.GetVisualDescendants().OfType<EnergyStreak>().Count();
            var told = Numbers(); Require(told.Length == 6 && told.Any(n => n != "0"), "The result says nothing: " + of);
            table.Host.MotionPace = Watched;
            view.ShowResult(asNew: true); Pump(); Require(view.ResultCounting && Numbers().All(n => n == "0"), "The numbers do not start at 0: " + of);
            Table.Wait(60); Require(Streaks() > 0 == win, (win ? "No burst for " : "A burst for ") + of);
            // Beside the numbers and the buttons: only the count ends.
            table.Tap(Shown<TextBlock>(table, "result_turns")); Require(!view.ResultCounting && view.ResultShown && Numbers().SequenceEqual(told), "A tap does not end the count: " + of); seen++;
            // A button does what it says while they count.
            view.ShowResult(asNew: true); Pump(); table.Until(() => { table.Tap(Shown<Button>(table, "result_look")); return !view.ResultShown; }, 2000, "a button while the numbers count"); Clear(table, of); seen++;
            // The Result button opens it as it is.
            table.Tap(view.Stage!.EndTurnButton); Pump(); Require(view.ResultShown && !view.ResultCounting && Numbers().SequenceEqual(told) && Streaks() == 0, "Opened again, the result counts again: " + of); seen++;
            view.ShowResult(asNew: true); Pump(); table.Host.SetSurfaceActive(false); Table.Wait(1); table.Host.SetSurfaceActive(true); Table.Wait(50);
            Require(!view.ResultCounting && Numbers().SequenceEqual(told) && !view.Sheets[0].Rides.Any, "The background does not end it: " + of); seen++;
            table.Host.MotionPace = .5; view.ShowResult(asNew: true); table.Until(() => !view.ResultCounting && Streaks() == 0, 6000, "the end of the count"); Require(Numbers().SequenceEqual(told), "The numbers end elsewhere: " + of); seen++;
            // Judged as the fastest speed shows it.
            table.Host.MotionPace = 6; view.ShowResult(asNew: true); var clock = Stopwatch.StartNew(); var light = new List<(double, double[])>();
            while (view.ResultCounting || Streaks() > 0)
            {
                light.Add((clock.Elapsed.TotalMilliseconds / 6 * ClientSettings.FastPace, LightOf(table))); Table.Wait(1);
                Require(clock.ElapsedMilliseconds < 30000, "The result does not come to rest: " + of);
            }
            FewFlashes(light, of);
            view.SetMotion(ClientSettings.ReducedMotion); table.Host.MotionPace = Watched; view.ShowResult(asNew: true); Pump(); Require(!view.ResultCounting && Numbers().SequenceEqual(told) && Streaks() == 0, "With reduced motion the result counts or bursts: " + of); seen++;
        }
        return seen;
    }

    /// <summary>A table on which a match has just ended, with the player as its winner or not.</summary>
    private static Table Finished(PreparedScenes scenes, bool win)
    {
        for (long seed = 3000; seed < 3400; seed += 20)
        {
            var table = new Table(scenes, seed, pace: 0);
            table.Start(() => table.Session.StartNewMatchAsync("pikachu-ex", "honey-gather", "pocket-v4"));
            table.PlaceOpening();
            for (int moves = 0; moves < 300 && table.View.Presentation?.Result == null; moves++)
            {
                table.Settle();
                if (table.View.Presentation is not { Result: null, Decision: { } decision }) break;
                if (decision.Choice != null) { if (!table.Answer()) break; continue; }
                var role = win ? new[] { ActionRole.Evolve, ActionRole.AttachEnergy, ActionRole.Bench, ActionRole.PlayTrainer, ActionRole.Attack, ActionRole.EndTurn } : [ActionRole.EndTurn];
                var before = table.Session.CurrentStamp;
                table.Submit((role.SelectMany(r => decision.Actions.Where(a => a.Role == r)).FirstOrDefault() ?? decision.Actions[^1]).Id);
                table.Until(() => table.Session.CurrentStamp != before);
            }
            table.Until(() => table.View.Presentation?.Result == null || table.View.ResultShown, what: "the result");
            if (table.View.Presentation?.Result != null && MatchSummary.Of(table.View.Presentation)!.Outcome == (win ? MatchOutcome.Win : MatchOutcome.Loss)) return table;
            table.Dispose();
        }
        throw new InvalidOperationException("No match ended with " + (win ? "a win." : "a loss."));
    }
}
