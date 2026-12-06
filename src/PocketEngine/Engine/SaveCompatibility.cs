using System.Text.Json;
using System.Text.Json.Serialization;
using System.Diagnostics;
using PocketEngine.Model;

namespace PocketEngine.Engine;

/// <summary>
/// What a saved game was made with, written into every save and checked on load. State saved under one of these and continued under another is a different
/// game that merely looks the same: the cards might say something else, the rules might differ, the same RNG position might yield other numbers. So a mismatch
/// is refused, with every difference named, instead of being discovered as a baffling divergence many turns later.
/// </summary>
/// <param name="RulesetId">`rulesetId` of the ruleset file ("pocket-v1").</param>
/// <param name="RulesetHash">SHA-256 of the rules themselves (not the display text).</param>
/// <param name="CardDbId">The card sets loaded and their versions ("a1@3,a2@1").</param>
/// <param name="CardDbHash">SHA-256 of every card definition's content.</param>
/// <param name="RngAlgorithm">Which generator the RNG snapshot belongs to ("mulberry32").</param>
/// <param name="RngVersion">The generator's behaviour version.</param>
public sealed record SaveCompatibility(string RulesetId, string RulesetHash, string CardDbId, string CardDbHash, string RngAlgorithm,
    [property: JsonRequired] int RngVersion)
{
    /// <summary>The identity of the engine configuration that would write a save now.</summary>
    public static SaveCompatibility Of(Ruleset ruleset, CardDatabase cards, Util.IRandomProvider rng) => Of(ruleset, cards, rng, null);

    /// <summary>The same identity, with optional duration-only diagnostics. No content is reported.</summary>
    public static SaveCompatibility Of(Ruleset ruleset, CardDatabase cards, Util.IRandomProvider rng, Action<string, double>? timing)
    {
        var clock = timing == null ? null : Stopwatch.StartNew();
        var r = ruleset.Identity;
        timing?.Invoke("compatibility.rules-identity", clock!.Elapsed.TotalMilliseconds); clock?.Restart();
        var c = cards.Identity;
        timing?.Invoke("compatibility.cards-identity", clock!.Elapsed.TotalMilliseconds);
        return new SaveCompatibility(r.Id, r.Hash, c.Id, c.Hash, rng.Algorithm, rng.AlgorithmVersion);
    }

    /// <summary>One line per field that differs between this (what the save was made with) and `current` (what is loading it); empty when they match.</summary>
    public List<string> Differences(SaveCompatibility current)
    {
        var d = new List<string>();
        if (RulesetId != current.RulesetId) d.Add($"ruleset: saved under '{RulesetId}', loading under '{current.RulesetId}'");
        else if (RulesetHash != current.RulesetHash) d.Add($"ruleset '{RulesetId}': its rules changed since the save (hash {Short(RulesetHash)} -> {Short(current.RulesetHash)})");
        if (CardDbId != current.CardDbId) d.Add($"card database: saved with sets [{CardDbId}], loading with [{current.CardDbId}]");
        else if (CardDbHash != current.CardDbHash) d.Add($"card database [{CardDbId}]: a card changed since the save (hash {Short(CardDbHash)} -> {Short(current.CardDbHash)})");
        if (RngAlgorithm != current.RngAlgorithm) d.Add($"random numbers: saved from '{RngAlgorithm}', loading into '{current.RngAlgorithm}'");
        else if (RngVersion != current.RngVersion) d.Add($"random numbers: '{RngAlgorithm}' version {RngVersion} in the save, version {current.RngVersion} here");
        return d;
    }

    private static string Short(string hash) => hash.Length <= 12 ? hash : hash[..12];
}

/// <summary>A save that cannot be loaded here because it was made with different rules, cards, random-number algorithm or file format. `Differences` names each reason.</summary>
public sealed class SaveIncompatibleException : Exception
{
    public IReadOnlyList<string> Differences { get; }

    public SaveIncompatibleException(IReadOnlyList<string> differences)
        : base("This save cannot be loaded here: " + string.Join("; ", differences))
    {
        Differences = differences;
    }
}

/// <summary>What a save says about itself, readable without an engine (a launcher choosing which build or data set to load it with).</summary>
public sealed record SaveHeader(int Version, SaveCompatibility? Compatibility, string? GameId, string? Status, bool Scenario = false)
{
    /// <summary>Reads only the header. Throws InvalidDataException when the text is not a save.</summary>
    public static SaveHeader Read(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("Version", out var v)
                || v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out int version))
                throw new InvalidDataException("Not a saved game: it has no valid Version");
            SaveCompatibility? compat = root.TryGetProperty("Compatibility", out var c) && c.ValueKind == JsonValueKind.Object ? c.Deserialize<SaveCompatibility>() : null;
            string? gameId = null, status = null; bool scenario = false;
            if (root.TryGetProperty("State", out var st) && st.ValueKind == JsonValueKind.Object)
            {
                if (st.TryGetProperty("GameId", out var g) && g.ValueKind == JsonValueKind.String) gameId = g.GetString();
                if (st.TryGetProperty("Status", out var s) && s.ValueKind == JsonValueKind.String) status = s.GetString();
                if (st.TryGetProperty("Scenario", out var sc) && sc.ValueKind == JsonValueKind.True) scenario = true;
            }
            return new SaveHeader(version, compat, gameId, status, scenario);
        }
        catch (JsonException ex) { throw new InvalidDataException("Not a saved game: " + ex.Message, ex); }
    }
}
