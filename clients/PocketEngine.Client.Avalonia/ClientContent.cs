using System.Collections.Immutable;
using System.Text.Json;
using Avalonia.Platform;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// One Energy type's look: disc fill, type symbol (SVG path data in a 24x24 box) and letter, the two stops of a card frame of that type,
/// the plain art well, and its name per locale.
/// </summary>
public sealed record EnergyStyle(string Fill, string Letter, string Symbol, string FrameLight, string FrameDark, string Well,
    ImmutableDictionary<string, string> Names)
{
    /// <summary>The edge and middle colours of an attack or ability plate, lighter than the card frame's so text on it stays readable.</summary>
    public (string Edge, string Middle) Plate { get; init; } = (FrameDark, FrameLight);
}

/// <summary>
/// Client text and theme read from packaged data instead of code: Assets/Strings/strings.{locale}.json and
/// Assets/Theme/energy-types.json. A missing string falls back to English, then to its key, so a new locale can be partial.
/// </summary>
public static class ClientContent
{
    public const string DefaultLocale = "en";
    private static readonly Lazy<ImmutableDictionary<EnergyType, EnergyStyle>> Energy = new(() => ParseEnergyTypes(Read("Theme/energy-types.json")));
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, ImmutableDictionary<string, string>> Strings = new(StringComparer.Ordinal);

    public static ImmutableDictionary<EnergyType, EnergyStyle> EnergyTypes => Energy.Value;

    public static string Text(string locale, string key)
    {
        if (StringsFor(locale).TryGetValue(key, out var text)) return text;
        return locale != DefaultLocale && StringsFor(DefaultLocale).TryGetValue(key, out text) ? text : key;
    }
    public static bool HasText(string locale, string key) => StringsFor(locale).ContainsKey(key) || StringsFor(DefaultLocale).ContainsKey(key);

    public static ImmutableDictionary<string, string> StringsFor(string locale) => Strings.GetOrAdd(locale, static name =>
    {
        var uri = new Uri(SceneResources.ResourceRoot + "Strings/strings." + name + ".json");
        return AssetLoader.Exists(uri) ? ParseStrings(Read("Strings/strings." + name + ".json")) : ImmutableDictionary<string, string>.Empty;
    });

    public static ImmutableDictionary<string, string> ParseStrings(string json)
    {
        using var document = JsonDocument.Parse(json);
        var strings = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.Ordinal);
        foreach (var entry in document.RootElement.EnumerateObject())
            strings[entry.Name] = entry.Value.GetString() ?? throw new InvalidDataException("String '" + entry.Name + "' is not text.");
        return strings.ToImmutable();
    }

    public static ImmutableDictionary<EnergyType, EnergyStyle> ParseEnergyTypes(string json)
    {
        using var document = JsonDocument.Parse(json);
        var styles = ImmutableDictionary.CreateBuilder<EnergyType, EnergyStyle>();
        foreach (var entry in document.RootElement.EnumerateObject())
        {
            if (entry.Name.StartsWith('_')) continue;
            if (!Enum.TryParse<EnergyType>(entry.Name, ignoreCase: true, out var type)) throw new InvalidDataException("Unknown Energy type '" + entry.Name + "'.");
            var value = entry.Value;
            string Need(string name) => value.GetProperty(name).GetString() ?? throw new InvalidDataException("Energy type '" + entry.Name + "' needs " + name + ".");
            var names = value.GetProperty("names").EnumerateObject().ToImmutableDictionary(n => n.Name, n => n.Value.GetString() ?? "", StringComparer.Ordinal);
            string symbol = Need("symbol");
            try { global::Avalonia.Media.StreamGeometry.Parse(symbol); }
            catch (Exception error) when (error is FormatException or InvalidDataException or ArgumentException or InvalidOperationException)
            { throw new InvalidDataException("Energy type '" + entry.Name + "' has a symbol that is not SVG path data: " + error.Message, error); }
            foreach (var color in new[] { "fill", "frameLight", "frameDark", "well" })
                if (!global::Avalonia.Media.Color.TryParse(Need(color), out _)) throw new InvalidDataException("Energy type '" + entry.Name + "' " + color + " is not a colour.");
            var plate = value.GetProperty("plate").EnumerateArray().Select(c => c.GetString() ?? "").ToArray();
            if (plate.Length != 2 || plate.Any(c => !global::Avalonia.Media.Color.TryParse(c, out _))) throw new InvalidDataException("Energy type '" + entry.Name + "' needs a plate of two colours.");
            styles[type] = new(Need("fill"), Need("letter"), symbol, Need("frameLight"), Need("frameDark"), Need("well"), names) { Plate = (plate[0], plate[1]) };
        }
        foreach (var type in Enum.GetValues<EnergyType>())
            if (!styles.ContainsKey(type)) throw new InvalidDataException("Energy type '" + type + "' has no entry in energy-types.json.");
        return styles.ToImmutable();
    }

    private static string Read(string relative)
    {
        using var input = AssetLoader.Open(new Uri(SceneResources.ResourceRoot + relative));
        using var reader = new StreamReader(input);
        return reader.ReadToEnd();
    }
}
