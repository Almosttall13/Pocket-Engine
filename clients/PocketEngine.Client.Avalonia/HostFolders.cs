namespace PocketEngine.Client.Avalonia;

/// <summary>
/// What a host adds to the search for card art and local content, set before the App starts.
/// Android sets <see cref="External"/> to the app's external files folder (Android/data/&lt;app&gt;/files on shared storage),
/// which <c>adb push</c> can write to on a release build where the private folder cannot be reached, and
/// <see cref="PackagedArtwork"/> to the WebP art bundled in the APK. Desktop hosts set neither.
/// </summary>
public static class HostFolders
{
    /// <summary>A folder the host can receive files into; its "artwork" and "content" subfolders are searched
    /// after the folders beside the app and before the user's local application data.</summary>
    public static string? External { get; set; }

    /// <summary>An avares:// folder laid out like data/images (webp/ beneath it) that holds art packaged with the host.
    /// Used only when no artwork folder is found, per card: a card the package lacks draws the placeholder face.</summary>
    public static string? PackagedArtwork { get; set; }
}
