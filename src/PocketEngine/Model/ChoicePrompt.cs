using System.Text.Json.Serialization;

namespace PocketEngine.Model;

/// <summary>
/// What a pending choice asks, as a stable message key and arguments a client words in its own language (presentation only: the rules never read it).
/// <see cref="PendingChoice.Prompt"/> keeps the engine's English sentence for logs and older clients. The key names a template in the App's message
/// catalogs ("prompt.bench", "prompt.choose.exactly", …); `prompt.text` is text authored in card data, carried whole in <see cref="Text"/> with every locale it has.
/// </summary>
public sealed record ChoicePrompt(string Key, IReadOnlyList<PromptArg>? Args = null)
{
    /// <summary>For `prompt.text`: the authored text in each locale it was written in ({"en": …, "es": …}).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LocalizedText? Text { get; init; }

    public const string TextKey = "prompt.text";
    /// <summary>Authored text (card data's `selection.prompt`): a plain string or a locale map.</summary>
    public static ChoicePrompt Authored(LocalizedText text) => new(TextKey) { Text = text };
    public static ChoicePrompt Of(string key, params PromptArg[] args) => new(key, args.Length == 0 ? null : args);
}

/// <summary>
/// One argument of a <see cref="ChoicePrompt"/>. `Kind` says how a client words `Value`: "text" (as is), "number" (an integer, written in the culture's digits),
/// "energy" (an Energy type id, named in the client's language), "kinds" (entity kinds joined by '|': pokemon, card, energy, tool, …) or "name"
/// (a card, attack or Ability name: <see cref="Localized"/> carries every locale it has; `Value` is the English).
/// </summary>
public sealed record PromptArg(string Name, string Value, string Kind = PromptArg.TextKind)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LocalizedText? Localized { get; init; }

    public const string TextKind = "text", NumberKind = "number", EnergyKind = "energy", KindsKind = "kinds", NameKind = "name";
    public static PromptArg Number(string name, int value) => new(name, value.ToString(System.Globalization.CultureInfo.InvariantCulture), NumberKind);
    public static PromptArg Energy(string name, string type) => new(name, type, EnergyKind);
    public static PromptArg Kinds(string name, IEnumerable<string> kinds) => new(name, string.Join("|", kinds), KindsKind);
    public static PromptArg Named(string name, LocalizedText text) => new(name, text.English, NameKind) { Localized = text };
}
