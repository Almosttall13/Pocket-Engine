using Avalonia;
using Avalonia.Controls;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The player's HUD bar: flush with the bottom of the window, over the hand, under the stage's left edge (owner, 2026-12-18). Its width and
/// height are the stage's "hud" zone's. It takes no input, so a card under it can still be tapped, held and dragged.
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

    /// <summary>The stage was laid out: the bar's left edge in this panel, its width and its height.</summary>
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
        Placed = new Rect(_zone.X, finalSize.Height - _zone.Height, _zone.Width, _zone.Height);
        foreach (var child in Children) child.Arrange(Placed);
        return finalSize;
    }
}
