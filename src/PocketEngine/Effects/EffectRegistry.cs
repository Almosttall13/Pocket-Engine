using PocketEngine.Model;

namespace PocketEngine.Effects;

/// <summary>
/// WHEN, inside an attack, a primitive participates. The engine asks the registry instead of comparing effect type names,
/// so a new primitive that needs special timing declares it here and RulesEngine.Attack never learns its name.
/// </summary>
public enum AttackPhase
{
    /// <summary>The default: runs in authored order, after the attack's base damage has been dealt.</summary>
    Immediate,

    /// <summary>
    /// Must run BEFORE any of the attack's damage is computed, because it decides whether/how much damage is dealt at all
    /// (Moltres: "flip a coin, if tails this attack does nothing"). By the time an Immediate effect runs, a lethal hit may
    /// already have caused a knockout - far too late to undo. A pre-damage effect may not pause (nothing has happened yet to resume into).
    /// </summary>
    PreDamage,

    /// <summary>
    /// Contributes a number to the attack's base damage total instead of running as a separate step (Alakazam: +30 per Energy;
    /// Blastoise's conditional +60). Folding it into the ONE damage application matters whenever the base damage alone would already be
    /// lethal: applied as a second hit, the target would be knocked out before the bonus was ever computed.
    /// </summary>
    DamageBonus,
}

/// <summary>
/// What an effect `id` can expose to later effects (targeting-schema section 10): the Pokemon / cards it selected, a number (heads flipped, Energy moved, cards
/// drawn), and - for FlipCoins - whether its success criterion held. A primitive DECLARES which it produces (<see cref="EffectPrimitive.Produces"/>) so the loader
/// can refuse a reference that asks for something its producer never records (`{"ref": "healed", "of": "count"}` on a Heal), instead of silently reading 0.
/// </summary>
[Flags]
public enum ResultKinds
{
    None = 0,
    /// <summary>The selection the effect resolved (`{"ref": id, "of": "target"}`, a condition `subject`, MoveEnergy's `source`).</summary>
    Targets = 1,
    /// <summary>A number (`{"ref": id, "of": "count"}`).</summary>
    Count = 2,
    /// <summary>A coin flip's verdict (`{"ref": id, "of": "triggered"}`, the `triggered` condition).</summary>
    Verdict = 4,
    /// <summary>Not declared: the loader cannot say what is produced, so it accepts any reference (primitives registered from outside that have not opted in).</summary>
    Any = Targets | Count | Verdict,
}

/// <summary>What a copying effect copies.</summary>
public enum CopyKind { None, Attack, Supporter }

/// <summary>
/// The contract every effect primitive registers under. A primitive is a name plus what it does - and, optionally, the answers to the
/// few questions the rest of the engine needs to ask about ANY effect. Everything except <see cref="Type"/> and <see cref="Execute"/>
/// is optional; a primitive that opts into nothing behaves exactly like a plain, immediate, non-passive effect.
///
/// To add a primitive: write the `(ResolutionContext, EffectData) -> EffectResult` method, then register one descriptor
/// (see BuiltInPrimitives, or EffectRegistry.Register from your own code). Nothing else in the engine needs to change:
///   - Execute       resolves targets through EffectToolkit's shared resolvers, so pause/resume, `id`/`ref` results and
///                   EffectPrevention all work without the primitive knowing about them.
///   - PhaseOf       (optional) says when it participates in an attack (default Immediate).
///   - DamageBonus   (optional, with PhaseOf = DamageBonus) the number it adds to the attack's damage total.
///   - PassiveChannel (optional) opts the primitive into passive abilities by naming the modifier channel it feeds.
///   - Validate      (optional) load-time checks of this primitive's own fields, reported with the card key and effect path.
///   - MayPause      (optional) set it if the primitive can ask for a player decision; see the pause contract in docs/effect-contract.md.
/// </summary>
public sealed class EffectPrimitive
{
    public required string Type { get; init; }
    public required Func<ResolutionContext, EffectData, EffectResult> Execute { get; init; }

    /// <summary>When this specific effect participates in an attack. A function of the effect, not just its type, because it can depend on the effect's own fields (an `instant` DamageModifier folds into damage; a timed one is registered as a tag).</summary>
    public Func<EffectData, AttackPhase>? PhaseOf { get; init; }

    /// <summary>For PhaseOf == DamageBonus: the number this effect adds to the attack's damage. (context, effect, the attack's Energy cost) -> bonus. Pure: it must not mutate state.</summary>
    public Func<ResolutionContext, EffectData, List<string>?, int>? DamageBonus { get; init; }

    /// <summary>
    /// Non-null means this primitive may appear in a `passive` ability: which <see cref="ModifierChannel"/> the effect feeds (null = "not this
    /// shape", e.g. an unsupported direction). Passive effects are never executed - they are read live by Modifiers whenever the channel is consulted.
    /// </summary>
    public Func<EffectData, ModifierChannel?>? PassiveChannel { get; init; }

    /// <summary>
    /// When a passive effect's `target` is not simply "self" (Aerodactyl's denial binds the OPPONENT), the primitive says what it accepts:
    /// returns an error message, or null if the target is fine. Without this the loader requires a passive effect's target to be omitted or "self".
    /// </summary>
    public Func<EffectData, string?>? PassiveTargetError { get; init; }

    /// <summary>True for a primitive that only makes sense as a standing (`passive`) ability: it is read, never run. The loader rejects it anywhere else instead of letting it silently do nothing.</summary>
    public bool PassiveOnly { get; init; }

    /// <summary>
    /// True for a primitive that ends the turn once what it stands in is done: a played Trainer, resolved and discarded (Kiawe: "Your turn ends"), or a once-each-turn Ability (Giratina ex: "If you use
    /// this Ability, your turn ends"). It marks the list; the follow-up acts on it (<see cref="EffectRegistry.EndsTurn"/>). The loader allows it only as the LAST top-level effect of a Supporter, an Item
    /// or a Pokemon's once-each-turn Ability that the player activates.
    /// </summary>
    public bool EndsTurn { get; init; }

    /// <summary>
    /// Optional: "could this effect do anything right now?". Asked ONLY about the effects of a Trainer card or an Ability when deciding whether it may be played /
    /// activated (never about an attack's effects - an attack is allowed to whiff on its secondary effect). A card whose whole point cannot be carried out (Dawn
    /// with no Benched Pokemon holding Energy) is then not playable. Must be a pure question about the state.
    /// </summary>
    public Func<ResolutionContext, EffectData, bool>? CanResolve { get; init; }

    /// <summary>
    /// True if the primitive reads its own `condition` and the generic gate must leave it alone: a DamageModifier folds its condition into the damage it adds
    /// (with the attack's cost), and a Reaction's condition is not about the moment it is granted but about the event it will answer.
    /// For everything else the engine skips the effect when its `condition` does not hold, so no primitive has to remember to check it.
    /// </summary>
    public bool OwnsCondition { get; init; }

    /// <summary>True if the effect must say how long it lasts. Outside a passive ability an omitted `duration` would silently mean "this turn", which for a standing effect is almost never what the card says.</summary>
    public bool RequiresDuration { get; init; }

    /// <summary>
    /// True if <see cref="Execute"/> may return <see cref="EffectResult.Pause"/> - ask a player for a decision before it can finish. Declaring it is a promise to
    /// follow the PAUSE CONTRACT (docs/effect-contract.md): when it pauses it has changed nothing, emitted nothing and drawn no randomness, so the engine can
    /// answer the choice and re-run the effect from the start with exactly the result it would have had if the answer had been known up front.
    /// The runner throws if a primitive that did not declare this returns a pause, so a forgotten flag fails loudly the first time it matters.
    /// </summary>
    public bool MayPause { get; init; }

    /// <summary>
    /// True for Choose ("Choose 1: ① ... ②"): the effect carries `options` (effect lists), one of which the player picks. The pick is recorded and the option's effects run as soon as the list
    /// that asked is over, in a frame of their own - so it must be the LAST effect of a Supporter's or Item's list (the loader checks), and an option may itself ask the player to choose.
    /// </summary>
    public bool ChoosesOption { get; init; }

    /// <summary>
    /// Says whether this effect, as written, can ask a player something BEYOND what its `target` / `destination` selections already say (Search always may; so may a
    /// player-chosen Energy distribution). Used to reject such an effect where the engine cannot pause - see <see cref="PauseAnalysis"/>. Leave it null if the only
    /// decisions are the target's.
    /// </summary>
    public Func<EffectData, bool>? AsksPlayer { get; init; }

    /// <summary>
    /// Which kinds of result this primitive can leave under its `id`. Null (not declared) means "unknown": the loader then accepts any reference to it, exactly as it
    /// did before this existed. Every built-in declares it, and a test runs real games and fails if a primitive records a kind it did not declare.
    /// </summary>
    public ResultKinds? Produces { get; init; }

    /// <summary>True if this primitive may write its `source` as a reference to an earlier result (`{"ref": id, "of": "target"}`) instead of a keyword (MoveEnergy). Anywhere else a reference `source` is refused at load.</summary>
    public bool SourceMayBeReference { get; init; }

    /// <summary>
    /// True if this primitive reads its legacy `filter` map as checks about a Pokemon (AttachEnergy's recipients, MoveEnergy's sources, EnergyMultiplier's holders): each key becomes a Pokemon predicate when the effect runs.
    /// The loader checks every key against the predicate registry, so a key it does not know (`"category"`) is refused at load instead of faulting the game when the card is played.
    /// </summary>
    public bool FilterIsPokemonChecks { get; init; }

    /// <summary>
    /// What this primitive copies from another card, if it does ("use that attack as this attack", "use the effect of that Supporter"). Copying effects are never themselves on offer
    /// to be copied: a chain of copies has no end. <see cref="CopyKind.None"/> for every other primitive.
    /// </summary>
    public CopyKind Copies { get; init; }

    /// <summary>True for the primitive that has the attack used a second time (RepeatAttack). The second use deals only its own damage, so the loader wants it to be the attack's one effect, where nothing else is lost.</summary>
    public bool RepeatsAttack { get; init; }

    /// <summary>True for the primitive that grants a Reaction: its `condition` and `then` answer an EVENT (a damage hit, a knockout), so they may read the event, and a saved one must be this primitive.</summary>
    public bool IsReaction { get; init; }

    /// <summary>
    /// Non-null means this primitive changes the outcome of the event a Reaction answers (reduce the damage, survive the knockout), and names the Reaction events it can change.
    /// The loader refuses it outside a Reaction on one of them.
    /// </summary>
    public string[]? AnswersEvents { get; init; }

    /// <summary>
    /// True when this effect, as written, is a TIMED tag that reads an `appliesWhen` later about the Pokemon it is read for (a timed DamageModifier or attack-cost CostModifier).
    /// Without it an `appliesWhen` is only legal on a passive effect. A function of the effect, because it depends on the effect's own fields.
    /// </summary>
    public Func<EffectData, bool>? CarriesAppliesWhen { get; init; }
    /// <summary>True for a primitive whose `per` may count on the Pokemon it hits (<see cref="EffectPer.TargetSubject"/>: Damage); the loader refuses that subject on any other.</summary>
    public bool CountsOnTarget { get; init; }
    /// <summary>True for a primitive that checks its own `distribution` / `pool` (MoveEnergy: the pool is "all" or a number), so the generic "playerChoice needs a numeric pool" check leaves it alone.</summary>
    public bool ValidatesOwnPool { get; init; }

    /// <summary>
    /// A sentence when this effect, as written, would need a second player decision after a first (which the pause contract forbids), or null when it is fine. See
    /// <see cref="PauseAnalysis"/>; the primitive that can ask two things in a row says so itself.
    /// </summary>
    public Func<EffectData, string?>? DependentChoices { get; init; }

    /// <summary>Appends a message for every problem in this effect's own fields. `path` already names the card and effect ("A1:A1-140/dig.effects[0](EffectPrevention)").</summary>
    public Action<EffectData, string, List<string>>? Validate { get; init; }

    /// <summary>
    /// The JSON names of the <see cref="EffectData"/> fields this primitive reads, besides <see cref="EffectFields.Common"/> (`type`, `id`, `condition`). The loader refuses any other field set on
    /// the effect. <c>null</c> means "not audited": any field loads (the default, so a primitive registered from outside the engine, or built by hand in a test, behaves as before). An empty array
    /// means the primitive reads no field at all. <see cref="EffectRegistry.Replace"/> takes the replacement's `Reads` as it stands: a replacement that leaves it out is unaudited.
    /// </summary>
    public string[]? Reads { get; init; }

    /// <summary>
    /// Where and how this primitive appears in the pause table of docs/engine/effect-contract.md (generated; see <see cref="PauseDocs"/>): its position in the table, what it asks a player when it
    /// pauses, and an optional note printed after its name. Primitives with the same `Asks` that are next to each other share a row; a primitive that never pauses has no `Asks` and goes in the
    /// "never pauses" row. `Asks` is set exactly when <see cref="MayPause"/> is (DocsTests). A primitive registered from outside the engine may leave this null: it is then not part of the page.
    /// </summary>
    public PauseDocEntry? PauseDoc { get; init; }
}

/// <summary>A primitive's entry in the generated pause table: its place (<paramref name="Order"/>, ascending across the whole table), what it asks (null: never pauses) and a note shown after its name.</summary>
public sealed record PauseDocEntry(int Order, string? Asks = null, string? Note = null);

/// <summary>
/// The one table of effect primitives. Populated with the built-ins on first use; anything can add more via <see cref="Register"/>.
/// The loader (EffectListValidator) rejects an unknown `type` at LOAD time, so a typo such as "damage" for "Damage" fails with the card key
/// instead of surfacing as an exception in the middle of a game.
/// </summary>
public sealed class EffectRegistry
{
    /// <summary>Never changed once it can be read: a registration puts a changed copy in its place, so the readers (every rule check of every simulated game, on any thread) need no lock.</summary>
    private volatile Dictionary<string, EffectPrimitive> Primitives;
    private readonly object Gate = new();

    /// <summary>Counts Register and Replace calls, so a cache built from the primitives (<see cref="CardDatabase.StandingChannels"/>) knows when it is stale.</summary>
    internal int Version => Volatile.Read(ref _version);
    private int _version;

    internal EffectRegistry(IEnumerable<EffectPrimitive> builtIns)
    {
        var primitives = new Dictionary<string, EffectPrimitive>(StringComparer.Ordinal);
        foreach (var primitive in builtIns) primitives[primitive.Type] = primitive;
        Primitives = primitives;
        _version = 1;
    }

    /// <summary>
    /// Adds a primitive. Type names are case-sensitive, like every other string in the schema. A name that is already taken - by a built-in or by an earlier registration - is
    /// refused: replacing "Damage" by accident would change every card that uses it, with nothing to say so. To replace one on purpose, call <see cref="Replace"/>.
    /// </summary>
    public void Register(EffectPrimitive primitive)
    {
        lock (Gate)
        {
            var changed = new Dictionary<string, EffectPrimitive>(Primitives, StringComparer.Ordinal);
            if (!changed.TryAdd(primitive.Type, primitive))
                throw new InvalidOperationException($"An effect primitive named '{primitive.Type}' is already registered; Register adds new ones. Use Replace to override it on purpose.");
            Primitives = changed;
            Interlocked.Increment(ref _version);
        }
    }

    /// <summary>Replaces the primitive of the same name, which must exist. The explicit way to override a built-in.</summary>
    public void Replace(EffectPrimitive primitive)
    {
        lock (Gate)
        {
            if (!Primitives.ContainsKey(primitive.Type)) throw new InvalidOperationException($"No effect primitive named '{primitive.Type}' is registered to replace; use Register to add one.");
            Primitives = new Dictionary<string, EffectPrimitive>(Primitives, StringComparer.Ordinal) { [primitive.Type] = primitive };
            Interlocked.Increment(ref _version);
        }
    }

    /// <summary>A snapshot of every registered primitive, for callers that need them all: the generated tables, the pause order, the field and passive-channel lookups and the tests that audit them.</summary>
    public IReadOnlyList<EffectPrimitive> All => Primitives.Values.ToList();

    public bool TryGet(string type, out EffectPrimitive primitive) => Primitives.TryGetValue(type, out primitive!);

    public EffectPrimitive Get(string type) =>
        TryGet(type, out var primitive) ? primitive : throw new InvalidOperationException($"Unknown effect type: {type}");

    public IReadOnlyList<string> Types => Primitives.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();

    /// <summary>The registered type closest to a mistyped one (case-insensitive match first), for a helpful load-time message. Null if nothing is close.</summary>
    public string? Suggest(string type)
    {
        var all = Types;
        var caseOnly = all.FirstOrDefault(t => string.Equals(t, type, StringComparison.OrdinalIgnoreCase));
        if (caseOnly != null) return caseOnly;
        return all.Select(t => (Type: t, Distance: Levenshtein(t.ToLowerInvariant(), type.ToLowerInvariant())))
                  .Where(x => x.Distance <= 2).OrderBy(x => x.Distance).Select(x => x.Type).FirstOrDefault();
    }

    /// <summary>True if this effect list ends the turn when it is over: its last effect says so (see <see cref="EffectPrimitive.EndsTurn"/>).</summary>
    public bool EndsTurn(IReadOnlyList<EffectData> effects) => effects.Count > 0 && TryGet(effects[^1].Type, out var last) && last.EndsTurn;

    /// <summary>True if `effect` is a primitive that copies `kind` of card (see <see cref="EffectPrimitive.Copies"/>).</summary>
    public bool Copies(EffectData effect, CopyKind kind) => TryGet(effect.Type, out var primitive) && primitive.Copies == kind;

    /// <summary>When this effect participates in an attack (see <see cref="AttackPhase"/>). Unknown types are Immediate; the loader has already rejected them.</summary>
    public AttackPhase PhaseOf(EffectData effect) =>
        TryGet(effect.Type, out var primitive) && primitive.PhaseOf != null ? primitive.PhaseOf(effect) : AttackPhase.Immediate;

    /// <summary>False if the effect's primitive says it cannot do anything in this state (see <see cref="EffectPrimitive.CanResolve"/>); true when it has no opinion.</summary>
    public bool CanResolve(ResolutionContext ctx, EffectData effect) =>
        !TryGet(effect.Type, out var primitive) || primitive.CanResolve == null || primitive.CanResolve(ctx, effect);

    /// <summary>The damage a DamageBonus effect adds to its attack's total.</summary>
    public int DamageBonusOf(ResolutionContext ctx, EffectData effect, List<string>? attackCost) =>
        TryGet(effect.Type, out var primitive) && primitive.DamageBonus != null ? primitive.DamageBonus(ctx, effect, attackCost) : 0;

    /// <summary>True if any effect in the (possibly nested) lists has the given phase. Used by container primitives such as FlipCoins, whose phase is that of what they contain.</summary>
    public bool AnyNested(AttackPhase phase, params IEnumerable<EffectData>?[] lists) =>
        lists.Any(list => list != null && list.Any(e => PhaseOf(e) == phase));

    private static int Levenshtein(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length];
    }
}
