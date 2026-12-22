using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using PocketEngine.Client.Core;

namespace PocketEngine.Tests;

/// <summary>
/// The size grid's portable half (Milestone 5 L2): the table's geometry at every size class and the ends of its range is judged by the rules of
/// layout-rules.md, without a window. What needs text to be measured is the smoke harness's half (LayoutGridChecks).
/// </summary>
public static class LayoutGridTests
{
    private const double CardAspect = 880d / 630; // the mini and back tiers' size in card-templates.json
    private const string RulesPage = "docs/client/architecture/layout-rules.md";

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Layout grid (M5 L2): every size, Bench and hand keeps the layout rules, or breaks them exactly as layout-rules.md lists", CheckGrid);
        yield return ("Layout grid (M5 L2): the grid covers every size class, both ends of the aspect range and both sides of each breakpoint", CheckSizes);
        yield return ("Layout grid (M5 L2): each rule finds a table that breaks it, and names the two rectangles", CheckRules);
        yield return ("Layout grid (M5 L2): a new, moved, worse, fixed or eased fault disagrees with the known list", CheckKnown);
    }

    private static string Json() => File.ReadAllText(Path.Combine(World.RepoRoot(), "clients/PocketEngine.Client.Avalonia/Assets/Layout/table.json"));

    private static TableGeometryInput Input(GridCase at) => new(at.Size.Width, at.Size.Height)
    {
        RenderScale = at.RenderScale, BenchCapacity = at.Bench, Stage = LayoutRules.Stage(at.Bench), Hand = [.. Enumerable.Range(0, at.Hand).Select(i => "card-" + i.ToString(CultureInfo.InvariantCulture))],
        HandLimit = 10, HandExpanded = at.Expanded, HandPillHeight = at.Pill, OpponentHand = at.Hand, HandCardAspect = CardAspect, CardBackAspect = CardAspect,
    };

    private static ImmutableArray<LayoutFault> Judge(TableLayout layout, GridCase at) { var input = Input(at); return LayoutRules.Judge(TableGeometry.Create(layout, input), layout, input); }

    private static IEnumerable<GridCase> Cases() =>
        from size in LayoutRules.Sizes
        from bench in new[] { 3, 5 }
        from hand in new[] { 1, 10 }
        // Text size and language reach the geometry only through the height of an expanded hand's pill: none, Standard and Large.
        from pill in new[] { 0, 18, 24 }
        from scale in new[] { 1, 1.75, 2 }
        select new GridCase(size, bench, hand) { Expanded = pill > 0, Pill = pill, RenderScale = scale };

    private static void CheckGrid()
    {
        var layout = TableLayout.Parse(Json());
        var found = Cases().SelectMany(at => Judge(layout, at).Select(f => (at.Size.ToString(), at.ToString(), f))).ToArray();
        var known = KnownFault.Read(File.ReadAllText(Path.Combine(World.RepoRoot(), RulesPage))).Where(k => !LayoutRules.TableText.Contains(k.Rule) && !LayoutRules.Surfaces.Contains(k.Rule));
        var problems = KnownFault.Disagreements(found, known, 0.06, complete: true, exact: true);
        Check.True(problems.IsEmpty, "the grid and the known faults in " + RulesPage + " disagree:\n" + string.Join("\n", problems));
    }

    private static void CheckSizes()
    {
        var sizes = LayoutRules.Sizes;
        Check.Seq(["tall phone", "phone", "tablet", "desktop window"], sizes.Select(s => s.Class).Distinct());
        foreach (string reference in new[] { "360x720", "360x640", "800x1280", "720x960" }) Check.True(sizes.Any(s => s.ToString() == reference), "the baseline size " + reference);
        double[] aspects = [.. sizes.Select(s => (double)s.Width / s.Height)];
        Check.True(aspects.Min() is >= 0.419 and < 0.4215 && aspects.Max() == LayoutRules.MaxAspect, "the grid reaches both ends of the range");
        Check.True(aspects.Any(a => a is < 0.5625 and > 0.55) && aspects.Any(a => a is >= 0.5625 and < 0.57), "both sides of 9:16, where the form changes");
        Check.True(sizes.Any(s => s.Width is < 600 and >= 590) && sizes.Any(s => s.Width == 600), "both sides of 600 dp, where the scale changes");
        Check.True(sizes.Any(s => s.Width is < 900 and >= 890) && sizes.Any(s => s.Width == 900), "both sides of 900 dp, where the side panels of a landscape window dock");
        Check.True(sizes.All(s => s is { Width: >= 360, Height: >= 640 } && s.Width < s.Height), "every size is a portrait window of at least 360 x 640");
        Check.Eq(sizes.Length, sizes.Select(s => s.ToString()).Distinct().Count());
    }

    private static void CheckRules()
    {
        string json = Json();
        var layout = TableLayout.Parse(json);
        // The table breaks no rule today, so what a changed table breaks is all that is found.
        LayoutFault[] At(TableLayout table, string size, int hand = 1, int pill = 0) =>
            [.. Judge(table, new GridCase(LayoutRules.Sizes.First(s => s.ToString() == size), 3, hand) { Expanded = pill > 0, Pill = pill })];
        // table.json with one number of the first form's own zones changed: what a stage of 9:16 with a collapsed hand is drawn from.
        TableLayout Change(string zone, string property, string value) => Edit("(\"" + zone + "\":\\s*\\{[^}]*?\"" + property + "\":\\s*)[\\d.]+", "${1}" + value);
        TableLayout Edit(string pattern, string replacement)
        {
            string changed = new Regex(pattern).Replace(json, replacement, 1);
            Check.True(changed != json, "found " + pattern + " in table.json");
            return TableLayout.Parse(changed);
        }
        LayoutFault[] Break(string zone, string property, string value, int hand = 1) => At(Change(zone, property, value), "360x640", hand);
        Check.True(At(layout, "360x640").Length == 0 && At(layout, "360x640", 10).Length == 0, "nothing is broken before the change");

        var overlap = Break("deck", "y", "0.17").Single(f => f.Name == "gap: deck / discard");
        Check.True(overlap.Short > LayoutRules.MinGap && overlap.Detail.StartsWith("Player 1:deck [", StringComparison.Ordinal) && overlap.Detail.Contains(" and Player 1:discard [", StringComparison.Ordinal)
            && overlap.Detail.Contains("overlap by", StringComparison.Ordinal), overlap.Detail);
        Check.True(Break("deck", "y", "0.1055").Any(f => f.Name == "gap: deck / discard" && f.Short < LayoutRules.MinGap), "closer than the smallest gap, without touching");
        Check.True(Break("deck", "x", "0.97").Any(f => f.Name == "on screen: deck"), "a zone over the window's edge");
        Check.True(Break("active", "w", "0.12").Any(f => f.Name == "tap target: active"), "a slot too narrow to tap");
        Check.True(Break("energy", "y", "0.70", 10).Any(f => f.Name == "gap: energy / hand card"), "a hand card over the Energy Zone");
        Check.True(Break("energy", "x", "0.9").Any(f => f.Name == "drag start: energy"), "an Energy Zone in the back gesture's strip");
        Check.True(At(Edit("(\"cardWidth\":\\s*)[\\d.]+", "${1}0.05"), "360x640", 10).Any(f => f.Name == "drag start: hand card"), "a hand card too thin to pick up");

        // The opponent's deck where the player's discard pile is mirrored.
        var input = Input(new GridCase(LayoutRules.Sizes.First(s => s.ToString() == "360x640"), 3, 1));
        var crossed = input with { Stage = [.. input.Stage.Select(i => i.Id == "Player 2:deck" ? i with { Zone = "discard" } : i)] };
        Check.True(LayoutRules.Judge(TableGeometry.Create(layout, crossed), layout, crossed).Any(f => f.Name == "symmetry: deck / opponent deck"), "halves that are not mirrored");
        var tight = TableLayout.Parse(json.Replace("\"minStrip\": 0.22", "\"minStrip\": 0.6", StringComparison.Ordinal));
        var full = input with { Hand = [.. Enumerable.Range(0, 10).Select(i => "card-" + i.ToString(CultureInfo.InvariantCulture))] };
        Check.True(LayoutRules.Judge(TableGeometry.Create(layout, full), tight, full).Any(f => f.Rule == LayoutRules.HandStrip), "hand cards that show too little");

        // A form whose tallest or squarest stage is not as tall or square as its windows leave room for.
        Check.True(At(Edit("\"aspect\": 0\\.465", "\"aspect\": 0.55"), "360x857").Any(f => f.Name == "empty band: ends"), "a band above and below the stage");
        Check.True(At(Edit("\"aspect\": 1\\.0", "\"aspect\": 0.88"), "480x640", pill: 18).Any(f => f.Name == "empty band: sides"), "a band beside the stage");
        var noCap = Edit("(\"deck\":[^}]*?), \"plate\": true", "$1");
        Check.True(At(noCap, "800x1280").Any(f => f.Name == "plate size: deck") && At(noCap, "599x1064").All(f => f.Rule != LayoutRules.PlateSize), "plates past their cap");
        // The docks of a landscape window, judged as if the window were portrait.
        var docked = TableGeometry.Create(layout, input with { Width = 1200, Height = 800 });
        Check.True(LayoutRules.Judge(docked, layout, input with { Width = 1200, Height = 1600 }).Any(f => f.Rule == LayoutRules.Drawers), "docks in a portrait window");
        // A turned hand card is judged by the box around it.
        var turned = LayoutRules.Turned(new Placement("hand:x", PlacementKind.HandCard, new(0, 0, 60, 80)) { Angle = 90 });
        Check.True(Math.Abs(turned.X - 30) < 1e-9 && Math.Abs(turned.Y - 50) < 1e-9 && Math.Abs(turned.Width - 80) < 1e-9 && Math.Abs(turned.Height - 60) < 1e-9, turned.ToString());
    }

    private static void CheckKnown()
    {
        var known = KnownFault.Read("# Page\n\n" + KnownFault.Heading + "\n\n| L3-1 | gap | a / b | 2.0 | 360x640, 360x720 |\n| L3-2 | tap target | c | 3.0 | every size |\n| L4-1 | resized surface place | d | 4.0 | 360x640 |\n\n## Next\n| L3-3 | gap | not / read | 1.0 | 360x640 |\n");
        Check.Eq(3, known.Length); Check.Eq("gap: a / b", known[0].Name); Check.Eq(LayoutRules.Sizes.Length, known[1].Sizes.Length);
        Check.Eq("L4-1", known[2].Item); Check.True(LayoutRules.Surfaces.Contains(known[2].Rule), "a resize fault belongs to the drawn half");
        known = known.RemoveRange(1, 2);
        static (string, string, LayoutFault) Fault(string size, double by, string other = "b") => (size, "case at " + size, new(LayoutRules.Gap, "a", other, by, "[1, 2, 3 x 4] and [5, 6, 7 x 8]"));
        ImmutableArray<string> Of(params (string, string, LayoutFault)[] found) => KnownFault.Disagreements(found, known, 0.06, complete: true, exact: true);
        Check.True(Of(Fault("360x640", 2), Fault("360x720", 1)).IsEmpty, "found as listed");
        Check.True(Of(Fault("360x640", 2), Fault("360x720", 1), Fault("360x640", 1, "z")).Any(p => p.Contains("gap: a / z, 1 dp, at case at 360x640: [1, 2, 3 x 4] and [5, 6, 7 x 8]", StringComparison.Ordinal)), "a new fault names the case and both rectangles");
        Check.True(Of(Fault("360x640", 2), Fault("360x720", 1), Fault("800x1280", 1)).Any(p => p.Contains("case at 800x1280", StringComparison.Ordinal)), "a listed fault at another size");
        Check.True(Of(Fault("360x640", 2.5), Fault("360x720", 1)).Any(p => p.Contains("2.5 dp", StringComparison.Ordinal)), "a listed fault that got worse");
        Check.True(Of().Single().Contains("no longer found", StringComparison.Ordinal), "a fixed fault");
        Check.True(Of(Fault("360x640", 2)).Single().Contains("no longer found at 360x720", StringComparison.Ordinal), "a fault fixed at one size");
        Check.True(Of(Fault("360x640", 1), Fault("360x720", 1)).Single().Contains("down to 1.0", StringComparison.Ordinal), "a fault that got smaller");
        Check.Throws<InvalidDataException>(() => KnownFault.Read(KnownFault.Heading + "\n| L3-1 | gap | a / b | 2.0 | 1x1 |"));
        Check.Throws<InvalidDataException>(() => KnownFault.Read("no such section"));
    }
}
