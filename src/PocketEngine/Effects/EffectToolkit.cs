using PocketEngine.Events;
using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Model;
using PocketEngine.Targeting;
// Most files in Effects/ open with the same `using static` lines, so ResolveSpec, IntOf, RunEffects, EvaluateConditions and the rest are called without a class name. Where they come from:
//   EffectToolkit      the shared machinery: resolving a `target` (ResolveSpec, ResolveSingleTarget), amounts and counts (IntOf), Energy and coin helpers - this file
//   ConditionEvaluator evaluating an effect's `condition` array
//   EffectRunner       RunEffects: an effect list in order, stopping resumably at a pause
//   DamageEffects, EnergyEffects, CardEffects, StandingEffects, FlowEffects   the primitives themselves, grouped by what they act on (see each file's summary)
using static PocketEngine.Effects.EffectToolkit;
using static PocketEngine.Effects.ConditionEvaluator;
using static PocketEngine.Effects.EffectRunner;
using static PocketEngine.Effects.DamageEffects;
using static PocketEngine.Effects.EnergyEffects;
using static PocketEngine.Effects.CardEffects;
using static PocketEngine.Effects.StandingEffects;
using static PocketEngine.Effects.FlowEffects;

namespace PocketEngine.Effects;

/// <summary>The shared machinery every effect primitive is built from: resolving an effect's `target` into Pokemon (pausing for a choice when a real decision exists, recording the result under the effect's `id` so later effects can `ref` it), the effect-prevention guard (`Shield`), numbers that come from an earlier effect, and the two-choice guard. It is PUBLIC: a primitive registered from outside the engine gets the same pause, ref and prevention behaviour the effect contract (docs/effect-contract.md) promises the built-in ones - by calling these, not by re-implementing them.</summary>
public static class EffectToolkit
{
    /// <summary>The most coins one FlipCoins can flip, whatever `coins` says: a fixed count, a count read from an earlier result, or "untilTails" on a coin that (almost) never lands tails.</summary>
    public const int MaxCoinFlips = 99;

    /// <summary>Outcome of resolving a target down to at most one Pokemon: an instance, or a PendingChoice if resolution must pause here.</summary>
    public readonly struct TargetResolution
    {
        public PlayerState Owner { get; init; }
        public CardInstance? Instance { get; init; }
        public PendingChoice? PendingChoice { get; init; }
        /// <summary>True when a real decision existed for this target (answered or pending) - see the two-choice guard in EnergyDiscard.</summary>
        public bool NeededDecision { get; init; }
        /// <summary>True when a Pokemon WAS selected but EffectPrevention kept this effect from touching it (Instance is then null).</summary>
        public bool Prevented { get; init; }
        /// <summary>True when the engine drew random numbers to pick it (a `random` selection). A primitive that may still pause afterwards must refuse: the re-run would draw again.</summary>
        public bool UsedRandomness { get; init; }
        /// <summary>The TargetsSelected report, held back when the caller asked for it (see ResolveSpec's `deferAnnounce`); null if there is nothing to report or it was already made.</summary>
        public Action? Announce { get; init; }
        public bool IsPaused => PendingChoice != null;
        /// <summary>What a later stage of the same primitive needs to know about this one (see <see cref="SelectSecondStage"/>).</summary>
        public FirstStage Stage => new(NeededDecision, UsedRandomness, Announce);
    }

    /// <summary>How a primitive's FIRST selection stage (the Pokemon) went, for the guard on its second (the Energy on it).</summary>
    public readonly record struct FirstStage(bool NeededDecision, bool UsedRandomness, Action? Announce);

    /// <summary>Outcome of resolving any TargetSpec: the SelectedTargets, or a PendingChoice if resolution must pause here.</summary>
    public sealed class SpecResolution
    {
        public SelectedTargets Targets { get; init; } = SelectedTargets.Empty;
        public PendingChoice? Pending { get; init; }
        public bool NeededDecision { get; init; }
        public bool UsedRandomness { get; init; }
        public Action? Announce { get; init; }
        public bool IsPaused => Pending != null;
        public FirstStage Stage => new(NeededDecision, UsedRandomness, Announce);
    }

    /// <summary>Kept as a thin forwarder; the alias table now lives with the desugarer (TargetSpecs).</summary>
    public static string NormalizeTargetKeyword(string keyword) => TargetSpecs.NormalizeKeyword(keyword);

    public static SelectionEnv EnvOf(ResolutionContext ctx) => new()
    {
        State = ctx.State,
        CardDB = ctx.CardDB,
        ActingPlayerId = ctx.ActingPlayerId,
        SourceInstanceId = ctx.SourceInstanceId,
        Results = ctx.Results,
        Rng = ctx.Rng,
        AttackCost = ctx.CurrentAttackCost,
        ToolsPerPokemon = ctx.Engine.ToolsPerPokemon,
        Ctx = ctx,
        CountResolver = spec =>
        {
            int count = spec.Filter is { Count: > 0 } ? ResolveCount(ctx, new EffectPer { Subject = spec.Subject, Count = spec.Count, Filter = spec.Filter }) : CountOf(ctx, spec.Subject, spec.Count);
            return spec.Minus > 0 ? Math.Max(0, count - spec.Minus) : count;
        },
    };

    public static CardInstance? FindOnBoard(ResolutionContext ctx, string instanceId) =>
        ctx.State.Players.Values.Select(p => p.FindInstance(instanceId)).FirstOrDefault(i => i != null);

    public static List<CardInstance> PokemonOf(ResolutionContext ctx, SelectedTargets targets) =>
        targets.Ids.Select(id => CandidateIds.TryPokemon(id, out var raw) ? FindOnBoard(ctx, raw) : null)
                   .Where(i => i != null).Select(i => i!).ToList();

    /// <summary>
    /// The single place any effect primitive turns a QueryTarget + CandidateSet into a SelectionOutcome -
    /// wraps TargetSelector.Select (which stays a pure function, per targeting-schema §12) with the
    /// ContextId-free guard against choice-state leakage: `ctx.Choice` is only offered as a candidate
    /// answer the FIRST time some resolution in this chain actually needs one (SelectionKind.Supplied).
    /// Once that happens, `ctx.ChoiceConsumed` is marked and every later call on the SAME ctx (or any
    /// `with`-copy of it - a sibling effect later in the same RunEffectsResumable batch, or a nested
    /// RunEffects list such as FlipCoins' onHeads/onTails/perHeads) sees ChoiceData.Empty instead, so a
    /// second independent decision always raises its OWN PendingChoice rather than silently inheriting an
    /// answer meant for the first one. This needed no change to either loop that runs effect lists -
    /// the guard lives at the point of consumption instead of being threaded through every caller.
    /// </summary>
    public static SelectionOutcome SelectGuarded(QueryTarget spec, CandidateSet cands, SelectionEnv env, ResolutionContext ctx)
    {
        var supplied = ctx.ChoiceConsumed.Value ? ChoiceData.Empty : ctx.Choice;
        var outcome = TargetSelector.Select(spec, cands, env, supplied);
        if (outcome.Kind == SelectionKind.Supplied) ctx.ChoiceConsumed.Value = true;
        return outcome;
    }

    /// <summary>
    /// The single entry point for turning a TargetSpec into SelectedTargets (targeting-schema §1).
    /// Evaluates lazily - when this step is reached, never ahead of time (§11.2) - honours an
    /// already-supplied ctx.Choice (scripted callers and resumed-after-answer re-entries), auto-resolves
    /// whenever no real decision exists (§7.3), and otherwise returns a PendingChoice for the chooser.
    /// If `recordAs` (the effect's `id`) is given, the result is stored in ctx.Results at the moment it
    /// resolves, so later effects - and effects nested in this one, e.g. FlipCoins' onHeads - can
    /// reference it. ctx.Results is carried through pause/resume (ResolutionContext is copied with `with`,
    /// which shares the dictionary), so refs defined before a pause are usable after it.
    /// </summary>
    public static SpecResolution ResolveSpec(ResolutionContext ctx, TargetSpec spec, string? recordAs, bool deferAnnounce = false)
    {
        var env = EnvOf(ctx);
        SelectedTargets targets;
        ResultOrigin? origin = null;
        bool neededDecision = false, usedRandomness = false;
        Action? announce = null;

        switch (spec)
        {
            case SelfTarget:
            {
                var self = ctx.State.Player(ctx.ActingPlayerId).FindInstance(ctx.SourceInstanceId);
                targets = self == null ? SelectedTargets.Empty : new SelectedTargets(new[] { new Candidate(CandidateIds.Pokemon(self.InstanceId)) });
                origin = ResultOrigin.AnyBoardPokemon(ctx.ActingPlayerId);
                break;
            }
            case ResultReferenceTarget r:
            {
                // Results is the one store a ref reads from (ResolutionContext.Results); TargetSelector.ResolveReference
                // already applies revalidation (§9) - a ref that resolved to something and has since gone stale (left
                // the board, an energy count dropped) legitimately comes back empty rather than reappearing from a
                // second source.
                targets = TargetSelector.ResolveReference(r, env);
                origin = ctx.Results.TryGetValue(r.Ref, out var stored) ? stored.Origin : ResultOrigin.AnyBoardPokemon(ctx.ActingPlayerId);
                break;
            }
            case QueryTarget q:
            {
                var cands = ExcludeReplacementDefender(ctx, TargetSelector.Evaluate(q.Query, env));
                var outcome = SelectGuarded(q, cands, env, ctx);
                if (outcome.IsPending)
                    return new SpecResolution { Pending = ToPendingChoice(ctx, outcome.Request!), NeededDecision = true };
                targets = outcome.Targets!;
                neededDecision = outcome.NeededDecision;
                usedRandomness = outcome.Kind == SelectionKind.Random;
                origin = new ResultOrigin(q.Query.Entity, q.Query.Zone.Locations, q.Query.Owner, ctx.ActingPlayerId);
                if (deferAnnounce) announce = () => AnnounceSelection(ctx, q, outcome, cands.Size, recordAs);
                else AnnounceSelection(ctx, q, outcome, cands.Size, recordAs);
                break;
            }
            default:
                throw new InvalidOperationException($"Unknown TargetSpec {spec.GetType().Name}");
        }

        if (recordAs != null) ctx.Results[recordAs] = new ResolvedResult { Targets = targets, Origin = origin };
        return new SpecResolution { Targets = targets, NeededDecision = neededDecision, UsedRandomness = usedRandomness, Announce = announce };
    }

    /// <summary>
    /// "The Defending Pokemon" is the one that was Active when the attack was declared. If it has since been Knocked Out (or otherwise left the board) and a
    /// replacement now holds the Active Spot, the rest of the attack must not treat the replacement as its target: the replacement is dropped from the
    /// candidates, so an effect aimed at the Defending Pokemon simply has nothing to act on. A Defender that is still in play - even if an effect moved it to the
    /// Bench - leaves the candidates alone.
    /// </summary>
    public static CandidateSet ExcludeReplacementDefender(ResolutionContext ctx, CandidateSet candidates)
    {
        var pinned = ctx.Outcome.PinnedDefenderId;
        var ownerId = ctx.Outcome.PinnedDefenderOwnerId;
        // Only from the attacker's side: a passive ability reads this same context from its holder's side, where "the opponent" is the attacker.
        if (!ctx.IsAttack || pinned == null || ownerId == null || ownerId == ctx.ActingPlayerId || candidates.IsEmpty) return candidates;
        var opponent = ctx.State.Player(ownerId);
        if (opponent.OnBoard(pinned) != null) return candidates;
        var replacement = opponent.Active?.InstanceId;
        if (replacement == null) return candidates;
        var kept = candidates.Candidates.Where(c => !(CandidateIds.TryPokemon(c.Id, out var raw) && raw == replacement)).ToList();
        return kept.Count == candidates.Size ? candidates : new CandidateSet(kept);
    }

    /// <summary>
    /// Emits TargetsSelected (targeting-schema §14.4) for selections that involved a chooser or
    /// randomness, including auto-resolved ones, so logs can explain why something was hit.
    /// Structurally-fixed queries (activeOpponent, benchSelf, ...) stay silent: announcing them would
    /// add an event to nearly every attack and change every existing log for no explanatory value.
    /// </summary>
    public static void AnnounceSelection(ResolutionContext ctx, QueryTarget q, SelectionOutcome outcome, int candidateCount, string? effectId)
    {
        if (q.Selection.SelectionMode == null) return;
        string? chooserId = q.Selection.SelectionMode == SelectionModes.Choose
            ? (q.Selection.Chooser == SelectionModes.Opponent ? ctx.State.OpponentOf(ctx.ActingPlayerId).PlayerId : ctx.ActingPlayerId)
            : null;
        // Deck/hand contents are hidden information: viewers other than the chooser see counts only (see EventRedaction).
        bool hidden = TargetSelector.VisibilityOf(q.Query) == "chooserOnly";
        ctx.Events.Emit(new TargetsSelected(
            ContextId: outcome.Kind == SelectionKind.Supplied ? ctx.Choice.ContextId : null,
            EffectId: effectId,
            Mode: q.Selection.Cardinality switch
            {
                ExactlyCardinality => "exactly", PlayerChoiceCardinality => "playerChoice", DistributeCardinality => "distribute", _ => "all",
            },
            Resolution: outcome.Kind.ToString().ToLowerInvariant(), // auto | random | supplied
            Chooser: chooserId,
            CandidateCount: candidateCount,
            Selected: CandidatePayload.Of(outcome.Targets!.Targets),
            Audience: hidden ? SelectionAudience(ctx, q, chooserId) : null,
            Redact: hidden ? new List<string> { "selected", "candidateCount" } : null));
    }

    /// <summary>Who may see a hidden selection: the chooser (or whoever acted, for a random pick), and the owner of a HAND it was made from - they know their own hand already. A deck's owner does not know their deck.</summary>
    private static IReadOnlyList<string> SelectionAudience(ResolutionContext ctx, QueryTarget q, string? chooserId)
    {
        var audience = new List<string> { chooserId ?? ctx.ActingPlayerId };
        if (q.Query.Zone.Locations.Contains(Zones.Hand))
        {
            var owners = q.Query.Owner switch
            {
                "self" => new[] { ctx.ActingPlayerId },
                "opponent" => new[] { ctx.State.OpponentOf(ctx.ActingPlayerId).PlayerId },
                _ => new[] { ctx.ActingPlayerId, ctx.State.OpponentOf(ctx.ActingPlayerId).PlayerId },
            };
            foreach (var o in owners) if (!audience.Contains(o)) audience.Add(o);
        }
        return audience;
    }

    /// <summary>Turns a SelectionRequest into a PendingChoice, assigning the engine's deterministic contextId.</summary>
    public static PendingChoice ToPendingChoice(ResolutionContext ctx, SelectionRequest req)
    {
        var chooserId = req.Chooser == SelectionModes.Opponent ? ctx.State.OpponentOf(ctx.ActingPlayerId).PlayerId : ctx.ActingPlayerId;
        var candidates = req.Candidates.Candidates.ToList(); // a copy: the pending choice's snapshot must not alias live state
        return new PendingChoice
        {
            ContextId = ctx.Engine.NextChoiceContextId(),
            PlayerId = chooserId,
            Kind = req.Kind,
            Options = candidates.Select(c => CandidateIds.ToRaw(c.Id)).ToList(),
            MinCount = req.EffectiveMin,
            MaxCount = req.EffectiveMax,
            Prompt = req.Prompt ?? "",
            PromptMessage = req.PromptMessage,
            Candidates = candidates,
            Cardinality = req.Kind == "distribute" ? req.Distribute : new PlayerChoiceCardinality(req.EffectiveMin, req.EffectiveMax),
            Visibility = req.Visibility,
        };
    }

    /// <summary>PendingChoice for the legacy, non-pipeline kinds (Search, ArrangeDeckTop): same metadata, deck-derived so hidden from other viewers.</summary>
    public static PendingChoice LegacyDeckChoice(ResolutionContext ctx, string kind, IReadOnlyList<string> instanceIds, int min, int max, string prompt, ChoicePrompt? promptMessage = null) => new()
    {
        ContextId = ctx.Engine.NextChoiceContextId(),
        PlayerId = ctx.ActingPlayerId,
        Kind = kind,
        Options = instanceIds,
        MinCount = min,
        MaxCount = max,
        Prompt = prompt,
        PromptMessage = promptMessage,
        Candidates = instanceIds.Select(id => new Candidate(CandidateIds.Card(id))).ToList(),
        Visibility = "chooserOnly",
    };

    /// <summary>
    /// Resolves a target that may be a plain keyword or a {"ref": id, "of": "target"} reference into an
    /// earlier effect's result, down to at most ONE Pokemon (what most primitives act on). `defaultKeyword`
    /// is used when `target` is null (most effects default to "self"). For the "chooseOwn"/
    /// "chooseOpponent"(+Type) family this can PAUSE: 2+ genuine candidates and no supplied answer stops
    /// resolution with a PendingChoice; a single candidate auto-resolves and zero fizzles the effect.
    /// </summary>
    ///
    /// `guarded` (default true) is the effect contract's protection hook: a primitive that ACTS ON the Pokemon it resolves gets
    /// EffectPrevention for free - when an opponent's attack resolves a Pokemon that is shielded from effects, Instance comes back null
    /// (with Prevented set) and the primitive fizzles like any other empty target, without knowing why. Pass `guarded: false` only when the
    /// resolution is a READ (a condition's subject, a count) or when the primitive has its own, different protection - Damage: "damage is not
    /// an effect", it is stopped by DamagePrevention, applied in AttackDamage. The selection itself is still recorded under `recordAs`: the
    /// shielded Pokemon WAS chosen, the effect just doesn't land, so a later `{ref}` sees the same choice and is guarded independently.
    public static TargetResolution ResolveSingleTarget(ResolutionContext ctx, EffectTarget? target, string defaultKeyword = "self", string? recordAs = null, bool guarded = true, bool deferAnnounce = false)
    {
        var me = ctx.State.Player(ctx.ActingPlayerId);
        var resolution = ResolveSpec(ctx, EffectTargets.For(target, defaultKeyword), recordAs, deferAnnounce);
        if (resolution.Pending != null)
            return new TargetResolution { Owner = me, PendingChoice = resolution.Pending, NeededDecision = true };

        var instance = PokemonOf(ctx, resolution.Targets).FirstOrDefault();
        var owner = instance != null ? ctx.State.Player(instance.OwnerId) : me;
        if (guarded && instance != null && Shield(ctx, instance))
            return new TargetResolution { Owner = owner, Instance = null, NeededDecision = resolution.NeededDecision, Prevented = true, UsedRandomness = resolution.UsedRandomness, Announce = resolution.Announce };
        return new TargetResolution { Owner = owner, Instance = instance, NeededDecision = resolution.NeededDecision, UsedRandomness = resolution.UsedRandomness, Announce = resolution.Announce };
    }

    /// <summary>
    /// True when an effect of the attack being resolved must not touch `target`: it is an ATTACK (abilities, Trainer cards and status
    /// ticks are not "attacks"), `target` belongs to the opponent (a Pokemon never shields itself from its own attack), and EffectPrevention
    /// is in force for it - from a tag left by an earlier attack (Dugtrio) or from a passive ability.
    /// </summary>
    public static bool IsProtectedFromEffects(ResolutionContext ctx, CardInstance target) =>
        ctx.IsAttack && target.OwnerId != ctx.ActingPlayerId && Modifiers.IsActive(ctx, target, ModifierChannel.EffectImmunity);

    /// <summary>Applies <see cref="IsProtectedFromEffects"/> and, when it stops the effect, says so in the log. Returns true if the effect must not touch `target`.</summary>
    public static bool Shield(ResolutionContext ctx, CardInstance target)
    {
        if (!IsProtectedFromEffects(ctx, target)) return false;
        ctx.Events.Emit(new EffectPrevented(PlayerId: target.OwnerId, InstanceId: target.InstanceId, SourceInstanceId: ctx.SourceInstanceId));
        return true;
    }

    /// <summary>The multi-target counterpart of the guard in ResolveSingleTarget: drops (and reports) every Pokemon the effect may not touch.</summary>
    public static List<CardInstance> Unshielded(ResolutionContext ctx, IEnumerable<CardInstance> targets) =>
        targets.Where(t => !Shield(ctx, t)).ToList();

    /// <summary>
    /// The one-decision rule of the pause contract (docs/effect-contract.md): a primitive that is about to pause for its SECOND stage must not already have spent its
    /// first - a decision (it would have to be asked again) or a random pick (the re-run would draw again and could pick something else).
    /// </summary>
    public static void RejectDependentChoice(string primitive, string stages, bool firstWasDecision, bool firstWasRandom, string advice)
    {
        if (firstWasDecision)
            throw new NotSupportedException($"{primitive} needs two dependent choices ({stages}). {advice}");
        if (firstWasRandom)
            throw new NotSupportedException($"{primitive} picks at random and then needs a choice ({stages}). Resuming would repeat the random pick and could change it. {advice}");
    }

    /// <summary>
    /// The second stage of a "which Pokemon, then which Energy" primitive (EnergyDiscard, MoveEnergy, AttachEnergy from the Energy Discard Pile), written once.
    /// Selects with the pause guard; if a choice is needed it applies the one-decision rule against the first stage and returns false with the pause to hand back.
    /// Otherwise it reports the first stage's selection, then `beforeSecondReport` (what the first stage left out: shielded Pokemon), then this selection, and returns true.
    /// </summary>
    public static bool SelectSecondStage(ResolutionContext ctx, QueryTarget spec, CandidateSet candidates, SelectionEnv env, FirstStage first,
        string primitive, string stages, string advice, string? effectId, Action? beforeSecondReport, out SelectionOutcome outcome, out EffectResult pause)
    {
        outcome = SelectGuarded(spec, candidates, env, ctx);
        if (outcome.IsPending)
        {
            RejectDependentChoice(primitive, stages, first.NeededDecision, first.UsedRandomness, advice);
            pause = EffectResult.Pause(ToPendingChoice(ctx, outcome.Request!));
            return false;
        }
        first.Announce?.Invoke();
        beforeSecondReport?.Invoke();
        AnnounceSelection(ctx, spec, outcome, candidates.Size, effectId);
        pause = EffectResult.None;
        return true;
    }

    /// <summary>Says (EffectPrevented) for each of `all` that is not in `kept` why it was left out. Split from the filtering so a primitive can filter first, decide whether it must pause, and report only if it does not.</summary>
    public static void ReportShielded(ResolutionContext ctx, IEnumerable<CardInstance> all, IReadOnlyCollection<CardInstance> kept)
    {
        foreach (var h in all) if (!kept.Contains(h)) Shield(ctx, h);
    }

    /// <summary>Resolves a target keyword to the PLAYER it refers to (used for team/global-bound modifiers). Never pauses - team-binding is always a fixed side, not a choice.</summary>
    public static PlayerState ResolvePlayerTarget(ResolutionContext ctx, EffectTarget? target, string defaultKeyword = "self")
    {
        var me = ctx.State.Player(ctx.ActingPlayerId);
        var opp = ctx.State.OpponentOf(ctx.ActingPlayerId);
        return EffectTargets.SideOf(target, defaultKeyword) == "opponent" ? opp : me;
    }

    /// <summary>Board selector resolving to a LIST of instances (MoveEnergy's source/destination side). Fixed selectors only - never a choice; anything else selects nothing.</summary>
    public static List<CardInstance> ResolveBoardSelector(ResolutionContext ctx, string? selector, Dictionary<string, string>? filter = null, bool guarded = true)
    {
        if (selector == null || !TargetSpecs.TryFromKeyword(selector, out var spec)) return new();
        if (spec is SelfTarget) // "self": the Pokemon using the attack / ability (Swanna: move all Energy FROM this Pokemon)
        {
            var self = PokemonOf(ctx, ResolveSpec(ctx, spec, null).Targets);
            return guarded ? Unshielded(ctx, self) : self;
        }
        if (spec is not QueryTarget { Selection.SelectionMode: null } fixedQuery) return new();
        if (filter is { Count: > 0 })
            fixedQuery = fixedQuery with { Query = fixedQuery.Query with { Filters = fixedQuery.Query.Filters.Concat(TargetSpecs.DeckFilters(filter)).ToList() } };
        var found = PokemonOf(ctx, ResolveSpec(ctx, fixedQuery, null).Targets);
        return guarded ? Unshielded(ctx, found) : found;
    }

    public static bool PassesChance(ResolutionContext ctx, EffectData effect) =>
        effect.Chance is not { } chance || ctx.Rng.Chance(chance);

    // --- Numbers that may come from an earlier effect ---

    /// <summary>
    /// THE way a primitive reads a numeric field (`amount`, `coins`): a literal is itself; a `{"ref": id, "of": "count"}` is what the earlier effect
    /// with that id produced (its Count - heads flipped, Energy discarded, cards drawn - or, with "of": "target", how many things it selected).
    /// A reference to something that has not produced a number reads as 0, like any other reference to an empty result. Because the value is read
    /// when the primitive RUNS, a number produced before a pause is still there after the resume (Results travels with the context).
    /// A primitive that reads `.AsInt()` directly would silently treat a reference as its fallback - always go through here.
    /// </summary>
    public static int IntOf(ResolutionContext ctx, NumberOrKeyword? value, int fallback = 0) =>
        value == null ? fallback : value.IsComputed ? Math.Max(0, Clamp(Evaluate(ctx, value))) : value.AsInt(fallback);

    /// <summary>
    /// Works a computed number out: a reference reads its result, a measure reads the board, an expression combines its operands (sum, product, min, max, or the first minus the
    /// second). Done in 64 bits and clamped at the end so a long product cannot wrap around into a small or negative number, and never below 0 (a computed amount is a quantity: "difference" of 20 and 50 is nothing, not minus 30). A keyword operand counts as 0 (the loader refuses one).
    /// </summary>
    private static long Evaluate(ResolutionContext ctx, NumberOrKeyword v)
    {
        if (v.IsRef) return ProducedBy(ctx, v.RefId!, v.RefOf);
        if (v.IsMeasure) return ResolveCount(ctx, v.Measure);
        if (v.IsExpression)
        {
            var args = v.Args!.Select(a => Evaluate(ctx, a)).ToList();
            if (args.Count == 0) return 0;
            return v.Op switch
            {
                "sum" => args.Sum(),
                "product" => args.Aggregate(1L, (acc, n) => Clamp64(acc * n)),
                "min" => args.Min(),
                "max" => args.Max(),
                "difference" => args[0] - args.ElementAtOrDefault(1),
                _ => 0,
            };
        }
        return v.Number.HasValue ? (long)v.Number.Value : 0;
    }

    private static long Clamp64(long n) => Math.Clamp(n, -1_000_000_000L, 1_000_000_000L);
    private static int Clamp(long n) => (int)Clamp64(n);

    /// <summary>The number an earlier effect `id` produced: its Count, or (of: "target") the size of the selection it recorded.</summary>
    public static int ProducedBy(ResolutionContext ctx, string id, string? of) =>
        !ctx.Results.TryGetValue(id, out var result) ? 0
        : of == "target" ? result.Targets?.TotalMultiplicity ?? 0
        : of == "triggered" ? (result.Triggered == true ? 1 : 0)
        : result.Count ?? 0;

    /// <summary>
    /// The Energy-type predicates an effect names: `energyType: "fire"`, or `energyTypes: ["fire", "water", "lightning"]`. "all", "any" and "random"
    /// restrict nothing (they say HOW to pick, not WHICH type). Shared by every primitive that selects Energy, so the vocabulary cannot drift apart.
    /// </summary>
    public static IReadOnlyList<Predicate> EnergyFilters(EffectData effect)
    {
        if (effect.EnergyTypes is { Count: > 0 } types)
            return new[] { new Predicate { Check = "type", Value = JsonSerializer.SerializeToElement(types) } };
        return effect.EnergyType is not { IsType: true } named ? Array.Empty<Predicate>() : new[] { Predicate.Eq("type", named.TypeName!) };
    }

    /// <summary>True when an effect names no Energy type at all (matches nothing, as it always has).</summary>
    public static bool NamesNoEnergy(EffectData effect) => effect.EnergyType == null && effect.EnergyTypes is not { Count: > 0 };

    /// <summary>Resolves a count against the current game state. Subjects are always fixed keywords, so this never pauses.</summary>
    public static int CountOf(ResolutionContext ctx, string subject, string count) => MeasureOf(ctx, subject, count);

    /// <summary>A named quantity (<see cref="Measures"/>) of the Pokemon a fixed keyword names; 0 when there is none. The one reader behind `per.count`, `exactly.per` and a predicate's measure value.</summary>
    public static int MeasureOf(ResolutionContext ctx, string subject, string count)
    {
        if (subject == CountSpec.ResultSubject) return ProducedBy(ctx, count, "count"); // a cardinality that reads an earlier effect's count (May)
        if (MeasureRegistry.IsPlayerSubject(subject)) return ctx.Registries.Measures.OfPlayer(ctx, subject, count);
        var resolution = ResolveSingleTarget(ctx, EffectTarget.OfKeyword(subject), subject, guarded: false);
        return resolution.Instance == null ? 0 : ctx.Registries.Measures.Of(ctx, resolution.Instance, count);
    }

    /// <summary>What a standing numeric effect (a passive DamageModifier / CostModifier / HpModifier) contributes. `amount: "all"` means "the whole thing" - it cancels any cost, whatever it is.</summary>
    public static int ModifierAmount(ResolutionContext ctx, EffectData effect) =>
        effect.Amount?.IsKeyword("all") == true ? AllOfIt : IntOf(ctx, effect.Amount);

    /// <summary>A modifier amount large enough to cancel any cost it is added to; costs are floored at 0 afterwards.</summary>
    public const int AllOfIt = -1000;

    /// <summary>Resolves an EffectPer count (used by VariableDamage). Same engine as SelectionSpec's `exactly.per`.</summary>
    public static int ResolveCount(ResolutionContext ctx, EffectPer? per) =>
        per == null ? 0
        : per.Ref != null ? (per.Filter is { Count: > 0 } ? SelectedCardCount(ctx, per) : ProducedBy(ctx, per.Ref, per.Of))
        : per.Filter is not { Count: > 0 } ? CountOf(ctx, per.Subject, per.Count)
        : !MeasureRegistry.IsPlayerSubject(per.Subject) ? TypedEnergyCount(ctx, per)
        : per.Count switch
        {
            "handSize" or "discardSize" or "deckSize" => FilteredPileCount(ctx, per),
            "energyInPlay" => TypedEnergyInPlay(ctx, per),
            _ => FilteredBenchCount(ctx, per),
        };

    /// <summary>
    /// How many of the cards an earlier effect selected match a `per.filter`: "if that card is an Item, this attack does 20 more damage" (Pachirisu), "for each Pokemon you find there with a Retreat Cost of 3 or more" (Golurk).
    /// The cards are read where they are now - the discard pile they went to, the deck they were shuffled back into - because what a card IS does not depend on that.
    /// </summary>
    private static int SelectedCardCount(ResolutionContext ctx, EffectPer per)
    {
        if (!ctx.Results.TryGetValue(per.Ref!, out var result) || result.Targets == null) return 0;
        int count = 0;
        foreach (var t in result.Targets.Targets)
        {
            var card = CandidateIds.TryCard(t.Id, out var id)
                ? ctx.State.Players.Values.SelectMany(p => p.Discard.Concat(p.Deck).Concat(p.Hand)).FirstOrDefault(c => c.InstanceId == id)
                : CandidateIds.TryPokemon(t.Id, out id) ? FindOnBoard(ctx, id) : null;
            if (card != null && FilterVocabulary.Matches(ctx.CardDB.Get(card.DefinitionKey), per.Filter)) count += t.Count;
        }
        return count;
    }

    /// <summary>How many Energy of the `per.filter` type(s) are attached to all of a side's Pokemon.</summary>
    private static int TypedEnergyInPlay(ResolutionContext ctx, EffectPer per)
    {
        var side = per.Subject == "opponent" ? ctx.State.OpponentOf(ctx.ActingPlayerId) : ctx.State.Player(ctx.ActingPlayerId);
        var types = FilterConverter.Split(per.Filter!["type"]);
        return side.AllBoardPokemon().Sum(i => i.AttachedEnergy.Count(e => types.Contains(e)));
    }

    /// <summary>How many of the Energy attached to the Pokemon a keyword names are of the `per.filter` type(s): "for each [P] Energy attached to this Pokemon". 0 when there is no such Pokemon.</summary>
    private static int TypedEnergyCount(ResolutionContext ctx, EffectPer per)
    {
        var resolution = ResolveSingleTarget(ctx, EffectTarget.OfKeyword(per.Subject), per.Subject, guarded: false);
        if (resolution.Instance == null) return 0;
        var types = FilterConverter.Split(per.Filter!["type"]);
        return resolution.Instance.AttachedEnergy.Count(e => types.Contains(e));
    }

    /// <summary>How many cards in a side's hand, discard pile or deck match a `per.filter` ("for each Trainer card you find there", Polteageist; "for each Item card in your discard pile", Rotom).</summary>
    private static int FilteredPileCount(ResolutionContext ctx, EffectPer per)
    {
        var side = per.Subject == "opponent" ? ctx.State.OpponentOf(ctx.ActingPlayerId) : ctx.State.Player(ctx.ActingPlayerId);
        var pile = per.Count switch { "handSize" => side.Hand, "deckSize" => side.Deck, _ => side.Discard };
        return pile.Count(c => FilterVocabulary.Matches(ctx.CardDB.Get(c.DefinitionKey), per.Filter));
    }

    /// <summary>How many of a side's Benched Pokemon match a `per.filter` - read through the one query engine, so `type`, `stage` and `name` mean what they mean everywhere else.</summary>
    private static int FilteredBenchCount(ResolutionContext ctx, EffectPer per)
    {
        var query = new TargetQuery
        {
            Entity = "pokemon",
            Zone = new ZoneSpec(per.Count == "boardSize" ? new[] { Zones.Active, Zones.Bench } : new[] { Zones.Bench }),
            Owner = per.Subject switch { "opponent" => "opponent", MeasureRegistry.BothPlayers => "any", _ => "self" },
            Filters = TargetSpecs.DeckFilters(per.Filter),
        };
        return TargetSelector.Evaluate(query, EnvOf(ctx)).TotalMultiplicity;
    }
}
