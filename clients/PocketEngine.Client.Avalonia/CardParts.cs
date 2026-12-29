using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// One layer of the printed card: a trimmed part drawn at its corner of the construction canvas. An Under layer lies below the art: the
/// art box is cut out of it, so the art drawn live in that hole shows under every later layer (the art frame and its inner shadow).
/// </summary>
public sealed record CardPartLayer(string Name, string File, Point At, bool Tint)
{
    public bool Under { get; init; }
}

/// <summary>A text slot of the printed card, in construction pixels: its rectangle, font role, largest and smallest size, alignment and ink
/// ("plate" for the plate ink, a colour, or null for the type's ink).</summary>
public sealed record CardPartText(Rect Rect, string Role, double Size, double Min, string Align, string? Ink, double Label, bool Italic, bool Bold)
{
    /// <summary>The colour drawn around each letter, or null for none, and its width.</summary>
    /// <summary>The outline's colours from left to right across the text's rectangle; one colour for a plain outline, none for no outline.</summary>
    public ImmutableArray<Color> Outline { get; init; } = [];
    public double OutlineWidth { get; init; }
}

/// <summary>A row of icon positions: the first icon's corner, its size, the step to the next, how many there may be and where they must end.</summary>
public sealed record CardPartIcons(Point First, double Size, double Step, int Count, double Right)
{
    /// <summary>The left edge of icon <paramref name="index"/> of <paramref name="shown"/>: they keep their step until it would run past Right, then close up.</summary>
    public double X(int index, int shown)
    {
        double step = shown <= 1 ? Step : Math.Min(Step, (Right - First.X - Size) / (shown - 1));
        return First.X + index * step;
    }
}

public sealed record CardPartType(Color Tint, Color Ink);

/// <summary>The layers (by name) and the text slots, boxes and icon rows a printed card's construction must have; checked when it loads.</summary>
public sealed record CardPartRequirements(ImmutableArray<string> Layers, ImmutableArray<string> Texts, ImmutableArray<string> Boxes, ImmutableArray<string> Icons)
{
    /// <summary>These requirements and more.</summary>
    public CardPartRequirements With(ImmutableArray<string> layers = default, ImmutableArray<string> texts = default, ImmutableArray<string> boxes = default,
        ImmutableArray<string> icons = default) =>
        new(Layers.AddRange(layers.IsDefault ? [] : layers), Texts.AddRange(texts.IsDefault ? [] : texts), Boxes.AddRange(boxes.IsDefault ? [] : boxes),
            Icons.AddRange(icons.IsDefault ? [] : icons));

    /// <summary>What a construction lacks, named as card-parts.json names it ("layer artFrame", "slot name"); empty when it has everything.</summary>
    public IEnumerable<string> Missing(IEnumerable<CardPartLayer> layers, IReadOnlyDictionary<string, CardPartText> texts, IReadOnlyDictionary<string, Rect> boxes,
        IReadOnlyDictionary<string, CardPartIcons> icons)
    {
        var names = layers.Select(l => l.Name).ToHashSet(StringComparer.Ordinal);
        return Layers.Where(l => !names.Contains(l)).Select(l => "layer " + l)
            .Concat(Texts.Where(t => !texts.ContainsKey(t)).Concat(Boxes.Where(b => !boxes.ContainsKey(b))).Concat(Icons.Where(i => !icons.ContainsKey(i))).Select(n => "slot " + n));
    }
}

/// <summary>Where the printed ability and attacks go and their text size, which shrinks down to MinScale when they do not fit.</summary>
public sealed record CardPartRows(double Text, double Gap, double Below, double MinScale, double AbilityTextTop, double ArtBottom, double Bottom,
    double TextLeft, double TextRight);

/// <summary>A part drawn only when a card needs it, at its corner; Cover is the part of the art window it lies over, if any.</summary>
public sealed record CardPartPiece(string File, Point At, ImmutableArray<Point> Cover);

/// <summary>
/// What a card tag adds to a printed Pokémon: its label, and maybe a second background that fades in over the type's own between two fractions
/// of the card's width, and text outlined in white so it stays readable there.
/// </summary>
public sealed record CardPartTag(string File, Point At, string? Background, string? BoardBackground, double BlendFrom, double BlendTo, bool Outlined);

/// <summary>The plate under an attack's cost: its file and left edge, the closing cap's width, and where the Energy sit on it.</summary>
public sealed record CardPartCost(string File, double X, double Cap, Point IconOffset, double IconSize, double IconStep, int IconCount)
{
    /// <summary>The width of the plate cut after <paramref name="count"/> Energy and closed with its cap.</summary>
    public double Width(int count) => IconOffset.X + IconStep * (Math.Max(1, count) - 1) + IconSize + Cap;
}

/// <summary>A block of Trainer text: its largest size, the smallest it may shrink to, and its ink.</summary>
public sealed record CardPartProse(double Size, double Min, Color Ink);

/// <summary>
/// The printed Trainer card: one finished template per kind (item, supporter, tool, stadium) with the kind's colour for its label,
/// the art window's corner radius, the colour that covers the effect text, and the effect and rule text sizes.
/// </summary>
public sealed record CardPartTrainer(ImmutableDictionary<string, string> Templates, ImmutableDictionary<string, Color> Kinds, double ArtRadius, Color Cover,
    CardPartProse Effect, CardPartProse Rule);

/// <summary>
/// The attached Tool's marker on the board card, in the board construction's pixels: the frame picture, the window the first Tool's art
/// fills, the colour shown there when it has no art, and the +X badge (its text size, its floor in dp, the corner its bottom right sits in).
/// </summary>
public sealed record CardPartTool(string File, Rect Frame, Rect Art, Color Fill, double BadgeSize, double BadgeMin, Point BadgeCorner);

/// <summary>
/// The printed Full Pokémon card's construction, read from Assets/Layout/card-parts.json: the layered parts in Assets/CardParts, where
/// each sits, the per-type background tint and ink, the text slots and icon positions, and the bake budget. See <see cref="PrintedCard"/>.
/// </summary>
public sealed class CardParts
{
    public Size Size { get; }
    public ImmutableArray<CardPartLayer> Layers { get; }
    public ImmutableDictionary<EnergyType, CardPartType> Types { get; }
    public Color PlateInk { get; }
    public ImmutableDictionary<string, CardPartText> Texts { get; }
    public ImmutableDictionary<string, Rect> Boxes { get; }
    public ImmutableDictionary<string, CardPartIcons> Icons { get; }
    public CardPartRows Rows { get; }
    public CardPartPiece Evolves => Pieces["evolves"];
    public CardPartPiece Ability => Pieces["ability"];
    /// <summary>Every piece by name: evolves, ability, exIcon, megaExIcon, exRule, megaExRule, megaBanner.</summary>
    public ImmutableDictionary<string, CardPartPiece> Pieces { get; }
    /// <summary>Where the rarity diamonds will go (not drawn yet): the first one's corner, their size, the step and how many.</summary>
    public (Point First, Size Size, double Step, int Count) Rarity { get; }
    public CardPartCost AttackCost { get; }
    /// <summary>What each card tag adds to a printed Pokémon, by the tag's name; a tag that is not here adds nothing.</summary>
    public ImmutableDictionary<string, CardPartTag> Tags { get; private init; } = ImmutableDictionary<string, CardPartTag>.Empty;
    public long BudgetBytes { get; }
    public int WidthStep { get; }
    /// <summary>The printed Trainer card's templates, colours and text sizes.</summary>
    public CardPartTrainer Trainer { get; }

    /// <summary>
    /// What both printed Pokémon cards need: the layers both stack, and the slots for what both print (the stage, the name, the art box
    /// and the weakness and retreat bars). <see cref="FullRequirements"/> and <see cref="BoardRequirements"/> add what only one prints.
    /// </summary>
    public static CardPartRequirements SharedRequirements { get; } = new(
        Layers: ["background", "frame", "artBackground", "artFrame", "stage", "weakness", "retreat"],
        Texts: ["stage", "name", "megaName", "weaknessLabel", "weaknessBonus", "retreatLabel"],
        Boxes: ["art"],
        Icons: ["weaknessIcons", "retreatIcons"]);
    /// <summary>
    /// The Full card adds the type disc and symbol, the printed HP, "evolves from", the ability and attack rows, the ex and Mega ex pieces,
    /// the credit, and the Trainer templates' slots.
    /// </summary>
    public static CardPartRequirements FullRequirements { get; } = SharedRequirements.With(
        layers: ["typeDisc"],
        texts: ["megaBannerTop", "megaBannerName", "exRuleLabel", "exRuleText", "megaExRuleLabel", "megaExRuleText", "credit", "trainerType", "trainerSuper",
            "trainerName", "hp", "evolves", "abilityTag", "abilityName", "attackName", "attackDamage"],
        boxes: ["type", "rows", "trainerArt", "trainerEffect", "trainerRule"]);
    /// <summary>The board card prints only the shared elements: its HP, Energy and markers are live layers (card-templates.json).</summary>
    public static CardPartRequirements BoardRequirements { get; } = SharedRequirements;

    /// <summary>True for the simplified board card's construction (see <see cref="Board"/>).</summary>
    public bool IsBoard { get; private init; }
    /// <summary>The colour under the art, shown in the art box while the art loads or when there is none.</summary>
    public Color ArtWell { get; private init; } = Colors.White;
    private CardParts? _board;
    /// <summary>
    /// The simplified card a Pokémon shows on the board (card-parts.json's "board"): its own size, layers and slots, with the Full card's
    /// types, plate ink, pieces and bake budget.
    /// </summary>
    public CardParts Board => _board ?? throw new InvalidOperationException("card-parts.json has no board card.");
    private CardPartTool? _tool;
    /// <summary>The attached Tool's marker; only the board card's construction has one.</summary>
    public CardPartTool Tool => _tool ?? throw new InvalidOperationException("Only the board card has a Tool marker.");
    /// <summary>True when card-parts.json describes the board card.</summary>
    public bool HasBoard => _board != null;

    private static readonly Lazy<CardParts> Packaged = new(() =>
    {
        using var input = AssetLoader.Open(new Uri(SceneResources.ResourceRoot + "Layout/card-parts.json"));
        using var reader = new StreamReader(input);
        return Parse(reader.ReadToEnd());
    });
    public static CardParts Default => Packaged.Value;

    private CardParts(Size size, ImmutableArray<CardPartLayer> layers, ImmutableDictionary<EnergyType, CardPartType> types, Color plateInk,
        ImmutableDictionary<string, CardPartText> texts, ImmutableDictionary<string, Rect> boxes, ImmutableDictionary<string, CardPartIcons> icons,
        CardPartRows rows, long budgetBytes, int widthStep, ImmutableDictionary<string, CardPartPiece> pieces, CardPartCost attackCost,
        (Point, Size, double, int) rarity, CardPartTrainer trainer)
    {
        Trainer = trainer;
        Pieces = pieces; AttackCost = attackCost; Rarity = rarity;
        Size = size; Layers = layers; Types = types; PlateInk = plateInk; Texts = texts; Boxes = boxes; Icons = icons; Rows = rows;
        BudgetBytes = budgetBytes; WidthStep = widthStep;
    }

    /// <summary>A rectangle of the construction canvas as fractions of the card.</summary>
    public Rect Fraction(Rect rect) => new(rect.X / Size.Width, rect.Y / Size.Height, rect.Width / Size.Width, rect.Height / Size.Height);

    /// <summary>The art box lies on the card, and the layers under the art are the art background and everything before it.</summary>
    private static void CheckArt(ImmutableArray<CardPartLayer> layers, Rect art, Size size, string where)
    {
        if (!new Rect(size).Contains(art)) throw new InvalidDataException("card-parts.json: " + where + ": the art box must lie on the card.");
        int background = layers.ToList().FindIndex(l => l.Name == "artBackground"), frame = layers.ToList().FindIndex(l => l.Name == "artFrame");
        if (!layers[background].Under || layers[frame].Under || frame < background)
            throw new InvalidDataException("card-parts.json: " + where + ": artBackground must be under the art and artFrame over it, after it.");
    }

    public static CardParts Parse(string json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
        var root = document.RootElement;
        static InvalidDataException Bad(string message) => new("card-parts.json: " + message);
        static Color ParseColor(string? text, string where) => Color.TryParse(text, out var color) ? color : throw Bad(where + " is not a colour: " + text);
        static Rect ParseRect(JsonElement value, string where)
        {
            if (value.GetArrayLength() != 4) throw Bad(where + " needs four numbers.");
            var rect = new Rect(value[0].GetDouble(), value[1].GetDouble(), value[2].GetDouble(), value[3].GetDouble());
            return rect.Width > 0 && rect.Height > 0 ? rect : throw Bad(where + " is empty.");
        }
        var sizeData = root.GetProperty("size");
        var size = new Size(sizeData[0].GetDouble(), sizeData[1].GetDouble());
        if (size.Width <= 0 || size.Height <= 0) throw Bad("size must be positive.");

        ImmutableArray<CardPartLayer> Layers(JsonElement list, string where)
        {
            var layers = ImmutableArray.CreateBuilder<CardPartLayer>();
            foreach (var layer in list.EnumerateArray())
            {
                string name = layer.GetProperty("name").GetString() ?? throw Bad(where + ": a layer has no name.");
                var at = layer.GetProperty("at");
                layers.Add(new(name, layer.GetProperty("file").GetString() ?? throw Bad(where + ": layer " + name + " has no file."),
                    new Point(at[0].GetDouble(), at[1].GetDouble()), layer.TryGetProperty("tint", out var tint) && tint.GetBoolean())
                { Under = layer.TryGetProperty("under", out var under) && under.GetBoolean() });
            }
            if (layers.Count(l => l.Tint) != 1) throw Bad(where + ": exactly one layer must be the tinted background.");
            // The art is drawn between the layers under it and the rest, so those come first.
            int lastUnder = layers.ToList().FindLastIndex(l => l.Under), firstOver = layers.ToList().FindIndex(l => !l.Under);
            if (lastUnder >= 0 && firstOver >= 0 && firstOver < lastUnder) throw Bad(where + ": the layers marked 'under' must come before the others.");
            return layers.ToImmutable();
        }
        var layers = Layers(root.GetProperty("layers"), "layers");

        var types = ImmutableDictionary.CreateBuilder<EnergyType, CardPartType>();
        foreach (var entry in root.GetProperty("types").EnumerateObject())
        {
            if (!Enum.TryParse<EnergyType>(entry.Name, ignoreCase: true, out var type)) throw Bad("unknown type '" + entry.Name + "'.");
            types[type] = new(ParseColor(entry.Value.GetProperty("tint").GetString(), "types." + entry.Name + ".tint"),
                ParseColor(entry.Value.GetProperty("ink").GetString(), "types." + entry.Name + ".ink"));
        }
        foreach (var type in Enum.GetValues<EnergyType>())
            if (!types.ContainsKey(type)) throw Bad("type '" + type.ToString().ToLowerInvariant() + "' has no tint.");

        (ImmutableDictionary<string, CardPartText>, ImmutableDictionary<string, Rect>, ImmutableDictionary<string, CardPartIcons>) Slots(JsonElement list, string prefix)
        {
        var texts = ImmutableDictionary.CreateBuilder<string, CardPartText>(StringComparer.Ordinal);
        var boxes = ImmutableDictionary.CreateBuilder<string, Rect>(StringComparer.Ordinal);
        var icons = ImmutableDictionary.CreateBuilder<string, CardPartIcons>(StringComparer.Ordinal);
        foreach (var slot in list.EnumerateObject())
        {
            var s = slot.Value;
            string where = prefix + slot.Name;
            if (s.TryGetProperty("first", out var first))
            {
                var set = new CardPartIcons(new Point(first[0].GetDouble(), first[1].GetDouble()), s.GetProperty("size").GetDouble(), s.GetProperty("step").GetDouble(),
                    s.GetProperty("count").GetInt32(), s.GetProperty("right").GetDouble());
                if (set.Size <= 0 || set.Count < 1 || set.Right < set.First.X + set.Size) throw Bad(where + " needs a size, a count and room for one icon.");
                icons[slot.Name] = set;
                continue;
            }
            var rect = ParseRect(s.GetProperty("rect"), where + ".rect");
            if (!s.TryGetProperty("role", out var role)) { boxes[slot.Name] = rect; continue; }
            string roleName = role.GetString() ?? "";
            if (roleName is not ("names" or "prose" or "numbers")) throw Bad(where + " has an unknown role '" + roleName + "'.");
            string align = s.TryGetProperty("align", out var a) ? a.GetString() ?? "left" : "left";
            if (align is not ("left" or "center" or "right")) throw Bad(where + " has an unknown align '" + align + "'.");
            string? ink = s.TryGetProperty("ink", out var i) ? i.GetString() : null;
            if (ink is not (null or "plate") && !Color.TryParse(ink, out _)) throw Bad(where + ".ink must be 'plate', a colour or left out.");
            double max = s.GetProperty("size").GetDouble(), min = s.GetProperty("min").GetDouble();
            if (!(max > 0 && min > 0 && min <= max)) throw Bad(where + " needs a positive size of at least its min.");
            ImmutableArray<Color> outline = !s.TryGetProperty("outline", out var o) ? []
                : o.ValueKind == JsonValueKind.Array ? [.. o.EnumerateArray().Select(c => ParseColor(c.GetString(), where + ".outline"))] : [ParseColor(o.GetString(), where + ".outline")];
            texts[slot.Name] = new(rect, roleName, max, min, align, ink, s.TryGetProperty("label", out var label) ? label.GetDouble() : 0,
                s.TryGetProperty("italic", out var italic) && italic.GetBoolean(), s.TryGetProperty("bold", out var bold) && bold.GetBoolean())
            { Outline = outline, OutlineWidth = s.TryGetProperty("outlineWidth", out var ow) ? ow.GetDouble() : 0 };
        }
        return (texts.ToImmutable(), boxes.ToImmutable(), icons.ToImmutable());
        }
        var (texts, boxes, icons) = Slots(root.GetProperty("slots"), "slots.");
        var missing = FullRequirements.Missing(layers, texts, boxes, icons).ToArray();
        if (missing.Length > 0) throw Bad("the Full card is missing " + string.Join(", ", missing));
        CheckArt(layers, boxes["art"], size, "layers");

        var r = root.GetProperty("rows");
        double R(string name) => r.GetProperty(name).GetDouble();
        var rows = new CardPartRows(R("text"), R("gap"), R("below"), R("minScale"), R("abilityTextTop"), R("artBottom"), R("bottom"), R("textLeft"), R("textRight"));
        if (!(rows.MinScale is > 0 and <= 1)) throw Bad("rows.minScale must be above 0 and at most 1.");
        if (!(rows.Text > 0 && rows.ArtBottom < rows.Bottom && rows.AbilityTextTop < rows.Bottom && rows.TextLeft < rows.TextRight)) throw Bad("rows needs a text size and room between its edges.");
        var pieces = root.GetProperty("pieces");
        CardPartPiece Piece(string name)
        {
            var p = pieces.GetProperty(name);
            var at = p.GetProperty("at");
            var cover = p.TryGetProperty("artCover", out var c) ? c.EnumerateArray().Select(pt => new Point(pt[0].GetDouble(), pt[1].GetDouble())).ToImmutableArray() : [];
            if (cover.Length is > 0 and < 3) throw Bad("pieces." + name + ".artCover needs at least three points.");
            return new(p.GetProperty("file").GetString() ?? throw Bad("pieces." + name + " has no file."), new Point(at[0].GetDouble(), at[1].GetDouble()), cover);
        }
        var pieceSet = ImmutableDictionary.CreateBuilder<string, CardPartPiece>(StringComparer.Ordinal);
        foreach (var name in new[] { "evolves", "ability", "exIcon", "megaExIcon", "exRule", "megaExRule", "megaBanner" }) pieceSet[name] = Piece(name);
        var r2 = root.GetProperty("rarity");
        var rarity = (new Point(r2.GetProperty("first")[0].GetDouble(), r2.GetProperty("first")[1].GetDouble()),
            new Size(r2.GetProperty("size")[0].GetDouble(), r2.GetProperty("size")[1].GetDouble()), r2.GetProperty("step").GetDouble(), r2.GetProperty("count").GetInt32());
        var costData = pieces.GetProperty("attackCost");
        var costIcons = costData.GetProperty("icons");
        var cost = new CardPartCost(costData.GetProperty("file").GetString() ?? throw Bad("pieces.attackCost has no file."), costData.GetProperty("x").GetDouble(),
            costData.GetProperty("cap").GetDouble(), new Point(costIcons.GetProperty("first")[0].GetDouble(), costIcons.GetProperty("first")[1].GetDouble()),
            costIcons.GetProperty("size").GetDouble(), costIcons.GetProperty("step").GetDouble(), costIcons.GetProperty("count").GetInt32());
        if (!(cost.IconSize > 0 && cost.IconCount >= 1 && cost.Cap >= 0)) throw Bad("pieces.attackCost needs icons with a size and a count.");
        var tags = ImmutableDictionary.CreateBuilder<string, CardPartTag>(StringComparer.Ordinal);
        foreach (var entry in root.GetProperty("tags").EnumerateObject())
        {
            var tag = entry.Value;
            string where = "tags." + entry.Name;
            string? Text(string name) => tag.TryGetProperty(name, out var value) ? value.GetString() : null;
            string? background = Text("background"), boardBackground = Text("boardBackground");
            if ((background == null) != (boardBackground == null)) throw Bad(where + " needs a background for both the Full and the board card, or neither.");
            double from = 0, to = 1;
            if (background != null) { var blend = tag.GetProperty("blend"); from = blend[0].GetDouble(); to = blend[1].GetDouble(); }
            if (!(from >= 0 && from < to && to <= 1)) throw Bad(where + ".blend must go from left to right within the card's width.");
            var at = tag.GetProperty("at");
            tags[entry.Name] = new(Text("file") ?? throw Bad(where + " has no file."), new Point(at[0].GetDouble(), at[1].GetDouble()), background, boardBackground, from, to,
                tag.TryGetProperty("outlined", out var outlined) && outlined.GetBoolean());
        }
        var bake = root.GetProperty("bake");
        long budget = bake.GetProperty("budgetBytes").GetInt64();
        int step = bake.GetProperty("widthStep").GetInt32();
        if (budget <= 0 || step <= 0) throw Bad("bake needs a positive budget and width step.");
        var t = root.GetProperty("trainer");
        var templates = t.GetProperty("templates").EnumerateObject().ToImmutableDictionary(e => e.Name, e => e.Value.GetString() ?? throw Bad("trainer.templates." + e.Name + " has no file."), StringComparer.Ordinal);
        var kinds = t.GetProperty("kinds").EnumerateObject().ToImmutableDictionary(e => e.Name, e => ParseColor(e.Value.GetString(), "trainer.kinds." + e.Name), StringComparer.Ordinal);
        foreach (var kind in new[] { "item", "supporter", "tool", "stadium" })
            if (!templates.ContainsKey(kind) || !kinds.ContainsKey(kind)) throw Bad("trainer needs a template and a colour for '" + kind + "'.");
        CardPartProse Prose(string name)
        {
            var p = t.GetProperty(name);
            var prose = new CardPartProse(p.GetProperty("size").GetDouble(), p.GetProperty("min").GetDouble(), ParseColor(p.GetProperty("ink").GetString(), "trainer." + name + ".ink"));
            return prose.Min > 0 && prose.Min <= prose.Size ? prose : throw Bad("trainer." + name + " needs a positive size of at least its min.");
        }
        var trainer = new CardPartTrainer(templates, kinds, t.GetProperty("artRadius").GetDouble(), ParseColor(t.GetProperty("cover").GetString(), "trainer.cover"),
            Prose("effect"), Prose("rule"));
        var plateInk = ParseColor(root.GetProperty("plateInk").GetString(), "plateInk");
        var well = root.TryGetProperty("artWell", out var w) ? ParseColor(w.GetString(), "artWell") : Colors.White;
        var full = new CardParts(size, layers, types.ToImmutable(), plateInk, texts, boxes, icons, rows, budget, step, pieceSet.ToImmutable(), cost, rarity, trainer)
        { ArtWell = well, Tags = tags.ToImmutable() };
        if (root.TryGetProperty("board", out var board))
        {
            var boardSize = board.GetProperty("size");
            var bsize = new Size(boardSize[0].GetDouble(), boardSize[1].GetDouble());
            if (bsize.Width <= 0 || bsize.Height <= 0) throw Bad("board.size must be positive.");
            var (btexts, bboxes, bicons) = Slots(board.GetProperty("slots"), "board.slots.");
            var blayers = Layers(board.GetProperty("layers"), "board.layers");
            var bmissing = BoardRequirements.Missing(blayers, btexts, bboxes, bicons).ToArray();
            if (bmissing.Length > 0) throw Bad("the board card is missing " + string.Join(", ", bmissing));
            CheckArt(blayers, bboxes["art"], bsize, "board.layers");
            var toolData = board.GetProperty("tool");
            var badge = toolData.GetProperty("badge");
            var corner = badge.GetProperty("corner");
            var tool = new CardPartTool(toolData.GetProperty("file").GetString() ?? throw Bad("board.tool has no file."),
                ParseRect(toolData.GetProperty("frame"), "board.tool.frame"), ParseRect(toolData.GetProperty("art"), "board.tool.art"),
                ParseColor(toolData.GetProperty("fill").GetString(), "board.tool.fill"), badge.GetProperty("size").GetDouble(), badge.GetProperty("min").GetDouble(),
                new Point(corner[0].GetDouble(), corner[1].GetDouble()));
            if (!tool.Frame.Contains(tool.Art)) throw Bad("board.tool.art must lie inside its frame.");
            if (!(tool.BadgeSize > 0 && tool.BadgeMin > 0)) throw Bad("board.tool.badge needs a positive size and min.");
            full._board = new CardParts(bsize, blayers, full.Types, plateInk, btexts, bboxes, bicons, rows,
                budget, step, full.Pieces, cost, rarity, trainer) { IsBoard = true, ArtWell = well, Tags = full.Tags, _tool = tool };
        }
        return full;
    }

    // ---- Layer pixels. Decoded on first use and let go when nothing is being baked, so they cost memory only while cards are built. ----
    // Every decoded layer, tinted background and the kept grey texture is charged to the process ledger (ResourceManager) under CardParts
    // as it is made and released when it is let go (Milestone 4 B5). The parts are what a bake is drawn from, so they are always charged
    // (the ledger asks the other owners for room first); the other owners may ask for them back while nothing is being baked.

    private readonly object _gate = new();
    private readonly Dictionary<string, Bitmap> _layers = new(StringComparer.Ordinal);
    private readonly Dictionary<EnergyType, WriteableBitmap> _tinted = [];
    private double? _meanGrey;
    private (byte[] Grey, PixelSize Size, PixelFormat Format, AlphaFormat Alpha)? _grey;
    private long _peak;

    /// <summary>
    /// Bytes of decoded parts, tinted backgrounds and the kept grey texture held now (width × height × 4 each), the board card's construction
    /// included (B0 counted only the Full card's).
    /// </summary>
    public long HeldBytes { get { long board = _board?.HeldBytes ?? 0; lock (_gate) return Held() + board; } }
    /// <summary>The most part bytes held at once since start, by this construction alone (the ledger's CardParts peak counts both).</summary>
    public long PeakBytes { get { lock (_gate) return _peak; } }
    /// <summary>Starts the peak again from the bytes held now (checks only).</summary>
    internal void ResetPeak() { _board?.ResetPeak(); lock (_gate) _peak = Held(); }
    /// <summary>How many decoded parts and tinted backgrounds are held now, the board card's included.</summary>
    public int HeldCount { get { int board = _board?.HeldCount ?? 0; lock (_gate) return _layers.Count + _tinted.Count + board; } }
    private static ResourceLedger Ledger => ResourceManager.Ledger;
    private static long Bytes(Bitmap bitmap) => (long)bitmap.PixelSize.Width * bitmap.PixelSize.Height * 4;
    private static IDisposable? _reclaimer;
    /// <summary>
    /// Lets the other owners ask for the parts back when nothing is being baked or queued (UI thread only: bakes are drawn there). The packaged
    /// construction's release lets the board card's go too.
    /// </summary>
    private void Attach()
    {
        if (_reclaimer != null || !ReferenceEquals(this, Packaged.IsValueCreated ? Packaged.Value : null)) return;
        _reclaimer = Ledger.RegisterReclaimer(ResourceOwner.CardParts, _ =>
        {
            if (!global::Avalonia.Threading.Dispatcher.UIThread.CheckAccess() || PrintedCards.Busy) return 0;
            long held = HeldBytes;
            ReleasePixels();
            return held;
        });
    }
    private long Held() => _layers.Values.Sum(b => (long)b.PixelSize.Width * b.PixelSize.Height * 4)
        + _tinted.Values.Sum(b => (long)b.PixelSize.Width * b.PixelSize.Height * 4) + (_grey?.Grey.LongLength ?? 0);
    private T Track<T>(T result) { _peak = Math.Max(_peak, Held()); return result; }

    /// <summary>A layer's decoded part. The tinted background comes from <see cref="Background"/>.</summary>
    public Bitmap Layer(CardPartLayer layer) => Part(layer.File);

    /// <summary>A part's decoded pixels, by its file under the resource root.</summary>
    public Bitmap Part(string file)
    {
        lock (_gate)
        {
            if (_layers.TryGetValue(file, out var bitmap)) return bitmap;
            using var input = AssetLoader.Open(new Uri(SceneResources.ResourceRoot + file));
            bitmap = new Bitmap(input);
            Ledger.Charge(ResourceOwner.CardParts, Bytes(bitmap));
            Attach();
            return Track(_layers[file] = bitmap);
        }
    }

    /// <summary>
    /// The background in a type's colour. The grey texture is mapped so that its average grey becomes the type's tint exactly: darker
    /// greys darken toward black and lighter greys lighten toward white, so the texture survives on every colour, dark or light.
    /// </summary>
    public Bitmap Background(EnergyType type)
    {
        lock (_gate)
        {
            if (_tinted.TryGetValue(type, out var done)) return done;
            var layer = Layers.First(l => l.Tint);
            WriteableBitmap tinted;
            // The grey texture is decoded once and its pixels kept with the other parts, so a card of another type is only tinted.
            if (_grey is { } kept) tinted = new WriteableBitmap(kept.Size, new Vector(96, 96), kept.Format, kept.Alpha);
            else using (var input = AssetLoader.Open(new Uri(SceneResources.ResourceRoot + layer.File))) tinted = WriteableBitmap.Decode(input);
            using (var buffer = tinted.Lock())
            {
                var size = buffer.Size;
                int stride = size.Width * 4;
                if (_grey is not { } grey)
                {
                    var read = new byte[stride * size.Height];
                    for (int row = 0; row < size.Height; row++) Marshal.Copy(buffer.Address + row * buffer.RowBytes, read, row * stride, stride);
                    _grey = grey = (read, size, buffer.Format, buffer.AlphaFormat);
                    Ledger.Charge(ResourceOwner.CardParts, read.LongLength);
                }
                var pixels = (byte[])grey.Grey.Clone();
                _meanGrey ??= MeanGrey(pixels);
                Tint(pixels, Types[type].Tint, _meanGrey.Value, rgba: buffer.Format == PixelFormats.Rgba8888, premultiplied: buffer.AlphaFormat != AlphaFormat.Unpremul);
                for (int row = 0; row < size.Height; row++) Marshal.Copy(pixels, row * stride, buffer.Address + row * buffer.RowBytes, stride);
            }
            Ledger.Charge(ResourceOwner.CardParts, Bytes(tinted));
            Attach();
            return Track(_tinted[type] = tinted);
        }
    }

    /// <summary>
    /// Decodes the parts every printed Pokémon uses (the untinted layers, and the background in one type), so the first card baked after
    /// this, typically the first hand of a match, does not wait for them. Thread-safe; the next idle release lets them go as usual.
    /// </summary>
    public void DecodeCommonParts()
    {
        foreach (var layer in Layers.Where(l => !l.Tint)) Layer(layer);
        Background(Types.Keys.First());
    }

    private static double MeanGrey(byte[] pixels)
    {
        double sum = 0; long count = 0;
        for (int i = 0; i < pixels.Length; i += 4)
            if (pixels[i + 3] == 255) { sum += pixels[i + 1]; count++; }
        return count == 0 ? .5 : Math.Clamp(sum / count / 255, .05, .95);
    }

    /// <summary>Maps each grey pixel to the tint: mean grey to the tint, black to black, white to white.</summary>
    internal static void Tint(byte[] pixels, Color tint, double mean, bool rgba, bool premultiplied)
    {
        double tr = tint.R / 255.0, tg = tint.G / 255.0, tb = tint.B / 255.0;
        double first = rgba ? tr : tb, third = rgba ? tb : tr;
        // An opaque pixel's result depends only on its grey, so the 256 possible results are worked out once: the background is almost
        // all opaque, and a phone took a noticeable part of each first bake per type working the same few hundred thousand pixels out.
        var opaque = new byte[256 * 3];
        for (int grey = 0; grey < 256; grey++)
        {
            opaque[grey * 3] = Channel(first, grey, 255); opaque[grey * 3 + 1] = Channel(tg, grey, 255); opaque[grey * 3 + 2] = Channel(third, grey, 255);
        }
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int alpha = pixels[i + 3];
            if (alpha == 0) continue;
            if (alpha == 255)
            {
                int at = pixels[i + 1] * 3;
                pixels[i] = opaque[at]; pixels[i + 1] = opaque[at + 1]; pixels[i + 2] = opaque[at + 2];
                continue;
            }
            int g = pixels[i + 1];
            pixels[i] = Channel(first, g, alpha); pixels[i + 1] = Channel(tg, g, alpha); pixels[i + 2] = Channel(third, g, alpha);
        }

        byte Channel(double c, int green, int alpha)
        {
            double a = premultiplied ? alpha / 255.0 : 1, l = Math.Min(1, green / 255.0 / a);
            double t = l <= mean ? l / mean : (l - mean) / (1 - mean);
            return (byte)Math.Clamp(Math.Round((l <= mean ? c * t : c + (1 - c) * t) * a * 255), 0, 255);
        }
    }

    /// <summary>Lets go of every decoded part and tinted background; the next bake decodes them again.</summary>
    public void ReleasePixels()
    {
        _board?.ReleasePixels();
        lock (_gate)
        {
            long held = Held();
            foreach (var bitmap in _layers.Values) bitmap.Dispose();
            foreach (var bitmap in _tinted.Values) bitmap.Dispose();
            _layers.Clear(); _tinted.Clear(); _grey = null;
            Ledger.Release(ResourceOwner.CardParts, held);
        }
    }
}
