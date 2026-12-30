using System.Text.Json;
using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.Effects;

/// <summary>What an effect id exposes: the kinds of result (see <see cref="ResultKinds"/>) and which primitive left it, for messages.</summary>
public readonly record struct ResultProduct(ResultKinds Kinds, string Producer);

/// <summary>
/// Load-time validation of a card's effect tree against the targeting schema (§15): result ids must be
/// unique, every {ref}/resultReference/selectedBy/attachedTo must name an id defined EARLIER in scope, and
/// every target must desugar and validate. Returns messages (with the card key and effect path) rather than
/// throwing, so a loader can report every problem in a card at once.
///
/// Scope (§10): an id is visible to later effects in the same list and to effects nested in it (onHeads /
/// onTails / perHeads, including the effect's OWN id, which is defined before its nested effects run) - not
/// outside that list. Duplicates are flagged across the whole tree, because one ResolutionContext holds all
/// results for an action and a second definition would overwrite the first.
///
/// Call once per attack / ability / trainer effect list when a card is loaded.
/// </summary>
public static class EffectListValidator
{
    private static string Words(ResultKinds kinds) => kinds == ResultKinds.None ? "no result a later effect can read"
        : string.Join(" and ", new[] { (ResultKinds.Targets, "a selection (`of: \"target\"`)"), (ResultKinds.Count, "a number (`of: \"count\"`)"), (ResultKinds.Verdict, "a coin-flip verdict (`of: \"triggered\"`)") }
            .Where(k => kinds.HasFlag(k.Item1)).Select(k => k.Item2));

    private static ResultKinds? KindOfWord(string? of) => of switch { "target" => ResultKinds.Targets, "count" => ResultKinds.Count, "triggered" => ResultKinds.Verdict, _ => null };

    /// <summary>
    /// A reference must name an id defined EARLIER in scope (reported as before: "not defined earlier in scope") and that id's effect must actually produce what is asked of it.
    /// `of` is "target" / "count" / "triggered" or, for a position that can only hold a selection, implied.
    /// </summary>
    private static void CheckReference(string where, string id, string? of, ResultKinds? needed, IReadOnlyDictionary<string, ResultProduct>? results, List<string> errors)
    {
        if (results == null) { errors.Add($"{where}: a reference to '{id}' cannot be used here: this is read later, when the results of the effect list no longer exist"); return; }
        if (!results.TryGetValue(id, out var product)) { errors.Add($"{where}: ref '{id}' is not defined earlier in scope"); return; }
        var kind = needed ?? KindOfWord(of);
        if (kind == null) { errors.Add($"{where}: unknown `of` '{of}' (expected 'target', 'count' or 'triggered')"); return; }
        if (!product.Kinds.HasFlag(kind.Value))
            errors.Add($"{where}: ref '{id}' reads {Words(kind.Value)}, but '{id}' ({product.Producer}) produces {Words(product.Kinds)}");
    }

    /// <summary>A number that may be a reference (`amount`, `coins`, `pool`, `per`): checks the id and what is read from it.</summary>
    private static void CheckNumberReference(string where, NumberOrKeyword? number, IReadOnlyDictionary<string, ResultProduct> results, List<string> errors, Registries? reg = null)
    {
        if (number == null) return;
        if (number.IsRef) CheckReference(where, number.RefId!, number.RefOf, null, results, errors);
        if (number.IsMeasure && reg != null) CheckMeasure(reg, where, number.Measure!, results, errors);
        if (!number.IsExpression) return;
        if (!NumberOrKeyword.Operators.TryGetValue(number.Op!, out var arity))
        {
            errors.Add($"{where}: unknown operator '{number.Op}' (known: {string.Join(", ", NumberOrKeyword.Operators.Keys)})");
            return;
        }
        var args = number.Args!;
        if (arity < 0 && args.Count == 0) errors.Add($"{where}: '{number.Op}' needs at least one argument");
        if (arity > 0 && args.Count != arity) errors.Add($"{where}: '{number.Op}' takes exactly {arity} arguments (got {args.Count})");
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (a.Keyword != null) errors.Add($"{where}.args[{i}]: an operand is a number, a result reference, a measure or another expression, not the word '{a.Keyword}'");
            else CheckNumberReference($"{where}.args[{i}]", a, results, errors, reg);
        }
    }

    /// <summary>A measure used as a number (`per`, or an operand): a known count on a known subject; `filter` only for a player's `benchSize`.</summary>
    private static void CheckMeasure(Registries reg, string where, EffectPer per, IReadOnlyDictionary<string, ResultProduct> results, List<string> errors)
    {
        if (MeasureRegistry.FilterProblem(per) is { } problem) errors.Add($"{where}: {problem}");
        if (per.Ref != null) CheckReference(where, per.Ref, per.Of ?? "count", null, results, errors);
        else if (!reg.Measures.IsKnownFor(per.Subject, per.Count))
            errors.Add($"{where}: unknown count '{per.Count}' (known: {string.Join(", ", MeasureRegistry.IsPlayerSubject(per.Subject) ? reg.Measures.PlayerNames : reg.Measures.Names)})");
    }

    /// <param name="passive">True for the effects of a `passive` ability or a Pokemon Tool, which last as long as the card is in play and so need no `duration`.</param>
    /// <param name="inAttack">True for an attack's effects: results the attack defines (`attackDamage`) and attack checks (`defenderKnockedOut`) are available.</param>
    public static List<string> Validate(Registries reg, string cardKey, IEnumerable<EffectData> effects, bool passive = false, bool inAttack = false, string? noPause = null)
    {
        var errors = new List<string>();
        var visible = new Dictionary<string, ResultProduct>();
        if (inAttack) visible[Reactions.AttackDamageId] = new ResultProduct(ResultKinds.Count, "the attack's damage");
        Walk(reg, effects, visible, new HashSet<string>(), cardKey, errors, passive, inAttack, inReaction: false, noPause: noPause);
        return errors;
    }

    public static void ValidateOrThrow(Registries reg, string cardKey, IEnumerable<EffectData> effects, bool passive = false, bool inAttack = false, string? noPause = null)
    {
        var errors = Validate(reg, cardKey, effects, passive, inAttack, noPause);
        if (errors.Count > 0) throw new InvalidDataException($"Card '{cardKey}' has invalid targeting:\n  " + string.Join("\n  ", errors));
    }

    /// <summary>
    /// Validates one ability: its `usage` is recognised, and a `passive` ability contains only effects that can be passive (their primitive
    /// declares a PassiveChannel) and that act on the ability's own Pokemon/team with a permanent duration. Plain effect validation is
    /// done separately by <see cref="Validate"/>.
    /// </summary>
    public static List<string> ValidateAbility(Registries reg, string where, AbilityDefinition ability)
    {
        var errors = new List<string>();
        if (!AbilityUsage.IsKnown(ability.Usage))
        {
            errors.Add($"{where}: unknown ability usage '{ability.Usage}' (expected 'onceEachTurn' or 'passive', or omit it)");
            return errors;
        }
        if (ability.Trigger != null)
        {
            if (!AbilityTriggers.IsKnown(ability.Trigger))
            {
                errors.Add($"{where}: unknown ability trigger '{ability.Trigger}' (expected one of: {string.Join(", ", AbilityTriggers.Names)})");
                return errors;
            }
            if (ability.Usage == AbilityUsage.Passive) errors.Add($"{where}: a triggered ability is offered when its trigger happens; it cannot also be `passive`");
            if (ability.Effects.Count == 0) errors.Add($"{where}: a triggered ability needs at least one effect");
        }
        if (ability.Condition != null) ValidateConditions(reg, ability.Condition, where + ".condition", errors, allowAttack: false, allowEvent: false);
        if (ability.Usage != AbilityUsage.Passive) return errors;

        if (ability.Effects.Count == 0) errors.Add($"{where}: a passive ability needs at least one effect");
        errors.AddRange(ValidatePassiveEffects(reg, where, ability.Effects));
        return errors;
    }

    /// <summary>
    /// The standing-effect rules shared by a `passive` ability and a Pokemon Tool (whose `effects` are the standing effects of the Pokemon it is attached
    /// to): every effect's primitive declares a passive channel, none is timed, and each acts on its own Pokemon (or team, via `binding`).
    /// </summary>
    public static List<string> ValidatePassiveEffects(Registries reg, string where, IEnumerable<EffectData> effects)
    {
        var errors = new List<string>();
        int i = 0;
        foreach (var e in effects)
        {
            var path = $"{where}.effects[{i++}]({e.Type})";
            if (!reg.Effects.TryGet(e.Type, out var primitive)) continue; // reported by Validate
            if (primitive.PassiveChannel == null)
                errors.Add($"{path}: '{e.Type}' cannot be used in a passive ability (passive effects are read live, never run; only primitives that declare a passive channel qualify)");
            else if (primitive.PassiveChannel(e) == null)
                errors.Add($"{path}: this '{e.Type}' shape has no passive form (check its `direction`)");
            if (e.Duration is not (null or Duration.Permanent))
                errors.Add($"{path}: a passive effect lasts as long as the card is in play; omit `duration` or use 'permanent' (got '{e.Duration?.Camel()}')");
            if (primitive.PassiveTargetError != null)
            {
                if (primitive.PassiveTargetError(e) is { } targetError) errors.Add($"{path}.target: {targetError}");
            }
            else
            {
                bool selfOnly = e.Target == null || e.Target.Keyword == "self" || e.Target.Spec is SelfTarget;
                if (!selfOnly) errors.Add($"{path}.target: a passive effect acts on its own Pokemon (or team, via `binding`), so `target` must be omitted or 'self'");
            }
        }
        return errors;
    }

    /// <summary>
    /// What a Stadium's standing effects must additionally satisfy (on top of <see cref="ValidatePassiveEffects"/>): each effect feeds a
    /// channel a Stadium can feed (<see cref="Modifiers.StadiumCanFeed"/>), and says `binding: "global"` - a Stadium reaches both players' Pokemon, and writing it
    /// out keeps a card from reading as "just this Pokemon" by accident. Which Pokemon it actually applies to is the effect's `condition` (about `self`, the Pokemon asked about).
    /// </summary>
    public static List<string> ValidateStadiumEffects(Registries reg, string where, IEnumerable<EffectData> effects)
    {
        var errors = new List<string>();
        int i = 0;
        foreach (var e in effects)
        {
            var path = $"{where}.effects[{i++}]({e.Type})";
            if (e.Binding != Binding.Global) errors.Add($"{path}: a Stadium affects every Pokemon in play, so its effects need `binding: \"global\"` (got '{e.Binding?.Camel()}'); narrow it with a `condition` about `self`");
            if (!reg.Effects.TryGet(e.Type, out var primitive) || primitive.PassiveChannel?.Invoke(e) is not { } channel) continue; // reported by the passive checks
            if (!Modifiers.StadiumCanFeed(channel))
                errors.Add($"{path}: a Stadium cannot feed the {channel} channel yet (it can feed damage, damage immunity, effect immunity, retreat cost and max HP)");
        }
        return errors;
    }

    /// <summary>
    /// Validates a `condition` array: every check is registered, the subject suits the check (a Pokemon keyword for a Pokemon check, a side for a Player
    /// check), `quantifier` is one of any / all / none, and each check's own fields are well formed. Attack checks need an attack; Event checks need a Reaction.
    /// </summary>
    /// <param name="results">The results an earlier effect has left, for conditions that read one (a reference `subject`, `ref`, a `value` that is a reference); null where there are none to read (a passive ability, a Reaction's own `condition`, a `appliesWhen`).</param>
    public static void ValidateConditions(Registries reg, IEnumerable<EffectCondition> conditions, string where, List<string> errors, bool allowAttack, bool allowEvent,
        IReadOnlyDictionary<string, ResultProduct>? results = null)
    {
        int i = 0;
        foreach (var c in conditions)
        {
            var path = $"{where}[{i++}]";

            // A group: `anyOf` / `allOf` hold conditions of their own. An entry is a check or a group, never both, and a group carries nothing but `negate`.
            if (c.AnyOf != null || c.AllOf != null)
            {
                if (c.Check != null || (c.AnyOf != null && c.AllOf != null)) errors.Add($"{path}: an entry is a `check`, an `anyOf` or an `allOf`, not a mix");
                if (c.Subject != "" || c.Ref != null || c.Operator != null || c.Quantifier != null || c.EnergyType != null || c.Value.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null))
                    errors.Add($"{path}: a group (`anyOf` / `allOf`) holds conditions and may carry `negate`, and nothing else (put `subject`, `value` ... on the conditions inside it)");
                foreach (var (name, members) in new[] { ("anyOf", c.AnyOf), ("allOf", c.AllOf) })
                {
                    if (members == null) continue;
                    if (members.Count == 0) errors.Add($"{path}.{name}: a group needs at least one condition");
                    else ValidateConditions(reg, members, $"{path}.{name}", errors, allowAttack, allowEvent, results);
                }
                continue;
            }
            if (c.Check == null) { errors.Add($"{path}: a condition needs a `check` (or an `anyOf` / `allOf` group)"); continue; }
            if (!reg.Predicates.TryGet(c.Check, out var check))
            {
                errors.Add($"{path}: unknown condition check '{c.Check}' (known: {string.Join(", ", reg.Predicates.Names)})");
                continue;
            }
            switch (check.Subject)
            {
                case CheckSubject.Pokemon:
                    if (c.SubjectRefId is { } subjectRef) CheckReference($"{path}.subject", subjectRef, "target", ResultKinds.Targets, results, errors);
                    else if (!TargetSpecs.TryFromKeyword(c.Subject, out _)) errors.Add($"{path}: `{c.Check}` is about a Pokemon, so `subject` must be a board keyword such as 'self', 'activeOpponent' or 'benchSelf', or a reference to a Pokemon an earlier effect selected, {{\"ref\": id}} (got '{c.Subject}')");
                    break;
                case CheckSubject.Player:
                    if (c.SubjectRefId != null || c.Subject is not ("player" or "opponent" or "opponentPlayer" or "allOpponent" or "self")) errors.Add($"{path}: `{c.Check}` is about a player, so `subject` must be 'player' or 'opponent' (got '{(c.SubjectRefId != null ? "a reference" : c.Subject)}')");
                    break;
                case CheckSubject.Result:
                    if (c.Subject != "") errors.Add($"{path}: `{c.Check}` is about an earlier effect's result, so name it with `ref`, not `subject`");
                    if (c.Ref == null) errors.Add($"{path}: `{c.Check}` needs a `ref`: the id of the effect whose result it reads");
                    else CheckReference($"{path}.ref", c.Ref, null, check.Reads, results, errors);
                    break;
                case CheckSubject.Attack when !allowAttack:
                    errors.Add($"{path}: `{c.Check}` is about the attack being resolved, so it only works in an attack's effects");
                    break;
                case CheckSubject.Event when !allowEvent:
                    errors.Add($"{path}: `{c.Check}` is about the event a Reaction answers, so it only works in a Reaction (its `condition` or `then`)");
                    break;
            }
            if (c.Ref != null && check.Subject != CheckSubject.Result) errors.Add($"{path}: `ref` only applies to a check about an earlier result (such as `triggered`); to compare with one use `\"value\": {{\"ref\": id, \"of\": \"count\"}}`, to be about a Pokemon one selected use `\"subject\": {{\"ref\": id}}`");
            if (EffectReferences.ValueRef(c) is { } valueRef) CheckReference($"{path}.value", valueRef.Id, valueRef.Of, null, results, errors);
            if (c.Quantifier is not (null or "any" or "all" or "none")) errors.Add($"{path}: unknown quantifier '{c.Quantifier}' (expected 'any', 'all' or 'none')");
            if (c.Quantifier != null && check.Subject != CheckSubject.Pokemon) errors.Add($"{path}: `quantifier` only applies to a check about Pokemon");
            check.Validate?.Invoke(new Predicate { Subject = c.Subject, Check = c.Check ?? "", Operator = c.Operator, Value = c.Value, EnergyType = c.EnergyType?.Camel(), Ref = c.Ref }, path, errors);
        }
    }

    private static AttackPhase PhaseOrImmediate(Registries reg, EffectData e) => reg.Effects.TryGet(e.Type, out _) ? reg.Effects.PhaseOf(e) : AttackPhase.Immediate;

    /// <param name="noPause">Null at the top of an effect list, where an effect may ask a player something. Inside a FlipCoins branch or a Reaction's `then` the engine cannot pause, and this says why: any effect there that can ask is an error.</param>
    /// <summary>
    /// A legacy `filter` that is read as Pokemon checks: every key must be a check the predicate registry knows about a Pokemon, and its value must be one that check accepts. (Unchecked, a key such as `category`
    /// loaded fine and ended the game in an EngineFault when the card was played: register U14.)
    /// </summary>
    private static void ValidatePokemonFilter(Registries reg, IReadOnlyDictionary<string, string> filter, string path, List<string> errors)
    {
        foreach (var (key, value) in filter)
        {
            if (!PredicateChecks.IsKnown(reg, key))
            {
                var known = reg.Predicates.Names.Where(n => PredicateChecks.IsKnown(reg, n));
                errors.Add($"{path}.filter: unknown key '{key}': a filter here checks the Pokemon, so it can only use {string.Join(", ", known)} (a card tag such as Ancient is not modeled yet; see docs/unsupported-patterns.md U13/U14)");
                continue;
            }
            if (reg.Predicates.TryGet(key, out var check)) check.Validate?.Invoke(Predicate.Any(key, value), path + ".filter", errors);
        }
    }

    private static void Walk(Registries reg, IEnumerable<EffectData> effects, Dictionary<string, ResultProduct> visible, ISet<string> allIds, string where, List<string> errors, bool passive, bool inAttack, bool inReaction, string? noPause, string? reactionOn = null)
    {
        int i = 0;
        foreach (var e in effects)
        {
            var path = $"{where}.effects[{i++}]({e.Type})";

            // The effect must be a registered primitive (case-sensitive), and gets to check its own fields.
            if (!reg.Effects.TryGet(e.Type, out var primitive))
            {
                primitive = null!;
                var hint = reg.Effects.Suggest(e.Type);
                errors.Add($"{path}: unknown effect type '{e.Type}'" + (hint != null ? $" (did you mean '{hint}'?)" : ""));
            }
            else
            {
                var unread = EffectFields.Unread(reg.Effects, e);
                if (unread.Count > 0) errors.Add($"{path}: {e.Type} does not read {string.Join(", ", unread.Select(f => $"`{f}`"))} (it takes {EffectFields.TakenBy(reg.Effects, e.Type)}); the field would be ignored");
                if (e.NonStackingGroup != null && (!passive || string.IsNullOrWhiteSpace(e.NonStackingGroup) || e.Amount?.Number == null))
                    errors.Add($"{path}: nonStackingGroup needs a nonempty name and a numeric amount on a passive DamageModifier");
                if (e.AppliesToBench != null && (passive || e.Duration == Duration.Instant || e.Direction == Direction.Incoming))
                    errors.Add($"{path}: appliesToBench belongs on a stored outgoing DamageModifier");
                primitive.Validate?.Invoke(e, path, errors);
                if (primitive.FilterIsPokemonChecks && e.Filter is { Count: > 0 } pokemonFilter) ValidatePokemonFilter(reg, pokemonFilter, path, errors);
                if (primitive.Copies == CopyKind.Supporter)
                {
                    if (inAttack) errors.Add($"{path}: CopySupporter copies a card's effect for a Trainer card or an Ability, not an attack");
                    else if (noPause != null) errors.Add($"{path}: CopySupporter has to be a top-level effect (not inside {noPause})");
                    else if (!ReferenceEquals(e, effects.Last())) errors.Add($"{path}: CopySupporter has to be the LAST effect of its list: the copied card's effects run when the list is over");
                }
                if (primitive.RepeatsAttack && (!inAttack || inReaction || noPause != null || effects.Count() != 1))
                    errors.Add($"{path}: {e.Type} says the whole attack is used again, so it is an attack's one effect (the second use deals its own damage and repeats nothing else)");
                if (primitive.ChoosesOption)
                {
                    if (noPause != null) errors.Add($"{path}: Choose has to be a top-level effect (not inside {noPause})");
                    else if (!ReferenceEquals(e, effects.Last())) errors.Add($"{path}: Choose has to be the LAST effect of its list: the option picked runs when the list is over");
                }
                if (primitive.AnswersEvents is { } answers)
                {
                    if (!inReaction) errors.Add($"{path}: '{e.Type}' changes the event a Reaction is answering, so it only works inside a Reaction's `then` (on {string.Join(" / ", answers)})");
                    else if (reactionOn == null || !answers.Contains(reactionOn)) errors.Add($"{path}: '{e.Type}' only works in a Reaction on {string.Join(" / ", answers)} (this one is on {reactionOn ?? "an unknown event"})");
                }
                if (primitive.PassiveOnly && !passive)
                    errors.Add($"{path}: '{e.Type}' only works in a `passive` ability (it is read, never run)");
                if (primitive.RequiresDuration && !passive && e.Duration == null)
                    errors.Add($"{path}: needs a `duration` (without one it would silently mean 'thisTurn')");
            }

            // A damage bonus is folded into the attack's ONE hit, where weakness, modifiers and reactions apply. Inside a branch it would not be: it would run as a
            // separate, unmodified hit. (Flip first, give the flip an id, and let the top-level bonus read it with `per`/`ref`.)
            if (noPause != null && PhaseOrImmediate(reg, e) == AttackPhase.DamageBonus)
                errors.Add($"{path}: '{e.Type}' adds to the attack's damage, so it must be at the top level of the attack, not inside {noPause}: there it would skip weakness, damage modifiers and reactions");

            // Pauses the engine cannot resume, found here rather than by the first player to hit them (see PauseAnalysis).
            if (noPause != null && PauseAnalysis.Asks(reg, e))
                errors.Add($"{path}: '{e.Type}' can ask a player to choose, but it is inside {noPause}, which cannot pause and resume; use fixed or random targets, or move it out and link it with id/ref (targeting-schema section 11.3)");
            if (primitive?.DependentChoices?.Invoke(e) is { } dependent) errors.Add($"{path}: {dependent}");

            // A condition may read an earlier result only where it is evaluated right before the effect runs, in the same resolution: not in a passive ability (read live, never
            // run), and not where the primitive reads its own condition later (a DamageModifier's, a Reaction's - a Reaction answers an event long after this list is over).
            bool readsResults = !passive && !(primitive?.OwnsCondition ?? false);
            if (e.Condition != null) ValidateConditions(reg, e.Condition, path + ".condition", errors, allowAttack: inAttack, allowEvent: inReaction || (primitive?.IsReaction ?? false), readsResults ? visible : null);
            if (e.AppliesWhen != null)
            {
                ValidateConditions(reg, e.AppliesWhen, path + ".appliesWhen", errors, allowAttack: false, allowEvent: false);
                bool timedTag = primitive?.CarriesAppliesWhen?.Invoke(e) ?? false;
                if (!passive && !timedTag)
                    errors.Add($"{path}.appliesWhen: it is read later, about the Pokemon an effect is being read for, so only a passive effect, a timed DamageModifier or a timed attack-cost CostModifier can carry it (use `condition` for a test made now)");
            }
            if (e.Per is { Filter: { Count: > 0 } } fper && MeasureRegistry.FilterProblem(fper) is { } fproblem)
                errors.Add($"{path}.per: {fproblem}");
            if (e.Per is { Subject: EffectPer.TargetSubject } && primitive?.CountsOnTarget != true)
                errors.Add($"{path}.per: subject '{EffectPer.TargetSubject}' is the Pokemon a Damage hits, so only a Damage can count on it");
            if (e.Per is { Ref: null } per && !reg.Measures.IsKnownFor(per.Subject, per.Count))
                errors.Add($"{path}.per: unknown count '{per.Count}' (known: {string.Join(", ", MeasureRegistry.IsPlayerSubject(per.Subject) ? reg.Measures.PlayerNames : reg.Measures.Names)})");

            var definedIds = visible.Keys.ToHashSet();
            if (e.Target != null)
            {
                if (e.Target.IsRef)
                {
                    // A target can only be read as a selection: {"ref": id, "of": "target"}.
                    if (e.Target.RefOf is not (null or "target")) errors.Add($"{path}.target: a target reads the selection an earlier effect made, so `of` must be 'target' (got '{e.Target.RefOf}')");
                    else CheckReference($"{path}.target", e.Target.RefId ?? "", "target", ResultKinds.Targets, visible, errors);
                }
                else if (EffectTargets.TryFor(e.Target, "self") is { } spec)
                {
                    TargetSpecValidator.Validate(reg, spec, definedIds, path + ".target", errors);
                    // `value: { "ref": id }`: how many to select is an earlier effect's count (May), so that effect must exist before this one and produce a count.
                    if (spec is QueryTarget { Selection.Cardinality: ExactlyCardinality { Per.Subject: CountSpec.ResultSubject } byResult })
                        CheckReference($"{path}.target.selection.cardinality", byResult.Per.Count, "count", null, visible, errors);
                    foreach (var r in EffectReferences.OfTarget(e.Target)) if (visible.ContainsKey(r)) CheckReference($"{path}.target", r, "target", ResultKinds.Targets, visible, errors);
                }
                else
                    errors.Add($"{path}.target: unknown target keyword '{e.Target.Keyword}'");
            }

            // Numbers that come from an earlier effect: the id must already exist, exactly like a `target` ref, and the effect must produce what is read from it.
            CheckNumberReference($"{path}.amount", e.Amount, visible, errors, reg);
            CheckNumberReference($"{path}.coins", e.Coins, visible, errors, reg);
            CheckNumberReference($"{path}.pool", e.Pool, visible, errors, reg);
            if (e.Per != null && e.Amount is { IsComputed: true }) errors.Add($"{path}: `per` multiplies a plain number `amount`; to scale a computed amount write {{\"op\": \"product\", \"args\": [ ... ]}}");
            if (e.Per?.Ref != null) CheckReference($"{path}.per", e.Per.Ref, e.Per.Of ?? "count", null, visible, errors);

            // `source` is a keyword - or, for a primitive that says so (MoveEnergy), a reference to the Pokemon an earlier effect selected.
            if (KeywordOrRef.IdOf(e.Source) is { } sourceRef)
            {
                if (!(primitive?.SourceMayBeReference ?? true)) errors.Add($"{path}.source: '{e.Type}' cannot take its `source` from an earlier result (only MoveEnergy can)");
                else CheckReference($"{path}.source", sourceRef, "target", ResultKinds.Targets, visible, errors);
            }

            // `destination` may be a plain zone/selector keyword (checked by the primitive), but a ref or a canonical object is a target like any other.
            if (e.Destination is { } dest)
            {
                if (dest.IsRef)
                {
                    if (dest.RefOf is not (null or "target")) errors.Add($"{path}.destination: a destination reads the selection an earlier effect made, so `of` must be 'target' (got '{dest.RefOf}')");
                    else CheckReference($"{path}.destination", dest.RefId!, "target", ResultKinds.Targets, visible, errors);
                }
                else if (dest.Spec != null)
                {
                    TargetSpecValidator.Validate(reg, dest.Spec, definedIds, path + ".destination", errors);
                    foreach (var r in EffectReferences.OfTarget(dest)) if (visible.ContainsKey(r)) CheckReference($"{path}.destination", r, "target", ResultKinds.Targets, visible, errors);
                }
            }

            if (e.Distribution != null)
            {
                if (e.Distribution is { } _dist && !Enum.IsDefined(_dist)) errors.Add($"{path}: unknown distribution '{e.Distribution?.Camel()}' (expected 'each' or 'playerChoice')");
                if (e.Distribution == Distribution.PlayerChoice && !(primitive?.ValidatesOwnPool ?? false) && (e.Pool is null || (!e.Pool.IsComputed && e.Pool.AsInt(-1) < 0))) errors.Add($"{path}: distribution 'playerChoice' needs a non-negative `pool`");
                if (e.Distribution == Distribution.Each && e.Pool != null) errors.Add($"{path}: `pool` only applies to distribution 'playerChoice'");
                // 'playerChoice' divides `pool`; it never reads `amount` (the keyword "all" is the one form shipped cards write, for "all of it"), so any other `amount` would be accepted and silently ignored.
                if (e.Distribution == Distribution.PlayerChoice && e.Amount != null && !e.Amount.IsKeyword("all"))
                    errors.Add($"{path}: distribution 'playerChoice' divides `pool` and does not read `amount`; remove `amount` and write the number to divide as `pool`");
                if (e.Target != null && (e.Target.IsRef || EffectTargets.TryFor(e.Target, "benchSelf") is not QueryTarget))
                    errors.Add($"{path}.target: a distribution needs a target that selects several Pokemon, not a single reference");
            }

            if (e.Id != null)
            {
                if (Reactions.Reserved.Contains(e.Id)) errors.Add($"{path}: '{e.Id}' is a result the engine defines (holder / attacker / attached / attackDamage) and cannot be used as an effect id");
                if (!allIds.Add(e.Id)) errors.Add($"{path}: duplicate id '{e.Id}'");
                visible[e.Id] = new ResultProduct(primitive?.Produces ?? ResultKinds.Any, e.Type);
            }

            foreach (var nested in new[] { e.PerHeads, e.OnHeads, e.OnTails })
                if (nested != null)
                    Walk(reg, nested, new Dictionary<string, ResultProduct>(visible), allIds, path, errors, passive, inAttack, inReaction, noPause ?? "a FlipCoins branch (onHeads / onTails / perHeads)", reactionOn); // nested ids don't leak out

            // Choose: each option is an effect list of its own. It runs in a frame after the question, so (unlike a coin flip branch) it MAY ask the player to choose; what it declares stays inside it.
            if (e.Options != null)
                for (int k = 0; k < e.Options.Count; k++)
                {
                    var option = e.Options[k]; var optionPath = $"{path}.options[{k}]";
                    if (option.Condition is { Count: > 0 }) ValidateConditions(reg, option.Condition, optionPath + ".condition", errors, allowAttack: inAttack, allowEvent: false);
                    // In an attack the picked option runs AFTER the attack's damage, in a frame of its own: an effect that belongs before the damage or inside the hit would not.
                    if (inAttack)
                        foreach (var inner in option.Effects)
                            if (reg.Effects.TryGet(inner.Type, out var nestedPrimitive) && nestedPrimitive.RepeatsAttack)
                                errors.Add($"{optionPath}: {inner.Type} is an attack's one effect; it cannot be an option");
                            else if (PhaseOrImmediate(reg, inner) != AttackPhase.Immediate)
                                errors.Add($"{optionPath}: '{inner.Type}' runs before or inside the attack's damage, but the option picked runs after it");
                    Walk(reg, option.Effects, new Dictionary<string, ResultProduct>(visible), allIds, optionPath, errors, passive, inAttack, inReaction, noPause, reactionOn);
                }

            // A Reaction's `then` runs later, in the middle of something else: it sees the Pokemon the reaction belongs to (`holder`) and the one that
            // caused the event (`attacker`), but none of the ids of the effects around it, and an attack's results are not its to read.
            if (e.Then != null)
            {
                var inner = new Dictionary<string, ResultProduct> { [Reactions.HolderId] = new(ResultKinds.Targets, "the Pokemon the Reaction belongs to"), [Reactions.AttackerId] = new(ResultKinds.Targets, "the Pokemon that caused the event") };
                if (e.On?.Camel() == ReactionEvents.EnergyAttachedFromZone) inner[Reactions.AttachedId] = new(ResultKinds.Targets, "the Pokemon the Energy was attached to");
                Walk(reg, e.Then, inner, allIds, path + ".then", errors, passive: false, inAttack: false, inReaction: true,
                    // A standing Reaction on a Knockout is run by the engine as its own effect frame, ahead of the Knockout, so it may ask the player to choose (Electrical Cord); so is one on damage from an attack (Jellicent). Every other Reaction, and a timed one an attack or a Trainer leaves behind, runs in the middle of something else.
                    noPause: e.On != null && Reactions.MayAsk.Contains(e.On.Value.Camel()) && !inAttack && e.Duration == null ? null : "a Reaction's `then` list (it runs in the middle of another action)", reactionOn: e.On?.Camel());
            }
        }
    }
}
