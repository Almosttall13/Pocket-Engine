using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Continuations;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;
using static PocketEngine.Tests.World;

namespace PocketEngine.Tests;

/// <summary>Hidden-information leaks, the load-time pause check, tags in saves, Tools, registries, and the smaller hardening items.</summary>
public static class HardeningTests
{
    private static CardDatabase LoadCard(string effectsJson)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, $$"""
            { "setId": "x", "setVersion": 1, "cards": [ { "id": "X-1", "name": "Hitter", "cardType": "pokemon", "pokemon": { "stage": "basic", "hp": 60, "types": ["fire"], "retreatCost": 1,
              "attacks": [ { "id": "hit", "name": { "en": "Hit" }, "cost": [], "damage": 10, "effects": [ {{effectsJson}} ], "text": {} } ], "abilities": [] } } ] }
            """);
        try { return new CardDatabase().LoadSetFile(path); } finally { File.Delete(path); }
    }

    private static void Refuses(string effectsJson, string expected)
    {
        var ex = Check.Throws<Exception>(() => LoadCard(effectsJson));
        Check.True(ex is InvalidDataException || ex is JsonException, ex.GetType().Name + ": " + ex.Message);
        Check.True(ex.Message.Contains(expected) || ex.InnerException?.Message.Contains(expected) == true, $"expected '{expected}': {ex.Message}");
    }

    private static PendingChoice HiddenChoice(string chooser, params string[] cardIds) => new()
    {
        ContextId = "choice-1", PlayerId = chooser, Kind = "select", Visibility = "chooserOnly", MinCount = 0, MaxCount = 2, Prompt = "Choose",
        Options = cardIds, Candidates = cardIds.Select(id => new Candidate(CandidateIds.Card(id))).ToList(), Cardinality = new PlayerChoiceCardinality(0, 2),
    };

    public static IEnumerable<(string, Action)> All()
    {
        // ------------------------------------------------------------------ hidden information
        yield return ("leak: a selection from hidden cards hides its candidate count from everyone but its audience, and the audience can be several players", () =>
        {
            var w = new World(); w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            var q = new QueryTarget(new TargetQuery { Entity = "card", Zone = new ZoneSpec(new[] { Zones.Hand }), Owner = "opponent" },
                new SelectionSpec { Cardinality = new ExactlyCardinality(1), SelectionMode = SelectionModes.Choose, Chooser = SelectionModes.Controller });
            var outcome = new SelectionOutcome { Kind = SelectionKind.Supplied, Targets = new SelectedTargets(new[] { new Candidate(CandidateIds.Card("ci-9")) }) };
            EffectToolkit.AnnounceSelection(w.Ctx("p1", w.P1.Active!.InstanceId), q, outcome, candidateCount: 7, effectId: null);
            var e = w.Log("TargetsSelected").Single();
            Check.True(e.Payload.ContainsKey("candidateCount"));
            foreach (var viewer in new[] { "p1", "p2" }) // the chooser, and the owner of the hand
            {
                var seen = e.ProjectFor(viewer).Payload;
                Check.Eq(7, (int)seen["candidateCount"]!); Check.True(seen.ContainsKey("selected"), viewer + " sees the selection");
            }
            var other = e.ProjectFor("p3").Payload;
            Check.False(other.ContainsKey("candidateCount"), "a bystander is not told how many cards matched");
            Check.False(other.ContainsKey("selected"));
        });

        yield return ("leak: a choice over hidden cards shows its bounds, its cardinality and its candidates only to the chooser, who also gets the cards' names", () =>
        {
            var w = new World(); var a = w.Put("p1", "Fire", "deck");
            w.S.PendingChoice = HiddenChoice("p1", a.InstanceId);
            var mine = w.Engine.ViewFor("p1").PendingChoice!;
            Check.Eq(2, mine.MaxCount); Check.True(mine.Cardinality != null && mine.Candidates != null);
            Check.Eq("Fire", w.Db.Get(mine.CardKeys![a.InstanceId]).Name);
            var theirs = w.Engine.ViewFor("p2").PendingChoice!;
            Check.Eq(0, theirs.MinCount); Check.Eq(0, theirs.MaxCount);
            Check.True(theirs.Cardinality == null && theirs.Candidates == null && theirs.Options == null && theirs.CardKeys == null);
            w.S.PendingChoice = null;
        });

        yield return ("leak: offered card names are ordered by id, including attached Tools", () =>
        {
            var w = new World(db => db.Add(new CardDefinition
            {
                Id = "Tool", Name = "Tool", CardType = CardType.Trainer, Trainer = new TrainerDefinition { Kind = TrainerKind.Tool },
            }));
            var holder = w.Put("p1", "Fire", "active");
            holder.AttachTool("t:Tool", "tool-instance");
            string tool = CandidateIds.Tool(holder.InstanceId, "tool-instance");
            var first = w.Put("p1", "Fire", "deck");
            var second = w.Put("p1", "Water", "deck");
            w.P1.Deck.Sort((left, right) => StringComparer.Ordinal.Compare(right.InstanceId, left.InstanceId));
            w.S.PendingChoice = new PendingChoice
            {
                PlayerId = "p1", Kind = "select", Visibility = "chooserOnly",
                Options = [], Candidates = [new(CandidateIds.Card(first.InstanceId)), new(tool), new(CandidateIds.Card(second.InstanceId))],
            };
            var keys = w.Engine.ViewFor("p1").PendingChoice!.CardKeys!;
            Check.Seq(new[] { first.InstanceId, second.InstanceId, tool }.OrderBy(id => id, StringComparer.Ordinal), keys.Keys);
            Check.Eq("t:Tool", keys[tool]);
            Check.True(w.Engine.ViewFor("p2").PendingChoice!.CardKeys == null);
        });

        yield return ("leak: PerformAction answers with the submitter's own view and events, never the whole table", () =>
        {
            var w = new World(); w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active"); w.Put("p2", "Fire", "hand");
            var t = w.Engine.Act(new EndTurnAction("p1"));
            Check.Eq("p1", t.ResultingState.ViewerId);
            Check.Eq(0, t.ResultingState.Player("p2").Hand.Count, "the opponent's hand is not in the submitter's view");
            Check.Eq(0, t.ResultingState.Player("p2").Deck.Count);
            var draw = t.Events.Single(e => e.Type == nameof(CardDrawn) && (string)e.Payload["playerId"]! == "p2");
            Check.False(draw.Payload.ContainsKey("instanceId"), "which card the opponent drew is not in the submitter's events");
        });

        yield return ("leak: StartGame hands back nothing to forward", () =>
        {
            var method = typeof(RulesEngine).GetMethod(nameof(RulesEngine.StartGame))!;
            Check.True(method.ReturnType == typeof(void), "StartGame's default result must not be a whole-table view");
        });

        // ------------------------------------------------------------------ the load-time pause check
        yield return ("pause check: CopyAttack inside a coin flip is refused (it asks which attack)", () =>
            Refuses("""{ "type": "FlipCoins", "coins": 1, "onHeads": [ { "type": "CopyAttack" } ] }""", "can ask a player"));

        yield return ("pause check: a destination written as a keyword that chooses is seen as a choice", () =>
        {
            Refuses("""{ "type": "FlipCoins", "coins": 1, "onHeads": [ { "type": "MoveEnergy", "source": "activeSelf", "destination": "chooseOwn", "energyType": "fire", "amount": "all" } ] }""", "can ask a player");
            LoadCard("""{ "type": "FlipCoins", "coins": 1, "onHeads": [ { "type": "MoveEnergy", "source": "activeSelf", "destination": "activeSelf", "energyType": "fire", "amount": "all" } ] }""");
        });

        yield return ("pause check: MoveDamage whose destination is a keyword choice is refused at load, and throws rather than doing nothing if it gets to run", () =>
        {
            Refuses("""{ "type": "MoveDamage", "target": "chooseOwn", "destination": "chooseOwn" }""", "destination");
            var w = new World(); var a = w.Put("p1", "Fire", "active"); var b = w.Put("p1", "Fire", "bench"); w.Put("p1", "Fire", "bench"); w.Put("p2", "Fire", "active");
            a.Damage = 10;
            var fx = new EffectData { Type = "MoveDamage", Target = "chooseOwn", Destination = "chooseOwn" };
            var ctx = w.Ctx("p1", b.InstanceId, ChoiceData.Empty);
            var (paused, _) = w.Run(ctx, fx);
            Check.True(paused.IsPaused, "the first decision is a pause as usual");
            var pending = paused.PendingChoice!;
            Check.Throws<NotSupportedException>(() => w.Answer(ctx, pending, ChoiceResponse.ForSelected(pending.ContextId, new[] { new Candidate(CandidateIds.Pokemon(a.InstanceId)) }), new[] { fx }));
        });

        yield return ("pause check: a FlipCoins' phase counts what is in perHeads too", () =>
        {
            var w = new World();
            var voids = new EffectData { Type = "DamagePrevention", Direction = Direction.Outgoing, Target = "self" };
            var flip = new EffectData { Type = "FlipCoins", Coins = NumberOrKeyword.OfNumber(2), PerHeads = new() { voids } };
            Check.Eq(AttackPhase.PreDamage, w.Db.Registries.Effects.PhaseOf(flip));
        });

        // ------------------------------------------------------------------ still open from last time
        yield return ("AttachEnergy: an answer that is not an Energy type is never attached", () =>
        {
            var w = new World(); var a = w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            var any = new EffectData { Type = "AttachEnergy", Target = "self", EnergyType = EnergyKeyword.Any, Source = "energyZone" };
            w.Run(w.Ctx("p1", a.InstanceId, new ChoiceData { EnergyType = "banana" }), any);
            Check.Eq(0, a.AttachedEnergy.Count);
            w.Run(w.Ctx("p1", a.InstanceId, new ChoiceData { EnergyType = "water" }), any);
            Check.Eq("water", a.AttachedEnergy.Single());
        });

        yield return ("DamageModifier: an omitted `binding` is 'instance', as it is for a passive and for CostModifier", () =>
        {
            var w = new World(); var a = w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            w.Run(w.Ctx("p1", a.InstanceId), new EffectData { Type = "DamageModifier", Target = "self", Amount = NumberOrKeyword.OfNumber(20), Duration = Duration.ThisTurn });
            Check.Eq(1, a.OutgoingDamageModifiers.Count); Check.Eq(0, w.P1.TeamOutgoingDamageModifiers.Count);
        });

        yield return ("registries: Register refuses a name that is taken (a built-in included); Replace is the explicit way", () =>
        {
            var db = new CardDatabase();
            var impostor = new EffectPrimitive { Type = "Damage", Execute = (_, _) => EffectResult.None };
            var ex = Check.Throws<InvalidOperationException>(() => db.Registries.Effects.Register(impostor));
            Check.True(ex.Message.Contains("Replace"), ex.Message);
            Check.Throws<InvalidOperationException>(() => db.Registries.Denials.Register(new DenialKind("attack", DenialSubject.Pokemon)));
            Check.Throws<InvalidOperationException>(() => db.Registries.Measures.Register("energyAttached", (_, _) => 0));
            Check.Throws<InvalidOperationException>(() => db.Registries.Predicates.Register(new PredicateCheck { Name = "type", Evaluate = (_, _, _) => true }));
            db.Registries.Effects.Replace(impostor);
            Check.True(ReferenceEquals(impostor, db.Registries.Effects.Get("Damage")));
            Check.False(ReferenceEquals(impostor, new CardDatabase().Registries.Effects.Get("Damage")), "another database still has the real one");
            Check.Throws<InvalidOperationException>(() => db.Registries.Effects.Replace(new EffectPrimitive { Type = "NoSuchThing", Execute = (_, _) => EffectResult.None }));
        });

        yield return ("save: the executable data in tags is re-validated (unknown denial kind, unknown reaction primitive, unknown predicate)", () =>
        {
            var w = new World(); var a = w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            Check.Eq(0, SavedTagValidator.Validate(w.Db.Registries, w.S).Count);
            a.Denials.Add(new DenialTag { Kind = "teleport", Lifetime = new ModifierTag { Amount = 0, Permanent = true } });
            a.Reactions.Add(new ReactionTag
            {
                Lifetime = new ModifierTag { Amount = 0, Permanent = true },
                Effect = new EffectData { Type = "Reaction", On = ReactionTrigger.Damaged, Duration = Duration.Permanent, Then = new() { new EffectData { Type = "Detonate" } } },
            });
            a.OutgoingDamageModifiers.Add(new ModifierTag { Amount = 10, Permanent = true, AppliesWhen = new() { new EffectCondition { Check = "isSpooky", Subject = "self" } } });
            var problems = SavedTagValidator.Validate(w.Db.Registries, w.S);
            Check.True(problems.Any(p => p.Contains("teleport")), string.Join("\n", problems));
            Check.True(problems.Any(p => p.Contains("Detonate")), string.Join("\n", problems));
            Check.True(problems.Any(p => p.Contains("isSpooky")), string.Join("\n", problems));

            // ...and Load refuses such a save, leaving the engine's own game alone.
            var save = w.Engine.Save();
            var into = new World(); into.Put("p1", "Fire", "active");
            string before = into.Engine.Save();
            Check.Throws<InvalidDataException>(() => into.Engine.Load(save));
            Check.Eq(before, into.Engine.Save());
        });

        yield return ("Tools: every Tool on a Pokemon can be targeted, and discarding one leaves the other", () =>
        {
            var w = new World(); var host = w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            var t1 = host.AttachTool("Water"); var t2 = host.AttachTool("Grass");
            var query = new TargetQuery { Entity = "tool", Zone = new ZoneSpec(new[] { Zones.Attached }), Owner = "self" };
            var found = TargetSelector.Evaluate(query, w.Env("p1", host.InstanceId)).Candidates;
            Check.Eq(2, found.Count); Check.Eq(2, found.Select(c => c.Id).Distinct().Count());
            var second = found.Single(c => c.Id.EndsWith(t2.InstanceId));
            var spec = new QueryTarget(query, new SelectionSpec { Cardinality = new ExactlyCardinality(1), SelectionMode = SelectionModes.Choose, Chooser = SelectionModes.Controller });
            w.Run(w.Ctx("p1", host.InstanceId, new ChoiceData { Selected = new[] { second } }), new EffectData { Type = "Discard", Target = new EffectTarget { Spec = spec } });
            Check.Eq(t1.InstanceId, host.AttachedTools.Single().InstanceId);
            Check.True(w.P1.Discard.Any(c => c.InstanceId == t2.InstanceId));
            Check.True(CandidateIds.TryToolCard(CandidateIds.Tool("h", "t"), out var h, out var t) && h == "h" && t == "t");
            Check.True(CandidateIds.TryToolCard("tool:h", out h, out t) && h == "h" && t == null, "the older host-only id is still read");
        });

        yield return ("no game yet: ViewFor, GenerateLegalActions, Save and PerformAction say so instead of throwing NullReferenceException", () =>
        {
            var engine = new RulesEngine(World.LoadRuleset(), new CardDatabase(), new EventBus(), new ScriptedRng());
            Check.False(engine.HasGame);
            Check.Throws<InvalidOperationException>(() => engine.ViewFor("p1"));
            Check.Throws<InvalidOperationException>(() => engine.GenerateLegalActions("p1"));
            Check.Throws<InvalidOperationException>(() => engine.Save());
            Check.Throws<InvalidOperationException>(() => engine.PerformAction(new EndTurnAction("p1")));
            Check.Throws<InvalidOperationException>(() => engine.WouldAdmit(new EndTurnAction("p1"), out _));
        });

        // ------------------------------------------------------------------ smaller issues
        yield return ("reactions: reactions that keep triggering reactions stop at a depth limit instead of overflowing the stack", () =>
        {
            var w = new World(db => db.Registries.Effects.Register(new EffectPrimitive
            {
                Type = "Echo", Execute = (ctx, _) => { Reactions.Fire(ctx, ctx.TriggerEvent!); return EffectResult.None; },
            }));
            var a = w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            a.Reactions.Add(new ReactionTag
            {
                Lifetime = new ModifierTag { Amount = 0, Permanent = true },
                Effect = new EffectData { Type = "Reaction", On = ReactionTrigger.StartOfTurn, Duration = Duration.Permanent, Then = new() { new EffectData { Type = "Echo" } } },
            });
            var ex = Check.Throws<InvalidOperationException>(() => Reactions.Fire(w.Ctx("p1", a.InstanceId), new ReactionEvent(ReactionEvents.StartOfTurn, a.InstanceId)));
            Check.True(ex.Message.Contains("nested"), ex.Message);
            // the depth is back to zero: an ordinary reaction still works afterwards
            a.Reactions.Clear();
            Reactions.Fire(w.Ctx("p1", a.InstanceId), new ReactionEvent(ReactionEvents.StartOfTurn, a.InstanceId));
        });

        yield return ("a game that finished while an effect list ran does not deal the attack's damage afterwards", () =>
        {
            var w = new World(db => db.Add(Mon("Striker", "fire", 100, new() { new AttackDefinition { Id = "hit", Cost = new(), Damage = 30, Effects = new() } })));
            var a = w.Put("p1", "Striker", "active"); var d = w.Put("p2", "Fire", "active");
            w.S.Status = GameStatus.Finished;
            int from = w.Events.Count;
            var ctx = w.Ctx("p1", a.InstanceId) with { CurrentAttackId = "hit", CurrentAttackCost = new() };
            w.Engine.Parts.Runtime.RunFollowUp(new FollowUp(FollowUpKind.AttackDealDamage), ctx, new EffectListRef(EffectListKind.AttackBeforeDamage, a.DefinitionKey, "hit"));
            Check.Eq(0, d.Damage); Check.Eq(0, w.Events.GetLogSince(from).Count(e => e.Type == nameof(DamageApplied)));
        });

        yield return ("numbers: a fractional or enormous amount is refused (it used to be cut down, or wrap to a negative)", () =>
        {
            Refuses("""{ "type": "Damage", "amount": 20.7, "target": "activeOpponent" }""", "whole number");
            Refuses("""{ "type": "Damage", "amount": 1e12, "target": "activeOpponent" }""", "whole number");
            LoadCard("""{ "type": "Damage", "amount": 20.0, "target": "activeOpponent" }""");
            Check.Throws<ArgumentOutOfRangeException>(() => NumberOrKeyword.OfNumber(0.5));
            Check.Throws<ArgumentOutOfRangeException>(() => NumberOrKeyword.OfNumber(double.NaN));
            Check.Eq(30, NumberOrKeyword.OfNumber(30).AsInt());
        });
    }
}
