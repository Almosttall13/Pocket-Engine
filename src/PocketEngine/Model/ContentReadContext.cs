using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using PocketEngine.Engine;

namespace PocketEngine.Model;

/// <summary>
/// Compile-time JSON contracts for reading content: card sets, rulesets and decks. Reflection-built contracts are the
/// largest single startup cost on an AOT-compiled phone (seconds for the card catalog), because every property accessor
/// and constructor is discovered and invoked through reflection there. These contracts describe the same members, names
/// and converters; the options that use them (<see cref="ContentJson"/>) keep the readers' naming, case and strictness
/// rules, and fall back to reflection for any type a converter asks for that is not listed here.
/// </summary>
[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(CardSetFile))]
// The card database's identity hashes its definitions as one list.
[JsonSerializable(typeof(List<CardDefinition>))]
[JsonSerializable(typeof(Ruleset))]
[JsonSerializable(typeof(DeckList))]
// Converters read these through the options they are given.
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(NumberOrKeyword))]
[JsonSerializable(typeof(EffectPer))]
internal partial class ContentReadContext : JsonSerializerContext;

/// <summary>Reader options for content files, built on <see cref="ContentReadContext"/>.</summary>
public static class ContentJson
{
    /// <summary>
    /// The content contracts: generated ones for the content types (see <see cref="GeneratedContent"/>), reflection for anything else a
    /// converter asks for. For readers and for writers that hash content (<see cref="ContentHash"/>).
    /// </summary>
    public static IJsonTypeInfoResolver Contracts { get; } = JsonTypeInfoResolver.Combine(new GeneratedContent(), new DefaultJsonTypeInfoResolver());
    /// <summary>
    /// Strict content reading (card sets, rulesets): camelCase, case-insensitive names, and an unknown member is an error.
    /// </summary>
    public static JsonSerializerOptions Strict { get; } = Create(JsonUnmappedMemberHandling.Disallow);
    /// <summary>Lenient content reading (deck lists): an unknown member is skipped.</summary>
    public static JsonSerializerOptions Lenient { get; } = Create(JsonUnmappedMemberHandling.Skip);

    private static JsonSerializerOptions Create(JsonUnmappedMemberHandling unmapped)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            UnmappedMemberHandling = unmapped,
            TypeInfoResolver = Contracts,
        };
        options.MakeReadOnly();
        return options;
    }

    /// <summary>
    /// The generated contracts, except where they would read differently. Generated code can set an init-only property only while
    /// constructing the object, so it passes the type's default for a member the JSON leaves out: a definition's
    /// <c>{ get; init; } = "..."</c> default would be lost. Definition members with such defaults keep them in their init accessor
    /// (<c>value ?? default</c>); <see cref="PokemonDefinition.CanRetreat"/> (true unless the card says otherwise) cannot, since a bool
    /// cannot say "left out", so <see cref="PokemonDefinition"/> keeps its reflection contract. It is one small type per Pokemon card.
    /// </summary>
    private sealed class GeneratedContent : IJsonTypeInfoResolver
    {
        private readonly ContentReadContext _context = new();
        public JsonTypeInfo? GetTypeInfo(Type type, JsonSerializerOptions options) =>
            type == typeof(PokemonDefinition) ? null : ((IJsonTypeInfoResolver)_context).GetTypeInfo(type, options);
    }
}
