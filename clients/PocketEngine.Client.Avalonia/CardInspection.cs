using System.Collections.Immutable;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// One of the Active card's action rows (board C1): an ability, an attack or retreat, with the current offers that perform it. A row
/// with no offer is drawn but unavailable. Rows come from the card's printed rows and the engine's offers, never from client rules.
/// </summary>
/// <param name="Reason">For an unavailable row: why the engine refuses it right now, ready to show; null when usable or no reason was given.</param>
/// <param name="CostUnmet">The engine refuses it because the attached Energy does not pay its cost.</param>
public sealed record CardActionRow(string Kind, CardRowPresentation? Printed, ImmutableArray<ActionPresentation> Offers, string? Reason = null, bool CostUnmet = false)
{
    public bool Usable => !Offers.IsEmpty;

    /// <summary>
    /// For a cost the engine says is not met: which of its Energy the attached Energy does not pay, to draw grey. An attached Energy pays a
    /// cost of its own type first; what is left pays Colorless.
    /// </summary>
    public static ImmutableArray<bool> Unpaid(ImmutableArray<EnergyType> cost, ImmutableArray<EnergyType> attached)
    {
        var left = attached.ToList();
        var unpaid = new bool[cost.Length];
        for (int i = 0; i < cost.Length; i++) if (cost[i] != EnergyType.Colorless) unpaid[i] = !left.Remove(cost[i]);
        for (int i = 0; i < cost.Length; i++)
            if (cost[i] == EnergyType.Colorless && !(unpaid[i] = left.Count == 0)) left.RemoveAt(left.Count - 1);
        return [.. unpaid];
    }
}

/// <summary>
/// The Full-tier card shown over the board: the hover or hold preview (read-only, no dim), pinned inspection (read-only, the board
/// lightly dimmed) and the Active card's actions (C1), where its ability, attack and retreat rows become controls over the card.
/// Below the card, notes carry what the face cannot show (attached Energy, Tools, conditions, text cut from the rows) and the
/// controls for any other offer that belongs to the card.
/// </summary>
public sealed class CardInspection : Panel
{
    /// <summary>About the width the enlarged Active has on a 360 dp phone, which the plates' text and rows are sized for.</summary>
    private const double PhoneCardWidth = 270;
    private const double Gap = 8, MaxCardWidth = OverlaySurface.FullCardMaxWidth, NotesMaxWidth = 440;
    private readonly CardHost _host;
    private readonly StackPanel? _buttons;
    private readonly bool _passive;
    public CardPresentation Card { get; }
    /// <summary>The Full-tier card face.</summary>
    public CardFace Face { get; }
    /// <summary>The notes below the card; hidden when there is nothing the face does not already show.</summary>
    public ScrollViewer DetailsScroll { get; }
    /// <summary>The Active card's action rows, each a button whose Tag is its <see cref="CardActionRow"/>; empty for read-only inspection.</summary>
    public IReadOnlyList<Button> ActionRows { get; }
    /// <summary>The card's rectangle (the face alone, without rows that run past its bottom) in this control's coordinates after the last arrange.</summary>
    public Rect CardBounds { get; private set; }

    public CardInspection(CardPresentation card, bool spanish, double scale, ArtworkCache cache, ArtworkSource? art,
        Func<bool> authorized, Action close, IEnumerable<Control>? actions = null, bool passive = false, IReadOnlyList<CardActionRow>? rows = null,
        Func<string, ArtworkSource?>? toolArt = null)
    {
        Card = card; _passive = passive;
        SceneTextBlock.SetTier(this, "full");
        Name = passive ? "card_preview" : "card_inspection";
        // Under the action plates the card is drawn without its abilities and attacks: the plates carry them, text included.
        bool plates = rows is { Count: > 0 } && !passive;
        Face = new CardFace(plates ? UnderPlates(card) : card, "full", spanish, scale, cache, art, authorized, ArtworkPriority.Full);
        var buttons = new List<Button>();
        ActionStack? rowPanel = plates ? Rows(card, rows!, spanish, scale, buttons) : null;
        ActionRows = buttons;
        // Over the plates, a marker for each attached Tool (the board card shows only the first).
        var tools = !plates ? [] : (card.Face?.Tools ?? []).Select(tool =>
        {
            var marker = new ToolMarker(1, scale, cache, toolArt?.Invoke(tool.DefinitionKey), authorized, alone: true) { IsHitTestVisible = false };
            global::Avalonia.Automation.AutomationProperties.SetName(marker, tool.Name);
            return marker;
        }).ToArray();
        // A Pokémon's plates come with what it has right now: the HP left over the printed HP, and its Energy in a line below retreat.
        bool pokemon = plates && PrintedCard.TrainerKind(card.Face) == null;
        var hp = pokemon ? LiveHp(card, spanish) : null;
        _host = new CardHost(Face, rowPanel, tools, hp, hp == null ? default : PrintedCard.HpAndType(card.Face!, spanish), pokemon ? EnergyLine(card, spanish, scale) : null);
        Children.Add(_host);

        var notes = new StackPanel { Spacing = 6, Margin = new Thickness(12, 10) };
        // The Active's rows replace the printed rows and the notes: the board card already shows its Energy and markers.
        if (!passive && rowPanel == null) Notes(notes, card, spanish, scale, cache, art, authorized);
        DetailsScroll = new ScrollViewer
        {
            Content = notes, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Name = "card_notes",
        };
        var surface = new Border { Background = ClientTheme.Brush("surface"), BorderBrush = ClientTheme.Brush("surfaceLine"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12), Child = DetailsScroll, IsVisible = notes.Children.Any(c => c.IsVisible) };
        Children.Add(surface);
        _notes = surface;
        if (actions?.ToArray() is { Length: > 0 } extra && !passive)
        {
            _buttons = new StackPanel { Spacing = 8 };
            foreach (var action in extra) _buttons.Children.Add(action);
            Children.Add(_buttons);
        }
        // Text the rows could not show joins the notes only while it is cut.
        if (notes.Children.OfType<Control>().FirstOrDefault(c => c.Name == "complete_text") is { } complete)
            Face.LayoutUpdated += (_, _) =>
            {
                if (complete.IsVisible == Face.RowsOverflow) return;
                complete.IsVisible = Face.RowsOverflow;
                surface.IsVisible = notes.Children.Any(c => c.IsVisible);
            };
    }
    private readonly Border _notes;
    /// <summary>Retreat is packed tighter than the other plates, so a cost of five leaves the printed weakness bonus beside it in view.</summary>
    private const double RetreatPadding = 7;

    /// <summary>Everything the face does not show, in reading order. Nothing is added for the preview, which is the face alone.</summary>
    private static void Notes(StackPanel body, CardPresentation card, bool spanish, double scale, ArtworkCache cache, ArtworkSource? art, Func<bool> authorized)
    {
        var face = card.Face;
        // The printed card shows printed HP; what this Pokémon has left is said here.
        if (PrintedCards.Prints(card) && (card.Damage > 0 || card.MaxHp is { } changedMax && changedMax != face!.PrintedHp))
        {
            int most = card.MaxHp ?? face!.PrintedHp ?? 0;
            body.Children.Add(SceneText.Prose(SceneText.T(spanish, "hp") + " " + Math.Max(0, most - card.Damage).ToString(CultureInfo.InvariantCulture)
                + " / " + most.ToString(CultureInfo.InvariantCulture), 13 * scale));
        }
        if (face?.PrintedHp is { } printed && card.MaxHp is { } maximum && printed != maximum)
            body.Children.Add(SceneText.Prose(SceneText.T(spanish, "printed-hp") + " " + printed.ToString(CultureInfo.InvariantCulture), 13 * scale));
        // What the face draws on a "changed" pill, said in words with the printed value: the face only shows the value in force.
        if (face is { RetreatCostChanged: true })
            body.Children.Add(Wrapped(SceneText.T(spanish, "printed-retreat") + " " + (face.RetreatCost ?? 0).ToString(CultureInfo.InvariantCulture)
                + " · " + SceneText.T(spanish, "now") + " " + (face.ShownRetreatCost ?? 0).ToString(CultureInfo.InvariantCulture), 13 * scale));
        foreach (var attack in face?.Attacks ?? [])
        {
            if (attack.CostChanged)
                body.Children.Add(Wrapped(attack.Name + ": " + SceneText.T(spanish, "printed-cost") + " " + Energies(attack.Cost, spanish)
                    + " · " + SceneText.T(spanish, "now") + " " + Energies(attack.ShownCost, spanish), 13 * scale));
            if (attack.DamageChanged)
                body.Children.Add(Wrapped(attack.Name + ": " + SceneText.T(spanish, "printed-damage") + " " + (attack.PrintedDamage ?? 0).ToString(CultureInfo.InvariantCulture)
                    + " · " + SceneText.T(spanish, "now") + " " + (attack.ShownDamage ?? 0).ToString(CultureInfo.InvariantCulture), 13 * scale));
        }
        {
            // When the face's rows could not show everything, the complete text follows here at the user's text scale.
            var complete = new StackPanel { Spacing = 6, IsVisible = false, Name = "complete_text" };
            if (face != null)
            {
                foreach (var row in face.Abilities.Concat(face.Attacks))
                {
                    var rowName = SceneText.Name(row.Name, 15 * scale); rowName.TextWrapping = TextWrapping.Wrap; rowName.TextTrimming = TextTrimming.None;
                    complete.Children.Add(rowName);
                    if (!string.IsNullOrWhiteSpace(row.Text)) complete.Children.Add(Wrapped(row.Text, 14 * scale));
                }
                if (!string.IsNullOrWhiteSpace(face.RulesText)) complete.Children.Add(Wrapped(face.RulesText, 14 * scale));
            }
            else if (!string.IsNullOrWhiteSpace(card.Description)) complete.Children.Add(Wrapped(card.Description, 14 * scale));
            if (complete.Children.Count > 0) body.Children.Add(complete);
        }
        if (face != null)
        {
            foreach (var tool in face.Tools)
            {
                var toolName = SceneText.Name(tool.Name, 15 * scale); toolName.TextWrapping = TextWrapping.Wrap; toolName.TextTrimming = TextTrimming.None;
                body.Children.Add(toolName); body.Children.Add(Wrapped(tool.Text, 13 * scale));
            }
            if (face.EvolutionStackCount > 0)
                body.Children.Add(SceneText.Prose(SceneText.T(spanish, "evolution-stack") + " " + face.EvolutionStackCount.ToString(CultureInfo.InvariantCulture), 13 * scale));
        }
        if (!card.AttachedEnergy.IsEmpty)
        {
            body.Children.Add(SceneText.Prose(SceneText.T(spanish, "attached-energy"), 13 * scale));
            var energies = new WrapPanel(); foreach (var energy in card.AttachedEnergy) energies.Children.Add(SemanticIcons.Energy(energy, 22 * scale)); body.Children.Add(energies);
        }
        if (!card.StatusConditions.IsEmpty)
        {
            var conditions = new WrapPanel(); foreach (var condition in card.StatusConditions) conditions.Children.Add(SemanticIcons.Condition(condition, 22 * scale, cache, authorized));
            body.Children.Add(conditions); body.Children.Add(SceneText.Prose(string.Join(", ", card.StatusConditions), 13 * scale));
        }
        foreach (var effect in card.StandingEffects) body.Children.Add(Wrapped(effect, 13 * scale));
        if (!string.IsNullOrWhiteSpace(art?.Credit)) body.Children.Add(Wrapped(art.Credit, 11 * scale));
    }

    private static string Energies(IEnumerable<EnergyType> cost, bool spanish)
    {
        var names = cost.Select(type => SceneText.Energy(type, spanish)).ToArray();
        return names.Length == 0 ? "0" : string.Join(", ", names);
    }

    private static TextBlock Wrapped(string text, double size)
    {
        var block = SceneText.Prose(text, size); block.TextWrapping = TextWrapping.Wrap; block.TextTrimming = TextTrimming.None;
        return block;
    }

    /// <summary>The card as drawn under its action plates: without the abilities, attacks and (a Trainer's) effect the plates carry.</summary>
    public static CardPresentation UnderPlates(CardPresentation card) => card.Face is not { } face ? card
        : card with { Face = face with { Abilities = [], Attacks = [], RulesText = PrintedCard.TrainerKind(face) != null ? "" : face.RulesText } };

    /// <summary>The C1 plates: abilities, then each attack, then retreat, stacked over the card's lower part.</summary>
    private static ActionStack Rows(CardPresentation card, IReadOnlyList<CardActionRow> rows, bool spanish, double scale, List<Button> buttons)
    {
        var templates = CardTemplates.Default;
        var style = templates.Actions;
        var dark = templates.Color("actionRowInk");
        // A Benched Pokémon brings its ability alone: it sits just under the art frame, where the card prints it.
        bool underArt = PrintedCard.TrainerKind(card.Face) == null && rows.All(r => r.Kind == "ability");
        var panel = new ActionStack(style, underArt) { Name = "action_rows" };
        // Every cost sits in a slot of one width, room for CostSlots Energy, so what follows it starts at the same place on every plate. The
        // Energy keeps its size at larger text, or the slot would leave the name no room.
        double disc = style.Cost + 2, slotWidth = disc * style.CostSlots;
        Control Slot(Control cost) => new Border { Name = "cost_slot", MinWidth = slotWidth, VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { cost } } };
        StackPanel Icons(ImmutableArray<EnergyType> types, bool unmet)
        {
            var icons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var unpaid = unmet ? CardActionRow.Unpaid(types, card.AttachedEnergy) : [];
            for (int i = 0; i < types.Length; i++) icons.Children.Add(Disc(types[i], unmet && unpaid[i], spanish));
            return icons;
        }
        TextBlock Text(TextBlock block, IBrush brush) { block.Foreground = brush; return block; }
        var changedBox = templates.Box("badgeChanged");
        var changedInk = new SolidColorBrush(changedBox.Ink);
        Control Changed(Control value, string name) => new Border { Background = new SolidColorBrush(changedBox.Fill), Child = value, Name = name,
            CornerRadius = new CornerRadius(style.Cost * scale * changedBox.Radius), Padding = new Thickness(name == "attack_damage_changed" ? 4 * scale : 2, 1), VerticalAlignment = VerticalAlignment.Center };
        foreach (var row in rows)
        {
            // Shaded left to right, edge, middle, edge; one plain grey when it cannot be used.
            var (edge, middle) = !row.Usable ? (templates.Color("actionUnavailable"), templates.Color("actionUnavailable"))
                : row.Kind == "retreat" ? (templates.Color("retreatPlate"), templates.Color("retreatPlateMiddle"))
                : card.Face is { Types: [var type, ..] } ? PlateOf(type)
                : PrintedCard.TrainerKind(card.Face) != null ? (templates.Color("stadiumPlate"), templates.Color("stadiumPlateMiddle"))
                : PlateOf(EnergyType.Colorless);
            var ink = new SolidColorBrush(Contrast(edge, dark) >= Contrast(edge, Colors.White) ? dark : Colors.White);
            var content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = row.Kind == "retreat" ? 5 : 8 };
            string label;
            switch (row.Kind)
            {
                case "ability":
                {
                    content.Children.Add(AbilityBadge(spanish, style.Tag * scale));
                    var name = Text(SceneText.Name(row.Printed!.Name, style.Name * scale), ink);
                    name.Name = "ability_label";
                    var line = OneLine(name); Grid.SetColumn(line, 1); Grid.SetColumnSpan(line, 2); content.Children.Add(line);
                    label = SceneText.T(spanish, "ability") + ": " + row.Printed.Name;
                    break;
                }
                case "attack":
                {
                    var printed = row.Printed!;
                    // The engine's cost and damage right now; a value an effect changed sits on the "changed" pill, as on the face.
                    // A cost of 0 shows nothing, changed or not (owner, 2026-12-18); its room stays, so the name keeps its place.
                    var cost = Icons(printed.ShownCost, row.CostUnmet);
                    content.Children.Add(Slot(printed is { CostChanged: true, ShownCost.Length: > 0 } ? Changed(cost, "attack_cost_changed") : cost));
                    var name = Text(SceneText.Name(printed.Name, style.Name * scale), ink);
                    name.Name = "attack_label";
                    var line = OneLine(name); Grid.SetColumn(line, 1); content.Children.Add(line);
                    if (printed.ShownDamage is { } damage)
                    {
                        Control value = Text(SceneText.Number(damage.ToString(CultureInfo.InvariantCulture), style.Damage * scale), printed.DamageChanged ? changedInk : ink);
                        if (printed.DamageChanged) value = Changed(value, "attack_damage_changed");
                        value.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(value, 2); content.Children.Add(value);
                    }
                    label = printed.Name;
                    // Which earlier Evolution a borrowed attack comes from is only spoken (owner, 2026-12-18: no context lines on the plates).
                    if (printed.FromName is { Length: > 0 } from) label += " (" + SceneText.T(spanish, "attack-from").Replace("{card}", from) + ")";
                    break;
                }
                default:
                {
                    // The cost on the left, the word on its right (the printed bar has them the other way round).
                    int retreat = card.Face?.ShownRetreatCost ?? 0;
                    bool changed = card.Face?.RetreatCostChanged == true;
                    var cost = Icons([.. Enumerable.Repeat(EnergyType.Colorless, retreat)], row.CostUnmet);
                    content.Children.Add(Slot(changed && retreat > 0 ? Changed(cost, "retreat_changed") : cost));
                    var name = Text(SceneText.Name(SceneText.T(spanish, "retreat-short"), style.Name * scale), ink);
                    name.Name = "retreat_label";
                    var line = OneLine(name); Grid.SetColumn(line, 1); content.Children.Add(line);
                    label = SceneText.T(spanish, "retreat-cost");
                    break;
                }
            }
            if (row.Printed is { Text.Length: > 0 } withText && !string.IsNullOrWhiteSpace(withText.Text))
            {
                var text = Text(Wrapped("", style.Text * scale), ink);
                EnergyText.Fill(text, withText.Text, spanish);
                Grid.SetRow(text, 1); Grid.SetColumnSpan(text, 3); content.Children.Add(text);
                global::Avalonia.Automation.AutomationProperties.SetName(text, withText.Text);
            }
            // Its grey shade and icons show that a plate is unavailable; why is only spoken.
            if (!row.Usable && !string.IsNullOrWhiteSpace(row.Reason)) label += ". " + row.Reason;
            // The plate's own surface is its content, so the theme's disabled (translucent) button background cannot show through.
            content.VerticalAlignment = VerticalAlignment.Center;
            var surface = new Border
            {
                Child = content, MinHeight = style.RowHeight, Padding = new Thickness(row.Kind == "retreat" ? RetreatPadding : 10, 6), CornerRadius = new CornerRadius(style.Radius),
                Background = Reflected(edge, middle), Name = "action_row_surface",
            };
            var button = new Button
            {
                Name = "action_row", Tag = row, Content = surface, Padding = new Thickness(0), MinHeight = style.RowHeight,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(style.Radius), IsEnabled = row.Usable,
            };
            button.Classes.Add("action-row");
            global::Avalonia.Automation.AutomationProperties.SetName(button, label);
            buttons.Add(button);
            // A usable ability or attack wears the strong availability ring; retreat never does.
            var ring = new Border { IsHitTestVisible = false, BorderBrush = new SolidColorBrush(templates.Color("ring")), Name = "action_ring" };
            CardTile.ApplyRing(ring, null, false, row.Usable && row.Kind != "retreat");
            ring.CornerRadius = new CornerRadius(style.Radius + ring.BorderThickness.Left);
            // A soft shadow lifts the plate off the card.
            var shadow = new Border { IsHitTestVisible = false, CornerRadius = new CornerRadius(style.Radius), Background = Brushes.Transparent,
                BoxShadow = new BoxShadows(new BoxShadow { Blur = 6, OffsetY = 2, Color = Color.Parse("#66000000") }) };
            panel.Add(new Grid { Children = { shadow, button, ring } }, content, row.Kind == "retreat");
        }
        return panel;
    }

    /// <summary>A name on one line: where it would not fit it is drawn smaller, never wrapped or cut.</summary>
    private static Viewbox OneLine(TextBlock name)
    {
        name.TextWrapping = TextWrapping.NoWrap; name.TextTrimming = TextTrimming.None;
        return new Viewbox { Child = name, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
    }

    /// <summary>The Energy attached to the Pokémon, one line under retreat: every Energy up to the room a cost has, then one of each type with its count. Null with none.</summary>
    private static Control? EnergyLine(CardPresentation card, bool spanish, double scale)
    {
        if (card.AttachedEnergy.IsEmpty) return null;
        var style = CardTemplates.Default.Actions;
        bool grouped = card.AttachedEnergy.Length > style.CostSlots;
        var line = new StackPanel { Orientation = Orientation.Horizontal, Name = "attached_energy_line", IsHitTestVisible = false, Spacing = grouped ? 6 : 0 };
        foreach (var (type, count) in grouped ? card.AttachedEnergy.GroupBy(e => e).Select(g => (g.Key, g.Count())) : card.AttachedEnergy.Select(e => (e, 1)))
        {
            var icon = Disc(type, false, spanish);
            if (!grouped) { line.Children.Add(icon); continue; }
            // In the card's ink with a thin outline against it: at large text a count runs onto the card's silver edge, where Darkness's white would be lost.
            var ink = CardParts.Default.Types[card.Face is { Types: [var own, ..] } ? own : EnergyType.Colorless].Ink;
            string text = count.ToString(CultureInfo.InvariantCulture);
            var number = new PrintedCard.OutlinedText(text, new Typeface(ClientFonts.Numbers, FontStyle.Normal, ClientFonts.NumbersWeight), style.Text * scale,
                new SolidColorBrush(ink), new SolidColorBrush(SemanticIcons.IsLight(ink) ? CardTemplates.Default.Color("actionRowInk") : Colors.White), 1.5)
                { Name = "attached_energy_count", VerticalAlignment = VerticalAlignment.Center };
            // Outlined text asks for no room of its own.
            number.Width = number.TextWidth + 3; number.Height = Math.Max(style.Cost + 2, style.Text * scale * 1.25);
            global::Avalonia.Automation.AutomationProperties.SetName(number, text);
            line.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Children = { icon, number } });
        }
        global::Avalonia.Automation.AutomationProperties.SetName(line, SceneText.T(spanish, "attached-energy") + ": " + Energies(card.AttachedEnergy, spanish));
        return line;
    }

    /// <summary>The HP left and the type symbol, over the printed HP: the board card's HP badge at the printed card's size (red when something changed the maximum).</summary>
    private static Border? LiveHp(CardPresentation card, bool spanish)
    {
        if (card.Face is not { Types: [var type, ..] } face || (card.MaxHp ?? face.PrintedHp) is not { } most) return null;
        var box = CardTemplates.Default.Box(card.MaxHp is { } live && live != face.PrintedHp ? "badgeChanged" : "badge");
        var slot = CardParts.Default.Texts["hp"];
        string left = Math.Max(0, most - card.Damage).ToString(CultureInfo.InvariantCulture);
        var number = SceneText.Number(left, slot.Size); number.Name = "live_hp_value"; number.Foreground = new SolidColorBrush(box.Ink);
        var line = OneLine(number); line.HorizontalAlignment = HorizontalAlignment.Right; line.Margin = new Thickness(0, 0, 9, 0);
        var symbol = new Border { Width = 52, Height = 52, CornerRadius = new CornerRadius(26), Background = Brushes.White, Padding = new Thickness(3), Child = SemanticIcons.EnergyDisc(type) };
        Grid.SetColumn(symbol, 1);
        var badge = new Border { Name = "live_hp", IsHitTestVisible = false, Background = new SolidColorBrush(box.Fill), Padding = new Thickness(14, 0, 6, 0),
            Child = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { line, symbol } } };
        global::Avalonia.Automation.AutomationProperties.SetName(badge, SceneText.T(spanish, "hp") + " " + left + " / " + most.ToString(CultureInfo.InvariantCulture));
        return badge;
    }

    /// <summary>An Energy on a white disc, as the printed cost has it.</summary>
    private static Border Disc(EnergyType type, bool unpaid, bool spanish)
    {
        double size = CardTemplates.Default.Actions.Cost;
        var icon = new Border { Width = size + 2, Height = size + 2, CornerRadius = new CornerRadius(size), Background = Brushes.White, Padding = new Thickness(1),
            Child = SemanticIcons.EnergyDisc(type, unpaid) };
        ToolTip.SetTip(icon, SceneText.Energy(type, spanish));
        return icon;
    }

    private static (Color Edge, Color Middle) PlateOf(EnergyType type)
    {
        var (edge, middle) = ClientContent.EnergyTypes[type].Plate;
        return (Color.Parse(edge), Color.Parse(middle));
    }

    /// <summary>A gradient that runs left to right and back: edge, middle, edge.</summary>
    private static LinearGradientBrush Reflected(Color edge, Color middle) => new()
    {
        StartPoint = new RelativePoint(0, .5, RelativeUnit.Relative), EndPoint = new RelativePoint(1, .5, RelativeUnit.Relative),
        GradientStops = { new GradientStop(edge, 0), new GradientStop(middle, .5), new GradientStop(edge, 1) },
    };

    /// <summary>The printed card's Ability badge (card-parts.json "ability"), drawn at text size.</summary>
    private static Control AbilityBadge(bool spanish, double size)
    {
        var text = SceneText.Prose(SceneText.T(spanish, "ability"), size);
        text.FontStyle = FontStyle.Italic; text.FontWeight = FontWeight.Bold; text.Foreground = Brushes.White;
        return new Border
        {
            Name = "ability_badge", Child = text, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(size, 1), CornerRadius = new CornerRadius(4),
            Background = Reflected(Color.Parse("#6F0717"), Color.Parse("#C8001E")), BorderBrush = new SolidColorBrush(Color.Parse("#8B8589")), BorderThickness = new Thickness(1.5),
        };
    }

    /// <summary>The WCAG contrast ratio of two opaque colours.</summary>
    internal static double Contrast(Color a, Color b)
    {
        static double Channel(byte value) { double c = value / 255d; return c <= .03928 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4); }
        static double Luminance(Color c) => .2126 * Channel(c.R) + .7152 * Channel(c.G) + .0722 * Channel(c.B);
        double x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
    }

    /// <summary>The plates, top to bottom, each placed across the card by its kind (card-templates.json "actions"). Its width is the card's.</summary>
    private sealed class ActionStack(CardActionStyle style, bool underArt) : Panel
    {
        private readonly List<(Control Plate, Control Head, bool Retreat)> _plates = [];
        private double _retreatHeight;
        public bool HasRetreat => _plates.Any(p => p.Retreat);
        public void Add(Control plate, Control head, bool retreat) { _plates.Add((plate, head, retreat)); Children.Add(plate); }

        /// <summary>Where the plates go across a card this wide. A retreat whose cost and word need more room starts further left.</summary>
        private (double X, double Width) Across(Control head, bool retreat, double card)
        {
            double left = card * style.Left, right = card * style.Right;
            if (retreat) left = Math.Max(left, Math.Min(card * style.RetreatLeft, right - head.DesiredSize.Width - 2 * RetreatPadding));
            return (left, right - left);
        }
        /// <summary>The top of the stack on a card this size, never above <paramref name="highest"/>.</summary>
        public double Top(double cardHeight, double highest) => underArt ? cardHeight * style.UnderArt : Math.Max(highest,
            (_retreatHeight > 0 ? cardHeight * style.RetreatCentre + _retreatHeight / 2 : cardHeight * style.Bottom) - DesiredSize.Height);

        protected override Size MeasureOverride(Size availableSize)
        {
            double height = 0;
            _retreatHeight = 0;
            foreach (var (plate, head, retreat) in _plates)
            {
                if (retreat) head.Measure(Size.Infinity);
                plate.Measure(new Size(Across(head, retreat, availableSize.Width).Width, double.PositiveInfinity));
                if (retreat) _retreatHeight = plate.DesiredSize.Height;
                height += plate.DesiredSize.Height + (height > 0 ? style.Gap : 0);
            }
            return new Size(availableSize.Width, height);
        }
        protected override Size ArrangeOverride(Size finalSize)
        {
            double y = 0;
            foreach (var (plate, head, retreat) in _plates)
            {
                var (x, width) = Across(head, retreat, finalSize.Width);
                plate.Arrange(new Rect(x, y, width, plate.DesiredSize.Height));
                y += plate.DesiredSize.Height + style.Gap;
            }
            return finalSize;
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsInfinity(availableSize.Width) ? MaxCardWidth : availableSize.Width;
        double height = double.IsInfinity(availableSize.Height) ? double.PositiveInfinity : availableSize.Height;
        double below = 0;
        if (_buttons != null) { _buttons.Measure(new Size(Math.Min(width, NotesMaxWidth), height)); below += _buttons.DesiredSize.Height + Gap; }
        // The notes keep at least a few lines when there is room; the card takes the rest.
        double notesFloor = _notes.IsVisible && !double.IsInfinity(height) ? Math.Min(120, height * .25) : 0;
        var tier = CardTemplates.Default.Tier("full");
        double aspect = tier.Size.Width / tier.Size.Height;
        double card = Math.Min(MaxCardWidth, width);
        if (!double.IsInfinity(height)) card = Math.Min(card, Math.Max(40, (height - below - (notesFloor > 0 ? notesFloor + Gap : 0)) * aspect));
        // The Active enlarges in place: about twice its board size, never the whole screen.
        if (_host.HasRows && !double.IsInfinity(height)) card = Math.Min(card, height * CardTemplates.Default.Actions.Height * aspect);
        // The plates run past the card's right edge; the card leaves them room inside the window.
        if (_host.HasRows) card = Math.Min(card, Math.Min(width * CardTemplates.Default.Actions.Width, width / (2 * CardTemplates.Default.Actions.Right - 1)));
        _host.Measure(new Size(card, double.PositiveInfinity));
        double used = _host.DesiredSize.Height + below;
        if (_notes.IsVisible)
        {
            _notes.Measure(new Size(Math.Min(width, NotesMaxWidth), Math.Max(0, height - used - Gap)));
            used += _notes.DesiredSize.Height + Gap;
        }
        double desiredWidth = Math.Max(_host.DesiredSize.Width, Math.Max(_notes.IsVisible ? _notes.DesiredSize.Width : 0, _buttons?.DesiredSize.Width ?? 0));
        return new Size(Math.Min(width, desiredWidth), double.IsInfinity(height) ? used : Math.Min(height, used));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double y = 0;
        // The preview centres its card in the area it was given; pinned inspection stacks from the top.
        if (_passive) y = Math.Max(0, (finalSize.Height - _host.DesiredSize.Height) / 2);
        var host = new Rect((finalSize.Width - _host.DesiredSize.Width) / 2, y, _host.DesiredSize.Width, _host.DesiredSize.Height);
        _host.Arrange(host);
        CardBounds = new Rect(host.X, host.Y, _host.FaceWidth, _host.FaceWidth / CardHost.Aspect);
        y += host.Height + Gap;
        if (_notes.IsVisible)
        {
            double w = Math.Min(finalSize.Width, NotesMaxWidth), h = Math.Max(0, Math.Min(_notes.DesiredSize.Height, finalSize.Height - y - (_buttons == null ? 0 : _buttons.DesiredSize.Height + Gap)));
            _notes.Arrange(new Rect((finalSize.Width - w) / 2, y, w, h)); y += h + Gap;
        }
        if (_buttons != null)
        {
            double w = Math.Min(finalSize.Width, NotesMaxWidth);
            _buttons.Arrange(new Rect((finalSize.Width - w) / 2, y, w, _buttons.DesiredSize.Height));
        }
        return finalSize;
    }

    /// <summary>The Full face at a given width and, for C1, the action plates over its lower part, a little past its right edge.</summary>
    private sealed class CardHost : Panel
    {
        private readonly CardFace _face;
        private readonly ActionStack? _rows;
        private readonly IReadOnlyList<ToolMarker> _tools;
        // A soft shadow lifts the card off the board.
        private readonly Border _shadow = new() { Background = Brushes.Transparent, IsHitTestVisible = false,
            BoxShadow = new BoxShadows(new BoxShadow { Blur = 18, OffsetY = 4, Color = Color.Parse("#55000000") }) };
        public bool HasRows => _rows != null;
        public double FaceWidth { get; private set; }
        private readonly Viewbox? _hp;
        private readonly Rect _hpAt;
        private readonly Control? _energy;
        public CardHost(CardFace face, ActionStack? rows, IReadOnlyList<ToolMarker> tools, Border? hp, Rect hpAt, Control? energy)
        {
            _face = face; _rows = rows; _tools = tools; _energy = energy;
            Children.Add(_shadow); Children.Add(face);
            if (rows != null) Children.Add(rows);
            Children.AddRange(tools);
            if (hp != null)
            {
                // Drawn in the printed card's units and scaled with it, a little larger than what it covers.
                _hpAt = hpAt.Inflate(new Thickness(10, 6));
                hp.Width = _hpAt.Width; hp.Height = _hpAt.Height; hp.CornerRadius = new CornerRadius(_hpAt.Height / 2);
                _hp = new Viewbox { Child = hp, IsHitTestVisible = false }; Children.Add(_hp);
            }
            if (energy != null) Children.Add(energy);
        }
        private static Rect OnCard(Rect units, double w) { double unit = w / CardParts.Default.Size.Width; return new Rect(units.X * unit, units.Y * unit, units.Width * unit, units.Height * unit); }
        /// <summary>The Energy line's top: just under retreat, or under the printed retreat bar when only an ability is drawn.</summary>
        private double EnergyTop(double h, double top)
        {
            var style = CardTemplates.Default.Actions;
            return Math.Max(_rows!.HasRetreat ? 0 : h * style.RetreatCentre + style.RowHeight / 2, top + _rows.DesiredSize.Height) + style.EnergyGap;
        }
        /// <summary>The size of a Tool marker over a card this wide whose plates start at <paramref name="top"/>: smaller when many Tools would pass the card's top.</summary>
        private Size ToolSize(double w, double top)
        {
            var style = CardTemplates.Default.Actions;
            var frame = CardParts.Default.Board.Tool.Frame;
            double width = w * style.Tool, height = width * frame.Height / frame.Width, room = Math.Max(1, top / Math.Max(1, _tools.Count) - style.Gap);
            return height <= room ? new Size(width, height) : new Size(width * room / height, room);
        }
        /// <summary>How much larger the plates and the Energy line are drawn than on a phone: with the card, so a larger card's plates keep their look.</summary>
        private static double Growth(double w) => Math.Max(1, w / PhoneCardWidth);
        private static void Draw(Control control, Point at, Size size, double growth)
        {
            control.RenderTransformOrigin = RelativePoint.TopLeft;
            control.RenderTransform = growth > 1 ? new ScaleTransform(growth, growth) : null;
            control.Arrange(new Rect(at * growth, size));
        }
        internal static double Aspect { get { var tier = CardTemplates.Default.Tier("full"); return tier.Size.Width / tier.Size.Height; } }
        protected override Size MeasureOverride(Size availableSize)
        {
            double w = double.IsInfinity(availableSize.Width) ? MaxCardWidth : availableSize.Width, h = w / Aspect;
            _face.Measure(new Size(w, h)); _shadow.Measure(new Size(w, h));
            double height = h;
            if (_rows != null)
            {
                // Everything over the card is laid out as on a card of the phone's size, then scaled.
                double grow = Growth(w), unitW = w / grow, unitH = h / grow;
                _rows.Measure(new Size(unitW, double.PositiveInfinity));
                double top = _rows.Top(unitH, unitH * ArtTop());
                height = Math.Max(unitH, top + _rows.DesiredSize.Height);
                _hp?.Measure(OnCard(_hpAt, w).Size);
                if (_energy != null) { _energy.Measure(Size.Infinity); height = Math.Max(height, EnergyTop(unitH, top) + _energy.DesiredSize.Height); }
                foreach (var tool in _tools) tool.Measure(ToolSize(unitW, top) * grow);
                height *= grow;
            }
            return new Size(w, height);
        }
        /// <summary>The top of the card's art window, as a fraction of the card.</summary>
        private double ArtTop()
        {
            // The printed card places it in card-parts.json.
            if (_face is { IsPrinted: true, Card: { } printed }) { var parts = CardParts.Default; return parts.Fraction(PrintedCard.ArtBox(printed, parts)).Y; }
            return CardTemplates.Default.Tier("full").For("pokemon").First(s => s.Name == "art").Rect.Y;
        }
        protected override Size ArrangeOverride(Size finalSize)
        {
            double w = finalSize.Width, h = w / Aspect;
            FaceWidth = w;
            _face.Arrange(new Rect(0, 0, w, h));
            var tier = CardTemplates.Default.Tier("full");
            _shadow.CornerRadius = new CornerRadius(tier.Radius * w / tier.Size.Width);
            _shadow.Arrange(new Rect(0, 0, w, h));
            if (_rows != null)
            {
                // Taller plates grow up over the art, never above it, and only then past the card's bottom.
                double grow = Growth(w), unitW = w / grow, unitH = h / grow, top = _rows.Top(unitH, unitH * ArtTop());
                Draw(_rows, new Point(0, top), new Size(unitW, _rows.DesiredSize.Height), grow);
                _hp?.Arrange(OnCard(_hpAt, w));
                if (_energy != null) Draw(_energy, new Point(unitW * CardTemplates.Default.Actions.Left, EnergyTop(unitH, top)), _energy.DesiredSize, grow);
                // The Tools stack up the card's left side from the plates, in line with the plates' left edge.
                var style = CardTemplates.Default.Actions;
                var size = ToolSize(unitW, top);
                for (int i = 0; i < _tools.Count; i++) _tools[i].Arrange(new Rect(new Point(unitW * style.Left, top - (i + 1) * (size.Height + style.Gap)) * grow, size * grow));
            }
            return finalSize;
        }
    }
}
