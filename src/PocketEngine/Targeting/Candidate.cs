using System.Text.Json;
using System.Text.Json.Serialization;

namespace PocketEngine.Targeting;

/// <summary>
/// One candidate/selected entry: a canonical id plus a multiplicity. Count is always 1
/// except for Energy, where it is the number of that type attached (targeting-schema §2).
/// </summary>
public readonly record struct Candidate(string Id, int Count = 1)
{
    public override string ToString() => Count == 1 ? Id : $"{Id}x{Count}";
}

/// <summary>Canonical id encoding (targeting-schema §2). Ids derive only from state, never from GUIDs made at query time.</summary>
public static class CandidateIds
{
    public const string PokemonPrefix = "pokemon:";
    public const string CardPrefix = "card:";
    public const string EnergyPrefix = "energy:";
    public const string EnergyDiscardPrefix = "energy:discard:";
    public const string ToolPrefix = "tool:";

    public static string Pokemon(string instanceId) => PokemonPrefix + instanceId;
    public static string Card(string instanceId) => CardPrefix + instanceId;
    /// <summary>The Tool card `toolInstanceId` attached to `hostInstanceId` ("tool:&lt;host&gt;/&lt;tool&gt;"): a Pokemon may hold several Tools (ruleset `board.toolsPerPokemon`), so each is addressed itself.</summary>
    public static string Tool(string hostInstanceId, string toolInstanceId) => $"{ToolPrefix}{hostInstanceId}/{toolInstanceId}";
    /// <summary>The older "tool:&lt;host&gt;", which could only mean the host's first Tool. Still READ (a save made before Tools were addressed one by one), no longer written.</summary>
    public static string Tool(string hostInstanceId) => ToolPrefix + hostInstanceId;
    public static string Energy(string pokemonInstanceId, string energyType) => $"{EnergyPrefix}{pokemonInstanceId}:{energyType}";
    public const string AssignPrefix = "assign:";
    /// <summary>"Put one Energy of `energyType` from the Energy Discard Pile onto this Pokemon" ("assign:&lt;instance&gt;:&lt;type&gt;"): one choice that names both, for a card that attaches different types in any way you like.</summary>
    public static string EnergyAssign(string pokemonInstanceId, string energyType) => $"{AssignPrefix}{pokemonInstanceId}:{energyType}";
    public static bool TryEnergyAssign(string id, out string pokemonInstanceId, out string energyType)
    {
        pokemonInstanceId = energyType = "";
        if (!id.StartsWith(AssignPrefix, StringComparison.Ordinal)) return false;
        var body = id[AssignPrefix.Length..];
        int i = body.LastIndexOf(':');
        if (i <= 0 || i == body.Length - 1) return false;
        pokemonInstanceId = body[..i];
        energyType = body[(i + 1)..];
        return true;
    }
    public static string EnergyDiscard(string playerId, string energyType) => $"{EnergyDiscardPrefix}{playerId}:{energyType}";

    public static bool TryPokemon(string id, out string instanceId) => TryStrip(id, PokemonPrefix, out instanceId);
    public static bool TryCard(string id, out string instanceId) => TryStrip(id, CardPrefix, out instanceId);
    /// <summary>The host of a Tool candidate, whichever form it is written in.</summary>
    public static bool TryTool(string id, out string hostInstanceId) => TryToolCard(id, out hostInstanceId, out _);
    /// <summary>The host and the Tool card of a Tool candidate; `toolInstanceId` is null for the older host-only form (the host's first Tool).</summary>
    public static bool TryToolCard(string id, out string hostInstanceId, out string? toolInstanceId)
    {
        toolInstanceId = null;
        if (!TryStrip(id, ToolPrefix, out var rest)) { hostInstanceId = ""; return false; }
        int slash = rest.IndexOf('/');
        hostInstanceId = slash < 0 ? rest : rest[..slash];
        if (slash >= 0) toolInstanceId = rest[(slash + 1)..];
        return hostInstanceId.Length > 0 && toolInstanceId is not "";
    }
    /// <summary>Parses "energy:discard:&lt;playerId&gt;:&lt;type&gt;" (the Energy Discard Pile). The type is everything after the LAST colon.</summary>
    public static bool TryDiscardEnergy(string id, out string playerId, out string energyType)
    {
        playerId = energyType = "";
        if (!id.StartsWith(EnergyDiscardPrefix, StringComparison.Ordinal)) return false;
        var body = id[EnergyDiscardPrefix.Length..];
        int i = body.LastIndexOf(':');
        if (i <= 0 || i == body.Length - 1) return false;
        playerId = body[..i];
        energyType = body[(i + 1)..];
        return true;
    }

    public static bool IsEnergy(string id) => id.StartsWith(EnergyPrefix, StringComparison.Ordinal);

    /// <summary>Parses "energy:&lt;host&gt;:&lt;type&gt;" (attached energy only). The type is everything after the LAST colon.</summary>
    public static bool TryAttachedEnergy(string id, out string hostInstanceId, out string energyType)
    {
        hostInstanceId = energyType = "";
        if (!IsEnergy(id) || id.StartsWith(EnergyDiscardPrefix, StringComparison.Ordinal)) return false;
        var body = id[EnergyPrefix.Length..];
        int i = body.LastIndexOf(':');
        if (i <= 0 || i == body.Length - 1) return false;
        hostInstanceId = body[..i];
        energyType = body[(i + 1)..];
        return true;
    }

    /// <summary>Raw instance id for a pokemon/card candidate id (the "legacy view" used by PendingChoice.Options); energy ids are returned unchanged.</summary>
    public static string ToRaw(string id) =>
        TryPokemon(id, out var p) ? p : TryCard(id, out var c) ? c : id;

    private static bool TryStrip(string id, string prefix, out string rest)
    {
        bool ok = id.StartsWith(prefix, StringComparison.Ordinal);
        rest = ok ? id[prefix.Length..] : "";
        return ok;
    }
}

/// <summary>Everything that currently matches a TargetQuery, deterministically ordered (schema §6, §12.5).</summary>
public sealed class CandidateSet
{
    public static readonly CandidateSet Empty = new(Array.Empty<Candidate>());
    public IReadOnlyList<Candidate> Candidates { get; }
    public CandidateSet(IEnumerable<Candidate> candidates) => Candidates = candidates.ToList();
    public int Size => Candidates.Count;
    public int TotalMultiplicity => Candidates.Sum(c => c.Count);
    public bool IsEmpty => Candidates.Count == 0;
    public int CountOf(string id) => Candidates.Where(c => c.Id == id).Sum(c => c.Count);
}

/// <summary>A sub-multiset of a CandidateSet (or, for `distribute`, an allocation: Count = units given to that target).</summary>
[JsonConverter(typeof(SelectedTargetsJsonConverter))]
public sealed class SelectedTargets
{
    public static readonly SelectedTargets Empty = new(Array.Empty<Candidate>());
    public IReadOnlyList<Candidate> Targets { get; }
    public SelectedTargets(IEnumerable<Candidate> targets) => Targets = targets.ToList();
    public bool IsEmpty => Targets.Count == 0;
    public int TotalMultiplicity => Targets.Sum(t => t.Count);
    public int CountOf(string id) => Targets.Where(c => c.Id == id).Sum(c => c.Count);
    public IEnumerable<string> Ids => Targets.Select(t => t.Id);
}

/// <summary>The check vocabulary the shared predicate evaluator implements (targeting-schema §4).</summary>
public static class PredicateChecks
{
    /// <summary>A QUERY FILTER may use any check about a Pokemon (they need nothing but the Pokemon); checks about a player, the attack or an event only make sense in a `condition`.</summary>
    public static bool IsKnown(PocketEngine.Effects.Registries reg, string check) =>
        reg.Predicates.TryGet(check, out var c) && c.Subject == PocketEngine.Effects.CheckSubject.Pokemon;
}

/// <summary>Event-payload form of candidates: [{id, count}, ...]. Structured (not "idxN" strings) so replay/log tooling never has to parse ids.</summary>
public static class CandidatePayload
{
    public static List<Dictionary<string, object?>> Of(IEnumerable<Candidate> candidates) =>
        candidates.Select(c => new Dictionary<string, object?> { ["id"] = c.Id, ["count"] = c.Count }).ToList();
}

/// <summary>SelectedTargets travels as a plain array of {id, count} (it is part of a saved result store - see Continuations/ResolutionSnapshot).</summary>
public sealed class SelectedTargetsJsonConverter : JsonConverter<SelectedTargets>
{
    public override SelectedTargets Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        new(JsonSerializer.Deserialize<List<Candidate>>(ref reader, options) ?? new List<Candidate>());

    public override void Write(Utf8JsonWriter writer, SelectedTargets value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value.Targets, options);
}
