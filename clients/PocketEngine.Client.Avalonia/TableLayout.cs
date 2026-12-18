using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using Avalonia.Platform;

namespace PocketEngine.Client.Avalonia;

/// <summary>A zone's place on one player's half: centre (fractions of stage width and height) and size (fractions of stage width).</summary>
public sealed record ZoneRect(double X, double Y, double W, double H)
{
    /// <summary>How the zone draws its content, where it has more than one way (the Energy Zone: "grid" or "strip").</summary>
    public string? Style { get; init; }
    /// <summary>"bottom" pins the zone's bottom edge at <see cref="Y"/> instead of centring it there, so a zone can sit flush on the stage edge
    /// at every aspect ratio (the HUD bars). The opponent's copy, turned about the centre, is pinned by its top edge. "centre" puts the zone's
    /// top edge <see cref="Y"/> below the stage's middle line, measured in fractions of the stage width like a size, so two mirrored zones (the
    /// Active Spots) keep the same gap, twice <see cref="Y"/> of the width, at every aspect ratio.</summary>
    public string? Anchor { get; init; }

    /// <summary>
    /// Where the zone sits on a stage of <paramref name="aspect"/> (width / height), in fractions of the stage: x and width of its width,
    /// y and height of its height. The opponent's half is the player's turned about the centre.
    /// </summary>
    public (double X, double Y, double W, double H) Place(double aspect, bool opponent)
    {
        double height = H * aspect;
        double top = Anchor switch { "bottom" => Y - height, "centre" => 0.5 + Y * aspect, _ => Y - height / 2 };
        double left = X - W / 2;
        return opponent ? (1 - left - W, 1 - top - height, W, height) : (left, top, W, height);
    }
}

/// <summary>Bench geometry: rows of up to <see cref="Columns"/> slots, widened to more columns when the rows run out.</summary>
public sealed record BenchGeometry(double X, double Y, int Columns, double ColumnStep, double Span, double Gap, double W, double H, int Rows, double RowStep);

/// <summary>One form factor's table: the stage aspect ratios it covers and where every zone sits.</summary>
public sealed class TableForm
{
    private readonly ImmutableDictionary<string, ZoneRect> _zones, _crowdedZones;
    public string Name { get; }
    public double MinAspect { get; }
    public double MaxAspect { get; }
    public BenchGeometry Bench { get; }
    public BenchGeometry CrowdedBench { get; }
    internal TableForm(string name, double minAspect, double maxAspect, ImmutableDictionary<string, ZoneRect> zones, BenchGeometry bench,
        ImmutableDictionary<string, ZoneRect> crowdedZones, BenchGeometry crowdedBench)
    {
        Name = name; MinAspect = minAspect; MaxAspect = maxAspect;
        _zones = zones; Bench = bench; _crowdedZones = crowdedZones; CrowdedBench = crowdedBench;
    }

    /// <summary>A Bench of this many slots needs more than one row.</summary>
    public bool IsCrowded(int benchCapacity) => benchCapacity > Bench.Columns * Bench.Rows;

    public ZoneRect Zone(string id, bool crowded) =>
        crowded && _crowdedZones.TryGetValue(id, out var zone) ? zone
        : _zones.TryGetValue(id, out zone) ? zone : throw new KeyNotFoundException("Table layout has no zone '" + id + "' in form '" + Name + "'.");

    /// <summary>Where the menu button goes: beside the Bench when the form has that zone and a Bench of this many slots leaves it free.</summary>
    public ZoneRect MenuZone(int benchCapacity)
    {
        bool crowded = IsCrowded(benchCapacity);
        if (!_zones.ContainsKey("menuBeside")) return Zone("menu", crowded);
        var beside = Zone("menuBeside", crowded);
        return BenchSlots(benchCapacity).All(slot => slot.X - slot.W / 2 >= beside.X + beside.W / 2) ? beside : Zone("menu", crowded);
    }

    /// <summary>Slot rects for a Bench of <paramref name="capacity"/> slots, in slot order.</summary>
    public ImmutableArray<ZoneRect> BenchSlots(int capacity)
    {
        if (capacity <= 0) return [];
        var bench = IsCrowded(capacity) ? CrowdedBench : Bench;
        int columns = Math.Min(capacity, Math.Max(bench.Columns, (capacity + bench.Rows - 1) / bench.Rows));
        int rows = (capacity + columns - 1) / columns;
        double step = Math.Min(bench.ColumnStep, bench.Span / columns);
        double width = Math.Min(bench.W, step - bench.Gap);
        var slots = ImmutableArray.CreateBuilder<ZoneRect>(capacity);
        for (int i = 0; i < capacity; i++)
        {
            // A part-filled last row is centred under the full rows.
            int inRow = Math.Min(columns, capacity - i / columns * columns);
            slots.Add(new(bench.X + (i % columns - (inRow - 1) / 2d) * step, bench.Y + (i / columns) * bench.RowStep,
                width, rows == 1 ? Math.Min(bench.H, width * bench.H / bench.W) : bench.H));
        }
        return slots.MoveToImmutable();
    }
}

/// <summary>
/// The table's geometry, read from Assets/Layout/table.json. Code places nothing at fixed coordinates: every zone, and the Bench
/// slots the ruleset asks for, come from this data, identically on every host.
/// </summary>
public sealed class TableLayout
{
    private static readonly Lazy<TableLayout> Packaged = new(() =>
    {
        using var input = AssetLoader.Open(new Uri(SceneResources.ResourceRoot + "Layout/table.json"));
        using var reader = new StreamReader(input);
        return Parse(reader.ReadToEnd());
    });
    /// <summary>The packaged layout.</summary>
    public static TableLayout Default => Packaged.Value;
    public ImmutableArray<TableForm> Forms { get; }
    /// <summary>How both hands fan out.</summary>
    public HandStyle Hand { get; }
    /// <summary>The round menu button's diameter, as a fraction of the stage's width.</summary>
    public double MenuSize { get; }
    private TableLayout(ImmutableArray<TableForm> forms, HandStyle hand, double menuSize) { Forms = forms; Hand = hand; MenuSize = menuSize; }

    /// <summary>The form whose aspect range holds <paramref name="aspect"/>, or the one nearest to it.</summary>
    public TableForm FormFor(double aspect)
    {
        if (!double.IsFinite(aspect) || aspect <= 0) return Forms[0];
        return Forms.FirstOrDefault(f => aspect >= f.MinAspect && aspect <= f.MaxAspect)
            ?? Forms.MinBy(f => aspect < f.MinAspect ? f.MinAspect / aspect : aspect / f.MaxAspect)!;
    }

    public static TableLayout Parse(string json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
        var root = document.RootElement;
        if (root.GetProperty("version").GetInt32() != 1) throw new InvalidDataException("Unsupported table layout version.");
        var forms = ImmutableArray.CreateBuilder<TableForm>();
        foreach (var form in root.GetProperty("forms").EnumerateArray())
        {
            string name = form.GetProperty("name").GetString() ?? throw new InvalidDataException("A table form needs a name.");
            double min = form.GetProperty("minAspect").GetDouble(), max = form.GetProperty("maxAspect").GetDouble();
            if (!(min > 0 && max >= min)) throw new InvalidDataException("Table form '" + name + "' has an invalid aspect range.");
            var zones = Zones(form.GetProperty("zones"), name);
            foreach (string required in RequiredZones)
                if (!zones.ContainsKey(required)) throw new InvalidDataException("Table form '" + name + "' has no '" + required + "' zone.");
            var bench = Bench(form.GetProperty("bench"), null, name);
            var crowdedZones = ImmutableDictionary<string, ZoneRect>.Empty;
            var crowdedBench = bench;
            if (form.TryGetProperty("crowded", out var crowded))
            {
                if (crowded.TryGetProperty("zones", out var overrides)) crowdedZones = Zones(overrides, name);
                if (crowded.TryGetProperty("bench", out var benchOverride)) crowdedBench = Bench(benchOverride, bench, name);
            }
            forms.Add(new(name, min, max, zones, bench, crowdedZones, crowdedBench));
        }
        if (forms.Count == 0) throw new InvalidDataException("Table layout has no forms.");
        double menuSize = root.TryGetProperty("menuSize", out var size) ? size.GetDouble() : 0.134;
        if (!(menuSize is > 0 and <= 1)) throw new InvalidDataException("Table layout has an invalid menuSize.");
        return new(forms.ToImmutable(), root.TryGetProperty("hand", out var hand) ? ParseHand(hand) : HandStyle.Default, menuSize);
    }

    /// <summary>Zones every form must place.</summary>
    public static ImmutableArray<string> RequiredZones { get; } = ["active", "deck", "discard", "energy", "hud", "effects", "stadium", "endTurn", "menu", "opponentHand"];

    private static ImmutableDictionary<string, ZoneRect> Zones(JsonElement element, string form)
    {
        var zones = ImmutableDictionary.CreateBuilder<string, ZoneRect>(StringComparer.Ordinal);
        foreach (var zone in element.EnumerateObject())
        {
            var value = zone.Value;
            var rect = new ZoneRect(value.GetProperty("x").GetDouble(), value.GetProperty("y").GetDouble(), value.GetProperty("w").GetDouble(), value.GetProperty("h").GetDouble())
            { Style = value.TryGetProperty("style", out var style) ? style.GetString() : null,
                Anchor = value.TryGetProperty("anchor", out var anchor) ? anchor.GetString() : null };
            if (rect.Anchor is not (null or "bottom" or "centre")) throw new InvalidDataException("Zone '" + zone.Name + "' in form '" + form + "' has an unknown anchor.");
            if (!(rect.W > 0 && rect.H > 0)) throw new InvalidDataException(string.Create(CultureInfo.InvariantCulture, $"Zone '{zone.Name}' in form '{form}' has no size."));
            zones[zone.Name] = rect;
        }
        return zones.ToImmutable();
    }

    private static BenchGeometry Bench(JsonElement element, BenchGeometry? basis, string form)
    {
        double Number(string name, double? fallback) => element.TryGetProperty(name, out var value) ? value.GetDouble()
            : fallback ?? throw new InvalidDataException("Bench in form '" + form + "' needs '" + name + "'.");
        int Count(string name, int? fallback) => element.TryGetProperty(name, out var value) ? value.GetInt32()
            : fallback ?? throw new InvalidDataException("Bench in form '" + form + "' needs '" + name + "'.");
        var bench = new BenchGeometry(Number("x", basis?.X), Number("y", basis?.Y), Count("columns", basis?.Columns), Number("columnStep", basis?.ColumnStep),
            Number("span", basis?.Span), Number("gap", basis?.Gap), Number("w", basis?.W), Number("h", basis?.H), Count("rows", basis?.Rows), Number("rowStep", basis?.RowStep));
        if (bench.Columns < 1 || bench.Rows < 1 || !(bench.W > 0 && bench.H > 0 && bench.ColumnStep > bench.Gap && bench.Span > 0))
            throw new InvalidDataException("Bench in form '" + form + "' has invalid geometry.");
        return bench;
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
