namespace PocketEngine.Client.Avalonia;

/// <summary>
/// Optional local content beside the packaged default: extra rulesets (rulesets/*.json), prepared matches (matches/*.pocketmatch) and decks
/// for a new match (decks/*.json; a deck of the same file name as a packaged one replaces it).
/// A prepared match is played under the ruleset its recording names, so a folder holding a new ruleset and a match recorded under
/// it shows that ruleset's table without a client change.
/// </summary>
public static class ContentFolder
{
    /// <summary>Environment variable that names the content folder explicitly.</summary>
    public const string EnvironmentVariable = "POCKET_ENGINE_CONTENT";

    /// <summary>Folders searched, in order: the environment variable, "content" beside the app, the host's external folder (Android),
    /// then the user's local application data.</summary>
    public static IEnumerable<string> Candidates()
    {
        if (Environment.GetEnvironmentVariable(EnvironmentVariable) is { Length: > 0 } explicitFolder) yield return explicitFolder;
        yield return Path.Combine(AppContext.BaseDirectory, "content");
        if (HostFolders.External is { Length: > 0 } external) yield return Path.Combine(external, "content");
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (local.Length > 0) yield return Path.Combine(local, "PocketEngine", "content");
    }

    /// <summary>The first candidate folder that exists, or null when there is no local content.</summary>
    public static string? Resolve() => Candidates().Select(Path.GetFullPath).FirstOrDefault(Directory.Exists);

    /// <summary>Files directly inside <paramref name="root"/>/<paramref name="folder"/> with the extension, in name order.</summary>
    public static IEnumerable<string> Files(string? root, string folder, string extension)
    {
        if (root == null || !Directory.Exists(Path.Combine(root, folder))) return [];
        return Directory.EnumerateFiles(Path.Combine(root, folder), "*" + extension, SearchOption.TopDirectoryOnly).Order(StringComparer.Ordinal);
    }
}
