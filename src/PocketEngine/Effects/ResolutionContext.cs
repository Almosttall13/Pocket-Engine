using PocketEngine.Actions;
using PocketEngine.Engine;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;

namespace PocketEngine.Effects;

/// <summary>What set an effect chain in motion. The rules treat them differently: only an ATTACK is subject to weakness, "damage from attacks" modifiers, attack-damage immunity and EffectPrevention.</summary>
public enum EffectOrigin { Other, Attack, Ability, Trainer }

/// <summary>
/// Everything an effect primitive needs to resolve itself, without knowing
/// anything about who or what triggered it (attack, ability, or trainer
/// card). One ResolutionContext is built per action (or per effect chain
/// within an action) and threaded through every effect that action runs -
/// this is the "execution context" side of the Action/Resolution pipeline:
///   GameState + PlayerAction -> RulesEngine -> StateTransition -> GameState
/// with ResolutionContext being what RulesEngine hands to the effect primitives
/// while carrying out that middle step.
/// </summary>
public sealed record ResolutionContext
{
    public required GameState State { get; init; }
    public required CardDatabase CardDB { get; init; }
    /// <summary>The rules vocabulary of the game being played: the registries of its card database.</summary>
    public Registries Registries => CardDB.Registries;
    public required EventBus Events { get; init; }
    public required IRandomProvider Rng { get; init; }

    /// <summary>The engine driving this game - used for shared helpers like ApplyDamage/SwitchActive.</summary>
    public required IEffectHost Engine { get; init; }

    public required string ActingPlayerId { get; init; }
    public string? SourceInstanceId { get; init; }
    public ChoiceData Choice { get; init; } = ChoiceData.Empty;

    /// <summary>Set by the engine for each kind of action that runs effects. Left unset by scripted callers, in which case a context that carries an attack cost is treated as an attack (see <see cref="Origin"/>).</summary>
    public EffectOrigin? DeclaredOrigin { get; init; }
    /// <summary>What to report as the reason for damage this context deals, when the origin alone would say the wrong thing (a Reaction runs as an Ability, a Stadium's end-of-turn effect too). Not part of what is saved: a Reaction's list never pauses.</summary>
    public DamageReason? ReasonOverride { get; init; }

    /// <summary>What this effect chain came from. Ability and Trainer effects are never "attacks", even when they deal damage.</summary>
    public EffectOrigin Origin => DeclaredOrigin ?? (CurrentAttackCost != null ? EffectOrigin.Attack : EffectOrigin.Other);

    /// <summary>True while resolving an attack (its own damage or any of its effects).</summary>
    public bool IsAttack => Origin == EffectOrigin.Attack;

    /// <summary>
    /// Marks whether `Choice` has already been consumed as the answer to a real decision
    /// (SelectionKind.Supplied) somewhere earlier in this resolution. A mutable reference cell, not a
    /// record property, so `with` copies (nested RunEffects lists, and every effect after the one that
    /// consumed it within one RunEffectsResumable call) share the SAME cell rather than each getting an
    /// independent, stale "not yet consumed" view. See EffectToolkit.SelectGuarded and
    /// the "no choice-state leakage" note in docs/continuations.md: once an answer has satisfied one decision, it
    /// must not also be offered - by coincidentally fitting - to a second, structurally similar decision
    /// later in the same chain. RulesEngine gives every NEW resume (a freshly-supplied ChoiceResponse) a
    /// fresh cell alongside the fresh Choice, so this only guards decisions within a single resume's
    /// batch of effects, never across separate resumes.
    /// </summary>
    public ChoiceConsumption ChoiceConsumed { get; init; } = new();

    /// <summary>
    /// The current attack's cost (if this context was built for resolving an
    /// attack's effects), used by checks like "energyAttachedBeyondCost" that
    /// need to know what the attack's own cost already required. Null outside
    /// of attack resolution.
    /// </summary>
    public List<string>? CurrentAttackCost { get; init; }

    /// <summary>
    /// Set only while resolving an ATTACK (null for abilities and Trainer cards - weakness never applies
    /// to those), and only when the opponent's Active Pokemon, at the moment the attack was declared, is
    /// weak to the attacker's type. Pins that Pokemon's InstanceId (the same "instance, not slot" idiom
    /// DamageModifier's `binding: instance` uses) rather than "whoever is opponent's Active right now", so
    /// a mid-attack switch can't retarget it and a promoted replacement never picks it up by accident.
    /// A mutable reference cell (see ChoiceConsumed above for why), consumed at most once per attack:
    /// RulesEngine.Attack's own base-damage step and DamageEffects.Damage both check it, and whichever
    /// of them is the first to actually deal damage to that specific Pokemon during this attack adds the
    /// flat bonus and marks it consumed - so weakness applies once per attack, to whichever mechanism
    /// (the attack's base damage, or an effect that happens to also land on that same Pokemon) is the one
    /// that actually hits it, and never twice. A future "ignore weakness" effect can negate this by setting
    /// Consumed = true without adding the bonus; nothing needs that yet.
    /// </summary>
    public WeaknessBonus? AttackWeakness { get; init; }

    /// <summary>
    /// Set only while resolving an ATTACK, when a DamagePrevention(direction:"outgoing") effect anywhere in
    /// this attack's own effects (including nested inside a FlipCoins branch - Moltres: "flip a coin, if
    /// tails this attack does nothing") has fired. RulesEngine.Attack pre-runs any top-level effect that
    /// could possibly set this - a bare DamagePrevention, or a FlipCoins wrapping one - BEFORE computing its
    /// own damage at all, then checks this flag and zeroes the damage outright if it's set: the attack's
    /// damage-computation pipeline (weakness, modifiers, VariableDamage, instant DamageModifier) never runs,
    /// matching "this attack does nothing" literally rather than computing a number and discarding it.
    /// A mutable reference cell for the same reason ChoiceConsumed/AttackWeakness are: it needs to be
    /// visible to code that runs AFTER the effect that set it, on the same ctx.
    /// </summary>
    public OutgoingDamageVoid OutgoingDamageVoided { get; init; } = new();

    /// <summary>
    /// What each effect `id` exposed to later effects (targeting-schema §10): the SelectedTargets a step
    /// resolved (with the zone/owner they came from, so they can be revalidated on use) and/or a count.
    /// Populated automatically wherever a primitive resolves a target via ResolveSpec/ResolveSingleTarget
    /// with `recordAs`/`effect.Id` set, and by RunEffectsResumable for any Count a primitive returns - so
    /// this is the ONE store a later effect's `{"ref": id, "of": "target"|"count"}` target ever reads from.
    /// A record's `with` copies this reference, so it survives pause/resume: a ref defined before a pause
    /// is usable after it.
    /// </summary>
    public Dictionary<string, ResolvedResult> Results { get; init; } = new();

    /// <summary>The id of the attack being resolved (null outside an attack): a damage modifier can be restricted to one attack.</summary>
    public string? CurrentAttackId { get; init; }

    /// <summary>
    /// The card the attack being resolved is printed on, when it is not the attacker's own: a form it evolved from (Celebi's Time Recall, Memory Light) or the card
    /// an attack was copied from (Mew ex). Null for the attacker's own attack and outside an attack. Read through <see cref="AttackDamage.CurrentAttack"/>.
    /// </summary>
    public string? CurrentAttackCardKey { get; init; }

    /// <summary>What the attack's damage step did - read by conditions ("if the Defending Pokemon is Knocked Out by this damage") and exposed as the `attackDamage` result.</summary>
    public AttackOutcome Outcome { get; init; } = new();

    /// <summary>Set while a Reaction is being evaluated or run: the event it is answering (who was hit, by whom, whether it was a knockout, ...). See Effects/Reactions.cs.</summary>
    public ReactionEvent? TriggerEvent { get; init; }
}

/// <summary>Mutable one-cell record of an attack's damage step (see ResolutionContext.Outcome). Shared by `with` copies, so it is visible to effects that run after the damage.</summary>
public sealed class AttackOutcome
{
    /// <summary>
    /// The opponent's Active Pokemon when the attack was declared - "the Defending Pokemon". Pinned by instance so that, once it is Knocked Out and a bench Pokemon
    /// has been promoted, the attack's remaining effects ("...and the Defending Pokemon is now Poisoned") do not land on the replacement. See
    /// EffectToolkit.ExcludeReplacementDefender.
    /// </summary>
    public string? PinnedDefenderId { get; set; }

    /// <summary>Owner of <see cref="PinnedDefenderId"/>. Passive abilities re-view an attack's context from the HOLDER's side (Modifiers: `ctx with { ActingPlayerId = ... }`), where the pin must not apply.</summary>
    public string? PinnedDefenderOwnerId { get; set; }

    public bool DamageDealtYet { get; set; }
    public int DamageDealt { get; set; }
    public string? DefenderInstanceId { get; set; }
    public bool DefenderKnockedOut { get; set; }

    /// <summary>
    /// Set when this attack "uses another attack as this attack" (Mew ex's Genome Hacking): the card the copied attack is printed on and its id. From then on the attack that is being
    /// resolved IS the copied one - its before-damage effects run, its damage is dealt, its after-damage effects follow - while the Pokemon using it, and everything about
    /// that Pokemon (types for weakness, Energy, tags), stays the user's. Null for every ordinary attack.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CopiedFromKey { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CopiedAttackId { get; set; }

    /// <summary>
    /// Set by CopySupporter (Penny, Smeargle): the Supporter card whose effects are to be used as the effects of the card or Ability being resolved. They run right after the effect list that
    /// chose them has finished (EffectRuntime.RunEffectsFrame), in their own frame, so whatever they ask the player pauses and resumes like any other effect.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CopiedCardKey { get; set; }

    /// <summary>
    /// Set by Choose ("Choose 1: ① ... ②"): the index of the option the player picked. Like <see cref="CopiedCardKey"/> it only RECORDS the pick: the option's effects run as soon as the effect
    /// list that asked is over (EffectRuntime.RunEffectsFrame), in a frame of their own, so whatever they ask the player pauses and resumes like any other effect.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? ChosenOption { get; set; }

    /// <summary>
    /// Set by RepeatAttack ("This attack will be used twice in a row. ... The second attack does 40 damage", Mega Kangaskhan ex): the damage of the second attack. It only records it: the second
    /// attack happens when the first is over and any Knocked Out Pokemon is replaced (AttackResolver.OnAttackOver).
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? RepeatDamage { get; set; }

    /// <summary>
    /// Set by ReturnTrainerToHand ("put this card into your hand instead of the discard pile", Lucky Ice Pop): the played Item is not discarded when its effects are over, it goes back to the hand
    /// (TrainerResolver.DiscardResolved reads this). Saved with a paused effect like the other outcome cells, and written only when set, so an ordinary save does not change.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? TrainerToHand { get; set; }

    /// <summary>
    /// The coins a FlipCoins has flipped and is waiting to hear about: whether the player keeps them or flips again (CoinReroll). Saved with the paused effect so the answer cannot change
    /// what was flipped: re-entering the FlipCoins with the answer uses these results instead of drawing again. Null except while that question is outstanding.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<bool>? PendingCoins { get; set; }
}

/// <summary>Mutable one-cell box - see ResolutionContext.ChoiceConsumed.</summary>
public sealed class ChoiceConsumption
{
    public bool Value { get; set; }
}

/// <summary>Mutable one-cell box - see ResolutionContext.AttackWeakness.</summary>
public sealed class WeaknessBonus
{
    public required string TargetInstanceId { get; init; }
    public required int Amount { get; init; }
    public bool Consumed { get; set; }
}

/// <summary>Mutable one-cell box - see ResolutionContext.OutgoingDamageVoided.</summary>
public sealed class OutgoingDamageVoid
{
    public bool Value { get; set; }
}
