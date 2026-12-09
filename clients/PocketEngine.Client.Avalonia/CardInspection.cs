using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

public sealed class CardInspection : Border
{
    public CardPresentation Card { get; }
    /// <summary>The Full-tier card face at the top of the details.</summary>
    public CardFace Face { get; }
    public ScrollViewer DetailsScroll { get; }
    public CardInspection(CardPresentation card, bool spanish, double scale, ArtworkCache cache, ArtworkSource? art,
        Func<bool> authorized, Action close, IEnumerable<Control>? actions = null, bool passive = false)
    {
        Card = card;
        SceneTextBlock.SetTier(this, "full");
        Name = "card_inspection";
        Background = ClientTheme.Brush("surface"); BorderBrush = ClientTheme.Brush("surfaceLine");
        BorderThickness = new Thickness(1); CornerRadius = new CornerRadius(12); Padding = new Thickness(14);
        Margin = new Thickness(8); MaxWidth = 440;
        HorizontalAlignment = HorizontalAlignment.Center; VerticalAlignment = VerticalAlignment.Stretch;
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 8 };
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var title = SceneText.Name(passive ? SceneText.T(spanish, "card-preview") : SceneText.T(spanish, "card-details"), 14 * scale); title.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(title);
        var done = new Button { Content = SceneText.Prose(SceneText.T(spanish, "close"), 14 * scale), MinHeight = 48, MinWidth = 64 };
        done.IsVisible = !passive;
        done.Click += (_, _) => close(); Grid.SetColumn(done, 1); top.Children.Add(done); root.Children.Add(top);
        if (!passive) AttachedToVisualTree += (_, _) => done.Focus();
        var body = new StackPanel { Spacing = 10 };
        if (actions != null) foreach (var action in actions) body.Children.Add(action);
        // The card itself, drawn by the shared renderer at the Full tier; the details below keep everything the face cannot show.
        Face = new CardFace(card, "full", spanish, scale, cache, art, authorized, ArtworkPriority.Full) { MaxWidth = 412, HorizontalAlignment = HorizontalAlignment.Center };
        body.Children.Add(Face);
        var face = card.Face;
        if ((card.MaxHp ?? face?.PrintedHp) is { } maximum)
        {
            var hp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            hp.Children.Add(SceneText.Prose(SceneText.T(spanish, "hp-remaining"), 14 * scale));
            hp.Children.Add(SceneText.Number($"{Math.Max(0, maximum - card.Damage)} / {maximum}", 20 * scale));
            body.Children.Add(hp);
            if (face?.PrintedHp is { } printed && printed != maximum)
                body.Children.Add(SceneText.Prose(SceneText.T(spanish, "printed-hp") + " " + printed.ToString(System.Globalization.CultureInfo.InvariantCulture), 12 * scale));
        }
        if (face != null)
        {
            // When the face's rows could not show everything, the complete text follows here at the user's text scale.
            var complete = new StackPanel { Spacing = 6, IsVisible = false, Name = "complete_text" };
            foreach (var row in face.Abilities.Concat(face.Attacks))
            {
                var rowName = SceneText.Name(row.Name, 16 * scale); rowName.TextWrapping = TextWrapping.Wrap; rowName.TextTrimming = TextTrimming.None;
                complete.Children.Add(rowName);
                if (!string.IsNullOrWhiteSpace(row.Text)) complete.Children.Add(SceneText.Prose(row.Text, 15 * scale));
            }
            if (!string.IsNullOrWhiteSpace(face.RulesText)) complete.Children.Add(SceneText.Prose(face.RulesText, 15 * scale));
            body.Children.Add(complete);
            Face.LayoutUpdated += (_, _) => { if (complete.IsVisible != Face.RowsOverflow) complete.IsVisible = Face.RowsOverflow; };
            foreach (var tool in face.Tools)
            {
                var toolName = SceneText.Name(tool.Name, 16 * scale); toolName.TextWrapping = TextWrapping.Wrap; toolName.TextTrimming = TextTrimming.None;
                body.Children.Add(toolName); body.Children.Add(SceneText.Prose(tool.Text, 14 * scale));
            }
            if (face.EvolutionStackCount > 0)
            {
                body.Children.Add(SceneText.Prose(SceneText.T(spanish, "evolution-stack"), 14 * scale));
                body.Children.Add(SceneText.Number(face.EvolutionStackCount.ToString(System.Globalization.CultureInfo.InvariantCulture), 17 * scale));
            }
        }
        else if (!string.IsNullOrWhiteSpace(card.Description))
        {
            var complete = new StackPanel { IsVisible = false, Name = "complete_text", Children = { SceneText.Prose(card.Description, 15 * scale) } };
            body.Children.Add(complete);
            Face.LayoutUpdated += (_, _) => { if (complete.IsVisible != Face.RowsOverflow) complete.IsVisible = Face.RowsOverflow; };
        }
        if (!card.AttachedEnergy.IsEmpty)
        {
            body.Children.Add(SceneText.Prose(SceneText.T(spanish, "attached-energy"), 14 * scale));
            var energies = new WrapPanel(); foreach (var energy in card.AttachedEnergy) energies.Children.Add(SemanticIcons.Energy(energy, 22 * scale)); body.Children.Add(energies);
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
