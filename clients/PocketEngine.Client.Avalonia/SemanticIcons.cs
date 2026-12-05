using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

public static class SemanticIcons
{
    private static readonly string Revision = typeof(SemanticIcons).Assembly.ManifestModule.ModuleVersionId.ToString();
    // Explicit sheet coordinates; enum order puts Dragon and Colorless in a different order.
    public static IReadOnlyDictionary<EnergyType, Rect> EnergyCrops { get; } = new Dictionary<EnergyType, Rect>
    {
        [EnergyType.Grass] = new(33, 29, 120, 120), [EnergyType.Fire] = new(170, 30, 120, 120),
        [EnergyType.Water] = new(307, 32, 120, 120), [EnergyType.Lightning] = new(444, 33, 120, 120),
        [EnergyType.Psychic] = new(582, 33, 120, 120), [EnergyType.Fighting] = new(33, 163, 120, 120),
        [EnergyType.Darkness] = new(172, 164, 120, 120), [EnergyType.Metal] = new(308, 164, 120, 120),
        [EnergyType.Colorless] = new(444, 164, 120, 120), [EnergyType.Dragon] = new(583, 165, 120, 120),
    };
    public static IReadOnlyDictionary<StatusCondition, string> ConditionFiles { get; } = new Dictionary<StatusCondition, string>
    {
        [StatusCondition.Burned] = "burn", [StatusCondition.Confused] = "confusion", [StatusCondition.Paralyzed] = "paralysis",
        [StatusCondition.Poisoned] = "poison", [StatusCondition.Asleep] = "sleep",
    };
    public static Control Energy(EnergyType type, double size, ArtworkCache cache, Func<bool> authorized)
    {
        var crop = EnergyCrops[type];
        return Icon(new(SceneResources.ResourceRoot + "Icons/energy.jpg", "Owner-supplied Energy sheet", "energy-sheet-v1:" + Revision),
            new(crop.X / 736, crop.Y / 329, crop.Width / 736, crop.Height / 329), type.ToString(), size, cache, authorized);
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
