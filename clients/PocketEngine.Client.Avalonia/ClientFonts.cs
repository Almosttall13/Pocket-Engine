using Avalonia.Media;
using Avalonia.Media.Fonts;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The three text roles. The design faces (Gill Sans Nova Heavy and Book, Futura Heavy) are not stored in the repository: they are
/// read from a local font folder when it holds them. A role whose face is absent uses the bundled SIL Open Font License stand-in
/// (Inter ExtraBold, Inter Regular, Jost Black; see Assets/Fonts/NOTICE.md), so an install with no font folder looks the same as before.
/// </summary>
public static class ClientFonts
{
    /// <summary>Environment variable that names the font folder explicitly.</summary>
    public const string EnvironmentVariable = "POCKET_ENGINE_FONTS";
    private static readonly Uri LocalKey = new("fonts:pocket-engine-local");
    private static readonly FontFamily BundledNames = new("avares://PocketEngine.Client.Avalonia/Assets/Fonts/Names#Inter");
    private static readonly FontFamily BundledProse = new("avares://PocketEngine.Client.Avalonia/Assets/Fonts/Prose#Inter");
    private static readonly FontFamily BundledNumbers = new("avares://PocketEngine.Client.Avalonia/Assets/Fonts/Numbers#Jost");
    private static readonly Lazy<Faces> Resolved = new(Resolve);

    /// <summary>Pokémon, attack and ability names.</summary>
    public static FontFamily Names => Resolved.Value.Names.Family;
    /// <summary>Descriptions, rules and explanatory text.</summary>
    public static FontFamily Prose => Resolved.Value.Prose.Family;
    /// <summary>HP, damage and other numbers.</summary>
    public static FontFamily Numbers => Resolved.Value.Numbers.Family;
    public static FontWeight NamesWeight => Resolved.Value.Names.Weight;
    public static FontWeight ProseWeight => Resolved.Value.Prose.Weight;
    public static FontWeight NumbersWeight => Resolved.Value.Numbers.Weight;
    /// <summary>Which face each role uses, for logs and text-cache keys: "local" or "bundled" per role.</summary>
    public static string Identity => Resolved.Value.Identity;
    /// <summary>The font folder that supplied at least one face, or null when every role uses its bundled face.</summary>
    public static string? LocalFolder => Resolved.Value.Folder;

    /// <summary>File names looked for in the font folder (and its subfolders), per role, as the owner's font archives name them.</summary>
    public static IReadOnlyDictionary<string, string[]> LocalFiles { get; } = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["names"] = ["gillsansnova_heavy.ttf", "GillSansNova-Heavy.ttf", "GillSansNova-Heavy.otf"],
        ["prose"] = ["gillsansnova_book.ttf", "GillSansNova-Book.ttf", "GillSansNova-Book.otf"],
        ["numbers"] = ["Futura Heavy.otf", "FuturaHeavy.otf", "Futura-Heavy.otf", "futura_heavy.ttf"],
    };

    /// <summary>Folders searched, in order: the environment variable, "fonts" beside the app, then the user's local application data.</summary>
    public static IEnumerable<string> Candidates()
    {
        if (Environment.GetEnvironmentVariable(EnvironmentVariable) is { Length: > 0 } explicitFolder) yield return explicitFolder;
        yield return Path.Combine(AppContext.BaseDirectory, "fonts");
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (local.Length > 0) yield return Path.Combine(local, "PocketEngine", "fonts");
    }

    private sealed record Face(FontFamily Family, FontWeight Weight, bool Local);
    private sealed record Faces(Face Names, Face Prose, Face Numbers, string? Folder)
    {
        public string Identity => string.Join(",", (Names.Local ? "names:local:" + Names.Family.Name : "names:bundled"),
            (Prose.Local ? "prose:local:" + Prose.Family.Name : "prose:bundled"), (Numbers.Local ? "numbers:local:" + Numbers.Family.Name : "numbers:bundled"));
    }

    private static Faces Resolve()
    {
        Face names = new(BundledNames, FontWeight.ExtraBold, false), prose = new(BundledProse, FontWeight.Normal, false),
            numbers = new(BundledNumbers, FontWeight.Black, false);
        string? folder = Candidates().Select(Path.GetFullPath).FirstOrDefault(Directory.Exists);
        if (folder == null) return new(names, prose, numbers, null);
        LocalFontCollection? collection = null;
        Face? Load(string role)
        {
            var file = FindFile(folder, LocalFiles[role]);
            if (file == null) return null;
            try
            {
                collection ??= new LocalFontCollection(LocalKey);
                var face = collection.Add(file);
                if (face == null) return null;
                return new(new FontFamily(LocalKey.OriginalString + "#" + face.FamilyName), face.Weight, true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                Console.WriteLine("PocketEngine.Fonts: could not read " + file + ": " + error.Message);
                return null;
            }
        }
        var localNames = Load("names"); var localProse = Load("prose"); var localNumbers = Load("numbers");
        if (collection == null) return new(names, prose, numbers, null);
        FontManager.Current.AddFontCollection(collection);
        var faces = new Faces(localNames ?? names, localProse ?? prose, localNumbers ?? numbers, folder);
        Console.WriteLine("PocketEngine.Fonts: " + faces.Identity + " from " + folder);
        return faces;
    }

    private static string? FindFile(string folder, IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            try
            {
                var match = Directory.EnumerateFiles(folder, name, new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, MatchCasing = MatchCasing.CaseInsensitive })
                    .Order(StringComparer.Ordinal).FirstOrDefault();
                if (match != null) return match;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
        }
        return null;
    }

    /// <summary>Faces read from local files. Each face is registered under the family names the file itself reports.</summary>
    private sealed class LocalFontCollection(Uri key) : FontCollectionBase
    {
        public override Uri Key { get; } = key;
        public GlyphTypeface? Add(string path)
        {
            var bytes = File.ReadAllBytes(path);
            return TryAddGlyphTypeface(new MemoryStream(bytes, writable: false), out var face) ? face : null;
        }
    }
}
