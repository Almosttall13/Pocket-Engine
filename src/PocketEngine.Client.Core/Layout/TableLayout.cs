using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;

namespace PocketEngine.Client.Core;

/// <summary>What a zone's Y is measured from.</summary>
public enum ZoneAnchor
{
    /// <summary>The stage's middle line, down to the zone's top edge.</summary>
    Middle,
    /// <summary>The stage's top edge, down to the zone's top edge.</summary>
    Top,
    /// <summary>The stage's bottom edge, up to the zone's bottom edge, so a zone can sit flush on it at every shape (the HUD bars).</summary>
    Bottom,
}

/// <summary>Which part of a plate stays where it is when the plate stops growing with the stage.</summary>
public enum ZonePin { Centre, Left, Right }

/// <summary>A zone as table.json has it, on one player's half: its centre across the stage, its distance from its anchor, and its size, all in stage widths.</summary>
public sealed record ZoneRect(double X, double Y, double W, double H)
{
    public ZoneAnchor Anchor { get; init; }
    /// <summary>For a plate, which stops growing at <see cref="TableGeometry.MaxPlateGrowth"/> times its size on a phone: that size, the form's own; null for any other zone.</summary>
    public (double W, double H)? Plate { get; init; }
    public ZonePin Pin { get; init; }

    /// <summary>Where it is on a stage whose bottom edge is <paramref name="half"/> below its middle line.</summary>
    internal StageRect On(double half) => new(X - W / 2, Anchor switch { ZoneAnchor.Top => Y - half, ZoneAnchor.Bottom => half - Y - H, _ => Y }, W, H)
    { Anchor = Anchor, Plate = Plate, Pin = Pin };
}

/// <summary>A zone's place on one player's half, in stage widths: X from the stage's left edge, Y from its middle line down to the zone's top edge.</summary>
public sealed record StageRect(double X, double Y, double W, double H)
{
    public ZoneAnchor Anchor { get; init; }
    public (double W, double H)? Plate { get; init; }
    public ZonePin Pin { get; init; }
    public double Right => X + W;
    public double Bottom => Y + H;

    /// <summary>The same zone on the opponent's half, which is the player's turned about the stage's centre.</summary>
    public StageRect Turned() => this with { X = 1 - X - W, Y = -Y - H };

    /// <summary>A plate no larger than <paramref name="most"/> times its size on a phone: its pinned edge stays, and so does the stage edge it is anchored to.</summary>
    public StageRect Held(double most)
    {
        if (Plate is not { } phone) return this;
        double w = Math.Min(W, phone.W * most), h = Math.Min(H, phone.H * most);
        double x = Pin switch { ZonePin.Left => X, ZonePin.Right => Right - w, _ => X + (W - w) / 2 };
        double y = Anchor switch { ZoneAnchor.Top => Y, ZoneAnchor.Bottom => Bottom - h, _ => Y + (H - h) / 2 };
        return this with { X = x, Y = y, W = w, H = h };
    }

    internal static StageRect Between(StageRect a, StageRect b, double t)
    {
        double At(double from, double to) => from + (to - from) * t;
        return a with { X = At(a.X, b.X), Y = At(a.Y, b.Y), W = At(a.W, b.W), H = At(a.H, b.H) };
    }
}

/// <summary>Bench geometry: rows of up to <see cref="Columns"/> slots, widened to more columns when the rows run out. <see cref="Y"/> is the
/// last row's bottom edge below the stage's middle line; everything is in stage widths.</summary>
public sealed record BenchGeometry(double X, double Y, int Columns, double ColumnStep, double Span, double Gap, double W, double H, int Rows, double RowStep)
{
    /// <summary>The slots of a Bench of <paramref name="capacity"/>, in slot order.</summary>
    internal ImmutableArray<StageRect> Slots(int capacity)
    {
        if (capacity <= 0) return [];
        int columns = Math.Min(capacity, Math.Max(Columns, (capacity + Rows - 1) / Rows)), rows = (capacity + columns - 1) / columns;
        double step = Math.Min(ColumnStep, Span / columns), width = Math.Min(W, step - Gap);
        double height = rows == 1 ? Math.Min(H, width * H / W) : H;
        var slots = ImmutableArray.CreateBuilder<StageRect>(capacity);
        for (int i = 0; i < capacity; i++)
        {
            // A part-filled last row is centred under the full rows.
            int row = i / columns, inRow = Math.Min(columns, capacity - row * columns);
            slots.Add(new(X + (i % columns - (inRow - 1) / 2d) * step - width / 2, Y - (rows - 1 - row) * RowStep - height, width, height));
        }
        return slots.MoveToImmutable();
    }
}

/// <summary>Where a form puts everything on a stage of one shape: the zones and Benches table.json gives for it.</summary>
internal sealed record FormStop(double Aspect, ImmutableDictionary<string, ZoneRect> Zones, BenchGeometry Bench, ImmutableDictionary<string, ZoneRect> CrowdedZones, BenchGeometry CrowdedBench)
{
    /// <summary>From the stage's middle line to its bottom edge, in stage widths.</summary>
    public double Half => 1 / (2 * Aspect);
}

/// <summary>
/// One form of the table: the window shapes it covers and its stops, the stage shapes table.json places the zones for. Between two stops
/// every edge moves in a straight line with the stage's height, so two zones that keep a gap at both stops keep it in between.
/// </summary>
public sealed class TableForm
{
    private readonly ImmutableArray<FormStop> _stops; // widest stage first
    private readonly double? _handWidth, _handExpanded;
    public string Name { get; }
    /// <summary>The window aspects (width / height) the form covers.</summary>
    public double MinAspect { get; }
    public double MaxAspect { get; }
    /// <summary>The shapes a stage of this form can have: the aspects of its tallest and its squarest stop.</summary>
    public double MinStage => _stops[^1].Aspect;
    public double MaxStage => _stops[0].Aspect;
    /// <summary>The stage aspects the data places the zones for, the squarest first.</summary>
    public ImmutableArray<double> StageAspects => [.. _stops.Select(s => s.Aspect)];

    internal TableForm(string name, double minAspect, double maxAspect, ImmutableArray<FormStop> stops, double? handWidth, double? handExpanded)
    {
        Name = name; MinAspect = minAspect; MaxAspect = maxAspect; _stops = stops; _handWidth = handWidth; _handExpanded = handExpanded;
    }

    /// <summary>A Bench of this many slots needs more than one row.</summary>
    public bool IsCrowded(int benchCapacity) => benchCapacity > _stops[0].Bench.Columns * _stops[0].Bench.Rows;

    /// <summary>The zone on a stage of <paramref name="aspect"/> (width / height), for a Bench of this many slots.</summary>
    public StageRect Zone(string id, int benchCapacity, double aspect)
    {
        bool crowded = IsCrowded(benchCapacity);
        return Between(aspect, stop => (crowded ? stop.CrowdedZones : stop.Zones).TryGetValue(id, out var zone) ? zone.On(stop.Half)
            : throw new KeyNotFoundException("Table layout has no zone '" + id + "' in form '" + Name + "'."));
    }

    /// <summary>The slots of a Bench of <paramref name="capacity"/>, in slot order.</summary>
    public ImmutableArray<StageRect> BenchSlots(int capacity, double aspect)
    {
        var (from, to, t) = Around(aspect);
        var (a, b) = (Slots(from, capacity), Slots(to, capacity));
        return [.. a.Select((slot, i) => StageRect.Between(slot, b[i], t))];
    }

    /// <summary>Whether the menu button goes beside the Bench: when the form has that zone and, at every stop, a Bench of this many slots leaves it free.</summary>
    public bool MenuIsBeside(int benchCapacity) => _stops.All(stop => stop.Zones.TryGetValue("menuBeside", out var beside)
        && Slots(stop, benchCapacity).All(slot => slot.X >= beside.X + beside.W / 2));

    /// <summary>Where the menu button goes: beside the Bench, or in the corner below it.</summary>
    public StageRect MenuZone(int benchCapacity, double aspect) => Zone(MenuIsBeside(benchCapacity) ? "menuBeside" : "menu", benchCapacity, aspect);

    /// <summary>The hand in a window of <paramref name="aspect"/>: a form with hand sizes of its own reaches them at its narrowest window.</summary>
    internal HandStyle Hand(HandStyle basis, double aspect)
    {
        if (_handWidth is not { } width || _handExpanded is not { } expanded) return basis;
        double t = Math.Clamp((1 / aspect - 1 / MaxAspect) / (1 / MinAspect - 1 / MaxAspect), 0, 1);
        return basis with { CardWidth = basis.CardWidth + (width - basis.CardWidth) * t, ExpandedWidth = basis.ExpandedWidth + (expanded - basis.ExpandedWidth) * t };
    }

    private ImmutableArray<StageRect> Slots(FormStop stop, int capacity) => (IsCrowded(capacity) ? stop.CrowdedBench : stop.Bench).Slots(capacity);

    private StageRect Between(double aspect, Func<FormStop, StageRect> place)
    {
        var (from, to, t) = Around(aspect);
        return StageRect.Between(place(from), place(to), t);
    }

    /// <summary>The two stops a stage of this shape lies between, and how far it is from the first to the second, by its height.</summary>
    private (FormStop From, FormStop To, double T) Around(double aspect)
    {
        double half = 1 / (2 * Math.Clamp(aspect, MinStage, MaxStage));
        int next = 1;
        while (next < _stops.Length - 1 && _stops[next].Half < half) next++;
        if (_stops.Length == 1) return (_stops[0], _stops[0], 0);
        var (from, to) = (_stops[next - 1], _stops[next]);
        return (from, to, (half - from.Half) / (to.Half - from.Half));
    }
}

/// <summary>
/// The table's layout data, parsed from table.json (the scene packages it and opens it, PackagedLayout). Code places nothing at fixed
/// coordinates: every zone, and the Bench slots the ruleset asks for, come from this data, identically on every host. What it means for
/// one window is a <see cref="TableGeometry"/>.
/// </summary>
public sealed class TableLayout
{
    public ImmutableArray<TableForm> Forms { get; }
    /// <summary>How both hands fan out. A form may have wider cards (<see cref="HandFor"/>).</summary>
    public HandStyle Hand { get; }
    /// <summary>The round menu button's diameter on a phone, as a fraction of the stage's width.</summary>
    public double MenuSize { get; }
    /// <summary>The squarest window the table is laid out for; in a wider one it keeps this shape, in the middle.</summary>
    public double MaxAspect => Forms.Max(f => f.MaxAspect);
    /// <summary>The narrowest window a form covers, as width over height.</summary>
    public double MinAspect => Forms.Min(f => f.MinAspect);
    private TableLayout(ImmutableArray<TableForm> forms, HandStyle hand, double menuSize) { Forms = forms; Hand = hand; MenuSize = menuSize; }

    /// <summary>The form whose range holds a window of <paramref name="aspect"/> (width / height), or the one nearest to it. Where two meet, the first.</summary>
    public TableForm FormFor(double aspect)
    {
        if (!double.IsFinite(aspect) || aspect <= 0) return Forms[0];
        return Forms.FirstOrDefault(f => aspect >= f.MinAspect && aspect <= f.MaxAspect)
            ?? Forms.MinBy(f => aspect < f.MinAspect ? f.MinAspect / aspect : aspect / f.MaxAspect)!;
    }

    /// <summary>How the hands fan out in a window of <paramref name="aspect"/>.</summary>
    public HandStyle HandFor(double aspect) => double.IsFinite(aspect) && aspect > 0 ? FormFor(aspect).Hand(Hand, aspect) : Hand;

    public static TableLayout Parse(string json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
        var root = document.RootElement;
        if (root.GetProperty("version").GetInt32() != 2) throw new InvalidDataException("Unsupported table layout version.");
        var forms = ImmutableArray.CreateBuilder<TableForm>();
        var read = new Dictionary<string, (FormStop Basis, ImmutableArray<FormStop> Stops)>(StringComparer.Ordinal);
        foreach (var form in root.GetProperty("forms").EnumerateArray())
        {
            string name = form.GetProperty("name").GetString() ?? throw new InvalidDataException("A table form needs a name.");
            double min = form.GetProperty("minAspect").GetDouble(), max = form.GetProperty("maxAspect").GetDouble();
            if (!(min > 0 && max >= min)) throw new InvalidDataException("Table form '" + name + "' has an invalid aspect range.");
            (FormStop Basis, ImmutableArray<FormStop> Stops) extended = (Nothing, []);
            if (form.TryGetProperty("extends", out var other) && !read.TryGetValue(other.GetString() ?? "", out extended))
                throw new InvalidDataException("Table form '" + name + "' extends a form that is not above it.");
            var basis = Stop(form, extended.Basis, name);
            var stops = extended.Stops.ToBuilder();
            foreach (var stop in form.GetProperty("stops").EnumerateArray())
            {
                double aspect = stop.GetProperty("aspect").GetDouble();
                if (!(aspect > 0 && double.IsFinite(aspect))) throw new InvalidDataException("A stop of table form '" + name + "' has an invalid aspect.");
                stops.Add(Stop(stop, basis with { Aspect = aspect }, name));
            }
            var ordered = stops.OrderByDescending(s => s.Aspect).ToImmutableArray();
            if (ordered.IsEmpty || ordered.Select(s => s.Aspect).Distinct().Count() != ordered.Length) throw new InvalidDataException("Table form '" + name + "' needs stops of different aspects.");
            foreach (var stop in ordered)
            {
                foreach (string required in RequiredZones)
                    if (!stop.Zones.ContainsKey(required)) throw new InvalidDataException("Table form '" + name + "' has no '" + required + "' zone.");
                Valid(stop.Bench, name); Valid(stop.CrowdedBench, name);
                // Slots are followed from stop to stop, so a Bench keeps its rows and columns.
                if (stop.Bench.Columns != ordered[0].Bench.Columns || stop.Bench.Rows != ordered[0].Bench.Rows
                    || stop.CrowdedBench.Columns != ordered[0].CrowdedBench.Columns || stop.CrowdedBench.Rows != ordered[0].CrowdedBench.Rows)
                    throw new InvalidDataException("The stops of table form '" + name + "' disagree on the Bench's rows or columns.");
            }
            double? handWidth = null, handExpanded = null;
            if (form.TryGetProperty("hand", out var formHand))
            {
                handWidth = formHand.GetProperty("cardWidth").GetDouble(); handExpanded = formHand.GetProperty("expandedWidth").GetDouble();
                if (!(handWidth > 0 && handExpanded >= handWidth)) throw new InvalidDataException("Table form '" + name + "' has invalid hand sizes.");
            }
            read[name] = (basis, ordered);
            forms.Add(new(name, min, max, ordered, handWidth, handExpanded));
        }
        if (forms.Count == 0) throw new InvalidDataException("Table layout has no forms.");
        double menuSize = root.TryGetProperty("menuSize", out var size) ? size.GetDouble() : 0.1;
        if (!(menuSize is > 0 and <= 1)) throw new InvalidDataException("Table layout has an invalid menuSize.");
        return new(forms.ToImmutable(), root.TryGetProperty("hand", out var hand) ? ParseHand(hand) : HandStyle.Default, menuSize);
    }

    /// <summary>Zones every form must place.</summary>
    public static ImmutableArray<string> RequiredZones { get; } = ["active", "deck", "discard", "energy", "hud", "effects", "stadium", "endTurn", "menu", "opponentHand"];

    private static readonly BenchGeometry NoBench = new(double.NaN, double.NaN, 0, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, 0, double.NaN);
    private static readonly FormStop Nothing = new(1, ImmutableDictionary<string, ZoneRect>.Empty.WithComparers(StringComparer.Ordinal), NoBench,
        ImmutableDictionary<string, ZoneRect>.Empty.WithComparers(StringComparer.Ordinal), NoBench);

    /// <summary>What <paramref name="element"/> (a form or one of its stops) names, over what <paramref name="basis"/> has. The crowded table is the
    /// ordinary one with what the "crowded" blocks name on top.</summary>
    private static FormStop Stop(JsonElement element, FormStop basis, string form)
    {
        JsonElement? Part(JsonElement of, string name) => of.TryGetProperty(name, out var part) ? part : null;
        var (zones, bench) = (Zones(Part(element, "zones"), basis.Zones, form), Bench(Part(element, "bench"), basis.Bench));
        var (crowdedZones, crowdedBench) = (Zones(Part(element, "zones"), basis.CrowdedZones, form), Bench(Part(element, "bench"), basis.CrowdedBench));
        if (Part(element, "crowded") is { } crowded)
        {
            crowdedZones = Zones(Part(crowded, "zones"), crowdedZones, form); crowdedBench = Bench(Part(crowded, "bench"), crowdedBench);
        }
        return new(basis.Aspect, zones, bench, crowdedZones, crowdedBench);
    }

    private static ImmutableDictionary<string, ZoneRect> Zones(JsonElement? element, ImmutableDictionary<string, ZoneRect> basis, string form)
    {
        if (element is not { } zones) return basis;
        var merged = basis.ToBuilder();
        foreach (var zone in zones.EnumerateObject())
        {
            var value = zone.Value;
            merged.TryGetValue(zone.Name, out var was);
            double Number(string name, double? fallback) => value.TryGetProperty(name, out var number) ? number.GetDouble()
                : fallback ?? throw new InvalidDataException("Zone '" + zone.Name + "' in form '" + form + "' needs '" + name + "'.");
            string? Word(string name) => value.TryGetProperty(name, out var word) ? word.GetString() ?? "" : null;
            double w = Number("w", was?.W), h = Number("h", was?.H);
            var rect = new ZoneRect(Number("x", was?.X), Number("y", was?.Y), w, h)
            {
                Anchor = Word("anchor") switch { null => was?.Anchor ?? ZoneAnchor.Middle, "middle" => ZoneAnchor.Middle, "top" => ZoneAnchor.Top, "bottom" => ZoneAnchor.Bottom,
                    _ => throw new InvalidDataException("Zone '" + zone.Name + "' in form '" + form + "' has an unknown anchor.") },
                Plate = value.TryGetProperty("plate", out var plate) ? plate.GetBoolean() ? (w, h) : null : was?.Plate,
                Pin = Word("pin") switch { null => was?.Pin ?? ZonePin.Centre, "centre" => ZonePin.Centre, "left" => ZonePin.Left, "right" => ZonePin.Right,
                    _ => throw new InvalidDataException("Zone '" + zone.Name + "' in form '" + form + "' has an unknown pin.") },
            };
            if (!(rect.W > 0 && rect.H > 0)) throw new InvalidDataException(string.Create(CultureInfo.InvariantCulture, $"Zone '{zone.Name}' in form '{form}' has no size."));
            merged[zone.Name] = rect;
        }
        return merged.ToImmutable();
    }

    private static BenchGeometry Bench(JsonElement? element, BenchGeometry basis)
    {
        if (element is not { } bench) return basis;
        double Number(string name, double fallback) => bench.TryGetProperty(name, out var value) ? value.GetDouble() : fallback;
        int Count(string name, int fallback) => bench.TryGetProperty(name, out var value) ? value.GetInt32() : fallback;
        return new(Number("x", basis.X), Number("y", basis.Y), Count("columns", basis.Columns), Number("columnStep", basis.ColumnStep), Number("span", basis.Span),
            Number("gap", basis.Gap), Number("w", basis.W), Number("h", basis.H), Count("rows", basis.Rows), Number("rowStep", basis.RowStep));
    }

    private static void Valid(BenchGeometry bench, string form)
    {
        if (bench.Columns < 1 || bench.Rows < 1 || !(bench.W > 0 && bench.H > 0 && bench.ColumnStep > bench.Gap && bench.Span > 0)
            || double.IsNaN(bench.X + bench.Y + bench.RowStep))
            throw new InvalidDataException("Bench in form '" + form + "' has incomplete or invalid geometry.");
    }

    private static HandStyle ParseHand(JsonElement element)
    {
        var basis = HandStyle.Default;
        double Number(string name, double fallback) => element.TryGetProperty(name, out var value) ? value.GetDouble() : fallback;
        var hand = new HandStyle(Number("span", basis.Span), Number("cardWidth", basis.CardWidth), Number("expandedWidth", basis.ExpandedWidth),
            Number("step", basis.Step), Number("minStrip", basis.MinStrip),
            element.TryGetProperty("fallbackLimit", out var limit) ? limit.GetInt32() : basis.FallbackLimit, Number("peek", basis.Peek), Number("lap", basis.Lap),
            Number("tilt", basis.Tilt), Number("maxTilt", basis.MaxTilt), Number("arc", basis.Arc), Number("raise", basis.Raise),
            Number("maxSpanPerHeight", basis.MaxSpanPerHeight), Number("backPeek", basis.BackPeek));
        if (!(hand.Span is > 0 and <= 1 && hand.CardWidth > 0 && hand.ExpandedWidth >= hand.CardWidth && hand.Step is > 0 and <= 1
            && hand.MinStrip > 0 && hand.MinStrip <= hand.Step && hand.FallbackLimit >= 1 && hand.Peek is > 0 and <= 1 && hand.Lap >= 0 && hand.Lap < hand.Peek && hand.BackPeek is > 0 and <= 1
            && hand.MaxTilt >= 0 && hand.Arc >= 0 && hand.Raise >= 0 && hand.MaxSpanPerHeight > 0))
            throw new InvalidDataException("Table layout has an invalid hand block.");
        return hand;
    }
}
