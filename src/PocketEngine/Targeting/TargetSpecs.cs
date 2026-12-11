using System.Collections.Concurrent;
using PocketEngine.Model;

namespace PocketEngine.Targeting;

/// <summary>
/// Load-time desugaring (targeting-schema §16): every shorthand keyword becomes a canonical
/// TargetSpec exactly once, so the engine has one code path. Results are cached because specs are
/// immutable values (§18).
/// </summary>
public static class TargetSpecs
{
    private const string OwnPrefix = "chooseOwn";
    private const string OpponentPrefix = "chooseOpponent";
    private static readonly ConcurrentDictionary<string, TargetSpec> Cache = new();

    /// <summary>The damage schema says "activeOpponent", the Switch examples say "opponentActive"; both are accepted.</summary>
    public static string NormalizeKeyword(string keyword) => keyword switch
    {
        "opponentActive" => "activeOpponent",
        "defendingActive" => "activeOpponent",
        "selfActive" => "activeSelf",
        "ownActive" => "activeSelf",
        _ => keyword,
    };

    public static TargetSpec FromKeyword(string keyword) =>
        TryFromKeyword(keyword, out var spec) ? spec! : throw new InvalidOperationException($"Unknown effect target keyword: {keyword}");

    public static bool TryFromKeyword(string keyword, out TargetSpec? spec)
    {
        keyword = NormalizeKeyword(keyword);
        spec = Cache.GetOrAdd(keyword, k => Build(k)!);
        if (spec == null) { Cache.TryRemove(keyword, out _); return false; }
        return true;
    }

    /// <summary>{ "ref": id, "of": "target" } from the effect JSON.</summary>
    public static TargetSpec FromRef(string refId) => new ResultReferenceTarget(refId);

    private static TargetSpec? Build(string k)
    {
        switch (k)
        {
            case "self": return new SelfTarget();
            case "activeSelf": return Fixed(Zones.Active, "self", new ExactlyCardinality(1));
            case "activeOpponent": return Fixed(Zones.Active, "opponent", new ExactlyCardinality(1));
            case "benchSelf": return Fixed(Zones.Bench, "self", new AllCardinality());
            case "benchOpponent": return Fixed(Zones.Bench, "opponent", new AllCardinality());
            case "allSelf": return Fixed(new[] { Zones.Active, Zones.Bench }, "self", new AllCardinality());
            case "allOpponent": return Fixed(new[] { Zones.Active, Zones.Bench }, "opponent", new AllCardinality());
            case "ownDeck": // §16: exactly 1, random. Filters come from the effect's `filter` map (see DeckFilters).
                return new QueryTarget(
                    new TargetQuery { Entity = "card", Zone = new ZoneSpec(new[] { Zones.Deck }), Owner = "self" },
                    new SelectionSpec { Cardinality = new ExactlyCardinality(1), SelectionMode = SelectionModes.Random });
            // "handSelf"/"handOpponent" (Discard's default target, docs/effect-schemas): a whole-hand DOMAIN, not a
            // selection - AllCardinality here is a placeholder cardinality only used by SideOf's Owner probe (same
            // trick Switch/Draw/CostModifier already rely on for their own side keywords); Discard builds its OWN
            // SelectionSpec (exactly N, chooser) over this query's Entity/Zone/Owner rather than using this literally.
            case "handSelf": return Fixed("card", Zones.Hand, "self", new AllCardinality());
            case "handOpponent": return Fixed("card", Zones.Hand, "opponent", new AllCardinality());
        }

        if (TryChoose(k, OwnPrefix, "self", out var own)) return own;
        if (TryChoose(k, OpponentPrefix, "opponent", out var opp)) return opp;
        return null;
    }

    private static bool TryChoose(string keyword, string prefix, string owner, out TargetSpec? spec)
    {
        spec = null;
        if (!keyword.StartsWith(prefix, StringComparison.Ordinal)) return false;
        string suffix = keyword[prefix.Length..].ToLowerInvariant(); // "" or a Pokemon type ("water")
        var filters = suffix.Length == 0 ? Array.Empty<Predicate>() : new[] { Predicate.Eq("type", suffix) };
        spec = new QueryTarget(
            new TargetQuery { Entity = "pokemon", Zone = new ZoneSpec(new[] { Zones.Active, Zones.Bench }), Owner = owner, Filters = filters },
            new SelectionSpec
            {
                Cardinality = new ExactlyCardinality(1),
                SelectionMode = SelectionModes.Choose,
                Chooser = SelectionModes.Controller,
                // Identical text to the pre-schema TargetSelector.ToString(), so prompts don't change.
                Prompt = $"Choose {(owner == "opponent" ? "one of your opponent's" : "one of your own")} Pokemon" +
                         (suffix.Length > 0 ? $" ({suffix}-type)" : ""),
                PromptMessage = suffix.Length == 0 ? ChoicePrompt.Of(owner == "opponent" ? "prompt.pokemon.opponent" : "prompt.pokemon.own")
                    : ChoicePrompt.Of(owner == "opponent" ? "prompt.pokemon.opponent.typed" : "prompt.pokemon.own.typed", PromptArg.Energy("type", suffix)),
            });
        return true;
    }

    private static QueryTarget Fixed(string zone, string owner, Cardinality c) => Fixed(new[] { zone }, owner, c);

    private static QueryTarget Fixed(string[] zones, string owner, Cardinality c) => Fixed("pokemon", zones, owner, c);

    /// <summary>Entity-parametrized form of Fixed, for non-Pokemon domains (e.g. "card" for handSelf/handOpponent).</summary>
    private static QueryTarget Fixed(string entity, string zone, string owner, Cardinality c) => Fixed(entity, new[] { zone }, owner, c);

    private static QueryTarget Fixed(string entity, string[] zones, string owner, Cardinality c) => new(
        new TargetQuery { Entity = entity, Zone = new ZoneSpec(zones), Owner = owner },
        new SelectionSpec { Cardinality = c });

    /// <summary>{ selector: "namedOwn", name } (§16). Two copies can legally be in play, so it is a choose, not a lookup.</summary>
    public static QueryTarget NamedOwn(string name) => new(
        new TargetQuery
        {
            Entity = "pokemon", Zone = new ZoneSpec(new[] { Zones.Active, Zones.Bench }), Owner = "self",
            Filters = new[] { Predicate.Eq("name", name) },
        },
        new SelectionSpec { Cardinality = new ExactlyCardinality(1), SelectionMode = SelectionModes.Choose, Chooser = SelectionModes.Controller });

    /// <summary>"choose one of [player]'s Bench Pokemon" - used by Switch (chooser may be the opponent, e.g. Sabrina).</summary>
    public static QueryTarget BenchChoice(string owner, string chooser, string? prompt = null, ChoicePrompt? promptMessage = null) => new(
        new TargetQuery { Entity = "pokemon", Zone = new ZoneSpec(new[] { Zones.Bench }), Owner = owner },
        new SelectionSpec
        {
            Cardinality = new ExactlyCardinality(1), SelectionMode = SelectionModes.Choose, Chooser = chooser,
            Prompt = prompt ?? "Choose a Bench Pokemon",
            PromptMessage = promptMessage ?? (prompt == null ? ChoicePrompt.Of("prompt.bench") : null),
        });

    /// <summary>
    /// "choose N of [player]'s hand" - used by Discard (chooser may be the opponent's own choice of what THEY
    /// discard, e.g. Koga, or the controller's own hand as a cost). `count` becomes an `exactly` cardinality;
    /// Select/ResolveSpec already clamp it to however many cards are actually in that hand and auto-resolve
    /// when there is only one distinct valid selection (0, 1, or "all of them"), same as BenchChoice.
    /// </summary>
    public static QueryTarget HandChoice(string owner, string chooser, int count, string? prompt = null, ChoicePrompt? promptMessage = null) => new(
        new TargetQuery { Entity = "card", Zone = new ZoneSpec(new[] { Zones.Hand }), Owner = owner },
        new SelectionSpec
        {
            Cardinality = new ExactlyCardinality(count), SelectionMode = SelectionModes.Choose, Chooser = chooser,
            Prompt = prompt ?? $"Choose {count} card(s) from hand",
            PromptMessage = promptMessage ?? (prompt == null ? ChoicePrompt.Of("prompt.hand", PromptArg.Number("count", count)) : null),
        });

    /// <summary>Effect `filter` map (cardType/stage/name) as predicates, for deck/card queries.</summary>
    public static IReadOnlyList<Predicate> DeckFilters(IReadOnlyDictionary<string, string>? filter) =>
        filter == null ? Array.Empty<Predicate>() : filter.Select(kv => Predicate.Any(kv.Key, kv.Value)).ToList();
}
