using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

public static class SemanticIcons
{
    private static readonly string Revision = typeof(SemanticIcons).Assembly.ManifestModule.ModuleVersionId.ToString();
    /// <summary>Energy is drawn, not loaded: a coloured disc with the type's symbol, both from energy-types.json.</summary>
    public static IReadOnlyDictionary<EnergyType, (string Fill, string Letter)> EnergyGlyphs =>
        ClientContent.EnergyTypes.ToDictionary(p => p.Key, p => (p.Value.Fill, p.Value.Letter));
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<EnergyType, Geometry> Symbols = new();
    /// <summary>The type symbol's geometry, parsed once from its SVG path data in a 24x24 box.</summary>
    public static Geometry SymbolGeometry(EnergyType type) => Symbols.GetOrAdd(type, static t => StreamGeometry.Parse(ClientContent.EnergyTypes[t].Symbol));
    /// <summary>True when dark ink reads better than white on <paramref name="background"/>.</summary>
    public static bool IsLight(Color background) => background.R * .299 + background.G * .587 + background.B * .114 > 150;
    public static IReadOnlyDictionary<StatusCondition, string> ConditionFiles { get; } = new Dictionary<StatusCondition, string>
    {
        [StatusCondition.Burned] = "burn", [StatusCondition.Confused] = "confusion", [StatusCondition.Paralyzed] = "paralysis",
        [StatusCondition.Poisoned] = "poison", [StatusCondition.Asleep] = "sleep",
    };
    public static Control Energy(EnergyType type, double size)
    {
        var grid = new Grid { Width = size, Height = size };
        grid.Children.Add(EnergyDisc(type));
        ToolTip.SetTip(grid, type.ToString());
        return grid;
    }
    /// <summary>The disc and symbol of an Energy type, stretched to whatever square it is given.</summary>
    /// <param name="unpaid">Drawn in greys: an Energy of a cost the Pokémon does not have.</param>
    public static Control EnergyDisc(EnergyType type, bool unpaid = false)
    {
        var style = ClientContent.EnergyTypes[type];
        var background = Color.Parse(style.Fill);
        if (unpaid)
        {
            // Never light: a Colorless Energy is nearly white when it is paid.
            byte grey = (byte)Math.Min(140, background.R * .299 + background.G * .587 + background.B * .114);
            background = Color.FromRgb(grey, grey, grey);
        }
        var disc = new Grid { Name = "energy_" + type.ToString().ToLowerInvariant() + (unpaid ? "_unpaid" : "") };
        disc.Children.Add(new Ellipse { Fill = new SolidColorBrush(background), Stroke = Brush.Parse("#5E655F"), StrokeThickness = 1 });
        disc.Children.Add(new Viewbox
        {
            Stretch = Stretch.Uniform, Margin = new Thickness(0), RenderTransform = new ScaleTransform(.62, .62),
            Child = new global::Avalonia.Controls.Shapes.Path { Data = SymbolGeometry(type), Fill = IsLight(background) ? Brush.Parse("#222826") : Brushes.White, Width = 24, Height = 24, Stretch = Stretch.None },
        });
        return disc;
    }
    public static Control Condition(StatusCondition condition, double size, ArtworkCache cache, Func<bool> authorized) =>
        Icon(new(SceneResources.ResourceRoot + "Icons/asset-status-" + ConditionFiles[condition] + ".png", "Owner-supplied condition icon", "conditions-v1:" + Revision),
            null, condition.ToString(), size, cache, authorized);
    private static Control Icon(ArtworkSource source, Rect? crop, string label, double size, ArtworkCache cache, Func<bool> authorized)
    {
        var grid = new Grid { Width = size, Height = size, Clip = crop.HasValue ? new EllipseGeometry(new Rect(0, 0, size, size)) : null };
        var fallback = SceneText.Prose(label[..1], Math.Max(10, size * .65));
        fallback.HorizontalAlignment = HorizontalAlignment.Center; fallback.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(fallback);
        var image = new LeasedArtwork(cache, source, authorized, crop);
        image.ResultChanged += () => fallback.IsVisible = !image.HasArtwork;
        grid.Children.Add(image); ToolTip.SetTip(grid, label);
        return grid;
    }
}
