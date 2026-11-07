using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>Effect primitives on the new pipeline: pause/resume, refs, energy selection, Switch (targeting-schema §10, §11, §17).</summary>
public static class EffectTests
{
    private static string P(CardInstance c) => CandidateIds.Pokemon(c.InstanceId);

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("chooseOwn: pauses with 2+ candidates, and resuming equals resolving inline with the same choice (property 11)", () =>
        {
            int Damage(bool viaPause)
            {
                var w = new World();
                var a = w.Put("p1", "Fire", "active"); var b = w.Put("p1", "Water", "bench"); b.Damage = 40;
                var effects = new[] { E("Heal", "chooseOwn", amount: 30) };
                if (viaPause)
                {
                    var ctx = w.Ctx("p1", a.InstanceId);
                    var (last, remaining) = w.Run(ctx, effects);
                    Check.True(last.IsPaused); Check.Eq("Choose one of your own Pokemon", last.PendingChoice!.Prompt);
                    var (done, rest) = w.Answer(ctx, last.PendingChoice, ChoiceResponse.ForInstance(last.PendingChoice!.ContextId, b.InstanceId), remaining!);
                    Check.False(done.IsPaused); Check.True(rest == null);
                }
                else w.Run(w.Ctx("p1", a.InstanceId, new ChoiceData { TargetInstanceId = b.InstanceId }), effects);
                return b.Damage;
            }
            Check.Eq(10, Damage(false)); Check.Eq(10, Damage(true));
        });

        yield return ("chooseOwn: one candidate auto-resolves, zero fizzles - neither pauses", () =>
        {
            var w = new World(); var a = w.Put("p1", "Fire", "active"); a.Damage = 50;
            var (last, _) = w.Run(w.Ctx("p1", a.InstanceId), E("Heal", "chooseOwn", amount: 20));
            Check.False(last.IsPaused); Check.Eq(30, a.Damage);
            var empty = new World();
            var (none, _) = empty.Run(empty.Ctx("p1", "nobody"), E("Heal", "chooseOwn", amount: 20));
            Check.False(none.IsPaused);
        });

        yield return ("TargetsSelected is emitted for choose/random selections, not for structurally fixed ones", () =>
        {
            var w = new World(); var a = w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            w.Run(w.Ctx("p1", a.InstanceId), E("Damage", "activeOpponent", amount: 10));
            Check.Eq(0, w.Log("TargetsSelected").Count(), "fixed keywords stay silent (keeps existing logs unchanged)");
            w.Run(w.Ctx("p1", a.InstanceId), E("Heal", "chooseOwn", amount: 10));
            var e = w.Log("TargetsSelected").Single();
            Check.Eq("auto", (string)e.Payload["resolution"]!); Check.Eq(1, (int)e.Payload["candidateCount"]!);
        });

        yield return ("refs: a result recorded before a pause is usable after it (property 12)", () =>
        {
            var w = new World();
            var a = w.Put("p1", "Fire", "active"); var b = w.Put("p1", "Water", "bench"); b.Damage = 60; a.Damage = 60;
            var effects = new[] { E("Heal", "chooseOwn", amount: 10, id: "who"), E("Heal", "ref:who", amount: 20) };
            var ctx = w.Ctx("p1", a.InstanceId);
            var (last, remaining) = w.Run(ctx, effects);
            Check.True(last.IsPaused);
            var (done, rest) = w.Answer(ctx, last.PendingChoice!, ChoiceResponse.ForInstance(last.PendingChoice!.ContextId, b.InstanceId), remaining!);
            Check.False(done.IsPaused); Check.True(rest == null);
            Check.Eq(30, b.Damage, "10 then 20 on the chosen Pokemon"); Check.Eq(60, a.Damage, "the other Pokemon is untouched");
            Check.Eq(P(b), ctx.Results["who"].Targets!.Targets.Single().Id);
        });

        yield return ("refs: a stale ref (target knocked out since) is dropped on use - the effect sees an empty set (property 13)", () =>
        {
            var w = new World();
            var a = w.Put("p1", "Fire", "active"); var b = w.Put("p1", "Water", "bench"); b.Damage = 50;
            var ctx = w.Ctx("p1", a.InstanceId);
            ctx.Results["who"] = new ResolvedResult { Targets = new SelectedTargets(new[] { new Candidate(P(b)) }), Origin = new ResultOrigin("pokemon", new[] { "active", "bench" }, "self", "p1") };
            w.P1.Bench.Remove(b); w.P1.Discard.Add(b);
            w.Run(ctx, E("Heal", "ref:who", amount: 20));
            Check.Eq(50, b.Damage, "the healed target must not come back from the discard pile");
            Check.Eq(0, w.Log("Healed").Count());
        });

        yield return ("refs: an id never recorded in Results resolves to an empty set (not an error, not a fallback to anywhere else) (BUG FIX, Scope retired)", () =>
        {
            var w = new World(); var a = w.Put("p1", "Fire", "active"); a.Damage = 40;
            var ctx = w.Ctx("p1", a.InstanceId);
            w.Run(ctx, E("Heal", "ref:neverset", amount: 10));
            Check.Eq(40, a.Damage, "an unknown ref is an empty target set, not an exception and not a no-op default target");
            Check.Eq(0, w.Log("Healed").Count());

            // A Results entry that DOES exist but revalidated to empty (property 13) must stay empty too -
            // Results is the only store a ref ever reads from, so there is nowhere else for it to fall back to.
            ctx.Results["stale"] = new ResolvedResult { Targets = SelectedTargets.Empty, Origin = ResultOrigin.AnyBoardPokemon("p1") };
            w.Run(ctx, E("Heal", "ref:stale", amount: 10));
            Check.Eq(40, a.Damage);
        });

        yield return ("FlipCoins: nested effects can reference the flip's own pinned target ({ref: flip}) - Misty (BUG FIX)", () =>
        {
            var w = new World();
            var active = w.Put("p1", "Water", "active"); var other = w.Put("p1", "Water", "bench");
            w.Rng.Coins.Enqueue(true); w.Rng.Coins.Enqueue(true); w.Rng.Coins.Enqueue(false); // heads, heads, tails
            var flip = E("FlipCoins", "activeSelf", id: "flip", onHeads: new() { E("AttachEnergy", "ref:flip", energyType: "water") });
            var flipUntilTails = new EffectData
            {
                Type = "FlipCoins", Id = "flip", Target = EffectTarget.OfKeyword("activeSelf"), Coins = NumberOrKeyword.OfKeyword("untilTails"),
                OnHeads = new() { E("AttachEnergy", "ref:flip", energyType: "water") },
            };
            w.Run(w.Ctx("p1", active.InstanceId), flipUntilTails);
            Check.Eq(2, active.AttachedEnergy.Count(e => e == "water"), "two heads -> two Energy on the pinned Pokemon");
            Check.Eq(0, other.AttachedEnergy.Count);
        });

        yield return ("EnergyDiscard: legacy shapes keep their behaviour (all / specific type / amount all / null type)", () =>
        {
            var w = new World();
            var host = w.Put("p1", "Fire", "active", "fire", "fire", "water");
            var ctx = w.Ctx("p1", host.InstanceId);
            var (r1, _) = w.Run(ctx, E("EnergyDiscard", "self", energyType: "fire", amount: 1));
            Check.Eq(1, r1.Count); Check.Seq(new[] { "fire", "water" }, host.AttachedEnergy);
            var (r2, _) = w.Run(ctx, E("EnergyDiscard", "self", energyType: "fire", amountKw: "all"));
            Check.Eq(1, r2.Count); Check.Seq(new[] { "water" }, host.AttachedEnergy);
            var (r3, _) = w.Run(ctx, E("EnergyDiscard", "self", energyType: "grass", amount: 5));
            Check.Eq(0, r3.Count, "asking for more than exists discards what exists");
            var (r4, _) = w.Run(ctx, E("EnergyDiscard", "self", energyType: "all"));
            Check.Eq(1, r4.Count); Check.Eq(0, host.AttachedEnergy.Count);
            Check.Eq(4, w.Log("EnergyDiscarded").Count(), "one event per host per effect, including zero-count ones, as before");
        });

        yield return ("EnergyDiscard: random from the opponent's whole board takes exactly `amount`, uses k RNG calls, and only from Pokemon that have Energy", () =>
        {
            var w = new World();
            var me = w.Put("p1", "Fire", "active");
            var o1 = w.Put("p2", "Fire", "active", "fire"); var o2 = w.Put("p2", "Water", "bench"); var o3 = w.Put("p2", "Grass", "bench", "grass", "grass");
            var (r, _) = w.Run(w.Ctx("p1", me.InstanceId), E("EnergyDiscard", "allOpponent", energyType: "random", amount: 2));
            Check.Eq(2, r.Count); Check.Eq(2, w.Rng.PickCalls);
            Check.Eq(1, o1.AttachedEnergy.Count + o3.AttachedEnergy.Count, "3 Energy on the board, 2 discarded");
            Check.Eq(0, o2.AttachedEnergy.Count);
            var ann = w.Log("TargetsSelected").Single();
            Check.Eq("random", (string)ann.Payload["resolution"]!); Check.Eq("exactly", (string)ann.Payload["mode"]!);
        });

        yield return ("EnergyDiscard: amount playerChoice pauses over (host,type) candidates; the answer discards exactly that, and the count is readable via ref", () =>
        {
            var w = new World();
            var host = w.Put("p1", "Fire", "active", "fire", "fire", "water");
            var effects = new[] { E("EnergyDiscard", "self", energyType: "any", amountKw: "playerChoice", id: "sacrifice") };
            var ctx = w.Ctx("p1", host.InstanceId);
            var (last, remaining) = w.Run(ctx, effects);
            var pending = last.PendingChoice!;
            Check.Eq("select", pending.Kind); Check.Seq(new[] { 2, 1 }, pending.Candidates.Select(c => c.Count));
            var fireId = CandidateIds.Energy(host.InstanceId, "fire");
            var (done, _) = w.Answer(ctx, pending, ChoiceResponse.ForSelected(pending.ContextId, new[] { new Candidate(fireId, 2) }), remaining!);
            Check.Eq(2, done.Count); Check.Seq(new[] { "water" }, host.AttachedEnergy);
            Check.Eq(2, ctx.Results["sacrifice"].Count);
        });

        yield return ("EnergyDiscard: the empty answer (discard nothing) is valid when playerChoice allows zero", () =>
        {
            var w = new World(); var host = w.Put("p1", "Fire", "active", "fire");
            var effects = new[] { E("EnergyDiscard", "self", energyType: "fire", amountKw: "playerChoice") };
            var ctx = w.Ctx("p1", host.InstanceId);
            var (last, remaining) = w.Run(ctx, effects);
            var (done, _) = w.Answer(ctx, last.PendingChoice!, ChoiceResponse.ForSelected(last.PendingChoice!.ContextId, Array.Empty<Candidate>()), remaining!);
            Check.Eq(0, done.Count); Check.Eq(1, host.AttachedEnergy.Count);
        });

        yield return ("EnergyDiscard: two dependent choices in one effect throw loudly instead of looping (split via id/ref, §11.3)", () =>
        {
            var w = new World();
            var a = w.Put("p1", "Fire", "active", "fire", "water"); var b = w.Put("p1", "Water", "bench", "fire", "water");
            var effects = new[] { E("EnergyDiscard", "chooseOwn", energyType: "any", amountKw: "playerChoice") };
            var ctx = w.Ctx("p1", a.InstanceId);
            var (last, remaining) = w.Run(ctx, effects);
            Check.Eq("select", last.PendingChoice!.Kind);
            var validated = ChoiceResolver.Validate(last.PendingChoice, ChoiceResponse.ForInstance(last.PendingChoice!.ContextId, b.InstanceId));
            Check.Throws<NotSupportedException>(() => EffectRunner.RunEffectsResumable(ctx with { Choice = ChoiceResolver.ToChoiceData(validated) }, remaining!));
        });

        yield return ("...and the two-step form works: pick the Pokemon (id), then discard on the ref", () =>
        {
            var w = new World();
            var a = w.Put("p1", "Fire", "active", "fire"); var b = w.Put("p1", "Water", "bench", "fire", "fire");
            var effects = new[] { E("Heal", "chooseOwn", amount: 0, id: "who"), E("EnergyDiscard", "ref:who", energyType: "fire", amount: 1) };
            var ctx = w.Ctx("p1", a.InstanceId);
            var (last, remaining) = w.Run(ctx, effects);
            var (done, _) = w.Answer(ctx, last.PendingChoice!, ChoiceResponse.ForInstance(last.PendingChoice!.ContextId, b.InstanceId), remaining!);
            Check.False(done.IsPaused); Check.Eq(1, b.AttachedEnergy.Count); Check.Eq(1, a.AttachedEnergy.Count);
        });

        yield return ("Switch: chooser 'opponent' pauses FOR THE OPPONENT, and the resumed answer completes it (no infinite pause)", () =>
        {
            var w = new World();
            var me = w.Put("p1", "Fire", "active"); var oa = w.Put("p2", "Fire", "active");
            var ob1 = w.Put("p2", "Water", "bench"); var ob2 = w.Put("p2", "Grass", "bench");
            var effects = new[] { E("Switch", "activeOpponent", chooser: "opponent") };
            var ctx = w.Ctx("p1", me.InstanceId);
            var (last, remaining) = w.Run(ctx, effects);
            Check.True(last.IsPaused); Check.Eq("p2", last.PendingChoice!.PlayerId); Check.Eq("Choose your new Active Pokemon", last.PendingChoice.Prompt);
            Check.Seq(new[] { ob1.InstanceId, ob2.InstanceId }, last.PendingChoice.Options);
            var (done, _) = w.Answer(ctx, last.PendingChoice, ChoiceResponse.ForInstance(last.PendingChoice!.ContextId, ob2.InstanceId), remaining!);
            Check.False(done.IsPaused); Check.Eq(ob2.InstanceId, w.P2.Active!.InstanceId);
        });

        yield return ("Switch: a single Benched Pokemon auto-promotes; an empty bench is a no-op", () =>
        {
            var w = new World(); var me = w.Put("p1", "Fire", "active"); var only = w.Put("p1", "Water", "bench");
            var (last, _) = w.Run(w.Ctx("p1", me.InstanceId), E("Switch", "self", chooser: "controller"));
            Check.False(last.IsPaused); Check.Eq(only.InstanceId, w.P1.Active!.InstanceId);
            var w2 = new World(); var lone = w2.Put("p1", "Fire", "active");
            var (none, _) = w2.Run(w2.Ctx("p1", lone.InstanceId), E("Switch", "self"));
            Check.False(none.IsPaused); Check.Eq(lone.InstanceId, w2.P1.Active!.InstanceId);
        });

        yield return ("Discard: a canonical target's authored SelectionSpec is authoritative, not overridden by amount/chooser (BUG FIX, Koga)", () =>
        {
            var w = new World();
            var me = w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            var c1 = w.Put("p2", "Water", "hand"); var c2 = w.Put("p2", "Grass", "hand"); var c3 = w.Put("p2", "Fire", "hand");
            var koga = new EffectData
            {
                Type = "Discard",
                Target = new EffectTarget
                {
                    Spec = new QueryTarget(
                        new TargetQuery { Entity = "card", Zone = new ZoneSpec(new[] { "hand" }), Owner = "opponent" },
                        new SelectionSpec { Cardinality = new ExactlyCardinality(2), SelectionMode = SelectionModes.Choose, Chooser = SelectionModes.Opponent, Prompt = "Choose 2 cards to discard" }),
                },
                // A stale amount/chooser pair that, before the fix, would have silently WON over the
                // authored selection above (discarding all 3 cards with the acting player as chooser).
                Amount = NumberOrKeyword.OfKeyword("all"),
                Chooser = Chooser.Controller,
            };
            var ctx = w.Ctx("p1", me.InstanceId);
            var (last, remaining) = w.Run(ctx, koga);
            Check.True(last.IsPaused, "3 candidates, exactly 2 wanted - a real decision, and it must belong to p2 (the authored chooser), not p1");
            Check.Eq("p2", last.PendingChoice!.PlayerId);
            Check.Eq(3, last.PendingChoice.Candidates.Count);
            Check.Eq("Choose 2 cards to discard", last.PendingChoice.Prompt);
            var (done, rest) = w.Answer(ctx, last.PendingChoice, ChoiceResponse.ForSelected(last.PendingChoice.ContextId, new[] { new Candidate(CandidateIds.Card(c1.InstanceId)), new Candidate(CandidateIds.Card(c2.InstanceId)) }), remaining!);
            Check.False(done.IsPaused); Check.True(rest == null);
            Check.Eq(2, done.Count);
            Check.Eq(1, w.P2.Hand.Count, "exactly 2 discarded, per the authored selection, not all 3");
            Check.True(w.P2.Hand.Single().InstanceId == c3.InstanceId);
        });

        yield return ("Discard: the plain-keyword shorthand is intentionally gone - a bare keyword target now throws (full generalization requires canonical form)", () =>
        {
            var w = new World();
            var me = w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            w.Put("p2", "Water", "hand");
            var effects = new[] { E("Discard", "handOpponent", amount: 2, chooser: "opponent") };
            var ctx = w.Ctx("p1", me.InstanceId);
            Check.Throws<InvalidOperationException>(() => w.Run(ctx, effects));
        });

        yield return ("Discard: entity 'card' works from a DECK, not just a hand (BUG FIX, Rhyperior) - random selection, either player's deck", () =>
        {
            var w = new World();
            var me = w.Put("p1", "Fire", "active");
            w.P1.Deck.Clear(); // World seeds a 20-card deck by default; start from a clean slate for this test
            w.Put("p1", "Water", "deck"); w.Put("p1", "Grass", "deck"); w.Put("p1", "Fire", "deck");
            var ctx = w.Ctx("p1", me.InstanceId);
            var discard = new EffectData
            {
                Type = "Discard",
                Target = new EffectTarget { Spec = new QueryTarget(
                    new TargetQuery { Entity = "card", Zone = new ZoneSpec(new[] { "deck" }), Owner = "self" },
                    new SelectionSpec { Cardinality = new ExactlyCardinality(2), SelectionMode = SelectionModes.Random }) },
            };
            var (r, remaining) = w.Run(ctx, discard);
            Check.False(r.IsPaused, "random selection never pauses");
            Check.True(remaining == null);
            Check.Eq(2, r.Count);
            Check.Eq(1, w.P1.Deck.Count, "3 in deck - 2 discarded");
            Check.Eq(2, w.P1.Discard.Count);
        });

        yield return ("Discard: entity 'tool' removes an attached Tool and moves it to its owner's discard pile as the same card", () =>
        {
            var w = new World();
            var me = w.Put("p1", "Fire", "active");
            var opponentActive = w.Put("p2", "Water", "active");
            var tool = opponentActive.AttachTool(K("Fire")); // stand-in tool key; seeded directly
            w.Engine.RebaselineInvariants();                 // the hand-made Tool is the scenario's card
            var ctx = w.Ctx("p1", me.InstanceId);
            var discard = new EffectData
            {
                Type = "Discard",
                Target = new EffectTarget { Spec = new QueryTarget(
                    new TargetQuery { Entity = "tool", Zone = new ZoneSpec(new[] { "attached" }), Owner = "opponent" },
                    new SelectionSpec { Cardinality = new ExactlyCardinality(1) }) },
            };
            var (r, remaining) = w.Run(ctx, discard);
            Check.False(r.IsPaused, "only one qualifying host - auto-resolves");
            Check.True(remaining == null);
            Check.Eq(1, r.Count);
            Check.Eq(0, opponentActive.AttachedTools.Count);
            Check.Eq(1, w.P2.Discard.Count, "the discarded Tool lands in ITS OWNER's discard pile");
            Check.Eq(tool.InstanceId, w.P2.Discard.Single().InstanceId, "... and it is the same card it was while attached, not a new one");
            Check.Eq(0, w.Engine.CheckInvariants().Count, string.Join(" | ", w.Engine.CheckInvariants()));
        });

        yield return ("MoveEnergy: Lt. Surge-style bench->active still works through the pipeline's fixed selectors", () =>
        {
            var w = new World();
            var active = w.Put("p1", "Fire", "active", "lightning");
            var b1 = w.Put("p1", "Water", "bench", "lightning", "fire"); var b2 = w.Put("p1", "Grass", "bench", "lightning");
            var (r, _) = w.Run(w.Ctx("p1", active.InstanceId), E("MoveEnergy", energyType: "lightning", amountKw: "all", source: "benchSelf", destination: "activeSelf"));
            Check.Eq(2, r.Count); Check.Eq(3, active.AttachedEnergy.Count(e => e == "lightning"));
            Check.Seq(new[] { "fire" }, b1.AttachedEnergy); Check.Eq(0, b2.AttachedEnergy.Count);
            Check.Eq(1, w.Log("EnergyMoved").Count());
        });

        yield return ("MoveEnergy: Staryu with only one qualifying Benched Water Pokemon auto-resolves, no pause (§7.3)", () =>
        {
            var w = new World();
            var active = w.Put("p1", "Fire", "active");
            var b1 = w.Put("p1", "Water", "bench", "water");
            var (r, remaining) = w.Run(w.Ctx("p1", active.InstanceId), E("MoveEnergy", energyType: "water", amount: 1, source: "benchSelf", destination: "activeSelf", filter: new() { ["type"] = "water" }));
            Check.False(r.IsPaused, "only one Benched Water Pokemon has Water Energy - nothing to decide");
            Check.True(remaining == null);
            Check.Eq(1, r.Count); Check.Eq(0, b1.AttachedEnergy.Count); Check.Seq(new[] { "water" }, active.AttachedEnergy);
        });

        yield return ("MoveEnergy: Staryu with two qualifying Benched Water Pokemon now pauses for a real choice (BUG FIX)", () =>
        {
            var w = new World();
            var active = w.Put("p1", "Fire", "active");
            var b1 = w.Put("p1", "Water", "bench", "water"); var b2 = w.Put("p1", "Water", "bench", "water");
            var effect = E("MoveEnergy", energyType: "water", amount: 1, source: "benchSelf", destination: "activeSelf", filter: new() { ["type"] = "water" });
            var ctx = w.Ctx("p1", active.InstanceId);
            var (last, remaining) = w.Run(ctx, effect);
            Check.True(last.IsPaused, "two qualifying hosts - which one to draw from is a real decision, not a coin flip of bench order");
            Check.Eq("p1", last.PendingChoice!.PlayerId);
            Check.Eq(2, last.PendingChoice.Candidates.Count);
            var (done, rest) = w.Answer(ctx, last.PendingChoice, ChoiceResponse.ForSelected(last.PendingChoice.ContextId, new[] { new Candidate(CandidateIds.Energy(b2.InstanceId, "water")) }), remaining!);
            Check.False(done.IsPaused); Check.True(rest == null);
            Check.Eq(1, done.Count);
            Check.Seq(new[] { "water" }, b1.AttachedEnergy, "the un-chosen host keeps its Energy");
            Check.Eq(0, b2.AttachedEnergy.Count);
            Check.Seq(new[] { "water" }, active.AttachedEnergy);
        });

        yield return ("MoveEnergy: the Pokemon-type filter excludes a Benched non-Water host even though it holds Water Energy (Staryu's 'filter', not `energyType`)", () =>
        {
            var w = new World();
            var active = w.Put("p1", "Fire", "active");
            var offType = w.Put("p1", "Grass", "bench", "water"); // Grass-type Pokemon that happens to carry a Water Energy
            var onType = w.Put("p1", "Water", "bench", "water");
            var (r, remaining) = w.Run(w.Ctx("p1", active.InstanceId), E("MoveEnergy", energyType: "water", amount: 1, source: "benchSelf", destination: "activeSelf", filter: new() { ["type"] = "water" }));
            Check.False(r.IsPaused, "only the Water-type host qualifies once the Pokemon filter excludes the Grass-type one");
            Check.True(remaining == null);
            Check.Eq(1, r.Count);
            Check.Seq(new[] { "water" }, offType.AttachedEnergy, "excluded by the Pokemon-type filter, untouched despite holding matching Energy");
            Check.Eq(0, onType.AttachedEnergy.Count);
        });

        yield return ("conditions: the shared predicate evaluator keeps the old permissive/name semantics (via MoveEnergy, which evaluates them)", () =>
        {
            int MovedWith(EffectCondition cond)
            {
                var w = new World();
                var active = w.Put("p1", "Fire", "active"); w.Put("p1", "Water", "bench", "lightning");
                var e = new EffectData
                {
                    Type = "MoveEnergy", Source = "benchSelf", Destination = "activeSelf", EnergyType = Model.EnergyType.Lightning, Amount = NumberOrKeyword.OfKeyword("all"),
                    Condition = new() { cond },
                };
                w.Run(w.Ctx("p1", active.InstanceId), e);
                return active.AttachedEnergy.Count;
            }
            Check.Eq(1, MovedWith(new EffectCondition { Subject = "activeSelf", Check = "name", Value = System.Text.Json.JsonSerializer.SerializeToElement(new[] { "Fire", "Water" }) }));
            Check.Eq(0, MovedWith(new EffectCondition { Subject = "activeSelf", Check = "name", Value = System.Text.Json.JsonSerializer.SerializeToElement("Grass") }), "wrong name -> condition fails");
            Check.Eq(1, MovedWith(new EffectCondition { Subject = "activeSelf", Check = "someUnimplementedCheck" }), "unknown checks pass in `condition`, as before");
            Check.Eq(0, MovedWith(new EffectCondition { Subject = "activeOpponent", Check = "name", Value = System.Text.Json.JsonSerializer.SerializeToElement("Fire") }), "no opposing Active -> false");
        });
    }
}
