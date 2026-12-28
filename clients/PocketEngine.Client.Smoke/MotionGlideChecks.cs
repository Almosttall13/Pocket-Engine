using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using PocketEngine.Client.Avalonia;
using PocketEngine.Presentation;
using PocketEngine.Tests;

namespace PocketEngine.Client.Smoke;

/// <summary>
/// What the player does on the table before the engine hears of it (Milestone 9 E3): a card placed in setup or taken back, one let go where it can't go, and the hand
/// that opens and closes. Each is seen to come from where it was, takes input from the first moment, and leaves the board a new table draws, however it is cut short.
/// </summary>
public static partial class MotionChecks
{
    /// <summary>How many times as long glides take while one is looked at: a machine that builds other things meanwhile can stand still for longer than one takes.</summary>
    private const double Watched = 6;
    private enum End { Over, Resize, Background, Return, Another }

    /// <param name="half">Only the placements in English (0) or Spanish (1), or only the rest (2), so that they can run side by side.</param>
    private static int Glides(PreparedScenes scenes, bool frames, int? half = null)
    {
        int checkedCases = 0;
        foreach (bool spanish in new[] { false, true })
        {
            if (half is { } only && only != (spanish ? 1 : 0)) continue;
            using var table = new Table(scenes, 900, pace: 0);
            table.View.SetLanguage(spanish);
            Deal(table);
            foreach (var size in LayoutRules.Sizes)
            {
                table.Window.Width = size.Width; table.Window.Height = size.Height; Table.Wait(1); table.Settle();
                // Between the two languages every size has each way to end one. The slow comparison with a table drawn anew is made once at each size and in each language.
                int at = LayoutRules.Sizes.IndexOf(size) + (spanish ? 3 : 0);
                for (int i = 0; i < 3; i++, checkedCases++)
                {
                    var end = (End)((at + i) % 5);
                    Placing(table, end, compare: i == 0, $"{end} at {size}, {(spanish ? "Spanish" : "English")}");
                }
                Hand(table, $"at {size}, {(spanish ? "Spanish" : "English")}");
            }
        }
        if (half is null or 2) { Reduced(scenes); LetGo(scenes, frames); }
        if (frames && (half is null or 2)) Filmed(scenes);
        return checkedCases;
    }

    private static void Deal(Table table)
    {
        for (int deal = 0; ; deal++)
        {
            Require(deal < 20, "Twenty deals never gave two Basics.");
            table.Start(() => table.Session.StartNewMatchAsync("pikachu-ex", "honey-gather", "pocket-v4"));
            if (table.View.Presentation!.Decision?.Opening?.Candidates.Length >= 2) return;
        }
    }
    private static CardTile InHand(Table table, string id) => table.View.Hand!.Children.OfType<CardTile>().Single(t => t.Card.InstanceId == id);
    private static Point PointOn(Table table, string id) =>
        table.View.Hand!.Children.OfType<CardTile>().FirstOrDefault(t => t.Card.InstanceId == id) is { } held ? held.TranslatePoint(table.View.Hand.VisiblePoint(held), table.Window)!.Value
            : table.View.Stage!.TileOf(id) is { } placed ? placed.TranslatePoint(new Point(placed.Bounds.Width / 2, placed.Bounds.Height / 2), table.Window)!.Value : throw new InvalidOperationException(id + " is nowhere.");
    private static void Press(Table table, Point at) { table.Window.MouseDown(at, MouseButton.Left); table.Window.MouseUp(at, MouseButton.Left); }
    private static void Idle(Table table, string what) => table.Until(() => table.AtRest && !table.View.Glides.Gliding.Any() && !table.View.Dragging
        && global::Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(table.View).OfType<CardFace>().All(f => !f.IsEffectivelyVisible || !f.IsPrinted || f.Bake != null), 8000, what);
    private static void Agree(Table table, string what, string active, params string[] bench)
    {
        table.Until(() => table.AtRest && (table.Session.OpeningDraft?.ActiveId ?? "") == active && (table.Session.OpeningDraft?.BenchIds ?? []).SequenceEqual(bench), 5000, what);
        var board = table.View.Presentation!;
        Require((board.Player.Active.Pokemon?.InstanceId ?? "") == active && board.Player.Bench.Select(b => b.Pokemon?.InstanceId).OfType<string>().SequenceEqual(bench), "The board does not show the placement: " + what);
        Require(board.Hand.Cards.Length + bench.Length + (active.Length > 0 ? 1 : 0) == 5, "A card is lost or doubled: " + what);
    }
    private static bool Close(Point a, Point b, double by = 2) => Math.Abs(a.X - b.X) <= by && Math.Abs(a.Y - b.Y) <= by;

    private static void Placing(Table table, End end, bool compare, string what)
    {
        var view = table.View; var glides = view.Glides; table.Host.MotionPace = 0;
        var basics = view.Presentation!.Decision!.Opening!.Candidates.Select(c => c.InstanceId).ToArray(); string first = basics[0], second = basics[1];
        Agree(table, what, "");
        Idle(table, what);
        var home = glides.Place(first)!.Value; var spot = glides.Place("zone:" + BattlefieldStage.SlotId(view.Presentation.Player.PlayerId, null))!.Value;
        table.Host.MotionPace = Watched;
        Press(table, PointOn(table, first));
        table.Until(() => glides.Gliding.Contains(first), 2000, "the card to set out: " + what);
        Require(glides.Seen(first) is { } seen && Along(seen.Centre, home.Centre, spot.Centre), $"The card is at {glides.Seen(first)?.Centre}, not between its hand {home.Centre} and its spot {spot.Centre}: {what}");
        Require(ReferenceEquals(view.Stage!.TileOf(first)!.Parent, view.Stage) || view.Stage.TileOf(first) != null, "The card is not on the board yet: " + what);
        table.Until(() => table.Session.CanAdmit(DisplayStamp.Of(view.Presentation!)), 100 * 20, what);
        Require(glides.Gliding.Contains(first), "Input waits for the card: " + what);
        string active = first; string[] bench = [];
        switch (end)
        {
            case End.Resize:
                double width = table.Window.Width, height = table.Window.Height;
                table.Window.Width = width + 30; table.Window.Height = height - 40; Table.Wait(1);
                Require(!glides.Gliding.Any(), "Another size does not end it: " + what);
                Agree(table, what, active, bench);
                table.Window.Width = width; table.Window.Height = height; Table.Wait(1);
                break;
            case End.Background:
                table.Host.SetSurfaceActive(false); Table.Wait(1);
                Require(!glides.Gliding.Any(), "The background does not end it: " + what);
                table.Host.SetSurfaceActive(true);
                break;
            case End.Return:
                // On the lower part of its spot, which it covers from well before it is there until it is: it turns round where it is.
                var low = spot.Centre + new Point(0, spot.Width * .4);
                table.Until(() => glides.Seen(first) is not { } on || on.Centre.Y < low.Y, 2000, what); Pump();
                var before = glides.Seen(first) ?? spot;
                Press(table, low); active = "";
                Require(view.RecentIntents[^1].Kind == IntentKind.PlaceOpening && view.RecentIntents[^1].CardId == first, $"A tap on a card on its way, seen at {before.Centre}, means {view.RecentIntents[^1]}: {what}");
                Agree(table, what, active, bench);
                Require(glides.Place(first) is { } back && Close(back.Centre, home.Centre), "It does not go back to its place in the hand: " + what);
                Require(glides.Seen(first) is not { } turned || turned.Centre.Y >= Math.Min(before.Centre.Y, spot.Centre.Y) - 2, "It jumps when it turns round: " + what);
                break;
            case End.Another:
                // The hand closes its gap in less time than the card takes to its spot. Until then the second card is seen beside its place, and a tap there is for its neighbour.
                table.Until(() => !glides.Gliding.Contains(second), 3000, what); Pump();
                Press(table, PointOn(table, second)); bench = [second];
                Require(view.RecentIntents[^1].Kind == IntentKind.PlaceOpening && view.RecentIntents[^1].CardId == second, $"A tap on the second card means {view.RecentIntents[^1]}: {what}");
                Agree(table, what, active, bench);
                break;
        }
        Agree(table, what, active, bench);
        if (end != End.Over) view.StopMotion(); // one that is left alone ends by itself; the others have been seen
        Idle(table, what);
        if (compare) { table.Host.MotionPace = 0; table.RequireBoard(what); }
        table.Host.MotionPace = 1;
        // Taken back, one after the other, the second while the first is still on its way.
        foreach (string id in bench.Append(active).Where(id => id.Length > 0)) { Press(table, PointOn(table, id)); table.Until(() => view.Stage!.TileOf(id) == null, 3000, what); }
        Agree(table, what, "");
        Idle(table, what);
    }
    private static bool Along(Point at, Point from, Point to)
    {
        var way = to - from; double length = Math.Sqrt(way.X * way.X + way.Y * way.Y), share = Vector.Dot(at - from, way) / (length * length); var off = at - (from + way * share);
        return share is >= -.01 and <= 1.01 && Math.Sqrt(off.X * off.X + off.Y * off.Y) < 2;
    }

    /// <summary>The hand opens and closes, also when it is closed before it was open and when the window changes on the way.</summary>
    private static void Hand(Table table, string what)
    {
        var view = table.View; var glides = view.Glides; table.Host.MotionPace = Watched;
        string card = view.Hand!.Children.OfType<CardTile>().First().Card.InstanceId;
        var closed = glides.Place(card)!.Value;
        view.ExpandHand(true); view.UpdateLayout();
        Require(glides.Seen(card) is { } rising && rising.Width < glides.Place(card)!.Value.Width, "The hand does not rise: " + what);
        table.Until(() => glides.Seen(card) is not { } now || now.Width > closed.Width * 1.05, 2000, what);
        view.ExpandHand(false); view.UpdateLayout();
        Require(glides.Seen(card) is { } sinking && sinking.Width > closed.Width && Close(glides.Place(card)!.Value.Centre, closed.Centre), "The hand does not close from where it was: " + what);
        Require(!glides.Clipped, "The hand that closes is cut off: " + what);
        view.ExpandHand(true); view.UpdateLayout(); double width = table.Window.Width; table.Window.Width = width + 20; Table.Wait(1);
        Require(!glides.Gliding.Any(), "Another size does not leave the hand open at once: " + what);
        view.ExpandHand(false); table.Window.Width = width; Table.Wait(1);
        Idle(table, what);
        table.Host.MotionPace = 0;
        Require(Close(glides.Place(card)!.Value.Centre, closed.Centre), "The hand is not closed: " + what);
        Require(glides.Clipped, "The hand can be seen outside its place for good: " + what);
    }

    /// <summary>With reduced motion nothing travels, and the board is the same.</summary>
    private static void Reduced(PreparedScenes scenes)
    {
        using var table = new Table(scenes, 900, pace: 0);
        Deal(table); table.View.SetMotion(ClientSettings.ReducedMotion); table.Host.MotionPace = 1; Table.Wait(1);
        string card = table.View.Presentation!.Decision!.Opening!.Candidates[0].InstanceId; int count = table.View.Glides.Count;
        Press(table, PointOn(table, card)); Agree(table, "reduced", card);
        Require(!table.View.Glides.Gliding.Any() && table.View.Glides.Count > count, "With reduced motion the placed card travels, or does not fade in.");
        table.View.ExpandHand(true); table.View.UpdateLayout(); Require(!table.View.Glides.Gliding.Any(), "With reduced motion the hand travels.");
        table.View.ExpandHand(false); Table.Wait(400); table.Host.MotionPace = 0; table.RequireBoard("a card placed with reduced motion");
    }

    /// <summary>What is let go where it can't go comes back from the finger: a Basic in setup, the Energy, a hand card, and the card that waited at the edge.</summary>
    private static void LetGo(PreparedScenes scenes, bool frames)
    {
        using (var table = new Table(scenes, 900, pace: 0))
        {
            Deal(table); var view = table.View; table.Host.MotionPace = Watched;
            string basic = view.Presentation!.Decision!.Opening!.Candidates[0].InstanceId;
            Carry(table, PointOn(table, basic), new Point(180, 90));
            Back(table, basic, new Point(180, 90), "a Basic let go over the opponent's board"); Agree(table, "a Basic let go elsewhere", ""); Idle(table, "a Basic that is back");
            var spot = view.Stage!.ControlIn(BattlefieldStage.SlotId(view.Presentation!.Player.PlayerId, null))!;
            var over = spot.TranslatePoint(new Point(spot.Bounds.Width / 2 + 9, spot.Bounds.Height / 2 + 20), table.Window)!.Value;
            Carry(table, PointOn(table, basic), over);
            table.Until(() => view.Stage!.TileOf(basic) != null, 2000, "a Basic let go over its spot");
            Require(view.Glides.Seen(basic) is not { } lands || Close(lands.Centre, over, 24), "A dropped Basic does not go on from the finger.");
            Agree(table, "a Basic let go over its spot", basic); Idle(table, "a dropped Basic");
            table.Host.MotionPace = 0; table.RequireBoard("a dropped Basic");
        }
        using (var table = new Table(scenes, 1, pace: 0))
        {
            table.Start(() => table.Session.StartAsync("01-card-energy")); var view = table.View; table.Host.MotionPace = Watched;
            var away = new Point(180, 60); var orb = view.Stage!.EnergyButton!;
            Carry(table, orb.TranslatePoint(new Point(orb.Bounds.Width / 2, orb.Bounds.Height / 2), table.Window)!.Value, away);
            Back(table, "energy", away, "Energy let go over nothing");
            // It is drawn on its way, and not only on its place: what is where it passes is not what is there afterwards.
            var passing = view.Glides.Seen("energy")!.Value.Centre; var under = Around(table, passing); Idle(table, "Energy let go");
            Require(!under.AsSpan().SequenceEqual(Around(table, passing)), "Energy on its way back is not seen at " + passing + ".");
            table.Host.MotionPace = 0; table.RequireBoard("Energy let go over nothing"); table.Host.MotionPace = Watched;
            string card = view.Presentation!.Decision!.Actions.First(a => a.Role == ActionRole.Bench).HandCardId!;
            // Escape while it is held.
            var start = PointOn(table, card);
            table.Window.MouseDown(start, MouseButton.Left); table.Window.MouseMove(start - new Point(0, 16)); table.Until(() => view.Dragging, what: "a held card"); table.Window.MouseMove(new Point(120, 300));
            table.Window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Back(table, card, new Point(120, 300), "a card put down with Escape"); table.Window.MouseUp(new Point(120, 300), MouseButton.Left); Idle(table, "Escape");
            // Over the table it waits at the edge, and goes back from there.
            Carry(table, PointOn(table, card), new Point(200, 300));
            Back(table, "parked", new Point(200, 300), "a card that goes to wait at the edge"); Idle(table, "a card at the edge");
            var parked = view.GetVisualTiles().Single(t => t.Name == "parked_card"); var edge = parked.Bounds.Center;
            Press(table, new Point(165, 20));
            Back(table, card, edge, "a card that waited at the edge"); Idle(table, "a card back from the edge");
            table.Host.MotionPace = 0; table.RequireBoard("a card back from the edge");
        }
    }
    /// <summary>The picture of the table in the 24 pixels around a point.</summary>
    private static byte[] Around(Table table, Point at)
    {
        Pump(); using var frame = table.Window.CaptureRenderedFrame()!; using var pixels = frame.Lock();
        var part = new byte[24 * 24 * 4]; int left = Math.Clamp((int)at.X - 12, 0, pixels.Size.Width - 24), top = Math.Clamp((int)at.Y - 12, 0, pixels.Size.Height - 24);
        for (int row = 0; row < 24; row++) System.Runtime.InteropServices.Marshal.Copy(pixels.Address + (top + row) * pixels.RowBytes + left * 4, part, row * 24 * 4, 24 * 4);
        return part;
    }
    private static IEnumerable<CardTile> GetVisualTiles(this BattlefieldView view) => global::Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(view).OfType<CardTile>();
    private static void Carry(Table table, Point from, Point to)
    {
        table.Window.MouseDown(from, MouseButton.Left); table.Window.MouseMove(from - new Point(0, 16));
        table.Until(() => table.View.Dragging && table.AtRest, what: "picking up at " + from);
        table.Window.MouseMove((from + to) / 2); table.Window.MouseMove(to); Pump(); table.Window.MouseUp(to, MouseButton.Left);
    }
    private static void Back(Table table, string key, Point from, string what)
    {
        table.Until(() => table.View.Glides.Gliding.Contains(key), 2000, "the glide of " + what);
        Require(table.View.Glides.Seen(key) is { } seen && Along(seen.Centre, from, (table.View.Glides.Place(key) ?? seen).Centre), $"It comes from {table.View.Glides.Seen(key)?.Centre}, not from {from}: {what}");
    }

    /// <summary>Pictures to look at, not a check.</summary>
    private static void Filmed(PreparedScenes scenes)
    {
        using var table = new Table(scenes, 900, pace: 0); Deal(table); var view = table.View; table.Host.MotionPace = 1; Table.Wait(300);
        var basics = view.Presentation!.Decision!.Opening!.Candidates.Select(c => c.InstanceId).ToArray();
        void Shoot(string name, Action act) { act(); for (int i = 0; i < 9; i++) { table.Save($"glide-{name}-{i}"); Table.Wait(12); } Table.Wait(400); }
        Shoot("place", () => Press(table, PointOn(table, basics[0])));
        Shoot("place-bench", () => Press(table, PointOn(table, basics[1])));
        Shoot("return", () => Press(table, PointOn(table, basics[0])));
        Shoot("open", () => view.ExpandHand(true));
        Shoot("close", () => view.ExpandHand(false));
        Shoot("back", () => Carry(table, PointOn(table, basics[0]), new Point(180, 90)));
    }
}
