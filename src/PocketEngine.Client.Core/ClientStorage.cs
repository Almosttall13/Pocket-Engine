namespace PocketEngine.Client.Core;

/// <summary>The folder the client keeps its small preference files in: the user's local application data (on Android, the app's own files).</summary>
public static class ClientStorage
{
    /// <summary>Set by checks to a scratch folder. Null uses the default.</summary>
    public static string? Folder { get; set; }

    /// <summary>The full path of <paramref name="file"/> in the folder; null when the platform has no local application data.</summary>
    public static string? PathOf(string file)
    {
        string? folder = Folder;
        if (folder == null)
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (local.Length == 0) return null;
            folder = Path.Combine(local, "PocketEngine");
        }
        return Path.Combine(folder, file);
    }
}
