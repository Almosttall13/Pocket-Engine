using System.Text.Json;
using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.Effects;

/// <summary>
/// WHAT a predicate check is about. A check declares this once, and everything else follows from it: how a condition's `subject` is read,
/// whether the check may be used in a query `filter`, and what the loader demands of the author.
///   Pokemon - a Pokemon on the board ("damage", "status", "toolAttached"). `subject` is a board keyword ("self", "activeOpponent", "benchSelf" ...).
///             Usable in query filters too, because it needs nothing but the Pokemon itself.
///   Player  - one side of the table ("turnsTaken", "pokemonInPlay"). `subject` is "player" (the side the effect belongs to) or "opponent".
///   Attack  - the attack being resolved ("defenderKnockedOut"). Only meaningful inside an attack.
///   Event   - the event a Reaction is answering ("eventKnockedOut"). Only meaningful inside a Reaction.
///   Result  - an earlier effect's result, named by the condition's `ref` ("triggered": did that coin flip succeed). Only meaningful in an effect list, after the effect that produced it.
/// </summary>
public enum CheckSubject { Pokemon, Player, Attack, Event, Result }

/// <summary>What a check can see: the resolution it is part of (null in a plain query filter), the attack cost in force, and - for Player checks - the side.</summary>
public sealed record PredicateEnv(ResolutionContext? Ctx, List<string>? AttackCost = null, PlayerState? Player = null, Func<CardInstance, int>? ToolCapacity = null, string? SourceInstanceId = null);

/// <summary>
/// One entry in the predicate vocabulary shared by query `filters` and effect `condition`s (targeting-schema §4). To add a check, register one of
/// these - nothing else in the engine changes: the evaluator, the load-time validation of `condition` arrays and of filters all ask the registry.
/// </summary>
public sealed class PredicateCheck
{
    public required string Name { get; init; }
    public CheckSubject Subject { get; init; } = CheckSubject.Pokemon;
    /// <summary>Evaluates the check (before `negate`). For non-Pokemon subjects `PredicateSubject.Instance` is null and the relevant side is in <see cref="PredicateEnv.Player"/>.</summary>
    public required Func<PredicateEnv, Predicate, PredicateSubject, bool> Evaluate { get; init; }
    /// <summary>For a <see cref="CheckSubject.Result"/> check: the kind of result its `ref` must name (the loader refuses a reference to an effect that never produces it).</summary>
    public ResultKinds Reads { get; init; }
    /// <summary>Appends a message for every problem in how the author wrote this check ("where" names the card and effect).</summary>
    public Action<Predicate, string, List<string>>? Validate { get; init; }
}

/// <summary>One table of predicate checks, owned by one <see cref="Registries"/>. The built-ins are in it; <see cref="Register"/> adds more.</summary>
public sealed class PredicateRegistry
{
    /// <summary>Never changed once it can be read (a registration puts a changed copy in its place), so readers need no lock.</summary>
    private volatile Dictionary<string, PredicateCheck> Checks;
    private readonly object Gate = new();

    internal PredicateRegistry(IEnumerable<PredicateCheck> builtIns)
    {
        var checks = new Dictionary<string, PredicateCheck>(StringComparer.Ordinal);
        foreach (var check in builtIns) checks[check.Name] = check;
        Checks = checks;
    }

    /// <summary>Adds a check; a name already taken (a built-in, or an earlier registration) is refused - <see cref="Replace"/> overrides one on purpose.</summary>
    public void Register(PredicateCheck check)
    {
        lock (Gate)
        {
            var changed = new Dictionary<string, PredicateCheck>(Checks, StringComparer.Ordinal);
            if (!changed.TryAdd(check.Name, check)) throw new InvalidOperationException($"A predicate check named '{check.Name}' is already registered; Register adds new ones. Use Replace to override it on purpose.");
            Checks = changed;
        }
    }

    public void Replace(PredicateCheck check)
    {
        lock (Gate)
        {
            if (!Checks.ContainsKey(check.Name)) throw new InvalidOperationException($"No predicate check named '{check.Name}' is registered to replace; use Register to add one.");
            Checks = new Dictionary<string, PredicateCheck>(Checks, StringComparer.Ordinal) { [check.Name] = check };
        }
    }
    public bool TryGet(string? name, out PredicateCheck check)
    {
        if (name != null && Checks.TryGetValue(name, out check!)) return true;
        check = null!;
        return false;
    }
    public IReadOnlyList<string> Names => Checks.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
}

/// <summary>
/// Numbers that can be read off a Pokemon, by name. Used wherever the schema says "how much X does that Pokemon have": a predicate's
/// comparison value (`{"subject": "self", "count": "remainingHp"}`), VariableDamage's `per.count`, a selection's `exactly.per`.
/// A new measurable quantity is one registration here and every one of those places can use it.
/// </summary>
public sealed class MeasureRegistry
{
    private readonly Dictionary<string, Func<ResolutionContext, CardInstance, int>> Table = new(StringComparer.Ordinal)
    {
        ["energyAttached"] = (_, i) => i.AttachedEnergy.Count,
        // "for each type of Energy attached to this Pokemon" (Terapagos ex): how many DIFFERENT Energy types, not how many Energy cards.
        ["energyTypesAttached"] = (_, i) => i.AttachedEnergy.Distinct().Count(),
        ["damage"] = (_, i) => i.Damage,
        ["remainingHp"] = (c, i) => Modifiers.RemainingHp(c, i),
        ["maxHp"] = (c, i) => Modifiers.MaxHp(c, i),
        // Half the maximum HP, rounded down ("has half of its maximum HP or less remaining": `remainingHp <= halfMaxHp`, Sitrus Berry). HP is a whole number of tens, so the rounding never changes a comparison.
        ["halfMaxHp"] = (c, i) => Modifiers.MaxHp(c, i) / 2,
        // "Halve your opponent's Active Pokemon's remaining HP, rounded down" (Bidoof's Super Fang): half of what is left, rounded down to a whole ten, because HP on the table is always a whole number of tens (70 leaves 30, 10 leaves 0).
        ["halfRemainingHp"] = (c, i) => Modifiers.RemainingHp(c, i) / 20 * 10,
        // "for each Energy in your opponent's Active Pokemon's Retreat Cost" (Whimsicott ex): the cost the rules use right now (printed cost, X Speed-style tags, standing modifiers), the same number the `retreatCost` check compares.
        ["retreatCost"] = (c, i) => c.CardDB.Get(i.DefinitionKey).InPlayPokemon is { } mon ? Modifiers.EffectiveRetreatCost(c, i, mon) : 0,
    };

    /// <summary>
    /// Numbers that can be read off a PLAYER (the side of the table): "how many cards are in your opponent's hand", "how many points they still need". Used where a
    /// `per` names `subject: "player"` or `"opponent"` instead of a Pokemon (Chatot's Mimic, Mars).
    /// </summary>
    private readonly Dictionary<string, Func<ResolutionContext, PlayerState, int>> PlayerTable = new(StringComparer.Ordinal)
    {
        ["handSize"] = (_, p) => p.Hand.Count,
        ["deckSize"] = (_, p) => p.Deck.Count,
        ["discardSize"] = (_, p) => p.Discard.Count,
        ["benchSize"] = (_, p) => p.Bench.Count,
        // "for each Mega Evolution Pokemon ex in play" (Calem): the side's Active and Benched Pokemon. With `subject: "bothPlayers"` it is both sides added together; `per.filter` narrows what is counted.
        ["boardSize"] = (_, p) => p.AllBoardPokemon().Count(),
        ["points"] = (_, p) => p.Points,
        // "3 or more different Pokemon types in play" (Rising Star): the distinct types over the side's Active and Benched Pokemon. A dual-type Pokemon counts both of its types.
        ["distinctTypes"] = (c, p) => p.AllBoardPokemon().SelectMany(i => c.CardDB.Get(i.DefinitionKey).InPlayPokemon?.Types ?? new List<string>()).Distinct().Count(),
        ["pointsNeeded"] = (c, p) => Math.Max(0, c.Engine.PointsToWin - p.Points),
        // "3 or more different types of Energy attached to your Pokemon in play" (Juggler): the distinct Energy types over the side's Active and Benched Pokemon.
        ["energyTypesInPlay"] = (_, p) => p.AllBoardPokemon().SelectMany(i => i.AttachedEnergy).Distinct().Count(),
        // "for each Energy attached to all of your opponent's Pokemon" (Espeon, Eelektross): every Energy on the side's Active and Benched Pokemon, each counted once whatever it provides. `per.filter` narrows it by `type`.
        ["energyInPlay"] = (_, p) => p.AllBoardPokemon().Sum(i => i.AttachedEnergy.Count),
        // "for each Pokemon Tool attached to all of your Pokemon" (Emolga).
        ["toolsInPlay"] = (_, p) => p.AllBoardPokemon().Sum(i => i.AttachedTools.Count),
        // History: how many of the side's Pokemon have been Knocked Out this game (Kingambit); the points the side scored on the previous turn (Hisuian Basculegion).
        ["knockedOutCount"] = (_, p) => p.KnockedOutCount,
        ["pointsGainedLastTurn"] = (c, p) => p.PointsGainedTurn == c.State.TurnNumber - 1 ? p.PointsGainedOnThatTurn : 0,
    };

    /// <summary>Adds a measure; a name already taken (a built-in, or an earlier registration) is refused, so one cannot be changed by accident.</summary>
    public void Register(string name, Func<ResolutionContext, CardInstance, int> measure)
    {
        if (!Table.TryAdd(name, measure)) throw new InvalidOperationException($"A measure named '{name}' is already registered.");
    }
    public void RegisterPlayer(string name, Func<ResolutionContext, PlayerState, int> measure)
    {
        if (!PlayerTable.TryAdd(name, measure)) throw new InvalidOperationException($"A player measure named '{name}' is already registered.");
    }
    public bool IsKnown(string? name) => name != null && Table.ContainsKey(name);
    public IReadOnlyCollection<string> Names => Table.Keys;
    public IReadOnlyCollection<string> PlayerNames => PlayerTable.Keys;
    /// <summary>True when `subject` names a side of the table rather than a Pokemon ("player" = the effect's controller, "opponent" = the other side).</summary>
    public static bool IsPlayerSubject(string? subject) => subject is "player" or "opponent" or BothPlayers;
    /// <summary>The subject that reads both sides of the table at once and adds them. Only `boardSize` can be read this way (Calem: "in play, both yours and your opponent's").</summary>
    public const string BothPlayers = "bothPlayers";
    /// <summary>Is `count` a measure that `subject` can have? (A Pokemon subject reads the Pokemon table; a player subject the player table.)</summary>
    public bool IsKnownFor(string? subject, string? count) =>
        subject == BothPlayers ? count == "boardSize"
        : IsPlayerSubject(subject) ? count != null && (PlayerTable.ContainsKey(count) || TryParameterised(count, out _, out _)) : IsKnown(count);

    /// <summary>
    /// Player measures that take a name, written "measure:Name". "attackUses:Sweets Relay" = how many times the side's Pokemon have declared the attack of that name this game (Alcremie); "handCount:Sweet Honey" = how many
    /// cards with that name are in the side's hand (Vespiquen's Honey Rush; a rental card counts like any other). Names are matched without regard to case. Whether the NAME is a real card or attack is checked once the whole
    /// database is loaded (<see cref="CardDatabase.ValidateEvolutionLinks"/>), so a typo is a load error and not a measure that reads 0 forever.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, Func<ResolutionContext, PlayerState, string, int>> ParameterisedPlayerTable = new Dictionary<string, Func<ResolutionContext, PlayerState, string, int>>(StringComparer.Ordinal)
    {
        ["attackUses"] = (_, side, attack) => side.AttackUseTurns.TryGetValue(attack.ToLowerInvariant(), out var uses) ? uses.Count : 0,
        ["handCount"] = (c, side, card) => side.Hand.Count(h => string.Equals(c.CardDB.Get(h.DefinitionKey).Name, card, StringComparison.OrdinalIgnoreCase)),
    };

    /// <summary>Splits "measure:Name" into the measure and its parameter; false when `name` is not a known parameterised measure with a non-empty parameter.</summary>
    internal static bool TryParameterised(string name, out string measure, out string parameter)
    {
        measure = parameter = "";
        int colon = name.IndexOf(':');
        if (colon <= 0 || colon == name.Length - 1) return false;
        measure = name[..colon]; parameter = name[(colon + 1)..];
        return ParameterisedPlayerTable.ContainsKey(measure);
    }
    /// <summary>Which `per.filter` a measure accepts: a player's `benchSize` (Benched Pokemon that match `type`/`stage`/`name`), a player's `handSize` or `discardSize` (cards that match `cardType`/`stage`/`type`/`name`/`hasAttack`; `deckSize` likewise), a player's `energyInPlay` or a Pokemon's `energyAttached` (Energy of the given `type`s), or the cards an earlier effect selected (`ref` with `of: "target"`: any card filter). Anything else is refused at load.</summary>
    public static string? FilterProblem(EffectPer per)
    {
        if (per.Filter is not { Count: > 0 } filter) return null;
        if (per.Ref != null)
        {
            // "If that card is an Item" (Pachirisu), "for each Pokemon you find there with a Retreat Cost of 3 or more" (Golurk): the cards an earlier effect picked, read by the one card matcher Searches use.
            if (per.Of != "target") return "a `filter` on a `ref` counts the cards that effect selected, so it needs `\"of\": \"target\"`";
            var picked = FilterVocabulary.Problems(filter, "per").ToList();
            return picked.Count == 0 ? null : string.Join("; ", picked);
        }
        if (IsPlayerSubject(per.Subject) && per.Count is "benchSize" or "boardSize")
        {
            // A misspelt key would otherwise count every Pokemon: only the keys the query engine reads for a Pokemon are allowed.
            var unknown = filter.Keys.FirstOrDefault(k => k is not ("type" or "stage" or "name" or "isMega" or "hasAbility" or "hasAttack"));
            if (unknown != null) return $"unknown `filter` key '{unknown}' on a Pokemon count (expected one of: type, stage, name, isMega, hasAbility, hasAttack)";
            // "that has an Ability" (Honchkrow): the check ignores its value, so "false" would silently count the same Pokemon. Only "true" is written.
            return filter.TryGetValue("hasAbility", out var ability) && ability != "true" ? "`hasAbility` is written \"true\" (the Pokemon that have an Ability)" : null;
        }
        if (per.Subject is "player" or "opponent" && per.Count is "handSize" or "discardSize" or "deckSize")
        {
            // "for each Trainer card in your opponent's hand" (Polteageist), "for each Item card in your discard pile" (Rotom), "for each Trainer card in your opponent's deck" (Porygon-Z): cards in the pile that match the filter, read by the one card matcher Searches use.
            var problems = FilterVocabulary.Problems(filter, "per", new[] { "cardType", "stage", "type", "name", "hasAttack" }).ToList();
            return problems.Count == 0 ? null : string.Join("; ", problems);
        }
        if (IsPlayerSubject(per.Subject) ? per.Count == "energyInPlay" : per.Count == "energyAttached")
        {
            if (filter.Keys.Any(k => k != "type")) return $"a `filter` on `{per.Count}` has one key, `type`";
            var bad = FilterConverter.Split(filter["type"]).FirstOrDefault(t => !EnergyTypes.IsKnown(t));
            return bad == null ? null : $"'{bad}' is not an Energy type";
        }
        return $"`filter` only applies to a player counting `benchSize`, `boardSize`, `handSize`, `discardSize`, `deckSize` or `energyInPlay`, or a Pokemon counting `energyAttached` (got subject '{per.Subject}', count '{per.Count}')";
    }

    /// <summary>A player measure read off a given side of the table (the conditions "you have no cards in your deck", "your opponent has exactly 1 point").</summary>
    public int OfSide(ResolutionContext ctx, PlayerState side, string name) =>
        TryParameterised(name, out var measure, out var parameter) ? ParameterisedPlayerTable[measure](ctx, side, parameter) : PlayerTable[name](ctx, side);
    public int OfPlayer(ResolutionContext ctx, string subject, string name)
    {
        if (subject == BothPlayers) return name == "boardSize" ? OfSide(ctx, ctx.State.Player(ctx.ActingPlayerId), name) + OfSide(ctx, ctx.State.OpponentOf(ctx.ActingPlayerId), name) : 0;
        var side = subject == "opponent" ? ctx.State.OpponentOf(ctx.ActingPlayerId) : ctx.State.Player(ctx.ActingPlayerId);
        return PlayerTable.ContainsKey(name) || TryParameterised(name, out _, out _) ? OfSide(ctx, side, name) : 0;
    }
    public int Of(ResolutionContext ctx, CardInstance instance, string name) => Table.TryGetValue(name, out var m) ? m(ctx, instance) : 0;
}

internal static class BuiltInChecks
{
    public static IEnumerable<PredicateCheck> All(Registries reg)
    {
        // ---- Pokemon checks (also usable as query filters) ----
        yield return Mon("name", (e, p, s) => s.Def != null && Strings(p.Value).Contains(s.Def.Name), RequiresValue);
        yield return Mon("type", (e, p, s) =>
        {
            if (s.EnergyType != null) return Strings(p.Value).Contains(s.EnergyType);
            return PokemonOf(s)?.Types.Any(Strings(p.Value).Contains) == true;
        }, OneOf(EnergyTypes.All));
        // "is a Pokemon ex" (Tauros, Red, Oricorio): a Pokemon whose card name ends in " ex" (which also covers a Mega ex). No `value`; `negate` gives "is not a Pokemon ex".
        // "is a Mega Evolution Pokemon ex" (Serena, Calem): a Mega ex's card name starts with "Mega " and ends with " ex". No `value`.
        yield return Mon("isMega", (e, p, s) => PokemonOf(s) != null && s.Def != null && FilterVocabulary.IsMegaEx(s.Def.Name));
        yield return Mon("isEx", (e, p, s) => PokemonOf(s) != null && s.Def != null && s.Def.Name.EndsWith(" ex", StringComparison.Ordinal));
        // "is the Pokemon using this attack / ability": `negate` makes it "another of your Pokemon" (Dusknoir's Shadow Void).
        yield return Mon("isSource", (e, p, s) => s.Instance != null && e.SourceInstanceId != null && s.Instance.InstanceId == e.SourceInstanceId);
        yield return Mon("evolvesFrom", (e, p, s) => PokemonOf(s)?.EvolvesFrom is { } from && Strings(p.Value).Contains(from), RequiresValue); // "a card that evolves from Eevee"
        // "with N HP or less" (Lisia): the Pokemon card's printed HP. The value is a number, or the number as a string (it comes from a search `filter`).
        yield return Mon("hpAtMost", (e, p, s) => PokemonOf(s) is { } mon && (p.Value.ValueKind == JsonValueKind.Number ? p.Value.GetInt32() : int.TryParse(p.Value.GetString(), out var n) ? n : -1) is var limit && limit >= 0 && mon.Hp <= limit, RequiresValue);
        // "is an Ancient / Future / Ultra Beast Pokemon" (Professor Sada, Celesteela, the Booster Energy Capsules): the card's `tags` (data/vocabulary/tags.json). A list means any of them. A misspelt tag is refused at load, with the allowed names.
        yield return Mon("tag", (e, p, s) => PokemonOf(s)?.Tags is { } tags && Strings(p.Value).Any(tags.Contains), (p, path, errors) =>
        {
            RequiresValue(p, path, errors);
            foreach (var v in Strings(p.Value))
                if (!reg.Tags.IsKnown(v)) errors.Add($"{path}: `{p.Check}` has unknown tag '{v}' (the tags in data/vocabulary/tags.json are: {string.Join(", ", reg.Tags.Names)})");
        });
        yield return Mon("stage", (e, p, s) => PokemonOf(s)?.Stage is { } st && Strings(p.Value).Contains(st.Wire()), OneOf(new[] { "basic", "stage1", "stage2" }));
        yield return Mon("cardType", (e, p, s) => s.Def != null && ((s.Def.CardType is { } ct && Strings(p.Value).Contains(ct.Wire())) || (s.Def.Trainer?.Kind is { } k && Strings(p.Value).Contains(k.Wire()))), OneOf(new[] { "pokemon", "trainer", "item", "supporter", "stadium", "tool" }));
        yield return Mon("remainingHp", (e, p, s) =>
            s.Instance != null && PokemonOf(s) is { } mon
            && Predicates.Compare(p.Operator, e.Ctx != null ? Modifiers.RemainingHp(e.Ctx, s.Instance) : Math.Max(0, mon.Hp - s.Instance.Damage), Predicates.Number(e, p), false), Numeric(reg));
        // "has a Retreat Cost of 3 or more" (Heavy Helmet): the cost the rules use right now (printed cost, X Speed-style tags, standing modifiers), compared like `damage`.
        yield return Mon("retreatCost", (e, p, s) =>
            s.Instance != null && e.Ctx != null && PokemonOf(s) is { } mon
            && Predicates.Compare(p.Operator, Modifiers.EffectiveRetreatCost(e.Ctx, s.Instance, mon), Predicates.Number(e, p), false), Numeric(reg));
        // "has an Ability" (Team Star Grunt): the Pokemon's card has at least one Ability printed on it. Whether an effect is switching Abilities off is a different question, answered where Abilities are used.
        yield return Mon("hasAbility", (e, p, s) => PokemonOf(s) is { } mon && mon.Abilities.Count > 0);
        // "has the Psychic attack" (Psychic): one of the attacks printed on the Pokemon's card has this name (`value`: a name or a list of names, any of them).
        yield return Mon("hasAttack", (e, p, s) => PokemonOf(s) is { } mon && Strings(p.Value) is var names && mon.Attacks.Any(a => names.Contains(a.Name.English)), RequiresValue);
        yield return Mon("damage", (e, p, s) => s.Instance != null && Predicates.Compare(p.Operator, s.Instance.Damage, Predicates.Number(e, p), false), Numeric(reg));
        yield return Mon("energyAttached", (e, p, s) =>
        {
            if (s.Instance == null) return false;
            int n = p.EnergyType == null ? s.Instance.AttachedEnergy.Count : s.Instance.AttachedEnergy.Count(x => x == p.EnergyType);
            return Predicates.Compare(p.Operator, n, Predicates.Number(e, p), false);
        }, Numeric(reg));
        yield return Mon("energyAttachedBeyondCost", (e, p, s) =>
        {
            if (s.Instance == null) return false;
            int specificCostForType = e.AttackCost?.Count(c => c == p.EnergyType) ?? 0;
            int attachedOfType = s.Instance.AttachedEnergy.Count(x => x == p.EnergyType);
            int beyond = Math.Max(0, attachedOfType - specificCostForType);
            return Predicates.Compare(p.Operator, beyond, Predicates.Number(e, p), unknownOperatorResult: true); // pre-schema: unknown operator passed
        }, Numeric(reg));

        // "is Poisoned", "is affected by a Special Condition": value = a status, a list of statuses (any of them), or "any".
        yield return Mon("status", (e, p, s) =>
        {
            if (s.Instance == null) return false;
            var wanted = Strings(p.Value);
            return wanted.Contains("any") ? s.Instance.StatusConditions.Count > 0 : s.Instance.StatusConditions.Any(c => wanted.Contains(c.Camel()));
        }, OneOf(StatusConditionNames.All.Append("any")));
        // "has a Pokemon Tool attached" (no value), or "has <name> attached" (value = tool names).
        yield return Mon("toolAttached", (e, p, s) =>
        {
            if (s.Instance == null || s.Instance.AttachedTools.Count == 0) return false;
            var names = Strings(p.Value);
            if (names.Count == 0) return true;
            return e.Ctx != null && s.Instance.AttachedTools.Any(t => e.Ctx.CardDB.Has(t.DefinitionKey) && names.Contains(e.Ctx.CardDB.Get(t.DefinitionKey).Name));
        });
        // "can hold another Pokemon Tool": fewer attached than it may hold (Modifiers.ToolCapacity; the filter a Tool is attached by).
        yield return Mon("toolSlotFree", (e, p, s) => s.Instance != null && s.Instance.AttachedTools.Count < (e.Ctx != null ? Modifiers.ToolCapacity(e.Ctx, s.Instance) : e.ToolCapacity?.Invoke(s.Instance) ?? 1));
        // "is in the Active Spot" / "is on the Bench".
        yield return Mon("zone", (e, p, s) =>
        {
            if (s.Instance == null || e.Ctx == null) return false;
            var owner = e.Ctx.State.Player(s.Instance.OwnerId);
            string where = owner.Active?.InstanceId == s.Instance.InstanceId ? "active" : owner.Bench.Any(b => b.InstanceId == s.Instance.InstanceId) ? "bench" : "";
            return Strings(p.Value).Contains(where);
        }, (p, path, errors) =>
        {
            if (Strings(p.Value).Count == 0 || Strings(p.Value).Any(v => v is not ("active" or "bench"))) errors.Add($"{path}: `zone` needs a `value` of 'active' and/or 'bench'");
        });
        // "this Pokemon has not been damaged by an attack since it came into play" (Mimikyu ex's Disguise: the FIRST hit is prevented).
        yield return Mon("notYetDamagedByAttack", (e, p, s) => s.Instance != null && s.Instance.AttackHitsTaken == 0);
        // "evolved during this turn" (Jolteon) / "evolved from Poliwhirl during this turn" (Politoed, Weavile, Dudunsparce): `value` optionally names the card it evolved from.
        yield return Mon("evolvedThisTurn", (e, p, s) =>
        {
            if (s.Instance == null || e.Ctx == null || s.Instance.TurnEvolved != e.Ctx.State.TurnNumber) return false;
            var names = Strings(p.Value);
            if (names.Count == 0) return true;
            return s.Instance.Under.Count >= 1 && e.Ctx.CardDB.Has(s.Instance.Under[^1].DefinitionKey) && names.Contains(e.Ctx.CardDB.Get(s.Instance.Under[^1].DefinitionKey).Name);
        });
        // "the first time this Pokemon has used an attack after coming into play" (Iron Bundle ex, Flutter Mane ex): true while the attack being used is its first. Only means something inside an attack.
        yield return Mon("firstAttackSincePlayed", (e, p, s) => s.Instance != null && s.Instance.AttacksUsed <= 1);
        // "was damaged by an attack during your opponent's last turn while it was in the Active Spot" (Wobbuffet).
        yield return Mon("damagedByAttackLastTurn", (e, p, s) => s.Instance != null && e.Ctx != null && s.Instance.DamagedByAttackOnTurn == e.Ctx.State.TurnNumber - 1);
        // "put into play this turn" (Quick-Grow Extract: "or on a Pokemon that was put into play this turn"); `negate` for "was not".
        yield return Mon("playedThisTurn", (e, p, s) => s.Instance != null && e.Ctx != null && s.Instance.TurnPlayed == e.Ctx.State.TurnNumber);
        // "has a card in your hand it could evolve from right now" (Rare Candy): a card in the hand that evolves from it (`value: "skipStage"`: from the Stage 1 that evolves from it), and the
        // ruleset's evolution timing rules (not on your first turn, not the turn it was played, not twice in a turn) allow it.
        yield return Mon("evolutionInHand", (e, p, s) => s.Instance != null && e.Ctx != null && e.Ctx.State.Player(s.Instance.OwnerId) is var owner
            && PokemonEffects.EvolutionsInHand(e.Ctx, owner, s.Instance, Strings(p.Value).Contains("skipStage")).Count > 0 && e.Ctx.Engine.CanEvolveNow(s.Instance, owner));
        // "moved from your Bench to the Active Spot this turn" (Golisopod).
        yield return Mon("movedToActiveThisTurn", (e, p, s) => s.Instance != null && e.Ctx != null && s.Instance.MovedToActiveOnTurn == e.Ctx.State.TurnNumber);

        // ---- Player checks ----
        // Turns this player has taken, including the current one: 1 on their very first turn (Wimpod).
        yield return Side("turnsTaken", (e, p, s) => e.Player != null && Predicates.Compare(p.Operator, e.Player.TurnsTaken, Predicates.Number(e, p), false), Numeric(reg));
        // "if you have no cards in your deck", "if your opponent has exactly 2 points", "if you have 3 or more cards in your hand": a player measure compared with a number. The
        // check is named like the measure (handSize, deckSize, discardSize, benchSize, points, pointsNeeded); `subject` is "player" or "opponent", `operator` and `value` as for `damage`.
        foreach (var measure in new[] { "handSize", "deckSize", "discardSize", "benchSize", "points", "pointsNeeded", "distinctTypes", "energyTypesInPlay" })
        {
            var name = measure;
            yield return Side(name, (e, p, s) => e.Player != null && e.Ctx != null && Predicates.Compare(p.Operator, reg.Measures.OfSide(e.Ctx, e.Player, name), Predicates.Number(e, p), false), Numeric(reg));
        }
        // "If you have 5 or more [P] Energy in play" (Galarian Rapidash): the Energy on all of the side's Pokemon, of the type `energyType` names (all of it without one), compared like `energyAttached`.
        yield return Side("energyInPlay", (e, p, s) => e.Player != null && Predicates.Compare(p.Operator,
            e.Player.AllBoardPokemon().Sum(i => p.EnergyType == null ? i.AttachedEnergy.Count : i.AttachedEnergy.Count(x => x == p.EnergyType)), Predicates.Number(e, p), false), Numeric(reg));
        // "If a Stadium is in play" (Mega Mewtwo X ex's Dual Impact). `value` omitted: any Stadium, whoever played it (there is one Stadium slot, shared by both players);
        // "own": a Stadium played by the subject side ("if your opponent has a Stadium in play": subject "opponent"); false: NO Stadium is in play.
        yield return Side("stadiumInPlay", (e, p, s) =>
        {
            var stadium = e.Ctx?.State.StadiumInPlay;
            if (p.Value.ValueKind == JsonValueKind.False) return stadium == null;
            if (stadium == null) return false;
            return Strings(p.Value).Contains("own") ? e.Player != null && stadium.OwnerId == e.Player.PlayerId : true;
        }, (p, path, errors) =>
        {
            bool ok = p.Value.ValueKind switch
            {
                JsonValueKind.Undefined or JsonValueKind.Null or JsonValueKind.True or JsonValueKind.False => true,
                JsonValueKind.String => p.Value.GetString() is "own" or "any",
                _ => false,
            };
            if (!ok)
                errors.Add($"{path}: `stadiumInPlay` takes no `value` (any Stadium), \"own\" (a Stadium that side played) or false (no Stadium in play)");
            if (p.Operator != null) errors.Add($"{path}: `stadiumInPlay` takes no `operator`");
        });
        // "if you played a Supporter card from your hand during this turn" (Silvally): omit `value`/true = played one, false = did not. The counter is only reset when that
        // player's next turn starts, so it is stale during the opponent's turn: the check is only true on the side's own turn.
        yield return Side("supporterPlayedThisTurn", (e, p, s) =>
        {
            bool played = e.Player != null && e.Ctx != null && e.Ctx.State.ActivePlayerId == e.Player.PlayerId && e.Player.SupportersPlayedThisTurn > 0;
            return played == (p.Value.ValueKind != JsonValueKind.False);
        }, (p, path, errors) =>
        {
            if (p.Value.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null or JsonValueKind.True or JsonValueKind.False))
                errors.Add($"{path}: `supporterPlayedThisTurn` is a yes/no check: omit `value` (a Supporter was played this turn) or write \"value\": false (none was)");
            if (p.Operator != null) errors.Add($"{path}: `supporterPlayedThisTurn` takes no `operator`");
        });
        // "if you have Arceus or Arceus ex in play": value = Pokemon names; true if the side has at least one of them on the board.
        yield return Side("pokemonInPlay", (e, p, s) =>
            e.Player != null && e.Ctx != null && e.Player.AllBoardPokemon().Any(i => Strings(p.Value).Contains(e.Ctx.CardDB.Get(i.DefinitionKey).Name)), RequiresValue);
        // "if you have any Unown in play with an Ability other than GUARD" (Unown): value = Pokemon names; true if the side has one of them in play whose Ability has another name than every Ability of the
        // Pokemon that asks. What is printed on the cards counts, so two of these never wait for each other.
        yield return Side("pokemonWithOtherAbilityInPlay", (e, p, s) =>
        {
            if (e.Player == null || e.Ctx == null || e.SourceInstanceId == null || EffectToolkit.FindOnBoard(e.Ctx, e.SourceInstanceId) is not { } asking) return false;
            List<string> AbilitiesOf(CardInstance i) => e.Ctx.CardDB.Get(i.DefinitionKey).InPlayPokemon?.Abilities.Select(a => a.Name.English).ToList() ?? new();
            var own = AbilitiesOf(asking);
            return e.Player.AllBoardPokemon().Any(i => Strings(p.Value).Contains(e.Ctx.CardDB.Get(i.DefinitionKey).Name) && AbilitiesOf(i).Any(a => !own.Contains(a)));
        }, RequiresValue);
        // "if any of your Pokemon were Knocked Out by damage from an attack during your opponent's last turn" (Marshadow).
        yield return Side("knockedOutLastTurn", (e, p, s) =>
            e.Player != null && e.Ctx != null && e.Player.KnockedOutByAttackOnTurn is { } t && t == e.Ctx.State.TurnNumber - 1
            && (Strings(p.Value).Count == 0 || e.Player.KnockedOutByAttackTypes.Any(ty => Strings(p.Value).Contains(ty))));
        // "if 1 of your Pokemon used Sweets Relay during your last turn": `value` = attack names. The player's last turn is two turns back (turns are numbered across both players).
        yield return Side("usedAttackLastTurn", (e, p, s) =>
            e.Player != null && e.Ctx != null && Strings(p.Value).Any(n => e.Player.AttackUseTurns.TryGetValue(n.ToLowerInvariant(), out var turns) && turns.Contains(e.Ctx.State.TurnNumber - 2)), RequiresValue);

        // ---- Result checks (about an earlier effect, named by `ref`) ----
        // "if that coin flip succeeded": a FlipCoins is `triggered` when its success criterion held - at least one heads, or every coin heads with `mode: "all"`. `value` is
        // omitted / true (it must have) or false (it must NOT have). A flip that never ran (its own `condition` failed) has not triggered.
        yield return new PredicateCheck
        {
            Name = "triggered", Subject = CheckSubject.Result, Reads = ResultKinds.Verdict,
            Evaluate = (e, p, s) =>
            {
                bool triggered = p.Ref != null && e.Ctx != null && e.Ctx.Results.TryGetValue(p.Ref, out var result) && result.Triggered == true;
                return triggered == (p.Value.ValueKind != JsonValueKind.False);
            },
            Validate = (p, path, errors) =>
            {
                if (p.Value.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null or JsonValueKind.True or JsonValueKind.False))
                    errors.Add($"{path}: `triggered` is a yes/no check: omit `value` (the flip must have succeeded) or write \"value\": false (it must not have)");
                if (p.Operator != null) errors.Add($"{path}: `triggered` takes no `operator`");
            },
        };

        // "if that effect actually ran" (it was not skipped by its own `condition`, and did not report EffectResult.DidNothing - a Switch with nobody to switch in): `value: false` for "if it did not".
        yield return new PredicateCheck
        {
            Name = "ran", Subject = CheckSubject.Result, Reads = ResultKinds.None,
            Evaluate = (e, p, s) => (p.Ref != null && e.Ctx != null && e.Ctx.Results.TryGetValue(p.Ref, out var result) && result.Ran == true) == (p.Value.ValueKind != JsonValueKind.False),
            Validate = YesNo("ran"),
        };
        // "if you chose a Pokemon" / "if anything was selected": the effect's selection still has a member NOW (a Pokemon that has since left the zone it was chosen from does not count).
        yield return new PredicateCheck
        {
            Name = "selected", Subject = CheckSubject.Result, Reads = ResultKinds.Targets,
            Evaluate = (e, p, s) =>
            {
                bool any = p.Ref != null && e.Ctx != null && e.Ctx.Results.TryGetValue(p.Ref, out var result)
                           && !TargetSelector.Revalidate(result, EffectToolkit.EnvOf(e.Ctx)).IsEmpty;
                return any == (p.Value.ValueKind != JsonValueKind.False);
            },
            Validate = YesNo("selected"),
        };
        // "if you discarded at least 1": the number an earlier effect produced, compared with a number (or another result): {"check": "resultCount", "ref": "d", "operator": ">=", "value": 1}.
        yield return new PredicateCheck
        {
            Name = "resultCount", Subject = CheckSubject.Result, Reads = ResultKinds.Count,
            Evaluate = (e, p, s) => p.Ref != null && e.Ctx != null && Predicates.Compare(p.Operator, EffectToolkit.ProducedBy(e.Ctx, p.Ref, "count"), Predicates.Number(e, p), false),
            Validate = Numeric(reg),
        };

        // ---- Attack checks ----
        // "If your opponent's Pokemon is Knocked Out by damage from this attack" (Rampardos). Only true once the attack's damage has been dealt.
        yield return new PredicateCheck
        {
            Name = "defenderKnockedOut", Subject = CheckSubject.Attack,
            Evaluate = (e, p, s) => e.Ctx?.Outcome.DefenderKnockedOut == true,
        };

        // ---- Event checks (inside a Reaction) ----
        yield return new PredicateCheck
        {
            Name = "eventKnockedOut", Subject = CheckSubject.Event,
            Evaluate = (e, p, s) => e.Ctx?.TriggerEvent?.KnockedOut == true,
        };
        // "...Knocked Out by damage from an attack from your opponent's Pokemon" (Rescue Scarf): the knockedOut event names the attacker only when an opponent's attack damage did it (not Poison, not recoil, not a Burn).
        yield return new PredicateCheck
        {
            Name = "eventByAttack", Subject = CheckSubject.Event,
            Evaluate = (e, p, s) => e.Ctx?.TriggerEvent is { KnockedOut: true, SourceInstanceId: not null },
        };
        // Whose turn a turn-boundary event belongs to, from the holder's side: "At the end of YOUR turn" is `own`, "At the end of your opponent's turn" is `opponent`. (Leave it out for "each turn".)
        yield return new PredicateCheck
        {
            Name = "eventTurn", Subject = CheckSubject.Event,
            Evaluate = (e, p, s) => e.Ctx?.TriggerEvent?.TurnPlayerId is { } turn
                && Strings(p.Value).Any(v => v == "own" ? turn == e.Ctx.ActingPlayerId : v == "opponent" && turn != e.Ctx.ActingPlayerId),
            Validate = OneOf(new[] { "own", "opponent" }),
        };
        // Where the Pokemon that caused the event was: "if your opponent's ACTIVE Pokemon is Knocked Out ..." (Iris). For knockedOutOpponent that Pokemon is the one Knocked Out.
        yield return new PredicateCheck
        {
            Name = "eventSourceZone", Subject = CheckSubject.Event,
            Evaluate = (e, p, s) =>
            {
                if (e.Ctx?.TriggerEvent?.SourceInstanceId is not { } id) return false;
                foreach (var owner in e.Ctx.State.Players.Values)
                {
                    if (owner.Active?.InstanceId == id) return Strings(p.Value).Contains("active");
                    if (owner.Bench.Any(b => b.InstanceId == id)) return Strings(p.Value).Contains("bench");
                }
                return false;
            },
            Validate = OneOf(new[] { "active", "bench" }),
        };
        // The damage of the event that triggered a Reaction, after Weakness and every modifier, compared like any number: for `damaged`, what was actually put on the Pokemon
        // ("takes 120 or more damage from an attack", Giant Bomb); for `damageIncoming`, what it is about to deal, the number `ReduceDamage` lowers ("if that damage is 40 or less", Harden).
        yield return new PredicateCheck
        {
            Name = "eventDamage", Subject = CheckSubject.Event,
            Evaluate = (e, p, s) => e.Ctx?.TriggerEvent is { } ev && Predicates.Compare(p.Operator, ev.Amount, Predicates.Number(e, p), false),
            Validate = Numeric(reg),
        };
        // "... damage done to this Pokemon by attacks from Basic Pokemon" (Carracosta): the stage of the Pokemon that caused the event (the attacker, for damageIncoming), as its top card says now.
        yield return new PredicateCheck
        {
            Name = "eventSourceStage", Subject = CheckSubject.Event,
            Evaluate = (e, p, s) =>
            {
                if (e.Ctx?.TriggerEvent?.SourceInstanceId is not { } id) return false;
                var source = e.Ctx.State.OnBoard(id);
                return source != null && e.Ctx.CardDB.Get(source.DefinitionKey).InPlayPokemon is { } mon && Strings(p.Value).Contains(mon.Stage.Wire());
            },
            Validate = OneOf(new[] { "basic", "stage1", "stage2" }),
        };
        yield return new PredicateCheck
        {
            Name = "eventEnergyType", Subject = CheckSubject.Event,
            Evaluate = (e, p, s) => e.Ctx?.TriggerEvent?.EnergyType is { } t && Strings(p.Value).Contains(t),
            Validate = OneOf(EnergyTypes.All),
        };
    }

    private static PredicateCheck Mon(string name, Func<PredicateEnv, Predicate, PredicateSubject, bool> evaluate, Action<Predicate, string, List<string>>? validate = null) =>
        new() { Name = name, Subject = CheckSubject.Pokemon, Evaluate = evaluate, Validate = validate };

    private static PredicateCheck Side(string name, Func<PredicateEnv, Predicate, PredicateSubject, bool> evaluate, Action<Predicate, string, List<string>>? validate = null) =>
        new() { Name = name, Subject = CheckSubject.Player, Evaluate = evaluate, Validate = validate };

    /// <summary>A check whose `value` is one name or a list of names from a closed vocabulary: a misspelling ("watr") would load and never match, so it is refused at load.</summary>
    private static Action<Predicate, string, List<string>> OneOf(IEnumerable<string> vocabulary)
    {
        var allowed = vocabulary.ToHashSet();
        return (p, path, errors) =>
        {
            RequiresValue(p, path, errors);
            foreach (var v in Strings(p.Value))
                if (!allowed.Contains(v)) errors.Add($"{path}: `{p.Check}` has unknown value '{v}' (one of: {string.Join(", ", allowed.OrderBy(a => a, StringComparer.Ordinal))})");
            if (p.EnergyType != null && !EnergyTypes.IsKnown(p.EnergyType)) errors.Add($"{path}: unknown energyType '{p.EnergyType}'");
        };
    }

    /// <summary>A yes/no result check: `value` omitted or true (it must hold) or false (it must not); no `operator`.</summary>
    private static Action<Predicate, string, List<string>> YesNo(string name) => (p, path, errors) =>
    {
        if (p.Value.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null or JsonValueKind.True or JsonValueKind.False))
            errors.Add($"{path}: `{name}` is a yes/no check: omit `value` or write \"value\": false for the opposite");
        if (p.Operator != null) errors.Add($"{path}: `{name}` takes no `operator`");
    };

    private static void RequiresValue(Predicate p, string path, List<string> errors)
    {
        if (p.Value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) errors.Add($"{path}: `{p.Check}` needs a `value`");
    }

    private static Action<Predicate, string, List<string>> Numeric(Registries reg) => (p, path, errors) =>
    {
        bool numeric = p.Value.ValueKind == JsonValueKind.Number
                       || (p.Value.ValueKind == JsonValueKind.Object && p.Value.TryGetProperty("count", out var c) && c.ValueKind == JsonValueKind.String
                           && reg.Measures.IsKnownFor(p.Value.TryGetProperty("subject", out var who) && who.ValueKind == JsonValueKind.String ? who.GetString() : null, c.GetString()))
                       || (p.Value.ValueKind == JsonValueKind.Object && p.Value.TryGetProperty("ref", out var r) && r.ValueKind == JsonValueKind.String);
        if (!numeric) errors.Add($"{path}: `{p.Check}` needs a numeric `value` (or a measure: {{\"subject\": ..., \"count\": one of {string.Join(", ", reg.Measures.Names)}}}, of a player with a player's count, or an earlier result: {{\"ref\": id, \"of\": \"count\"}})");
        if (p.Operator is not (null or "==" or "!=" or ">" or ">=" or "<" or "<=")) errors.Add($"{path}: unknown operator '{p.Operator}'");
        if (p.EnergyType != null && !EnergyTypes.IsKnown(p.EnergyType)) errors.Add($"{path}: unknown energyType '{p.EnergyType}'");
    };

    private static PokemonDefinition? PokemonOf(PredicateSubject s) => s.InPlay ? s.Def?.InPlayPokemon : s.Def?.Pokemon;

    internal static List<string> Strings(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.String => new List<string> { v.GetString() ?? "" },
        JsonValueKind.Array => v.EnumerateArray().Select(e => e.GetString() ?? "").ToList(),
        _ => new List<string>(),
    };
}
