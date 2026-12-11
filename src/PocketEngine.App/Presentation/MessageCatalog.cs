using System.Collections.Frozen;
using System.Reflection;
using System.Text.Json;

namespace PocketEngine.App.Presentation;

/// <summary>
/// One language's wording of the App's messages: data/locales/messages.&lt;language&gt;.json, embedded in this assembly. `messages` words keys the English templates
/// declare (<see cref="EnglishTextResolver.Templates"/>), each with exactly the English placeholders; `names` names the values messages carry
/// (energy.&lt;EnergyType&gt;, status.&lt;StatusCondition&gt;, reason.&lt;WinReason&gt;, kind.&lt;entity&gt;, list.or). A catalog that breaks either rule is refused when first read.
/// </summary>
public sealed class MessageCatalog
{
    public string Language { get; }
    public FrozenDictionary<string, string> Messages { get; }
    public FrozenDictionary<string, string> Names { get; }
    private MessageCatalog(string language, FrozenDictionary<string, string> messages, FrozenDictionary<string, string> names)
    { Language = language; Messages = messages; Names = names; }

    private const string Prefix = "PocketEngine.App.Locales.messages.";
    private static readonly Lazy<FrozenDictionary<string, MessageCatalog>> All = new(Load);
    /// <summary>The languages with a catalog (English has none: it is the templates themselves).</summary>
    public static IEnumerable<string> Languages => All.Value.Keys;
    /// <summary>The catalog for a two-letter language; null for English or a language without one.</summary>
    public static MessageCatalog? For(string language) => All.Value.GetValueOrDefault(language);

    private static FrozenDictionary<string, MessageCatalog> Load()
    {
        var assembly = typeof(MessageCatalog).Assembly;
        var catalogs = new Dictionary<string, MessageCatalog>(StringComparer.Ordinal);
        foreach (string resource in assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal)))
        {
            string language = resource[Prefix.Length..^".json".Length];
            using var stream = assembly.GetManifestResourceStream(resource)!;
            catalogs[language] = Parse(language, stream);
        }
        return catalogs.ToFrozenDictionary(StringComparer.Ordinal);
    }

    public static MessageCatalog Parse(string language, Stream json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var messages = Section(root, "messages", language);
        foreach (var (key, pattern) in messages)
        {
            if (!EnglishTextResolver.Templates.TryGetValue(key, out var template))
                throw new InvalidDataException($"messages.{language}.json: '{key}' is not a message key");
            var placeholders = EnglishTextResolver.Placeholder().Matches(pattern).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
            if (!placeholders.SetEquals(template.Arguments.Keys))
                throw new InvalidDataException($"messages.{language}.json: '{key}' must use the placeholders {{{string.Join("}, {", template.Arguments.Keys)}}}");
        }
        return new(language, messages.ToFrozenDictionary(StringComparer.Ordinal), Section(root, "names", language).ToFrozenDictionary(StringComparer.Ordinal));
    }

    private static Dictionary<string, string> Section(JsonElement root, string name, string language)
    {
        var section = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!root.TryGetProperty(name, out var element)) return section;
        if (element.ValueKind != JsonValueKind.Object) throw new InvalidDataException($"messages.{language}.json: '{name}' must be an object");
        foreach (var property in element.EnumerateObject())
            section[property.Name] = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString()!
                : throw new InvalidDataException($"messages.{language}.json: '{name}.{property.Name}' must be a string");
        return section;
    }
}
