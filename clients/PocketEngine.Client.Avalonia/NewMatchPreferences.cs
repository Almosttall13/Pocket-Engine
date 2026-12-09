using System.Text.Json;

namespace PocketEngine.Client.Avalonia;

/// <summary>The last New match picks: your deck, the AI's deck (or Random), and the ruleset the Developer section chose. Any of them may be missing.</summary>
public sealed record NewMatchPicks(string? PlayerDeck = null, string? OpponentDeck = null, bool OpponentRandom = true, string? RulesetId = null);

/// <summary>
/// Remembers the New match picks between launches in a small JSON file under the user's local application data (on Android, the app's own
/// files). A file that is missing, unreadable or from another version reads as no picks; a failed write is ignored. The picks are names only:
/// a deck or ruleset that has since gone, or cannot be played, is simply not preselected.
/// </summary>
public static class NewMatchPreferences
{
    /// <summary>The folder the file is kept in; set by checks to a scratch folder. Null uses the default.</summary>
    public static string? Folder { get; set; }
    private static string? FilePath
    {
        get
        {
            string? folder = Folder;
            if (folder == null)
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (local.Length == 0) return null;
                folder = Path.Combine(local, "PocketEngine");
            }
            return Path.Combine(folder, "new-match.json");
        }
    }
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    public static NewMatchPicks Load()
    {
        try { return FilePath is { } path && File.Exists(path) ? JsonSerializer.Deserialize<NewMatchPicks>(File.ReadAllText(path), Options) ?? new() : new(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { return new(); }
    }

    public static void Save(NewMatchPicks picks)
    {
        try
        {
            if (FilePath is not { } path) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(picks, Options));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Console.WriteLine("New match picks were not saved: " + error.GetType().Name); }
    }
}
