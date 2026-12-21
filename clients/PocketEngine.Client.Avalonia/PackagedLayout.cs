using Avalonia.Platform;

namespace PocketEngine.Client.Avalonia;

/// <summary>The layout data packaged with the client, Assets/Layout/table.json, parsed once. Only the loading is here: the data and the
/// geometry worked out from it are portable (<see cref="TableLayout"/>, <see cref="TableGeometry"/>).</summary>
public static class PackagedLayout
{
    private static readonly Lazy<TableLayout> Packaged = new(() =>
    {
        using var input = AssetLoader.Open(new Uri(SceneResources.ResourceRoot + "Layout/table.json"));
        using var reader = new StreamReader(input);
        return TableLayout.Parse(reader.ReadToEnd());
    });
    public static TableLayout Default => Packaged.Value;
}
