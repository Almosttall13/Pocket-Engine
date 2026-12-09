using Avalonia.Platform;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// Card artwork is not shipped with the desktop client. It is read at run time from a local folder laid out like
/// data/images (artwork.json beside webp/), or, when no folder is found, from art the host packaged
/// (<see cref="HostFolders.PackagedArtwork"/>; the Android APK bundles the repository's WebP set). The client reads WebP only; PNG masters under png/ are never opened,
/// so a staged folder (clients/tools/Export-Artwork.ps1) holds no PNGs. A card whose WebP is absent gets the
/// neutral placeholder face.
/// </summary>
public static class ArtworkFolder
{
    /// <summary>Environment variable that names the artwork folder explicitly.</summary>
    public const string EnvironmentVariable = "POCKET_ENGINE_ARTWORK";

    /// <summary>Folders searched, in order: the environment variable, "artwork" beside the app, the host's external
    /// folder (Android), the user's local application data, then data/images of a repository checkout above the app.</summary>
    public static IEnumerable<string> Candidates()
    {
        if (Environment.GetEnvironmentVariable(EnvironmentVariable) is { Length: > 0 } explicitFolder) yield return explicitFolder;
        yield return Path.Combine(AppContext.BaseDirectory, "artwork");
        if (HostFolders.External is { Length: > 0 } external) yield return Path.Combine(external, "artwork");
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (local.Length > 0) yield return Path.Combine(local, "PocketEngine", "artwork");
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "data", "images", "artwork.json")))
            {
                yield return Path.Combine(directory.FullName, "data", "images");
                break;
            }
    }

    /// <summary>The first candidate folder that exists, or null when no artwork is installed.</summary>
    public static string? Resolve() => Candidates().Select(Path.GetFullPath).FirstOrDefault(Directory.Exists);

    /// <summary>The local WebP file for a manifest-relative path, or null if the path is not under webp/, is unsafe,
    /// or the file is absent.</summary>
    public static string? Locate(string root, string relative)
    {
        if (!IsShippedPath(relative)) return null;
        string full = Path.GetFullPath(Path.Combine(root, relative));
        string prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, StringComparison.Ordinal) && File.Exists(full) ? full : null;
    }

    /// <summary>The packaged WebP for a manifest-relative path under an avares:// root, or null if the path is unsafe
    /// or the package does not hold it.</summary>
    public static string? LocatePackaged(string packagedRoot, string relative)
    {
        if (!IsShippedPath(relative)) return null;
        var uri = new Uri(packagedRoot.TrimEnd('/') + "/" + relative);
        return AssetLoader.Exists(uri) ? uri.AbsoluteUri : null;
    }

    /// <summary>True for a safe manifest path of a shipped WebP: under webp/, ending .webp, no parent steps, drives or backslashes.</summary>
    private static bool IsShippedPath(string relative) => relative.StartsWith("webp/", StringComparison.Ordinal)
        && relative.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)
        && !relative.Contains("..", StringComparison.Ordinal) && !relative.Contains('\\') && !relative.Contains(':');

    /// <summary>Opens an artwork source: a packaged avares:// resource (icons) or a local artwork file.</summary>
    public static Stream Open(ArtworkSource source) => source.Path.StartsWith("avares://", StringComparison.Ordinal)
        ? AssetLoader.Open(new Uri(source.Path))
        : new FileStream(source.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.SequentialScan);
}
