using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The one card renderer. A face is composed at run time from App-projected card data, one illustration and
/// <see cref="CardTemplates"/>: the frame takes its colours from the card's first Energy type (energy-types.json) or its Trainer
/// category, the type symbol and every cost, weakness and retreat icon are drawn from SVG path data, the art fills its window, and
/// text sits in the template's slots in the bundled or local font roles. Live state (remaining HP, attached Energy, markers)
/// is drawn over the face and never baked into it. Selection and glow belong to the scene, not to the face.
/// </summary>
public sealed class CardFace : Panel
{
    private static readonly AttachedProperty<CardSlot?> SlotProperty = AvaloniaProperty.RegisterAttached<CardFace, Control, CardSlot?>("CardSlot");
    private readonly CardTemplates _templates;
    private readonly CardTierTemplate _tier;
    private readonly double _textScale;
    private readonly IBrush _frameBrush;
    private readonly IBrush _outlineBrush;
    private readonly IBrush _frameInk;
    private readonly List<(TextBlock Text, double Size, double Min, bool TopRow)> _texts = [];
    private readonly List<(Layoutable Icon, double Size, double Min)> _icons = [];
    private readonly Dictionary<StatusCondition, Control> _conditions = [];
    private readonly List<(StackPanel Panel, Layoutable Sample)> _overlaps = [];
    private RowsClip? _rows;
    private readonly FrameLayer _frameLayer;
    private Control? _more;
    private double _scale = double.NaN;
    /// <summary>The text scale of the top row (name and HP), which steps down toward 1x when the name would otherwise be cut.</summary>
    private double _rowScale;

    /// <summary>"full", "board", "mini" or "back".</summary>
    public string TierName { get; }
    /// <summary>The card this face draws; null for a card back.</summary>
    public CardPresentation? Card { get; }
    /// <summary>"pokemon", "trainer" or "unknown": which of the tier's templates drew this face.</summary>
    public string Kind { get; }
    /// <summary>The illustration in the art window; null for a card back.</summary>
    public LeasedArtwork? Artwork { get; }
    /// <summary>True when the Full tier's rows did not fit and the "more in details" note shows.</summary>
    public bool RowsOverflow => _printed
        ? !_board && _bake is { } bake && Bounds.Width > 0
            && (bake.RowsOverflow || CardParts.Default.Rows.Text * bake.RowsScale * Bounds.Width / CardParts.Default.Size.Width < PrintedTextFloor * _textScale)
        : _rows is { IsVisible: true, Overflows: true };
    /// <summary>
    /// The smallest size, in device-independent pixels before the user's text scale, that the printed card's attack text may be drawn at
    /// on screen; below it the inspection repeats the rows in its details at the user's text size.
    /// </summary>
    public const double PrintedTextFloor = 9;
    /// <summary>True when this face is the baked printed card (a Full Pokémon).</summary>
    public bool IsPrinted => _printed;
    /// <summary>The baked printed card this face shows, once it has been laid out.</summary>
    public PrintedBake? Bake => _bake;
    private readonly bool _printed, _board, _spanish;
    /// <summary>The construction this printed face is baked from: the Full card, or the simplified board card.</summary>
    private CardParts Parts => PrintedCards.Parts(_board);
    private readonly string? _artist;
    private readonly BakedImage? _baked;
    private readonly Border? _printedArt;
    private PrintedBake? _bake;
    private int _bakeWidth;

    public CardFace(CardPresentation? card, string tier, bool spanish, double textScale, ArtworkCache? cache, ArtworkSource? art,
        Func<bool> authorized, ArtworkPriority priority = ArtworkPriority.Board, CardTemplates? templates = null)
    {
        _templates = templates ?? CardTemplates.Default;
        _tier = _templates.Tier(tier);
        _textScale = textScale;
        TierName = tier; Card = card; _spanish = spanish;
        var face = card?.Face;
        Kind = tier == "back" || card == null || face == null ? "unknown"
            : face.PrintedHp != null || face.Types.Length > 0 ? "pokemon" : "trainer";
        SceneTextBlock.SetTier(this, tier);
        Name = "card_face_" + tier;
        ClipToBounds = false;
        Children.Add(_frameLayer = new FrameLayer(this));

        var (light, dark, well) = Colors(card, tier, _templates);
        _frameBrush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(light, 0), new GradientStop(dark, 1) },
        };
        _outlineBrush = new SolidColorBrush(tier == "back" ? ClientTheme.ColorOf("cardBackEdge") : _templates.Color("outline"));
        var mid = Color.FromRgb((byte)((light.R + dark.R) / 2), (byte)((light.G + dark.G) / 2), (byte)((light.B + dark.B) / 2));
        _frameInk = SemanticIcons.IsLight(mid) ? new SolidColorBrush(Color.Parse("#172A26")) : Brushes.White;

        // A Full card is the printed card: baked from the layered parts (card-parts.json) with its text. A Pokémon on the board is the
        // simplified board card, baked the same way, with its live HP, Energy and markers drawn over it from the board template.
        // A Pokémon's art is drawn live in the hole the bake leaves for it, under the art frame; a Trainer's over its template's white box.
        _board = tier == "board" && Kind == "pokemon" && PrintedCards.PrintsOnBoard(card);
        if (card != null && (_board || tier == "full" && Kind is "pokemon" or "trainer" && PrintedCards.Prints(card)))
        {
            _printed = true; _artist = PrintedCards.Artist(art);
            _baked = new BakedImage(this) { Name = "printed_face" };
            // The baked picture carries no text of its own, so the face says what is printed on it.
            global::Avalonia.Automation.AutomationProperties.SetName(_baked, PrintedCard.Describe(card, spanish));
            var parts = Parts;
            var artBox = PrintedCard.ArtBox(card, parts);
            bool trainer = PrintedCard.TrainerKind(face) != null;
            if (trainer) Children.Add(_baked);
            _printedArt = new Border { ClipToBounds = true, Name = "art_window", Background = trainer ? null : new SolidColorBrush(parts.ArtWell) };
            // A Trainer's white frame has round corners: the art keeps inside them.
            if (trainer) _printedArt.SizeChanged += (_, e) =>
            {
                double r = parts.Trainer.ArtRadius * e.NewSize.Width / artBox.Width;
                _printedArt.Clip = new RectangleGeometry(new Rect(e.NewSize), r, r);
            };
            // The Evolves From octagon and bar lie over the art window's top left: the art leaves that part to the baked card.
            // The Evolves From piece and the Mega banner lie over the art window: the art leaves those parts to the baked card.
            var covers = new List<CardPartPiece>();
            if (!_board && face!.EvolvesFrom is { Length: > 0 }) covers.Add(parts.Evolves);
            if (!_board && face!.Traits.Contains("mega-ex")) covers.Add(parts.Pieces["megaBanner"]);
            covers.RemoveAll(c => c.Cover.Length == 0);
            if (covers.Count > 0) _printedArt.SizeChanged += (_, e) => _printedArt.Clip = ArtClip(covers, artBox, e.NewSize);
            if (cache != null)
            {
                Artwork = new LeasedArtwork(cache, art, authorized, priority: priority, cover: true, coverAspect: artBox.Width / artBox.Height);
                _printedArt.Child = Artwork;
            }
            Children.Add(_printedArt);
            if (!trainer) Children.Add(_baked);
            if (!_board) return;
        }
        foreach (var slot in _tier.For(Kind))
        {
            // The printed board card draws only its template's live slots, what the match changes, over itself.
            if (_board && !slot.Live) continue;
            if (slot.HideAtTextScale is { } hide && textScale >= hide) continue;
            Control? control = slot.Name switch
            {
                "name" => Text(slot, face?.Name ?? card?.Name ?? ""),
                "hp" => Hp(slot, card, spanish),
                "type" => face is { Types.Length: > 0 } ? Symbol(face.Types[0]) : null,
                "stage" => face == null ? null : Text(slot, StageLabel(face, Kind, spanish)),
                "evolves" => face?.EvolvesFrom is { Length: > 0 } from ? Text(slot, SceneText.T(spanish, "evolves-from") + from) : null,
                "art" => ArtWindow(slot, cache, art, authorized, priority, well),
                "trait" => face?.Traits.FirstOrDefault(t => t is "ex" or "mega-ex") is { } trait
                    ? Text(slot, SceneText.T(spanish, "trait-" + trait)) : null,
                "rows" => card == null ? null : _rows = new RowsClip { Child = Rows(card, face, spanish), Background = slot.Box is { } box ? new SolidColorBrush(_templates.Box(box).Fill) : null },
                "more" => _more = Text(slot, SceneText.T(spanish, "more-in-details")),
                "weakness" => face == null ? null : Weakness(slot, face, spanish),
                "retreat" => face == null ? null : Retreat(slot, face, spanish),
                "markers" => card == null ? null : Markers(slot, card, cache, authorized),
                "bar" => BoxFor(slot, null),
                "energy" => card is { AttachedEnergy.IsEmpty: false } ? Energy(slot, card) : null,
                "emblem" => Emblem(),
                _ => null,
            };
            if (control == null) continue;
            if (slot.Name == "art" && control is Border { Child: LeasedArtwork leased }) Artwork = leased;
            if (slot.Name == "more") control.Opacity = 0;
            control.SetValue(SlotProperty, slot);
            Children.Add(control);
        }
    }

    /// <summary>The marker of a Special Condition on this face, or null when it has none.</summary>
    public Control? ConditionMarker(StatusCondition condition) => _conditions.GetValueOrDefault(condition);

    /// <summary>While its HP is counted: the HP left and its maximum on the board's badge, which are otherwise those of <see cref="Card"/>.</summary>
    public void ShowHp(int remaining, int most)
    {
        if (_badge == null) return;
        _badge.Show(remaining, most);
        global::Avalonia.Automation.AutomationProperties.SetName(_badge, SceneText.T(_spanish, "hp") + " " + _badge.Text + " / " + most.ToString(CultureInfo.InvariantCulture));
    }
    /// <summary>The remaining HP the board's badge says now; null when there is none.</summary>
    public int? ShownHp => _badge?.Remaining;
    private HpBadge? _badge;
    private (double Size, double Min) _badgeSize;

    /// <summary>The control drawn for a template slot ("name", "type", ...), or null when the face does not draw it.</summary>
    public Control? SlotControl(string name) => Children.FirstOrDefault(c => c.GetValue(SlotProperty)?.Name == name);

    /// <summary>
    /// The tier a hand-sized card is drawn in: a Pokémon is its printed Full card scaled down (the same bake the preview and inspection
    /// use), anything else the Mini face.
    /// </summary>
    public static string HandTier(CardPresentation card) => PrintedCards.Prints(card) ? "full" : "mini";

    /// <summary>A shared card back: no per-card data.</summary>
    public static CardFace Back(double textScale = 1, CardTemplates? templates = null) =>
        new(null, "back", false, textScale, null, null, () => false, templates: templates);

    /// <summary>The frame colours: the first Energy type for a Pokémon, the category for a Trainer, the neutral frame otherwise.</summary>
    internal static (Color Light, Color Dark, Color Well) Colors(CardPresentation? card, string tier, CardTemplates templates)
    {
        if (tier == "back") { var back = ClientTheme.ColorOf("cardBack"); return (back, back, back); }
        if (card?.Face is { Types.Length: > 0 } face)
        {
            var style = ClientContent.EnergyTypes[face.Types[0]];
            return (Color.Parse(style.FrameLight), Color.Parse(style.FrameDark), Color.Parse(style.Well));
        }
        var frame = card?.Face is { } trainer && templates.Frames.TryGetValue("trainer:" + trainer.Stage.ToLowerInvariant(), out var category)
            ? category : templates.Frames["neutral"];
        return (frame.Light, frame.Dark, frame.Well);
    }

    private static string StageLabel(CardFacePresentation face, string kind, bool spanish)
    {
        string key = (kind == "pokemon" ? "stage-" : "trainer-") + face.Stage.ToLowerInvariant();
        return ClientContent.HasText(SceneText.Locale(spanish), key) ? SceneText.T(spanish, key) : face.Stage;
    }

    private TextBlock NewText(string? role, string text, IBrush ink)
    {
        var block = new SceneTextBlock
        {
            Text = text, Foreground = ink,
            FontFamily = role switch { "names" => ClientFonts.Names, "numbers" => ClientFonts.Numbers, _ => ClientFonts.Prose },
            FontWeight = role switch { "names" => ClientFonts.NamesWeight, "numbers" => ClientFonts.NumbersWeight, _ => ClientFonts.ProseWeight },
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        return block;
    }

    /// <summary>A text slot: the template's role, size, floor, alignment and line count, on its box when it has one.</summary>
    private Control Text(CardSlot slot, string text, IBrush? ink = null)
    {
        var box = slot.Box == null ? null : _templates.Box(slot.Box);
        var block = NewText(slot.Role, text, ink ?? (box != null ? new SolidColorBrush(box.Ink) : _frameInk));
        block.TextAlignment = slot.Align switch { "center" => TextAlignment.Center, "right" => TextAlignment.Right, _ => TextAlignment.Left };
        block.MaxLines = Math.Max(1, slot.Lines);
        if (slot.Role == "numbers") block.TextTrimming = TextTrimming.None;
        block.TextWrapping = slot.Lines > 1 ? TextWrapping.Wrap : TextWrapping.NoWrap;
        _texts.Add((block, slot.Size, slot.Min, slot.Name is "name" or "hp"));
        return slot.Box == null ? new Border { Child = block, VerticalAlignment = VerticalAlignment.Center } : BoxFor(slot, block);
    }

    /// <summary>The surface a slot sits on; its corner radius and side padding follow its height.</summary>
    private Border BoxFor(CardSlot slot, Control? child, string? boxName = null)
    {
        var box = _templates.Box(boxName ?? slot.Box ?? "bar");
        var border = new Border { Background = new SolidColorBrush(box.Fill), Child = child };
        border.SizeChanged += (_, e) =>
        {
            double h = e.NewSize.Height;
            border.CornerRadius = new CornerRadius(h * box.Radius);
            double side = Math.Max(2, h * .2);
            var padding = new Thickness(side, 0, side + (border.Tag is double tuck ? tuck : 0), 0);
            if (border.Padding != padding) border.Padding = padding;
        };
        return border;
    }

    private Control? Hp(CardSlot slot, CardPresentation? card, bool spanish)
    {
        int? max = card?.MaxHp ?? card?.Face?.PrintedHp;
        if (card == null || max is not { } maximum) return null;
        string remaining = Math.Max(0, maximum - card.Damage).ToString(CultureInfo.InvariantCulture);
        // The badge shows remaining HP. When an effect changed the maximum from the printed HP, the number is red.
        bool changed = card.MaxHp is { } live && card.Face?.PrintedHp is { } printed && live != printed;
        if (TierName == "board")
        {
            var type = card.Face is { Types: [var first, ..] } ? first : EnergyType.Colorless;
            _badge = new HpBadge(Color.Parse(ClientContent.EnergyTypes[type].FrameDark), _templates.Color(changed ? "damage" : "hpInk"), _templates) { Name = "hp_badge" };
            _badgeSize = (slot.Size, slot.Min);
            ShowHp(Math.Max(0, maximum - card.Damage), maximum);
            return _badge;
        }
        string before = SceneText.T(spanish, "hp") + " ";
        return Text(slot, before + remaining, changed ? new SolidColorBrush(_templates.Color("damage")) : null);
    }

    /// <summary>A type symbol on its disc, filling the slot's square.</summary>
    private static Control Symbol(EnergyType type)
    {
        var symbol = new Viewbox { Stretch = Stretch.Uniform, Child = new Grid { Width = 24, Height = 24, Children = { SemanticIcons.EnergyDisc(type) } } };
        ToolTip.SetTip(symbol, type.ToString());
        return symbol;
    }

    /// <summary>A sized Energy icon whose size follows the card's scale.</summary>
    private Control Icon(EnergyType type, double size, double min)
    {
        var icon = new Grid { Children = { SemanticIcons.EnergyDisc(type) } };
        ToolTip.SetTip(icon, type.ToString());
        _icons.Add((icon, size, min));
        return icon;
    }

    private Control ArtWindow(CardSlot slot, ArtworkCache? cache, ArtworkSource? art, Func<bool> authorized, ArtworkPriority priority, Color well)
    {
        // Missing art leaves the flat type-coloured well, with no placeholder image and no error.
        var window = new Border { Background = new SolidColorBrush(well), ClipToBounds = true, Name = "art_window" };
        var radius = slot.Box == null ? 0 : _templates.Box(slot.Box).Radius;
        window.SizeChanged += (_, e) => window.CornerRadius = new CornerRadius(Math.Min(e.NewSize.Width, e.NewSize.Height) * radius);
        if (cache != null) window.Child = new LeasedArtwork(cache, art, authorized, priority: priority, cover: slot.Cover, coverAspect: _templates.ArtAspect);
        return window;
    }

    private Control Weakness(CardSlot slot, CardFacePresentation face, bool spanish)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        var ink = new SolidColorBrush(_templates.Box(slot.Box ?? "bar").Ink);
        var label = NewText(slot.Role, SceneText.T(spanish, "weakness-short"), ink); _texts.Add((label, slot.Size, slot.Min, false)); row.Children.Add(label);
        if (face.Weakness is { } weak)
        {
            row.Children.Add(Icon(weak, slot.Icon, slot.IconMin));
            if (face.WeaknessBonus is { } bonus)
            {
                var amount = NewText("numbers", "+" + bonus.ToString(CultureInfo.InvariantCulture), ink); _texts.Add((amount, slot.Size * 1.15, slot.Min, false)); row.Children.Add(amount);
            }
        }
        else { var none = NewText("numbers", "—", ink); _texts.Add((none, slot.Size, slot.Min, false)); row.Children.Add(none); }
        return BoxFor(slot, row);
    }

    private Control Retreat(CardSlot slot, CardFacePresentation face, bool spanish)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        var ink = new SolidColorBrush(_templates.Box(slot.Box ?? "bar").Ink);
        var label = NewText(slot.Role, SceneText.T(spanish, "retreat-short"), ink); _texts.Add((label, slot.Size, slot.Min, false)); row.Children.Add(label);
        var icons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        // The engine's Retreat Cost for a Pokémon in play (a Tool, Ability, Stadium or effect may change it); the printed one elsewhere.
        for (int i = 0; i < (face.ShownRetreatCost ?? 0); i++) icons.Children.Add(Icon(EnergyType.Colorless, slot.Icon, slot.IconMin));
        Control value;
        if (icons.Children.Count > 0) { value = icons; _overlaps.Add((icons, (Layoutable)icons.Children[0])); }
        else { var none = NewText("numbers", "—", face.RetreatCostChanged ? ChangedInk : ink); _texts.Add((none, slot.Size, slot.Min, false)); value = none; }
        row.Children.Add(face.RetreatCostChanged
            ? Changed(value, "retreat_changed", SceneText.T(spanish, "printed-retreat") + " " + (face.RetreatCost ?? 0).ToString(CultureInfo.InvariantCulture))
            : value);
        return BoxFor(slot, row);
    }

    /// <summary>The ink of a value that an effect in play changed from the printed one: the "badgeChanged" box's, the same cue as a changed maximum HP.</summary>
    private IBrush ChangedInk => new SolidColorBrush(_templates.Box("badgeChanged").Ink);

    /// <summary>A value an effect in play changed from the printed one, on the "badgeChanged" pill, with the printed value as its tip.</summary>
    private Control Changed(Control value, string name, string printed)
    {
        var pill = new Border { Background = new SolidColorBrush(_templates.Box("badgeChanged").Fill), Child = value, Name = name, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left };
        double radius = _templates.Box("badgeChanged").Radius;
        pill.SizeChanged += (_, e) =>
        {
            double h = e.NewSize.Height;
            pill.CornerRadius = new CornerRadius(h * radius);
            var padding = new Thickness(Math.Max(2, h * .2), Math.Max(1, h * .06));
            if (pill.Padding != padding) pill.Padding = padding;
        };
        ToolTip.SetTip(pill, printed);
        return pill;
    }

    private static string EnergyList(IEnumerable<EnergyType> cost, bool spanish)
    {
        var list = cost.Select(type => SceneText.Energy(type, spanish)).ToArray();
        return list.Length == 0 ? "0" : string.Join(", ", list);
    }

    /// <summary>Attached Energy: up to the template's limit as overlapping symbols, then one symbol per type with a count.</summary>
    private Control Energy(CardSlot slot, CardPresentation card)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Name = "attached_energy" };
        if (card.AttachedEnergy.Length <= slot.OverlapAbove)
        {
            foreach (var energy in card.AttachedEnergy) row.Children.Add(Icon(energy, slot.Size, slot.Min));
            _overlaps.Add((row, (Layoutable)row.Children[0]));
        }
        else
        {
            // One symbol per type, its count on a small badge over the symbol's corner, so the row is no wider than the types it holds.
            row.Spacing = 2;
            foreach (var group in card.AttachedEnergy.GroupBy(e => e))
            {
                var pair = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 3, 0) };
                pair.Children.Add(Icon(group.Key, slot.Size, slot.Min));
                var count = new Border { Background = new SolidColorBrush(_templates.Color("marker")), BorderBrush = new SolidColorBrush(_templates.Color("markerLine")),
                    BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(1, 0),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -2, -2) };
                var number = NewText("numbers", group.Count().ToString(CultureInfo.InvariantCulture), new SolidColorBrush(_templates.Color("outline")));
                _texts.Add((number, slot.Size * .45, 9, false));
                count.Child = number; pair.Children.Add(count);
                row.Children.Add(pair);
            }
        }
        return row;
    }

    /// <summary>Markers under HP: the standing-effect marker first, then conditions below it.</summary>
    private Control? Markers(CardSlot slot, CardPresentation card, ArtworkCache? cache, Func<bool> authorized)
    {
        if (card.StandingEffects.IsEmpty && card.StatusConditions.IsEmpty) return null;
        var column = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Name = "card_markers" };
        if (!card.StandingEffects.IsEmpty)
        {
            var marker = new Border { Background = new SolidColorBrush(_templates.Color("marker")), BorderBrush = new SolidColorBrush(_templates.Color("markerLine")),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(2, 0), HorizontalAlignment = HorizontalAlignment.Right, Name = "effect_marker" };
            var ink = new SolidColorBrush(_templates.Color("outline"));
            var glyph = NewText("prose", "◆", ink); var count = NewText("numbers", card.StandingEffects.Length.ToString(CultureInfo.InvariantCulture), ink);
            _texts.Add((glyph, slot.Size * .45, 9, false)); _texts.Add((count, slot.Size * .5, 9, false));
            var text = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1, Children = { glyph, count } };
            marker.Child = text; column.Children.Add(marker);
            ToolTip.SetTip(marker, string.Join("\n", card.StandingEffects));
        }
        if (cache != null)
            foreach (var condition in card.StatusConditions)
            {
                var icon = SemanticIcons.Condition(condition, 1, cache, authorized);
                icon.HorizontalAlignment = HorizontalAlignment.Right;
                _icons.Add((icon, slot.Size, slot.Min)); column.Children.Add(icon); _conditions[condition] = icon;
            }
        return column;
    }

    private Control Emblem()
    {
        var color = new SolidColorBrush(_templates.Color("backEmblem"));
        return new Viewbox { Stretch = Stretch.Uniform, Child = new Grid { Width = 24, Height = 24, Children =
        {
            new global::Avalonia.Controls.Shapes.Path { Data = StreamGeometry.Parse("M12 1 23 12 12 23 1 12zM12 5.2 5.2 12 12 18.8 18.8 12z"), Fill = color },
            new global::Avalonia.Controls.Shapes.Path { Data = StreamGeometry.Parse("M12 8.6 15.4 12 12 15.4 8.6 12z"), Fill = color },
        } } };
    }

    /// <summary>The Full tier's ability and attack rows (or the Trainer's rules, or a neutral description), sized by the template's row style.</summary>
    private Control Rows(CardPresentation card, CardFacePresentation? face, bool spanish)
    {
        var style = _tier.Rows!;
        var stack = new StackPanel { Name = "card_rows" };
        var prose = new SolidColorBrush(_templates.Box("panel").Ink);
        var ink = Kind == "pokemon" ? _frameInk : prose;
        TextBlock Add(string? role, string text, double size, double min, IBrush brush, bool wrap)
        {
            var block = NewText(role, "", brush);
            EnergyText.SetWords(block, text);
            block.TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
            block.TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis;
            _texts.Add((block, size, min, false));
            return block;
        }
        if (face == null) { stack.Children.Add(Add("prose", card.Description, style.Text, style.TextMin, prose, true)); return stack; }
        if (Kind != "pokemon")
        {
            if (!string.IsNullOrWhiteSpace(face.RulesText)) stack.Children.Add(Add("prose", face.RulesText, style.Text, style.TextMin, prose, true));
            foreach (var row in face.Abilities.Concat(face.Attacks))
            {
                stack.Children.Add(Add("names", row.Name, style.Name, style.NameMin, prose, true));
                if (!string.IsNullOrWhiteSpace(row.Text)) stack.Children.Add(Add("prose", row.Text, style.Text, style.TextMin, prose, true));
            }
            return stack;
        }
        foreach (var ability in face.Abilities)
        {
            var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 6, Margin = new Thickness(0, 2) };
            var tag = new Border { Background = new SolidColorBrush(_templates.Color("abilityTag")), CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 1), VerticalAlignment = VerticalAlignment.Center,
                Child = Add("names", SceneText.T(spanish, "ability"), style.Tag, style.TagMin, new SolidColorBrush(_templates.Color("abilityTagInk")), false) };
            head.Children.Add(tag);
            var abilityName = Add("names", ability.Name, style.Name, style.NameMin, new SolidColorBrush(_templates.Color("ability")), false);
            Grid.SetColumn(abilityName, 1); head.Children.Add(abilityName);
            stack.Children.Add(head);
            if (!string.IsNullOrWhiteSpace(ability.Text)) stack.Children.Add(Add("prose", ability.Text, style.Text, style.TextMin, ink, true));
        }
        foreach (var attack in face.Attacks)
        {
            var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 6, Margin = new Thickness(0, 4, 0, 1) };
            // A Pokémon in play shows the engine's cost and damage for the attack right now; a changed value sits on the "changed" pill.
            var shown = attack.ShownCost;
            var cost = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var costInk = attack.CostChanged ? ChangedInk : ink;
            if (shown.Length > style.CostOverlapAbove)
            {
                // More symbols than fit in one row: one symbol per type with a count.
                cost.Spacing = 2;
                foreach (var group in shown.GroupBy(e => e))
                {
                    cost.Children.Add(Icon(group.Key, style.Cost, style.CostMin));
                    cost.Children.Add(Add("numbers", "×" + group.Count().ToString(CultureInfo.InvariantCulture), style.Text, style.TextMin, costInk, false));
                }
            }
            else
            {
                foreach (var energy in shown) cost.Children.Add(Icon(energy, style.Cost, style.CostMin));
                if (cost.Children.Count > 0) _overlaps.Add((cost, (Layoutable)cost.Children[0]));
            }
            if (attack.CostChanged && cost.Children.Count == 0) cost.Children.Add(Add("numbers", "0", style.Text, style.TextMin, costInk, false));
            head.Children.Add(attack.CostChanged ? Changed(cost, "attack_cost_changed", SceneText.T(spanish, "printed-cost") + " " + EnergyList(attack.Cost, spanish)) : cost);
            var name = Add("names", attack.Name, style.Name, style.NameMin, ink, true); name.MaxLines = 2; name.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(name, 1); head.Children.Add(name);
            if (attack.ShownDamageText is { } damage)
            {
                Control value = Add("numbers", damage, style.Damage, style.DamageMin, attack.DamageChanged ? ChangedInk : ink, false);
                if (attack.DamageChanged)
                    value = Changed(value, "attack_damage_changed", SceneText.T(spanish, "printed-damage") + " " + (attack.PrintedDamage ?? 0).ToString(CultureInfo.InvariantCulture));
                Grid.SetColumn(value, 2); head.Children.Add(value);
            }
            stack.Children.Add(head);
            if (!string.IsNullOrWhiteSpace(attack.Text)) stack.Children.Add(Add("prose", attack.Text, style.Text, style.TextMin, ink, true));
        }
        return stack;
    }

    private void ApplyScale(double scale)
    {
        if (Math.Abs(scale - _scale) < 1e-6) return;
        _scale = scale;
        _rowScale = _textScale;
        ApplyFonts();
        foreach (var (icon, size, min) in _icons)
        {
            double side = Math.Max(size * scale, min * _textScale);
            icon.Width = icon.Height = side;
        }
        // Rows of symbols overlap by a third of a symbol, so up to the template's limit fit in one row.
        foreach (var (panel, sample) in _overlaps) panel.Spacing = -sample.Width * .3;
        if (_tier.Rows is { } rows && _rows?.Child is StackPanel stack) stack.Spacing = rows.Gap * scale;
    }

    private void ApplyFonts()
    {
        foreach (var (text, size, min, topRow) in _texts)
        {
            double font = Math.Max(size * _scale, min * (topRow ? _rowScale : _textScale));
            if (Math.Abs(text.FontSize - font) > .01) text.FontSize = font;
        }
        if (_badge != null) _badge.FontSize = Math.Max(_badgeSize.Size * _scale, _badgeSize.Min * _rowScale);
    }

    private Size CardSize(Size available)
    {
        double aspect = _tier.Size.Width / _tier.Size.Height, w = available.Width, h = available.Height;
        if (double.IsInfinity(w) && double.IsInfinity(h)) { w = _tier.Size.Width / 4; h = w / aspect; }
        else if (double.IsInfinity(h)) h = w / aspect;
        else if (double.IsInfinity(w)) w = h * aspect;
        return new Size(Math.Max(1, w), Math.Max(1, h));
    }

    private static Rect Place(CardSlot slot, Size size) =>
        new(slot.Rect.X * size.Width, slot.Rect.Y * size.Height, slot.Rect.Width * size.Width, slot.Rect.Height * size.Height);

    private static bool IsSquare(CardSlot slot) => slot.Name is "type" or "emblem";

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = CardSize(availableSize);
        if (_printed)
        {
            foreach (var child in Children) if (child.GetValue(SlotProperty) == null) child.Measure(size);
            if (!_board) return size;
        }
        ApplyScale(size.Width / _tier.Size.Width);
        _frameLayer.Measure(size);
        foreach (var child in Children)
        {
            if (child.GetValue(SlotProperty) is not { } slot) continue;
            var rect = Place(slot, size);
            // Text may grow taller than its slot when the text floor or the user's text scale asks for it; it never wraps sideways.
            double width = slot.Role == "numbers" ? size.Width : Math.Max(rect.Width, slot.MaxWidth * size.Width);
            child.Measure(slot.Role != null || slot.Name is "energy" or "markers" ? new Size(width, double.PositiveInfinity) : rect.Size);
        }
        return size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_printed) { ArrangePrinted(finalSize); if (!_board) return finalSize; }
        _frameLayer.Arrange(new Rect(finalSize));
        var placed = new List<(Control Child, CardSlot Slot, Rect Rect)>();
        foreach (var child in Children)
        {
            if (child.GetValue(SlotProperty) is not { } slot) continue;
            var rect = Place(slot, finalSize);
            if (IsSquare(slot))
            {
                double side = Math.Min(rect.Width, rect.Height);
                rect = new Rect(rect.X + (rect.Width - side) / 2, rect.Y + (rect.Height - side) / 2, side, side);
            }
            else if (slot.Name == "markers")
            {
                double w = Math.Max(rect.Width, child.DesiredSize.Width);
                rect = new Rect(rect.Right - w, rect.Y, w, Math.Max(rect.Height, child.DesiredSize.Height));
            }
            else if (slot.Name == "energy")
            {
                // Attached Energy straddles the bottom edge: centred on the slot's middle line, however large the symbols are.
                double h = child.DesiredSize.Height;
                rect = new Rect(rect.X, rect.Center.Y - h / 2, Math.Max(rect.Width, child.DesiredSize.Width), h);
            }
            else if (slot.Role != null)
            {
                // Larger text may widen a slot up to its maxWidth, away from its alignment edge, and grow it about its middle line.
                // Numbers (HP, counts) are essential and never cut: they take the width they need, up to the whole card.
                double limit = slot.Role == "numbers" ? finalSize.Width : Math.Max(rect.Width, slot.MaxWidth * finalSize.Width);
                double w = Math.Min(Math.Max(rect.Width, child.DesiredSize.Width), limit);
                double x = slot.Align switch { "right" => rect.Right - w, "center" => rect.Center.X - w / 2, _ => rect.X };
                // A widened slot stays on the card.
                x = Math.Clamp(x, 0, Math.Max(0, finalSize.Width - w));
                double h = Math.Max(rect.Height, child.DesiredSize.Height);
                rect = new Rect(x, rect.Center.Y - h / 2, w, h);
            }
            placed.Add((child, slot, rect));
        }
        Fit(placed, finalSize);
        foreach (var (child, _, rect) in placed) child.Arrange(rect);
        if (_more != null) _more.Opacity = _rows?.Overflows == true ? 1 : 0;
        return finalSize;
    }

    /// <summary>
    /// The top row shares its width: HP keeps its whole number and moves left of the type symbol when it has grown into it, and the
    /// name yields what HP needs, ending in an ellipsis (inspection shows the whole name).
    /// </summary>
    private void Fit(List<(Control Child, CardSlot Slot, Rect Rect)> placed, Size size)
    {
        int Find(string name) => placed.FindIndex(p => p.Slot.Name == name);
        int hp = Find("hp"), type = Find("type"), name = Find("name");
        double gap = size.Width * .015;
        if (hp >= 0 && type >= 0)
        {
            var (child, slot, rect) = placed[hp];
            var symbol = placed[type].Rect;
            if (rect.Right > symbol.X - gap && rect.X < symbol.Right) placed[hp] = (child, slot, rect.WithX(Math.Max(0, symbol.X - gap - rect.Width)));
        }
        if (name >= 0)
        {
            var (child, slot, rect) = placed[name];
            double right = rect.Right, tuck = 0;
            foreach (int other in new[] { hp, type })
                if (other >= 0 && placed[other].Rect.X < right && placed[other].Rect.Right > rect.X && placed[other].Rect.X > rect.X)
                {
                    // The pill runs on under the HP badge's rounded end, which is drawn over it; its text still stops before the badge.
                    double under = other == hp && child is Border ? placed[other].Rect.Height * .5 : 0;
                    if (placed[other].Rect.X - gap + under < right) { right = placed[other].Rect.X - gap + under; tuck = under; }
                }
            if (child is Border pill && !Equals(pill.Tag, tuck))
            {
                pill.Tag = tuck;
                double side = pill.Padding.Left;
                pill.Padding = new Thickness(side, 0, side + tuck, 0);
            }
            if (right < rect.Right) placed[name] = (child, slot, rect.WithWidth(Math.Max(0, right - rect.X)));
            ShrinkToFit(placed[name].Child, placed[name].Rect.Width);
        }
    }

    /// <summary>
    /// The top row (name and HP) gives back the user's larger text before the name loses letters: while a one-line name does not fit its
    /// share of the row, the row's text scale steps down toward Standard (1x) and the row is laid out again. Only then does the name end
    /// in an ellipsis. Other text on the face keeps the full text scale.
    /// </summary>
    private void ShrinkToFit(Control slotControl, double width)
    {
        if (_rowScale <= 1 + 1e-6) return;
        var block = slotControl as TextBlock ?? (slotControl as Decorator)?.Child as TextBlock;
        if (block is not { MaxLines: 1, Text.Length: > 0 }) return;
        var padding = (slotControl as Border)?.Padding ?? default;
        double room = Math.Max(0, width - padding.Left - padding.Right);
        double natural = new TextLayout(block.Text, new Typeface(block.FontFamily, block.FontStyle, block.FontWeight), block.FontSize, block.Foreground).WidthIncludingTrailingWhitespace;
        if (natural <= room + .5) return;
        _rowScale = Math.Max(1, _rowScale - .1);
        ApplyFonts();
    }

    /// <summary>
    /// The printed card fills the face; the art window and the rows cover sit on its construction rectangles. The bake is leased for
    /// the width the screen shows the card at, in physical pixels, and leased again only when that width moves to another step.
    /// </summary>
    private void ArrangePrinted(Size size)
    {
        var parts = Parts;
        Rect On(Rect box) { var f = parts.Fraction(box); return new(f.X * size.Width, f.Y * size.Height, f.Width * size.Width, f.Height * size.Height); }
        _baked!.Arrange(new Rect(size));
        if (_standIn is { } small)
        {
            small.Arrange(new Rect(0, 0, small.Width, small.Height));
            small.RenderTransformOrigin = RelativePoint.TopLeft; small.RenderTransform = new ScaleTransform(size.Width / small.Width, size.Height / small.Height);
        }
        if (Card == null) return;
        var artBox = PrintedCard.ArtBox(Card, parts);
        // A Pokémon's art lies under the bake's hole: two construction pixels larger on each side, so no seam opens at the hole's scaled edge.
        _printedArt!.Arrange(On(PrintedCard.TrainerKind(Card.Face) == null ? artBox.Inflate(2) : artBox));
        if (size.Width <= 0) return;
        double scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        int width = PrintedCards.Bucket(size.Width * scaling);
        if (_board) PrintedCards.NoteBoardWidth(width);
        else PrintedCards.PreferredWidth = Math.Max(PrintedCards.PreferredWidth, width);
        if (_bake != null && width == _bakeWidth) return;
        PrintedBake? next;
        if (_board)
        {
            // A board card never bakes during layout: until its bake is done (in the next idle moment, ahead of prebaking) the face keeps
            // the bake it had, or shows the plain card in its type's colour, and lays itself out again when the bake is ready.
            _ready ??= () => { if (VisualRoot != null) InvalidateArrange(); };
            next = PrintedCards.TryLease(Card, _spanish, width, _artist, board: true, _ready);
            if (next == null) return;
        }
        else if (_bake == null && _standIn != null)
        {
            if (_growing) return;
            _ready ??= () => { if (VisualRoot != null) InvalidateArrange(); };
            next = PrintedCards.TryLease(Card, _spanish, width, _artist, board: false, _ready);
            if (next == null) return;
            StandIn(null);
        }
        else next = PrintedCards.Lease(Card, _spanish, width, _artist);
        var previous = _bake;
        _bake = next; _bakeWidth = width;
        if (previous != null) PrintedCards.Release(previous);
        _baked.InvalidateVisual();
    }
    private Action? _ready;
    private CardThumb? _standIn;
    /// <summary>
    /// A small picture of the card, laid out at its own size, that is shown as large as this face until its bake is there. The bake is then made in the next idle moment
    /// instead of during layout. Set before the face is laid out; null takes it away.
    /// </summary>
    internal void StandIn(CardThumb? small)
    {
        if (_standIn is { } before) { _standIn = null; Children.Remove(before); before.Release(); _printedArt!.Opacity = 1; }
        if (small == null || !_printed || _board) return;
        _growing = true;
        _standIn = small; Children.Add(small); _printedArt!.Opacity = 0; // its art is asked for meanwhile
    }

    /// <summary>The bake takes the UI thread for so long that the card would stop on its way, so it waits until the card is there.</summary>
    private bool _growing;
    /// <summary>The card is where it is read: the bake can be made.</summary>
    internal void Sharpen() { if (_growing) { _growing = false; InvalidateArrange(); } }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_printed) InvalidateArrange();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_bake != null) { PrintedCards.Release(_bake); _bake = null; _bakeWidth = 0; }
        if (_ready != null) PrintedCards.CancelWait(_ready);
        // Closed before its bake was there: nothing else lets go of the small picture's art.
        _standIn?.Release(); _growing = false;
    }

    /// <summary>The art window less the Evolves From piece's cover, in the window's own coordinates at its size.</summary>
    private static Geometry ArtClip(IReadOnlyList<CardPartPiece> pieces, Rect artBox, Size size)
    {
        double sx = size.Width / artBox.Width, sy = size.Height / artBox.Height;
        var cover = new StreamGeometry();
        using (var context = cover.Open())
            foreach (var piece in pieces)
            {
                var points = piece.Cover;
                context.BeginFigure(new Point((points[0].X - artBox.X) * sx, (points[0].Y - artBox.Y) * sy), true);
                foreach (var point in points.Skip(1)) context.LineTo(new Point((point.X - artBox.X) * sx, (point.Y - artBox.Y) * sy));
                context.EndFigure(true);
            }
        return new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(size)), cover);
    }

    /// <summary>The baked printed card, scaled to the face.</summary>
    private sealed class BakedImage(CardFace owner) : Control
    {
        public override void Render(DrawingContext context)
        {
            if (owner._bake is not { } bake)
            {
                // A board card whose bake is on its way: the plain card in its type's colour, under the live art and overlays.
                if (owner._board && owner.Card?.Face is { } face)
                {
                    var parts = owner.Parts;
                    var tint = parts.Types[face.Types.Length > 0 ? face.Types[0] : EnergyType.Colorless].Tint;
                    double radius = Bounds.Width * .05;
                    var art = parts.Fraction(parts.Boxes["art"]);
                    var hole = new Rect(art.X * Bounds.Width, art.Y * Bounds.Height, art.Width * Bounds.Width, art.Height * Bounds.Height);
                    // The art box stays open: the art is drawn under this face.
                    context.DrawGeometry(new SolidColorBrush(tint), null, new CombinedGeometry(GeometryCombineMode.Exclude,
                        new RectangleGeometry(new Rect(Bounds.Size), radius, radius), new RectangleGeometry(hole)));
                }
                return;
            }
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = global::Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality }))
                context.DrawImage(bake.Bitmap, new Rect(bake.Bitmap.Size), new Rect(Bounds.Size));
        }
    }

    /// <summary>The frame: a rounded rectangle filled with the frame's gradient and outlined; a back adds an inner line.</summary>
    private sealed class FrameLayer(CardFace owner) : Control
    {
        public override void Render(DrawingContext context)
        {
            if (owner._printed) return;
            var tier = owner._tier;
            double scale = Bounds.Width / tier.Size.Width;
            double outline = Math.Max(1, tier.Outline * scale), radius = tier.Radius * scale;
            var frame = new Rect(Bounds.Size).Deflate(outline / 2);
            context.DrawRectangle(owner._frameBrush, new Pen(owner._outlineBrush, outline), frame, radius, radius);
            if (owner.TierName == "back")
            {
                var inset = new Rect(Bounds.Size).Deflate(Bounds.Width * .06);
                context.DrawRectangle(null, new Pen(owner._outlineBrush, Math.Max(1, outline * .8)), inset, radius * .7, radius * .7);
            }
        }
    }

    /// <summary>The rows window: measures its content at full height, shows what fits and reports whether the rest was cut.</summary>
    private sealed class RowsClip : Decorator
    {
        public bool Overflows { get; private set; }
        public IBrush? Background { get; init; }
        public RowsClip() { ClipToBounds = true; }
        protected override Size MeasureOverride(Size availableSize)
        {
            double pad = double.IsInfinity(availableSize.Width) ? 0 : Math.Max(2, availableSize.Width * .02);
            Padding = new Thickness(pad, pad * .5);
            Child?.Measure(new Size(Math.Max(0, availableSize.Width - pad * 2), double.PositiveInfinity));
            double needed = (Child?.DesiredSize.Height ?? 0) + pad;
            Overflows = !double.IsInfinity(availableSize.Height) && needed > availableSize.Height + .5;
            return new Size(double.IsInfinity(availableSize.Width) ? Child?.DesiredSize.Width ?? 0 : availableSize.Width,
                double.IsInfinity(availableSize.Height) ? needed : availableSize.Height);
        }
        protected override Size ArrangeOverride(Size finalSize)
        {
            Child?.Arrange(new Rect(Padding.Left, Padding.Top, Math.Max(0, finalSize.Width - Padding.Left - Padding.Right), Child.DesiredSize.Height));
            return finalSize;
        }
        public override void Render(DrawingContext context)
        {
            if (Background != null) context.DrawRectangle(Background, null, new Rect(Bounds.Size), Bounds.Width * .03, Bounds.Width * .03);
            base.Render(context);
        }
    }
}
