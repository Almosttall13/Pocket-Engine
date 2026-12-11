using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The printed Full Pokémon card, built the way the owner's construction file stacks it (card-parts.json): the background in the type's
/// colour, the card frame, the art frame, the stage plate, the white type disc and the type symbol, the weakness and retreat bars with
/// their icons, then the text (stage, name, HP, "evolves from", abilities and attacks, the bar labels). Text that does not
/// fit shrinks. It is laid out once at the construction size (745 x 1040) and baked into a bitmap by <see cref="PrintedCards"/>; the
/// art is not baked, because the art window draws it live from the artwork cache over the white box.
/// </summary>
public sealed class PrintedCard : Panel
{
    private readonly CardParts _parts;
    private readonly List<(Control Child, Rect Rect)> _placed = [];
    private readonly IBrush _ink, _plateInk;

    /// <summary>How much the ability and attack rows had to shrink to fit (1 when they fit at their full size).</summary>
    public double RowsScale { get; private set; } = 1;
    /// <summary>True when the rows did not fit even at their smallest size and the end of them is cut.</summary>
    public bool RowsOverflow { get; private set; }
    public CardPresentation Card { get; }
    public EnergyType Type { get; }

    public PrintedCard(CardPresentation card, bool spanish, CardParts? parts = null)
    {
        _parts = parts ?? CardParts.Default;
        Card = card;
        var face = card.Face ?? throw new ArgumentException("A printed card needs a card face.", nameof(card));
        Type = face.Types.Length > 0 ? face.Types[0] : EnergyType.Colorless;
        var look = _parts.Types[Type];
        _ink = new SolidColorBrush(look.Ink);
        _plateInk = new SolidColorBrush(_parts.PlateInk);
        Width = _parts.Size.Width; Height = _parts.Size.Height;
        Name = "printed_card";

        foreach (var layer in _parts.Layers)
        {
            var bitmap = layer.Tint ? _parts.Background(Type) : _parts.Layer(layer);
            Place(new PartLayer(bitmap) { Name = "part_" + layer.Name },
                new Rect(layer.At.X, layer.At.Y, bitmap.PixelSize.Width, bitmap.PixelSize.Height));
        }
        // The type symbol sits where the construction file's black dot was, on the white disc.
        Place(SemanticIcons.EnergyDisc(Type), _parts.Boxes["type"]);

        string stageKey = "stage-" + face.Stage.ToLowerInvariant();
        Fit("stage", ClientContent.HasText(SceneText.Locale(spanish), stageKey) ? SceneText.T(spanish, stageKey) : face.Stage);
        var hp = Hp(card, face, spanish);
        Fit("name", face.Name, right: hp.X - 14, name: "printed_name");
        // A Pokémon that evolves: the octagon (for the previous Pokémon's picture, later) and the bar with "Evolves from …" over the art frame.
        if (face.EvolvesFrom is { Length: > 0 } from)
        {
            var piece = _parts.Part(_parts.Evolves.File);
            Place(new PartLayer(piece) { Name = "part_evolves" }, new Rect(_parts.Evolves.At.X, _parts.Evolves.At.Y, piece.PixelSize.Width, piece.PixelSize.Height));
            Fit("evolves", SceneText.T(spanish, "evolves-from") + from, name: "printed_evolves");
        }

        Fit("weaknessLabel", SceneText.T(spanish, "weakness-short"));
        if (face.Weakness is { } weak)
        {
            var icons = _parts.Icons["weaknessIcons"];
            Place(SemanticIcons.EnergyDisc(weak), new Rect(icons.X(0, 1), icons.First.Y, icons.Size, icons.Size));
            if (face.WeaknessBonus is { } bonus) Fit("weaknessBonus", "+" + bonus.ToString(CultureInfo.InvariantCulture));
        }
        Fit("retreatLabel", SceneText.T(spanish, "retreat-short"));
        Retreat(face, spanish);

        FitRows(face, spanish);
    }

    private void Place(Control child, Rect rect)
    {
        _placed.Add((child, rect));
        Children.Add(child);
    }

    private TextBlock NewText(string role, string text, IBrush ink, double size) => new()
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
    private TextBlock Fit(string slotName, string text, double? right = null, IBrush? ink = null, string? name = null)
    {
        var slot = _parts.Texts[slotName];
        var block = NewText(slot.Role, text, ink ?? Ink(slot), slot.Size);
        if (name != null) block.Name = name;
        if (slot.Italic) block.FontStyle = FontStyle.Italic;
        var rect = slot.Rect;
        if (right is { } limit && slot.Align == "left") rect = rect.WithWidth(Math.Max(1, Math.Min(rect.Width, limit - rect.X)));
        Shrink(block, rect.Width, slot.Size, slot.Min);
        block.TextAlignment = slot.Align switch { "center" => TextAlignment.Center, "right" => TextAlignment.Right, _ => TextAlignment.Left };
        Place(block, rect);
        return block;
    }

    /// <summary>"HP" in small letters, then the remaining HP, right-aligned in the HP slot. A maximum an effect changed draws in the damage colour.</summary>
    private Rect Hp(CardPresentation card, CardFacePresentation face, bool spanish)
    {
        var slot = _parts.Texts["hp"];
        int maximum = card.MaxHp ?? face.PrintedHp ?? 0;
        bool changed = card.MaxHp is { } live && face.PrintedHp is { } printed && live != printed;
        var valueInk = changed ? new SolidColorBrush(CardTemplates.Default.Color("damage")) : _ink;
        var label = NewText("numbers", SceneText.T(spanish, "hp"), _ink, slot.Label);
        var value = NewText(slot.Role, Math.Max(0, maximum - card.Damage).ToString(CultureInfo.InvariantCulture), valueInk, slot.Size);
        value.Name = changed ? "printed_hp_changed" : "printed_hp";
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { label, value }, Name = "printed_hp_row" };
        label.VerticalAlignment = VerticalAlignment.Bottom; label.Margin = new Thickness(0, 0, 0, slot.Size * .12);
        double scale = 1;
        row.Measure(Size.Infinity);
        while (row.DesiredSize.Width > slot.Rect.Width && slot.Size * scale > slot.Min)
        {
            scale *= .95; value.FontSize = slot.Size * scale; label.FontSize = slot.Label * scale;
            row.Measure(Size.Infinity);
        }
        double width = Math.Min(slot.Rect.Width, row.DesiredSize.Width);
        var rect = new Rect(slot.Rect.Right - width, slot.Rect.Y, width, slot.Rect.Height);
        row.VerticalAlignment = VerticalAlignment.Center;
        Place(row, rect);
        return rect;
    }

    /// <summary>
    /// Retreat icons fill the dots from left to right; a cost of 0 shows none. A cost an effect in play changed sits on the "changed" pill
    /// (a changed cost of 0 shows "0" on it so the change is still seen).
    /// </summary>
    private void Retreat(CardFacePresentation face, bool spanish)
    {
        var icons = _parts.Icons["retreatIcons"];
        int cost = Math.Clamp(face.ShownRetreatCost ?? 0, 0, icons.Count);
        if (face.RetreatCostChanged)
        {
            var changed = CardTemplates.Default.Box("badgeChanged");
            double width = cost == 0 ? icons.Size * 1.4 : icons.X(cost - 1, cost) + icons.Size - icons.First.X;
            var pill = new Border
            {
                Background = new SolidColorBrush(changed.Fill), CornerRadius = new CornerRadius((icons.Size + 6) * changed.Radius), Name = "retreat_changed",
                Child = cost == 0 ? new TextBlock { Text = "0", Foreground = new SolidColorBrush(changed.Ink), FontFamily = ClientFonts.Numbers, FontWeight = ClientFonts.NumbersWeight,
                    FontSize = icons.Size * .8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } : null,
            };
            ToolTip.SetTip(pill, SceneText.T(spanish, "printed-retreat") + " " + (face.RetreatCost ?? 0).ToString(CultureInfo.InvariantCulture));
            Place(pill, new Rect(icons.First.X - 3, icons.First.Y - 3, width + 6, icons.Size + 6));
        }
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
        var changed = CardTemplates.Default.Box("badgeChanged");
        TextBlock Prose(string text)
        {
            var block = NewText("prose", text, _ink, rows.Text * scale);
            block.TextWrapping = TextWrapping.Wrap; block.VerticalAlignment = VerticalAlignment.Top;
            block.Measure(new Size(textWidth, double.PositiveInfinity));
            return block;
        }
        TextBlock Slot(string slotName, string text, double width, string? name = null)
        {
            var slot = _parts.Texts[slotName];
            var block = NewText(slot.Role, text, Ink(slot), slot.Size);
            if (name != null) block.Name = name;
            if (slot.Italic) block.FontStyle = FontStyle.Italic;
            Shrink(block, width, slot.Size, slot.Min);
            block.TextAlignment = slot.Align switch { "center" => TextAlignment.Center, "right" => TextAlignment.Right, _ => TextAlignment.Left };
            return block;
        }
        Border Pill(Control child, string name, string tip)
        {
            var pill = new Border { Background = new SolidColorBrush(changed.Fill), Child = child, Name = name };
            ToolTip.SetTip(pill, tip);
            return pill;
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
            list.Add((Slot("abilityName", ability.Name, nameRect.Width, "printed_ability_name"), nameRect));
            end = Math.Max(tag.Bottom, nameRect.Bottom);
            if (!string.IsNullOrWhiteSpace(ability.Text))
            {
                var text = Prose(ability.Text);
                double top = rows.AbilityTextTop + shift;
                list.Add((text, new Rect(rows.TextLeft, top, textWidth, text.DesiredSize.Height)));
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
        foreach (var (attack, text, height) in blocks)
        {
            var shown = attack.ShownCost;
            double nameX = nameSlot.Rect.X;
            if (shown.Length > 0)
            {
                int slots = Math.Min(shown.Length, cost.IconCount);
                double width = cost.Width(slots);
                var plateRect = new Rect(cost.X, y + (head - costPlate.PixelSize.Height) / 2, width, costPlate.PixelSize.Height);
                if (attack.CostChanged)
                {
                    var outline = Pill(new Control(), "attack_cost_changed", SceneText.T(spanish, "printed-cost") + " " + string.Join(", ", attack.Cost.Select(t => SceneText.Energy(t, spanish))));
                    outline.CornerRadius = new CornerRadius((plateRect.Height + 8) / 2);
                    list.Add((outline, plateRect.Inflate(4)));
                }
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
            else if (attack.CostChanged)
            {
                var zero = NewText("numbers", "0", new SolidColorBrush(changed.Ink), cost.IconSize * .8);
                zero.HorizontalAlignment = HorizontalAlignment.Center;
                var pill = Pill(zero, "attack_cost_changed", SceneText.T(spanish, "printed-cost") + " " + string.Join(", ", attack.Cost.Select(t => SceneText.Energy(t, spanish))));
                pill.CornerRadius = new CornerRadius(cost.IconSize / 2);
                list.Add((pill, new Rect(cost.X, y + (head - cost.IconSize) / 2, cost.IconSize * 1.4, cost.IconSize)));
            }
            double right = damageSlot.Rect.Right;
            if (attack.ShownDamage is { } damage)
            {
                var value = NewText("numbers", damage.ToString(CultureInfo.InvariantCulture), attack.DamageChanged ? new SolidColorBrush(changed.Ink) : _ink, damageSlot.Size);
                Shrink(value, damageSlot.Rect.Width - 16, damageSlot.Size, damageSlot.Min);
                double w = value.DesiredSize.Width + (attack.DamageChanged ? 20 : 0);
                Control control = value;
                if (attack.DamageChanged)
                {
                    value.HorizontalAlignment = HorizontalAlignment.Center;
                    var pill = Pill(value, "attack_damage_changed", SceneText.T(spanish, "printed-damage") + " " + (attack.PrintedDamage ?? 0).ToString(CultureInfo.InvariantCulture));
                    pill.CornerRadius = new CornerRadius(head * changed.Radius * .8);
                    control = pill;
                }
                list.Add((control, new Rect(right - w, y, w, head)));
                right -= w + 12;
            }
            var name = Slot("attackName", attack.Name, Math.Max(40, right - nameX));
            list.Add((name, new Rect(nameX, y, Math.Max(40, right - nameX), head)));
            if (text != null) list.Add((text, new Rect(rows.TextLeft, y + head + rows.Below, textWidth, text.DesiredSize.Height)));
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
        string stageKey = "stage-" + face.Stage.ToLowerInvariant();
        string stage = ClientContent.HasText(SceneText.Locale(spanish), stageKey) ? SceneText.T(spanish, stageKey) : face.Stage;
        int maximum = card.MaxHp ?? face.PrintedHp ?? 0;
        lines.Add(face.Name + ". " + stage + ". " + SceneText.T(spanish, "hp") + " " + Math.Max(0, maximum - card.Damage).ToString(CultureInfo.InvariantCulture) + ".");
        if (face.EvolvesFrom is { Length: > 0 } from) lines.Add(SceneText.T(spanish, "evolves-from") + from + ".");
        foreach (var ability in face.Abilities) lines.Add(SceneText.T(spanish, "ability") + ": " + ability.Name + ". " + ability.Text);
        foreach (var attack in face.Attacks)
            lines.Add(attack.Name + (attack.ShownDamage is { } damage ? " " + damage.ToString(CultureInfo.InvariantCulture) : "") + ". " + attack.Text);
        if (face.Weakness is { } weak) lines.Add(SceneText.T(spanish, "weakness-short") + ": " + SceneText.Energy(weak, spanish)
            + (face.WeaknessBonus is { } bonus ? " +" + bonus.ToString(CultureInfo.InvariantCulture) : "") + ".");
        lines.Add(SceneText.T(spanish, "retreat-short") + ": " + (face.ShownRetreatCost ?? 0).ToString(CultureInfo.InvariantCulture) + ".");
        return string.Join("\n", lines.Select(l => l.Trim()));
    }

    /// <summary>
    /// Everything this card prints, as one string: two cards with the same key bake to the same pixels. It holds the values in force
    /// (remaining and maximum HP, changed costs and damage), so a card whose values change is baked again.
    /// </summary>
    public static string Key(CardPresentation card, bool spanish)
    {
        var face = card.Face!;
        var key = new StringBuilder(256);
        void Add(object? value) => key.Append(Convert.ToString(value, CultureInfo.InvariantCulture)).Append('\u001f');
        Add(spanish ? "es" : "en"); Add(card.DefinitionKey); Add(face.Name); Add(face.Stage); Add(face.PrintedHp); Add(card.MaxHp); Add(card.Damage);
        Add(string.Join(",", face.Types)); Add(face.EvolvesFrom); Add(face.Weakness); Add(face.WeaknessBonus); Add(face.RetreatCost); Add(face.EffectiveRetreatCost);
        Add(string.Join(",", face.Traits));
        foreach (var row in face.Abilities.Concat(face.Attacks))
        {
            Add(row.Name); Add(row.Text); Add(string.Join(",", row.Cost)); Add(row.PrintedDamage);
            Add(row.EffectiveCost is { } live ? string.Join(",", live) : "-"); Add(row.EffectiveDamage);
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
    internal long LastUse;
}

/// <summary>
/// Bakes printed cards and keeps them. A card is drawn once at the construction size (745 x 1040), scaled down once to the width the
/// screen shows it at (rounded up to card-parts.json's widthStep, never above the construction size) and only the scaled copy is kept.
/// Bakes are kept up to the bake budget, least recently used first out; one still on screen is never let go. At the start of a match,
/// and whenever new cards come into view, <see cref="Prebake"/> bakes them one at a time while the app is idle, so opening a card
/// rarely waits. The decoded parts are let go when the queue is empty.
/// </summary>
public static class PrintedCards
{
    private static readonly Dictionary<string, PrintedBake> Bakes = new(StringComparer.Ordinal);
    private static readonly Queue<(CardPresentation Card, bool Spanish, int Width)> Pending = new();
    private static readonly HashSet<string> Queued = new(StringComparer.Ordinal);
    private static bool _draining;
    private static long _clock;

    /// <summary>The pixel width the last Full card was shown at; prebaking uses it.</summary>
    public static int PreferredWidth { get; set; }
    /// <summary>Bytes of baked cards held now.</summary>
    public static long HeldBytes => Bakes.Values.Sum(b => b.Bytes);
    public static int HeldCount => Bakes.Count;
    /// <summary>How many cards have been baked since start; for checks.</summary>
    public static int BakeCount { get; private set; }

    /// <summary>True when the card is drawn as a printed card: a Pokémon with a face.</summary>
    public static bool Prints(CardPresentation? card) => card?.Face is { } face && (face.PrintedHp != null || face.Types.Length > 0);

    /// <summary>The bake width for a card shown <paramref name="pixels"/> wide.</summary>
    public static int Bucket(double pixels)
    {
        var parts = CardParts.Default;
        int step = parts.WidthStep, max = (int)parts.Size.Width;
        int width = (int)Math.Ceiling(Math.Max(1, pixels) / step) * step;
        return Math.Clamp(width, step, max);
    }

    private static string Id(string key, int width) => width.ToString(CultureInfo.InvariantCulture) + "\u001e" + key;

    /// <summary>A lease on the baked card at this width, baking it now when it is not held. Release it with <see cref="Release"/>.</summary>
    public static PrintedBake Lease(CardPresentation card, bool spanish, int width)
    {
        Dispatcher.UIThread.VerifyAccess();
        var bake = Get(card, spanish, width);
        bake.Leases++;
        bake.LastUse = ++_clock;
        Trim();
        // The parts were decoded for this bake; let them go once the app is idle, unless prebaking still needs them.
        if (!_draining) { _draining = true; Dispatcher.UIThread.Post(Drain, DispatcherPriority.Background); }
        return bake;
    }

    public static void Release(PrintedBake bake)
    {
        Dispatcher.UIThread.VerifyAccess();
        bake.Leases = Math.Max(0, bake.Leases - 1);
        if (bake.Leases == 0 && bake.Evicted) bake.Bitmap.Dispose();
        else Trim();
    }

    private static PrintedBake Get(CardPresentation card, bool spanish, int width)
    {
        string id = Id(PrintedCard.Key(card, spanish), width);
        if (Bakes.TryGetValue(id, out var held)) { held.LastUse = ++_clock; return held; }
        var bake = Bake(card, spanish, width, id);
        Bakes[id] = bake;
        return bake;
    }

    /// <summary>Draws the card at the construction size, then scales it down once to the bake width; the full-size drawing is let go.</summary>
    private static PrintedBake Bake(CardPresentation card, bool spanish, int width, string id)
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        var parts = CardParts.Default;
        var printed = new PrintedCard(card, spanish, parts);
        var size = parts.Size;
        printed.Measure(size); printed.Arrange(new Rect(size));
        var full = new RenderTargetBitmap(new PixelSize((int)size.Width, (int)size.Height), new Vector(96, 96));
        full.Render(printed);
        BakeCount++;
        Bitmap result = full;
        if (width < size.Width)
        {
            int height = (int)Math.Round(width * size.Height / size.Width);
            var scaled = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
            using (var context = scaled.CreateDrawingContext())
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
                context.DrawImage(full, new Rect(size), new Rect(0, 0, width, height));
            full.Dispose();
            result = scaled;
        }
        var bake = new PrintedBake(id, result, printed.RowsScale, printed.RowsOverflow, printed.Type) { LastUse = ++_clock };
        Console.WriteLine($"PocketEngine.PrintedCard {{\"Card\":\"{card.DefinitionKey}\",\"Width\":{width},\"Milliseconds\":{System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds:0.0},\"HeldBytes\":{HeldBytes + bake.Bytes}}}");
        return bake;
    }

    /// <summary>Lets go of the least recently used bakes no one holds until the held bytes are within the budget.</summary>
    private static void Trim()
    {
        long budget = CardParts.Default.BudgetBytes, held = HeldBytes;
        if (held <= budget) return;
        foreach (var bake in Bakes.Values.Where(b => b.Leases == 0).OrderBy(b => b.LastUse).ToArray())
        {
            if (held <= budget) break;
            Bakes.Remove(bake.Key); bake.Evicted = true; bake.Bitmap.Dispose();
            held -= bake.Bytes;
        }
    }

    /// <summary>
    /// Bakes these cards (Pokémon only) at the preferred width while the app is idle, one per idle moment, within the budget: no more are
    /// queued than the budget holds.
    /// </summary>
    public static void Prebake(IEnumerable<CardPresentation> cards, bool spanish, int width)
    {
        if (width <= 0) return;
        width = Bucket(width);
        long room = CardParts.Default.BudgetBytes;
        long each = (long)width * (int)Math.Round(width * CardParts.Default.Size.Height / CardParts.Default.Size.Width) * 4;
        foreach (var card in cards)
        {
            if (!Prints(card)) continue;
            if ((room -= each) < 0) break;
            string id = Id(PrintedCard.Key(card, spanish), width);
            if (Bakes.ContainsKey(id) || !Queued.Add(id)) continue;
            Pending.Enqueue((card, spanish, width));
        }
        if (!_draining && Pending.Count > 0) { _draining = true; Dispatcher.UIThread.Post(Drain, DispatcherPriority.Background); }
    }

    private static void Drain()
    {
        if (Pending.TryDequeue(out var next))
        {
            string id = Id(PrintedCard.Key(next.Card, next.Spanish), next.Width);
            Queued.Remove(id);
            if (!Bakes.ContainsKey(id))
                try { Bakes[id] = Bake(next.Card, next.Spanish, next.Width, id); Trim(); }
                catch (Exception error) when (error is InvalidOperationException or ArgumentException or IOException or InvalidDataException)
                { Console.WriteLine("PocketEngine.PrintedCard prebake failed: " + error.Message); }
        }
        if (Pending.Count > 0) { Dispatcher.UIThread.Post(Drain, DispatcherPriority.Background); return; }
        _draining = false;
        CardParts.Default.ReleasePixels();
    }

    /// <summary>Waits for every queued prebake (checks only).</summary>
    public static int PendingCount => Pending.Count;

    /// <summary>Lets go of every bake no one holds (checks, and a change of language).</summary>
    public static void Clear()
    {
        foreach (var bake in Bakes.Values.Where(b => b.Leases == 0).ToArray()) { Bakes.Remove(bake.Key); bake.Evicted = true; bake.Bitmap.Dispose(); }
        Pending.Clear(); Queued.Clear();
    }
}
