using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>TargetSelector: Evaluate / Select / Revalidate / CanSatisfy (targeting-schema §5-§9, §12, §14.2, §17).</summary>
public static class SelectorTests
{
    private static string P(CardInstance c) => CandidateIds.Pokemon(c.InstanceId);
    private static QueryTarget Q(string k) => (QueryTarget)TargetSpecs.FromKeyword(k);
    private static string Sig(GameState s) => string.Join(";", s.Players.Values.Select(p =>
        $"{p.PlayerId}:{p.Active?.InstanceId}/{string.Join(",", p.Bench.Select(b => b.InstanceId))}/{string.Join(",", p.AllBoardPokemon().Select(m => m.Damage + ":" + string.Join("", m.AttachedEnergy)))}/{p.Hand.Count}/{p.Deck.Count}/{p.Discard.Count}"));

    private static QueryTarget BenchDistribute(int total, int? perMax) => new(
        new TargetQuery { Entity = "pokemon", Zone = new ZoneSpec(new[] { "bench" }), Owner = "self" },
        new SelectionSpec { Cardinality = new DistributeCardinality(total, perMax), SelectionMode = "choose", Chooser = "controller" });

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("evaluate: pure and deterministic (contracts 1-2)", () =>
        {
            var w = new World(); w.Put("p2", "Fire", "active", "fire"); w.Put("p2", "Water", "bench"); w.Put("p2", "Grass", "bench");
            var before = Sig(w.S);
            var a = TargetSelector.Evaluate(Q("allOpponent").Query, w.Env("p1"));
            var b = TargetSelector.Evaluate(Q("allOpponent").Query, w.Env("p1"));
            Check.Seq(a.Candidates, b.Candidates);
            Check.Eq(before, Sig(w.S), "evaluation must not mutate GameState");
        });

        yield return ("evaluate: deterministic order - Active, then Bench slots in order; controller's side before opponent's for owner:any", () =>
        {
            var w = new World();
            var a = w.Put("p1", "Fire", "active"); var b1 = w.Put("p1", "Water", "bench"); var b2 = w.Put("p1", "Grass", "bench");
            var o = w.Put("p2", "Fire", "active");
            var own = TargetSelector.Evaluate(Q("allSelf").Query, w.Env("p1"));
            Check.Seq(new[] { P(a), P(b1), P(b2) }, own.Candidates.Select(c => c.Id));
            var any = TargetSelector.Evaluate(Q("allSelf").Query with { Owner = "any" }, w.Env("p1"));
            Check.Seq(new[] { P(a), P(b1), P(b2), P(o) }, any.Candidates.Select(c => c.Id));
        });

        yield return ("evaluate: filters are conjunctive; unknown filter checks throw instead of matching everything", () =>
        {
            var w = new World(); w.Put("p1", "Fire", "active"); var water = w.Put("p1", "Water", "bench"); w.Put("p1", "Grass", "bench");
            var cands = TargetSelector.Evaluate(Q("chooseOwnWater").Query, w.Env("p1"));
            Check.Seq(new[] { P(water) }, cands.Candidates.Select(c => c.Id));
            var both = Q("chooseOwn").Query with { Filters = new[] { Predicate.Eq("type", "water"), Predicate.Eq("name", "Grass") } };
            Check.True(TargetSelector.Evaluate(both, w.Env("p1")).IsEmpty, "water AND named Grass matches nothing");
            var bad = Q("chooseOwn").Query with { Filters = new[] { new Predicate { Check = "isShiny" } } };
            Check.Throws<NotSupportedException>(() => TargetSelector.Evaluate(bad, w.Env("p1")));
        });

        yield return ("evaluate: cards in hand/discard/deck, ordered hand, discard, deck; cardType filter", () =>
        {
            var w = new World();
            var d = w.Put("p1", "Fire", "deck"); var h = w.Put("p1", "Water", "hand"); var x = w.Put("p1", "Grass", "discard");
            var q = new TargetQuery { Entity = "card", Zone = new ZoneSpec(new[] { "deck", "hand", "discard" }), Owner = "self", Filters = new[] { Predicate.Eq("cardType", "pokemon") } };
            var deckBefore = w.P1.Deck.Count;
            var got = TargetSelector.Evaluate(q, w.Env("p1")).Candidates.Select(c => c.Id).ToList();
            Check.Eq(CandidateIds.Card(h.InstanceId), got[0]);
            Check.Eq(CandidateIds.Card(x.InstanceId), got[1]);
            Check.Eq(CandidateIds.Card(d.InstanceId), got.Last(), "deck last");
            Check.Eq(2 + deckBefore, got.Count);
        });

        yield return ("energy: a candidate is one identity with a multiplicity, ordered by a fixed type order (contract 9)", () =>
        {
            var w = new World();
            var host = w.Put("p1", "Fire", "active", "water", "fire", "fire", "fire");
            var c = TargetSelector.EvaluateEnergyOn(new[] { host }, Array.Empty<Predicate>(), w.Env("p1")).Candidates;
            Check.Seq(new[] { new Candidate(CandidateIds.Energy(host.InstanceId, "fire"), 3), new Candidate(CandidateIds.Energy(host.InstanceId, "water"), 1) }, c);
        });

        yield return ("select: exactly 2 of Fire x3 never pauses and yields {fire, 2} (multiset correctness, auto-resolve)", () =>
        {
            var w = new World();
            var host = w.Put("p1", "Fire", "active", "fire", "fire", "fire");
            var cands = TargetSelector.EvaluateEnergyOn(new[] { host }, Array.Empty<Predicate>(), w.Env("p1"));
            var spec = new QueryTarget(new TargetQuery { Entity = "energy", Zone = new ZoneSpec(new[] { "attached" }) },
                new SelectionSpec { Cardinality = new ExactlyCardinality(2), SelectionMode = "choose", Chooser = "controller" });
            var o = TargetSelector.Select(spec, cands, w.Env("p1"));
            Check.False(o.IsPending);
            Check.Seq(new[] { new Candidate(CandidateIds.Energy(host.InstanceId, "fire"), 2) }, o.Targets!.Targets);
        });

        yield return ("select: pauses only when more than one distinct valid selection exists (property 10)", () =>
        {
            var w = new World();
            w.Put("p1", "Fire", "active"); w.Put("p1", "Water", "bench");
            var two = TargetSelector.Select(Q("chooseOwn"), TargetSelector.Evaluate(Q("chooseOwn").Query, w.Env("p1")), w.Env("p1"));
            Check.True(two.IsPending); Check.Eq("select", two.Request!.Kind); Check.Eq(1, two.Request.EffectiveMin); Check.Eq(1, two.Request.EffectiveMax);

            var w2 = new World(); var only = w2.Put("p1", "Fire", "active");
            var one = TargetSelector.Select(Q("chooseOwn"), TargetSelector.Evaluate(Q("chooseOwn").Query, w2.Env("p1")), w2.Env("p1"));
            Check.False(one.IsPending); Check.Eq(SelectionKind.Auto, one.Kind);
            Check.Seq(new[] { P(only) }, one.Targets!.Targets.Select(t => t.Id));

            var w3 = new World();
            var none = TargetSelector.Select(Q("chooseOwn"), TargetSelector.Evaluate(Q("chooseOwn").Query, w3.Env("p1")), w3.Env("p1"));
            Check.True(none.Targets!.IsEmpty, "zero candidates is a valid empty selection, never an error");
        });

        yield return ("select: effective min is clamped to |candidates| so a choice is never unanswerable (§7.4)", () =>
        {
            var w = new World(); w.Put("p1", "Fire", "active");
            var spec = new QueryTarget(Q("chooseOwn").Query, new SelectionSpec { Cardinality = new PlayerChoiceCardinality(2, 3), SelectionMode = "choose", Chooser = "controller" });
            var o = TargetSelector.Select(spec, TargetSelector.Evaluate(spec.Query, w.Env("p1")), w.Env("p1"));
            Check.False(o.IsPending, "min 2 of 1 candidate collapses to 'take the one'");
            Check.Eq(1, o.Targets!.TotalMultiplicity);
        });

        yield return ("select: playerChoice 'any number' pauses with bounds 0..N; the empty answer is valid", () =>
        {
            var w = new World();
            var host = w.Put("p1", "Fire", "active", "fire", "water");
            var cands = TargetSelector.EvaluateEnergyOn(new[] { host }, Array.Empty<Predicate>(), w.Env("p1"));
            var spec = new QueryTarget(new TargetQuery { Entity = "energy", Zone = new ZoneSpec(new[] { "attached" }) },
                new SelectionSpec { Cardinality = new PlayerChoiceCardinality(0, int.MaxValue), SelectionMode = "choose", Chooser = "controller" });
            var o = TargetSelector.Select(spec, cands, w.Env("p1"));
            Check.True(o.IsPending); Check.Eq(0, o.Request!.EffectiveMin); Check.Eq(2, o.Request.EffectiveMax);
            var nothing = TargetSelector.Select(spec, cands, w.Env("p1"), new ChoiceData { Selected = new List<Candidate>() });
            Check.Eq(SelectionKind.Supplied, nothing.Kind); Check.True(nothing.Targets!.IsEmpty, "an explicit empty answer is 'select nothing' (min is 0)");
            Check.Eq(SelectionKind.Pending, TargetSelector.Select(spec, cands, w.Env("p1"), ChoiceData.Empty).Kind, "no answer at all still pauses");

            var atLeastOne = new QueryTarget(spec.Query, new SelectionSpec { Cardinality = new PlayerChoiceCardinality(1, int.MaxValue), SelectionMode = "choose", Chooser = "controller" });
            Check.Eq(SelectionKind.Pending, TargetSelector.Select(atLeastOne, cands, w.Env("p1"), new ChoiceData { Selected = new List<Candidate>() }).Kind, "empty violates min 1");
        });

        yield return ("select: a supplied answer is honoured when valid and ignored when not (legacy ids are lenient, canonical ids strict)", () =>
        {
            var w = new World();
            var a = w.Put("p1", "Fire", "active"); var b = w.Put("p1", "Water", "bench");
            var spec = Q("chooseOwn"); var cands = TargetSelector.Evaluate(spec.Query, w.Env("p1"));

            var legacy = TargetSelector.Select(spec, cands, w.Env("p1"), new ChoiceData { TargetInstanceId = b.InstanceId });
            Check.Eq(SelectionKind.Supplied, legacy.Kind); Check.Eq(P(b), legacy.Targets!.Targets.Single().Id);

            var canonical = TargetSelector.Select(spec, cands, w.Env("p1"), new ChoiceData { Selected = new[] { new Candidate(P(a)) } });
            Check.Eq(P(a), canonical.Targets!.Targets.Single().Id);

            var stranger = TargetSelector.Select(spec, cands, w.Env("p1"), new ChoiceData { TargetInstanceId = "not-a-candidate" });
            Check.True(stranger.IsPending, "an answer that isn't a candidate falls through to a pause");
            var tooMany = TargetSelector.Select(spec, cands, w.Env("p1"), new ChoiceData { Selected = new[] { new Candidate(P(a)), new Candidate(P(b)) } });
            Check.True(tooMany.IsPending, "strict: 2 picks for exactly 1 is rejected, not truncated");
        });

        yield return ("distribute: one Pokemon may receive several units; over-capacity and wrong totals are rejected", () =>
        {
            var w = new World();
            var x = w.Put("p1", "Fire", "bench"); var y = w.Put("p1", "Water", "bench");
            var spec = BenchDistribute(2, 2); var cands = TargetSelector.Evaluate(spec.Query, w.Env("p1"));

            var pending = TargetSelector.Select(spec, cands, w.Env("p1"));
            Check.True(pending.IsPending); Check.Eq("distribute", pending.Request!.Kind);
            Check.Eq(2, pending.Request.Distribute!.Total);

            var both = TargetSelector.Select(spec, cands, w.Env("p1"), new ChoiceData { Allocations = new[] { new Candidate(P(x), 2) } });
            Check.Eq(SelectionKind.Supplied, both.Kind); Check.Eq(2, both.Targets!.CountOf(P(x)));
            var split = TargetSelector.Select(spec, cands, w.Env("p1"), new ChoiceData { Allocations = new[] { new Candidate(P(x)), new Candidate(P(y)) } });
            Check.Eq(SelectionKind.Supplied, split.Kind);
            Check.True(TargetSelector.Select(spec, cands, w.Env("p1"), new ChoiceData { Allocations = new[] { new Candidate(P(x), 3) } }).IsPending, "over perTargetMax");
            Check.True(TargetSelector.Select(spec, cands, w.Env("p1"), new ChoiceData { Allocations = new[] { new Candidate(P(x), 1) } }).IsPending, "exact:true must spend the whole total");
        });

        yield return ("distribute: forced when exactly one target, or when capacity equals the total", () =>
        {
            var w = new World(); var only = w.Put("p1", "Fire", "bench");
            var one = BenchDistribute(2, null);
            var o = TargetSelector.Select(one, TargetSelector.Evaluate(one.Query, w.Env("p1")), w.Env("p1"));
            Check.False(o.IsPending); Check.Eq(2, o.Targets!.CountOf(P(only)));

            var w2 = new World(); var a = w2.Put("p1", "Fire", "bench"); var b = w2.Put("p1", "Water", "bench");
            var full = BenchDistribute(2, 1);
            var f = TargetSelector.Select(full, TargetSelector.Evaluate(full.Query, w2.Env("p1")), w2.Env("p1"));
            Check.False(f.IsPending, "2 units, 2 targets, cap 1 each: one possible allocation");
            Check.Eq(1, f.Targets!.CountOf(P(a))); Check.Eq(1, f.Targets.CountOf(P(b)));
        });

        yield return ("random: never pauses, makes exactly k RNG calls, is seed-stable (property 14, §12.4)", () =>
        {
            var w = new World();
            var host = w.Put("p1", "Fire", "active", "fire", "fire", "water");
            var cands = TargetSelector.EvaluateEnergyOn(new[] { host }, Array.Empty<Predicate>(), w.Env("p1"));
            var spec = new QueryTarget(new TargetQuery { Entity = "energy", Zone = new ZoneSpec(new[] { "attached" }) },
                new SelectionSpec { Cardinality = new ExactlyCardinality(2), SelectionMode = "random" });
            var o = TargetSelector.Select(spec, cands, w.Env("p1"));
            Check.Eq(SelectionKind.Random, o.Kind);
            Check.Eq(2, w.Rng.PickCalls, "RNG calls depend only on k, not on candidate contents");
            Check.Eq(2, o.Targets!.TotalMultiplicity);

            // Same real seed -> same outcome; the sampler is a pure function of (candidates, k, rng).
            var r1 = TargetSelector.Sample(cands, 2, new Rng(7)).Targets.ToList();
            var r2 = TargetSelector.Sample(cands, 2, new Rng(7)).Targets.ToList();
            Check.Seq(r1, r2);
            Check.Eq(3, TargetSelector.Sample(cands, 99, new Rng(1)).TotalMultiplicity, "k is clamped to N");
        });

        yield return ("relationships: selectedBy with negate excludes an earlier pick; energy counts are reduced, not dropped", () =>
        {
            var w = new World();
            var a = w.Put("p1", "Fire", "bench"); var b = w.Put("p1", "Water", "bench"); var c = w.Put("p1", "Grass", "bench");
            var results = new Dictionary<string, ResolvedResult>
            {
                ["first"] = new() { Targets = new SelectedTargets(new[] { new Candidate(P(a)) }), Origin = new ResultOrigin("pokemon", new[] { "bench" }, "self", "p1") },
            };
            var different = Q("benchSelf").Query with { Relationships = new[] { new Relationship("selectedBy", "first", Negate: true) } };
            Check.Seq(new[] { P(b), P(c) }, TargetSelector.Evaluate(different, w.Env("p1", results: results)).Candidates.Select(x => x.Id));
            var same = Q("benchSelf").Query with { Relationships = new[] { new Relationship("selectedBy", "first") } };
            Check.Seq(new[] { P(a) }, TargetSelector.Evaluate(same, w.Env("p1", results: results)).Candidates.Select(x => x.Id));

            var host = w.Put("p1", "Fire", "active", "fire", "fire", "fire");
            var used = new Dictionary<string, ResolvedResult> { ["e"] = new() { Targets = new SelectedTargets(new[] { new Candidate(CandidateIds.Energy(host.InstanceId, "fire"), 1) }), Origin = ResultOrigin.AnyBoardPokemon("p1") } };
            var q = new TargetQuery { Entity = "energy", Zone = new ZoneSpec(new[] { "attached" }), Owner = "self", Relationships = new[] { new Relationship("selectedBy", "e", Negate: true) } };
            Check.Eq(2, TargetSelector.Evaluate(q, w.Env("p1", results: used)).CountOf(CandidateIds.Energy(host.InstanceId, "fire")), "3 attached - 1 already selected = 2 remain");
        });

        yield return ("energy attachedTo: nested query (Lt. Surge) and stored-result forms select the same host energy", () =>
        {
            var w = new World();
            w.Put("p1", "Fire", "active", "lightning");
            var b1 = w.Put("p1", "Water", "bench", "lightning", "lightning"); var b2 = w.Put("p1", "Grass", "bench", "fire");
            var viaQuery = new TargetQuery
            {
                Entity = "energy", Owner = "self", Filters = new[] { Predicate.Eq("type", "lightning") },
                Zone = new ZoneSpec(new[] { "attached" }, AttachedToQuery: Q("benchSelf").Query),
            };
            var got = TargetSelector.Evaluate(viaQuery, w.Env("p1")).Candidates.ToList();
            Check.Seq(new[] { new Candidate(CandidateIds.Energy(b1.InstanceId, "lightning"), 2) }, got);

            var results = new Dictionary<string, ResolvedResult> { ["bench"] = new() { Targets = new SelectedTargets(new[] { new Candidate(P(b1)), new Candidate(P(b2)) }), Origin = new ResultOrigin("pokemon", new[] { "bench" }, "self", "p1") } };
            var viaRef = viaQuery with { Zone = new ZoneSpec(new[] { "attached" }, AttachedToRef: "bench") };
            Check.Seq(got, TargetSelector.Evaluate(viaRef, w.Env("p1", results: results)).Candidates);
        });

        yield return ("revalidate: a Knocked-Out Pokemon (same InstanceId, now in Discard) or one that left the zone is dropped (property 13, §9)", () =>
        {
            var w = new World();
            var mon = w.Put("p2", "Fire", "bench"); var keep = w.Put("p2", "Water", "bench");
            var stored = new ResolvedResult
            {
                Targets = new SelectedTargets(new[] { new Candidate(P(mon)), new Candidate(P(keep)) }),
                Origin = new ResultOrigin("pokemon", new[] { "bench" }, "opponent", "p1"),
            };
            Check.Eq(2, TargetSelector.Revalidate(stored, w.Env("p1")).Targets.Count);

            w.P2.Bench.Remove(mon); w.P2.Discard.Add(mon); // knocked out: same instance, different zone
            Check.Seq(new[] { P(keep) }, TargetSelector.Revalidate(stored, w.Env("p1")).Ids);

            var wasActive = new ResolvedResult { Targets = new SelectedTargets(new[] { new Candidate(P(keep)) }), Origin = new ResultOrigin("pokemon", new[] { "active" }, "opponent", "p1") };
            Check.True(TargetSelector.Revalidate(wasActive, w.Env("p1")).IsEmpty, "it is on the bench, but the query asked for the Active spot");
        });

        yield return ("revalidate: Energy counts are clamped to what is still attached; a gone host drops the entry", () =>
        {
            var w = new World();
            var host = w.Put("p1", "Fire", "active", "fire", "fire", "fire");
            var id = CandidateIds.Energy(host.InstanceId, "fire");
            var stored = new ResolvedResult { Targets = new SelectedTargets(new[] { new Candidate(id, 3) }), Origin = ResultOrigin.AnyBoardPokemon("p1") };
            host.AttachedEnergy.RemoveAt(0);
            Check.Eq(2, TargetSelector.Revalidate(stored, w.Env("p1")).CountOf(id));
            host.AttachedEnergy.Clear();
            Check.True(TargetSelector.Revalidate(stored, w.Env("p1")).IsEmpty);
        });

        yield return ("resolveReference: unknown ref is an empty no-op, not an error", () =>
        {
            var w = new World();
            Check.True(TargetSelector.ResolveReference(new ResultReferenceTarget("nope"), w.Env("p1")).IsEmpty);
        });

        yield return ("canSatisfy: only `required` selections can make an action illegal (§14.2, property 17)", () =>
        {
            var w = new World();
            QueryTarget Req(Cardinality c, bool required = true) => new(Q("benchOpponent").Query, new SelectionSpec { Cardinality = c, SelectionMode = c is AllCardinality ? null : "choose", Chooser = c is AllCardinality ? null : "controller", Required = required });
            var exactlyOne = Req(new ExactlyCardinality(1));
            Check.False(TargetSelector.CanSatisfy(exactlyOne, w.Env("p1")), "no Benched Pokemon to target");
            Check.True(TargetSelector.CanSatisfy(Req(new ExactlyCardinality(1), required: false), w.Env("p1")), "not `required` -> always legal (current behaviour)");
            w.Put("p2", "Fire", "bench");
            Check.True(TargetSelector.CanSatisfy(exactlyOne, w.Env("p1")));
            Check.False(TargetSelector.CanSatisfy(Req(new ExactlyCardinality(2)), w.Env("p1")), "nominal minimum 2 is not reachable with 1 candidate");
            Check.False(TargetSelector.CanSatisfy(Req(new PlayerChoiceCardinality(2, 3)), w.Env("p1")));
            Check.True(TargetSelector.CanSatisfy(Req(new PlayerChoiceCardinality(0, 3)), w.Env("p1")), "min 0 still needs at least one target to exist");
            Check.False(TargetSelector.CanSatisfy(Req(new DistributeCardinality(2, 1)), w.Env("p1")), "capacity 1 < total 2");
            Check.True(TargetSelector.CanSatisfy(TargetSpecs.FromKeyword("self"), w.Env("p1")));
        });

        yield return ("canSatisfy: a step depending on an unresolved ref is assumed satisfiable (conservative)", () =>
        {
            var w = new World();
            var dependent = new QueryTarget(
                new TargetQuery { Entity = "energy", Owner = "self", Zone = new ZoneSpec(new[] { "attached" }, AttachedToRef: "who") },
                new SelectionSpec { Cardinality = new ExactlyCardinality(1), SelectionMode = "choose", Chooser = "controller", Required = true });
            Check.True(TargetSelector.CanSatisfy(dependent, w.Env("p1")));
        });

        yield return ("shorthand equivalence: a canonical JSON spec and its keyword select identical candidates (property 15)", () =>
        {
            var w = new World();
            w.Put("p2", "Fire", "active"); w.Put("p2", "Water", "bench"); w.Put("p2", "Grass", "bench");
            var canonical = (QueryTarget)TargetSpecParser.Parse(System.Text.Json.JsonDocument.Parse(
                """{"query":{"entity":"pokemon","zone":{"location":"bench"},"owner":"opponent"},"selection":{"cardinality":{"mode":"all"}}}""").RootElement);
            Check.Seq(TargetSelector.Evaluate(Q("benchOpponent").Query, w.Env("p1")).Candidates, TargetSelector.Evaluate(canonical.Query, w.Env("p1")).Candidates);
        });

        yield return ("predicates: negate, operators, remainingHp and energyAttached", () =>
        {
            var w = new World(); var m = w.Put("p1", "Fire", "active", "fire", "fire"); m.Damage = 30;
            var subject = new PredicateSubject(m, w.Db.Get(World.K("Fire")));
            bool Eval(Predicate p, bool permissive = false) => Predicates.Evaluate(w.Db.Registries, p, subject, null, permissive);
            Check.True(Eval(new Predicate { Check = "remainingHp", Operator = ">=", Value = System.Text.Json.JsonSerializer.SerializeToElement(70) }));
            Check.False(Eval(new Predicate { Check = "remainingHp", Operator = ">", Value = System.Text.Json.JsonSerializer.SerializeToElement(70) }));
            Check.True(Eval(new Predicate { Check = "energyAttached", EnergyType = "fire", Operator = "==", Value = System.Text.Json.JsonSerializer.SerializeToElement(2) }));
            Check.True(Eval(Predicate.Eq("type", "water") with { Negate = true }));
            Check.True(Eval(new Predicate { Check = "isShiny" }, permissive: true), "condition context stays permissive");
        });
    }
}
