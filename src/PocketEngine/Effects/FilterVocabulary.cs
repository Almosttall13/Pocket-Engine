using PocketEngine.Model;

namespace PocketEngine.Effects;

/// <summary>
/// The keys of an effect's `filter` ("a Basic Pokemon of type grass named Caterpie") with, for each, what values it accepts and how it decides whether a card matches. ONE table: the matcher that runs a Search,
/// SearchRandom or RevealHand and the load-time check of the same filter read it, so a key cannot be matched but not allowed, or allowed but not matched. An effect that reads only some of the keys (LookAtDeck,
/// EvolveFromDeck) names the subset it reads and every other key is refused at load for that effect. An unknown key would otherwise be ignored and read as "any card" - a typo in `name` would reveal every card.
/// </summary>
internal static class FilterVocabulary
{
    private sealed record Key(IReadOnlyCollection<string> Allowed, Func<CardDefinition, string, bool> Matches, Func<string, string?>? Problem = null);

    private static readonly Dictionary<string, Key> Keys = new(StringComparer.Ordinal)
    {
        // "trainer", or a kind such as "supporter" (Misdreavus)
        ["cardType"] = new(new[] { "pokemon", "trainer", "item", "supporter", "stadium", "tool" }, (def, value) => FilterConverter.Split(value).Any(v => def.CardType?.Wire() == v || def.Trainer?.Kind.Wire() == v)),
        ["stage"] = new(new[] { "basic", "stage1", "stage2" }, (def, value) => FilterConverter.Split(value).Any(v => def.Pokemon?.Stage.Wire() == v)),
        // e.g. Caterpie: {"cardType":"pokemon","type":"grass"}
        ["type"] = new(EnergyTypes.All.ToArray(), (def, value) => FilterConverter.Split(value).Any(v => def.Pokemon?.Types.Contains(v) == true)),
        // "Super Potion, Max Repel or Full Heal" (Poke Mart Guy). Any card name: checked against the database where a database is at hand.
        ["name"] = new(Array.Empty<string>(), (def, value) => FilterConverter.Split(value).Contains(def.Name)),
        // "except any Team Rocket's Thieving Machine": the card's name is NONE of these. Any card name.
        ["notName"] = new(Array.Empty<string>(), (def, value) => !FilterConverter.Split(value).Contains(def.Name)),
        // "a Pokemon that has "Team Rocket" in its name" (Team Rocket's Researcher): the card's name contains this text (case-sensitive, as printed). Any text; a list matches a name that contains any of them.
        ["nameContains"] = new(Array.Empty<string>(), (def, value) => FilterConverter.Split(value).Any(v => v.Length > 0 && def.Name.Contains(v, StringComparison.Ordinal)),
            value => FilterConverter.Split(value).Any(v => v.Length > 0) ? null : "expected some text the name contains"),
        // "a card that evolves from Eevee". Any Pokemon name.
        ["evolvesFrom"] = new(Array.Empty<string>(), (def, value) => def.Pokemon?.EvolvesFrom is { } from && FilterConverter.Split(value).Contains(from)),
        // "a Mega Evolution Pokemon ex" (Serena): `"isMega": "true"`. The same test as the `isMega` check that Calem's count reads (see IsMegaEx).
        ["isMega"] = new(new[] { "true" }, (def, value) => def.Pokemon != null && IsMegaEx(def.Name)),
        // "Pokemon that have the Puppy Pile attack" (Puppy-Loving Girl): one of the Pokemon's attacks has this name. Any attack name. (The same test as the `hasAttack` check.)
        ["hasAttack"] = new(Array.Empty<string>(), (def, value) => def.Pokemon is { } mon && mon.Attacks.Any(a => FilterConverter.Split(value).Contains(a.Name.English))),
        // "a Pokemon with a Retreat Cost of 3 or more" (Golurk): the printed Retreat Cost, because a card in a deck has no other. A whole number of at least 1.
        ["retreatCostAtLeast"] = new(Array.Empty<string>(), (def, value) => def.Pokemon is { } mon && int.TryParse(value, out var least) && mon.RetreatCost >= least,
            value => int.TryParse(value, out var cost) && cost >= 1 ? null : $"expected a whole number of at least 1, got '{value}'"),
        // "a Basic Pokemon with 50 HP or less" (Lisia): the printed HP. A whole number of at least 1.
        ["hpAtMost"] = new(Array.Empty<string>(), (def, value) => def.Pokemon is { } mon && int.TryParse(value, out var limit) && mon.Hp <= limit,
            value => int.TryParse(value, out var hp) && hp >= 1 ? null : $"expected a whole number of at least 1, got '{value}'"),
    };

    /// <summary>A Mega Evolution Pokemon ex: the card's name starts with "Mega " and ends with " ex". One definition, read by the `isMega` filter key and the `isMega` check.</summary>
    internal static bool IsMegaEx(string name) => name.StartsWith("Mega ", StringComparison.Ordinal) && name.EndsWith(" ex", StringComparison.Ordinal);

    /// <summary>Every key, in the order they are listed in messages.</summary>
    public static IReadOnlyCollection<string> AllKeys => Keys.Keys;

    /// <summary>Whether a card matches an effect `filter` (no filter: everything does). A value may be a list of alternatives (see FilterConverter): the card needs to match any of them. An unknown key matches (the loader refuses it).</summary>
    public static bool Matches(CardDefinition def, Dictionary<string, string>? filter) =>
        filter == null || filter.All(kv => !Keys.TryGetValue(kv.Key, out var key) || key.Matches(def, kv.Value));

    /// <summary>Load-time problems with `filter`, as messages starting at `path`. `readKeys`: the keys the effect reads (omit for all).</summary>
    public static IEnumerable<string> Problems(Dictionary<string, string>? filter, string path, IReadOnlyCollection<string>? readKeys = null)
    {
        if (filter == null) yield break;
        var allowedKeys = readKeys ?? AllKeys;
        foreach (var (name, value) in filter)
        {
            if (!allowedKeys.Contains(name) || !Keys.TryGetValue(name, out var key)) { yield return $"{path}.filter: unknown key '{name}' (expected one of: {string.Join(", ", allowedKeys)})"; continue; }
            if (key.Problem?.Invoke(value) is { } problem) yield return $"{path}.filter.{name}: {problem}";
            else if (key.Allowed.Count > 0)
                foreach (var v in FilterConverter.Split(value).Where(v => !key.Allowed.Contains(v))) yield return $"{path}.filter.{name}: unknown value '{v}' (one of: {string.Join(", ", key.Allowed)})";
        }
    }
}
