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
public sealed record CardActionRow(string Kind, CardRowPresentation? Printed, ImmutableArray<ActionPresentation> Offers, string? Reason = null)
{
    public bool Usable => !Offers.IsEmpty;
}

/// <summary>
/// The Full-tier card shown over the board: the hover or hold preview (read-only, no dim), pinned inspection (read-only, the board
/// lightly dimmed) and the Active card's actions (C1), where its ability, attack and retreat rows become controls over the card.
/// Below the card, notes carry what the face cannot show (attached Energy, Tools, conditions, text cut from the rows) and the
/// controls for any other offer that belongs to the card.
/// </summary>
public sealed class CardInspection : Panel
{
    private const double Gap = 8, MaxCardWidth = 420, NotesMaxWidth = 440;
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
        Func<bool> authorized, Action close, IEnumerable<Control>? actions = null, bool passive = false, IReadOnlyList<CardActionRow>? rows = null)
    {
        Card = card; _passive = passive;
        SceneTextBlock.SetTier(this, "full");
        Name = passive ? "card_preview" : "card_inspection";
        Face = new CardFace(card, "full", spanish, scale, cache, art, authorized, ArtworkPriority.Full);
        var buttons = new List<Button>();
        Control? rowPanel = rows is { Count: > 0 } && !passive ? Rows(card, rows, spanish, scale, buttons) : null;
        ActionRows = buttons;
        _host = new CardHost(Face, rowPanel);
        Children.Add(_host);

        var notes = new StackPanel { Spacing = 6, Margin = new Thickness(12, 10) };
        // The Active's rows replace the printed rows and the notes: the board card already shows its Energy and markers.
        if (!passive && rowPanel == null) Notes(notes, card, spanish, scale, cache, art, authorized);
        if (rowPanel != null) Face.HideRows();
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

    /// <summary>The C1 rows: ability rows, then each attack, then retreat, drawn over the card's lower part.</summary>
    private static Control Rows(CardPresentation card, IReadOnlyList<CardActionRow> rows, bool spanish, double scale, List<Button> buttons)
    {
        var templates = CardTemplates.Default;
        var style = templates.Actions;
        var ink = new SolidColorBrush(templates.Color("actionRowInk"));
        var panel = new StackPanel { Spacing = style.Gap, Name = "action_rows" };
        Control Icon(EnergyType type)
        {
            var icon = new Grid { Width = style.Cost * scale, Height = style.Cost * scale, Children = { SemanticIcons.EnergyDisc(type) } };
            ToolTip.SetTip(icon, type.ToString());
            return icon;
        }
        StackPanel Icons(IEnumerable<EnergyType> types)
        {
            var icons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            foreach (var type in types) icons.Children.Add(Icon(type));
            return icons;
        }
        TextBlock Text(TextBlock block, IBrush brush) { block.Foreground = brush; return block; }
        var changedBox = templates.Box("badgeChanged");
        var changedInk = new SolidColorBrush(changedBox.Ink);
        Control Changed(Control value, string name) => new Border { Background = new SolidColorBrush(changedBox.Fill), Child = value, Name = name,
            CornerRadius = new CornerRadius(style.Cost * scale * changedBox.Radius), Padding = new Thickness(4 * scale, 1 * scale), VerticalAlignment = VerticalAlignment.Center };
        foreach (var row in rows)
        {
            var content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 8 };
            string label;
            switch (row.Kind)
            {
                case "ability":
                {
                    var tag = new Border { Background = new SolidColorBrush(templates.Color("abilityTag")), CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 1),
                        VerticalAlignment = VerticalAlignment.Center,
                        Child = Text(SceneText.Name(SceneText.T(spanish, "ability"), style.Tag * scale), new SolidColorBrush(templates.Color("abilityTagInk"))) };
                    content.Children.Add(tag);
                    var name = Text(SceneText.Name(row.Printed!.Name, style.Name * scale), new SolidColorBrush(templates.Color("ability")));
                    name.TextWrapping = TextWrapping.Wrap; name.TextTrimming = TextTrimming.None; name.VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetColumn(name, 1); Grid.SetColumnSpan(name, 2); content.Children.Add(name);
                    label = SceneText.T(spanish, "ability") + ": " + row.Printed.Name;
                    break;
                }
                case "attack":
                {
                    var printed = row.Printed!;
                    // The engine's cost and damage right now; a value an effect changed sits on the "changed" pill, as on the face.
                    if (printed.ShownCost.Length > 0 || printed.CostChanged)
                    {
                        Control cost = printed.ShownCost.Length > 0 ? Icons(printed.ShownCost) : Text(SceneText.Number("0", style.Damage * scale), changedInk);
                        content.Children.Add(printed.CostChanged ? Changed(cost, "attack_cost_changed") : cost);
                    }
                    var name = Text(SceneText.Name(printed.Name, style.Name * scale), ink);
                    name.TextWrapping = TextWrapping.Wrap; name.TextTrimming = TextTrimming.None; name.VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetColumn(name, 1); content.Children.Add(name);
                    if (printed.ShownDamage is { } damage)
                    {
                        Control value = Text(SceneText.Number(damage.ToString(CultureInfo.InvariantCulture), style.Damage * scale), printed.DamageChanged ? changedInk : ink);
                        if (printed.DamageChanged) value = Changed(value, "attack_damage_changed");
                        value.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(value, 2); content.Children.Add(value);
                    }
                    label = printed.Name;
                    break;
                }
                default:
                {
                    var name = Text(SceneText.Name(SceneText.T(spanish, "retreat-short"), style.Name * scale), ink);
                    name.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumnSpan(name, 2); content.Children.Add(name);
                    int retreat = card.Face?.ShownRetreatCost ?? 0;
                    Control cost = retreat > 0 || card.Face?.RetreatCostChanged != true ? Icons(Enumerable.Repeat(EnergyType.Colorless, retreat))
                        : Text(SceneText.Number("0", style.Damage * scale), changedInk);
                    if (card.Face?.RetreatCostChanged == true) cost = Changed(cost, "retreat_changed");
                    Grid.SetColumn(cost, 2); content.Children.Add(cost);
                    label = SceneText.T(spanish, "retreat-cost");
                    break;
                }
            }
            if (row.Printed is { Text.Length: > 0 } withText && !string.IsNullOrWhiteSpace(withText.Text))
            {
                var text = Text(Wrapped(withText.Text, style.Text * scale), ink);
                Grid.SetRow(text, 1); Grid.SetColumnSpan(text, 3); content.Children.Add(text);
            }
            // An unavailable row greys its text and icons, never its background: the row stays opaque over the card's printed rows.
            if (!row.Usable) content.Opacity = style.UnavailableOpacity;
            // An unavailable row says why under its greyed content, at full strength so it stays readable.
            Control body = content;
            if (!row.Usable && !string.IsNullOrWhiteSpace(row.Reason))
            {
                var reason = Text(Wrapped(row.Reason, style.Text * scale), ink);
                reason.Name = "unavailable_reason"; reason.FontStyle = FontStyle.Italic;
                body = new StackPanel { Spacing = 2, Children = { content, reason } };
                label += ". " + row.Reason;
            }
            // The row's own surface is its content, so the theme's disabled (translucent) button background cannot show through.
            var surface = new Border
            {
                Child = body, MinHeight = style.RowHeight, Padding = new Thickness(10, 6), CornerRadius = new CornerRadius(style.Radius),
                Background = new SolidColorBrush(templates.Color("actionRow")), BorderBrush = ClientTheme.Brush("buttonLine"), BorderThickness = new Thickness(1),
                Name = "action_row_surface",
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
            // A usable row wears the shared availability ring; an unavailable row is greyed.
            var ring = new Border { IsHitTestVisible = false, CornerRadius = new CornerRadius(style.Radius + templates.Ring.Width), Name = "action_ring" };
            CardTile.ApplyRing(ring, null, row.Usable, false);
            ring.CornerRadius = new CornerRadius(style.Radius + ring.BorderThickness.Left);
            var cell = new Grid { Children = { button, ring } };
            panel.Children.Add(cell);
        }
        return panel;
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

    /// <summary>The Full face at a given width and, for C1, the action rows over its lower part, inside its sides.</summary>
    private sealed class CardHost : Panel
    {
        private readonly CardFace _face;
        private readonly Control? _rows;
        // A soft shadow lifts the card off the board.
        private readonly Border _shadow = new() { Background = Brushes.Transparent, IsHitTestVisible = false,
            BoxShadow = new BoxShadows(new BoxShadow { Blur = 18, OffsetY = 4, Color = Color.Parse("#55000000") }) };
        public bool HasRows => _rows != null;
        public double FaceWidth { get; private set; }
        public CardHost(CardFace face, Control? rows)
        {
            _face = face; _rows = rows;
            Children.Add(_shadow); Children.Add(face);
            if (rows != null) Children.Add(rows);
        }
        internal static double Aspect { get { var tier = CardTemplates.Default.Tier("full"); return tier.Size.Width / tier.Size.Height; } }
        protected override Size MeasureOverride(Size availableSize)
        {
            double w = double.IsInfinity(availableSize.Width) ? MaxCardWidth : availableSize.Width, h = w / Aspect;
            _face.Measure(new Size(w, h)); _shadow.Measure(new Size(w, h));
            double height = h;
            if (_rows != null)
            {
                var (slot, art) = RowArea();
                _rows.Measure(new Size(w * slot.Width, double.PositiveInfinity));
                height = Math.Max(h, h * art.Y + _rows.DesiredSize.Height + h * .02);
            }
            return new Size(w, height);
        }
        /// <summary>The Full Pokémon face's printed-rows slot and art window, as fractions of the card.</summary>
        private (Rect Rows, Rect Art) RowArea()
        {
            // The printed card places them in card-parts.json.
            if (_face is { IsPrinted: true, Card: { } printed }) { var parts = CardParts.Default; return (parts.Fraction(PrintedCard.RowsBox(printed, parts)), parts.Fraction(PrintedCard.ArtBox(printed, parts))); }
            var slots = CardTemplates.Default.Tier("full").For("pokemon");
            return (slots.First(s => s.Name == "rows").Rect, slots.First(s => s.Name == "art").Rect);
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
                // The rows take the printed rows' place. Taller rows grow up over the art, never above it, and only then past the card's bottom,
                // so the weakness and retreat bar stays visible whenever the rows fit.
                var (slot, art) = RowArea();
                double rowsHeight = _rows.DesiredSize.Height;
                double top = Math.Max(h * art.Y, Math.Min(h * slot.Y, h * slot.Bottom - rowsHeight));
                _rows.Arrange(new Rect(w * slot.X, top, w * slot.Width, rowsHeight));
            }
            return finalSize;
        }
    }
}
