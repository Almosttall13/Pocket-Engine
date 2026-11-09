using System.Reflection;
using System.Text.Json;

namespace PocketEngine;

/// <summary>
/// The closed list of card tags a Pokemon card may carry ("ancient", "ultra_beasts", ...), read from data/vocabulary/tags.json. A tag has no rules of its own:
/// a card says `"tags": ["ancient"]`, and an effect reads it through the `tag` check (a condition or a query filter). The list is data so a prototype card can use a new tag
/// without a code change; it is still closed, so a misspelt tag is refused at load instead of quietly matching nothing.
/// <see cref="Default"/> is the copy of the file embedded in the build (used when cards are loaded one file at a time); <see cref="FromFile"/> reads another.
/// </summary>
public sealed class TagVocabulary
{
    public IReadOnlyList<string> Names { get; }
    public IReadOnlyDictionary<string, string> Meanings { get; }

    private TagVocabulary(List<(string Name, string Text)> tags)
    {
        Names = tags.Select(t => t.Name).ToList();
        Meanings = tags.ToDictionary(t => t.Name, t => t.Text, StringComparer.Ordinal);
    }

    public bool IsKnown(string name) => Meanings.ContainsKey(name);

    public static TagVocabulary Default { get; } = Parse(ReadEmbedded(), "the embedded data/vocabulary/tags.json");

    public static TagVocabulary FromFile(string path) => Parse(File.ReadAllText(path), path);

    private static string ReadEmbedded()
    {
        var assembly = typeof(TagVocabulary).Assembly;
        using var stream = assembly.GetManifestResourceStream("PocketEngine.tags.json") ?? throw new InvalidDataException("the build does not embed data/vocabulary/tags.json");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static TagVocabulary Parse(string json, string source)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("tags", out var list) || list.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"{source}: expected {{ \"tags\": [ {{ \"name\": ..., \"text\": ... }} ] }}");
        var tags = new List<(string, string)>();
        foreach (var item in list.EnumerateArray())
        {
            var name = item.TryGetProperty("name", out var n) ? n.GetString() : null;
            if (string.IsNullOrWhiteSpace(name)) throw new InvalidDataException($"{source}: a tag has no `name`");
            if (name != name.Trim() || name.Any(char.IsUpper) || name.Contains(' ')) throw new InvalidDataException($"{source}: tag '{name}' must be lower case with no spaces (use _)");
            if (tags.Any(t => t.Item1 == name)) throw new InvalidDataException($"{source}: tag '{name}' is listed twice");
            tags.Add((name, item.TryGetProperty("text", out var t) ? t.GetString() ?? "" : ""));
        }
        return new TagVocabulary(tags);
    }
}
