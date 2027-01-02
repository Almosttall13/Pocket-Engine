using System.Collections;
using System.Reflection;
using System.Text.Json.Serialization;
using PocketEngine.Actions;
using PocketEngine.Ai;
using PocketEngine.Continuations;
using PocketEngine.Effects;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;

namespace PocketEngine.Tests;

/// <summary>
/// The continuation round-trip matrix: EVERY kind of pending work survives being saved and loaded, in every position it can occupy (the frame waiting for an
/// answer, queued behind it), with every field filled in. The matrix is built from the code, not from a list someone has to remember: a new Continuation subtype, a
/// new EffectListKind or FollowUpKind, or a new field on a frame fails these tests until it has a sample, and a sample that leaves a field empty is itself rejected.
/// </summary>
public static class ContinuationMatrixTests
{
    private static readonly Lazy<CardDatabase> RealDb = new(() => StandingAbilityCardTests.AddTo(TestData.LoadAll())); // with an Ability that ends in a Choose (Unown)
    private static readonly Lazy<List<DeckList>> Decks = new(() =>
        Directory.GetFiles(Path.Combine(World.RepoRoot(), "data", "decks"), "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(DeckList.LoadFromFile).ToList());

    /// <summary>Frame types covered by a directed resume scenario (see the "Directed" tests) rather than by random play.</summary>
    private static readonly HashSet<string> DirectedFrameTypes = new() { nameof(KnockoutFrame), nameof(PromotionRequestFrame), nameof(TurnEndFrame), nameof(StartTurnFrame), nameof(TriggerOfferFrame), nameof(SecondAttackFrame) };

    // ---------------------------------------------------------------- what exists
    private static List<Type> FrameTypes() => typeof(Continuation).Assembly.GetTypes().Where(t => t.IsClass && !t.IsAbstract && typeof(Continuation).IsAssignableFrom(t)).OrderBy(t => t.Name).ToList();

    // ---------------------------------------------------------------- samples drawn from real data
    private sealed record Ctx(CardDatabase Db, string Player, string OtherPlayer, string MonId, string OtherMonId, string TrainerKey, string AbilityOwnerKey, string AbilityId, string AttackOwnerKey, string AttackId, string StadiumKey, string StadiumAbilityId);

    private static Ctx RealCtx(GameState s, CardDatabase db)
    {
        var trainer = db.All().First(d => d.Trainer is { Kind: TrainerKind.Item or TrainerKind.Supporter } && d.Trainer.Effects.Count > 0);
        var withAbility = db.All().First(d => d.Pokemon?.Abilities.Any(a => a.Effects.Count > 0) == true);
        var withAttack = db.All().First(d => d.Pokemon?.Attacks.Any(a => a.Effects.Count > 0) == true);
        var stadium = db.All().First(d => d.Trainer?.Ability != null);
        var p = s.Players.Keys.First();
        return new Ctx(db, p, s.OpponentOf(p).PlayerId, s.Player(p).Active!.InstanceId, s.OpponentOf(p).Active!.InstanceId, trainer.Key, withAbility.Key, withAbility.Pokemon!.Abilities.First(a => a.Effects.Count > 0).Id,
            withAttack.Key, withAttack.Pokemon!.Attacks.First(a => a.Effects.Count > 0).Id, stadium.Key, stadium.Trainer!.Ability!.Id);
    }

    /// <summary>A resolution context with EVERY field set to something non-default.</summary>
    private static ResolutionSnapshot FullContext(Ctx c) => new()
    {
        ActingPlayerId = c.Player, SourceInstanceId = c.MonId, DeclaredOrigin = EffectOrigin.Ability,
        Choice = new ChoiceData
        {
            ContextId = "choice-3", TargetInstanceId = c.MonId, EnergyType = "fire", InstanceIds = new[] { c.MonId, c.MonId + "x" },
            Selected = new[] { new Candidate(c.MonId, 2) }, Allocations = new[] { new Candidate(c.MonId, 3) },
        },
        ChoiceConsumed = true, CurrentAttackCost = new() { "fire", "colorless" }, CurrentAttackId = c.AttackId, CurrentAttackCardKey = c.AttackOwnerKey,
        AttackWeakness = new WeaknessBonus { TargetInstanceId = c.MonId, Amount = 20, Consumed = true }, OutgoingDamageVoided = true,
        Results = new()
        {
            ["picked"] = new ResolvedResult { Targets = new SelectedTargets(new[] { new Candidate(c.MonId, 2) }), Origin = ResultOrigin.AnyBoardPokemon(c.Player), Count = 4 },
            ["flips"] = new ResolvedResult { Targets = new SelectedTargets(new[] { new Candidate(c.OtherMonId) }), Origin = ResultOrigin.AnyBoardPokemon(c.OtherPlayer), Count = 3 },
        },
        Outcome = new AttackOutcome
        {
            PinnedDefenderId = c.OtherMonId, PinnedDefenderOwnerId = c.OtherPlayer, DamageDealtYet = true, DamageDealt = 30, DefenderInstanceId = c.OtherMonId, DefenderKnockedOut = true, ChosenOption = 1, TrainerToHand = true, RepeatDamage = 40,
        },
    };

    private static int _inFlight; // a Trainer card being played exists once: each sample frame gets its own card id
    private static string NextInFlight() => "ci-t" + (9000 + ++_inFlight);

    private static FollowUp FollowUpOf(FollowUpKind kind, Ctx c) => kind switch
    {
        FollowUpKind.None => FollowUp.None,
        FollowUpKind.DiscardTrainerCard => new FollowUp(kind, NextInFlight(), c.TrainerKey),
        FollowUpKind.MarkAbilityUsed => new FollowUp(kind, c.MonId, null, c.AbilityId),
        FollowUpKind.MarkStadiumUsed => new FollowUp(kind, c.MonId),
        FollowUpKind.AttackDealDamage => new FollowUp(kind),
        FollowUpKind.AttackEndTurn => new FollowUp(kind),
        _ => throw new InvalidOperationException($"New FollowUpKind {kind}: give it a sample in ContinuationMatrixTests.FollowUpOf"),
    };

    private static EffectListRef ListOf(EffectListKind kind, Ctx c) => kind switch
    {
        EffectListKind.Trainer => new EffectListRef(kind, c.TrainerKey),
        EffectListKind.ToolAttach => new EffectListRef(kind, c.TrainerKey),
        EffectListKind.Ability => new EffectListRef(kind, c.AbilityOwnerKey, c.AbilityId),
        EffectListKind.StadiumAbility => new EffectListRef(kind, c.StadiumKey, c.StadiumAbilityId),
        EffectListKind.AttackBeforeDamage or EffectListKind.AttackAfterDamage => new EffectListRef(kind, c.AttackOwnerKey, c.AttackId),
        EffectListKind.ReactionThen => ReactionSample(kind, c),
        EffectListKind.ChooseOption => ChooseSample(kind, c),
        EffectListKind.AttackChooseOption => AttackChooseSample(kind, c),
        EffectListKind.AbilityChooseOption => AbilityChooseSample(kind, c),
        _ => throw new InvalidOperationException($"New EffectListKind {kind}: give it a sample in ContinuationMatrixTests.ListOf"),
    };

    /// <summary>The `then` of the first standing Reaction written on a Tool in the database ("tool:&lt;index of the Reaction among the Tool's effects&gt;").</summary>
    private static EffectListRef ReactionSample(EffectListKind kind, Ctx c)
    {
        var tool = c.Db.All().First(d => d.Trainer != null && d.Trainer.Effects.Any(e => e.Type == "Reaction" && e.Then != null));
        int at = tool.Trainer!.Effects.ToList().FindIndex(e => e.Type == "Reaction" && e.Then != null);
        return new EffectListRef(kind, tool.Key, EffectListRef.ReactionId(null, at));
    }

    /// <summary>The last option of the first Supporter or Item in the database whose last effect is a Choose ("&lt;index of the Choose&gt;:&lt;option index&gt;").</summary>
    private static EffectListRef ChooseSample(EffectListKind kind, Ctx c)
    {
        var card = c.Db.All().First(d => d.Trainer is { Kind: TrainerKind.Item or TrainerKind.Supporter } t && t.Effects.Count > 0 && t.Effects[^1].Options != null);
        var at = card.Trainer!.Effects.Count - 1;
        return new EffectListRef(kind, card.Key, $"{at}:{card.Trainer.Effects[at].Options!.Count - 1}");
    }

    /// <summary>The last option of the first attack in the database whose last effect is a Choose (Dustox's Select Powder): "&lt;attack id&gt;:&lt;index of the Choose&gt;:&lt;option index&gt;".</summary>
    private static EffectListRef AttackChooseSample(EffectListKind kind, Ctx c)
    {
        var card = c.Db.All().First(d => d.InPlayPokemon != null && d.InPlayPokemon.Attacks.Any(a => a.Effects.Count > 0 && a.Effects[^1].Options != null));
        var attack = card.InPlayPokemon!.Attacks.First(a => a.Effects.Count > 0 && a.Effects[^1].Options != null);
        int at = attack.Effects.Count - 1;
        return new EffectListRef(kind, card.Key, EffectListRef.MoveChooseOptionId(attack.Id, at, attack.Effects[at].Options!.Count - 1));
    }

    /// <summary>The last option of the first Ability whose last effect is a Choose (Unown's CHECK), written like an attack's.</summary>
    private static EffectListRef AbilityChooseSample(EffectListKind kind, Ctx c)
    {
        var (card, ability) = c.Db.All().Where(d => d.Pokemon != null).SelectMany(d => d.Pokemon!.Abilities.Select(a => (d, a))).First(x => x.a.Effects.Count > 0 && x.a.Effects[^1].Options != null);
        int at = ability.Effects.Count - 1;
        return new EffectListRef(kind, card.Key, EffectListRef.MoveChooseOptionId(ability.Id, at, ability.Effects[at].Options!.Count - 1));
    }

    private static EffectsFrame EffectsSample(EffectListKind list, FollowUpKind follow, Ctx c, int start = 0) => new(ListOf(list, c), start, FollowUpOf(follow, c), FullContext(c));

    private static SecondAttackFrame SecondAttack(Ctx c) => new(c.Player, c.MonId, c.AttackId, c.AttackOwnerKey, 40);

    /// <summary>One kitchen-sink sample per frame type, every field filled.</summary>
    private static Dictionary<Type, Continuation> Samples(Ctx c) => new()
    {
        // every field filled: a follow-up carrying all four of its ids too (no real one does), and a start past the first effect
        [typeof(EffectsFrame)] = EffectsSample(EffectListKind.Ability, FollowUpKind.MarkAbilityUsed, c, start: 1) with { FollowUp = new FollowUp(FollowUpKind.MarkAbilityUsed, c.MonId, c.TrainerKey, c.AbilityId) },
        [typeof(PromotionFrame)] = new PromotionFrame(c.Player, "choice-7", 3),
        [typeof(PromotionRequestFrame)] = new PromotionRequestFrame(c.OtherPlayer),
        [typeof(KnockoutFrame)] = new KnockoutFrame(c.OtherPlayer, c.OtherMonId, c.MonId, ReactionsAsked: true),
        [typeof(AttackOverFrame)] = new AttackOverFrame(c.Player, SecondAttack(c)),
        [typeof(SecondAttackFrame)] = SecondAttack(c),
        [typeof(TurnEndFrame)] = new TurnEndFrame(c.Player),
        [typeof(StartTurnFrame)] = new StartTurnFrame(c.OtherPlayer),
        [typeof(TriggerOfferFrame)] = new TriggerOfferFrame(c.Player, c.MonId, c.AbilityId),
    };

    /// <summary>The (list, follow-up) matrix.</summary>
    private static IEnumerable<EffectsFrame> EffectsMatrix(Ctx c) =>
        from list in Enum.GetValues<EffectListKind>() from follow in Enum.GetValues<FollowUpKind>() select EffectsSample(list, follow, c);

    // ---------------------------------------------------------------- deep comparison and completeness
    /// <summary>The first place two object graphs differ (public properties, lists, dictionaries), or null when they are equal.</summary>
    internal static string? FirstDifference(object? a, object? b, string path = "$")
    {
        if (a == null || b == null) return a == b ? null : $"{path}: {a ?? "null"} vs {b ?? "null"}";
        bool lists = a is IEnumerable && a is not string && b is IEnumerable && b is not string;
        if (!lists && a.GetType() != b.GetType()) return $"{path}: type {a.GetType().Name} vs {b.GetType().Name}";
        var t = a.GetType();
        if (t.IsPrimitive || t.IsEnum || a is string || a is decimal) return a.Equals(b) ? null : $"{path}: {a} vs {b}";
        if (a is System.Text.Json.JsonElement) return a.ToString() == b.ToString() ? null : $"{path}: {a} vs {b}";
        if (a is IDictionary da)
        {
            var db = (IDictionary)b;
            if (da.Count != db.Count) return $"{path}: {da.Count} entries vs {db.Count}";
            foreach (var key in da.Keys)
            {
                if (!db.Contains(key)) return $"{path}[{key}]: missing";
                var d = FirstDifference(da[key], db[key], $"{path}[{key}]"); if (d != null) return d;
            }
            return null;
        }
        if (a is IEnumerable ea and not IDictionary)
        {
            var la = ea.Cast<object?>().ToList(); var lb = ((IEnumerable)b).Cast<object?>().ToList();
            if (la.Count != lb.Count) return $"{path}: {la.Count} items vs {lb.Count}";
            for (int i = 0; i < la.Count; i++) { var d = FirstDifference(la[i], lb[i], $"{path}[{i}]"); if (d != null) return d; }
            return null;
        }
        foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetIndexParameters().Length == 0))
        {
            var d = FirstDifference(p.GetValue(a), p.GetValue(b), $"{path}.{p.Name}"); if (d != null) return d;
        }
        return null;
    }

    /// <summary>Paths of the public properties left null, empty or at their default value - a sample with any is not exercising that field.</summary>
    private static List<string> Unfilled(object? value, string path)
    {
        var gaps = new List<string>();
        if (value == null) { gaps.Add(path + " is null"); return gaps; }
        var t = value.GetType();
        if (t.IsEnum) return gaps;                                   // the first enum value is a legitimate value; the matrix covers every one
        if (t == typeof(bool)) { if (!(bool)value) gaps.Add(path + " is false"); return gaps; }
        if (t.IsPrimitive) { if (value.Equals(Activator.CreateInstance(t))) gaps.Add(path + " is 0"); return gaps; }
        if (value is string s) { if (s.Length == 0) gaps.Add(path + " is empty"); return gaps; }
        if (value is IDictionary d) { if (d.Count == 0) gaps.Add(path + " is empty"); foreach (DictionaryEntry e in d) gaps.AddRange(Unfilled(e.Value, $"{path}[{e.Key}]").Where(g => !g.EndsWith("is null") || true)); return gaps; }
        if (value is IEnumerable en) { var items = en.Cast<object?>().ToList(); if (items.Count == 0) gaps.Add(path + " is empty"); for (int i = 0; i < items.Count; i++) gaps.AddRange(Unfilled(items[i], $"{path}[{i}]")); return gaps; }
        foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetIndexParameters().Length == 0 && p.GetMethod != null))
        {
            if (p.DeclaringType == typeof(object) || p.Name is "IsEmpty" or "TotalMultiplicity" or "Ids" or "EqualityContract") continue; // derived, not stored
            if (p.GetCustomAttribute<JsonIgnoreAttribute>() != null) continue;
            gaps.AddRange(Unfilled(p.GetValue(value), $"{path}.{p.Name}"));
        }
        return gaps;
    }

    // ---------------------------------------------------------------- a game to put frames into
    private static (RulesEngine Engine, GameState State) Game(long seed = 7, IRandomProvider? rng = null)
    {
        var engine = new RulesEngine(World.LoadRuleset(), RealDb.Value, new EventBus(), rng ?? new Rng(seed)) { VerifyInvariants = true, AllowScenarios = true };
        var deck = Decks.Value[0];
        var state = engine.StartGameState("g", new() { new("A", deck.EnergyTypes, deck.Resolve(RealDb.Value)), new("B", deck.EnergyTypes, deck.Resolve(RealDb.Value)) }, seed, DeckRules.Scenario); // frames carry in-flight cards no real game would hold at this moment
        foreach (var id in new[] { "A", "B" }) engine.PerformAction(new HeuristicAgent(id, RealDb.Value, new Rng(seed), engine).DecideSetup(state));
        return (engine, state);
    }

    private static RulesEngine Fresh(long seed = 7) => new(World.LoadRuleset(), RealDb.Value, new EventBus(), new Rng(seed)) { VerifyInvariants = true, AllowScenarios = true };

    /// <summary>The state a pause leaves: a question for player A, the frame that receives its answer, and more frames queued behind it.</summary>
    private static void Pause(GameState s, Continuation awaiting, params Continuation[] queued)
    {
        var (contextId, asker) = awaiting is PromotionFrame p ? (p.ContextId, s.Players.ContainsKey(p.PlayerId) ? p.PlayerId : "A") : ("choice-1", "A"); // a promotion waits on the very question it asked
        s.PendingChoice = new PendingChoice { ContextId = contextId, PlayerId = asker, Kind = "instance", Options = new[] { s.Player(asker).Active!.InstanceId } };
        s.ChoiceSequence = Math.Max(s.ChoiceSequence, 1);
        s.Continuations.Awaiting = awaiting;
        s.Continuations.Frames.Clear(); s.Continuations.Frames.AddRange(queued);
    }

    public static IEnumerable<(string, Action)> All()
    {
        // ---------------------------------------------------------------- the matrix is complete
        yield return ("Matrix: every concrete Continuation type is registered for JSON, with its own discriminator", () =>
        {
            var registered = typeof(Continuation).GetCustomAttributes<JsonDerivedTypeAttribute>().ToList();
            Check.Seq(FrameTypes().Select(t => t.Name), registered.Select(r => r.DerivedType.Name).OrderBy(x => x), "a frame type is missing its [JsonDerivedType] (or one is registered that no longer exists)");
            Check.Eq(registered.Count, registered.Select(r => r.TypeDiscriminator).Distinct().Count());
        });

        yield return ("Matrix: an effect list says which attack or Ability it belongs to, whatever its id holds, and saves no more than its id", () =>
        {
            static (string?, string?) Of(EffectListKind kind, string? id) => new EffectListRef(kind, "X:1", id).Move();
            foreach (string id in new[] { "spark", "spark:2", "a:0:1" })
            {
                Check.Eq((id, null), Of(EffectListKind.AttackBeforeDamage, id)); Check.Eq((id, null), Of(EffectListKind.AttackAfterDamage, id));
                Check.Eq((id, null), Of(EffectListKind.AttackChooseOption, EffectListRef.MoveChooseOptionId(id, 3, 12)));
                Check.Eq((null, id), Of(EffectListKind.Ability, id)); Check.Eq((null, id), Of(EffectListKind.AbilityChooseOption, EffectListRef.MoveChooseOptionId(id, 3, 12)));
                Check.Eq((null, id), Of(EffectListKind.ReactionThen, EffectListRef.ReactionId(id, 4)));
            }
            Check.Eq((null, null), Of(EffectListKind.ReactionThen, EffectListRef.ReactionId(null, 4)), "a Tool's reaction is the card's own");
            Check.Eq((null, null), Of(EffectListKind.AttackChooseOption, "0:1"), "an id without the attack names none");
            Check.Eq((null, null), Of(EffectListKind.ChooseOption, "0:1")); Check.Eq((null, null), Of(EffectListKind.Trainer, null));
            Check.Seq(["Kind", "DefinitionKey", "Id"], System.Text.Json.JsonSerializer.SerializeToElement(new EffectListRef(EffectListKind.Ability, "X:1", "a")).EnumerateObject().Select(p => p.Name));
        });

        yield return ("Matrix: every frame type has a sample, and no sample is for a frame that does not exist", () =>
        {
            var (_, state) = Game();
            var samples = Samples(RealCtx(state, RealDb.Value));
            Check.Seq(FrameTypes().Select(t => t.Name), samples.Keys.Select(t => t.Name).OrderBy(x => x), "add a sample to ContinuationMatrixTests.Samples for the new frame type");
            foreach (var (type, frame) in samples) Check.Eq(type, frame.GetType());
        });

        yield return ("Matrix: every sample has every field filled in, so no field of a frame escapes the round trip", () =>
        {
            var (_, state) = Game();
            foreach (var (type, frame) in Samples(RealCtx(state, RealDb.Value)))
            {
                var gaps = Unfilled(frame, type.Name);
                Check.Eq(0, gaps.Count, "the sample leaves a field empty, so a bug in it would go unnoticed: " + string.Join(", ", gaps));
            }
        });

        yield return ("Matrix: the (effect list kind x follow-up kind) matrix covers every enum value", () =>
        {
            var (_, state) = Game();
            var all = EffectsMatrix(RealCtx(state, RealDb.Value)).ToList();
            Check.Eq(Enum.GetValues<EffectListKind>().Length * Enum.GetValues<FollowUpKind>().Length, all.Count);
            Check.Eq(all.Count, all.Select(f => (f.List.Kind, f.FollowUp.Kind)).Distinct().Count());
        });

        // ---------------------------------------------------------------- JSON round trip
        yield return ("Matrix: each frame type round-trips through ContinuationJson - as the awaiting frame and queued, alone and together", () =>
        {
            var (_, state) = Game();
            var c = RealCtx(state, RealDb.Value);
            foreach (var (type, frame) in Samples(c))
            {
                var stack = new ContinuationStack { Awaiting = frame, Frames = { frame, frame }, Deferred = { frame } };
                var json = ContinuationJson.Serialize(stack);
                var back = ContinuationJson.Deserialize(json);
                Check.Eq(null, FirstDifference(stack, back), $"{type.Name} did not survive");
                Check.Eq(json, ContinuationJson.Serialize(back), $"{type.Name}: writing it again gives different JSON");
                Check.True(json.Contains("\"frame\":"), "frames are discriminated");
            }
            var together = new ContinuationStack { Awaiting = Samples(c).Values.First(), Frames = Samples(c).Values.ToList() };
            Check.Eq(null, FirstDifference(together, ContinuationJson.Deserialize(ContinuationJson.Serialize(together))));
        });

        yield return ("Matrix: every (effect list x follow-up) frame round-trips, and its list still resolves to the same effects from the card database afterwards", () =>
        {
            var (_, state) = Game();
            var c = RealCtx(state, RealDb.Value);
            int n = 0;
            foreach (var frame in EffectsMatrix(c))
            {
                var stack = new ContinuationStack { Awaiting = frame };
                var back = (EffectsFrame)ContinuationJson.Deserialize(ContinuationJson.Serialize(stack)).Awaiting!;
                Check.Eq(null, FirstDifference(frame, back), $"{frame.List.Kind} / {frame.FollowUp.Kind}");
                Check.Eq(frame.List, back.List);
                Check.Seq(frame.List.Resolve(RealDb.Value).Select(e => e.Type), back.List.Resolve(RealDb.Value).Select(e => e.Type), "the list resolves to the same effects");
                n++;
            }
            Check.True(n >= 25, $"{n} combinations");
        });

        yield return ("Matrix: a sparse frame (nothing optional set, a count-only result) round-trips too - defaults are not lost or invented", () =>
        {
            var (_, state) = Game();
            var c = RealCtx(state, RealDb.Value);
            var sparse = new EffectsFrame(ListOf(EffectListKind.Trainer, c), 0, FollowUp.None, new ResolutionSnapshot
            {
                ActingPlayerId = c.Player, Results = new() { ["flips"] = new ResolvedResult { Count = 2 }, ["nothing"] = new ResolvedResult() },
            });
            var stack = new ContinuationStack { Awaiting = sparse, Frames = { sparse } };
            var back = ContinuationJson.Deserialize(ContinuationJson.Serialize(stack));
            Check.Eq(null, FirstDifference(stack, back));
            Check.True(((EffectsFrame)back.Awaiting!).Context.Choice != null && ((EffectsFrame)back.Awaiting!).Context.Outcome != null, "defaults come back as defaults, not nulls");
        });

        yield return ("Matrix: an unknown frame discriminator is a load failure, not a silent drop", () =>
        {
            Check.Throws<System.Text.Json.JsonException>(() => ContinuationJson.Deserialize("{\"Awaiting\":{\"frame\":\"teleport\"},\"Frames\":[],\"Deferred\":[]}"));
        });

        // ---------------------------------------------------------------- save / load of a whole game
        foreach (var name in new[] { nameof(EffectsFrame), nameof(PromotionFrame), nameof(PromotionRequestFrame), nameof(KnockoutFrame), nameof(TurnEndFrame), nameof(StartTurnFrame), nameof(TriggerOfferFrame) })
        {
            yield return ($"Matrix: a game paused on a {name} saves and loads, as the frame waiting for the answer and queued behind it", () =>
            {
                var (engine, state) = Game();
                var type = FrameTypes().Single(t => t.Name == name);
                var c = RealCtx(state, RealDb.Value);
                var sample = Samples(c)[type];
                Pause(state, sample, sample, Samples(c).Values.First(), sample);
                var save = engine.Save();

                var other = Fresh(); other.Load(save);
                Check.Eq(save, other.Save(), "saving what was loaded gives the same save");
                Check.Eq(null, FirstDifference(state.Continuations, other.State.Continuations), "frames after load");
                Check.Eq(null, FirstDifference(state.PendingChoice, other.State.PendingChoice));
            });
        }

        yield return ("Matrix: every frame type together in one paused game survives the save, in order", () =>
        {
            var (engine, state) = Game();
            var c = RealCtx(state, RealDb.Value);
            var queued = Samples(c).Values.Concat(EffectsMatrix(c)).ToArray();
            Pause(state, queued[0], queued);
            engine.RebaselineInvariants(); // the frames carry in-flight cards: declare the table as built
            var other = Fresh(); other.Load(engine.Save());
            Check.Eq(null, FirstDifference(state.Continuations, other.State.Continuations));
            Check.Seq(state.Continuations.Frames.Select(f => f.GetType()), other.State.Continuations.Frames.Select(f => f.GetType()));
        });

        yield return ("Matrix: the loader refuses a frame naming a player, card or effect list that does not exist (rather than failing when it runs)", () =>
        {
            var (engine, state) = Game();
            var c = RealCtx(state, RealDb.Value);
            string Saved(Continuation awaiting, params Continuation[] queued) { Pause(state, awaiting, queued); engine.RebaselineInvariants(); var s = engine.Save(); state.Continuations.Clear(); state.PendingChoice = null; return s; }
            var cases = new (string Name, string Save, string Expect)[]
            {
                ("a promotion for nobody", Saved(new PromotionFrame("Z", "choice-1", 1)), "'Z'"),
                ("a knockout of a card that is not there", Saved(new PromotionRequestFrame("A"), new KnockoutFrame("A", "ci-nope")), "ci-nope"),
                ("a turn end for nobody", Saved(new PromotionRequestFrame("A"), new TurnEndFrame("Z")), "'Z'"),
                ("a start of turn for nobody", Saved(new PromotionRequestFrame("A"), new StartTurnFrame("Z")), "'Z'"),
                ("effects of a card that is not in the database", Saved(new EffectsFrame(new EffectListRef(EffectListKind.Trainer, "x:Nope"), 0, FollowUp.None, FullContext(c))), "x:Nope"),
                ("an ability that card does not have", Saved(new EffectsFrame(new EffectListRef(EffectListKind.Ability, c.AbilityOwnerKey, "no-such"), 0, FollowUp.None, FullContext(c))), "no-such"),
                ("an attack that card does not have", Saved(new EffectsFrame(new EffectListRef(EffectListKind.AttackAfterDamage, c.AttackOwnerKey, "no-such"), 0, FollowUp.None, FullContext(c))), "no-such"),
                ("a start index past the end of the list", Saved(new EffectsFrame(ListOf(EffectListKind.Trainer, c), 99, FollowUp.None, FullContext(c))), "start"),
                ("effects acting for nobody", Saved(new EffectsFrame(ListOf(EffectListKind.Trainer, c), 0, FollowUp.None, FullContext(c) with { ActingPlayerId = "Z" })), "'Z'"),
            };
            foreach (var (name, save, expect) in cases)
            {
                var ex = Check.Throws<InvariantViolation>(() => Fresh().Load(save));
                Check.True(ex.Problems.Any(p => p.Contains(expect)), $"{name}: expected a problem mentioning {expect}, got: {string.Join(" | ", ex.Problems)}");
            }
        });

        // ---------------------------------------------------------------- frames in real games run correctly after a load
        yield return ("Matrix: in real games every frame type is pending at some save point, and each such game resumes into exactly the game that was never interrupted", () =>
        {
            // Real games (all decks against each other) are played with a save before every step; the first save found for each (frame type, waiting|queued)
            // is kept and later resumed in a brand-new engine, which must play the identical rest of the game.
            var wanted = new Dictionary<string, (string Save, int Events, List<string> Tail)>();
            var seen = new HashSet<string>();
            for (int seed = 1; seed <= 40; seed++)
            {
                var (a, b) = (Decks.Value[seed % Decks.Value.Count], Decks.Value[(seed * 5 + 1) % Decks.Value.Count]);
                var rng = new Rng(seed); var events = new EventBus();
                var engine = new RulesEngine(World.LoadRuleset(), RealDb.Value, events, rng) { VerifyInvariants = true, AllowScenarios = true };
                var state = engine.StartGameState("g", new() { new("A", a.EnergyTypes, a.Resolve(RealDb.Value)), new("B", b.EnergyTypes, b.Resolve(RealDb.Value)) }, seed);
                // The agents share the engine's generator ON PURPOSE: a save holds its position, so a resumed game only matches if the agents' dice are that stream.
                var driver = new GameDriver(engine, RealDb.Value, rng, new[] { "A", "B" });
                driver.Setup();

                var found = new List<(string Key, string Save, int Events)>();
                driver.Run(500, (_, _) =>
                {
                    var stack = state.Continuations;
                    var kinds = new List<string>();
                    if (stack.Awaiting != null) kinds.Add("waiting:" + stack.Awaiting.GetType().Name + (stack.Awaiting is EffectsFrame ef ? "/" + ef.List.Kind + "/" + ef.FollowUp.Kind : ""));
                    kinds.AddRange(stack.Frames.Select(f => "queued:" + f.GetType().Name + (f is EffectsFrame q ? "/" + q.List.Kind + "/" + q.FollowUp.Kind : "")));
                    foreach (var k in kinds.Distinct())
                    {
                        seen.Add(k);
                        if (!wanted.ContainsKey(k) && !found.Any(f => f.Key == k)) found.Add((k, engine.Save(), events.Count));
                    }
                });
                var all = events.GetLog().Select(e => e.Type + System.Text.Json.JsonSerializer.Serialize(e.Payload)).ToList();
                foreach (var f in found) wanted[f.Key] = (f.Save, f.Events, all.Skip(f.Events).ToList());
            }

            var frameTypes = FrameTypes().Select(t => t.Name).ToList();
            // Frames random play cannot reach in practice (they need a knockout while another choice is pending, or a Checkup knockout with a choice of
            // replacement) have a directed scenario below, which asserts the frame really is pending in the game it saves.
            var missing = frameTypes.Where(t => !seen.Any(k => k.Split(':')[1].Split('/')[0] == t) && !DirectedFrameTypes.Contains(t)).ToList();
            Check.Eq(0, missing.Count, $"neither random play nor a directed scenario has these pending (add a directed test): {string.Join(", ", missing)}. Seen: {string.Join(", ", seen.OrderBy(x => x))}");

            foreach (var (key, entry) in wanted)
            {
                var rng = new Rng(0); var events = new EventBus();
                var engine = new RulesEngine(World.LoadRuleset(), RealDb.Value, events, rng) { VerifyInvariants = true, AllowScenarios = true };
                engine.Load(entry.Save);
                new GameDriver(engine, RealDb.Value, rng, new[] { "A", "B" }).Run(500);
                var resumed = events.GetLog().Select(e => e.Type + System.Text.Json.JsonSerializer.Serialize(e.Payload)).ToList();
                Check.Seq(entry.Tail, resumed, $"resuming from a save with {key} pending diverged from the uninterrupted game");
            }
            Check.True(wanted.Count >= 4, $"only {wanted.Count} distinct pending-frame situations were exercised: {string.Join(", ", wanted.Keys)}");
        });

        // ---------------------------------------------------------------- directed: frames random play cannot reach
        yield return ("Directed: a StartTurnFrame queued behind a Checkup knockout's promotion survives the save and the next turn starts after the answer", () =>
        {
            var w = new World();
            w.Put("p1", "Fire", "active");
            var doomed = w.Put("p2", "Fire", "active"); doomed.Damage = 90; doomed.StatusConditions.Add(StatusCondition.Poisoned);
            w.Put("p2", "Fire", "bench"); w.Put("p2", "Water", "bench");
            w.Engine.PerformAction(new EndTurnAction("p1"));
            ResumeEquivalence(w, typeof(StartTurnFrame), s => { Check.Eq("p2", s.ActivePlayerId); Check.Eq(4, s.TurnNumber); });
        });

        yield return ("Directed: a TriggerOfferFrame waiting on its yes/no question survives the save, and accepting runs the ability", () =>
        {
            var w = TriggeredAbilityTests.Table();
            w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
            TriggeredAbilityTests.Stock(w, 2);
            var pip = TriggeredAbilityTests.InHand(w, "Pip");
            w.Engine.PerformAction(new PlayBasicPokemonAction("p1", pip.InstanceId));
            int handBefore = w.P1.Hand.Count;
            ResumeEquivalence(w, typeof(TriggerOfferFrame), s => { Check.True(s.PendingChoice == null, "answered"); Check.Eq(handBefore + 1, s.Player("p1").Hand.Count); });
        });

        yield return ("Directed: a TurnEndFrame queued behind a promotion survives the save, and the turn ends after the answer", () =>
        {
            var w = NukeWorld();
            w.Engine.PerformAction(new PlayTrainerAction("p1", w.P1.Hand.Single().InstanceId));
            w.S.Continuations.Frames.Insert(0, new TurnEndFrame("p1")); // runs last: after the promotion, and after anything else the Trainer left behind
            ResumeEquivalence(w, typeof(TurnEndFrame), s => { Check.Eq("p2", s.ActivePlayerId); Check.Eq(4, s.TurnNumber); });
        });

        yield return ("Directed: a PromotionRequestFrame queued behind another promotion survives the save and raises its own question after the first answer", () =>
        {
            var w = NukeWorld();
            w.Put("p1", "Fire", "bench"); w.Put("p1", "Water", "bench");
            w.Engine.PerformAction(new PlayTrainerAction("p1", w.P1.Hand.Single().InstanceId));
            w.P1.Discard.Add(w.P1.Active!); w.P1.Active = null; // p1's own Active was Knocked Out as well (say, by a Reaction): p1 has a promotion to make too, but must wait its turn
            w.S.Continuations.Frames.Add(new PromotionRequestFrame("p1"));
            var asked = ResumeEquivalence(w, typeof(PromotionRequestFrame), s => Check.True(s.Player("p1").Active != null, "p1 was promoted"));
            Check.Seq(new[] { "p2", "p1" }, asked, "the two promotions are asked one at a time, in order");
        });

        yield return ("Directed: a KnockoutFrame queued behind a promotion survives the save and knocks the Pokemon out after the answer", () =>
        {
            var w = NukeWorld();
            var frail = w.Put("p2", "Frail", "bench"); frail.Damage = 10;
            w.Engine.PerformAction(new PlayTrainerAction("p1", w.P1.Hand.Single().InstanceId));
            w.S.Continuations.Frames.Add(new KnockoutFrame("p2", frail.InstanceId));
            ResumeEquivalence(w, typeof(KnockoutFrame), s =>
            {
                var p2 = s.Player("p2");
                Check.True(p2.Bench.All(c => c.InstanceId != frail.InstanceId) && p2.Discard.Any(c => c.InstanceId == frail.InstanceId), "the queued knockout happened");
                Check.Eq(2, s.Player("p1").Points, "one point for the Trainer's knockout, one for the queued one");
            });
        });
    }

    /// <summary>p1 holds a Trainer that Knocks Out p2's Active; p2 has two Benched Pokemon to choose a replacement from. Playing it pauses on p2's promotion.</summary>
    private static World NukeWorld()
    {
        var w = new World(db => db.Add(World.TrainerCard("Nuke", World.E("Damage", target: "activeOpponent", amount: 999))));
        w.Put("p1", "Fire", "active"); w.Put("p2", "Fire", "active");
        w.Put("p2", "Fire", "bench"); w.Put("p2", "Water", "bench");
        w.Put("p1", "Nuke", "hand");
        return w;
    }

    /// <summary>
    /// Takes a game that is paused with `frame` queued, saves it, loads the save into a brand-new engine, and plays both on, answering every question with its first
    /// option. They must agree on every event and on the final saved state; `aftermath` checks the queued work really happened. Returns who was asked, in order.
    /// </summary>
    private static List<string> ResumeEquivalence(World w, Type frame, Action<GameState> aftermath)
    {
        Check.True(w.S.PendingChoice != null, "the scenario is paused on a question");
        Check.True(w.S.Continuations.Frames.Any(f => f.GetType() == frame) || w.S.Continuations.Awaiting?.GetType() == frame, $"a {frame.Name} is pending in the game being saved: " + string.Join(",", w.S.Continuations.Frames.Select(f => f.GetType().Name)));
        int logged = w.Events.Count;
        var save = w.Engine.Save();

        var events2 = new EventBus();
        var copy = new RulesEngine(World.LoadRuleset(), w.Db, events2, new ScriptedRng()) { VerifyInvariants = true, AllowScenarios = true };
        copy.Load(save);
        Check.Eq(save, copy.Save());

        List<string> Drive(RulesEngine e)
        {
            var asked = new List<string>();
            for (int i = 0; e.State.PendingChoice != null && i < 20; i++)
            {
                var q = e.State.PendingChoice; asked.Add(q.PlayerId);
                e.PerformAction(new SubmitChoiceAction(q.PlayerId, ChoiceResponse.ForInstance(e.State.PendingChoice!.ContextId, q.Options[0])));
            }
            return asked;
        }
        var askedOriginal = Drive(w.Engine); var askedCopy = Drive(copy);
        Check.Seq(askedOriginal, askedCopy, "the same questions are asked");
        Check.Seq(w.Events.GetLog().Skip(logged).Select(e => e.Type + System.Text.Json.JsonSerializer.Serialize(e.Payload)),
                  events2.GetLog().Select(e => e.Type + System.Text.Json.JsonSerializer.Serialize(e.Payload)), "the resumed game plays the same events");
        Check.Eq(w.Engine.Save(), copy.Save(), "and ends in the same saved state");
        aftermath(w.S);
        aftermath(copy.State);
        return askedOriginal;
    }
}
