namespace PocketEngine.Client.Core;

/// <summary>
/// The files of the player's own decks (Milestone 8 B2): one JSON file per deck in "my-decks" beside the settings (<see cref="ClientStorage"/>), named by the deck's id,
/// so a damaged file can only cost its own deck. This class moves text; what a deck is, the App's catalog says.
/// </summary>
public sealed class SavedDeckFiles
{
    private const string Extension = ".json";
    private readonly Func<string?> _folder;
    /// <summary>The decks where there is no folder.</summary>
    private readonly Dictionary<string, string> _unsaved = new(StringComparer.OrdinalIgnoreCase);
    private SavedDeckFiles(Func<string?> folder) => _folder = folder;

    /// <summary>The decks kept on this device. Where the platform has no folder for them, they last as long as the app runs.</summary>
    public static SavedDeckFiles OnDevice() => new(() => ClientStorage.PathOf("my-decks"));
    /// <summary>Decks that are never written to the device, for checks and verification builds.</summary>
    public static SavedDeckFiles InMemory() => new(() => null);

    /// <summary>Every deck's text by id. A file that is there but cannot be opened has an empty text, so the deck is still listed.</summary>
    public IReadOnlyDictionary<string, string> Load()
    {
        if (_folder() is not { } folder) return new Dictionary<string, string>(_unsaved, StringComparer.OrdinalIgnoreCase);
        var decks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!Directory.Exists(folder)) return decks;
            foreach (string path in Directory.EnumerateFiles(folder, "*" + Extension).Order(StringComparer.Ordinal))
            {
                string text = "";
                try { text = File.ReadAllText(path); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Console.WriteLine("A saved deck could not be opened: " + error.GetType().Name); }
                decks[Path.GetFileNameWithoutExtension(path)] = text;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Console.WriteLine("The saved decks could not be listed: " + error.GetType().Name); }
        return decks;
    }

    /// <summary>Whether a deck of this id is there, also one that <see cref="Load"/> could not list.</summary>
    public bool Exists(string id) => _folder() is { } folder ? Path.Exists(Path.Combine(folder, id + Extension)) : _unsaved.ContainsKey(id);

    /// <summary>Writes a deck. False when it could not be written; the file that was there is then still whole.</summary>
    public bool Write(string id, string text)
    {
        if (_folder() is not { } folder) { _unsaved[id] = text; return true; }
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, id + Extension), next = path + ".new";
            // Written beside the file, down to the disk, and moved over it: an app that is killed meanwhile leaves the old file whole.
            using (var stream = new FileStream(next, FileMode.Create, FileAccess.Write))
            {
                stream.Write(System.Text.Encoding.UTF8.GetBytes(text));
                stream.Flush(flushToDisk: true);
            }
            File.Move(next, path, overwrite: true);
            // The game waits for this: on a busy or nearly full device the disk can take long.
            double took = System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds;
            if (took > 200) Console.WriteLine($"Saving a deck took {took:0} ms.");
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Console.WriteLine("The deck was not saved: " + error.GetType().Name); return false; }
    }

    /// <summary>Deletes a deck. False when its file could not be deleted.</summary>
    public bool Delete(string id)
    {
        if (_folder() is not { } folder) { _unsaved.Remove(id); return true; }
        try
        {
            string path = Path.Combine(folder, id + Extension);
            if (File.Exists(path)) File.Delete(path);
            return !Path.Exists(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Console.WriteLine("The deck was not deleted: " + error.GetType().Name); return false; }
    }
}
