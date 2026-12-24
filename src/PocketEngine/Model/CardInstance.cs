namespace PocketEngine.Model;

/// <summary>
/// A timed or permanent numeric adjustment created by a DamageModifier or
/// RetreatCost effect. See docs/damage-modifier-schema.md for the duration
/// vocabulary this maps from.
/// </summary>
public sealed class ModifierTag
{
    public required int Amount { get; init; }
    public bool Permanent { get; init; }
    /// <summary>When set, a damage modifier only counts for the attack with this id ("this Pokemon's Overdrive Smash attack does +60 damage").</summary>
    public string? AttackId { get; init; }
    /// <summary>Only valid when GameState.TurnNumber equals this value (ignored if Permanent).</summary>
    public int? ValidAtTurnNumber { get; init; }

    /// <summary>
    /// Conditions read when the tag is CONSULTED, not when it was left ("during this turn, attacks used by your Ninetales do +30 ..."; "+20 against the opponent's Active ex").
    /// They are evaluated from the point of view of the Pokemon the channel is being read for (the attacker for outgoing damage, the defender for incoming) - see Modifiers.Sum.
    /// Null for every tag that has no such condition, and then omitted from a save, so older saves are unchanged.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<EffectCondition>? AppliesWhen { get; init; }

    /// <summary>For outgoing damage, whether the modifier also applies to opposing Benched Pokémon.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool AppliesToBench { get; init; }

    /// <summary>For an attack-cost tag: the Energy type it adds ("colorless" for "1 [C] more") or removes ("1 less [G]"). Null for every other tag.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? EnergyType { get; init; }

    public bool IsValidNow(int currentTurnNumber) => Permanent || ValidAtTurnNumber == currentTurnNumber;

    /// <summary>Its turn has come and gone: it can never apply again (a tag for a turn still ahead - "during your next turn" - is not expired).</summary>
    public bool IsExpired(int currentTurnNumber) => !Permanent && ValidAtTurnNumber < currentTurnNumber;

    public static int SumValid(IEnumerable<ModifierTag> tags, int currentTurnNumber, string? currentAttackId = null) =>
        tags.Where(t => t.IsValidNow(currentTurnNumber) && (t.AttackId == null || t.AttackId == currentAttackId)).Sum(t => t.Amount);
}

/// <summary>A reaction left on a Pokemon by an attack: the `Reaction` effect itself (its event, condition and `then` list) plus how long it lasts.</summary>
public sealed class ReactionTag
{
    public required PocketEngine.Model.EffectData Effect { get; init; }
    public required ModifierTag Lifetime { get; init; }
}

/// <summary>
/// A Reaction left on a SPOT rather than on a Pokemon (`anchor: "spot"`): it belongs to the player whose spot it is and acts, when its event comes, on whichever Pokemon is in the spot then -
/// none, if the spot is empty. It runs as the player who left it (`SourcePlayerId`), so it does not end when the Pokemon that left it, or the Pokemon that was in the spot, leaves play.
/// </summary>
public sealed class SpotReactionTag
{
    public required PocketEngine.Model.EffectData Effect { get; init; }
    public required ModifierTag Lifetime { get; init; }
    /// <summary>"active" or "bench".</summary>
    public required string Position { get; init; }
    /// <summary>For "bench": the Bench slot, counted from 0 (see <see cref="BenchSlots"/>): the spot stays the same slot whatever happens to the slots around it.</summary>
    public int BenchIndex { get; init; }
    /// <summary>The player who left it: the effects in `then` run as this player.</summary>
    public required string SourcePlayerId { get; init; }
    /// <summary>The Pokemon whose attack (or the card whose effect) left it; it may have left play since. Effects in `then` should not rely on it.</summary>
    public string? SourceInstanceId { get; init; }

    /// <summary>A short description of the spot ("active", "bench 2"), for views and events (the Bench counted from 1).</summary>
    public string SpotName => Position == "active" ? "active" : $"bench {BenchIndex + 1}";
}

/// <summary>
/// A standing prohibition left behind by a Denial effect: "this Pokemon / this player cannot do `Kind`" for as long as `Lifetime`
/// says. It is data about WHAT is forbidden; which actions can be forbidden at all, and where each is enforced, is the business of
/// Effects/Denials.cs. Attached to a CardInstance (Pokemon-bound kinds: attack, retreat, abilities) or a PlayerState (player-bound
/// kinds: evolve, supporter, item, ...).
/// </summary>
public sealed class DenialTag
{
    public required string Kind { get; init; }
    /// <summary>When the prohibition is in force (turn-based, or permanent).</summary>
    public required ModifierTag Lifetime { get; init; }
    /// <summary>Optional: only concerns Pokemon in this slot ("active" | "bench") - "evolve their ACTIVE Pokemon".</summary>
    public string? Position { get; init; }
    /// <summary>Optional: only concerns Pokemon matching these predicates.</summary>
    public IReadOnlyList<PocketEngine.Targeting.Predicate>? Filters { get; init; }
    /// <summary>Null = a flat prohibition. "coinFlip" = the action may be attempted, but a coin is flipped when it is and tails stops it (Weezing).</summary>
    public DenialGate? Gate { get; init; }
    /// <summary>The prohibition ends the moment the Pokemon it is attached to leaves the Active spot ("until the Defending Pokemon leaves the Active Spot").</summary>
    public bool EndsWhenLeavingActive { get; init; }
    /// <summary>For an `attack` denial: only this attack (by id) is forbidden ("this Pokemon can't use Big Beat"); null forbids every attack.</summary>
    public string? AttackId { get; init; }
    /// <summary>For a `specialCondition` denial: only these conditions are refused ("can't be Asleep"); null refuses every Special Condition ("can't be affected by any Special Conditions"). Null is omitted from a save, so older saves are unchanged.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<StatusCondition>? Statuses { get; init; }

    public bool IsInForce(int currentTurnNumber) => Lifetime.IsValidNow(currentTurnNumber);
}

/// <summary>
/// A CardInstance is the runtime copy of a card definition living in a deck,
/// hand, board, or discard pile. It never copies the definition's data - it
/// only holds a reference (DefinitionKey) plus whatever mutable state the
/// rules need: damage taken, attached energy, status conditions, etc.
/// </summary>
public sealed partial class CardInstance
{
    // Ids for cards built by hand (tests, tools). The engine never uses this: its cards get their ids from GameState.NewCard, one counter per game, so the
    // two id spaces cannot collide - "ci-t7" is hand-built, "ci-7" belongs to a game.
    private static int _instanceCounter = 0;

    public string InstanceId { get; }
    public string DefinitionKey { get; set; }
    public string OwnerId { get; set; }

    public int Damage { get; set; }
    public List<string> AttachedEnergy { get; set; } = new();
    /// <summary>The Tool cards attached to this Pokemon, each as the physical card it is (its own id and definition). One list: a Tool cannot lose its id.</summary>
    public List<CardRef> AttachedTools { get; set; } = new();
    /// <summary>The Special Conditions on this Pokemon, always in declaration order (Asleep, Burned, Confused, Paralyzed, Poisoned) - so a save, a view and an event say the same thing before and after a load.</summary>
    public SortedSet<StatusCondition> StatusConditions { get; set; } = new();
    /// <summary>Coins flipped at the Checkup to wake this Pokemon from Asleep (all must be heads); 0 = the usual single coin. Set each time Asleep is applied, so it is never stale; omitted from a save when 0.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int AsleepRecoveryCoins { get; set; }
    /// <summary>The Poison damage this Pokemon takes at the Checkup instead of the ruleset's amount (Mega Victreebel ex's Noxious Acid: 30); 0 = the usual amount. Set each time Poisoned is applied and back to 0 whenever Poisoned is removed (<see cref="RemoveStatus"/>, <see cref="ClearStatuses"/>), so it never outlives the Poison it came with; omitted from a save when 0.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int PoisonDamage { get; set; }
    public string? EvolvedFrom { get; set; }

    /// <summary>
    /// The cards underneath this Pokemon, oldest first, each as the physical card it is: evolving puts the previous form here instead of discarding it, and the
    /// card at the bottom (the Basic) has this Pokemon's <see cref="InstanceId"/>. They are still the player's cards - tracked by the card register (see
    /// <see cref="PlayerState.CardRegister"/>) wherever this Pokemon goes - and go to the discard pile with it. Use <see cref="Evolve"/>, not this list directly.
    /// </summary>
    public List<CardRef> Under { get; set; } = new();

    /// <summary>The id of the card on top of the stack (the one whose definition is <see cref="DefinitionKey"/>): <see cref="InstanceId"/> until this Pokemon evolves, then the evolution card's own id.</summary>
    public string TopCardId { get; set; }

    /// <summary>
    /// Evolves this Pokemon into `evolutionCard`'s definition: the form it had becomes a card underneath, and the evolution card - which keeps its id - goes on top.
    /// </summary>
    public void Evolve(CardInstance evolutionCard)
    {
        Under.Add(new CardRef(TopCardId, DefinitionKey));
        TopCardId = evolutionCard.InstanceId;
        DefinitionKey = evolutionCard.DefinitionKey;
    }

    /// <summary>Attaches a Tool card, keeping its id.</summary>
    public void AttachTool(string toolKey, string toolInstanceId) => AttachedTools.Add(new CardRef(toolInstanceId, toolKey));

    /// <summary>Hand-built convenience (tests, tools): attaches a Tool with a fresh hand-built id ("ci-t&lt;n&gt;").</summary>
    public CardInstance AttachTool(string toolKey)
    {
        var tool = new CardInstance(toolKey, OwnerId);
        AttachTool(toolKey, tool.InstanceId);
        return tool;
    }

    /// <summary>Takes the Tool at `index` off, as the physical card it is (same id).</summary>
    public CardInstance DetachTool(int index = 0)
    {
        var tool = Restore(AttachedTools[index].InstanceId, AttachedTools[index].DefinitionKey, OwnerId);
        AttachedTools.RemoveAt(index);
        return tool;
    }

    /// <summary>Every physical card that makes up this one, bottom to top: the cards underneath, the top card, then the attached Tools.</summary>
    public IEnumerable<CardRef> PhysicalCards()
    {
        foreach (var c in Under) yield return c;
        yield return new CardRef(TopCardId, DefinitionKey);
        foreach (var t in AttachedTools) yield return t;
    }

    public int? TurnPlayed { get; set; }
    public int? TurnEvolved { get; set; }

    /// <summary>How many times an opponent's attack has damaged this Pokemon since it came into play (a hit cut to nothing by a Reaction still counts): "the first time this Pokemon is damaged by an attack after coming into play" (Mimikyu ex).</summary>
    public int AttackHitsTaken { get; set; }

    /// <summary>Ability ids already activated this turn (usage: "onceEachTurn"); cleared at the start of the controller's turn.</summary>
    public HashSet<string> AbilitiesUsedThisTurn { get; set; } = new();

    // Damage-modifier tags with binding "instance" - these move with this
    // specific card object (e.g. to the bench) rather than re-resolving live.
    public List<ModifierTag> OutgoingDamageModifiers { get; set; } = new();
    public List<ModifierTag> IncomingDamageModifiers { get; set; } = new();
    /// <summary>DamagePrevention(direction:"incoming"): full immunity to attack damage for a duration, not
    /// an additive bonus - `ModifierTag.Amount` is unused/0 here, only its duration fields matter. Checked
    /// by RulesEngine.Attack before applying its own damage; does not affect status damage (poison/burn) or
    /// Trainer-card damage, which don't go through Attack's base-damage step at all.</summary>
    public List<ModifierTag> IncomingDamageImmunities { get; set; } = new();
    /// <summary>EffectPrevention(direction:"incoming"): the opponent's ATTACKS do not apply their non-damage effects (status, Energy
    /// discard, forced switch, tags, ...) to this Pokemon for a duration. Damage is a separate family (IncomingDamageImmunities) - "damage is
    /// not an effect". Like the immunity above only the duration fields of the tag matter. Consulted through Effects/Modifiers.cs.</summary>
    public List<ModifierTag> IncomingEffectImmunities { get; set; } = new();
    /// <summary>Denial effects that bind THIS Pokemon (it can't attack / retreat / use abilities). See Effects/Denials.cs.</summary>
    public List<DenialTag> Denials { get; set; } = new();
    public List<ModifierTag> RetreatCostModifiers { get; set; } = new();
    /// <summary>Timed changes to what this Pokemon's attacks cost ("during your opponent's next turn, attacks used by the Defending Pokemon cost 1 [C] more"). Each tag names the Energy type it adds or removes.</summary>
    public List<ModifierTag> AttackCostModifiers { get; set; } = new();

    /// <summary>Reactions left on this Pokemon by an attack ("during your opponent's next turn, if this Pokemon is damaged ...", Alolan Sandslash). See Effects/Reactions.cs.</summary>
    public List<ReactionTag> Reactions { get; set; } = new();

    /// <summary>The turn this Pokemon last moved from the Bench to the Active Spot (a retreat, a switch effect or a promotion): "moved ... this turn" (Golisopod).</summary>
    public int? MovedToActiveOnTurn { get; set; }

    /// <summary>How many attacks this Pokemon has declared since it came into play ("the first time this Pokemon has used an attack after coming into play": the count is 1 during that attack). Reset when it leaves play.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int AttacksUsed { get; set; }

    /// <summary>The turn this Pokemon was last damaged by an opponent's attack while it was in the Active Spot (Wobbuffet: "during your opponent's last turn").</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public int? DamagedByAttackOnTurn { get; set; }

    /// <summary>
    /// Wipes everything that only means something while this card is a Pokemon in play: damage, Special Conditions, the tags its effects left on it (damage
    /// modifiers, immunities, denials, reactions, retreat-cost changes), "used this turn" and "moved/evolved on turn N" bookkeeping. Called when it leaves play.
    /// What it is made of stays: the evolution stack (<see cref="Under"/>), and its Energy and Tools, which the caller moves.
    /// </summary>
    /// <summary>Removes one Special Condition. Every removal goes through here or <see cref="ClearStatuses"/>, so a Poison's own amount (<see cref="PoisonDamage"/>) goes with the Poison.</summary>
    public bool RemoveStatus(StatusCondition status)
    {
        bool removed = StatusConditions.Remove(status);
        if (status == StatusCondition.Poisoned) PoisonDamage = 0;
        return removed;
    }

    /// <summary>Removes every Special Condition (retreating, evolving), and with them a Poison's own amount.</summary>
    public void ClearStatuses() { StatusConditions.Clear(); PoisonDamage = 0; }

    public void ResetOnLeavingPlay()
    {
        Damage = 0;
        ClearStatuses(); AsleepRecoveryCoins = 0;
        OutgoingDamageModifiers.Clear(); IncomingDamageModifiers.Clear();
        IncomingDamageImmunities.Clear(); IncomingEffectImmunities.Clear();
        Denials.Clear(); RetreatCostModifiers.Clear(); AttackCostModifiers.Clear(); Reactions.Clear();
        AbilitiesUsedThisTurn.Clear();
        MovedToActiveOnTurn = null; TurnPlayed = null; TurnEvolved = null; AttackHitsTaken = 0; AttacksUsed = 0; DamagedByAttackOnTurn = null;
    }

    /// <summary>
    /// Ends every effect that is ON this Pokemon - damage modifiers, damage and effect immunities, denials, retreat- and attack-cost changes, timed Reactions - whatever left
    /// it (an attack, an ability, a Trainer card), because it evolved or moved from the Active Spot to the Bench: it starts free of them. Only this Pokemon's own effects end: what is on any other
    /// Pokemon (the opponent's included) and what binds a whole side (Giovanni's "+10 this turn") stays. Damage, Energy and Tools stay too, and a Tool's or a Stadium's
    /// standing effects keep applying (they are read live, not left on the Pokemon). Special Conditions are cleared on evolving separately, by the ruleset's
    /// `clearOnEvolve` / `clearOnBench`. Moving `toBench` keeps one kind: a Reaction a card gave to every Pokemon it names ("if your Hariyama or Crabominable would be Knocked Out",
    /// Hala; "an attack used by your Haxorus", Iris) follows those Pokemon wherever they stand. Returns how many effects ended - those still in force or still to come; tags whose turn had already passed are cleared too but not counted.
    /// </summary>
    public int EndEffects(int currentTurnNumber, bool toBench = false)
    {
        var kept = toBench ? Reactions.Where(r => r.Effect.Target?.Spec is PocketEngine.Targeting.QueryTarget { Selection.Cardinality: PocketEngine.Targeting.AllCardinality }).ToList() : new List<ReactionTag>();
        Reactions.RemoveAll(kept.Contains);
        int Live(IEnumerable<ModifierTag> tags) => tags.Count(t => !t.IsExpired(currentTurnNumber));
        int ended = Live(OutgoingDamageModifiers) + Live(IncomingDamageModifiers) + Live(IncomingDamageImmunities) + Live(IncomingEffectImmunities)
            + Live(RetreatCostModifiers) + Live(AttackCostModifiers) + Live(Denials.Select(d => d.Lifetime)) + Live(Reactions.Select(r => r.Lifetime));
        OutgoingDamageModifiers.Clear(); IncomingDamageModifiers.Clear(); IncomingDamageImmunities.Clear(); IncomingEffectImmunities.Clear();
        RetreatCostModifiers.Clear(); AttackCostModifiers.Clear(); Denials.Clear(); Reactions.Clear();
        Reactions.AddRange(kept);
        return ended;
    }

    /// <summary>A card with a fresh hand-built id ("ci-t&lt;n&gt;"). For arranging a board in a test or tool; the engine creates its cards with <see cref="GameState.NewCard"/>.</summary>
    public CardInstance(string definitionKey, string ownerId)
    {
        InstanceId = $"ci-t{Interlocked.Increment(ref _instanceCounter)}";
        TopCardId = InstanceId;
        DefinitionKey = definitionKey;
        OwnerId = ownerId;
    }

    [System.Text.Json.Serialization.JsonConstructor]
    private CardInstance(string instanceId, string definitionKey, string ownerId)
    {
        InstanceId = instanceId;
        TopCardId = instanceId;
        DefinitionKey = definitionKey;
        OwnerId = ownerId;
    }

    /// <summary>Rebuilds a card with a KNOWN id (it does not advance the id counter): used when pending work that was saved as data - a played Trainer card on its way to the discard pile - needs its card back.</summary>
    public static CardInstance Restore(string instanceId, string definitionKey, string ownerId) => new(instanceId, definitionKey, ownerId);

    /// <summary>
    /// Test/replay-harness helper: resets the global instance id counter so
    /// two independently-built games from the same script produce identical
    /// instance ids (and therefore byte-identical event logs). Never call
    /// this mid-game.
    /// </summary>
    public static void ResetInstanceCounterForTests() => Volatile.Write(ref _instanceCounter, 0);

    /// <summary>How many cards have been built by hand (ids "ci-t&lt;n&gt;") in this process. The engine never does: its cards come from GameState.NewCard, numbered per game, so this must not move while a game is played.</summary>
    public static int HandBuiltCount => Volatile.Read(ref _instanceCounter);

    /// <summary>
    /// A copy that shares nothing it could change: every list and set is its own, so editing the copy never touches this card. The tags are shared on purpose: they are built once
    /// (init-only) and only ever added to or dropped from the lists above, never edited. Scalars come along by themselves (<see cref="object.MemberwiseClone"/>), so a new plain field
    /// needs nothing here; a new list or set does, and <c>ForkTests</c> fails until it is added.
    /// </summary>
    public CardInstance Clone()
    {
        var c = (CardInstance)MemberwiseClone();
        c.AttachedEnergy = new(AttachedEnergy); c.AttachedTools = new(AttachedTools); c.StatusConditions = new(StatusConditions); c.Under = new(Under);
        c.AbilitiesUsedThisTurn = new(AbilitiesUsedThisTurn);
        c.OutgoingDamageModifiers = new(OutgoingDamageModifiers); c.IncomingDamageModifiers = new(IncomingDamageModifiers);
        c.IncomingDamageImmunities = new(IncomingDamageImmunities); c.IncomingEffectImmunities = new(IncomingEffectImmunities);
        c.Denials = new(Denials); c.RetreatCostModifiers = new(RetreatCostModifiers); c.AttackCostModifiers = new(AttackCostModifiers); c.Reactions = new(Reactions);
        return c;
    }

    public int RemainingHp(CardDefinition definition) =>
        Math.Max(0, (definition.InPlayPokemon?.Hp ?? 0) - Damage);

    public bool IsKnockedOut(CardDefinition definition) => RemainingHp(definition) <= 0;
}
