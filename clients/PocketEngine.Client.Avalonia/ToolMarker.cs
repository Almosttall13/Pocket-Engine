using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The marker of a Pokémon's attached Tools: the first Tool's art in the owner's Tool frame, hanging over the board card's lower left
/// edge, with a +X badge at its bottom right for X more Tools. It prints no name (the inspection lists every Tool); a Tool without art
/// shows the Tool colour and a T. Everything sits where card-parts.json's board "tool" says, scaled with the card.
/// </summary>
public sealed class ToolMarker : Panel
{
    private readonly CardParts _parts = CardParts.Default.Board;
    private readonly double _textScale;
    private readonly Point _origin;
    private readonly Size _basis;
    private readonly Border _window;
    private readonly TextBlock _letter;
    private readonly Border? _badge;
    private readonly TextBlock? _count;

    /// <summary>The first Tool's art.</summary>
    public LeasedArtwork Artwork { get; }
    /// <summary>The Tool frame's picture.</summary>
    public LeasedArtwork Frame { get; }

    /// <param name="alone">The marker fills the box it is given instead of hanging where the board card has it.</param>
    public ToolMarker(int tools, double textScale, ArtworkCache cache, ArtworkSource? art, Func<bool> authorized, bool alone = false)
    {
        _origin = alone ? CardParts.Default.Board.Tool.Frame.Position : default;
        _basis = alone ? CardParts.Default.Board.Tool.Frame.Size : CardParts.Default.Board.Size;
        Name = "tool_marker"; ClipToBounds = false; _textScale = textScale;
        var tool = _parts.Tool;
        _letter = SceneText.Prose("T"); _letter.Name = "tool_letter"; _letter.Foreground = Brushes.White; _letter.TextWrapping = TextWrapping.NoWrap;
        _letter.HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Center; _letter.VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center;
        _letter.IsVisible = art == null;
        Artwork = new LeasedArtwork(cache, art, authorized, cover: true, coverAspect: tool.Art.Width / tool.Art.Height) { Name = "tool_art" };
        // The T stands in only for art that is missing or was refused, not while it loads.
        Artwork.ResultChanged += () => _letter.IsVisible = art == null || Artwork is { HasArtwork: false, LastResult: not null };
        _window = new Border { Background = new SolidColorBrush(tool.Fill), ClipToBounds = true, Child = new Panel { Children = { _letter, Artwork } } };
        Frame = new LeasedArtwork(cache, new ArtworkSource(SceneResources.ResourceRoot + tool.File, "Owner-supplied Tool frame",
            "tool-frame:" + typeof(ToolMarker).Assembly.ManifestModule.ModuleVersionId), authorized, cover: true, coverAspect: tool.Frame.Width / tool.Frame.Height) { Name = "tool_frame" };
        Children.Add(_window); Children.Add(Frame);
        if (tools > 1)
        {
            var style = CardTemplates.Default.Box("badge");
            _count = SceneText.Number("+" + (tools - 1).ToString(CultureInfo.InvariantCulture));
            _count.Name = "tool_count"; _count.Foreground = new SolidColorBrush(style.Ink); _count.TextWrapping = TextWrapping.NoWrap;
            _badge = new Border { Name = "tool_badge", Background = new SolidColorBrush(style.Fill), BorderBrush = Brushes.White, BorderThickness = new Thickness(1), Child = _count };
            Children.Add(_badge);
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        // The marker takes the card's size and asks for none of its own.
        if (double.IsFinite(availableSize.Width)) Fit(availableSize.Width);
        return default;
    }

    /// <summary>Layout rounds the marker's box between measure and arrange; a text size that followed that would be measured again for ever and never drawn.</summary>
    private static void SetTextSize(TextBlock text, double size) { if (Math.Abs(text.FontSize - size) > size * .02) text.FontSize = size; }

    private double Fit(double width)
    {
        double unit = width / _basis.Width;
        var tool = _parts.Tool;
        SetTextSize(_letter, Math.Max(1, tool.Art.Height * .7 * unit));
        if (_count != null && _badge != null)
        {
            SetTextSize(_count, Math.Max(tool.BadgeSize * unit, tool.BadgeMin * _textScale));
            _badge.Padding = new Thickness(_count.FontSize * .3, 0); _badge.CornerRadius = new CornerRadius(_count.FontSize * .6);
            _badge.Measure(Size.Infinity);
        }
        _window.Measure(tool.Art.Size * unit); Frame.Measure(tool.Frame.Size * unit);
        return unit;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double unit = Fit(finalSize.Width);
        var tool = _parts.Tool;
        // Units follow the card's width across and its height down, as the printed card's slots do.
        double down = finalSize.Height / _basis.Height;
        Rect At(Rect r) => new((r.X - _origin.X) * unit, (r.Y - _origin.Y) * down, r.Width * unit, r.Height * down);
        _window.Arrange(At(tool.Art)); Frame.Arrange(At(tool.Frame));
        _badge?.Arrange(new Rect(new Point((tool.BadgeCorner.X - _origin.X) * unit - _badge.DesiredSize.Width, (tool.BadgeCorner.Y - _origin.Y) * down - _badge.DesiredSize.Height), _badge.DesiredSize));
        return finalSize;
    }
}
