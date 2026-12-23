using System.Collections.Immutable;
using System.Globalization;

namespace PocketEngine.Client.Core;

/// <summary>What a <see cref="Placement"/> is.</summary>
public enum PlacementKind
{
    /// <summary>A zone or slot of the stage, with the card in it when there is one.</summary>
    Zone,
    /// <summary>A card in the player's hand: its rectangle before it is turned by <see cref="Placement.Angle"/> about its bottom middle.</summary>
    HandCard,
    /// <summary>A card back in the opponent's hand: its rectangle before it is turned about its top middle.</summary>
    CardBack,
    /// <summary>A part of the table around the stage: the hand's row, the player's HUD bar, a docked side panel or its edge tab.</summary>
    Surround,
    /// <summary>The most room an overlay surface may take; one sized by its content may be smaller.</summary>
    Overlay,
}

/// <summary>One rectangle of the table, in dp of the window.</summary>
/// <param name="Id">Its stable name: a slot or zone ("Player 1:active", "end-turn"), "hand:" and a card's instance id, or one of <see cref="GeometryIds"/>.</param>
public sealed record Placement(string Id, PlacementKind Kind, InputRect Bounds)
{
    /// <summary>On the opponent's half, whose layout is the player's turned about the stage's centre.</summary>
    public bool Opponent { get; init; }
    /// <summary>The instance id of the card drawn here, if one is.</summary>
    public string? CardId { get; init; }
    /// <summary>Degrees the card is turned.</summary>
    public double Angle { get; init; }
    /// <summary>What the placement is followed by from one snapshot to the next: its card, wherever that moves, or otherwise its name.</summary>
    public string Key => CardId == null ? Id : "card:" + CardId;

    /// <summary>
    /// Whether this is not the same placement as <paramref name="other"/>: another name, kind, half or card, or a rectangle or angle more than
    /// <paramref name="tolerance"/> dp or degrees away.
    /// </summary>
    public bool DiffersFrom(Placement other, double tolerance) => Id != other.Id || Kind != other.Kind || Opponent != other.Opponent || CardId != other.CardId
        || Math.Abs(Bounds.X - other.Bounds.X) > tolerance || Math.Abs(Bounds.Y - other.Bounds.Y) > tolerance
        || Math.Abs(Bounds.Width - other.Bounds.Width) > tolerance || Math.Abs(Bounds.Height - other.Bounds.Height) > tolerance || Math.Abs(Angle - other.Angle) > tolerance;
}

/// <summary>The names of the placements that do not depend on the match.</summary>
public static class GeometryIds
{
    public const string Hand = "hand", PlayerHud = "player-hud";
    public const string BattleLogTab = "battle-log-tab", MatchStatusTab = "match-status-tab", BattleLogDock = "battle-log-dock", MatchStatusDock = "match-status-dock";
    public static string HandCard(string instanceId) => "hand:" + instanceId;
    public static string OpponentBack(int index) => "opponent-hand:" + index.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Something the stage shows and the zone of the layout data it sits in.</summary>
/// <param name="Zone">A zone's name in table.json, <see cref="Bench"/> for a Bench slot, or <see cref="Menu"/> for the menu button.</param>
/// <param name="BenchIndex">Which Bench slot, from 0.</param>
/// <param name="CardId">The instance id of the card in it, if one is.</param>
public sealed record StageItem(string Id, string Zone, bool Opponent = false, int BenchIndex = 0, string? CardId = null)
{
    /// <summary>The Bench, whose slots are generated from the ruleset's Bench size.</summary>
    public const string Bench = "bench";
    /// <summary>The menu button, beside the Bench or in the corner below it (<see cref="TableForm.MenuZone"/>).</summary>
    public const string Menu = "menu";
    /// <summary>A discard pile, which opens with a tap: its place is the area that takes the tap, a fingertip across or more where the Bench leaves room.</summary>
    public const string Discard = "discard";
    /// <summary>The opponent's hand, which is filled with card backs.</summary>
    public const string OpponentHand = "opponentHand";
}

/// <summary>Everything the table's geometry depends on: the window, and what there is to place.</summary>
/// <param name="Width">The table's width in dp.</param>
/// <param name="Height">The table's height in dp.</param>
public sealed record TableGeometryInput(double Width, double Height)
{
    /// <summary>Physical pixels per dp. Sizes that decide where something else starts are rounded to whole pixels, as the scene draws them.</summary>
    public double RenderScale { get; init; } = 1;
    /// <summary>The ruleset's Bench size.</summary>
    public int BenchCapacity { get; init; }
    /// <summary>What the stage shows, in drawing order.</summary>
    public ImmutableArray<StageItem> Stage { get; init; } = [];
    /// <summary>The instance ids of the player's hand, left to right.</summary>
    public ImmutableArray<string> Hand { get; init; } = [];
    /// <summary>The ruleset's hand limit, which sets how far cards overlap.</summary>
    public int HandLimit { get; init; } = HandStyle.Default.FallbackLimit;
    /// <summary>Every hand card shows whole (after the first touch hold).</summary>
    public bool HandExpanded { get; init; }
    /// <summary>The height of the "Hand N" pill over an expanded hand, 0 while it is hidden. It is text, so its height follows the text size
    /// and only the scene can measure it.</summary>
    public double HandPillHeight { get; init; }
    /// <summary>How many card backs the opponent's hand draws.</summary>
    public int OpponentHand { get; init; }
    /// <summary>A hand card's height as a multiple of its width.</summary>
    public double HandCardAspect { get; init; } = 1.4;
    /// <summary>A card back's height as a multiple of its width.</summary>
    public double CardBackAspect { get; init; } = 1.4;
}

/// <summary>A placement that is not the same in two snapshots; null on the side that does not have it.</summary>
public sealed record PlacementChange(string Key, Placement? Before, Placement? After);

/// <summary>
/// Where everything on the table is for one window and one state of the match (Milestone 5 L1): the zones, Bench slots, hand cards, menu, side
/// panels and overlay surfaces. The scene draws from it and works out no place of its own. It holds no UI types, so it is tested without a
/// window, and two snapshots can be compared (<see cref="Compare"/>), following each card by its instance id.
/// </summary>
public sealed class TableGeometry
{
    /// <summary>From this width a landscape window docks the side panels beside the stage; anywhere else they open from the edge tabs.</summary>
    public const double WideWidth = 900;
    /// <summary>The width one docked side panel takes from the stage.</summary>
    public const double DockWidth = 220;
    /// <summary>The room a docked side panel leaves inside its column.</summary>
    public const double DockMargin = 8, DockTopMargin = 4;
    /// <summary>The square an edge tab takes taps over on a phone, and how wide the tab drawn at its outer side is.</summary>
    public const double TabTap = 48, TabWidth = 28;
    /// <summary>The stage width plates, tabs and board text are sized for; on a wider stage they grow with it, up to <see cref="MaxPlateGrowth"/> times.</summary>
    public const double PhoneWidth = 360, MaxPlateGrowth = 1.5;

    private readonly int _benchCapacity;
    private readonly double _aspect;
    private readonly ImmutableArray<StageRect> _bench;
    private readonly ImmutableDictionary<string, Placement> _byId;

    /// <summary>The layout form the window gets.</summary>
    public TableForm Form { get; }
    /// <summary>The room above the hand's row and between the docks, which the stage is centred in.</summary>
    public InputRect StageArea { get; }
    /// <summary>The stage: the table's portrait shape, fitted into <see cref="StageArea"/>.</summary>
    public InputRect Stage { get; }
    /// <summary>How much larger than on a phone the plates, the edge tabs and the text on the board are: 1 to <see cref="MaxPlateGrowth"/>.</summary>
    public double PlateGrowth { get; }
    /// <summary>What each docked side panel takes from the sides, 0 when they are not docked.</summary>
    public double Dock { get; }
    /// <summary>The height the hand takes from the stage at the bottom of the window.</summary>
    public double HandRow { get; }
    /// <summary>How far the hand reaches up over the stage's bottom edge.</summary>
    public double HandLap { get; }
    /// <summary>The hand's fan: its cards with the room around them. It is wider than the window when a hand past the limit pans.</summary>
    public InputRect HandFan { get; }
    /// <summary>The size of one hand card and the distance between neighbours.</summary>
    public double HandCardWidth { get; }
    public double HandCardHeight { get; }
    public double HandStep { get; }
    /// <summary>The opponent's hand zone as it is drawn, on whole pixels; empty when the stage does not show that hand.</summary>
    public InputRect OpponentHand { get; }
    /// <summary>Every placement, the stage's first and in drawing order.</summary>
    public ImmutableArray<Placement> Placements { get; }

    private TableGeometry(TableLayout layout, TableGeometryInput input)
    {
        var pixels = new PixelGrid(input.RenderScale);
        double windowWidth = pixels.Up(input.Width), windowHeight = pixels.Up(input.Height);
        double window = windowWidth / Math.Max(1, windowHeight);
        Form = layout.FormFor(window);
        var style = layout.HandFor(window);
        var placements = ImmutableArray.CreateBuilder<Placement>();

        Dock = DockFor(windowWidth, windowHeight);
        double middle = Math.Max(0, windowWidth - 2 * Dock);

        // The hand, which decides how much height is left for the stage. It is laid out against the stage column's width, capped by the
        // window's height so that a wide window gets a phone-sized hand.
        double reference = Math.Min(middle, windowHeight * style.MaxSpanPerHeight), span = reference * style.Span;
        double collapsed = style.FitWidth(reference * style.CardWidth, span, input.HandLimit);
        HandCardWidth = input.HandExpanded ? style.FitWidth(reference * style.ExpandedWidth, span, input.HandLimit) : collapsed;
        HandCardHeight = HandCardWidth * input.HandCardAspect;
        // An outer card leans out past its own rectangle: the fan keeps that much room to the sides.
        double lean = style.Lean(input.Hand.Length, HandCardWidth, HandCardHeight);
        HandStep = style.StepFor(input.Hand.Length, HandCardWidth, Math.Min(span, middle - 2 * (lean + 1)));
        HandLap = collapsed * input.HandCardAspect * style.Lap;
        double headroom = HandCardHeight * style.Raise + HandStyle.RingPad;
        double shown = HandCardHeight * (input.HandExpanded ? 1 + style.Arc : style.Peek);
        double cards = input.Hand.IsEmpty ? 0 : HandCardWidth + (input.Hand.Length - 1) * HandStep;
        double fanWidth = pixels.Up(cards + 2 * HandStyle.RingPad), fanHeight = pixels.Up(headroom + shown);
        HandRow = Math.Clamp(input.HandPillHeight + fanHeight - pixels.Round(HandLap), 0, windowHeight);
        double handTop = pixels.Round(windowHeight - HandRow - HandLap);
        HandFan = new(Dock + pixels.Round(Math.Max(0, middle - fanWidth) / 2), handTop + input.HandPillHeight, fanWidth, fanHeight);

        // The stage: as wide as the window or, in one squarer than the layout goes, as wide as the squarest it covers; and as high as the hand leaves.
        StageArea = new(Dock, 0, pixels.Up(middle), pixels.Up(windowHeight - HandRow));
        double room = Math.Min(StageArea.Width, windowHeight * layout.MaxAspect);
        _aspect = Math.Clamp(room / Math.Max(1, StageArea.Height), Form.MinStage, Form.MaxStage);
        double width = Math.Min(room, StageArea.Height * _aspect), height = width / _aspect;
        Stage = new(StageArea.X + (StageArea.Width - width) / 2, StageArea.Y + (StageArea.Height - height) / 2, width, height);
        PlateGrowth = Math.Clamp(width / PhoneWidth, 1, MaxPlateGrowth);
        _benchCapacity = input.BenchCapacity;
        _bench = Form.BenchSlots(_benchCapacity, _aspect);

        foreach (var item in input.Stage) placements.Add(Place(item));
        if (input.Stage.FirstOrDefault(i => i.Zone == StageItem.OpponentHand) is { } backs)
        {
            var zone = Place(backs).Bounds;
            OpponentHand = new(pixels.Round(zone.X), pixels.Round(zone.Y), pixels.Up(zone.Width), pixels.Up(zone.Height));
            AddBacks(placements, style, OpponentHand, input);
        }

        placements.Add(new(GeometryIds.Hand, PlacementKind.Surround, new(Dock, handTop, middle, windowHeight - handTop)));
        double left = Math.Max(HandStyle.RingPad, (fanWidth - cards) / 2);
        for (int i = 0; i < input.Hand.Length; i++)
        {
            var (angle, drop) = style.Pose(i, input.Hand.Length);
            placements.Add(new(GeometryIds.HandCard(input.Hand[i]), PlacementKind.HandCard,
                new(HandFan.X + left + i * HandStep, HandFan.Y + headroom + drop * HandCardHeight, HandCardWidth, HandCardHeight)) { CardId = input.Hand[i], Angle = angle });
        }

        // The player's HUD bar has its zone's width and height, but lies over the hand at the bottom of the window.
        var hud = OnStage(Form.Zone("hud", _benchCapacity, _aspect));
        placements.Add(new(GeometryIds.PlayerHud, PlacementKind.Surround, hud with { Y = windowHeight - hud.Height }));

        if (Dock > 0)
        {
            var dock = new InputRect(DockMargin, DockTopMargin, Dock - 2 * DockMargin, Math.Max(0, StageArea.Height - DockTopMargin - DockMargin));
            placements.Add(new(GeometryIds.BattleLogDock, PlacementKind.Surround, dock));
            placements.Add(new(GeometryIds.MatchStatusDock, PlacementKind.Surround, dock with { X = Dock + middle + DockMargin }));
        }
        else
        {
            double size = TabTap * PlateGrowth;
            var tab = new InputRect(StageArea.X, StageArea.Y + (StageArea.Height - size) / 2, size, size);
            placements.Add(new(GeometryIds.BattleLogTab, PlacementKind.Surround, tab));
            placements.Add(new(GeometryIds.MatchStatusTab, PlacementKind.Surround, tab with { X = StageArea.Right - size }));
        }

        foreach (var surface in OverlaySurface.All) placements.Add(new(surface.Id, PlacementKind.Overlay, surface.Within(windowWidth, windowHeight)));

        Placements = placements.ToImmutable();
        var byId = ImmutableDictionary.CreateBuilder<string, Placement>(StringComparer.Ordinal);
        foreach (var placement in Placements) byId.TryAdd(placement.Id, placement);
        _byId = byId.ToImmutable();
    }

    /// <summary>The table's geometry for <paramref name="input"/>. The same input gives the same geometry on every host.</summary>
    public static TableGeometry Create(TableLayout layout, TableGeometryInput input)
    {
        if (!(double.IsFinite(input.Width) && double.IsFinite(input.Height) && double.IsFinite(input.RenderScale) && input.Width >= 0 && input.Height >= 0 && input.RenderScale > 0))
            throw new ArgumentOutOfRangeException(nameof(input), "The table needs a finite size and a finite, positive render scale.");
        return new(layout, input);
    }

    /// <summary>The width a docked side panel takes on each side of a window this size: 0 when the panels are drawers, as in every portrait window.</summary>
    public static double DockFor(double width, double height) => width >= WideWidth && width > height ? DockWidth : 0;

    /// <summary>The placement with this name, or null.</summary>
    public Placement? Find(string id) => _byId.GetValueOrDefault(id);

    /// <summary>Where the card with this instance id is, on the stage or in the hand, or null.</summary>
    public Placement? Card(string instanceId) => Placements.FirstOrDefault(p => p.CardId == instanceId);

    /// <summary>Where <paramref name="item"/> sits on this stage, whether or not it is one of the snapshot's own.</summary>
    public Placement Place(StageItem item)
    {
        var zone = item.Zone switch
        {
            StageItem.Bench => _bench[item.BenchIndex],
            StageItem.Menu => Form.MenuZone(_benchCapacity, _aspect),
            _ => Form.Zone(item.Zone, _benchCapacity, _aspect),
        };
        var bounds = OnStage(zone, item.Opponent);
        return new(item.Id, PlacementKind.Zone, item.Zone == StageItem.Discard ? TapArea(bounds, item.Opponent) : bounds) { Opponent = item.Opponent, CardId = item.CardId };
    }

    /// <summary>The discard pile's plate, which is drawn at its outer edge inside the area that takes its tap (<see cref="Place"/>).</summary>
    public InputRect DiscardPlate(bool opponent) => OnStage(Form.Zone(StageItem.Discard, _benchCapacity, _aspect), opponent);

    /// <summary>
    /// At least a fingertip across: the plate's room grown towards the middle of the table, where it is free. A Bench larger than any released ruleset's may
    /// reach into it; the slot then keeps its place. The opponent's is the player's turned.
    /// </summary>
    private InputRect TapArea(InputRect plate, bool opponent)
    {
        double width = Math.Max(plate.Width, TabTap), height = Math.Max(plate.Height, TabTap);
        double left = opponent ? plate.X : plate.Right - width, top = opponent ? plate.Bottom - height : plate.Y, right = left + width;
        foreach (var slot in _bench.Select(s => OnStage(s, opponent)).Where(s => s.X < right && s.Right > left && s.Y < top + height && s.Bottom > top))
            if (opponent) right = Math.Max(plate.Right, slot.X); else left = Math.Min(plate.X, slot.Right);
        return new(left, top, right - left, height);
    }

    /// <summary>A zone in window coordinates; a plate no larger than <see cref="MaxPlateGrowth"/> times its size on a phone.</summary>
    private InputRect OnStage(StageRect zone, bool opponent = false)
    {
        zone = zone.Held(MaxPlateGrowth * PhoneWidth / Math.Max(1, Stage.Width));
        if (opponent) zone = zone.Turned();
        return new(Stage.X + Stage.Width * zone.X, Stage.Y + Stage.Height / 2 + Stage.Width * zone.Y, Stage.Width * zone.W, Stage.Width * zone.H);
    }

    /// <summary>
    /// The opponent's hand: backs hanging from the zone's bottom edge up, so that only their lower part shows. The overlap follows the same rule
    /// as the player's hand, but past the limit the backs squeeze closer rather than spill over other zones.
    /// </summary>
    private static void AddBacks(ImmutableArray<Placement>.Builder placements, HandStyle style, InputRect zone, TableGeometryInput input)
    {
        int count = input.OpponentHand;
        double width = style.FitWidth(zone.Height / style.BackPeek / input.CardBackAspect, zone.Width, input.HandLimit), height = width * input.CardBackAspect;
        double step = style.StepFor(count, width, zone.Width, floor: false);
        double left = (zone.Width - (count == 0 ? 0 : width + (count - 1) * step)) / 2;
        for (int i = 0; i < count; i++)
        {
            var (angle, drop) = style.Pose(i, count);
            // Turned the other way about the top edge, the mirror of the player's fan: the outer backs rise towards the opponent.
            placements.Add(new(GeometryIds.OpponentBack(i), PlacementKind.CardBack,
                new(zone.X + left + i * step, zone.Y + zone.Height - height - drop * height, width, height)) { Opponent = true, Angle = -angle });
        }
    }

    /// <summary>Whether the scene would draw everything in the same place.</summary>
    public bool SameAs(TableGeometry other) => Form == other.Form && StageArea == other.StageArea && Stage == other.Stage && HandFan == other.HandFan && HandRow == other.HandRow
        && HandLap == other.HandLap && _benchCapacity == other._benchCapacity && Placements.SequenceEqual(other.Placements);

    /// <summary>
    /// What differs from <paramref name="before"/> to <paramref name="after"/>, by <see cref="Placement.Key"/>: a card that went from the hand to
    /// the Bench is one change with both places, and something only one snapshot has is a change with one. What counts as a
    /// difference is <see cref="Placement.DiffersFrom"/>. The key decides which placements are paired, so another card in the same slot is never
    /// one change: the old card's key has a change with no after or with its new place, and the new card's key has its own.
    /// </summary>
    public static ImmutableArray<PlacementChange> Compare(TableGeometry before, TableGeometry after, double tolerance = 0.01)
    {
        var old = new Dictionary<string, Placement>(StringComparer.Ordinal);
        foreach (var placement in before.Placements) old.TryAdd(placement.Key, placement);
        var changes = ImmutableArray.CreateBuilder<PlacementChange>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var placement in after.Placements)
        {
            if (!seen.Add(placement.Key)) continue;
            if (!old.TryGetValue(placement.Key, out var was)) changes.Add(new(placement.Key, null, placement));
            else if (was.DiffersFrom(placement, tolerance)) changes.Add(new(placement.Key, was, placement));
        }
        foreach (var (key, placement) in old)
            if (!seen.Contains(key)) changes.Add(new(key, placement, null));
        return changes.ToImmutable();
    }

    /// <summary>Rounds to whole physical pixels exactly as the scene's layout pass does, so what is computed here is what is drawn.</summary>
    private readonly struct PixelGrid(double scale)
    {
        public double Round(double value) => scale == 1 ? Math.Round(value) : Math.Round(value * scale) / scale;
        /// <summary>Rounds a size up, so that content is never cut.</summary>
        public double Up(double value) => scale == 1 ? Math.Ceiling(value) : Math.Ceiling(Math.Round(value, 8, MidpointRounding.ToZero) * scale) / scale;
    }
}
