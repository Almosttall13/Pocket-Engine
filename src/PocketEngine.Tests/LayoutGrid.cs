using System.Collections.Immutable;
using System.Globalization;
using PocketEngine.Client.Core;

namespace PocketEngine.Tests;

/// <summary>One size of the grid, in dp of usable area.</summary>
public sealed record GridSize(string Class, int Width, int Height)
{
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Width}x{Height}");
}

/// <summary>What is on the table at one point of the grid.</summary>
public sealed record GridCase(GridSize Size, int Bench, int Hand)
{
    public bool Expanded { get; init; }
    /// <summary>The height of the expanded hand's pill, which is all that text size changes in the geometry.</summary>
    public double Pill { get; init; }
    public double RenderScale { get; init; } = 1;
    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"{Size.Class} {Size}, Bench of {Bench}, hand of {Hand}{(Expanded ? $" expanded under a {Pill} dp pill" : "")}{(RenderScale == 1 ? "" : $", render scale {RenderScale}")}");
}

/// <summary>One place where the table breaks a layout rule.</summary>
/// <param name="Rule">Which rule, by its name in <see cref="LayoutRules"/>.</param>
/// <param name="What">What breaks it, without the player or the slot number ("bench", "opponent deck"), so one fault has one name.</param>
/// <param name="Other">The other half of a pair, or null.</param>
/// <param name="Short">By how much, in dp.</param>
/// <param name="Detail">The rectangles and the numbers.</param>
public sealed record LayoutFault(string Rule, string What, string? Other, double Short, string Detail)
{
    public string Name => Rule + ": " + What + (Other == null ? "" : " / " + Other);
}

/// <summary>
/// The rules of docs/client/architecture/layout-rules.md that a <see cref="TableGeometry"/> can be judged by. The portable grid
/// (<see cref="LayoutGridTests"/>) and the smoke harness, which compiles this file too, use the same rules.
/// </summary>
public static class LayoutRules
{
    public const string Tap = "tap target", Gap = "gap", OnScreen = "on screen", Symmetry = "symmetry", Range = "empty band", Drawers = "drawers", HandStrip = "hand strip",
        PlateSize = "plate size", DragStart = "drag start",
        TextFit = "text fit", TextSize = "text size", TextGrowth = "text growth", SurfaceTap = "surface tap target", SurfaceOnScreen = "surface on screen",
        SurfaceTextFit = "surface text fit", SurfaceTextSize = "surface text size";
    /// <summary>Begins the name of a surface's rule when it was open while the window was resized, and nothing was drawn again.</summary>
    public const string Resized = "resized ";
    /// <summary>After a resize an open surface and its controls are where they would be had it been opened at that size.</summary>
    public const string ResizedPlace = Resized + "surface place";
    /// <summary>The rules for text on the table, which only the smoke harness can judge: text has to be measured.</summary>
    public static ImmutableHashSet<string> TableText { get; } = [TextFit, TextSize, TextGrowth];
    /// <summary>The rules for what opens over the table, which only the smoke harness can judge: it has to be open.</summary>
    public static ImmutableHashSet<string> Surfaces { get; } =
        [SurfaceTap, SurfaceOnScreen, SurfaceTextFit, SurfaceTextSize, Resized + SurfaceTap, Resized + SurfaceOnScreen, Resized + SurfaceTextFit, Resized + SurfaceTextSize, ResizedPlace];
    public const double MinTap = 48, MinGap = 4, SymmetryTolerance = 0.5, MinText = 9, MinStrip = 12, MaxGrowth = 1.5, GrowthWidth = 360, LargeWidth = 600, MinAspect = 0.42, MaxAspect = 0.75;
    /// <summary>How far from the sides Android's back gesture starts: a drag that begins there never reaches the table.</summary>
    public const double GestureStrip = 24;
    /// <summary>Less than this is rounding, not a fault.</summary>
    public const double Slack = 0.05;

    /// <summary>
    /// Every size class at its reference size (first) and at the ends of its range: the narrowest and widest shape, the breakpoints, and the
    /// widths where today's code changes what it does.
    /// </summary>
    public static ImmutableArray<GridSize> Sizes { get; } =
    [
        new("tall phone", 360, 720), new("tall phone", 360, 857), new("tall phone", 412, 915), new("tall phone", 360, 648),
        new("phone", 360, 640), new("phone", 412, 660), new("phone", 480, 640), new("phone", 599, 1064),
        new("tablet", 800, 1280), new("tablet", 600, 960), new("tablet", 768, 1024), new("tablet", 899, 1440),
        new("desktop window", 720, 960), new("desktop window", 540, 960), new("desktop window", 605, 1440), new("desktop window", 900, 1200), new("desktop window", 1080, 1440),
    ];

    /// <summary>What a match shows on the stage, by the names the scene gives it. Every zone is there, also those that come and go.</summary>
    public static ImmutableArray<StageItem> Stage(int bench)
    {
        var stage = ImmutableArray.CreateBuilder<StageItem>();
        foreach (var (player, opponent) in new[] { ("Player 1", false), ("Player 2", true) })
        {
            stage.Add(new(player + ":active", "active", opponent, CardId: player + "-active"));
            for (int i = 0; i < bench; i++) stage.Add(new(player + ":bench:" + i.ToString(CultureInfo.InvariantCulture), StageItem.Bench, opponent, i));
            foreach (string zone in new[] { "deck", "discard", "energy", "effects" }) stage.Add(new(player + ":" + zone, zone, opponent));
            if (opponent) stage.Add(new(player + ":hud", "hud", true));
        }
        stage.Add(new("opponent-hand-count", StageItem.OpponentHand)); stage.Add(new("end-turn", "endTurn")); stage.Add(new("menu", StageItem.Menu));
        stage.Add(new("stadium-empty", "stadium")); stage.Add(new("opponent-stadium-empty", "stadium", true));
        return stage.ToImmutable();
    }

    /// <summary>Every fault of <paramref name="geometry"/>, which <paramref name="layout"/> gave for <paramref name="input"/>.</summary>
    public static ImmutableArray<LayoutFault> Judge(TableGeometry geometry, TableLayout layout, TableGeometryInput input)
    {
        var faults = ImmutableArray.CreateBuilder<LayoutFault>();
        double width = input.Width, height = input.Height, minStrip = layout.Hand.MinStrip;
        // The table is laid out on whole physical pixels, so a window that is not a whole number of them is up to one larger.
        double Whole(double value) => Math.Ceiling(Math.Round(value * input.RenderScale, 6)) / input.RenderScale;
        var window = new InputRect(0, 0, Whole(width), Whole(height));
        void Fault(string rule, Placement a, Placement? b, double by, string detail)
        {
            if (by > Slack) faults.Add(new(rule, NameOf(a), b == null ? null : NameOf(b), by, $"{a.Id} {Text(a.Bounds)}{(b == null ? "" : $" and {b.Id} {Text(b.Bounds)}")}: {detail}"));
        }

        foreach (var control in geometry.Placements.Where(IsControl))
            Fault(Tap, control, null, MinTap - Math.Min(control.Bounds.Width, control.Bounds.Height), Say($"needs {MinTap} x {MinTap}"));

        // Drags start from the Energy Zone, clear of the side gesture strips, and from the hand, of which each card must show something beside them.
        foreach (var source in geometry.Placements.Where(p => NameOf(p) == "energy"))
            Fault(DragStart, source, null, GestureStrip - Math.Min(source.Bounds.X, width - source.Bounds.Right), Say($"in the {GestureStrip} dp beside the window's edge, where the back gesture starts"));
        var held = geometry.Placements.Where(p => p.Kind == PlacementKind.HandCard).ToArray();
        for (int i = 0; i < held.Length; i++)
        {
            double from = Math.Max(held[i].Bounds.X, GestureStrip), to = Math.Min(i == held.Length - 1 ? held[i].Bounds.Right : held[i].Bounds.X + geometry.HandStep, width - GestureStrip);
            Fault(DragStart, held[i], null, MinStrip - (to - from), Say($"shows {to - from:0.##} beside the gesture strips, needs {MinStrip}"));
        }

        // The board: every zone, and the edge tabs that lie over it. The opponent's HUD bar and hand may touch.
        var board = geometry.Placements.Where(p => p.Kind == PlacementKind.Zone || p.Id is GeometryIds.BattleLogTab or GeometryIds.MatchStatusTab).ToArray();
        for (int i = 0; i < board.Length; i++)
            for (int j = i + 1; j < board.Length; j++)
            {
                double gap = Apart(board[i].Bounds, board[j].Bounds);
                bool mayTouch = NameOf(board[i]) is "opponent hud" or "opponent hand" && NameOf(board[j]) is "opponent hud" or "opponent hand";
                Fault(Gap, board[i], board[j], (mayTouch ? 0 : MinGap) - gap, gap < 0 ? Say($"overlap by {-gap:0.##}") : Say($"{gap:0.##} apart, needs {MinGap}"));
            }
        // The hand reaches up over the stage's bottom edge, but not over what is on the stage. A raised or hovered card is on top on purpose.
        foreach (var card in geometry.Placements.Where(p => p.Kind == PlacementKind.HandCard))
            foreach (var zone in board)
                Fault(Gap, zone, card, -Apart(zone.Bounds, Turned(card)), Say($"the hand card covers {-Apart(zone.Bounds, Turned(card)):0.##}"));

        foreach (var placement in geometry.Placements)
        {
            // Only what shows of the hand counts, and the opponent's backs hang from above the window; both must stay between the sides.
            bool hand = placement.Kind is PlacementKind.HandCard or PlacementKind.CardBack;
            var box = hand ? Turned(placement) : placement.Bounds;
            double beyond = Math.Max(window.X - box.X, box.Right - window.Right);
            if (!hand) beyond = Math.Max(beyond, Math.Max(window.Y - box.Y, box.Bottom - window.Bottom));
            else if (placement.Kind == PlacementKind.HandCard) beyond = Math.Max(beyond, window.Y - box.Y);
            Fault(OnScreen, placement, null, beyond, Say($"{beyond:0.##} outside the {width} x {height} window"));
        }

        foreach (var own in geometry.Placements.Where(p => p is { Kind: PlacementKind.Zone, Opponent: false }))
        {
            string? mirrored = own.Id == "stadium-empty" ? "opponent-stadium-empty" : own.Id.StartsWith("Player 1:", StringComparison.Ordinal) ? "Player 2" + own.Id["Player 1".Length..] : null;
            if (mirrored == null || geometry.Find(mirrored) is not { } theirs) continue;
            var (stage, a, b) = (geometry.Stage, own.Bounds, theirs.Bounds);
            double off = new[] { 2 * stage.X + stage.Width - a.Right - b.X, 2 * stage.Y + stage.Height - a.Bottom - b.Y, a.Width - b.Width, a.Height - b.Height }.Max(Math.Abs);
            Fault(Symmetry, own, theirs, off - SymmetryTolerance, Say($"{off:0.##} from the player's half turned about the stage's centre"));
        }

        // End Turn is not one of them: it scales with the stage as the cards do, so it looks the same on every table (owner, 2026-12-21).
        // On a large table, plates grow with the stage up to 1.5 times what they are on the reference phone.
        var phone = TableGeometry.Create(layout, input with { Width = GrowthWidth, Height = 640, RenderScale = 1 });
        foreach (var plate in geometry.Placements.Where(p => width >= LargeWidth && NameOf(p) is "deck" or "opponent deck" or "discard" or "opponent discard" or "opponent hud" or GeometryIds.PlayerHud or "effects" or "opponent effects" or "menu"))
            if (phone.Find(plate.Id) is { } small)
            {
                double most = small.Bounds.Width / phone.Stage.Width * GrowthWidth * MaxGrowth;
                Fault(PlateSize, plate, null, plate.Bounds.Width - most, Say($"at most {most:0.##} wide ({MaxGrowth} times the phone's)"));
            }

        double aspect = width / height;
        if (aspect is >= MinAspect - 0.0005 and <= MaxAspect + 0.0005)
        {
            double sides = (geometry.StageArea.Width - geometry.Stage.Width) / 2, ends = (geometry.StageArea.Height - geometry.Stage.Height) / 2;
            string stage = $"stage {Text(geometry.Stage)} in {Text(geometry.StageArea)}: ";
            if (sides > MinGap) faults.Add(new(Range, "sides", null, sides, stage + Say($"{sides:0.##} empty on each side")));
            if (ends > MinGap) faults.Add(new(Range, "ends", null, ends, stage + Say($"{ends:0.##} empty above and below")));
        }
        if (width < height && geometry.Dock > 0) faults.Add(new(Drawers, "side panels", null, geometry.Dock, Say($"docked at {geometry.Dock} a side in a portrait window")));
        if (geometry.HandStep > 0 && geometry.HandCardWidth * minStrip - geometry.HandStep is > 0.05 and var hidden)
            faults.Add(new(HandStrip, "hand card", null, hidden, Say($"{geometry.HandStep:0.##} of a {geometry.HandCardWidth:0.##} card shows, needs {geometry.HandCardWidth * minStrip:0.##}")));
        return faults.ToImmutable();
    }

    /// <summary>Whether a tap on it does something: the slots, the player's Energy, both effect markers, both discard piles, End Turn, the menu and the edge tabs. Hand cards are exempt.</summary>
    private static bool IsControl(Placement p) => p.Id is "end-turn" or "menu" or GeometryIds.BattleLogTab or GeometryIds.MatchStatusTab
        || NameOf(p) is "energy" or "effects" or "opponent effects" or "active" or "opponent active" or "bench" or "opponent bench" or "stadium" or "opponent stadium"
            or "discard" or "opponent discard";

    /// <summary>A placement's name without the player and the slot number.</summary>
    public static string NameOf(Placement p) => p.Kind switch
    {
        PlacementKind.HandCard => "hand card", PlacementKind.CardBack => "opponent hand card",
        _ => NameOf(p.Id, p.Opponent),
    };

    public static string NameOf(string id, bool opponent)
    {
        if (id == "opponent-hand-count") return "opponent hand";
        if (id is "stadium" or "stadium-empty" or "opponent-stadium-empty") return opponent ? "opponent stadium" : "stadium";
        string[] parts = id.Split(':');
        return parts.Length > 1 && parts[0] != "overlay" ? (opponent ? "opponent " : "") + parts[1] : id;
    }

    /// <summary>The distance between two rectangles along the axis that separates them most; negative when they overlap.</summary>
    public static double Apart(InputRect a, InputRect b) => Math.Max(Math.Max(b.X - a.Right, a.X - b.Right), Math.Max(b.Y - a.Bottom, a.Y - b.Bottom));

    /// <summary>The box around a card once it is turned: a hand card about its bottom middle, a card back about its top middle.</summary>
    public static InputRect Turned(Placement p)
    {
        double angle = p.Angle * Math.PI / 180, cos = Math.Cos(angle), sin = Math.Sin(angle);
        var b = p.Bounds;
        double px = b.X + b.Width / 2, py = p.Kind == PlacementKind.CardBack ? b.Y : b.Bottom;
        var corners = new[] { (b.X, b.Y), (b.Right, b.Y), (b.X, b.Bottom), (b.Right, b.Bottom) }
            .Select(c => (X: px + (c.Item1 - px) * cos - (c.Item2 - py) * sin, Y: py + (c.Item1 - px) * sin + (c.Item2 - py) * cos)).ToArray();
        double x = corners.Min(c => c.X), y = corners.Min(c => c.Y);
        return new(x, y, corners.Max(c => c.X) - x, corners.Max(c => c.Y) - y);
    }

    public static string Text(InputRect r) => Say($"[{r.X:0.##}, {r.Y:0.##}, {r.Width:0.##} x {r.Height:0.##}]");
    private static string Say(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// The faults that are known and waiting for L3 or L4, read from the table under "The exact list" in layout-rules.md. The table is the only
/// list: a fault that is not in it fails the grid, and so does a row that no longer describes what is found, so a fix takes its row away.
/// </summary>
public sealed record KnownFault(string Item, string Name, double Worst, ImmutableArray<string> Sizes)
{
    public string Rule => Name[..Name.IndexOf(": ", StringComparison.Ordinal)];
    public const string Heading = "### The exact list", EverySize = "every size";

    public static ImmutableArray<KnownFault> Read(string markdown)
    {
        int at = markdown.IndexOf(Heading, StringComparison.Ordinal);
        if (at < 0) throw new InvalidDataException("layout-rules.md has no section \"" + Heading + "\".");
        string section = markdown[(at + Heading.Length)..];
        int end = section.IndexOf("\n#", StringComparison.Ordinal);
        if (end >= 0) section = section[..end];
        var known = ImmutableArray.CreateBuilder<KnownFault>();
        foreach (string line in section.Split('\n').Where(l => l.StartsWith("| L3-", StringComparison.Ordinal) || l.StartsWith("| L4-", StringComparison.Ordinal)))
        {
            string[] cells = [.. line.Trim().Trim('|').Split('|').Select(c => c.Trim())];
            if (cells.Length != 5) throw new InvalidDataException("A row of the known faults needs five cells: " + line);
            var sizes = cells[4] == EverySize ? [.. LayoutRules.Sizes.Select(s => s.ToString())] : cells[4].Split(", ").ToImmutableArray();
            if (sizes.FirstOrDefault(s => !LayoutRules.Sizes.Any(g => g.ToString() == s)) is { } unknown) throw new InvalidDataException("No such size in the grid: " + unknown);
            known.Add(new(cells[0], cells[1] + ": " + cells[2], double.Parse(cells[3], CultureInfo.InvariantCulture), sizes));
        }
        return known.ToImmutable();
    }

    /// <summary>
    /// What is wrong between the faults found and the known ones; empty when they agree. Each fault that is new, at a new size or worse than its
    /// row is given with the case it was found in and its rectangles.
    /// </summary>
    /// <param name="tolerance">How far, in dp, a fault may be from its row.</param>
    /// <param name="complete">Every row must be found at some size.</param>
    /// <param name="exact">Every row must be found at each size it names, and be as bad as it says.</param>
    public static ImmutableArray<string> Disagreements(IEnumerable<(string Size, string Where, LayoutFault Fault)> found, IEnumerable<KnownFault> known, double tolerance, bool complete, bool exact = false)
    {
        var problems = ImmutableArray.CreateBuilder<string>();
        var rows = known.ToDictionary(k => k.Name, StringComparer.Ordinal);
        var groups = found.GroupBy(f => f.Fault.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal);
        foreach (var (name, faults) in groups)
        {
            rows.TryGetValue(name, out var row);
            var unknown = faults.Where(f => row == null || !row.Sizes.Contains(f.Size) || f.Fault.Short > row.Worst + tolerance).ToArray();
            foreach (var worst in unknown.GroupBy(f => f.Size, StringComparer.Ordinal).Select(g => g.MaxBy(f => f.Fault.Short)))
                problems.Add(string.Create(CultureInfo.InvariantCulture, $"{name}, {worst.Fault.Short:0.##} dp, at {worst.Where}: {worst.Fault.Detail}"));
            if (unknown.Length > 0)
            {
                var sizes = LayoutRules.Sizes.Select(s => s.ToString()).Where(s => faults.Any(f => f.Size == s)).ToArray();
                problems.Add(string.Create(CultureInfo.InvariantCulture,
                    $"    as a row: | {row?.Item ?? "L?-?"} | {faults[0].Fault.Rule} | {name[(faults[0].Fault.Rule.Length + 2)..]} | {faults.Max(f => f.Fault.Short):0.0} | {(sizes.Length == LayoutRules.Sizes.Length ? EverySize : string.Join(", ", sizes))} |"));
            }
        }
        if (!complete) return problems.ToImmutable();
        foreach (var row in rows.Values)
        {
            if (!groups.TryGetValue(row.Name, out var faults)) { problems.Add($"{row.Item} ({row.Name}) is no longer found: take its row out of layout-rules.md."); continue; }
            if (!exact) continue;
            var gone = row.Sizes.Where(s => !faults.Any(f => f.Size == s)).ToArray();
            if (gone.Length > 0) problems.Add($"{row.Item} ({row.Name}) is no longer found at {string.Join(", ", gone)}: take the sizes out of its row.");
            double worst = faults.Max(f => f.Fault.Short);
            if (worst < row.Worst - tolerance) problems.Add(string.Create(CultureInfo.InvariantCulture, $"{row.Item} ({row.Name}) is down to {worst:0.0} dp: put that in its row."));
        }
        return problems.ToImmutable();
    }
}
