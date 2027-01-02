using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.Effects;

/// <summary>Who a denial binds: a specific Pokemon (it can't attack / retreat / use abilities) or a player (they can't evolve / play Supporters / ...).</summary>
public enum DenialSubject { Pokemon, Player }

/// <summary>
/// One thing that can be forbidden. A kind is DATA: its name (what card JSON writes in `deny`), who it binds, and whether it may be
/// gated by a coin flip. What makes a kind real is that the engine ASKS about it at the one place the action happens
/// (<c>Denials.Check</c> / <c>Denials.CheckPlayer</c> in RulesEngine). Adding a kind is therefore two small steps - register it here, add that one
/// question where the action is performed (and where legal actions are generated) - and never a new effect primitive.
/// </summary>
public sealed record DenialKind(string Name, DenialSubject Subject, bool AllowsCoinGate = false);

/// <summary>The names of the built-in denial kinds (what card JSON writes in `deny`). The table that says what each one IS lives in <see cref="DenialRegistry"/>.</summary>
public static class DenialKinds
{
    public const string Attack = "attack", Retreat = "retreat", Abilities = "abilities",
        Evolve = "evolve", AttachEnergyFromZone = "attachEnergyFromZone", Supporter = "supporter", Item = "item", Tool = "tool", Stadium = "stadium", SpecialCondition = "specialCondition", Healing = "healing", Weakness = "weakness";
}

/// <summary>One table of denial kinds, owned by one <see cref="Registries"/>. Built-ins below; anything can add more via <see cref="Register"/>.</summary>
public sealed class DenialRegistry
{
    /// <summary>Never changed once it can be read (a registration puts a changed copy in its place), so readers need no lock.</summary>
    private volatile Dictionary<string, DenialKind> Kinds = new(StringComparer.Ordinal);
    private readonly object Gate = new();

    internal DenialRegistry()
    {
        // Pokemon-bound: the prohibition travels with the Pokemon it was placed on.
        Register(new(DenialKinds.Attack, DenialSubject.Pokemon, AllowsCoinGate: true)); // Vulpix/Omastar/Leafon (flat), Weezing (coin gate)
        Register(new(DenialKinds.Retreat, DenialSubject.Pokemon));                       // Arbok, Galvantula
        Register(new(DenialKinds.Abilities, DenialSubject.Pokemon));                     // Budew, Alolan Muk: the Pokemon "has no Abilities"
        Register(new(DenialKinds.SpecialCondition, DenialSubject.Pokemon));              // Zangoose ("can't be affected by any Special Conditions"); `statuses` narrows it ("can't be Asleep")
        Register(new(DenialKinds.Healing, DenialSubject.Pokemon));                       // Claydol ("Pokemon (both yours and your opponent's) can't be healed"): passive, binding global
        Register(new(DenialKinds.Weakness, DenialSubject.Pokemon));                      // Steelix, Mega Steelix ex: "this Pokemon has no Weakness" - asked once, when an attack is declared against it
        // Player-bound: the prohibition is about what a PLAYER may do. `evolve` and `attachEnergyFromZone` additionally
        // carry a Pokemon (the one being evolved / receiving the Energy) that a `scope` can narrow ("their Active Pokemon").
        Register(new(DenialKinds.Evolve, DenialSubject.Player));                         // Aerodactyl
        Register(new(DenialKinds.AttachEnergyFromZone, DenialSubject.Player));           // Alolan Ninetales (the turn's attach AND effects that take Energy from the Zone)
        // Trainer kinds are named exactly like TrainerDefinition.Kind, so PlayTrainer asks about whatever kind the card is.
        Register(new(DenialKinds.Supporter, DenialSubject.Player));                      // Psyduck, Gengar
        Register(new(DenialKinds.Tool, DenialSubject.Player));                           // Flutter Mane ex (Tool cards played from hand)
        Register(new(DenialKinds.Stadium, DenialSubject.Player));                        // Flutter Mane ex (Stadium cards played from hand)
        Register(new(DenialKinds.Item, DenialSubject.Player));                           // Vikavolt, Chingling (Fossils are Items)
    }

    /// <summary>Adds a kind; a name already taken (a built-in, or an earlier registration) is refused, so one cannot be redefined by accident.</summary>
    public void Register(DenialKind kind)
    {
        lock (Gate)
        {
            var changed = new Dictionary<string, DenialKind>(Kinds, StringComparer.Ordinal);
            if (!changed.TryAdd(kind.Name, kind)) throw new InvalidOperationException($"A denial kind named '{kind.Name}' is already registered.");
            Kinds = changed;
        }
    }
    public bool TryGet(string name, out DenialKind kind) => Kinds.TryGetValue(name, out kind!);
    public IReadOnlyList<string> Names => Kinds.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
}

/// <summary>
/// The answer to "may this be done?". `Blocked` is a flat no. `Gates` lists conditions that do not forbid the action but make it
/// chancy (today only "coinFlip"): the caller performs them at the moment the action is attempted, since they need the RNG.
/// </summary>
public sealed record DenialVerdict(bool Blocked, IReadOnlyList<DenialGate> Gates)
{
    public static readonly DenialVerdict Allowed = new(false, Array.Empty<DenialGate>());
}

/// <summary>
/// Reads standing prohibitions. Two sources feed every question, exactly like Modifiers: TAGS stored by a Denial effect that was played
/// (Vulpix's "can't attack next turn", stored on the Pokemon; Psyduck's "no Supporters", stored on the player) and PASSIVE abilities
/// (Aerodactyl, Alolan Muk), read live from the board so they follow their card in and out of play.
///
/// Ability denial is special in one way: it is how a passive ability gets switched off, so it must not depend on itself.
/// The rule: whether a Pokemon's abilities are off is decided from tags, and from OTHER Pokemon's passive ability-denials; a passive
/// ability-denial is itself switched off only by a TAG (Budew), never by another passive ability-denial. That makes the question
/// terminate and, for real cards, gives the expected answer (Alolan Muk is Stage 1, so its own Basic-only denial never reaches it).
/// </summary>
public static class Denials
{
    // ------------------------------------------------------------------ questions

    /// <summary>May `pokemon` do a Pokemon-bound `kind` (attack / retreat / use abilities)?</summary>
    public static DenialVerdict Check(ResolutionContext ctx, string kind, CardInstance pokemon, string? attackId = null, StatusCondition? status = null)
    {
        int turn = ctx.State.TurnNumber;
        bool blocked = false;
        var gates = new List<DenialGate>();
        void Take(DenialGate? gate) { if (gate == null) blocked = true; else gates.Add(gate.Value); }

        foreach (var tag in pokemon.Denials)
            if (tag.Kind == kind && tag.IsInForce(turn) && (tag.AttackId == null || tag.AttackId == attackId) && CoversStatus(tag.Statuses, status)) Take(tag.Gate);

        foreach (var (_, effect) in Modifiers.PassiveSources(ctx, ModifierChannel.Denial,
                     accept: (holder, e) => e.Deny == kind && (e.AttackId == null || e.AttackId == attackId) && CoversStatus(e.Statuses, status) && Modifiers.Reaches(e.Binding, holder, pokemon) && ScopeMatches(ctx, e.Scope, pokemon) && Modifiers.AppliesToSubject(ctx, e, pokemon),
                     holderEnabled: EnabledFor(ctx, kind)))
            Take(effect.Gate);

        return Verdict(blocked, gates);
    }

    /// <summary>
    /// May `playerId` do a player-bound `kind` (evolve / take Energy from the Zone / play a Supporter or Item)? `concerning` is the Pokemon the
    /// action is about - the one being evolved, the one receiving the Energy - which a denial's `scope` may narrow ("their Active Pokemon");
    /// a denial with a scope cannot apply to an action that has no such Pokemon.
    /// </summary>
    public static DenialVerdict CheckPlayer(ResolutionContext ctx, string kind, string playerId, CardInstance? concerning = null)
    {
        int turn = ctx.State.TurnNumber;
        bool blocked = false;
        var gates = new List<DenialGate>();
        void Take(DenialGate? gate) { if (gate == null) blocked = true; else gates.Add(gate.Value); }

        foreach (var tag in ctx.State.Player(playerId).Denials)
            if (tag.Kind == kind && tag.IsInForce(turn) && ScopeMatches(ctx, tag.Position, tag.Filters, concerning)) Take(tag.Gate);

        foreach (var (holder, effect) in Modifiers.PassiveSources(ctx, ModifierChannel.Denial,
                     accept: (holder, e) => e.Deny == kind && BoundPlayer(ctx, e, holder) == playerId && ScopeMatches(ctx, e.Scope, concerning),
                     holderEnabled: EnabledFor(ctx, kind)))
            Take(effect.Gate);

        return Verdict(blocked, gates);
    }

    /// <summary>A `specialCondition` denial with a `statuses` list covers only those conditions; with none it covers every one. A question that names no condition is answered by any such denial.</summary>
    private static bool CoversStatus(IReadOnlyList<StatusCondition>? covered, StatusCondition? asked) => covered == null || covered.Count == 0 || asked == null || covered.Contains(asked.Value);

    /// <summary>Is `pokemon` immune to `status` right now ("can't be affected by any Special Conditions", "can't be Asleep")? Ability-borne immunity stops with the Ability (Budew).</summary>
    public static bool ImmuneTo(ResolutionContext ctx, CardInstance pokemon, StatusCondition status) => Check(ctx, DenialKinds.SpecialCondition, pokemon, status: status).Blocked;

    /// <summary>Is `holder` without Abilities right now (Budew's tag, or an Alolan Muk on the board)? Both activation and passive effects stop.</summary>
    public static bool AbilitiesOff(ResolutionContext ctx, CardInstance holder) => Check(ctx, DenialKinds.Abilities, holder).Blocked;

    // ------------------------------------------------------------------ building tags

    /// <summary>The tag a Denial effect leaves behind. `lifetime` is built by the Denial primitive from the effect's `duration`.</summary>
    internal static DenialTag BuildTag(EffectData effect, ModifierTag lifetime, string? attackId = null) => new()
    {
        AttackId = attackId ?? effect.AttackId,
        Kind = effect.Deny!,
        Lifetime = lifetime,
        Position = effect.Scope?.Position,
        Filters = effect.Scope?.Filter is { Count: > 0 } f ? TargetSpecs.DeckFilters(f) : null,
        Gate = effect.Gate,
        Statuses = effect.Deny == DenialKinds.SpecialCondition && effect.Statuses is { Count: > 0 } s ? s.ToList() : null,
        EndsWhenLeavingActive = effect.Duration == Duration.UntilLeavesActive,
    };

    // ------------------------------------------------------------------ internals

    private static DenialVerdict Verdict(bool blocked, List<DenialGate> gates) =>
        blocked ? new DenialVerdict(true, Array.Empty<DenialGate>()) : gates.Count == 0 ? DenialVerdict.Allowed : new DenialVerdict(false, gates);

    /// <summary>
    /// Which holders' passive denials count when answering about `kind`. For ABILITY denial a holder counts unless a TAG has switched its
    /// abilities off; for every other kind a holder counts unless its abilities are off by any means (including another passive denial).
    /// This asymmetry is the whole of the non-recursion rule described on the class.
    /// </summary>
    private static Func<CardInstance, EffectData, bool> EnabledFor(ResolutionContext ctx, string kind) =>
        kind == DenialKinds.Abilities
            ? (holder, _) => !HasInForceTag(ctx, holder, DenialKinds.Abilities)
            : (holder, _) => !AbilitiesOff(ctx, holder);

    private static bool HasInForceTag(ResolutionContext ctx, CardInstance pokemon, string kind) =>
        pokemon.Denials.Any(t => t.Kind == kind && t.Gate == null && t.IsInForce(ctx.State.TurnNumber));

    /// <summary>The player a passive player-bound denial binds: the holder's opponent for an opponent-side `target`, else the holder's owner.</summary>
    private static string BoundPlayer(ResolutionContext ctx, EffectData effect, CardInstance holder) =>
        EffectTargets.SideOf(effect.Target, "self") == "opponent" ? ctx.State.OpponentOf(holder.OwnerId).PlayerId : holder.OwnerId;

    private static bool ScopeMatches(ResolutionContext ctx, DenialScope? scope, CardInstance? pokemon) =>
        ScopeMatches(ctx, scope?.Position, scope?.Filter is { Count: > 0 } f ? TargetSpecs.DeckFilters(f) : null, pokemon);

    private static bool ScopeMatches(ResolutionContext ctx, string? position, IReadOnlyList<Predicate>? filters, CardInstance? pokemon)
    {
        if (position == null && (filters == null || filters.Count == 0)) return true; // unscoped: concerns everything
        if (pokemon == null) return false;                                           // scoped, but the action has no Pokemon to test
        if (position != null)
        {
            bool isActive = ctx.State.Player(pokemon.OwnerId).Active?.InstanceId == pokemon.InstanceId;
            if (position != (isActive ? "active" : "bench")) return false;
        }
        if (filters == null) return true;
        var subject = new PredicateSubject(pokemon, ctx.CardDB.Get(pokemon.DefinitionKey), InPlay: true);
        return filters.All(p => Predicates.Evaluate(ctx.Registries, p, subject));
    }
}
