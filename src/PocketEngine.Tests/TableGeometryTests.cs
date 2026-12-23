using System.Collections.Immutable;
using System.Text.Json;
using System.Text.RegularExpressions;
using PocketEngine.Client.Core;

namespace PocketEngine.Tests;

/// <summary>
/// The table's portable geometry (Milestone 5 L1): it gives the rectangles recorded in the baseline, the scene leaves placing to it, and two
/// snapshots can be compared card by card. L2's size grid builds on it.
/// </summary>
public static class TableGeometryTests
{
    private const double CardAspect = 880d / 630; // the mini and back tiers' size in card-templates.json

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Table geometry (M5 L1): every rectangle of the 16 recorded baseline tables is reproduced without a window", CheckBaseline);
        yield return ("Table geometry (M5 L1): two snapshots compare id by id, and a card is followed from the hand to the Bench", CheckCompare);
        yield return ("Table geometry (M5 L1): docks, an expanded hand, the render scale and a moment's slot follow the input", CheckInputs);
        yield return ("Table geometry (M5 L3): the forms meet at 9:16, nothing jumps while a window is resized, and plates stop growing at 1.5 times", CheckForms);
        yield return ("Table geometry (M6 G2): a discard pile takes a fingertip's tap, and never one that is meant for a Bench slot", CheckDiscardTap);
        yield return ("Table geometry (M5 L4): a desktop window opens portrait on its screen, and a dragged edge never makes it wider or narrower than the table's forms", CheckWindow);
        yield return ("Table geometry (M5 L3): table.json with a missing zone, a bad stop or an unknown form is refused", CheckInvalid);
        yield return ("Table geometry (M5 L1): overlay surfaces stay inside the window and take their widths from it", CheckOverlays);
        yield return ("Table geometry (M5 L1): the layout lives in the client core and the scene works out no zone, slot or hand place of its own", CheckSources);
    }

    private static TableLayout Layout() => TableLayout.Parse(File.ReadAllText(Path.Combine(World.RepoRoot(), "clients/PocketEngine.Client.Avalonia/Assets/Layout/table.json")));

    /// <summary>A match with a Bench of three: both boards, a hand and what stands around them.</summary>
    private static TableGeometryInput Input(double width, double height, params string[] hand)
    {
        var stage = ImmutableArray.CreateBuilder<StageItem>();
        foreach (var (player, opponent) in new[] { ("p1", false), ("p2", true) })
        {
            stage.Add(new(player + ":active", "active", opponent, CardId: player + "-active"));
            for (int i = 0; i < 3; i++) stage.Add(new(player + ":bench:" + i, StageItem.Bench, opponent, i));
            foreach (string zone in new[] { "deck", "discard", "energy" }) stage.Add(new(player + ":" + zone, zone, opponent));
        }
        stage.Add(new("opponent-hand-count", StageItem.OpponentHand)); stage.Add(new("end-turn", "endTurn")); stage.Add(new("menu", StageItem.Menu));
        return new(width, height) { BenchCapacity = 3, Stage = stage.ToImmutable(), Hand = [.. hand], HandLimit = 10, OpponentHand = 5, HandCardAspect = CardAspect, CardBackAspect = CardAspect };
    }

    private static void CheckBaseline()
    {
        var layout = Layout();
        var files = Directory.GetFiles(Path.Combine(World.RepoRoot(), "docs/client/architecture/layout-baseline"), "*.json");
        Check.Eq(16, files.Length, "four sizes, two languages, two text sizes");
        foreach (string file in files)
        {
            string name = Path.GetFileNameWithoutExtension(file);
            using var record = JsonDocument.Parse(File.ReadAllText(file));
            var root = record.RootElement;
            var zones = root.GetProperty("Zones").EnumerateObject().ToDictionary(z => z.Name, z => Numbers(z.Value), StringComparer.Ordinal);
            int hand = zones.Keys.Count(k => k.StartsWith("hand:", StringComparison.Ordinal));
            var stage = zones.Keys.Where(k => !k.StartsWith("hand:", StringComparison.Ordinal) && k != "player-hud").Select(Item).ToImmutableArray();
            var geometry = TableGeometry.Create(layout, new(root.GetProperty("Width").GetDouble(), root.GetProperty("Height").GetDouble())
            {
                BenchCapacity = zones.Keys.Count(k => k.StartsWith("Player 1:bench:", StringComparison.Ordinal)), Stage = stage,
                Hand = [.. Enumerable.Range(0, hand).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture))],
                HandLimit = 10, OpponentHand = 5, HandCardAspect = CardAspect, CardBackAspect = CardAspect,
            });
            Check.Eq(root.GetProperty("Form").GetString(), geometry.Form.Name, name);
            Same(Numbers(root.GetProperty("StageArea")), geometry.StageArea, 0.011, name + " stage area");
            Check.True(Math.Abs(root.GetProperty("StageWidth").GetDouble() - geometry.Stage.Width) < 0.02, name + " stage width");
            // Zones were recorded as computed; hand cards and buttons as drawn, on whole pixels.
            foreach (var (id, numbers) in zones)
                Same(numbers, geometry.Find(id)?.Bounds ?? throw new Exception(name + " has no " + id), id.StartsWith("hand:", StringComparison.Ordinal) ? 1.001 : 0.011, name + " " + id);
            var targets = root.GetProperty("Targets").EnumerateObject().Select(t => Numbers(t.Value)).ToList();
            foreach (string tab in new[] { GeometryIds.BattleLogTab, GeometryIds.MatchStatusTab })
            {
                var bounds = geometry.Find(tab)!.Bounds;
                Check.True(targets.Any(t => Math.Abs(t[0] - bounds.X) < 1.001 && Math.Abs(t[1] - bounds.Y) < 1.001 && t[2] == bounds.Width && t[3] == bounds.Height), name + " " + tab);
            }
            var sheet = Numbers(root.GetProperty("Surfaces").GetProperty("new-match"));
            var room = geometry.Find(OverlaySurface.NewMatch.Id)!.Bounds;
            Check.True(Math.Abs(sheet[0] - room.X) <= 1.001 && Math.Abs(sheet[2] - room.Width) <= 1.001 && Math.Abs(sheet[1] + sheet[3] - room.Bottom) <= 1.001 && sheet[1] >= room.Y - 0.001, name + " New match sheet");
        }

        static StageItem Item(string id)
        {
            string zone = id[(id.IndexOf(':') + 1)..];
            bool opponent = id.StartsWith("Player 2", StringComparison.Ordinal) || id == "opponent-stadium-empty";
            return id switch
            {
                "end-turn" => new(id, "endTurn"), "menu" => new(id, StageItem.Menu), "opponent-hand-count" => new(id, StageItem.OpponentHand),
                "stadium" or "stadium-empty" or "opponent-stadium-empty" => new(id, "stadium", opponent),
                _ when zone.StartsWith("bench:", StringComparison.Ordinal) => new(id, StageItem.Bench, opponent, zone[6] - '0'),
                _ => new(id, zone, opponent),
            };
        }
    }

    private static void CheckDiscardTap()
    {
        var layout = Layout();
        foreach (var size in LayoutRules.Sizes)
            foreach (int bench in Enumerable.Range(1, 8))
                foreach (bool opponent in new[] { false, true })
                {
                    string at = $"{size}, a Bench of {bench}, {(opponent ? "opponent" : "player")}";
                    var geometry = TableGeometry.Create(layout, new(size.Width, size.Height) { BenchCapacity = bench, HandLimit = 10, HandCardAspect = CardAspect, CardBackAspect = CardAspect });
                    var tap = geometry.Place(new("discard", StageItem.Discard, opponent)).Bounds;
                    var plate = geometry.DiscardPlate(opponent);
                    Check.True(tap.X <= plate.X + 1e-6 && tap.Y <= plate.Y + 1e-6 && tap.Right >= plate.Right - 1e-6 && tap.Bottom >= plate.Bottom - 1e-6, "the plate lies in its tap area at " + at);
                    // Released rulesets have a Bench of three, and the client is checked with five.
                    if (bench <= 5) Check.True(tap.Width >= LayoutRules.MinTap - 1e-6 && tap.Height >= LayoutRules.MinTap - 1e-6, "a fingertip across at " + at + ": " + tap);
                    for (int i = 0; i < bench; i++)
                    {
                        var slot = geometry.Place(new("slot", StageItem.Bench, opponent, i)).Bounds;
                        bool plateFree = plate.X >= slot.Right || plate.Right <= slot.X || plate.Y >= slot.Bottom || plate.Bottom <= slot.Y;
                        Check.True(!plateFree || tap.X >= slot.Right - 1e-6 || tap.Right <= slot.X + 1e-6 || tap.Y >= slot.Bottom - 1e-6 || tap.Bottom <= slot.Y + 1e-6, "over Bench slot " + i + " at " + at);
                    }
                }
    }

    private static void CheckCompare()
    {
        var layout = Layout();
        var input = Input(360, 640, "a", "b", "c");
        var before = TableGeometry.Create(layout, input);
        var again = TableGeometry.Create(layout, Input(360, 640, "a", "b", "c"));
        Check.True(before.SameAs(again) && TableGeometry.Compare(before, again).IsEmpty, "the same input gives the same geometry");

        // Card b is played from the hand to the first Bench slot.
        var played = TableGeometry.Create(layout, input with { Hand = ["a", "c"], Stage = [.. input.Stage.Select(i => i.Id == "p1:bench:0" ? i with { CardId = "b" } : i)] });
        Check.False(before.SameAs(played));
        var changes = TableGeometry.Compare(before, played).ToDictionary(c => c.Key, StringComparer.Ordinal);
        Check.Seq(["card:a", "card:b", "card:c", "p1:bench:0"], changes.Keys.Order(StringComparer.Ordinal), "the hand closes up, the card moves and the empty slot goes");
        var moved = changes["card:b"];
        Check.Eq("hand:b", moved.Before!.Id); Check.Eq("p1:bench:0", moved.After!.Id);
        Check.Eq(before.Card("b")!.Bounds, moved.Before.Bounds); Check.Eq(played.Card("b")!.Bounds, moved.After.Bounds);
        Check.True(changes["p1:bench:0"].After == null, "the empty slot has a card now");
        Check.True(before.Card("no such card") == null && before.Find("no such zone") == null);

        // At another size everything is still there under the same name.
        var larger = TableGeometry.Create(layout, input with { Width = 412, Height = 732 });
        Check.Seq(before.Placements.Select(p => p.Id), larger.Placements.Select(p => p.Id));
        Check.True(TableGeometry.Compare(before, larger).All(c => c.Before?.Id == c.After?.Id), "a resize only moves things");
        Check.Eq(before.Placements.Length, before.Placements.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count(), "every name is used once");

        // A placement that becomes another kind of thing, or changes sides, has changed even where its rectangle has not. The stage's middle
        // line is the one place where both halves put a zone in the same rectangle.
        var middle = input with { Stage = [new("shared", "endTurn")] };
        var own = TableGeometry.Create(CentredEndTurn(), middle);
        var theirs = TableGeometry.Create(CentredEndTurn(), middle with { Stage = [new("shared", "endTurn", Opponent: true)] });
        Same([own.Find("shared")!.Bounds.X, own.Find("shared")!.Bounds.Y, own.Find("shared")!.Bounds.Width, own.Find("shared")!.Bounds.Height], theirs.Find("shared")!.Bounds, 1e-6, "same place");
        var side = TableGeometry.Compare(own, theirs).Single();
        Check.True(side.Key == "shared" && !side.Before!.Opponent && side.After!.Opponent, "a change of side is a change");

        // The rule itself, one property at a time.
        var place = new Placement("slot", PlacementKind.Zone, new(10, 20, 30, 40)) { CardId = "x", Angle = 2 };
        Check.False(place.DiffersFrom(place with { Bounds = new(10.005, 20, 30, 40), Angle = 2.005 }, 0.01), "less than the tolerance is no change");
        foreach (var other in new[] { place with { Id = "other" }, place with { Kind = PlacementKind.HandCard }, place with { Opponent = true }, place with { CardId = "y" }, place with { CardId = null },
            place with { Angle = 3 }, place with { Bounds = new(11, 20, 30, 40) }, place with { Bounds = new(10, 21, 30, 40) }, place with { Bounds = new(10, 20, 31, 40) }, place with { Bounds = new(10, 20, 30, 41) } })
            Check.True(place.DiffersFrom(other, 0.01) && other.DiffersFrom(place, 0.01), "a change: " + other);
        // A property added to Placement must be compared too, or be left out here on purpose: Key follows from Id and CardId.
        Check.Seq(["Angle", "Bounds", "CardId", "Id", "Kind", "Opponent"], typeof(Placement).GetProperties().Where(p => p.CanWrite).Select(p => p.Name).Order(StringComparer.Ordinal));
    }

    /// <summary>The packaged layout with End Turn moved to the middle of the stage, where it is its own mirror image.</summary>
    private static TableLayout CentredEndTurn()
    {
        string json = File.ReadAllText(Path.Combine(World.RepoRoot(), "clients/PocketEngine.Client.Avalonia/Assets/Layout/table.json"));
        string centred = Regex.Replace(json, @"(""endTurn"":\s*\{\s*""x"":\s*)[\d.]+", "${1}0.5");
        // At every stop, half of it above the stage's middle line.
        centred = Regex.Replace(centred, @"""endTurn"":\s*\{[^}]*\}", zone => Regex.Replace(Regex.Replace(zone.Value, @"(""y"":\s*)-?[\d.]+", "${1}-0.06"), @"(""h"":\s*)[\d.]+", "${1}0.12"));
        Check.True(centred != json, "found End Turn in table.json");
        return TableLayout.Parse(centred);
    }

    private static void CheckInputs()
    {
        var layout = Layout();
        var input = Input(360, 640, "a", "b", "c");
        var phone = TableGeometry.Create(layout, input);
        Check.True(phone.Dock == 0 && phone.Find(GeometryIds.BattleLogTab) != null && phone.Find(GeometryIds.BattleLogDock) == null, "a phone has edge tabs");
        var wide = TableGeometry.Create(layout, input with { Width = 1200, Height = 800 });
        Check.True(wide.Dock == 220 && wide.StageArea.X == 220 && wide.StageArea.Width == 760 && wide.Find(GeometryIds.BattleLogTab) == null, "a wide table docks its panels");
        Check.True(wide.Stage.Width <= 600.001 && Math.Abs(wide.Stage.X + wide.Stage.Width / 2 - 600) < 0.01, "a landscape window has the 3:4 table in its middle");
        Check.True(TableGeometry.Create(layout, input with { Width = 1080, Height = 1440 }).Dock == 0, "a portrait window has drawers, however wide");
        Check.Eq(new InputRect(988, 4, 204, wide.StageArea.Height - 12), wide.Find(GeometryIds.MatchStatusDock)!.Bounds);

        var expanded = TableGeometry.Create(layout, input with { HandExpanded = true, HandPillHeight = 18 });
        Check.True(expanded.HandCardWidth > phone.HandCardWidth && expanded.StageArea.Height < phone.StageArea.Height && expanded.HandLap == phone.HandLap, "an expanded hand takes room from the stage");
        Check.Eq(expanded.Find(GeometryIds.Hand)!.Bounds.Y + 18, expanded.HandFan.Y, "the pill is above the fan");
        var half = TableGeometry.Create(layout, input with { RenderScale = 2 });
        Check.True(half.HandRow <= phone.HandRow && half.HandRow * 2 == Math.Round(half.HandRow * 2), "sizes are rounded to physical pixels");

        // The opponent's half is the player's turned about the stage's centre.
        foreach (string slot in new[] { "active", "bench:0", "bench:1", "bench:2", "deck", "discard", "energy" })
        {
            var (own, theirs) = (phone.Find("p1:" + slot)!.Bounds, phone.Find("p2:" + slot)!.Bounds);
            var stage = phone.Stage;
            Same([2 * stage.X + stage.Width - own.Right, 2 * stage.Y + stage.Height - own.Bottom, own.Width, own.Height], theirs, 1e-6, slot);
        }
        // A moment is drawn over a slot without being one of the snapshot's own placements.
        var active = input.Stage[0];
        Check.Eq(phone.Find(active.Id)!.Bounds, phone.Place(active with { Id = "moment:0", CardId = null }).Bounds);
        Check.Eq(5, phone.Placements.Count(p => p.Kind == PlacementKind.CardBack));
        foreach (double bad in new[] { double.PositiveInfinity, double.NaN, -1 })
        {
            Check.Throws<ArgumentOutOfRangeException>(() => TableGeometry.Create(layout, input with { Width = bad }));
            Check.Throws<ArgumentOutOfRangeException>(() => TableGeometry.Create(layout, input with { Height = bad }));
            Check.Throws<ArgumentOutOfRangeException>(() => TableGeometry.Create(layout, input with { RenderScale = bad }));
        }
        Check.Throws<ArgumentOutOfRangeException>(() => TableGeometry.Create(layout, input with { RenderScale = 0 }));
    }

    private static void CheckForms()
    {
        var layout = Layout();
        var input = Input(360, 640, "a", "b", "c");
        TableGeometry At(double width, double height, bool expanded = false) => TableGeometry.Create(layout, input with { Width = width, Height = height, HandExpanded = expanded, HandPillHeight = expanded ? 18 : 0 });
        Check.Eq("tall", At(360, 720).Form.Name); Check.Eq("portrait", At(360, 640).Form.Name); Check.Eq("portrait", At(480, 640).Form.Name);
        Check.Eq("tall", At(360, 900).Form.Name, "a window past the range gets the nearest form"); Check.Eq("portrait", At(1200, 800).Form.Name);

        // A window dragged dp by dp from 3:4 to the tallest: no zone, slot or hand card moves more than a few dp at a time, 9:16 included.
        foreach (bool expanded in new[] { false, true })
        {
            var last = At(360, 480, expanded);
            for (int height = 481; height <= 857; height++)
            {
                var next = At(360, height, expanded);
                foreach (var change in TableGeometry.Compare(last, next).Where(c => c.Before!.Kind != PlacementKind.Overlay))
                {
                    var (a, b) = (change.Before!.Bounds, change.After!.Bounds);
                    double moved = new[] { a.X - b.X, a.Y - b.Y, a.Width - b.Width, a.Height - b.Height }.Max(Math.Abs);
                    Check.True(moved <= 3, $"{change.Key} jumps {moved:0.##} dp from 360 x {height - 1} to {height}{(expanded ? ", hand expanded" : "")}");
                }
                last = next;
            }
        }
        // The tall form's extra height goes to the board and the hand.
        Check.True(At(360, 800).HandCardWidth > At(360, 640).HandCardWidth, "larger hand cards on a tall phone");
        Check.True(Spots(At(360, 800)) > Spots(At(360, 640)), "more room between the Active Spots on a tall phone");
        static double Spots(TableGeometry g) => g.Find("p1:active")!.Bounds.Y - g.Find("p2:active")!.Bounds.Bottom;

        // Plates grow with the stage up to 1.5 times and keep the edge they are pinned to; slots keep growing.
        var (phone, tablet, large) = (At(360, 640), At(540, 960), At(1080, 1920));
        Check.True(phone.PlateGrowth == 1 && Math.Abs(tablet.PlateGrowth - 1.5) < 1e-6 && large.PlateGrowth == 1.5, "growth follows the stage up to its cap");
        foreach (string plate in new[] { "p1:deck", "menu" })
            Check.True(Math.Abs(large.Find(plate)!.Bounds.Width - 1.5 * phone.Find(plate)!.Bounds.Width) < 0.6, plate + " stops growing");
        Check.True(Math.Abs(large.Find("p1:active")!.Bounds.Width - 3 * phone.Find("p1:active")!.Bounds.Width) < 3, "a slot does not stop");
        // End Turn is the same button everywhere: one share of the stage's width, one shape, and one place on the stage's middle line.
        foreach (var size in LayoutRules.Sizes)
            foreach (bool expanded in new[] { false, true })
            {
                var table = At(size.Width, size.Height, expanded);
                var (button, stage) = (table.Find("end-turn")!.Bounds, table.Stage);
                Check.True(Math.Abs(button.Width / stage.Width - 0.218) < 1e-4 && Math.Abs(button.Height / stage.Width - 0.1345) < 1e-4, $"End Turn has another size or shape at {size}: {button}");
                Check.True(Math.Abs(button.Y + button.Height / 2 - stage.Y - stage.Height / 2) < 0.1, $"End Turn is not on the middle line at {size}: {button}");
                Check.True(Math.Abs((button.X + button.Width / 2 - stage.X) / stage.Width - 0.7455) < 1e-4, $"End Turn is in another place at {size}: {button}");
            }
        double Edge(TableGeometry g) => (g.Stage.Right - g.Find("p1:deck")!.Bounds.Right) / g.Stage.Width;
        Check.True(Math.Abs(Edge(phone) - Edge(large)) < 1e-6, "the deck keeps its place at the side");
    }

    private static void CheckInvalid()
    {
        string json = File.ReadAllText(Path.Combine(World.RepoRoot(), "clients/PocketEngine.Client.Avalonia/Assets/Layout/table.json"));
        foreach (var (what, pattern, replacement) in new[]
        {
            ("another version", "\"version\": 2", "\"version\": 1"),
            ("a form that extends an unknown one", "\"extends\": \"portrait\"", "\"extends\": \"square\""),
            ("two stops of one shape", "\"aspect\": 0\\.7273", "\"aspect\": 1.0"),
            ("a stop without a shape", "\"aspect\": 0\\.7273", "\"aspect\": 0"),
            ("a zone without a size", "(\"energy\":\\s*\\{[^}]*?\"w\":\\s*)[\\d.]+", "${1}0"),
            ("a missing zone", "\"stadium\": +\\{ \"x\"", "\"arena\": { \"x\""),
            ("an unknown anchor", "\"anchor\": \"bottom\"", "\"anchor\": \"left\""),
            ("an unknown pin", "\"pin\": \"right\"", "\"pin\": \"top\""),
            ("a form with an empty range", "\"minAspect\": 0\\.42", "\"minAspect\": 0.6"),
        })
        {
            string changed = new Regex(pattern).Replace(json, replacement, 1);
            Check.True(changed != json, "found the place for " + what);
            Check.Throws<InvalidDataException>(() => TableLayout.Parse(changed));
        }
    }

    private static void CheckOverlays()
    {
        foreach (var (width, height) in new[] { (360d, 640d), (360, 720), (800, 1280), (1200, 800) })
        {
            var geometry = TableGeometry.Create(Layout(), Input(width, height));
            foreach (var surface in OverlaySurface.All)
            {
                var bounds = geometry.Find(surface.Id)!.Bounds;
                Check.True(bounds.X >= surface.Margin && bounds.Y >= surface.Margin && bounds.Right <= width - surface.Margin && bounds.Bottom <= height - surface.Margin
                    && bounds.Width <= surface.MaxWidthIn(width) && bounds.Width >= surface.MinWidth, $"{surface.Id} at {width} x {height}: {bounds}");
            }
            Check.Eq(Math.Min(width - 20, width < 600 ? 440 : 440 * Math.Min(1.4, width / 600)), geometry.Find(OverlaySurface.Drawer.Id)!.Bounds.Width, "a drawer grows with a large window");
            Check.Eq(10d, geometry.Find(OverlaySurface.Menu.Id)!.Bounds.X, "the menu keeps to the left");
        }
    }

    private static void CheckWindow()
    {
        var layout = Layout(); var shape = new PortraitWindow(layout);
        Check.Eq((0.42, 0.75), (layout.MinAspect, layout.MaxAspect), "the range the window is held to is table.json's");
        foreach (var (screenWidth, screenHeight, width, height) in new[]
            { (1920d, 1040d, 497d, 884d), (3840d, 2120d, 720d, 1280d), (1366d, 728d, 360d, 640d), (1080d, 1880d, 720d, 1280d), (700d, 1400d, 594d, 1057d), (0d, 0d, 360d, 640d) })
            Check.Eq((width, height), shape.Opening(screenWidth, screenHeight), $"opened on {screenWidth} x {screenHeight}");
        Check.Seq([576d, 360, 504, 720], new[] { (1366d, 768d), (360, 640), (360, 1200), (720, 960) }.Select(s => shape.WidthFor(s.Item1, s.Item2)), "the width follows the height");
        // A table of 500 x 800 in a frame of 16 x 40, at 100, 50.
        var outline = new InputRect(100, 50, 516, 840);
        InputRect Drag(SizingEdge edge, double left = 0, double top = 0, double right = 0, double bottom = 0) =>
            shape.Sizing(new(outline.X + left, outline.Y + top, outline.Width + right - left, outline.Height + bottom - top), edge, 16, 40);
        Check.Eq(outline, Drag(SizingEdge.Right), "a shape in the range is left alone");
        Check.Eq(outline with { Width = 616 }, Drag(SizingEdge.Right, right: 900), "the right edge stops at 3:4");
        Check.Eq(outline with { X = 0, Width = 616 }, Drag(SizingEdge.Left, left: -900), "the left edge stops, and the right one stays");
        Check.Eq(outline with { X = 264, Width = 352 }, Drag(SizingEdge.BottomLeft, left: 300), "the narrowest shape, by a left corner");
        Check.Eq(outline with { Width = 496, Height = 680 }, Drag(SizingEdge.Bottom, bottom: -160), "lower, the right edge comes in");
        Check.Eq(outline with { Width = 604, Height = 1440 }, Drag(SizingEdge.Bottom, bottom: 600), "higher, it goes out");
    }

    private static void CheckSources()
    {
        string scene = Path.Combine(World.RepoRoot(), "clients/PocketEngine.Client.Avalonia");
        foreach (string moved in new[] { "TableLayout.cs", "HandStyle.cs", "TableGeometry.cs" })
            Check.True(!File.Exists(Path.Combine(scene, moved)) && File.Exists(Path.Combine(World.RepoRoot(), "src/PocketEngine.Client.Core/Layout", moved)), moved + " is in the client core");
        // That the core names no UI framework is APP-13's check. Here: the scene asks the geometry instead of placing things from the data.
        var placing = new Regex(@"\.(FormFor|BenchSlots|FitWidth|StepFor|Pose|IsCrowded)\(|\bZoneRect\b");
        foreach (string file in Directory.GetFiles(scene, "*.cs"))
            Check.False(placing.IsMatch(File.ReadAllText(file)), Path.GetFileName(file) + " works out a place that belongs to TableGeometry");
    }

    private static double[] Numbers(JsonElement value) => [.. value.EnumerateArray().Select(n => n.GetDouble())];

    private static void Same(double[] expected, InputRect actual, double tolerance, string what) =>
        Check.True(Math.Abs(expected[0] - actual.X) <= tolerance && Math.Abs(expected[1] - actual.Y) <= tolerance
            && Math.Abs(expected[2] - actual.Width) <= tolerance && Math.Abs(expected[3] - actual.Height) <= tolerance, $"{what}: expected [{string.Join(", ", expected)}], got {actual}");
}
