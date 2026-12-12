using System.Text.Json;

namespace PocketEngine.Client.Core;

/// <summary>The table's display settings: the language on screen and the text size (1 is Standard; Large is 1.5).</summary>
public sealed record ClientSettings(bool Spanish = false, double TextScale = 1)
{
    /// <summary>The text sizes Settings offers.</summary>
    public const double StandardText = 1, LargeText = 1.5;

    /// <summary>These settings with any value Settings does not offer replaced by the default, so a hand-edited or older file cannot break the table.</summary>
    public ClientSettings Normalized() => TextScale is StandardText or LargeText ? this : this with { TextScale = StandardText };
}

/// <summary>
/// Remembers the display settings between launches (and across Android activity recreation) in a small JSON file beside the New match picks
/// (<see cref="ClientStorage"/>). A file that is missing, unreadable or from another version reads as the defaults (English, Standard text);
/// a failed write is ignored, as for <see cref="NewMatchPreferences"/>.
/// </summary>
public static class SettingsStore
{
    private static string? FilePath => ClientStorage.PathOf("settings.json");
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    public static ClientSettings Load()
    {
        try
        {
            return FilePath is { } path && File.Exists(path)
                ? (JsonSerializer.Deserialize<ClientSettings>(File.ReadAllText(path), Options) ?? new()).Normalized() : new();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { return new(); }
    }

    public static void Save(ClientSettings settings)
    {
        try
        {
            if (FilePath is not { } path) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(settings.Normalized(), Options));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Console.WriteLine("Settings were not saved: " + error.GetType().Name); }
    }
}
