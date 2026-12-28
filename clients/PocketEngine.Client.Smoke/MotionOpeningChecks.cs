using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.Client.Avalonia;
using PocketEngine.Client.Core;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Smoke;

/// <summary>The start of a match and the motion settings (Milestone 7 A4).</summary>
public static partial class MotionChecks
{
    /// <summary>
    /// A new match is dealt from full decks, the opening cards are laid and turned up, and each step leaves the published board; with reduced motion as well.
    /// </summary>
    private static void Opening(PreparedScenes scenes, bool frames)
    {
        foreach (bool reduced in new[] { false, true })
        {
            using var table = new Table(scenes, 700, pace: 1, banners: frames);
            var view = table.View; string name = reduced ? "reduced" : "full";
            view.SetMotion(reduced ? ClientSettings.ReducedMotion : ClientSettings.FullMotion);
            var starting = table.Session.StartNewMatchAsync("pikachu-ex", "honey-gather", "pocket-v4");
            table.Until(() => table.Moving, what: "the deal");
            var before = view.Presentation!;
            Require(view.Motion.Kinds.Contains(MotionKind.Deal), "The deal does not move: " + string.Join(", ", view.Motion.Kinds));
            Require(view.Motion.Kinds.Contains(MotionKind.Place) && !view.Motion.Own(MotionKind.Place), "The opponent's opening cards are not seen to be placed with the deal.");
            Require(before.Hand.Cards.IsEmpty && before.Player is { HandCount: 0, DeckCount: 20 } && before.Opponent is { HandCount: 0, DeckCount: 20 }, "The deal does not start from full decks.");
            table.NoInput();
            if (frames) table.Film("motion-opening-" + name + "-deal");
            else
            {
                // Each deck counts down as its cards leave it, and not at the end.
                string[] players = [before.Player.PlayerId, before.Opponent.PlayerId]; var counts = players.Select(_ => new List<int>()).ToArray();
                table.Until(() =>
                {
                    RequirePictures(view, "the deal, " + name);
                    if (table.Moving) for (int i = 0; i < 2; i++) if (table.Deck(players[i]) is int left && (counts[i].Count == 0 || counts[i][^1] != left)) counts[i].Add(left);
                    return !table.Moving;
                });
                foreach (var told in counts) Require(told[0] == 20 && told[^1] == 15 && told.SequenceEqual(told.OrderDescending()) && (reduced || told.Count >= 4), "The decks do not count down with the deal, " + name + ": " + string.Join(", ", told));
            }
            table.Until(() => starting.IsCompleted); table.Settle("the deal");
            Require(view.Motion.Count == (1, 1), "The deal did not play to its end: " + view.Motion.Count);
            Require(view.OpeningShown && view.Presentation!.Hand.Cards.Length == 5, "The opening placement does not follow the deal.");
            if (!frames) table.RequireBoard("the deal, " + name);
            table.PlaceOpening(wait: false);
            var seen = new HashSet<MotionKind>();
            for (int i = 0; !seen.Contains(MotionKind.Reveal); i++)
            {
                table.Until(() => table.Moving, what: "the reveal");
                var kinds = view.Motion.Kinds.ToHashSet(); seen.UnionWith(kinds);
                if (frames) table.Film("motion-opening-" + name + "-" + i);
                table.Until(() => { RequirePictures(view, "the reveal, " + name); return !table.Moving || !view.Motion.Kinds.ToHashSet().SetEquals(kinds); });
            }
            Require(!seen.Contains(MotionKind.Place), "The cards you placed on the board are placed again.");
            table.Settle("the reveal"); if (!frames) table.RequireBoard("the reveal, " + name);
        }

        PlacedStays(scenes);
        BoardComesFirst(scenes); BoardCardsComeFirst(scenes); CardsStayMade(scenes); FacesGetTheirs(scenes);
        TapPutsCardsDown(scenes);

        // Cut short in the middle, the deal leaves the table that was dealt, and it is not dealt again.
        foreach (string cut in new[] { "tap", "resize", "background", "language", "another table", "another table meanwhile", "another table after the background" })
        {
            using var table = new Table(scenes, 700, pace: 1.5);
            var view = table.View; string what = "the deal, cut short by " + cut;
            var starting = table.Session.StartNewMatchAsync("pikachu-ex", "honey-gather", "pocket-v4");
            table.Until(() => view.Motion.Synchronized, what: what); Table.Wait(300);
            Require(view.Moving, "The deal was over before it was cut short.");
            switch (cut)
            {
                case "tap": table.Tap(view.Stage!.EndTurnButton); table.Until(() => !view.Moving, 2000, what); break;
                case "resize": table.Window.Width = 420; Table.Wait(1); break;
                case "background": table.Host.SetSurfaceActive(false); Table.Wait(1); table.Host.SetSurfaceActive(true); break;
                case "language": view.SetLanguage(true); break;
                case "another table" or "another table meanwhile" or "another table after the background":
                    // Android can make the activity again while the cards are still on their way: nobody has acknowledged the match then.
                    if (cut == "another table") { table.Tap(view.Stage!.EndTurnButton); table.Settle(what); }
                    else Require(!table.Session.HasShown(table.Session.CurrentStamp!.Value), "The deal was acknowledged before it was over.");
                    if (cut == "another table after the background") { table.Host.SetSurfaceActive(false); Table.Wait(1); }
                    var second = new BattlefieldView(scenes, liveFactory: _ => table.Session, host: table.Host);
                    table.Window.Content = second;
                    if (cut == "another table after the background") table.Host.SetSurfaceActive(true);
                    table.Until(() => !second.Moving ? second.Presentation is { } model && table.Session.CanAdmit(DisplayStamp.Of(model)) : throw new InvalidOperationException("A table made again deals the match again: " + what), what: what);
                    Require(second.Motion.Count.Started == 0 && second.OpeningShown, "A table made again deals the match again: " + what);
                    Require(!view.Moving && second.Presentation!.Hand.Cards.Length == 5, "The match is not on the new table: " + what);
                    continue;
            }
            Require(!view.Moving, "It goes on: " + what);
            table.Until(() => starting.IsCompleted); table.Settle(what);
            Require(view.Motion.Count.Started == 1 && view.OpeningShown, "The match is dealt again: " + what);
            table.RequireBoard(what);
        }
    }

    /// <summary>No card loses its art on its way, also while it turns over and is edge on.</summary>
    private static void RequirePictures(BattlefieldView view, string what)
    {
        if (!view.Motion.Moving) return;
        var without = view.Motion.Layer.GetVisualDescendants().OfType<LeasedArtwork>().Where(a => a.HasSource && !a.HasArtwork).ToArray();
        Require(without.Length == 0, without.Length + " pictures are missing from cards on their way: " + what + ", " + view.Motion.Elapsed.ToString("0") + " ms");
    }

    /// <summary>A card that was just drawn can be played at once, and travels only with its board picture: that one is made before the large cards that were asked for earlier.</summary>
    private static void BoardCardsComeFirst(PreparedScenes scenes)
    {
        using var table = new Table(scenes, 700, pace: 0);
        PrintedCards.Clear(); PrintedCards.Stalled = true;
        var pokemon = scenes.Catalog!.LibraryAsync(System.Globalization.CultureInfo.GetCultureInfo("en")).GetAwaiter().GetResult().Select(c => c.Card).Where(PrintedCards.PrintsOnBoard).Take(3).ToArray();
        var output = Console.Out; var said = new StringWriter();
        try
        {
            PrintedCards.Prebake(pokemon, false, 320); PrintedCards.Prebake(pokemon, false, 160, board: true);
            Console.SetOut(said); PrintedCards.Stalled = false; table.Until(() => PrintedCards.PendingCount == 0, what: "the cards for later");
        }
        finally { Console.SetOut(output); PrintedCards.Stalled = false; }
        var made = said.ToString().Split('\n').Where(l => l.Contains("PocketEngine.PrintedCard {", StringComparison.Ordinal)).Select(l => l.Contains("\"Layout\":\"board\"", StringComparison.Ordinal)).ToArray();
        Require(made.SequenceEqual([true, true, true, false, false, false]), "Large cards are made before the ones that can be played: " + string.Join(", ", made.Select(b => b ? "board" : "large")));
    }

    /// <summary>A table with more large cards than there is room for makes each of its cards once, and keeps the small ones that can be played next.</summary>
    private static void CardsStayMade(PreparedScenes scenes)
    {
        using var table = new Table(scenes, 700, pace: 0);
        PrintedCards.Clear();
        var pokemon = scenes.Catalog!.LibraryAsync(System.Globalization.CultureInfo.GetCultureInfo("en")).GetAwaiter().GetResult().Select(c => c.Card).Where(PrintedCards.PrintsOnBoard).Take(16).ToArray();
        int Publish()
        {
            int before = PrintedCards.BakeCount;
            PrintedCards.PrebakeAnew(); PrintedCards.Prebake(pokemon, false, 160, board: true); PrintedCards.Prebake(pokemon, false, 704);
            table.Until(() => PrintedCards.PendingCount == 0, what: "the cards for later");
            return PrintedCards.BakeCount - before;
        }
        int first = Publish(), again = Publish() + Publish();
        Require(first > pokemon.Length && first < 2 * pokemon.Length, $"The large cards of {pokemon.Length} do not fill the room there is: {first} were made.");
        Require(again == 0, $"{again} cards were made again for a table that did not change.");
    }

    /// <summary>A face that waits for a card gets it, also when the cards made for later fill all the room: made once, and there when the face is laid out again.</summary>
    private static void FacesGetTheirs(PreparedScenes scenes)
    {
        using var table = new Table(scenes, 700, pace: 0);
        PrintedCards.Clear();
        var pokemon = scenes.Catalog!.LibraryAsync(System.Globalization.CultureInfo.GetCultureInfo("en")).GetAwaiter().GetResult().Select(c => c.Card).Where(PrintedCards.PrintsOnBoard).Take(17).ToArray();
        PrintedCards.PrebakeAnew(); PrintedCards.Prebake(pokemon[1..], false, 704);
        table.Until(() => PrintedCards.PendingCount == 0, what: "the cards for later");
        // Cards on screen take what is left.
        var shown = new List<PrintedBake>();
        foreach (var (width, bytes) in new[] { (320, 320 * 450 * 4), (160, 160 * 230 * 4) })
            foreach (var card in pokemon[1..]) if (PrintedCards.HeldBytes + bytes < PrintedCards.BudgetBytes) shown.Add(PrintedCards.Lease(card, false, width));
        long room = PrintedCards.BudgetBytes - PrintedCards.HeldBytes;
        Require(room is >= 0 and < 200_000, $"There is room left: {room} bytes.");
        int before = PrintedCards.BakeCount; PrintedBake? got = null; Action ready = null!;
        // As a face does: it asks again in its next layout, not at once.
        int asked = 0;
        void Ask() { if (asked++ < 5) got ??= PrintedCards.TryLease(pokemon[0], false, 288, null, board: true, ready); }
        ready = () => global::Avalonia.Threading.Dispatcher.UIThread.Post(Ask, global::Avalonia.Threading.DispatcherPriority.Render);
        Ask();
        for (int i = 0; i < 40 && got == null; i++) Table.Wait(10);
        PrintedCards.CancelWait(ready);
        Require(got != null && PrintedCards.BakeCount == before + 1, $"A card a face waits for was made {PrintedCards.BakeCount - before} times" + (got == null ? " and never shown." : "."));
        PrintedCards.Release(got!); foreach (var bake in shown) PrintedCards.Release(bake);
    }

    /// <summary>A tap that finishes a motion shows the board before any card is made for later: one takes the UI thread for up to a tenth of a second on a phone.</summary>
    private static void BoardComesFirst(PreparedScenes scenes)
    {
        using var table = new Table(scenes, 700, pace: 1);
        var view = table.View; PrintedCards.Clear();
        var starting = table.Session.StartNewMatchAsync("pikachu-ex", "honey-gather", "pocket-v4");
        table.Until(() => view.Motion.Synchronized, what: "the deal");
        Require(PrintedCards.PendingCount > 0, "No card waits to be made, so this shows nothing.");
        int made = PrintedCards.BakeCount, waiting = PrintedCards.PendingCount;
        var drawn = new TaskCompletionSource(); view.Motion.BoardDrawn = _ => drawn.Task;
        view.Motion.Finish();
        Table.Wait(60);
        Require(!view.Moving && PrintedCards.BakeCount == made, PrintedCards.BakeCount - made + " cards were made before the board was drawn.");
        drawn.SetResult();
        table.Until(() => PrintedCards.PendingCount == 0, what: "the cards for later");
        Require(PrintedCards.BakeCount > made, "The cards for later are not made after the motion: " + waiting + " waited.");
        table.Until(() => starting.IsCompleted); table.Settle("the finished deal"); table.RequireBoard("the finished deal");
    }

    /// <summary>The first frame after a tap has every card where it ends, as the board that is drawn next does.</summary>
    private static void TapPutsCardsDown(PreparedScenes scenes)
    {
        using var table = new Table(scenes, 700, pace: 1);
        var view = table.View;
        var starting = table.Session.StartNewMatchAsync("pikachu-ex", "honey-gather", "pocket-v4");
        table.Until(() => view.Motion.Synchronized, what: "the deal"); Table.Wait(300);
        var drawn = new TaskCompletionSource(); view.Motion.BoardDrawn = _ => drawn.Task;
        table.Tap(view.Stage!.EndTurnButton); Table.Wait(60);
        Require(view.Moving, "The board does not wait for the frame that puts the cards down.");
        table.NoInput(); table.Tap(view.Stage!.EndTurnButton); Table.Wait(1);
        Require(view.Moving && view.RecentIntents.All(i => i.Kind != IntentKind.EndTurn), "A second tap did something to a board the player has not seen.");
        drawn.SetResult();
        table.Until(() => starting.IsCompleted); table.Settle("the deal, put down by a tap"); table.RequireBoard("the deal, put down by a tap");
        Require(view.Motion.Count.Started == 1, "The match is dealt again after a tap.");
    }

    /// <summary>After Start the cards you placed stay on their spots, also while the pictures of what moves are waited for, and none of them moves.</summary>
    private static void PlacedStays(PreparedScenes scenes)
    {
        using var table = new Table(scenes, 700, pace: 1);
        var view = table.View;
        table.Start(() => table.Session.StartNewMatchAsync("pikachu-ex", "honey-gather", "pocket-v4"));
        table.Until(() => PrintedCards.PendingCount == 0);
        string active = view.Presentation!.Decision!.Opening!.Candidates[0].InstanceId;
        Rect Place() => view.Stage!.TileOf(active) is { IsEffectivelyVisible: true, Opacity: 1 } tile ? new Rect(tile.TranslatePoint(default, view)!.Value, tile.Bounds.Size)
            : throw new InvalidOperationException("The Active that was placed is not on its spot.");
        Rect before = default;
        void Stays(string when) => Require(Place() == before && view.Hand!.Children.OfType<CardTile>().All(t => t.Card.InstanceId != active) && view.Motion.Script?.MoverOf(active) == null, "The Active that was placed moves " + when + ".");
        try
        {
            table.PlaceOpening(wait: false, ready: () => { Table.Wait(30); before = Place(); PrintedCards.Stalled = true; PrintedCards.Clear(); });
            table.Until(() => { Stays("before the boards turn up"); return view.Moving; }, what: "the reveal");
            Table.Wait(60);
            Require(view.Moving && !view.Motion.Moving, "The cards did not have to wait for their pictures.");
            Stays("while pictures are waited for");
            PrintedCards.Stalled = false;
            table.Until(() => view.Motion.Moving || !view.Moving, what: "the reveal");
            Require(view.Motion.Moving, "The boards are not seen to turn up."); Stays("with the reveal");
        }
        finally { PrintedCards.Stalled = false; }
        table.Settle("the reveal"); Require(Place() == before, "The Active is not where it was placed."); table.RequireBoard("the reveal, after waiting for pictures");
    }

    /// <summary>Motion and Animation speed in Settings: what the device asks for holds until the player chooses, both change the next move, and both are kept.</summary>
    private static void MotionSettings(PreparedScenes scenes, bool frames)
    {
        var device = ClientHost.DeviceReducesMotion;
        try
        {
            using var table = new Table(scenes, 1, pace: 1);
            var view = table.View; ClientSettings? kept = null; view.SettingsChanged += s => kept = s;
            bool asks = true; ClientHost.DeviceReducesMotion = () => asks;
            table.Start(() => table.Session.StartAsync("01-card-energy"));
            // A tap goes to where a control is seen, and these go to where it is laid out.
            void Came() { Table.Wait(2); table.Until(() => view.Sheets.All(s => !s.Rides.Any), what: "a sheet in its place"); }
            double Next(string what)
            {
                table.Submit(view.Presentation!.Decision!.Actions.First(a => a.Role is ActionRole.AttachEnergy or ActionRole.Bench or ActionRole.EndTurn).Id);
                table.Until(() => table.Moving, what: what); double length = view.Motion.Length;
                table.Host.MotionPace = 0; view.Motion.Finish(); table.Settle(what); table.Host.MotionPace = 1;
                table.Start(() => table.Session.StartAsync("01-card-energy"));
                return length;
            }
            double faded = Next("a move on a device that asks for less motion");
            Require(faded <= 240, "The device's setting is not followed: " + faded);
            asks = false; double full = Next("a move");
            Require(full > 2 * faded, "Motion stays reduced: " + full);
            foreach (bool spanish in new[] { false, true })
            {
                view.SetLanguage(spanish); Table.Wait(30); table.Settle("the language");
                table.Tap(view.Stage!.MenuButton!); table.Until(() => view.GetVisualDescendants().Any(v => v.Name == "menu_settings"));
                Came(); table.Tap(table.Find(spanish ? "Ajustes" : "Settings")); Came();
                table.Tap(table.Find(spanish ? "Reducido" : "Reduced")); Table.Wait(30);
                Require(kept is { Motion: ClientSettings.ReducedMotion } && kept.Spanish == spanish, "Reduced is not kept: " + kept);
                table.Tap(table.Find(spanish ? "Lenta" : "Slow")); Table.Wait(30);
                Require(kept is { AnimationPace: ClientSettings.SlowPace, Motion: ClientSettings.ReducedMotion }, "Slow is not kept: " + kept);
                table.Save("motion-settings-" + (spanish ? "es" : "en"));
                view.CloseOverlay(); Came();
                Require(Math.Abs(Next("a slow fade") - 1.5 * faded) <= 2, "Slow does not make a fade longer.");
                table.Tap(view.Stage!.MenuButton!); Came(); table.Tap(table.Find(spanish ? "Ajustes" : "Settings")); Came();
                table.Tap(table.Find(spanish ? "Completo" : "Full")); Table.Wait(30); table.Tap(table.Find(spanish ? "Rápida" : "Fast")); Table.Wait(30);
                view.CloseOverlay(); Came();
                Require(Math.Abs(Next("a fast move") - .7 * full) <= 3, "Fast does not make a move shorter.");
            }
        }
        finally { ClientHost.DeviceReducesMotion = device; }
    }
}
