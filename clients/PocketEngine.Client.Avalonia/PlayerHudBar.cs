using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The player's HUD bar: flush with the bottom of the window, over the hand, under the stage's left edge (owner, 2026-12-18). The table's
/// <see cref="TableGeometry"/> places it, with the width and height of the stage's "hud" zone. It takes no input, so a card under it can still be tapped, held and dragged.
/// </summary>
public sealed class PlayerHudBar : Panel
{
    private string? _key;
    private Rect _zone;

    public PlayerHudBar() { Name = "player_hud"; IsHitTestVisible = false; }

    /// <summary>The bar's place in the window, as last laid out.</summary>
    public Rect Placed { get; private set; }

    /// <summary>Draws the bar again when <paramref name="key"/>, what it shows, changed.</summary>
    internal void Show(string key, Func<Control> draw)
    {
        if (key == _key) return;
        _key = key;
        Children.Clear(); Children.Add(draw());
    }

    /// <summary>The table's geometry changed: the bar's place in this panel.</summary>
    internal void Follow(Rect zone)
    {
        if (zone == _zone) return;
        _zone = zone; InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children) child.Measure(_zone.Size);
        return default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Placed = _zone;
        foreach (var child in Children) child.Arrange(Placed);
        return finalSize;
    }

    /// <summary>A clock outline for the reserved timer slot, in a 24x24 box.</summary>
    private static readonly Geometry Clock = Geometry.Parse("M12,2.5 A9.5,9.5 0 1 1 11.99,2.5 Z M12,6.5 L12,12 L15.5,14");

    /// <summary>
    /// A HUD bar, the player's or the opponent's: the player's name (truncated, full name in the tooltip), the reserved timer slot (a clock and room for mm:ss; empty
    /// until a time-limit feature exists), and one pip per point (pips and the clock keep their size at large text) the ruleset asks for, filled as they are won. A ruleset without a target,
    /// or with more than ten, shows the count instead. The bar's accessible name says whose bar it is and carries the count
    /// ("You, Player 1, Points 1 / 3").
    /// </summary>
    internal static Control Draw(string who, string side, int points, int? target, bool opponent, double scale, bool spanish)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 * scale, VerticalAlignment = VerticalAlignment.Center };
        var name = SceneText.Prose(who, 11 * scale); name.Foreground = ClientTheme.Brush("hudInk"); name.VerticalAlignment = VerticalAlignment.Center;
        name.TextWrapping = TextWrapping.NoWrap; name.TextTrimming = TextTrimming.CharacterEllipsis; name.MaxWidth = 84 * scale;
        ToolTip.SetTip(name, who); row.Children.Add(name);
        var timer = new StackPanel { Name = "hud_timer", Orientation = Orientation.Horizontal, Spacing = 2 * scale, VerticalAlignment = VerticalAlignment.Center };
        timer.Children.Add(new global::Avalonia.Controls.Shapes.Path { Data = Clock, Stroke = ClientTheme.Brush("hudMuted"), StrokeThickness = 2, Stretch = Stretch.Uniform,
            Width = 10, Height = 10, VerticalAlignment = VerticalAlignment.Center });
        // The mm:ss slot keeps its width so the pips do not move when a time limit arrives; it draws nothing yet.
        var clock = SceneText.Number("00:00", 11 * scale); clock.Opacity = 0; clock.VerticalAlignment = VerticalAlignment.Center; timer.Children.Add(clock);
        AutomationProperties.SetName(timer, SceneText.T(spanish, "time")); row.Children.Add(timer);
        if (target is > 0 and <= 10)
        {
            var pips = new StackPanel { Name = "hud_pips", Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
            for (int i = 0; i < target; i++)
                pips.Children.Add(new Ellipse { Width = 10, Height = 10, StrokeThickness = 1.5,
                    Fill = ClientTheme.Brush(i < points ? "pointWon" : "pointOpen"), Stroke = ClientTheme.Brush("pointLine") });
            row.Children.Add(pips);
        }
        else
        {
            var count = SceneText.Number(points.ToString(System.Globalization.CultureInfo.InvariantCulture), 11 * scale);
            count.Foreground = ClientTheme.Brush("hudInk"); count.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(count);
        }
        var bar = new Border { Name = "hud_bar", Background = ClientTheme.Brush("hud"), Padding = new Thickness(8 * scale, 2),
            CornerRadius = opponent ? new CornerRadius(0, 0, 0, 8) : new CornerRadius(0, 8, 0, 0),
            Child = new PlateBox { HorizontalAlignment = HorizontalAlignment.Left, Child = row } };
        AutomationProperties.SetName(bar, side + ", " + who + ", " + SceneText.T(spanish, "points") + " " + points.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + (target is { } goal ? " / " + goal.ToString(System.Globalization.CultureInfo.InvariantCulture) : ""));
        return bar;
    }
}
