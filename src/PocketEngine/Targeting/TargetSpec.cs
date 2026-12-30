using System.Text.Json;
using PocketEngine.Model;

namespace PocketEngine.Targeting;

// ---------------------------------------------------------------------------
// The TargetSpec union (targeting-schema §1). Immutable declarative values,
// parsed once and shared for the process lifetime (§18).
// ---------------------------------------------------------------------------

public abstract record TargetSpec;

/// <summary>Resolves to the source Pokemon (ResolutionContext.SourceInstanceId).</summary>
public sealed record SelfTarget : TargetSpec;

/// <summary>Resolves to SelectedTargets stored under Ref, revalidated on use (§9).</summary>
public sealed record ResultReferenceTarget(string Ref) : TargetSpec;

/// <summary>TargetQuery (candidate generation) + SelectionSpec (cardinality, who picks).</summary>
public sealed record QueryTarget(TargetQuery Query, SelectionSpec Selection) : TargetSpec;

public static class Zones
{
    public const string Active = "active", Bench = "bench", Hand = "hand", Deck = "deck",
        Discard = "discard", EnergyDiscard = "energyDiscard", Attached = "attached", Stadium = "stadium";
    public static readonly IReadOnlySet<string> All = new HashSet<string> { Active, Bench, Hand, Deck, Discard, EnergyDiscard, Attached, Stadium };
    public static readonly IReadOnlySet<string> Entities = new HashSet<string> { "pokemon", "energy", "card", "tool" };
    public static readonly IReadOnlySet<string> Owners = new HashSet<string> { "self", "opponent", "any" };
}

/// <summary>`attachedTo` is either a nested query (Lt. Surge) or a reference to an earlier selection (§11.3).</summary>
public sealed record ZoneSpec(IReadOnlyList<string> Locations, TargetQuery? AttachedToQuery = null, string? AttachedToRef = null);

public sealed record TargetQuery
{
    public required string Entity { get; init; }
    /// <summary>
    /// Further entity kinds the same query also draws candidates from (`entity` written as a list). Only
    /// Tool + Stadium may be combined (Field Blower: "a Tool or a Stadium", one question): see TargetSpecValidator.
    /// </summary>
    public IReadOnlyList<string> AlsoEntities { get; init; } = Array.Empty<string>();
    /// <summary>Every entity kind, the primary one first.</summary>
    public IEnumerable<string> Kinds => AlsoEntities.Count == 0 ? new[] { Entity } : new[] { Entity }.Concat(AlsoEntities);
    /// <summary>Entity kinds for prompts: "tool" or "tool or card".</summary>
    public string EntityLabel => string.Join(" or ", Kinds);
    public required ZoneSpec Zone { get; init; }
    /// <summary>Relative to the effect's controller. Omitted == "any" (§5).</summary>
    public string Owner { get; init; } = "any";
    public IReadOnlyList<Predicate> Filters { get; init; } = Array.Empty<Predicate>();
    public IReadOnlyList<Relationship> Relationships { get; init; } = Array.Empty<Relationship>();
}

/// <summary>Only `selectedBy` needs a Relationship entry; `attachedTo` lives on the zone.</summary>
public sealed record Relationship(string Type, string Ref, bool Negate = false);

/// <summary>One predicate language shared by query `filters` and effect `condition` (§4). Subject null == "candidate".</summary>
public sealed record Predicate
{
    public string? Subject { get; init; }
    public required string Check { get; init; }
    public string? Operator { get; init; }
    public JsonElement Value { get; init; }
    public string? EnergyType { get; init; }
    public bool Negate { get; init; }
    /// <summary>For a check about an earlier result (`triggered`): the id of the effect it reads. Null for every board check.</summary>
    public string? Ref { get; init; }

    /// <summary>A filter value that may be several alternatives joined by '|' (see FilterConverter): one string, or a list the check matches any of.</summary>
    public static Predicate Any(string check, string value) => value.Contains(FilterConverter.Separator)
        ? new() { Check = check, Value = JsonSerializer.SerializeToElement(FilterConverter.Split(value)) }
        : Eq(check, value);

    public static Predicate Eq(string check, string value) => new()
    {
        Check = check,
        Value = JsonSerializer.SerializeToElement(value),
    };
}

/// <summary>A count derived from board state, e.g. exactly { per: { subject: "activeOpponent", count: "energyAttached" } }.</summary>
/// <summary>`Minus`: "...until they have 4 cards in their hand" is the hand size MINUS 4, never below 0 (Nasty Notice: `per: { subject: "opponent", count: "handSize", minus: 4 }`). 0 (the default) leaves the measure as it is, and is not written.</summary>
/// <summary>`Filter` narrows what is counted, exactly as an effect's `per.filter` does: "for each [M] Energy attached to this Pokemon" (Gholdengo ex). Not written when there is none.</summary>
public sealed record CountSpec(string Subject, string Count, [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] int Minus = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull), System.Text.Json.Serialization.JsonConverter(typeof(PocketEngine.Model.FilterConverter))] Dictionary<string, string>? Filter = null)
{
    /// <summary>The `Subject` of a count that is the result of an earlier effect (`Count` is that effect's id): `value: { "ref": "id" }`.</summary>
    public const string ResultSubject = "result";
}

[System.Text.Json.Serialization.JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[System.Text.Json.Serialization.JsonDerivedType(typeof(ExactlyCardinality), "exactly")]
[System.Text.Json.Serialization.JsonDerivedType(typeof(AllCardinality), "all")]
[System.Text.Json.Serialization.JsonDerivedType(typeof(PlayerChoiceCardinality), "playerChoice")]
[System.Text.Json.Serialization.JsonDerivedType(typeof(DistributeCardinality), "distribute")]
public abstract record Cardinality;
public sealed record ExactlyCardinality(int Value, CountSpec? Per = null) : Cardinality;
public sealed record AllCardinality : Cardinality;
/// <summary>The chooser picks a sub-multiset; Max == int.MaxValue means "any number" (§7.1).</summary>
public sealed record PlayerChoiceCardinality(int Min, int Max) : Cardinality;
/// <summary>An allocation of Total units across candidates (§7.1). Exact (default) requires the whole Total be spent if capacity allows.</summary>
/// <summary>`DistinctTypes`: the candidates are "assign:&lt;Pokemon&gt;:&lt;type&gt;" pairs (<see cref="CandidateIds.EnergyAssign"/>) and no two chosen pairs may name the same Energy type (Professor Sada: "3 different types of Energy").</summary>
public sealed record DistributeCardinality(int Total, int? PerTargetMax = null, bool Exact = true, bool DistinctTypes = false) : Cardinality;

public static class SelectionModes
{
    /// <summary>"top": the first k candidates in the zone's own order - for a deck, its top k cards ("discard the top 3 cards of your deck", Rhyperior). Deck queries only; no decision, no randomness.</summary>
    public const string Choose = "choose", Random = "random", Top = "top";
    public const string Controller = "controller", Opponent = "opponent";
}

public sealed record SelectionSpec
{
    public required Cardinality Cardinality { get; init; }
    /// <summary>"choose" | "random" | "top" (a deck's top cards); null for `all` and structurally-fixed queries.</summary>
    public string? SelectionMode { get; init; }
    /// <summary>"controller" | "opponent"; required iff SelectionMode == "choose".</summary>
    public string? Chooser { get; init; }
    /// <summary>"exactly k, random" only: each of the k picks is made from ALL the candidates, so the same one may be picked more than once (Dragonite's Draco Meteor: "chosen at random 4 times"). Omitted/false = a distinct pick each time.</summary>
    public bool WithReplacement { get; init; }
    /// <summary>Declares the effect cannot meaningfully resolve without targets; drives TargetSelector.CanSatisfy (§14.2).</summary>
    public bool Required { get; init; }
    /// <summary>Presentation only (becomes PendingChoice.Prompt). Not part of the rules schema.</summary>
    public string? Prompt { get; init; }
    /// <summary>Presentation only: <see cref="Prompt"/> as a message key and arguments (becomes PendingChoice.PromptMessage). Authored prompts keep every locale they were written in.</summary>
    public ChoicePrompt? PromptMessage { get; init; }
}
