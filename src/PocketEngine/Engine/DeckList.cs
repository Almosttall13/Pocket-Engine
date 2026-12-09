using System.Text.Json;
using PocketEngine.Model;

namespace PocketEngine.Engine;

/// <summary>One line of a deck list file: how many copies of a named card from a given set.</summary>
public sealed class DeckCardEntry
{
    public string Set { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The card's own id within the set ("A1-206"). Needed only when the set holds several cards of this name (Eevee has three prints in A1): without it such a name is refused as ambiguous.</summary>
    public string? Id { get; set; }
    public int Count { get; set; } = 1;
}

/// <summary>
/// A named, reusable deck definition (data/decks/*.json) that the CLI, tests,
/// or the HeuristicAgent can load instead of hand-writing a deck list inline.
/// Resolving names against a CardDatabase happens once, at load time.
/// </summary>
public sealed class DeckList
{
    public string DeckId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public List<string> EnergyTypes { get; set; } = new();
    public List<DeckCardEntry> Cards { get; set; } = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    public static DeckList LoadFromFile(string path) => FromJson(File.ReadAllText(path), path);

    /// <summary>A deck list from its JSON text; <paramref name="source"/> names it in the error when the text is not a deck.</summary>
    public static DeckList FromJson(string json, string source)
    {
        try
        {
            return JsonSerializer.Deserialize<DeckList>(json, JsonOptions)
                   ?? throw new InvalidDataException($"Could not parse deck file: {source}");
        }
        catch (JsonException error) { throw new InvalidDataException($"Could not parse deck file: {source} ({error.Message})", error); }
    }

    /// <summary>
    /// Resolves this deck's card names against a CardDatabase into engine-ready deck-list entries. A name that fits exactly one card of the set resolves to it; a name that fits several
    /// prints (Eevee) is refused, listing their ids, until the entry says which with `id` - never settled by whichever print happened to load first.
    /// </summary>
    public List<DeckListEntry> Resolve(CardDatabase cardDB)
    {
        return Cards.Select(entry =>
        {
            var matches = cardDB.All().Where(d => d.SetId == entry.Set && d.Name == entry.Name && (entry.Id == null || d.Id == entry.Id)).OrderBy(d => d.Id, StringComparer.Ordinal).ToList();
            if (matches.Count == 0) throw new InvalidOperationException($"Deck '{DeckId}' references unknown card: {entry.Set}/{entry.Name}{(entry.Id != null ? $" ({entry.Id})" : "")}");
            if (matches.Count > 1) throw new InvalidOperationException($"Deck '{DeckId}' is ambiguous: {entry.Set}/{entry.Name} is {string.Join(", ", matches.Select(m => m.Id))}; say which with \"id\"");
            return new DeckListEntry(matches[0].Key, entry.Count);
        }).ToList();
    }

    public int TotalCardCount => Cards.Sum(c => c.Count);
}
