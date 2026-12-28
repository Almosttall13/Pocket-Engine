using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The printed Full card (a Trainer is its kind's finished template with its text, see <see cref="TrainerKind"/>). A Pokémon is built the way the owner's construction file stacks it (card-parts.json): the background in the type's
/// colour, the card frame, the art frame, the stage plate, the white type disc and the type symbol, the weakness and retreat bars with
/// their icons, then the text (stage, name, HP, "evolves from", abilities and attacks, the bar labels). Text that does not
/// fit shrinks. Only printed values are drawn: the live ones (HP left, changed costs and damage) show in the card's overlays.
/// It is laid out once at the construction size (745 x 1040) and baked into a bitmap by <see cref="PrintedCards"/>; the
/// art is not baked, because the art window draws it live from the artwork cache over the white box.
/// </summary>
public sealed class PrintedCard : Panel
{
    private readonly CardParts _parts;
    private readonly List<(Control Child, Rect Rect)> _placed = [];
    private readonly IBrush _ink, _plateInk;
    /// <summary>
    /// A Mega ex, and a card with a tag that asks for it (Ancient, Future), prints its text black with a white outline, everywhere but its
    /// weakness and retreat: HP, "evolves from", the Ability, the attacks and the credit; a Mega ex's name has its own colours.
    /// </summary>
    private readonly bool _outlined;

    /// <summary>How much the ability and attack rows had to shrink to fit (1 when they fit at their full size).</summary>
    public double RowsScale { get; private set; } = 1;
    /// <summary>True when the rows did not fit even at their smallest size and the end of them is cut.</summary>
    public bool RowsOverflow { get; private set; }
    public CardPresentation Card { get; }
    public EnergyType Type { get; }

    public PrintedCard(CardPresentation card, bool spanish, CardParts? parts = null, string? artist = null)
    {
        _parts = parts ?? CardParts.Default;
        Card = card;
        var face = card.Face ?? throw new ArgumentException("A printed card needs a card face.", nameof(card));
        Type = face.Types.Length > 0 ? face.Types[0] : EnergyType.Colorless;
        var look = _parts.Types[Type];
        var tags = Tags(face, _parts);
        _outlined = face.Traits.Contains("mega-ex") || tags.Any(t => t.Outlined);
        _ink = _outlined ? Brushes.Black : new SolidColorBrush(look.Ink);
        _plateInk = new SolidColorBrush(_parts.PlateInk);
        Width = _parts.Size.Width; Height = _parts.Size.Height;
        Name = "printed_card";
        if (TrainerKind(face) is { } kind) { Trainer(face, kind, spanish, artist); return; }

        var hole = _parts.Boxes["art"];
        var dual = SecondType(face);
        foreach (var layer in _parts.Layers)
        {
            // A dual-type Pokémon has two type discs, drawn with its symbols below, in place of the one.
            if (dual != null && layer.Name == "typeDisc") continue;
            var bitmap = layer.Tint ? _parts.Background(Type) : _parts.Layer(layer);
            var at = new Rect(layer.At.X, layer.At.Y, bitmap.PixelSize.Width, bitmap.PixelSize.Height);
            var part = new PartLayer(bitmap) { Name = "part_" + layer.Name };
            // A layer under the art has the art box cut out of it: the art is drawn live in the hole, under the art frame's shadow.
            if (layer.Under && at.Intersects(hole))
                part.Clip = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(at.Size)),
                    new RectangleGeometry(hole.Translate(new Vector(-at.X, -at.Y))));
            Place(part, at);
            // A tag's own background (Ancient, Future) fades in over the type's toward the card's right.
            if (layer.Tint)
                foreach (var tag in tags)
                    if ((_parts.IsBoard ? tag.BoardBackground : tag.Background) is { } file)
                        Place(new PartLayer(_parts.Part(file)) { Name = "part_tag_background", Clip = part.Clip, OpacityMask = Fade(tag) }, at);
            // A dual-type Pokémon (Mega Delphox ex: Fire and Psychic) is split by the construction file's dividing line: the first type's
            // background on its left, the second type's on its right.
            if (layer.Tint && dual is { } second)
                Place(new PartLayer(_parts.Background(second)) { Name = "part_second_type", Clip = SecondHalf(_parts.Boxes["dualTypeLine"], at, part.Clip) }, at);
        }
        IsBoard = _parts.IsBoard;
        // The type symbol sits where the construction file's black dot was, on the white disc. The board card has none: its HP badge sits
        // there. A dual-type Pokémon prints both symbols, each on its own disc, where the construction file puts them: the second at the
        // right, the first overlapping it at its left, on top.
        if (dual is { } other && !IsBoard)
        {
            var disc = _parts.Part("CardParts/type-disc.png");
            Rect Disc(Rect box) => new(box.X - 2, box.Y - 2, disc.PixelSize.Width, disc.PixelSize.Height);
            Place(new PartLayer(disc) { Name = "part_type_disc_2" }, Disc(_parts.Boxes["dualType2"]));
            Place(new Border { Name = "printed_second_type", Child = SemanticIcons.EnergyDisc(other) }, _parts.Boxes["dualType2"]);
            Place(new PartLayer(disc) { Name = "part_type_disc_1" }, Disc(_parts.Boxes["dualType1"]));
            Place(new Border { Name = "printed_first_type", Child = SemanticIcons.EnergyDisc(Type) }, _parts.Boxes["dualType1"]);
        }
        else if (!IsBoard) Place(SemanticIcons.EnergyDisc(Type), _parts.Boxes["type"]);

        string stageKey = "stage-" + face.Stage.ToLowerInvariant();
        Fit("stage", ClientContent.HasText(SceneText.Locale(spanish), stageKey) ? SceneText.T(spanish, stageKey) : face.Stage);
        bool mega = face.Traits.Contains("mega-ex"), ex = mega || face.Traits.Contains("ex");
        // The board card prints no HP: the board draws the HP left live over the card.
        if (!IsBoard) Hp(card, face, spanish, mega);
        // The name fills the construction files' Name Label box: tall letters touch its top, low letters its bottom, and a long name is
        // narrowed so nothing passes its right edge. An ex or Mega ex Pokémon drops "ex" from its name for the ex icon, which sits as far
        // right as it can, at its fixed spot after the box.
        NameLabel(mega ? "megaName" : "name", ex ? WithoutEx(face.Name) : face.Name);
        if (ex)
        {
            var piece = _parts.Pieces[mega ? "megaExIcon" : "exIcon"];
            var icon = _parts.Part(piece.File);
            Place(new PartLayer(icon) { Name = mega ? "part_mega_ex_icon" : "part_ex_icon" }, new Rect(piece.At.X, piece.At.Y, icon.PixelSize.Width, icon.PixelSize.Height));
        }
        if (IsBoard)
        {
            Fit("weaknessLabel", SceneText.T(spanish, "weakness-short"));
            Weakness(face);
            Fit("retreatLabel", SceneText.T(spanish, "retreat-short"));
            Retreat(face);
            return;
        }
        // A Pokémon that evolves: the octagon (for the previous Pokémon's picture, later) and the bar with "Evolves from …" over the art frame.
        if (face.EvolvesFrom is { Length: > 0 } from)
        {
            var piece = _parts.Part(_parts.Evolves.File);
            Place(new PartLayer(piece) { Name = "part_evolves" }, new Rect(_parts.Evolves.At.X, _parts.Evolves.At.Y, piece.PixelSize.Width, piece.PixelSize.Height));
            Fit("evolves", SceneText.T(spanish, "evolves-from") + from, name: "printed_evolves", halo: _outlined);
        }

        Fit("weaknessLabel", SceneText.T(spanish, "weakness-short"));
        Weakness(face);
        Fit("retreatLabel", SceneText.T(spanish, "retreat-short"));
        Retreat(face);
        if (mega)
        {
            // The Mega banner over the art's top right names the Pokémon this one is the Mega-Evolved form of.
            var piece = _parts.Pieces["megaBanner"];
            var banner = _parts.Part(piece.File);
            Place(new PartLayer(banner) { Name = "part_mega_banner" }, new Rect(piece.At.X, piece.At.Y, banner.PixelSize.Width, banner.PixelSize.Height));
            Outlined("megaBannerTop", SceneText.T(spanish, "mega-evolved-form-of"), null, "printed_mega_form");
            Outlined("megaBannerName", MegaBase(face.Name), null, "printed_mega_base");
        }
        if (ex)
        {
            // The rule banner at the bottom, in the card's language.
            string rule = mega ? "megaExRule" : "exRule", key = mega ? "mega-ex-rule" : "ex-rule";
            var piece = _parts.Pieces[rule];
            var banner = _parts.Part(piece.File);
            Place(new PartLayer(banner) { Name = "part_" + key }, new Rect(piece.At.X, piece.At.Y, banner.PixelSize.Width, banner.PixelSize.Height));
            Fit(rule + "Label", SceneText.T(spanish, key + "-label"), name: "printed_rule_label");
            Fit(rule + "Text", SceneText.T(spanish, key + "-text"), name: "printed_rule_text");
        }
        // A tag's label lies over the art's top right.
        foreach (var tag in tags)
        {
            var label = _parts.Part(tag.File);
            Place(new PartLayer(label) { Name = "part_tag" }, new Rect(tag.At.X, tag.At.Y, label.PixelSize.Width, label.PixelSize.Height));
        }
        if (!string.IsNullOrWhiteSpace(artist)) Credit(artist, spanish);

        FitRows(face, spanish);
    }

    /// <summary>What the card's tags add to it, in the card's order.</summary>
    private static CardPartTag[] Tags(CardFacePresentation face, CardParts parts) =>
        [.. face.Traits.Select(trait => parts.Tags.GetValueOrDefault(trait)).OfType<CardPartTag>()];

    /// <summary>Nothing of a layer left of the tag's blend, all of it right of the blend.</summary>
    private static LinearGradientBrush Fade(CardPartTag tag) => new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Colors.Transparent, tag.BlendFrom), new GradientStop(Colors.White, tag.BlendTo) },
    };

    // ---- Trainers ----

    /// <summary>"item", "supporter", "tool" or "stadium" for a Trainer printed from its kind's template; null for anything else.</summary>
    public static string? TrainerKind(CardFacePresentation? face) =>
        face is { PrintedHp: null, Types.Length: 0 } && face.Stage.ToLowerInvariant() is var kind && kind is "item" or "supporter" or "tool" or "stadium" ? kind : null;

    /// <summary>True when this is a printed Trainer.</summary>
    public bool IsTrainer { get; private set; }
    /// <summary>True when this is the simplified board card.</summary>
    public bool IsBoard { get; private set; }

    /// <summary>The construction rectangle the art window sits on for this card.</summary>
    public static Rect ArtBox(CardPresentation card, CardParts? parts = null) =>
        (parts ?? CardParts.Default).Boxes[TrainerKind(card.Face) != null ? "trainerArt" : "art"];

    /// <summary>
    /// The printed Trainer: its kind's template, the kind in its colour with a white outline and "TRAINER" on the top bar, the name on
    /// the bar below, the card's effect centred in the text box and the kind's rule in the coloured box, both justified, and the credit.
    /// </summary>
    private void Trainer(CardFacePresentation face, string kind, bool spanish, string? artist)
    {
        IsTrainer = true;
        var look = _parts.Trainer;
        var template = _parts.Part(look.Templates[kind]);
        Place(new PartLayer(template) { Name = "part_trainer_" + kind }, new Rect(_parts.Size));
        Outlined("trainerType", SceneText.T(spanish, "trainer-label-" + kind), null, "printed_trainer_kind", new SolidColorBrush(look.Kinds[kind]));
        Fit("trainerSuper", SceneText.T(spanish, "trainer-supertype"), name: "printed_trainer_super");
        Fit("trainerName", face.Name, name: "printed_name");
        var effect = Prose(face.RulesText, _parts.Boxes["trainerEffect"], look.Effect, spanish, "printed_effect");
        // The effect's size, against the rows' text size, so the face knows when it is too small to read on screen.
        RowsScale = effect.Size / _parts.Rows.Text;
        RowsOverflow = effect.Overflow;
        Prose(SceneText.T(spanish, "trainer-rule-" + kind), _parts.Boxes["trainerRule"], look.Rule, spanish, "printed_rule_text");
        if (!string.IsNullOrWhiteSpace(artist)) Credit(artist, spanish);
    }

    /// <summary>
    /// A block of justified text, Energy words drawn as icons, at the largest size from the block's size down to its min that fits the
    /// box, centred in it from top to bottom. Text that does not fit at the min is cut at the box's bottom.
    /// </summary>
    private (double Size, bool Overflow) Prose(string text, Rect box, CardPartProse prose, bool spanish, string name)
    {
        var block = NewText("prose", "", new SolidColorBrush(prose.Ink), prose.Size);
        block.Name = name;
        block.TextWrapping = TextWrapping.Wrap;
        block.TextAlignment = TextAlignment.Justify;
        block.VerticalAlignment = VerticalAlignment.Top;
        double Height(double size)
        {
            block.FontSize = size;
            EnergyText.Fill(block, text, spanish);
            block.InvalidateMeasure();
            block.Measure(new Size(box.Width, double.PositiveInfinity));
            return block.DesiredSize.Height;
        }
        double low = prose.Min, high = prose.Size, size = high;
        if (Height(high) > box.Height)
        {
            for (int step = 0; step < 12; step++)
            {
                double mid = (low + high) / 2;
                if (Height(mid) <= box.Height) low = mid; else high = mid;
            }
            size = low;
        }
        double height = Height(size);
        bool overflow = height > box.Height + .5;
        var frame = new Border { Child = block, ClipToBounds = true, Name = name + "_box" };
        double top = overflow ? box.Y : box.Y + (box.Height - height) / 2;
        Place(frame, new Rect(box.X, top, box.Width, Math.Min(height, box.Height)));
        return (size, overflow);
    }

    private void Place(Control child, Rect rect)
    {
        _placed.Add((child, rect));
        Children.Add(child);
    }

    private static TextBlock NewText(string role, string text, IBrush ink, double size) => new()
    {
        Text = text, Foreground = ink, FontSize = size,
        FontFamily = role switch { "names" => ClientFonts.Names, "numbers" => ClientFonts.Numbers, _ => ClientFonts.Prose },
        FontWeight = role switch { "names" => ClientFonts.NamesWeight, "numbers" => ClientFonts.NumbersWeight, _ => ClientFonts.ProseWeight },
        TextWrapping = TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>Shrinks a one-line text from its size toward its min until it fits the width; past the min it ends in an ellipsis.</summary>
    private static void Shrink(TextBlock block, double width, double size, double min)
    {
        block.FontSize = size;
        block.Measure(Size.Infinity);
        while (block.DesiredSize.Width > width && block.FontSize > min)
        {
            block.FontSize = Math.Max(min, block.FontSize * .95);
            block.Measure(Size.Infinity);
        }
        if (block.DesiredSize.Width > width) block.TextTrimming = TextTrimming.CharacterEllipsis;
    }

    /// <summary>A text slot from card-parts.json, shrunk to fit its rectangle (or up to <paramref name="right"/>, when given) and aligned in it.</summary>
    private TextBlock Fit(string slotName, string text, double? right = null, IBrush? ink = null, string? name = null, bool halo = false)
    {
        var slot = _parts.Texts[slotName];
        var rect = slot.Rect;
        if (right is { } limit && slot.Align == "left") rect = rect.WithWidth(Math.Max(1, Math.Min(rect.Width, limit - rect.X)));
        TextBlock Build(bool copy)
        {
            // An outlined text is black, whatever the slot's own ink.
            var block = NewText(slot.Role, text, halo ? Brushes.Black : ink ?? Ink(slot), slot.Size);
            if (name != null && !copy) block.Name = name;
            if (slot.Bold) block.FontWeight = FontWeight.Bold;
            if (slot.Italic) block.FontStyle = FontStyle.Italic;
            Shrink(block, rect.Width, slot.Size, slot.Min);
            block.TextAlignment = slot.Align switch { "center" => TextAlignment.Center, "right" => TextAlignment.Right, _ => TextAlignment.Left };
            return block;
        }
        var built = Build(false);
        Place(halo ? Halo(copy => copy ? Build(true) : built) : built, rect);
        return built;
    }

    /// <summary>"HP" in small letters, then the printed HP, right-aligned in the HP slot. The HP left shows in the card's overlays, not here.</summary>
    private Rect Hp(CardPresentation card, CardFacePresentation face, bool spanish, bool mega)
    {
        var (row, rect) = HpRow(_parts, face, spanish, _ink);
        // A Mega ex prints its HP black with a white outline.
        Place(_outlined ? Halo(copy => HpRow(_parts, face, spanish, _ink, named: !copy).Row) : row, rect);
        return rect;
    }

    /// <summary>The part of the Full card, in its own units, that the printed HP and the type symbols take: what a live HP overlay has to cover.</summary>
    public static Rect HpAndType(CardFacePresentation face, bool spanish)
    {
        var parts = CardParts.Default;
        var rect = HpRow(parts, face, spanish, Brushes.Black).Rect;
        return SecondType(face) != null ? rect.Union(parts.Boxes["dualType1"]).Union(parts.Boxes["dualType2"]) : rect.Union(parts.Boxes["type"]);
    }

    /// <summary>A dual-type Pokémon's second type, or null: only a Pokémon printed with two different types has one.</summary>
    public static EnergyType? SecondType(CardFacePresentation face) =>
        face.Types.Length > 1 && face.Types[1] != face.Types[0] ? face.Types[1] : null;

/// <summary>How far left a dual-type Pokémon's HP moves: its first symbol's disc starts that much before the single symbol's.</summary>
    private static double SecondTypeShift(CardParts parts) => parts.Boxes["type"].X - parts.Boxes["dualType1"].X;

    /// <summary>
    /// The part of a layer placed at <paramref name="at"/> right of the dividing line, in the layer's own units, minus anything the layer
    /// already had cut out. <paramref name="line"/> is the construction files' line as a box: it runs from the box's top right corner to
    /// its bottom left one (700, 0 to 203, 1040 on the Full card).
    /// </summary>
    private static Geometry SecondHalf(Rect line, Rect at, Geometry? cut)
    {
        var top = new Point(line.Right - at.X, line.Y - at.Y);
        var bottom = new Point(line.X - at.X, line.Bottom - at.Y);
        // Past the layer's edges the line goes on straight, so the right part always reaches the layer's right side.
        double Along(double y) => top.X + (bottom.X - top.X) * (y - top.Y) / (bottom.Y - top.Y);
        var half = new PolylineGeometry([new Point(Along(0), 0), new Point(at.Width, 0), new Point(at.Width, at.Height), new Point(Along(at.Height), at.Height)], true);
        return cut == null ? half : new CombinedGeometry(GeometryCombineMode.Intersect, half, cut);
    }

    /// <summary>
    /// A text with a white outline: copies of it in white, moved a little in eight directions, under the text itself. Energy icons in the
    /// copies are hidden, so only the letters are outlined.
    /// </summary>
    private static Control Halo(Func<bool, Control> make, double width = 2)
    {
        // make(true) builds a copy, without the names the text itself carries, so a search for a named part finds only the text.
        var panel = new Panel { Name = "printed_halo" };
        for (int i = 0; i < 8; i++)
        {
            var copy = make(true);
            foreach (var block in copy.GetLogicalDescendants().OfType<TextBlock>().Prepend(copy as TextBlock).OfType<TextBlock>())
            {
                block.Foreground = Brushes.White;
                foreach (var inline in block.Inlines ?? []) if (inline is InlineUIContainer { Child: { } icon }) icon.Opacity = 0;
            }
            double angle = i * Math.PI / 4;
            copy.RenderTransform = new TranslateTransform(Math.Cos(angle) * width, Math.Sin(angle) * width);
            panel.Children.Add(copy);
        }
        panel.Children.Add(make(false));
        return panel;
    }

    /// <summary>The name in the Name Label box (the name slot's rect), with the slot's ink and outline.</summary>
    private void NameLabel(string slotName, string text)
    {
        var slot = _parts.Texts[slotName];
        var typeface = new Typeface(ClientFonts.Names, slot.Italic ? FontStyle.Italic : FontStyle.Normal, slot.Bold ? FontWeight.Bold : ClientFonts.NamesWeight);
        // On an outlined card a name without an outline of its own takes the white one of the rest of its text.
        bool own = !slot.Outline.IsEmpty;
        Place(new NameText(text, typeface, Ink(slot), own ? OutlineBrush(slot) : _outlined ? Brushes.White : null, own ? slot.OutlineWidth : _outlined ? 3 : 0) { Name = "printed_name" }, slot.Rect);
    }

    /// <summary>
    /// A name drawn to fill its box: the tops of the tall letters (b, d, h, l) touch the box's top and the bottoms of the low letters (g, j,
    /// p, y) its bottom, outline included, at any name; a name too wide for the box is narrowed, never cut or moved past its right edge.
    /// </summary>
    public sealed class NameText(string text, Typeface typeface, IBrush fill, IBrush? stroke, double strokeWidth) : Control
    {
        private const double Probe = 100;
        public string Text => text;
        /// <summary>The font size at which the tall and low letters span the box's height, outline included.</summary>
        public double FontSizeFor(double height) => Probe * (height - 2 * strokeWidth) / Reference().Height;
        /// <summary>How much the name is narrowed to fit (1 when it fits).</summary>
        public double Narrowing { get; private set; } = 1;
        private Rect Reference() =>
            new FormattedText("bdfhklgjpqy", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, Probe, fill).BuildGeometry(default)!.Bounds;
        public override void Render(DrawingContext context)
        {
            var reference = Reference();
            double size = FontSizeFor(Bounds.Height), scale = size / Probe;
            var geometry = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, size, fill).BuildGeometry(default);
            if (geometry == null) return;
            var ink = geometry.Bounds;
            double room = Bounds.Width - 2 * strokeWidth, wide = ink.Right - Math.Min(0, ink.Left);
            Narrowing = wide > room ? room / wide : 1;
            var place = Matrix.CreateTranslation(-Math.Min(0, ink.Left), -reference.Top * scale) * Matrix.CreateScale(Narrowing, 1)
                * Matrix.CreateTranslation(strokeWidth, strokeWidth);
            using (context.PushTransform(place))
            {
                if (stroke != null && strokeWidth > 0) context.DrawGeometry(null, new Pen(stroke, strokeWidth * 2, lineJoin: PenLineJoin.Round), geometry);
                context.DrawGeometry(fill, null, geometry);
            }
        }
    }

    private static (Control Row, Rect Rect) HpRow(CardParts parts, CardFacePresentation face, bool spanish, IBrush ink, bool named = true)
    {
        var slot = parts.Texts["hp"];
        var label = NewText("numbers", SceneText.T(spanish, "hp"), ink, slot.Label);
        var value = NewText(slot.Role, (face.PrintedHp ?? 0).ToString(CultureInfo.InvariantCulture), ink, slot.Size);
        if (named) value.Name = "printed_hp";
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { label, value } };
        if (named) row.Name = "printed_hp_row";
        label.VerticalAlignment = VerticalAlignment.Bottom; label.Margin = new Thickness(0, 0, 0, slot.Size * .12);
        double scale = 1;
        row.Measure(Size.Infinity);
        while (row.DesiredSize.Width > slot.Rect.Width && slot.Size * scale > slot.Min)
        {
            scale *= .95; value.FontSize = slot.Size * scale; label.FontSize = slot.Label * scale;
            row.Measure(Size.Infinity);
        }
        double width = Math.Min(slot.Rect.Width, row.DesiredSize.Width);
        // A second type symbol takes the space at the HP slot's right end, so the HP moves left by as much.
        double right = SecondType(face) != null ? slot.Rect.Right - SecondTypeShift(parts) : slot.Rect.Right;
        var rect = new Rect(right - width, slot.Rect.Y, width, slot.Rect.Height);
        row.VerticalAlignment = VerticalAlignment.Center;
        return (row, rect);
    }

    /// <summary>"Illus." in bold italics, then the artist, under the weakness bar.</summary>
    private void Credit(string artist, bool spanish)
    {
        var slot = _parts.Texts["credit"];
        TextBlock Build(bool copy)
        {
            var block = NewText(slot.Role, "", _outlined ? Brushes.Black : Ink(slot), slot.Size);
            if (!copy) block.Name = "printed_credit";
            block.Inlines = [new Run(SceneText.T(spanish, "illustration-short")) { FontStyle = FontStyle.Italic, FontWeight = FontWeight.Bold, FontFamily = ClientFonts.Names },
                new Run(" " + artist)];
            block.Measure(Size.Infinity);
            while (block.DesiredSize.Width > slot.Rect.Width && block.FontSize > slot.Min) { block.FontSize = Math.Max(slot.Min, block.FontSize * .95); block.Measure(Size.Infinity); }
            if (block.DesiredSize.Width > slot.Rect.Width) block.TextTrimming = TextTrimming.CharacterEllipsis;
            return block;
        }
        Place(_outlined ? Halo(Build) : Build(false), slot.Rect.WithWidth(Math.Max(slot.Rect.Width, 0)));
    }

    /// <summary>A name without its trailing "ex" (the ex icon takes its place).</summary>
    public static string WithoutEx(string name) =>
        name.EndsWith(" ex", StringComparison.OrdinalIgnoreCase) ? name[..^3].TrimEnd() : name;

    /// <summary>The Pokémon a Mega ex is the Mega-Evolved form of: its name without "Mega", "ex" and an X or Y form letter.</summary>
    public static string MegaBase(string name)
    {
        string bare = WithoutEx(name);
        if (bare.StartsWith("Mega ", StringComparison.OrdinalIgnoreCase)) bare = bare[5..];
        if (bare.EndsWith(" X", StringComparison.Ordinal) || bare.EndsWith(" Y", StringComparison.Ordinal)) bare = bare[..^2];
        return bare.Trim();
    }

    /// <summary>
    /// A one-line text slot drawn with an outline round each letter (the slot's "outline"), shrunk to fit its rectangle or up to
    /// <paramref name="right"/>; returns where the text ends.
    /// </summary>
    private double Outlined(string slotName, string text, double? right, string name, IBrush? ink = null)
    {
        var slot = _parts.Texts[slotName];
        var rect = slot.Rect;
        if (right is { } limit) rect = rect.WithWidth(Math.Max(1, Math.Min(rect.Width, limit - rect.X)));
        var control = new OutlinedText(text, new Typeface(slot.Role switch { "names" => ClientFonts.Names, "numbers" => ClientFonts.Numbers, _ => ClientFonts.Prose },
            slot.Italic ? FontStyle.Italic : FontStyle.Normal, slot.Bold ? FontWeight.Bold : slot.Role switch { "names" => ClientFonts.NamesWeight, "numbers" => ClientFonts.NumbersWeight, _ => ClientFonts.ProseWeight }),
            slot.Size, ink ?? Ink(slot), OutlineBrush(slot), slot.OutlineWidth) { Name = name };
        while (control.TextWidth > rect.Width - slot.OutlineWidth && control.FontSize > slot.Min) control.FontSize = Math.Max(slot.Min, control.FontSize * .95);
        Place(control, rect);
        return rect.X + Math.Min(rect.Width, control.TextWidth + slot.OutlineWidth);
    }

    private static IBrush OutlineBrush(CardPartText slot)
    {
        if (slot.Outline.Length < 2) return new SolidColorBrush(slot.Outline.IsEmpty ? Colors.Black : slot.Outline[0]);
        var brush = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Absolute), EndPoint = new RelativePoint(slot.Rect.Width, 0, RelativeUnit.Absolute) };
        for (int i = 0; i < slot.Outline.Length; i++) brush.GradientStops.Add(new GradientStop(slot.Outline[i], i / (slot.Outline.Length - 1d)));
        return brush;
    }

    /// <summary>Text drawn as its outline geometry: the outline first, then the fill over it.</summary>
    public sealed class OutlinedText(string text, Typeface typeface, double size, IBrush fill, IBrush stroke, double width) : Control
    {
        public double FontSize { get; set; } = size;
        public string Text => text;
        private FormattedText Format() => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, FontSize, fill);
        public double TextWidth => Format().WidthIncludingTrailingWhitespace;
        public override void Render(DrawingContext context)
        {
            var formatted = Format();
            var geometry = formatted.BuildGeometry(new Point(width / 2, (Bounds.Height - formatted.Height) / 2));
            if (geometry == null) return;
            if (width > 0) context.DrawGeometry(null, new Pen(stroke, width * 2, lineJoin: PenLineJoin.Round), geometry);
            context.DrawGeometry(fill, null, geometry);
        }
    }

    /// <summary>The printed Weakness: its type's icon on the dot, then the bonus.</summary>
    private void Weakness(CardFacePresentation face)
    {
        if (face.Weakness is not { } weak) return;
        var icons = _parts.Icons["weaknessIcons"];
        Place(SemanticIcons.EnergyDisc(weak), new Rect(icons.X(0, 1), icons.First.Y, icons.Size, icons.Size));
        if (face.WeaknessBonus is { } bonus) Fit("weaknessBonus", "+" + bonus.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>The printed Retreat Cost: icons fill the dots from left to right, and a cost of 0 shows none.</summary>
    private void Retreat(CardFacePresentation face)
    {
        var icons = _parts.Icons["retreatIcons"];
        int cost = Math.Clamp(face.RetreatCost ?? 0, 0, icons.Count);
        for (int i = 0; i < cost; i++)
            Place(SemanticIcons.EnergyDisc(EnergyType.Colorless), new Rect(icons.X(i, cost), icons.First.Y, icons.Size, icons.Size));
    }

    /// <summary>
    /// Lays out the ability and the attacks at their full text size and, when they do not fit above the bars, finds the largest text scale
    /// (to a hundredth, never below minScale) at which they do. Past minScale the end is cut and <see cref="RowsOverflow"/> is set.
    /// </summary>
    private void FitRows(CardFacePresentation face, bool spanish)
    {
        var rows = _parts.Rows;
        bool Fits(double scale, out List<(Control, Rect)> built) => Rows(face, spanish, scale, out built) <= rows.Bottom + .5;
        double best = 1;
        if (!Fits(1, out var placed))
        {
            double low = rows.MinScale, high = 1;
            if (!Fits(low, out placed)) RowsOverflow = true;
            else
            {
                while (high - low > .01)
                {
                    double middle = (low + high) / 2;
                    if (Fits(middle, out _)) low = middle; else high = middle;
                }
                Fits(low, out placed);
            }
            best = low;
        }
        RowsScale = best;
        // Everything from the art frame's bottom to the bars, clipped there so cut rows never run over the bars.
        var area = new Rect(0, rows.ArtBottom, _parts.Size.Width, rows.Bottom - rows.ArtBottom);
        var panel = new Absolute { ClipToBounds = true, Name = "printed_rows" };
        foreach (var (child, rect) in placed) panel.Add(child, rect.Translate(new Vector(-area.X, -area.Y)));
        Place(panel, area);
    }

    /// <summary>
    /// Builds the ability and attacks at a text scale, in construction pixels, and returns how far down they reach. The Ability plate and
    /// name sit at their fixed slots with the text under them; the attacks are centred between the end of the ability (or the art frame)
    /// and the bars. Names, damage and costs keep their size; only the ability and attack text scale.
    /// </summary>
    private double Rows(CardFacePresentation face, bool spanish, double scale, out List<(Control, Rect)> placed)
    {
        var rows = _parts.Rows;
        var list = placed = [];
        double textWidth = rows.TextRight - rows.TextLeft;
        TextBlock Prose(string text)
        {
            var block = NewText("prose", "", _ink, rows.Text * scale);
            EnergyText.Fill(block, text, spanish);
            block.TextWrapping = TextWrapping.Wrap; block.VerticalAlignment = VerticalAlignment.Top;
            block.Measure(new Size(textWidth, double.PositiveInfinity));
            return block;
        }
        TextBlock Slot(string slotName, string text, double width, string? name = null)
        {
            var slot = _parts.Texts[slotName];
            var block = NewText(slot.Role, text, _outlined && slotName != "abilityTag" ? Brushes.Black : Ink(slot), slot.Size);
            if (name != null) block.Name = name;
            if (slot.Italic) block.FontStyle = FontStyle.Italic;
            if (slot.Bold) block.FontWeight = FontWeight.Bold;
            Shrink(block, width, slot.Size, slot.Min);
            block.TextAlignment = slot.Align switch { "center" => TextAlignment.Center, "right" => TextAlignment.Right, _ => TextAlignment.Left };
            return block;
        }
        // The ability: plate and name at their slots, text below. A second ability (none are printed yet) follows the first's text.
        double end = rows.ArtBottom, plateTop = _parts.Ability.At.Y;
        var plate = _parts.Part(_parts.Ability.File);
        foreach (var ability in face.Abilities)
        {
            double shift = plateTop - _parts.Ability.At.Y;
            list.Add((new PartLayer(plate) { Name = "part_ability" }, new Rect(_parts.Ability.At.X, plateTop, plate.PixelSize.Width, plate.PixelSize.Height)));
            var tag = _parts.Texts["abilityTag"].Rect.Translate(new Vector(0, shift));
            list.Add((Slot("abilityTag", SceneText.T(spanish, "ability"), tag.Width), tag));
            var nameRect = _parts.Texts["abilityName"].Rect.Translate(new Vector(0, shift));
            list.Add((_outlined ? Halo(copy => Slot("abilityName", ability.Name, nameRect.Width, copy ? null : "printed_ability_name")) : Slot("abilityName", ability.Name, nameRect.Width, "printed_ability_name"), nameRect));
            end = Math.Max(tag.Bottom, nameRect.Bottom);
            if (!string.IsNullOrWhiteSpace(ability.Text))
            {
                var text = Prose(ability.Text);
                double top = rows.AbilityTextTop + shift;
                list.Add((_outlined ? Halo(copy => copy ? Prose(ability.Text) : text) : text, new Rect(rows.TextLeft, top, textWidth, text.DesiredSize.Height)));
                end = top + text.DesiredSize.Height;
            }
            plateTop = end + rows.Gap;
        }

        // The attacks, measured first so the block can be centred.
        var cost = _parts.AttackCost;
        var costPlate = _parts.Part(cost.File);
        var nameSlot = _parts.Texts["attackName"];
        var damageSlot = _parts.Texts["attackDamage"];
        double head = nameSlot.Rect.Height;
        var blocks = new List<(CardRowPresentation Attack, TextBlock? Text, double Height)>();
        foreach (var attack in face.Attacks)
        {
            var text = string.IsNullOrWhiteSpace(attack.Text) ? null : Prose(attack.Text);
            blocks.Add((attack, text, head + (text == null ? 0 : rows.Below + text.DesiredSize.Height)));
        }
        double top0 = face.Abilities.Length > 0 ? end + rows.Gap : rows.ArtBottom;
        double total = blocks.Sum(b => b.Height) + rows.Gap * Math.Max(0, blocks.Count - 1);
        double y = top0 + Math.Max(0, (rows.Bottom - top0 - total) / 2);
        bool halo = _outlined;
        foreach (var (attack, text, height) in blocks)
        {
            // Printed values only: what an effect changes shows in the card's overlays when it is tapped.
            var shown = attack.Cost;
            double nameX = nameSlot.Rect.X;
            if (shown.Length > 0)
            {
                int slots = Math.Min(shown.Length, cost.IconCount);
                double width = cost.Width(slots);
                var plateRect = new Rect(cost.X, y + (head - costPlate.PixelSize.Height) / 2, width, costPlate.PixelSize.Height);
                list.Add((new PlateSlice(costPlate, width - cost.Cap, cost.Cap) { Name = "part_attack_cost" }, plateRect));
                // More Energy than the plate holds close up on it.
                double step = shown.Length <= cost.IconCount ? cost.IconStep : cost.IconStep * (cost.IconCount - 1) / (shown.Length - 1);
                for (int i = 0; i < shown.Length; i++)
                {
                    var icon = SemanticIcons.EnergyDisc(shown[i]);
                    ToolTip.SetTip(icon, shown[i].ToString());
                    list.Add((icon, new Rect(plateRect.X + cost.IconOffset.X + i * step, plateRect.Y + cost.IconOffset.Y, cost.IconSize, cost.IconSize)));
                }
                nameX = Math.Max(nameX, plateRect.Right + rows.Gap);
            }
            double right = damageSlot.Rect.Right;
            if (attack.PrintedDamageText is { } damage)
            {
                TextBlock Value()
                {
                    var block = NewText("numbers", damage, _ink, damageSlot.Size);
                    Shrink(block, damageSlot.Rect.Width - 16, damageSlot.Size, damageSlot.Min);
                    return block;
                }
                var value = Value();
                double w = value.DesiredSize.Width;
                list.Add((halo ? Halo(copy => copy ? Value() : value) : value, new Rect(right - w, y, w, head)));
                right -= w + 12;
            }
            double nameWidth = Math.Max(40, right - nameX);
            var name = Slot("attackName", attack.Name, nameWidth);
            list.Add((halo ? Halo(copy => copy ? Slot("attackName", attack.Name, nameWidth) : name) : name, new Rect(nameX, y, nameWidth, head)));
            if (text != null) list.Add((halo ? Halo(copy => copy ? Prose(attack.Text!) : text) : text, new Rect(rows.TextLeft, y + head + rows.Below, textWidth, text.DesiredSize.Height)));
            y += height + rows.Gap;
        }
        return Math.Max(end, top0 + total);
    }

    /// <summary>The ink of a text slot: the plate ink, its own colour, or the type's ink.</summary>
    private IBrush Ink(CardPartText slot) => slot.Ink switch
    {
        null => _ink,
        "plate" => _plateInk,
        var colour => new SolidColorBrush(Color.Parse(colour)),
    };

    /// <summary>The attack cost plate, cut after its last Energy and closed with its own right edge.</summary>
    private sealed class PlateSlice(Bitmap plate, double body, double cap) : Control
    {
        public override void Render(DrawingContext context)
        {
            double h = Bounds.Height, full = plate.Size.Width;
            context.DrawImage(plate, new Rect(0, 0, body, plate.Size.Height), new Rect(0, 0, body, h));
            context.DrawImage(plate, new Rect(full - cap, 0, cap, plate.Size.Height), new Rect(body, 0, cap, h));
        }
    }

    /// <summary>Children placed at fixed rectangles, as the card itself places them.</summary>
    private sealed class Absolute : Panel
    {
        private readonly List<(Control Child, Rect Rect)> _placed = [];
        public void Add(Control child, Rect rect) { _placed.Add((child, rect)); Children.Add(child); }
        protected override Size MeasureOverride(Size availableSize)
        {
            foreach (var (child, rect) in _placed) child.Measure(rect.Size);
            return default;
        }
        protected override Size ArrangeOverride(Size finalSize)
        {
            foreach (var (child, rect) in _placed) child.Arrange(rect);
            return finalSize;
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var (child, rect) in _placed) child.Measure(rect.Size);
        return _parts.Size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var (child, rect) in _placed) child.Arrange(rect);
        return _parts.Size;
    }

    /// <summary>One construction part, drawn from the parts' own pixels (CardParts keeps them for as long as a bake needs them).</summary>
    private sealed class PartLayer(Bitmap part) : Control
    {
        public override void Render(DrawingContext context) => context.DrawImage(part, new Rect(part.Size), new Rect(Bounds.Size));
    }

    /// <summary>
    /// The printed card's text in reading order, for screen readers and anything else that reads the face as text: the baked picture
    /// carries no text of its own.
    /// </summary>
    public static string Describe(CardPresentation card, bool spanish)
    {
        var face = card.Face!;
        var lines = new List<string>();
        if (TrainerKind(face) is { } kind)
        {
            lines.Add(face.Name + ". " + SceneText.T(spanish, "trainer-label-" + kind) + ". " + SceneText.T(spanish, "trainer-supertype") + ".");
            if (!string.IsNullOrWhiteSpace(face.RulesText)) lines.Add(CardMarkup.Plain(face.RulesText));
            lines.Add(SceneText.T(spanish, "trainer-rule-" + kind));
            return string.Join("\n", lines.Select(l => l.Trim()));
        }
        string stageKey = "stage-" + face.Stage.ToLowerInvariant();
        string stage = ClientContent.HasText(SceneText.Locale(spanish), stageKey) ? SceneText.T(spanish, stageKey) : face.Stage;
        lines.Add(face.Name + ". " + stage + ". " + SceneText.T(spanish, "hp") + " " + (face.PrintedHp ?? 0).ToString(CultureInfo.InvariantCulture) + ".");
        foreach (var tag in face.Traits.Where(CardParts.Default.Tags.ContainsKey)) lines.Add(SceneText.T(spanish, "tag-" + tag) + ".");
        if (face.EvolvesFrom is { Length: > 0 } from) lines.Add(SceneText.T(spanish, "evolves-from") + from + ".");
        foreach (var ability in face.Abilities) lines.Add(SceneText.T(spanish, "ability") + ": " + ability.Name + ". " + CardMarkup.Plain(ability.Text));
        foreach (var attack in face.Attacks)
            lines.Add(attack.Name + (attack.PrintedDamageText is { } damage ? " " + damage : "") + ". " + CardMarkup.Plain(attack.Text));
        if (face.Weakness is { } weak) lines.Add(SceneText.T(spanish, "weakness-short") + ": " + SceneText.Energy(weak, spanish)
            + (face.WeaknessBonus is { } bonus ? " +" + bonus.ToString(CultureInfo.InvariantCulture) : "") + ".");
        lines.Add(SceneText.T(spanish, "retreat-short") + ": " + (face.RetreatCost ?? 0).ToString(CultureInfo.InvariantCulture) + ".");
        if (face.Traits.Contains("mega-ex")) lines.Add(SceneText.T(spanish, "mega-ex-rule-label") + ": " + SceneText.T(spanish, "mega-ex-rule-text"));
        else if (face.Traits.Contains("ex")) lines.Add(SceneText.T(spanish, "ex-rule-label") + ": " + SceneText.T(spanish, "ex-rule-text"));
        return string.Join("\n", lines.Select(l => l.Trim()));
    }

    /// <summary>
    /// Everything this card prints, as one string: two cards with the same key bake to the same pixels. Only printed values are in it, so
    /// every copy of a card shares one bake however the match changes it.
    /// </summary>
    public static string Key(CardPresentation card, bool spanish, string? artist = null)
    {
        var face = card.Face!;
        var key = new StringBuilder(256);
        void Add(object? value) => key.Append(Convert.ToString(value, CultureInfo.InvariantCulture)).Append('\u001f');
        Add(spanish ? "es" : "en"); Add(artist); Add(card.DefinitionKey); Add(face.Name); Add(face.Stage); Add(face.PrintedHp);
        Add(string.Join(",", face.Types)); Add(face.EvolvesFrom); Add(face.Weakness); Add(face.WeaknessBonus); Add(face.RetreatCost);
        Add(string.Join(",", face.Traits)); Add(face.Kind); Add(face.RulesText);
        foreach (var row in face.Abilities.Concat(face.Attacks))
        {
            Add(row.Name); Add(row.Text); Add(string.Join(",", row.Cost)); Add(row.PrintedDamageText);
        }
        return key.ToString();
    }
}

/// <summary>A baked printed card and what its rows needed: the shared bitmap is held by leases and let go when none is left.</summary>
public sealed class PrintedBake
{
    internal PrintedBake(string key, Bitmap bitmap, double rowsScale, bool rowsOverflow, EnergyType type)
    {
        Key = key; Bitmap = bitmap; RowsScale = rowsScale; RowsOverflow = rowsOverflow; Type = type;
        Bytes = (long)bitmap.PixelSize.Width * bitmap.PixelSize.Height * 4;
    }
    public string Key { get; }
    public Bitmap Bitmap { get; }
    public double RowsScale { get; }
    public bool RowsOverflow { get; }
    public EnergyType Type { get; }
    public long Bytes { get; }
    internal int Leases;
    internal bool Evicted;
    internal bool Disposed;
    internal long LastUse;
}

/// <summary>
/// Bakes printed cards and keeps them. A card is drawn once at the construction size (745 x 1040), scaled down once to the width the
/// screen shows it at (rounded up to card-parts.json's widthStep, never above the construction size) and only the scaled copy is kept.
/// Bakes are kept up to the bake budget, least recently used first out; one still on screen is never let go. At the start of a match,
/// and whenever new cards come into view, <see cref="Prebake"/> bakes them one at a time while the app is idle, so opening a card
/// rarely waits. The decoded parts are let go when the queue is empty.
/// <para>
/// Every bake's pixels, and the full-size drawing while a card is baked, are charged to the process ledger (<see cref="ResourceManager"/>)
/// under <see cref="ResourceOwner.PrintedBakes"/> and released when the bitmap is let go (Milestone 4 B5). A prebake is skipped when it does
/// not fit the combined budget (a face that needs it bakes it then); a bake a face waits for is always made, after the other owners are asked
/// to give back what they hold idle. The other owners may ask the bakes to let go of ones no face holds.
/// </para>
/// </summary>
public static class PrintedCards
{
    private static ResourceLedger Ledger => ResourceManager.Ledger;
    private static IDisposable? _reclaimer;
    private static int _baking;
    /// <summary>True while a card is being drawn or bakes are queued: the card parts are in use and must not be let go.</summary>
    internal static bool Busy => _baking > 0 || _draining;
    /// <summary>How many prebakes were skipped because they did not fit the combined budget (checks and reports).</summary>
    public static int PrebakesSkipped { get; private set; }

    /// <summary>Lets the other owners ask for bakes no face holds, least recently used first. UI thread only; elsewhere it trims later.</summary>
    private static void Attach()
    {
        _reclaimer ??= Ledger.RegisterReclaimer(ResourceOwner.PrintedBakes, wanted =>
        {
            if (!Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.Post(() => Evict(wanted), DispatcherPriority.Background);
                return 0;
            }
            return _baking > 0 ? 0 : Evict(wanted);
        });
    }

    /// <summary>Lets go of the least recently used bakes no face holds until <paramref name="wanted"/> bytes are let go; returns the bytes.</summary>
    private static long Evict(long wanted)
    {
        long freed = 0;
        foreach (var bake in Bakes.Values.Where(b => b.Leases == 0 && b.Key != _fetched).OrderBy(b => Wanted.Contains(b.Key)).ThenBy(b => b.LastUse).ToArray())
        {
            if (freed >= wanted) break;
            Bakes.Remove(bake.Key); bake.Evicted = true; freed += bake.Bytes; Dispose(bake);
        }
        return freed;
    }

    /// <summary>Lets go of a bake's bitmap and its bytes in the ledger, once.</summary>
    private static void Dispose(PrintedBake bake)
    {
        if (bake.Disposed) return;
        bake.Disposed = true; bake.Bitmap.Dispose();
        Ledger.Release(ResourceOwner.PrintedBakes, bake.Bytes);
    }
    private static readonly Dictionary<string, PrintedBake> Bakes = new(StringComparer.Ordinal);
    private static readonly Queue<(CardPresentation Card, bool Spanish, int Width, string? Artist, bool Board)> Pending = new();
    /// <summary>The same for board cards, which go first: a card that was just drawn can be played at once, and travels only with its board picture.</summary>
    private static readonly Queue<(CardPresentation Card, bool Spanish, int Width, string? Artist, bool Board)> PendingBoards = new();
    /// <summary>What the table shown now is prebaked with, and its bytes: no more than the budget holds, or its cards would push each other out and be made over and over.</summary>
    private static readonly HashSet<string> Wanted = new(StringComparer.Ordinal);
    private static long _wantedBytes;
    /// <summary>
    /// The bake made last for a face that waits for it, until the face leases it in its next layout. It is never let go before that: the face would ask for it again,
    /// and it would be made and let go without end.
    /// </summary>
    private static string? _fetched;
    private static int Later => Pending.Count + PendingBoards.Count;
    /// <summary>Bakes a face on screen is waiting for: drained before the prebake queue.</summary>
    private static readonly Queue<(CardPresentation Card, bool Spanish, int Width, string? Artist, bool Board)> Urgent = new();
    private static readonly HashSet<string> Queued = new(StringComparer.Ordinal);
    /// <summary>What to call when a bake a face is waiting for is done, by bake id.</summary>
    private static readonly Dictionary<string, List<Action>> Waiters = new(StringComparer.Ordinal);
    private static long _pendingBytes;
    private static readonly List<int> BoardWidthList = [];
    private static bool _draining, _held;
    /// <summary>Nothing is baked while this is set, as on a device that is too slow for it; for checks.</summary>
    internal static bool Stalled { get; set; }
    /// <summary>
    /// While cards move, only what they need is baked: a bake takes the UI thread for up to a tenth of a second on a phone. The rest goes on when they have come to rest.
    /// </summary>
    internal static void Hold(bool held)
    {
        _held = held;
        if (!held && !_draining && Later > 0) { _draining = true; Dispatcher.UIThread.Post(Drain, DispatcherPriority.Background); }
    }
    private static long _clock;

    /// <summary>The widest pixel width a Full card was shown at; prebaking Full cards uses it. Board cards keep their own widths.</summary>
    public static int PreferredWidth { get; set; }
    /// <summary>
    /// The bake widths board cards were shown at, most recent last (an Active and a Bench slot differ, and so may the two halves): prebaking
    /// board cards bakes each card at each of them. At most <see cref="MaxBoardWidths"/> are kept.
    /// </summary>
    public static IReadOnlyList<int> BoardWidths => BoardWidthList;
    public const int MaxBoardWidths = 4;
    /// <summary>Notes a bake width a board card is shown at, for prebaking.</summary>
    public static void NoteBoardWidth(int width)
    {
        if (width <= 0) return;
        if (BoardWidthList.Remove(width) || BoardWidthList.Count < MaxBoardWidths) { BoardWidthList.Add(width); return; }
        BoardWidthList.RemoveAt(0); BoardWidthList.Add(width);
    }
    /// <summary>
    /// How many board cards were baked while a face was being laid out instead of in an idle moment; for checks, which require none: a
    /// board face waits for its bake (<see cref="TryLease"/>) so a table full of new cards never stalls layout.
    /// </summary>
    public static int BoardBakesInLayout { get; private set; }
    /// <summary>Bytes of baked cards held now.</summary>
    public static long HeldBytes => Bakes.Values.Sum(b => b.Bytes);
    public static int HeldCount => Bakes.Count;
    /// <summary>The most bake bytes held at once since start, counting the full-size drawing and its scaled copy while a card is baked.</summary>
    public static long PeakBytes { get; private set; }
    /// <summary>Starts the peak again from the bytes held now (checks only).</summary>
    internal static void ResetPeak() => PeakBytes = HeldBytes;
    /// <summary>The bake budget from card-parts.json.</summary>
    public static long BudgetBytes => CardParts.Default.BudgetBytes;
    /// <summary>How many cards have been baked since start; for checks.</summary>
    public static int BakeCount { get; private set; }

    /// <summary>True when the card is drawn as a printed card: a Pokémon, or an Item, Supporter, Tool or Stadium, with a face.</summary>
    public static bool Prints(CardPresentation? card) => card?.Face is { } face && (face.PrintedHp != null || face.Types.Length > 0 || PrintedCard.TrainerKind(face) != null);

    /// <summary>True when the card shows the simplified board card on the board: a Pokémon with a face, when card-parts.json has one.</summary>
    public static bool PrintsOnBoard(CardPresentation? card) =>
        CardParts.Default.HasBoard && card?.Face is { } face && (face.PrintedHp != null || face.Types.Length > 0) && PrintedCard.TrainerKind(face) == null;

    /// <summary>The artist an artwork credit names ("Illustration by …" gives what follows), or null.</summary>
    public static string? Artist(ArtworkSource? art)
    {
        string credit = art?.Credit?.Trim() ?? "";
        const string prefix = "Illustration by ";
        if (credit.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) credit = credit[prefix.Length..].Trim();
        return credit.Length == 0 ? null : credit;
    }

    /// <summary>The bake width for a card shown <paramref name="pixels"/> wide.</summary>
    public static int Bucket(double pixels)
    {
        var parts = CardParts.Default;
        int step = parts.WidthStep, max = (int)parts.Size.Width;
        int width = (int)Math.Ceiling(Math.Max(1, pixels) / step) * step;
        return Math.Clamp(width, step, max);
    }

    private static string Id(string key, int width, bool board) => (board ? "board\u001e" : "") + width.ToString(CultureInfo.InvariantCulture) + "\u001e" + key;

    /// <summary>The construction a card is baked from: the Full card, or the simplified board card.</summary>
    public static CardParts Parts(bool board) => board ? CardParts.Default.Board : CardParts.Default;

    /// <summary>
    /// A lease on the baked card at this width, baking it now when it is not held; <paramref name="board"/> asks for the simplified board
    /// card. Release it with <see cref="Release"/>.
    /// </summary>
    public static PrintedBake Lease(CardPresentation card, bool spanish, int width, string? artist = null, bool board = false)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (board && !Bakes.ContainsKey(Id(PrintedCard.Key(card, spanish, artist), width, board))) BoardBakesInLayout++;
        var bake = Get(card, spanish, width, artist, board);
        bake.Leases++;
        if (bake.Key == _fetched) _fetched = null;
        bake.LastUse = ++_clock;
        Trim();
        // The parts were decoded for this bake; let them go once the app is idle, unless prebaking still needs them.
        if (!_draining) { _draining = true; Dispatcher.UIThread.Post(Drain, DispatcherPriority.Background); }
        return bake;
    }

    /// <summary>
    /// A lease on the baked card when it is held now; otherwise null, and the bake is queued ahead of prebaking and baked in the app's next
    /// idle moment, after which <paramref name="ready"/> is called (on the UI thread) so the face can lease it. Board faces use this, so
    /// laying out a table of new cards never bakes them all at once.
    /// </summary>
    public static PrintedBake? TryLease(CardPresentation card, bool spanish, int width, string? artist, bool board, Action ready)
    {
        Dispatcher.UIThread.VerifyAccess();
        string id = Id(PrintedCard.Key(card, spanish, artist), width, board);
        if (Bakes.ContainsKey(id)) return Lease(card, spanish, width, artist, board);
        if (!Waiters.TryGetValue(id, out var waiting)) Waiters[id] = waiting = [];
        if (!waiting.Contains(ready)) waiting.Add(ready);
        if (Queued.Add(id)) Urgent.Enqueue((card, spanish, width, artist, board));
        else if (!Urgent.Any(u => Id(PrintedCard.Key(u.Card, u.Spanish, u.Artist), u.Width, u.Board) == id))
            Urgent.Enqueue((card, spanish, width, artist, board)); // queued for prebaking: wanted now, so it goes first (the later copy finds it baked)
        if (!_draining) { _draining = true; Dispatcher.UIThread.Post(Drain, DispatcherPriority.Background); }
        return null;
    }

    /// <summary>Stops waiting for a bake (a face that left the screen before it was done).</summary>
    public static void CancelWait(Action ready)
    {
        foreach (var list in Waiters.Values) list.Remove(ready);
    }

    public static void Release(PrintedBake bake)
    {
        Dispatcher.UIThread.VerifyAccess();
        bake.Leases = Math.Max(0, bake.Leases - 1);
        if (bake.Leases == 0 && bake.Evicted) Dispose(bake);
        else Trim();
    }

    private static PrintedBake Get(CardPresentation card, bool spanish, int width, string? artist, bool board)
    {
        string id = Id(PrintedCard.Key(card, spanish, artist), width, board);
        if (Bakes.TryGetValue(id, out var held)) { held.LastUse = ++_clock; return held; }
        var bake = Bake(card, spanish, width, id, artist, board);
        Bakes[id] = bake;
        return bake;
    }

    /// <summary>Draws the card at the construction size, then scales it down once to the bake width; the full-size drawing is let go.</summary>
    private static PrintedBake Bake(CardPresentation card, bool spanish, int width, string id, string? artist, bool board)
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        Attach();
        var parts = Parts(board);
        var size = parts.Size;
        long held = HeldBytes, fullBytes = (long)(int)size.Width * (int)size.Height * 4, scaledBytes = 0;
        // Charged before each bitmap is made and released if the bake fails, so the ledger always covers what exists.
        Ledger.Charge(ResourceOwner.PrintedBakes, fullBytes);
        RenderTargetBitmap? full = null, scaled = null;
        PrintedCard printed;
        _baking++;
        try
        {
            printed = new PrintedCard(card, spanish, parts, artist);
            printed.Measure(size); printed.Arrange(new Rect(size));
            full = new RenderTargetBitmap(new PixelSize((int)size.Width, (int)size.Height), new Vector(96, 96));
            full.Render(printed);
            BakeCount++;
            if (width < size.Width)
            {
                int height = (int)Math.Round(width * size.Height / size.Width);
                scaledBytes = (long)width * height * 4;
                Ledger.Charge(ResourceOwner.PrintedBakes, scaledBytes);
                scaled = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
                using (var context = scaled.CreateDrawingContext())
                using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
                    context.DrawImage(full, new Rect(size), new Rect(0, 0, width, height));
                PeakBytes = Math.Max(PeakBytes, held + fullBytes + scaledBytes);
                full.Dispose(); full = null;
                Ledger.Release(ResourceOwner.PrintedBakes, fullBytes);
            }
        }
        catch
        {
            full?.Dispose(); scaled?.Dispose();
            Ledger.Release(ResourceOwner.PrintedBakes, (full != null || scaled == null ? fullBytes : 0) + scaledBytes);
            throw;
        }
        finally { _baking--; }
        Bitmap result = scaled ?? (Bitmap)full!;
        PeakBytes = Math.Max(PeakBytes, held + fullBytes);
        var bake = new PrintedBake(id, result, printed.RowsScale, printed.RowsOverflow, printed.Type) { LastUse = ++_clock };
        Console.WriteLine($"PocketEngine.PrintedCard {{\"Card\":\"{card.DefinitionKey}\",\"Layout\":\"{(board ? "board" : "full")}\",\"Width\":{width},\"Milliseconds\":{System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds:0.0},\"HeldBytes\":{HeldBytes + bake.Bytes}}}");
        return bake;
    }

    /// <summary>Lets go of the least recently used bakes no one holds until the held bytes are within the budget.</summary>
    private static void Trim()
    {
        long budget = CardParts.Default.BudgetBytes, held = HeldBytes;
        if (held <= budget) return;
        Evict(held - budget);
    }

    /// <summary>
    /// Bakes these cards (Pokémon only) at the preferred width while the app is idle, one per idle moment, within the budget: no more are
    /// queued than the budget holds. <paramref name="board"/> bakes the simplified board card instead of the Full card.
    /// </summary>
    public static void Prebake(IEnumerable<CardPresentation> cards, bool spanish, int width, Func<CardPresentation, string?>? artist = null, bool board = false)
    {
        if (width <= 0) return;
        width = Bucket(width);
        var parts = Parts(board);
        // Full and board bakes share one budget: no more is queued than it holds, counting what is already queued.
        long each = Bytes(width, board);
        foreach (var card in cards)
        {
            if (!Prints(card) || board && !PrintsOnBoard(card)) continue;
            // Large cards that wait never keep a board card out: there are few of those, and each is wanted soon.
            if (!board && _pendingBytes + each > parts.BudgetBytes) break;
            string? by = artist?.Invoke(card);
            string id = Id(PrintedCard.Key(card, spanish, by), width, board);
            if (!Wanted.Contains(id))
            {
                if (_wantedBytes + each > parts.BudgetBytes) break;
                Wanted.Add(id); _wantedBytes += each;
            }
            if (Bakes.ContainsKey(id) || !Queued.Add(id)) continue;
            (board ? PendingBoards : Pending).Enqueue((card, spanish, width, by, board));
            _pendingBytes += each;
        }
        if (!_held && !_draining && Later > 0) { _draining = true; Dispatcher.UIThread.Post(Drain, DispatcherPriority.Background); }
    }

    /// <summary>The cards that are prebaked from here on are another table's: those of the one before go first when room is needed.</summary>
    public static void PrebakeAnew() { Wanted.Clear(); _wantedBytes = 0; }

    /// <summary>The bytes of the full-size drawing a bake is scaled from.</summary>
    private static long FullBytes(bool board) { var size = Parts(board).Size; return (long)(int)size.Width * (int)size.Height * 4; }

    /// <summary>The bytes a bake at this width holds.</summary>
    private static long Bytes(int width, bool board)
    {
        var size = Parts(board).Size;
        return (long)width * (int)Math.Round(width * size.Height / size.Width) * 4;
    }

    /// <summary>Bakes one queued card per idle moment, the ones a face on screen waits for first, then tells those faces.</summary>
    private static void Drain()
    {
        if (Stalled) { DispatcherTimer.RunOnce(Drain, TimeSpan.FromMilliseconds(20)); return; }
        bool urgent = Urgent.TryDequeue(out var next);
        if (urgent || !_held && (PendingBoards.TryDequeue(out next) || Pending.TryDequeue(out next)))
        {
            if (!urgent) _pendingBytes = Math.Max(0, _pendingBytes - Bytes(next.Width, next.Board));
            string id = Id(PrintedCard.Key(next.Card, next.Spanish, next.Artist), next.Width, next.Board);
            Queued.Remove(id);
            if (Waiters.TryGetValue(id, out var faces) && faces.Count > 0) _fetched = id;
            if (!urgent && !Bakes.ContainsKey(id) && !Ledger.Fits(ResourceOwner.PrintedBakes, FullBytes(next.Board) + Bytes(next.Width, next.Board)))
                PrebakesSkipped++; // a face that needs it bakes it then, asking the other owners for room
            else if (!Bakes.ContainsKey(id))
                try { Bakes[id] = Bake(next.Card, next.Spanish, next.Width, id, next.Artist, next.Board); Trim(); }
                catch (Exception error) when (error is InvalidOperationException or ArgumentException or IOException or InvalidDataException)
                { Console.WriteLine("PocketEngine.PrintedCard prebake failed: " + error.Message); }
            if (Waiters.Remove(id, out var waiting)) foreach (var ready in waiting) ready();
        }
        if (!_held && Later > 0 || Urgent.Count > 0) { Dispatcher.UIThread.Post(Drain, DispatcherPriority.Background); return; }
        _draining = false;
        CardParts.Default.ReleasePixels();
    }

    /// <summary>Waits for every queued prebake (checks only).</summary>
    public static int PendingCount => Later + Urgent.Count;

    /// <summary>Lets go of every bake no one holds (checks, and a change of language).</summary>
    public static void Clear()
    {
        foreach (var bake in Bakes.Values.Where(b => b.Leases == 0).ToArray()) { Bakes.Remove(bake.Key); bake.Evicted = true; Dispose(bake); }
        Pending.Clear(); PendingBoards.Clear(); Urgent.Clear(); Queued.Clear(); _pendingBytes = 0; _fetched = null; PrebakeAnew();
        // A face still waiting asks again when it is next laid out.
        var waiting = Waiters.Values.SelectMany(w => w).ToArray();
        Waiters.Clear();
        foreach (var ready in waiting) ready();
    }
}
