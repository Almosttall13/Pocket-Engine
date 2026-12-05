using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

public sealed class CardInspection : Border
{
    public CardPresentation Card { get; }
    public ScrollViewer DetailsScroll { get; }
    public CardInspection(CardPresentation card, bool spanish, double scale, ArtworkCache cache, ArtworkSource? art,
        Func<bool> authorized, Action close, IEnumerable<Control>? actions = null, bool passive = false)
    {
        Card = card;
        SceneTextBlock.SetTier(this, "full");
        Name = "card_inspection";
        Background = Brush.Parse(CardTile.FrameColor(card)); BorderBrush = Brush.Parse("#57736B");
        BorderThickness = new Thickness(1); CornerRadius = new CornerRadius(12); Padding = new Thickness(14);
        Margin = new Thickness(8); MaxWidth = 440;
        HorizontalAlignment = HorizontalAlignment.Center; VerticalAlignment = VerticalAlignment.Stretch;
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 8 };
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var title = SceneText.Name(passive ? SceneText.L(spanish, "Card preview", "Vista previa") : SceneText.L(spanish, "Card details", "Detalles"), 14 * scale); title.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(title);
        var done = new Button { Content = SceneText.Prose(SceneText.L(spanish, "Close", "Cerrar"), 14 * scale), MinHeight = 48, MinWidth = 64 };
        done.IsVisible = !passive;
        done.Click += (_, _) => close(); Grid.SetColumn(done, 1); top.Children.Add(done); root.Children.Add(top);
        if (!passive) AttachedToVisualTree += (_, _) => done.Focus();
        var body = new StackPanel { Spacing = 10 };
        if (actions != null) foreach (var action in actions) body.Children.Add(action);
        var name = SceneText.Name(card.Face?.Name ?? card.Name, 24 * scale); name.TextWrapping = TextWrapping.Wrap; name.TextTrimming = TextTrimming.None; body.Children.Add(name);
        var face = card.Face;
        body.Children.Add(SceneText.Prose((face?.Stage ?? "") + " · " + string.Join(" / ", face?.Types ?? []), 13 * scale));
        if ((card.MaxHp ?? face?.PrintedHp) is { } maximum)
        {
            var hp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            hp.Children.Add(SceneText.Prose(SceneText.L(spanish, "HP remaining", "PS restantes"), 14 * scale));
            hp.Children.Add(SceneText.Number($"{Math.Max(0, maximum - card.Damage)} / {maximum}", 20 * scale));
            body.Children.Add(hp);
            body.Children.Add(SceneText.Prose(SceneText.L(spanish, "Printed HP", "PS impresos"), 12 * scale));
            body.Children.Add(SceneText.Number(face?.PrintedHp?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "—", 16 * scale));
        }
        body.Children.Add(new Border { Height = 185, Background = Brush.Parse("#F6F4EB"), CornerRadius = new CornerRadius(6), Child = new LeasedArtwork(cache, art, authorized, priority: ArtworkPriority.Full) });
        if (face == null) body.Children.Add(SceneText.Prose(card.Description, 15 * scale));
        else
        {
            if (face.EvolvesFrom != null) body.Children.Add(SceneText.Prose(SceneText.L(spanish, "Evolves from ", "Evoluciona de ") + face.EvolvesFrom, 14 * scale));
            foreach (var row in face.Abilities.Concat(face.Attacks))
            {
                var block = new StackPanel { Spacing = 5, Margin = new Thickness(0, 4) };
                var rowName = SceneText.Name(row.Name, 18 * scale); rowName.TextWrapping = TextWrapping.Wrap; rowName.TextTrimming = TextTrimming.None;
                block.Children.Add(rowName);
                if (!row.Cost.IsEmpty)
                {
                    var costs = new WrapPanel { Orientation = Orientation.Horizontal };
                    foreach (var energy in row.Cost) costs.Children.Add(SemanticIcons.Energy(energy, 22 * scale, cache, authorized));
                    block.Children.Add(costs);
                }
                if (row.PrintedDamage.HasValue) block.Children.Add(SceneText.Number(row.PrintedDamage.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), 22 * scale));
                if (!string.IsNullOrWhiteSpace(row.Text)) block.Children.Add(SceneText.Prose(row.Text, 15 * scale));
                body.Children.Add(block);
            }
            if (!string.IsNullOrWhiteSpace(face.RulesText)) body.Children.Add(SceneText.Prose(face.RulesText, 15 * scale));
            if (face.Weakness != null) body.Children.Add(SceneText.Prose(SceneText.L(spanish, "Weakness: ", "Debilidad: ") + face.Weakness, 14 * scale));
            if (face.RetreatCost.HasValue)
            {
                body.Children.Add(SceneText.Prose(SceneText.L(spanish, "Retreat cost", "Coste de retirada"), 14 * scale));
                body.Children.Add(SceneText.Number(face.RetreatCost.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), 17 * scale));
            }
            foreach (var tool in face.Tools)
            {
                var toolName = SceneText.Name(tool.Name, 16 * scale); toolName.TextWrapping = TextWrapping.Wrap; toolName.TextTrimming = TextTrimming.None;
                body.Children.Add(toolName); body.Children.Add(SceneText.Prose(tool.Text, 14 * scale));
            }
            if (face.EvolutionStackCount > 0)
            {
                body.Children.Add(SceneText.Prose(SceneText.L(spanish, "Evolution stack", "Cadena evolutiva"), 14 * scale));
                body.Children.Add(SceneText.Number(face.EvolutionStackCount.ToString(System.Globalization.CultureInfo.InvariantCulture), 17 * scale));
            }
        }
        if (!card.AttachedEnergy.IsEmpty)
        {
            body.Children.Add(SceneText.Prose(SceneText.L(spanish, "Attached Energy", "Energía unida"), 14 * scale));
            var energies = new WrapPanel(); foreach (var energy in card.AttachedEnergy) energies.Children.Add(SemanticIcons.Energy(energy, 22 * scale, cache, authorized)); body.Children.Add(energies);
        }
        if (!card.StatusConditions.IsEmpty)
        {
            var conditions = new WrapPanel(); foreach (var condition in card.StatusConditions) conditions.Children.Add(SemanticIcons.Condition(condition, 22 * scale, cache, authorized));
            body.Children.Add(conditions); body.Children.Add(SceneText.Prose(string.Join(", ", card.StatusConditions), 14 * scale));
        }
        foreach (var effect in card.StandingEffects) body.Children.Add(SceneText.Prose(effect, 14 * scale));
        if (!string.IsNullOrWhiteSpace(art?.Credit)) body.Children.Add(SceneText.Prose(art.Credit, 12 * scale));
        DetailsScroll = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        Grid.SetRow(DetailsScroll, 1); root.Children.Add(DetailsScroll); Child = root;
    }
}
