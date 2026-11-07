using System.Text.Json;
using PocketEngine.Effects;
using PocketEngine.Targeting;
using static PocketEngine.Tests.World;
using PocketEngine.Model;

namespace PocketEngine.Tests;

/// <summary>Candidate identity, desugaring, the canonical JSON parser and load-time validation (targeting-schema §2, §3, §15, §16).</summary>
public static class ModelTests
{
    private static QueryTarget Q(string keyword) => (QueryTarget)TargetSpecs.FromKeyword(keyword);
    private static readonly PocketEngine.Effects.Registries Reg = new();
    private static List<string> Errors(TargetSpec spec, params string[] defined)
    {
        var errs = new List<string>();
        TargetSpecValidator.Validate(Reg, spec, new HashSet<string>(defined), "t", errs);
        return errs;
    }
    private static TargetSpec Parse(string json) => TargetSpecParser.Parse(JsonDocument.Parse(json).RootElement);

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("ids: canonical encoding round-trips; energy type is everything after the last colon", () =>
        {
            Check.True(CandidateIds.TryAttachedEnergy("energy:i7:fire", out var host, out var type));
            Check.Eq("i7", host); Check.Eq("fire", type);
            Check.False(CandidateIds.TryAttachedEnergy("energy:discard:p1:fire", out _, out _), "discard-pile ids are not attached energy");
            Check.Eq("i7", CandidateIds.ToRaw("pokemon:i7"));
            Check.Eq("c3", CandidateIds.ToRaw("card:c3"));
            Check.Eq("energy:i7:fire", CandidateIds.ToRaw("energy:i7:fire"), "energy ids stay canonical");
        });

        yield return ("desugar: fixed keywords become canonical queries with no selectionMode", () =>
        {
            var a = Q("activeSelf");
            Check.Eq("pokemon", a.Query.Entity); Check.Eq("self", a.Query.Owner);
            Check.Seq(new[] { "active" }, a.Query.Zone.Locations);
            Check.True(a.Selection.Cardinality is ExactlyCardinality { Value: 1 });
            Check.True(a.Selection.SelectionMode == null && a.Selection.Chooser == null);
            Check.Seq(new[] { "active", "bench" }, Q("allOpponent").Query.Zone.Locations);
            Check.True(Q("benchSelf").Selection.Cardinality is AllCardinality);
            Check.True(TargetSpecs.FromKeyword("self") is SelfTarget);
        });

        yield return ("desugar: chooseOwn/chooseOpponent(+Type) -> choose/controller, prompt unchanged from the old TargetSelector", () =>
        {
            var w = Q("chooseOpponentWater");
            Check.Eq("opponent", w.Query.Owner);
            Check.Eq("type", w.Query.Filters.Single().Check);
            Check.Eq("choose", w.Selection.SelectionMode); Check.Eq("controller", w.Selection.Chooser);
            Check.Eq("Choose one of your opponent's Pokemon (water-type)", w.Selection.Prompt);
            Check.Eq("Choose one of your own Pokemon", Q("chooseOwn").Selection.Prompt);
            Check.Eq("opponent", Q("opponentActive").Query.Owner, "alias");
        });

        yield return ("desugar: ownDeck is exactly 1, random; unknown keywords throw", () =>
        {
            var d = Q("ownDeck");
            Check.Eq("card", d.Query.Entity); Check.Eq("random", d.Selection.SelectionMode);
            Check.Throws<InvalidOperationException>(() => TargetSpecs.FromKeyword("bogus"));
            Check.False(TargetSpecs.TryFromKeyword("bogus", out _));
        });

        yield return ("parser: canonical JSON forms", () =>
        {
            Check.True(Parse("""{"type":"self"}""") is SelfTarget);
            Check.Eq("flip", ((ResultReferenceTarget)Parse("""{"ref":"flip","of":"target"}""")).Ref);
            Check.Eq("who", ((ResultReferenceTarget)Parse("""{"type":"resultReference","ref":"who"}""")).Ref);
            var q = (QueryTarget)Parse("""
              {"query":{"entity":"energy","zone":{"location":"attached","attachedTo":{"resultReference":"who"}},"owner":"self",
                        "filters":[{"check":"type","value":"fire"}],"relationships":[{"type":"selectedBy","ref":"x","negate":true}]},
               "selection":{"cardinality":{"mode":"distribute","total":2,"perTargetMax":2},"selectionMode":"choose","chooser":"controller","required":true}}
            """);
            Check.Eq("who", q.Query.Zone.AttachedToRef);
            Check.True(q.Query.Relationships.Single().Negate);
            var d = (DistributeCardinality)q.Selection.Cardinality;
            Check.Eq(2, d.Total); Check.Eq(2, d.PerTargetMax); Check.True(d.Exact); Check.True(q.Selection.Required);
        });

        yield return ("parser: playerChoice with no max means 'any number'; exactly.per parses", () =>
        {
            var pc = (PlayerChoiceCardinality)ParseSel("""{"mode":"playerChoice","min":0}""");
            Check.Eq(int.MaxValue, pc.Max);
            var ex = (ExactlyCardinality)ParseSel("""{"mode":"exactly","value":{"per":{"subject":"activeOpponent","count":"energyAttached"}}}""");
            Check.Eq("activeOpponent", ex.Per!.Subject);
        });

        yield return ("parser: retired `controller` key and nested selection queries are rejected", () =>
        {
            var e1 = Check.Throws<FormatException>(() => Parse("""{"query":{"entity":"pokemon","zone":{"location":"bench"},"controller":"self"},"selection":{"cardinality":{"mode":"all"}}}"""));
            Check.True(e1.Message.Contains("controller"));
            var e2 = Check.Throws<FormatException>(() => Parse("""{"query":{"entity":"pokemon","zone":{"location":"bench"}},"selection":{"query":{},"cardinality":{"mode":"all"}}}"""));
            Check.True(e2.Message.Contains("nested"));
        });

        yield return ("validator: dangling refs, missing chooser, bad bounds, unknown zone, unknown filter check", () =>
        {
            Check.True(Errors(new ResultReferenceTarget("nope")).Any(e => e.Contains("not defined")));
            Check.Eq(0, Errors(new ResultReferenceTarget("who"), "who").Count);

            var bad = new QueryTarget(
                new TargetQuery { Entity = "pokemon", Zone = new ZoneSpec(new[] { "moon" }), Owner = "self", Filters = new[] { new Predicate { Check = "isShiny" } },
                                  Relationships = new[] { new Relationship("selectedBy", "ghost") } },
                new SelectionSpec { Cardinality = new PlayerChoiceCardinality(3, 1), SelectionMode = "choose" });
            var errs = Errors(bad);
            Check.True(errs.Any(e => e.Contains("unknown zone 'moon'")));
            Check.True(errs.Any(e => e.Contains("unknown filter check 'isShiny'")));
            Check.True(errs.Any(e => e.Contains("selectedBy 'ghost'")));
            Check.True(errs.Any(e => e.Contains("min <= max")));
            Check.True(errs.Any(e => e.Contains("requires chooser")));
        });

        yield return ("validator: random/all/distribute mode rules", () =>
        {
            QueryTarget With(SelectionSpec s) => new(new TargetQuery { Entity = "pokemon", Zone = new ZoneSpec(new[] { "bench" }) }, s);
            Check.True(Errors(With(new() { Cardinality = new ExactlyCardinality(1), SelectionMode = "random", Chooser = "controller" })).Any(e => e.Contains("must not have a chooser")));
            Check.True(Errors(With(new() { Cardinality = new AllCardinality(), SelectionMode = "choose", Chooser = "controller" })).Any(e => e.Contains("'all' must not")));
            Check.True(Errors(With(new() { Cardinality = new PlayerChoiceCardinality(0, 2), SelectionMode = "random" })).Any(e => e.Contains("only defined for cardinality 'exactly'")));
            Check.True(Errors(With(new() { Cardinality = new DistributeCardinality(-1) })).Any(e => e.Contains("total < 0")));
            Check.True(Errors(With(new() { Cardinality = new DistributeCardinality(2, 0), SelectionMode = "choose", Chooser = "controller" })).Any(e => e.Contains("perTargetMax < 1")));
            Check.Eq(0, Errors(With(new() { Cardinality = new DistributeCardinality(2, 2), SelectionMode = "choose", Chooser = "controller" })).Count);
        });

        yield return ("every legacy keyword desugars to a spec that passes validation", () =>
        {
            foreach (var k in new[] { "self", "activeSelf", "activeOpponent", "benchSelf", "benchOpponent", "allSelf", "allOpponent", "chooseOwn", "chooseOpponent", "chooseOwnWater", "ownDeck" })
                Check.Eq(0, Errors(TargetSpecs.FromKeyword(k)).Count, k);
        });
    }

    private static Cardinality ParseSel(string cardinalityJson) =>
        TargetSpecParser.ParseSelection(JsonDocument.Parse($"{{\"cardinality\":{cardinalityJson}}}").RootElement).Cardinality;
}

public static class LoaderTests
{
    private static readonly Registries Reg = new();
    private static List<string> Errs(params EffectData[] effects) => EffectListValidator.Validate(Reg, "card", effects);

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("loader: a Misty-shaped effect (flip id, nested ref to it) validates", () =>
            Check.Eq(0, Errs(E("FlipCoins", "chooseOwnWater", id: "flip", coins: 1, onHeads: new() { E("AttachEnergy", "ref:flip", energyType: "water") })).Count));

        yield return ("loader: a ref used before its id is defined, or never defined, is rejected with the card and effect path", () =>
        {
            var e = Errs(E("Heal", "ref:who", amount: 10), E("Heal", "chooseOwn", amount: 10, id: "who"));
            Check.Eq(1, e.Count); Check.True(e[0].Contains("card.effects[0](Heal).target") && e[0].Contains("'who'"));
            Check.Throws<InvalidDataException>(() => EffectListValidator.ValidateOrThrow(Reg, "card", new[] { E("Heal", "ref:nope", amount: 1) }));
        });

        yield return ("loader: duplicate ids anywhere in the tree are rejected; ids defined inside a nested list do not leak out of it", () =>
        {
            Check.True(Errs(E("Heal", "self", id: "x"), E("Heal", "self", id: "x")).Any(m => m.Contains("duplicate id 'x'")));
            Check.True(Errs(E("FlipCoins", "self", id: "f", onHeads: new() { E("Heal", "self", id: "f") })).Any(m => m.Contains("duplicate")));
            var leak = Errs(E("FlipCoins", "self", coins: 1, onHeads: new() { E("Heal", "chooseOwn", id: "inner") }), E("Heal", "ref:inner", amount: 5));
            Check.True(leak.Any(m => m.Contains("'inner'")), "inner is only visible inside the onHeads list");
        });

        yield return ("loader: unknown target keywords are reported instead of throwing at resolve time", () =>
            Check.True(Errs(E("Heal", "chooseMyFavourite", amount: 1)).Single().Contains("unknown target keyword")));
    }
}
