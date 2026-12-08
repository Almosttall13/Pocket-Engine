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
    /// <summary>Energy is drawn, not loaded: a coloured disc with the type's standard one-letter abbreviation.</summary>
    public static IReadOnlyDictionary<EnergyType, (string Fill, string Letter)> EnergyGlyphs { get; } = new Dictionary<EnergyType, (string, string)>
    {
        [EnergyType.Grass] = ("#3E9A48", "G"), [EnergyType.Fire] = ("#D9472B", "R"),
        [EnergyType.Water] = ("#2D7FC4", "W"), [EnergyType.Lightning] = ("#E3B81E", "L"),
        [EnergyType.Psychic] = ("#8A4FA0", "P"), [EnergyType.Fighting] = ("#B5602A", "F"),
        [EnergyType.Darkness] = ("#2F3B48", "D"), [EnergyType.Metal] = ("#8A949C", "M"),
        [EnergyType.Dragon] = ("#A88B22", "N"), [EnergyType.Colorless] = ("#E4E1D8", "C"),
    };
    public static IReadOnlyDictionary<StatusCondition, string> ConditionFiles { get; } = new Dictionary<StatusCondition, string>
    {
        [StatusCondition.Burned] = "burn", [StatusCondition.Confused] = "confusion", [StatusCondition.Paralyzed] = "paralysis",
        [StatusCondition.Poisoned] = "poison", [StatusCondition.Asleep] = "sleep",
    };
    public static Control Energy(EnergyType type, double size)
    {
        var (fill, letter) = EnergyGlyphs[type];
        var background = Color.Parse(fill);
        bool light = background.R * .299 + background.G * .587 + background.B * .114 > 150;
        var grid = new Grid { Width = size, Height = size };
        grid.Children.Add(new Ellipse { Fill = new SolidColorBrush(background), Stroke = Brush.Parse("#5E655F"), StrokeThickness = Math.Max(.5, size / 28) });
        grid.Children.Add(new TextBlock
        {
            Text = letter, FontFamily = ClientFonts.Numbers, FontWeight = FontWeight.Black, FontSize = Math.Max(6, size * .58),
            Foreground = light ? Brush.Parse("#222826") : Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        });
        ToolTip.SetTip(grid, type.ToString());
        return grid;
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
