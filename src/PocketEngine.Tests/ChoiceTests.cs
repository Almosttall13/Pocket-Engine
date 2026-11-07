using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>PendingChoice / ChoiceResponse / ChoiceResolver / redaction (targeting-schema §14).</summary>
public static class ChoiceTests
{
    private static string P(CardInstance c) => CandidateIds.Pokemon(c.InstanceId);

    private static PendingChoice SelectPending(int min, int max, params Candidate[] cands) => new()
    {
        ContextId = "choice-1", PlayerId = "p1", Kind = "select", MinCount = min, MaxCount = max,
        Candidates = cands, Options = cands.Select(c => CandidateIds.ToRaw(c.Id)).ToList(),
    };

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("validate: rejects a mismatched contextId, accepts a legacy (null) one and stamps it", () =>
        {
            var pending = SelectPending(1, 1, new Candidate("pokemon:a"), new Candidate("pokemon:b"));
            var e = Check.Throws<RuleViolation>(() => ChoiceResolver.Validate(pending, ChoiceResponse.ForSelected("choice-99", new[] { new Candidate("pokemon:a") })));
            Check.Eq("CHOICE_CONTEXT_MISMATCH", e.Code);
            var ok = ChoiceResolver.Validate(pending, ChoiceResponse.ForInstance(pending.ContextId, "a"));
            Check.Eq("choice-1", ok.ContextId);
        });

        yield return ("validate: a response that is not a valid sub-multiset, or violates the bounds, is rejected, never coerced (property 7)", () =>
        {
            var pending = SelectPending(1, 2, new Candidate("energy:h:fire", 2), new Candidate("pokemon:x"));
            ChoiceResponse R(params Candidate[] c) => ChoiceResponse.ForSelected("choice-1", c);
            Check.Eq(2, ChoiceResolver.Validate(pending, R(new Candidate("energy:h:fire", 2))).Selected!.Single().Count);
            Check.Throws<RuleViolation>(() => ChoiceResolver.Validate(pending, R(new Candidate("energy:h:fire", 3))));            // more than exists
            Check.Throws<RuleViolation>(() => ChoiceResolver.Validate(pending, R(new Candidate("pokemon:zzz"))));                // not a candidate
            Check.Throws<RuleViolation>(() => ChoiceResolver.Validate(pending, R()));                                            // below min
            Check.Throws<RuleViolation>(() => ChoiceResolver.Validate(pending, R(new Candidate("energy:h:fire"), new Candidate("pokemon:x"), new Candidate("energy:h:fire")))); // above max
            Check.Throws<RuleViolation>(() => ChoiceResolver.Validate(pending, R(new Candidate("pokemon:x", 0))));               // non-positive count
        });

        yield return ("validate: legacy raw instance ids map onto canonical candidates; unknown ids are rejected", () =>
        {
            var pending = SelectPending(1, 1, new Candidate("pokemon:a"), new Candidate("pokemon:b"));
            var v = ChoiceResolver.Validate(pending, ChoiceResponse.ForInstance(pending.ContextId, "b"));
            Check.Eq("pokemon:b", v.Selected!.Single().Id);
            Check.Seq(new[] { "b" }, v.GetInstanceIds());
            Check.Throws<RuleViolation>(() => ChoiceResolver.Validate(pending, ChoiceResponse.ForInstance(pending.ContextId, "nope")));
        });

        yield return ("validate: distribute enforces capacity and exact total", () =>
        {
            var pending = new PendingChoice
            {
                ContextId = "choice-2", Kind = "distribute", PlayerId = "p1", Options = new[] { "a", "b" },
                Candidates = new[] { new Candidate("pokemon:a"), new Candidate("pokemon:b") },
                Cardinality = new DistributeCardinality(2, 2),
            };
            ChoiceResponse R(params Candidate[] c) => ChoiceResponse.ForAllocations("choice-2", c);
            Check.Eq(2, ChoiceResolver.Validate(pending, R(new Candidate("pokemon:a", 2))).Allocations!.Single().Count);
            Check.Throws<RuleViolation>(() => ChoiceResolver.Validate(pending, R(new Candidate("pokemon:a", 3))));
            Check.Throws<RuleViolation>(() => ChoiceResolver.Validate(pending, R(new Candidate("pokemon:a", 1))));
            Check.Throws<RuleViolation>(() => ChoiceResolver.Validate(pending, ChoiceResponse.ForInstance(pending.ContextId, "a"))); // a distribute needs allocations
        });

        yield return ("validate: legacy kinds (instance / energyType / order) behave as before", () =>
        {
            var inst = new PendingChoice { ContextId = "c", PlayerId = "p1", Kind = "instance", Options = new[] { "a", "b", "c" }, MinCount = 0, MaxCount = 2 };
            ChoiceResolver.Validate(inst, ChoiceResponse.ForInstances(inst.ContextId, new[] { "a", "b" }));
            Check.Throws<RuleViolation>(() => ChoiceResolver.Validate(inst, ChoiceResponse.ForInstances(inst.ContextId, new[] { "a", "b", "c" })));
            Check.Throws<RuleViolation>(() => ChoiceResolver.Validate(inst, ChoiceResponse.ForInstances(inst.ContextId, new[] { "a", "a" })));
            var order = new PendingChoice { ContextId = "c", PlayerId = "p1", Kind = "order", Options = new[] { "a", "b" } };
            ChoiceResolver.Validate(order, ChoiceResponse.ForInstances(order.ContextId, new[] { "b", "a" }));
            Check.Throws<RuleViolation>(() => ChoiceResolver.Validate(order, ChoiceResponse.ForInstances(order.ContextId, new[] { "a" })));
            var et = new PendingChoice { ContextId = "c", PlayerId = "p1", Kind = "energyType", Options = new[] { "fire", "water" } };
            ChoiceResolver.Validate(et, ChoiceResponse.ForEnergyType(et.ContextId, "fire"));
            Check.Throws<RuleViolation>(() => ChoiceResolver.Validate(et, ChoiceResponse.ForEnergyType(et.ContextId, "grass")));
        });

        yield return ("toChoiceData: carries contextId, raw ids and canonical selections", () =>
        {
            var cd = ChoiceResolver.ToChoiceData(ChoiceResponse.ForSelected("choice-4", new[] { new Candidate("pokemon:a") }));
            Check.Eq("choice-4", cd.ContextId); Check.Eq("a", cd.TargetInstanceId); Check.Eq(1, cd.Selected!.Count);
            var energy = ChoiceResolver.ToChoiceData(ChoiceResponse.ForSelected("choice-5", new[] { new Candidate("energy:h:fire", 2) }));
            Check.Eq<string?>(null, energy.TargetInstanceId, "energy candidates are not instance ids");
        });

        yield return ("snapshot immutability: mutating GameState after a choice is raised does not change its candidates (property 8)", () =>
        {
            var w = new World();
            var a = w.Put("p1", "Fire", "active"); var b = w.Put("p1", "Water", "bench");
            var ctx = w.Ctx("p1", a.InstanceId);
            var (last, _) = w.Run(ctx, E("Heal", "chooseOwn", amount: 10));
            var pending = last.PendingChoice!;
            var before = pending.Candidates.Select(c => c.Id).ToList();
            w.P1.Bench.Clear(); w.P1.Discard.Add(b); b.AttachedEnergy.Add("fire");
            Check.Seq(before, pending.Candidates.Select(c => c.Id));
            Check.Seq(before.Select(CandidateIds.ToRaw), pending.Options);
        });

        yield return ("redaction: hidden fields are stripped for every viewer except the audience (property 16)", () =>
        {
            var payload = new Dictionary<string, object?>
            {
                ["playerId"] = "p1", ["options"] = new List<string> { "x" }, ["candidates"] = new List<string> { "card:x" },
                ["candidateCount"] = 1, ["audience"] = "p1", ["redact"] = new List<string> { "options", "candidates" },
            };
            var mine = EventRedaction.Project(payload, "p1");
            Check.True(mine.ContainsKey("options") && mine.ContainsKey("candidates"));
            var theirs = EventRedaction.Project(payload, "p2");
            Check.False(theirs.ContainsKey("options") || theirs.ContainsKey("candidates") || theirs.ContainsKey("redact"));
            Check.Eq(1, (int)theirs["candidateCount"]!, "counts stay visible");
            Check.True(ReferenceEquals(payload, EventRedaction.Project(payload, "p1")) || mine.Count == payload.Count);
            var plain = new Dictionary<string, object?> { ["a"] = 1 };
            Check.Eq(1, EventRedaction.Project(plain, "p2").Count, "events without redact metadata pass through");
        });

        yield return ("search: a deck-derived PendingChoice is chooserOnly, with canonical card candidates and a contextId", () =>
        {
            var w = new World(); var src = w.Put("p1", "Fire", "active");
            w.P1.Deck.Clear();
            for (int i = 0; i < 3; i++) w.Put("p1", "Fire", "deck");
            var ctx = w.Ctx("p1", src.InstanceId);
            var (last, _) = w.Run(ctx, E("Search", count: 1, destination: "hand", filter: new() { ["cardType"] = "pokemon" }));
            var pending = last.PendingChoice!;
            Check.Eq("chooserOnly", pending.Visibility); Check.Eq("choice-1", pending.ContextId);
            Check.Eq(3, pending.Candidates.Count); Check.True(pending.Candidates.All(c => c.Id.StartsWith("card:")));
            Check.Eq("instance", pending.Kind, "Search keeps its legacy kind and semantics");
        });

        yield return ("generate responses: every offered select/distribute answer passes validation", () =>
        {
            var w = new World();
            var host = w.Put("p1", "Fire", "active", "fire", "fire", "water");
            var ctx = w.Ctx("p1", host.InstanceId);
            var (last, _) = w.Run(ctx, E("EnergyDiscard", "self", energyType: "any", amountKw: "playerChoice"));
            var pending = last.PendingChoice!;
            Check.Eq("select", pending.Kind); Check.Eq(0, pending.MinCount); Check.Eq(3, pending.MaxCount);
            var actions = ActionGenerator.GenerateChoiceResponses(pending, "p1");
            Check.True(actions.Count >= 3, "empty, singles, and the maximal selection");
            foreach (var a in actions.Cast<SubmitChoiceAction>()) ChoiceResolver.Validate(pending, a.Response);
        });
    }
}
