using System.Collections.Immutable;
using System.Text.Json;
using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// One placed slot on a card face: a rectangle as fractions of the card, and how its text or icon is drawn. MaxWidth (a fraction of the
/// card) lets a slot widen past its rectangle, away from its alignment edge, when larger text needs the room.
/// </summary>
public sealed record CardSlot(string Name, Rect Rect, string? Role, double Size, double Min, string? Box, string Align, int Lines,
    double? HideAtTextScale, double Icon, double IconMin, int OverlapAbove, bool Cover, double MaxWidth)
{
    /// <summary>
    /// True for match state drawn live over a printed card (the board card's HP, markers, stack and Energy). A printed face
    /// draws only its live slots; the composed face, for cards that are not printed, draws every slot.
    /// </summary>
    public bool Live { get; init; }
}

/// <summary>Sizes for the attack and ability rows of the Full tier, in design units, with their floors in device-independent pixels.</summary>
public sealed record CardRowStyle(double Name, double NameMin, double Text, double TextMin, double Damage, double DamageMin,
    double Cost, double CostMin, double Tag, double TagMin, double Gap, int CostOverlapAbove);

public sealed record CardTierTemplate(string Name, Size Size, double Radius, double Outline, CardRowStyle? Rows,
    ImmutableDictionary<string, ImmutableArray<CardSlot>> Kinds)
{
    /// <summary>The slots for a kind, falling back to the tier's "unknown" kind.</summary>
    public ImmutableArray<CardSlot> For(string kind) => Kinds.TryGetValue(kind, out var slots) ? slots : Kinds["unknown"];
}

public sealed record CardBox(Color Fill, Color Ink, double Radius);
/// <summary>
/// The availability ring the scene draws around a card, in device-independent pixels: its width and glow for an offered card, the
/// stronger width and glow for the selected card and eligible targets, and the corner dot that marks an offer.
/// </summary>
public sealed record CardRing(double Width, double Glow, double StrongWidth, double StrongGlow, double Dot);
public sealed record CardFrame(Color Light, Color Dark, Color Well);
/// <summary>
/// The Active card's action rows (board C1), drawn in place of the enlarged Full card's printed rows (its Pokémon "rows" slot):
/// how tall the enlarged card may be (a fraction of the board's height), and the rows' sizes in device-independent pixels.
/// </summary>
public sealed record CardActionStyle(double Height, double Width, double Gap, double RowHeight, double Radius, double Name, double Text,
    double Damage, double Cost, double Tag, double Left, double Right, double RetreatLeft,
    double RetreatCentre, double Bottom, double UnderArt, double Tool, int CostSlots, double EnergyGap);

/// <summary>
/// Card face templates, read from Assets/Layout/card-templates.json. Every rectangle, font role, text size and floor is data, so a new
/// frame style or a moved slot is a data change. The renderer (<see cref="CardFace"/>) knows slots only by name.
/// </summary>
public sealed record CardTemplates(double ArtAspect, ImmutableDictionary<string, CardTierTemplate> Tiers,
    ImmutableDictionary<string, CardBox> Boxes, ImmutableDictionary<string, Color> Colors, ImmutableDictionary<string, CardFrame> Frames, CardRing Ring,
    CardActionStyle Actions)
{
    public static ImmutableArray<string> TierNames { get; } = ["full", "board", "mini", "back"];
    public static ImmutableArray<string> KindNames { get; } = ["pokemon", "trainer", "unknown"];
    /// <summary>Slot names the renderer draws. A template naming any other slot is refused, so a typo cannot hide a slot silently.</summary>
    public static ImmutableHashSet<string> SlotNames { get; } = ImmutableHashSet.Create(StringComparer.Ordinal,
        "name", "hp", "type", "stage", "evolves", "art", "trait", "rows", "more", "weakness", "retreat", "markers", "bar", "energy", "emblem");
    /// <summary>
    /// Slots that show match state, the only ones that may be marked "live": what the printed card prints (name, stage, type, art,
    /// weakness, retreat, rows) is never drawn over it a second time.
    /// </summary>
    public static ImmutableHashSet<string> LiveSlotNames { get; } = ImmutableHashSet.Create(StringComparer.Ordinal, "hp", "markers", "energy");
    public static ImmutableArray<string> RequiredColors { get; } = ["outline", "damage", "hpInk", "hpOutline", "hpTrack", "hpHigh", "hpMiddle", "hpLow", "ability", "abilityTag", "abilityTagInk", "rowLine", "marker", "markerLine", "backEmblem", "ring", "ringGlow", "retreatPlate", "retreatPlateMiddle",
        "stadiumPlate", "stadiumPlateMiddle", "actionUnavailable", "actionRowInk"];
    public static ImmutableArray<string> RequiredFrames { get; } = ["trainer:item", "trainer:supporter", "trainer:tool", "trainer:stadium", "neutral"];

    private static readonly Lazy<CardTemplates> Packaged = new(() =>
    {
        using var input = AssetLoader.Open(new Uri(SceneResources.ResourceRoot + "Layout/card-templates.json"));
        using var reader = new StreamReader(input);
        return Parse(reader.ReadToEnd());
    });
    public static CardTemplates Default => Packaged.Value;

    public CardTierTemplate Tier(string name) => Tiers.TryGetValue(name, out var tier) ? tier
        : throw new KeyNotFoundException("card-templates.json has no tier '" + name + "'.");
    public Color Color(string role) => Colors.TryGetValue(role, out var color) ? color
        : throw new KeyNotFoundException("card-templates.json has no colour '" + role + "'.");
    public CardBox Box(string name) => Boxes.TryGetValue(name, out var box) ? box
        : throw new KeyNotFoundException("card-templates.json has no box '" + name + "'.");

    public static CardTemplates Parse(string json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
        var root = document.RootElement;
        static Color ParseColor(JsonElement value, string where)
        {
            string text = value.GetString() ?? "";
            return global::Avalonia.Media.Color.TryParse(text, out var color) ? color
                : throw new InvalidDataException("card-templates.json: " + where + " is not a colour: " + text);
        }
        double artAspect = root.GetProperty("artAspect").GetDouble();
        if (artAspect <= 0) throw new InvalidDataException("card-templates.json: artAspect must be positive.");

        var boxes = ImmutableDictionary.CreateBuilder<string, CardBox>(StringComparer.Ordinal);
        foreach (var box in root.GetProperty("boxes").EnumerateObject())
            boxes[box.Name] = new(ParseColor(box.Value.GetProperty("fill"), "boxes." + box.Name + ".fill"),
                ParseColor(box.Value.GetProperty("ink"), "boxes." + box.Name + ".ink"), box.Value.GetProperty("radius").GetDouble());
        var colors = ImmutableDictionary.CreateBuilder<string, Color>(StringComparer.Ordinal);
        foreach (var color in root.GetProperty("colors").EnumerateObject())
            if (!color.Name.StartsWith('_')) colors[color.Name] = ParseColor(color.Value, "colors." + color.Name);
        var frames = ImmutableDictionary.CreateBuilder<string, CardFrame>(StringComparer.Ordinal);
        foreach (var frame in root.GetProperty("frames").EnumerateObject())
            frames[frame.Name] = new(ParseColor(frame.Value.GetProperty("light"), "frames." + frame.Name + ".light"),
                ParseColor(frame.Value.GetProperty("dark"), "frames." + frame.Name + ".dark"), ParseColor(frame.Value.GetProperty("well"), "frames." + frame.Name + ".well"));

        var tiers = ImmutableDictionary.CreateBuilder<string, CardTierTemplate>(StringComparer.Ordinal);
        foreach (var tier in root.GetProperty("tiers").EnumerateObject())
        {
            var value = tier.Value;
            var size = value.GetProperty("size");
            var designSize = new Size(size[0].GetDouble(), size[1].GetDouble());
            if (designSize.Width <= 0 || designSize.Height <= 0) throw new InvalidDataException("card-templates.json: tier '" + tier.Name + "' needs a positive size.");
            CardRowStyle? rows = null;
            if (value.TryGetProperty("rows", out var r))
            {
                double D(string name) => r.GetProperty(name).GetDouble();
                rows = new(D("name"), D("nameMin"), D("text"), D("textMin"), D("damage"), D("damageMin"), D("cost"), D("costMin"), D("tag"), D("tagMin"), D("gap"),
                    r.GetProperty("costOverlapAbove").GetInt32());
            }
            var kinds = ImmutableDictionary.CreateBuilder<string, ImmutableArray<CardSlot>>(StringComparer.Ordinal);
            foreach (var kind in value.GetProperty("kinds").EnumerateObject())
            {
                if (!KindNames.Contains(kind.Name)) throw new InvalidDataException("card-templates.json: tier '" + tier.Name + "' has an unknown kind '" + kind.Name + "'.");
                var slots = ImmutableArray.CreateBuilder<CardSlot>();
                foreach (var slot in kind.Value.EnumerateObject())
                {
                    string where = tier.Name + "." + kind.Name + "." + slot.Name;
                    if (!SlotNames.Contains(slot.Name)) throw new InvalidDataException("card-templates.json: unknown slot '" + where + "'.");
                    var s = slot.Value;
                    var rect = s.GetProperty("rect");
                    if (rect.GetArrayLength() != 4) throw new InvalidDataException("card-templates.json: " + where + ".rect needs four numbers.");
                    var bounds = new Rect(rect[0].GetDouble(), rect[1].GetDouble(), rect[2].GetDouble(), rect[3].GetDouble());
                    if (bounds.Width <= 0 || bounds.Height <= 0) throw new InvalidDataException("card-templates.json: " + where + " has an empty rect.");
                    string? Text(string name) => s.TryGetProperty(name, out var v) ? v.GetString() : null;
                    double Number(string name, double fallback) => s.TryGetProperty(name, out var v) ? v.GetDouble() : fallback;
                    string? role = Text("role");
                    if (role is not (null or "names" or "prose" or "numbers")) throw new InvalidDataException("card-templates.json: " + where + " has an unknown role '" + role + "'.");
                    string? box = Text("box");
                    if (box != null && !boxes.ContainsKey(box)) throw new InvalidDataException("card-templates.json: " + where + " names an unknown box '" + box + "'.");
                    string align = Text("align") ?? "left";
                    if (align is not ("left" or "center" or "right")) throw new InvalidDataException("card-templates.json: " + where + " has an unknown align '" + align + "'.");
                    slots.Add(new(slot.Name, bounds, role, Number("size", 0), Number("min", 0), box, align, (int)Number("lines", 1),
                        s.TryGetProperty("hideAtTextScale", out var hide) ? hide.GetDouble() : null, Number("icon", 0), Number("iconMin", 0),
                        (int)Number("overlapAbove", 6), s.TryGetProperty("cover", out var cover) && cover.GetBoolean(), Math.Max(bounds.Width, Number("maxWidth", bounds.Width)))
                    { Live = s.TryGetProperty("live", out var live) && live.GetBoolean() });
                    if (slots[^1].Live && !LiveSlotNames.Contains(slot.Name))
                        throw new InvalidDataException("card-templates.json: " + where + " is printed on the card, so it cannot be live.");
                }
                kinds[kind.Name] = slots.ToImmutable();
            }
            if (!kinds.ContainsKey("unknown")) throw new InvalidDataException("card-templates.json: tier '" + tier.Name + "' needs an 'unknown' kind for cards without a template.");
            tiers[tier.Name] = new(tier.Name, designSize, value.GetProperty("radius").GetDouble(), value.GetProperty("outline").GetDouble(), rows, kinds.ToImmutable());
        }
        var missingTiers = TierNames.Where(t => !tiers.ContainsKey(t)).ToArray();
        if (missingTiers.Length > 0) throw new InvalidDataException("card-templates.json is missing tiers: " + string.Join(", ", missingTiers));
        // The board's Pokémon are printed board cards: their match state must be marked live, or it would not be drawn at all.
        if (!tiers["board"].For("pokemon").Any(s => s.Live && s.Name == "hp"))
            throw new InvalidDataException("card-templates.json: board.pokemon needs a live hp slot over the printed board card.");
        if (tiers["full"].Rows == null) throw new InvalidDataException("card-templates.json: the full tier needs a rows style.");
        var missingColors = RequiredColors.Where(c => !colors.ContainsKey(c)).ToArray();
        if (missingColors.Length > 0) throw new InvalidDataException("card-templates.json is missing colours: " + string.Join(", ", missingColors));
        var missingFrames = RequiredFrames.Where(f => !frames.ContainsKey(f)).ToArray();
        if (missingFrames.Length > 0) throw new InvalidDataException("card-templates.json is missing frames: " + string.Join(", ", missingFrames));
        foreach (var box in new[] { "badge", "badgeChanged" })
            if (!boxes.ContainsKey(box)) throw new InvalidDataException("card-templates.json is missing box '" + box + "'.");
        var ringData = root.GetProperty("ring");
        double R(string name) => ringData.GetProperty(name).GetDouble();
        var ring = new CardRing(R("width"), R("glow"), R("strongWidth"), R("strongGlow"), R("dot"));
        if (!(ring.Width > 0 && ring.StrongWidth >= ring.Width && ring.Glow >= 0 && ring.StrongGlow >= 0 && ring.Dot > 0))
            throw new InvalidDataException("card-templates.json: ring needs positive widths, the strong one at least as wide, and a dot.");
        var actionData = root.GetProperty("actions");
        double A(string name) => actionData.GetProperty(name).GetDouble();
        var actions = new CardActionStyle(A("height"), A("width"), A("gap"), A("rowHeight"), A("radius"), A("name"), A("text"), A("damage"), A("cost"), A("tag"),
            A("left"), A("right"), A("retreatLeft"), A("retreatCentre"), A("bottom"),
            A("underArt"), A("tool"), (int)A("costSlots"), A("energyGap"));
        if (!(actions.Height is > .3 and <= 1 && actions.Width is > .3 and <= 1 && actions.RowHeight >= 48
            && actions.Left < actions.RetreatLeft && actions.RetreatLeft < actions.Right && actions.RetreatCentre is > 0 and < 1 && actions.Bottom is > 0 and <= 1
            && actions.UnderArt is > 0 and < 1 && actions.Tool is > 0 and < 1 && actions.CostSlots >= 1 && actions.EnergyGap >= 0
            && actions.Name > 0 && actions.Text > 0 && actions.Damage > 0 && actions.Cost > 0 && actions.Tag > 0))
            throw new InvalidDataException("card-templates.json: actions needs a height fraction above 0.3, rows of at least 48 dp, positive sizes and plates that run from left to right.");
        return new(artAspect, tiers.ToImmutable(), boxes.ToImmutable(), colors.ToImmutable(), frames.ToImmutable(), ring, actions);
    }
}
