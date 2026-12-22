using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// A pick on the board that takes more than one tap (Milestone 6 G1): the buttons under the question, the type of Energy the next tap gives
/// or takes, and the counts over the Pokémon that have Energy picked on them.
/// </summary>
internal sealed class BoardPick(TableContext table)
{
    private readonly TableContext _table = table;
    /// <summary>The counts drawn over the Pokémon that have Energy picked on them, by Pokémon.</summary>
    private readonly Dictionary<string, Control> _counts = new(StringComparer.Ordinal);
    /// <summary>The type of Energy the player chose to go on with, for the choice it was chosen in.</summary>
    private (string Context, EnergyType Type)? _energyType;

    /// <summary>The type of Energy the next tap on a Pokémon gives or takes: the one chosen, else the next in turn. Null when the Pokémon alone says it.</summary>
    public EnergyType? TypeFor(ChoiceDraft draft) => !draft.AsksType ? null
        : _energyType is { } chosen && chosen.Context == draft.Choice.ContextId && draft.EnergyTypes.Contains(chosen.Type) ? chosen.Type : draft.NextType;
    /// <summary>Forgets the type that was chosen: the next tap takes the next type in turn.</summary>
    public void NextInTurn() => _energyType = null;
    /// <summary>The counts are no longer drawn.</summary>
    public void Clear() => _counts.Clear();

    /// <summary>
    /// Under the question on the board: the types of Energy to give or take, when a tap on a Pokémon does not say which, then a way to
    /// start again (or to pick nothing, where the effect allows it) and OK.
    /// </summary>
    public Control Controls(ChoiceDraft draft, DisplayStamp stamp)
    {
        var column = new StackPanel { Name = "board_pick_controls", Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
        if (draft.AsksType)
        {
            var types = new WrapPanel { Name = "choice_types", Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, ItemSpacing = 6, LineSpacing = 6 };
            var active = TypeFor(draft); var token = _table.Token;
            foreach (var type in draft.EnergyTypes)
            {
                var chip = new Button { Name = "choice_type_" + type.ToString().ToLowerInvariant(), Width = 48, Height = 48, MinHeight = 0, Padding = new Thickness(7), CornerRadius = new CornerRadius(24),
                    HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Content = SemanticIcons.Energy(type, 28) };
                chip.Classes.Add("pill");
                if (type == active) { chip.BorderBrush = ClientTheme.Brush("offer"); chip.BorderThickness = new Thickness(4); chip.Padding = new Thickness(5); }
                global::Avalonia.Automation.AutomationProperties.SetName(chip, ClientContent.EnergyTypes[type].Names.GetValueOrDefault(_table.Spanish ? "es" : "en") ?? type.ToString());
                _table.AddAdmission(_table.Choice, () => chip.IsEnabled = _table.Admits(stamp));
                chip.Click += (_, _) =>
                {
                    if (!token.IsLive) return;
                    _energyType = (draft.Choice.ContextId, type);
                    _table.View.RenderInteraction();
                };
                types.Children.Add(chip);
            }
            column.Children.Add(types);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center };
        if (_table.Choice.Trays.ClearButton(draft, stamp) is { } clear) buttons.Children.Add(clear);
        var ok = _table.Choice.OkButton(stamp);
        if (buttons.Children.Count > 0) ok.Width = 120;
        buttons.Children.Add(ok);
        column.Children.Add(buttons);
        return column;
    }

    /// <summary>What each Pokémon gets or gives up so far: the Energy type and how many, over the card. The question says which way it goes.</summary>
    public void AddCounts(ChoiceDraft draft, Panel layer)
    {
        string sign = draft.Choice.Kind == ChoiceKindView.Distribute ? "+" : "\u2212";
        foreach (var host in draft.Entries.Where(e => draft.CountOf(e.Id) > 0).GroupBy(e => e.Host!.InstanceId, StringComparer.Ordinal))
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            foreach (var entry in host)
            {
                var number = SceneText.Number(sign + draft.CountOf(entry.Id).ToString(CultureInfo.InvariantCulture), 15 * Math.Min(_table.TextScale, 1.2));
                number.VerticalAlignment = VerticalAlignment.Center; number.Foreground = ClientTheme.Brush("bannerInk");
                row.Children.Add(number);
                if (entry.Energy is { } type) row.Children.Add(SemanticIcons.Energy(type, 16));
            }
            var badge = new Border { Name = "choice_energy_count", Background = ClientTheme.Brush("banner"), BorderBrush = ClientTheme.Brush("offer"), BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(12), Padding = new Thickness(6, 2), Child = row, IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            _counts[host.Key] = badge;
            layer.Children.Add(badge);
        }
    }

    /// <summary>Puts each count on its Pokémon once the table is laid out.</summary>
    public void PlaceCounts(Panel layer)
    {
        foreach (var (host, badge) in _counts)
        {
            // In the middle of the card, clear of its name and HP above and its Energy below.
            var tile = _table.Table.Tiles.FirstOrDefault(t => t.IsEffectivelyVisible && t.Card.InstanceId == host);
            badge.IsVisible = tile != null;
            if (tile?.TranslatePoint(new Point(tile.Bounds.Width / 2, tile.Bounds.Height / 2), layer) is { } middle)
                ChoiceSurfaces.SetMargin(badge, new Thickness(Math.Round(Math.Max(0, middle.X - badge.Bounds.Width / 2)), Math.Round(Math.Max(0, middle.Y - badge.Bounds.Height / 2)), 0, 0));
        }
    }
}
