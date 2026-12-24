using System.Text.Json;

namespace PocketEngine.Client.Core;

/// <summary>The table's display settings: the language on screen, the text size (1 is Standard; Large is 1.5), and how cards move.</summary>
public sealed record ClientSettings(bool Spanish = false, double TextScale = 1)
{
    /// <summary>The text sizes Settings offers.</summary>
    public const double StandardText = 1, LargeText = 1.5;
    /// <summary>The animation speeds Settings offers, as how many times as long as planned everything takes.</summary>
    public const double FastPace = .7, NormalPace = 1, SlowPace = 1.5;
    public const string FullMotion = "full", ReducedMotion = "reduced";

    /// <summary>Whether cards travel (<see cref="FullMotion"/>) or fade (<see cref="ReducedMotion"/>); null until the player chooses, which follows the device.</summary>
    public string? Motion { get; init; }
    /// <summary>How long card motion takes, as a multiple of the planned times.</summary>
    public double AnimationPace { get; init; } = NormalPace;
    /// <summary>Whether cards fade, on a device that does or does not ask for less motion.</summary>
    public bool Reduces(bool device) => Motion == null ? device : Motion == ReducedMotion;

    /// <summary>These settings with any value Settings does not offer replaced by the default, so a hand-edited or older file cannot break the table.</summary>
    public ClientSettings Normalized() => this with
    {
        TextScale = TextScale is StandardText or LargeText ? TextScale : StandardText,
        Motion = Motion is FullMotion or ReducedMotion ? Motion : null,
        AnimationPace = AnimationPace is FastPace or NormalPace or SlowPace ? AnimationPace : NormalPace,
    };
}

/// <summary>
/// Remembers the display settings between launches (and across Android activity recreation) in a small JSON file beside the New match picks
/// (<see cref="ClientStorage"/>). A file that is missing, unreadable or from another version reads as the defaults (English, Standard text, motion as the device asks);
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
