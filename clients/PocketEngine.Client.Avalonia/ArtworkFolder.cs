using Avalonia.Platform;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// Card artwork is not shipped with the client. It is read at run time from a local folder laid out like
/// data/images (artwork.json beside webp/). The client reads WebP only; PNG masters under png/ are never opened,
/// so a staged folder (clients/tools/Export-Artwork.ps1) holds no PNGs. A card whose WebP is absent gets the
/// neutral placeholder face.
/// </summary>
public static class ArtworkFolder
{
    /// <summary>Environment variable that names the artwork folder explicitly.</summary>
    public const string EnvironmentVariable = "POCKET_ENGINE_ARTWORK";

    /// <summary>Folders searched, in order: the environment variable, "artwork" beside the app,
    /// the user's local application data, then data/images of a repository checkout above the app.</summary>
    public static IEnumerable<string> Candidates()
    {
        if (Environment.GetEnvironmentVariable(EnvironmentVariable) is { Length: > 0 } explicitFolder) yield return explicitFolder;
        yield return Path.Combine(AppContext.BaseDirectory, "artwork");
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
        if (!relative.StartsWith("webp/", StringComparison.Ordinal) || !relative.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)
            || relative.Contains("..", StringComparison.Ordinal) || relative.Contains('\\') || relative.Contains(':')) return null;
        string full = Path.GetFullPath(Path.Combine(root, relative));
        string prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, StringComparison.Ordinal) && File.Exists(full) ? full : null;
    }

    /// <summary>Opens an artwork source: a packaged avares:// resource (icons) or a local artwork file.</summary>
    public static Stream Open(ArtworkSource source) => source.Path.StartsWith("avares://", StringComparison.Ordinal)
        ? AssetLoader.Open(new Uri(source.Path))
        : new FileStream(source.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.SequentialScan);
}
