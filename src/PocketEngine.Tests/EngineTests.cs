using PocketEngine.Actions;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>RulesEngine: deterministic contextIds, promotion, chained resume, TargetsSelected (targeting-schema §7.3, §10, §14).</summary>
public static class EngineTests
{
    private static World Striker(int frailBench)
    {
        var w = new World(db => db.Add(Mon("Striker", "fire", 100, new() { new AttackDefinition { Id = "hit", Cost = new(), Damage = 50 } }))
                                  .Add(new CardDefinition
                                  {
                                      Id = "Bolt", Name = "Bolt", CardType = CardType.Trainer,
                                      Trainer = new TrainerDefinition
                                      {
                                          Kind = TrainerKind.Item,
                                          Effects = new() { E("Damage", "activeOpponent", amount: 999), E("ApplyStatus", "chooseOpponent", status: "poisoned") },
                                      },
                                  })
                                  .Add(new CardDefinition
                                  {
                                      Id = "Fossil", Name = "Fossil", CardType = CardType.Pokemon,
                                      Pokemon = new PokemonDefinition
                                      {
                                          Hp = 40, Stage = PokemonStage.Basic, Types = new() { "colorless" }, Attacks = new(),
                                          Abilities = new() { new AbilityDefinition { Id = "crumble", Effects = new() { new EffectData { Type = "Discard", Target = new EffectTarget { Spec = new SelfTarget() } } } } },
                                      },
                                  })
                                  .Add(new CardDefinition
                                  {
                                      Id = "Firebird", Name = "Firebird", CardType = CardType.Pokemon,
                                      Pokemon = new PokemonDefinition
                                      {
                                          Hp = 100, Stage = PokemonStage.Basic, Types = new() { "fire" }, Attacks = new()
                                          {
                                              new AttackDefinition
                                              {
                                                  Id = "scorch", Cost = new(), Damage = 130,
                                                  Effects = new()
                                                  {
                                                      new EffectData
                                                      {
                                                          Type = "FlipCoins", Coins = NumberOrKeyword.OfNumber(1),
                                                          OnTails = new() { new EffectData { Type = "DamagePrevention", Direction = Direction.Outgoing, Target = new EffectTarget { Spec = new SelfTarget() } } },
                                                      },
                                                  },
                                              },
                                          },
                                      },
                                  }));
        w.Put("p1", "Striker", "active");
        w.Put("p2", "Frail", "active");
        for (int i = 0; i < frailBench; i++) w.Put("p2", i % 2 == 0 ? "Water" : "Grass", "bench");
        return w;
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("Discard: a Pokemon discarding ITSELF from the Bench needs no promotion and awards no point (Fossil-style self-discard)", () =>
        {
            var w = Striker(0);
            var toDiscard = w.Put("p1", "Water", "bench");
            var ctx = w.Ctx("p1", toDiscard.InstanceId);
            var discard = new EffectData { Type = "Discard", Target = new EffectTarget { Spec = new SelfTarget() } };
            var (r, remaining) = w.Run(ctx, discard);
            Check.False(r.IsPaused); Check.True(remaining == null);
            Check.Eq(1, r.Count);
            Check.Eq(0, w.P1.Bench.Count);
            Check.Eq(1, w.P1.Discard.Count);
            Check.Eq(0, w.P2.Points, "a voluntary self-discard is not a knockout - no point to the opponent");
        });

        yield return ("Discard: a Pokemon discarding ITSELF from ACTIVE triggers a promotion pause but awards NO point (unlike a knockout)", () =>
        {
            var w = Striker(0);
            var fossil = w.Put("p1", "Fossil", "active");
            var bench1 = w.Put("p1", "Water", "bench");
            w.Put("p1", "Grass", "bench"); // a second Bench candidate, so promotion is a real decision (§7.3)
            w.Engine.Act(new UseAbilityAction("p1", fossil.InstanceId, "crumble"));

            Check.True(w.S.PendingChoice != null, "Active left the board - a replacement must be promoted");
            Check.Eq("p1", w.S.PendingChoice!.PlayerId);
            Check.Eq(0, w.P2.Points, "still not a knockout");
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, bench1.InstanceId)));
            Check.Eq(bench1.InstanceId, w.P1.Active!.InstanceId);
            Check.Eq(1, w.P1.Discard.Count);
        });

        yield return ("Discard: a Pokemon discarding ITSELF from Active with an empty Bench ends the game, still without awarding a point", () =>
        {
            var w = Striker(0);
            var fossil = w.Put("p1", "Fossil", "active");
            w.Engine.Act(new UseAbilityAction("p1", fossil.InstanceId, "crumble"));

            Check.Eq(GameStatus.Finished, w.S.Status);
            Check.Eq("p2", w.S.WinnerId, "p1 has no Pokemon left in play");
            Check.Eq(0, w.P2.Points, "the win is by having no Pokemon in play, not by points/knockout");
        });

        yield return ("DamagePrevention outgoing: tails voids the ENTIRE attack, base damage included (BUG FIX, Moltres)", () =>
        {
            var w = Striker(0);
            var firebird = w.Put("p1", "Firebird", "active");
            var defender = w.P2.Active!;
            w.Rng.Coins.Enqueue(false); // tails
            w.Engine.Act(new AttackAction("p1", "scorch"));
            Check.Eq(0, defender.Damage, "tails - this attack does nothing, not even its printed 130");
        });

        yield return ("DamagePrevention outgoing: heads leaves the attack's damage untouched", () =>
        {
            var w = Striker(0);
            var firebird = w.Put("p1", "Firebird", "active");
            var defender = w.P2.Active!;
            w.Rng.Coins.Enqueue(true); // heads
            var t = w.Engine.Act(new AttackAction("p1", "scorch"));
            Check.Eq(130, t.Dealt(defender), "the full hit (the defender is Knocked Out by it, so its own damage is wiped)");
        });

        yield return ("DamagePrevention incoming: a full-immunity tag blocks attack damage regardless of amount, and expires after its duration", () =>
        {
            var w = Striker(0);
            var firebird = w.Put("p1", "Firebird", "active");
            var defender = w.P2.Active!;
            defender.IncomingDamageImmunities.Add(new ModifierTag { Amount = 0, ValidAtTurnNumber = w.S.TurnNumber });
            w.Rng.Coins.Enqueue(true); // heads - would deal 130 if not immune
            w.Engine.Act(new AttackAction("p1", "scorch"));
            Check.Eq(0, defender.Damage, "immune this turn, regardless of the coin result");
            Check.False(defender.IncomingDamageImmunities.Any(t => t.IsValidNow(w.S.TurnNumber + 2)), "a turn-scoped immunity does not persist past its own turn");
        });

        yield return ("Discard: entity 'card' can target the shared Stadium slot, regardless of query owner", () =>
        {
            var w = Striker(0);
            var attacker = w.Put("p1", "Striker", "active");
            w.S.StadiumInPlay = new StadiumInPlay { InstanceId = "stad-1", OwnerId = "p2", DefinitionKey = K("Fire") };
            w.Engine.RebaselineInvariants(); // the hand-made Stadium is the scenario's card
            var ctx = w.Ctx("p1", attacker.InstanceId);
            var discard = new EffectData
            {
                Type = "Discard",
                Target = new EffectTarget { Spec = new QueryTarget(
                    new TargetQuery { Entity = "card", Zone = new ZoneSpec(new[] { "stadium" }), Owner = "self" }, // "self" (p1) - the Stadium isn't p1's, but isn't gated by owner either
                    new SelectionSpec { Cardinality = new ExactlyCardinality(1) }) },
            };
            var (r, remaining) = w.Run(ctx, discard);
            Check.False(r.IsPaused); Check.True(remaining == null);
            Check.Eq(1, r.Count);
            Check.True(w.S.StadiumInPlay == null, "the Stadium slot is now empty");
            Check.Eq(1, w.P2.Discard.Count, "lands in ITS OWNER's (p2's) discard pile, regardless of who discarded it");
            Check.Eq("stad-1", w.P2.Discard.Single().InstanceId, "the same card, not a new one");
            Check.Eq(0, w.Engine.CheckInvariants().Count, string.Join(" | ", w.Engine.CheckInvariants()));
        });

        yield return ("promotion: with exactly one Benched Pokemon there is no decision, so no pause (auto-resolve, §7.3)", () =>
        {
            var w = Striker(1);
            var bench = w.P2.Bench.Single();
            w.Engine.Act(new AttackAction("p1", "hit"));
            Check.True(w.S.PendingChoice == null, "nothing to decide");
            Check.Eq(bench.InstanceId, w.P2.Active!.InstanceId);
            Check.Eq(0, w.Log("ChoicePending").Count());
            var e = w.Log("TargetsSelected").Single();
            Check.Eq("auto", (string)e.Payload["resolution"]!); Check.Eq("p2", (string)e.Payload["chooser"]!);
        });

        yield return ("promotion: with 2+ Benched Pokemon the defender is asked; a legacy and a canonical answer both work", () =>
        {
            foreach (bool canonical in new[] { false, true })
            {
                var w = Striker(2);
                var pick = w.P2.Bench[1];
                w.Engine.Act(new AttackAction("p1", "hit"));
                var pending = w.S.PendingChoice!;
                Check.Eq("p2", pending.PlayerId); Check.Eq("select", pending.Kind); Check.Eq("choice-1", pending.ContextId);
                Check.Eq(2, pending.Candidates.Count);
                var response = canonical ? ChoiceResponse.ForSelected(pending.ContextId, new[] { new Candidate(CandidateIds.Pokemon(pick.InstanceId)) })
                                         : ChoiceResponse.ForInstance(pending.ContextId, pick.InstanceId);
                w.Engine.Act(new SubmitChoiceAction("p2", response));
                Check.True(w.S.PendingChoice == null);
                Check.Eq(pick.InstanceId, w.P2.Active!.InstanceId);
                var chosen = w.Log("TargetsSelected").Single();
                Check.Eq("supplied", (string)chosen.Payload["resolution"]!); Check.Eq("choice-1", (string)chosen.Payload["contextId"]!);
            }
        });

        yield return ("promotion: a response with the wrong contextId is rejected and leaves the choice pending", () =>
        {
            var w = Striker(2);
            w.Engine.Act(new AttackAction("p1", "hit"));
            var pending = w.S.PendingChoice!;
            var bad = ChoiceResponse.ForSelected("choice-42", new[] { new Candidate(CandidateIds.Pokemon(w.P2.Bench[0].InstanceId)) });
            Check.Throws<RuleViolation>(() => w.Engine.Act(new SubmitChoiceAction("p2", bad)));
            Check.True(ReferenceEquals(pending, w.S.PendingChoice));
        });

        yield return ("contextIds are a deterministic per-game counter: identical runs raise identical ids, and StartGame resets it", () =>
        {
            string Run()
            {
                var w = Striker(2);
                w.Engine.Act(new AttackAction("p1", "hit"));
                return w.S.PendingChoice!.ContextId;
            }
            Check.Eq(Run(), Run());
            var w2 = Striker(2);
            Check.Eq("choice-1", ((IEffectHost)w2.Engine).NextChoiceContextId());
            Check.Eq("choice-2", ((IEffectHost)w2.Engine).NextChoiceContextId());
        });

        yield return ("chained resume: the answer to a knockout promotion is NOT handed to effects queued behind it (BUG FIX)", () =>
        {
            // Bolt: Damage(999) KOs the opponent's Active, then ApplyStatus targets chooseOpponent.
            // Before: the promotion answer (a raw instance id) leaked into the queued ApplyStatus as if it were
            // ITS answer, and silently poisoned whichever Pokemon the DEFENDER happened to promote.
            var w = Striker(2);
            var bolt = w.Put("p1", "Bolt", "hand");
            var promoted = w.P2.Bench[0]; var other = w.P2.Bench[1];
            w.Engine.Act(new PlayTrainerAction("p1", bolt.InstanceId));
            Check.Eq("p2", w.S.PendingChoice!.PlayerId);
            w.Engine.Act(new SubmitChoiceAction("p2", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, promoted.InstanceId)));

            var next = w.S.PendingChoice;
            Check.True(next != null, "the queued ApplyStatus must now ask ITS chooser (the attacker) which Pokemon to poison");
            Check.Eq("p1", next!.PlayerId);
            Check.Eq("Choose one of your opponent's Pokemon", next.Prompt);
            Check.False(promoted.StatusConditions.Contains(StatusCondition.Poisoned), "the promotion answer must not be reused");
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, other.InstanceId)));
            Check.True(other.StatusConditions.Contains(StatusCondition.Poisoned) || other.StatusConditions.Count == 0, "status applies to the attacker's pick (or is a no-op on the bench)");
            Check.False(promoted.StatusConditions.Contains(StatusCondition.Poisoned));
        });

        yield return ("chained resume: two INDEPENDENT chooseOwn decisions in one effect list each get their OWN PendingChoice (BUG FIX, ContextId guard)", () =>
        {
            // TwoHeals: Heal(10, chooseOwn) then Heal(5, chooseOwn) - both draw from the exact same
            // candidate pool (the acting player's Active + Bench), so the first answer is ALWAYS a
            // structurally valid answer to the second query too. Before the ContextId/consumption guard,
            // TargetSelector.Select had no way to tell "an answer for someone else's decision" from "an
            // answer for mine" beyond shape - so the second Heal would have silently reused the first
            // answer's target instead of asking its own chooser, and the whole trainer would have resolved
            // in one PlayTrainerAction with no second pause at all.
            var w = new World(db => db.Add(Mon("Striker", "fire", 100, new()))
                                      .Add(new CardDefinition
                                      {
                                          Id = "TwoHeals", Name = "TwoHeals", CardType = CardType.Trainer,
                                          Trainer = new TrainerDefinition
                                          {
                                              Kind = TrainerKind.Item,
                                              Effects = new() { E("Heal", "chooseOwn", amount: 10), E("Heal", "chooseOwn", amount: 5) },
                                          },
                                      }));
            w.Put("p2", "Fire", "active"); // a settled game always has an Active Pokemon on both sides
            var active = w.Put("p1", "Striker", "active"); active.Damage = 30;
            var b1 = w.Put("p1", "Water", "bench"); b1.Damage = 30;
            var b2 = w.Put("p1", "Grass", "bench"); b2.Damage = 30;
            var card = w.Put("p1", "TwoHeals", "hand");

            w.Engine.Act(new PlayTrainerAction("p1", card.InstanceId));
            var first = w.S.PendingChoice!;
            Check.Eq("p1", first.PlayerId); Check.Eq(3, first.Candidates.Count); Check.Eq("choice-1", first.ContextId);
            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, b1.InstanceId)));
            Check.Eq(20, b1.Damage, "the first Heal(10) applied to b1");

            var second = w.S.PendingChoice;
            Check.True(second != null, "the second Heal must raise its OWN PendingChoice, not silently reuse b1 again");
            Check.Eq("p1", second!.PlayerId); Check.Eq(3, second.Candidates.Count);
            Check.Eq("choice-2", second.ContextId, "a genuinely new decision, not the first one re-surfacing");
            Check.Eq(20, b1.Damage, "unaffected by the still-pending second Heal");

            w.Engine.Act(new SubmitChoiceAction("p1", ChoiceResponse.ForInstance(w.S.PendingChoice!.ContextId, b2.InstanceId)));
            Check.True(w.S.PendingChoice == null);
            Check.Eq(20, b1.Damage, "the first Heal's target is untouched by the second");
            Check.Eq(25, b2.Damage, "the second Heal(5) applied to its OWN chosen target");
        });

        yield return ("legal actions during a select choice: the chooser gets valid responses, the other player gets none", () =>
        {
            var w = Striker(2);
            w.Engine.Act(new AttackAction("p1", "hit"));
            var mine = w.Engine.GenerateLegalActions(w.S, "p2");
            Check.Eq(2, mine.Count); Check.True(mine.All(a => a is SubmitChoiceAction));
            foreach (var a in mine.Cast<SubmitChoiceAction>()) ChoiceResolver.Validate(w.S.PendingChoice!, a.Response);
            Check.Eq(0, w.Engine.GenerateLegalActions(w.S, "p1").Count);
        });

        yield return ("ChoicePending event: public choices carry candidates; deck-derived ones carry redaction metadata for the chooser only", () =>
        {
            var w = Striker(2);
            w.Engine.Act(new AttackAction("p1", "hit"));
            var e = w.Log("ChoicePending").Single();
            Check.Eq("public", (string)e.Payload["visibility"]!); Check.False(e.Payload.ContainsKey("redact"));
            Check.Eq(2, ((List<Dictionary<string, object?>>)e.Payload["candidates"]!).Count, "structured {id,count} candidates");
        });
    }
}
