using System.Text.Json.Serialization;
using PocketEngine.Effects;
using PocketEngine.Model;
using PocketEngine.Targeting;

namespace PocketEngine.Continuations;

/// <summary>
/// One unit of work that is waiting for something else to finish - "what the engine will do next". Continuations are PLAIN DATA (ids, indexes, flags):
/// no closures, no references to live cards. What each one does is decided by RulesEngine (RulesEngine.Continuations.cs), so a paused game's pending work
/// can be inspected, compared, and serialized (see <see cref="ContinuationJson"/>).
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "frame")]
[JsonDerivedType(typeof(EffectsFrame), "effects")]
[JsonDerivedType(typeof(PromotionFrame), "promotion")]
[JsonDerivedType(typeof(PromotionRequestFrame), "promotionRequest")]
[JsonDerivedType(typeof(KnockoutFrame), "knockout")]
[JsonDerivedType(typeof(AttackOverFrame), "attackOver")]
[JsonDerivedType(typeof(SecondAttackFrame), "secondAttack")]
[JsonDerivedType(typeof(TurnEndFrame), "turnEnd")]
[JsonDerivedType(typeof(StartTurnFrame), "startTurn")]
[JsonDerivedType(typeof(TriggerOfferFrame), "triggerOffer")]
public abstract record Continuation;

/// <summary>Which effect list of which card an <see cref="EffectsFrame"/> is running. A reference, not a copy, so the frame stays small and serializable.</summary>
public enum EffectListKind
{
    /// <summary>`Trainer.Effects` of the card with DefinitionKey.</summary>
    Trainer,
    /// <summary>The single synthesized AttachTool effect every Pokemon Tool plays as.</summary>
    ToolAttach,
    /// <summary>`Effects` of ability `Id` on the card with DefinitionKey.</summary>
    Ability,
    /// <summary>The effects of attack `Id` that run before its damage is computed (AttackPlan.BeforeDamage).</summary>
    AttackBeforeDamage,
    /// <summary>The effects of attack `Id` that run after its damage has been dealt (AttackPlan.AfterDamage).</summary>
    AttackAfterDamage,
    /// <summary>`Trainer.Ability.Effects` of the Stadium with DefinitionKey.</summary>
    StadiumAbility,
    /// <summary>The `then` list of a standing Reaction on a Knockout that asks the player to choose (Electrical Cord): `DefinitionKey` is the card it is written on, `Id` is "ability:&lt;ability id&gt;:&lt;index&gt;" or "tool:&lt;index&gt;", the index being the Reaction's place among that card's effects.</summary>
    ReactionThen,
    /// <summary>The effects of one option of a Choose: `DefinitionKey` is the Trainer card it is written on, `Id` is "&lt;index of the Choose effect&gt;:&lt;option index&gt;".</summary>
    ChooseOption,
    /// <summary>The effects of one option of a Choose that is the last effect of an ATTACK: `DefinitionKey` is the Pokemon card, `Id` is "&lt;attack id&gt;:&lt;index of the Choose effect&gt;:&lt;option index&gt;" (the attack id may itself hold ':', so the last two parts are the numbers).</summary>
    AttackChooseOption,
    /// <summary>The effects of one option of a Choose that is the last effect of an ABILITY the player uses (Unown's CHECK): `Id` is written as for <see cref="AttackChooseOption"/>, with the Ability's id.</summary>
    AbilityChooseOption,
}

public sealed record EffectListRef(EffectListKind Kind, string DefinitionKey, string? Id = null)
{
    private static readonly IReadOnlyList<EffectData> ToolAttachEffects = new[]
    {
        new EffectData { Type = "AttachTool", Target = new EffectTarget { Spec = CardEffects.OwnPokemonWithoutTool() } },
    };

    public IReadOnlyList<EffectData> Resolve(CardDatabase db) => Kind switch
    {
        EffectListKind.Trainer => db.Get(DefinitionKey).Trainer!.Effects,
        EffectListKind.ToolAttach => ToolAttachEffects,
        EffectListKind.Ability => db.Get(DefinitionKey).InPlayPokemon!.Abilities.First(a => a.Id == Id).Effects,
        EffectListKind.StadiumAbility => db.Get(DefinitionKey).Trainer!.Ability!.Effects,
        EffectListKind.ReactionThen => ReactionThenOf(db),
        EffectListKind.ChooseOption => ChooseOptionOf(db),
        EffectListKind.AttackChooseOption or EffectListKind.AbilityChooseOption => MoveChooseOptionOf(db),
        EffectListKind.AttackBeforeDamage => Plan(db).BeforeDamage,
        EffectListKind.AttackAfterDamage => Plan(db).AfterDamage,
        _ => throw new InvalidOperationException($"Unknown effect list kind {Kind}"),
    };

    public static string ReactionId(string? abilityId, int index) => abilityId == null ? $"tool:{index}" : $"{AbilityReaction}{abilityId}:{index}";

    private IReadOnlyList<EffectData> ChooseOptionOf(CardDatabase db)
    {
        var parts = (Id ?? "").Split(':');
        return db.Get(DefinitionKey).Trainer!.Effects[int.Parse(parts[0])].Options![int.Parse(parts[1])].Effects;
    }

    private IReadOnlyList<EffectData> MoveChooseOptionOf(CardDatabase db)
    {
        var parts = (Id ?? "").Split(':');
        var (attackId, abilityId) = Move();
        var card = db.Get(DefinitionKey).InPlayPokemon!;
        var effects = abilityId != null ? card.Abilities.First(a => a.Id == abilityId).Effects : card.Attacks.First(a => a.Id == attackId).Effects;
        return effects[int.Parse(parts[^2])].Options![int.Parse(parts[^1])].Effects;
    }

    public static string MoveChooseOptionId(string moveId, int chooseIndex, int option) => $"{moveId}:{chooseIndex}:{option}";

    private IReadOnlyList<EffectData> ReactionThenOf(CardDatabase db)
    {
        var parts = (Id ?? "").Split(':');
        var card = db.Get(DefinitionKey);
        var effects = parts[0] == "tool" ? card.Trainer!.Effects : card.InPlayPokemon!.Abilities.First(a => a.Id == Move().AbilityId).Effects;
        return effects[int.Parse(parts[^1])].Then ?? new List<EffectData>();
    }

    /// <summary>
    /// The attack or Ability on the card this list belongs to; neither for a Trainer card's own effects. How <see cref="Id"/> holds them is part of the
    /// save format, so it is read here and nowhere else. (A method, not a property: a property would be written to saves.)
    /// </summary>
    public (string? AttackId, string? AbilityId) Move() => Kind switch
    {
        EffectListKind.AttackBeforeDamage or EffectListKind.AttackAfterDamage => (Id, null),
        EffectListKind.AttackChooseOption => (WithoutNumbers(Id, 2), null),
        EffectListKind.AbilityChooseOption => (null, WithoutNumbers(Id, 2)),
        EffectListKind.Ability => (null, Id),
        EffectListKind.ReactionThen when Id?.StartsWith(AbilityReaction, StringComparison.Ordinal) == true => (null, WithoutNumbers(Id[AbilityReaction.Length..], 1)),
        _ => (null, null),
    };
    private const string AbilityReaction = "ability:";
    /// <summary>An id without the numbers written after it, each behind a ':' (the id itself may hold one).</summary>
    private static string? WithoutNumbers(string? id, int numbers) => id?.Split(':') is { } parts && parts.Length > numbers ? string.Join(":", parts[..^numbers]) : null;

    /// <summary>The attack this list belongs to (attack kinds only).</summary>
    public AttackDefinition Attack(CardDatabase db) => db.Get(DefinitionKey).InPlayPokemon!.Attacks.First(a => a.Id == Id);

    /// <summary>The attack's effects split around its damage - rebuilt from the card, deterministically (attack kinds only).</summary>
    public AttackPlan Plan(CardDatabase db) => AttackPlan.Build(db.Registries, Attack(db).Effects);
}

/// <summary>What to do once an effect list has run to completion.</summary>
public enum FollowUpKind
{
    None,
    /// <summary>A played Trainer card goes to its owner's discard pile (not Stadiums, Tools or Fossils).</summary>
    DiscardTrainerCard,
    /// <summary>Record that a once-each-turn ability has been used.</summary>
    MarkAbilityUsed,
    /// <summary>Record that the acting player has used the Stadium's ability this turn.</summary>
    MarkStadiumUsed,
    /// <summary>The attack's own damage step: base damage + bonuses, then the after-damage effects.</summary>
    AttackDealDamage,
    /// <summary>The attack is over: end the turn (unless the game has been won).</summary>
    AttackEndTurn,
}

public sealed record FollowUp(FollowUpKind Kind, string? CardInstanceId = null, string? DefinitionKey = null, string? AbilityId = null)
{
    public static readonly FollowUp None = new(FollowUpKind.None);
}

/// <summary>
/// The part of a <see cref="ResolutionContext"/> that is DATA: everything except the engine services (state, card database, event bus, RNG), which are
/// re-attached when the frame runs. The shared mutable cells of a live context (consumed-choice flag, weakness, outcome, voided-damage flag) are copied in
/// and out, so a frame never aliases a context that is still running.
/// </summary>
public sealed record ResolutionSnapshot
{
    public required string ActingPlayerId { get; init; }
    public string? SourceInstanceId { get; init; }
    public EffectOrigin? DeclaredOrigin { get; init; }
    public Actions.ChoiceData Choice { get; init; } = Actions.ChoiceData.Empty;
    public bool ChoiceConsumed { get; init; }
    public List<string>? CurrentAttackCost { get; init; }
    public string? CurrentAttackId { get; init; }
    /// <summary>Left out of a save when null (the attacker's own attack), so a save made before it existed reads and compares the same.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CurrentAttackCardKey { get; init; }
    public WeaknessBonus? AttackWeakness { get; init; }
    public bool OutgoingDamageVoided { get; init; }
    public Dictionary<string, ResolvedResult> Results { get; init; } = new();
    public AttackOutcome Outcome { get; init; } = new();

    public static ResolutionSnapshot Of(ResolutionContext ctx) => new()
    {
        ActingPlayerId = ctx.ActingPlayerId,
        SourceInstanceId = ctx.SourceInstanceId,
        DeclaredOrigin = ctx.DeclaredOrigin,
        Choice = ctx.Choice,
        ChoiceConsumed = ctx.ChoiceConsumed.Value,
        CurrentAttackCost = ctx.CurrentAttackCost?.ToList(),
        CurrentAttackId = ctx.CurrentAttackId,
        CurrentAttackCardKey = ctx.CurrentAttackCardKey,
        AttackWeakness = CopyOf(ctx.AttackWeakness),
        OutgoingDamageVoided = ctx.OutgoingDamageVoided.Value,
        Results = new Dictionary<string, ResolvedResult>(ctx.Results),
        Outcome = CopyOf(ctx.Outcome),
    };

    /// <summary>A copy that shares no list or dictionary with this one.</summary>
    public ResolutionSnapshot Copy() => this with
    {
        CurrentAttackCost = CurrentAttackCost?.ToList(), AttackWeakness = CopyOf(AttackWeakness), Results = new Dictionary<string, ResolvedResult>(Results), Outcome = CopyOf(Outcome),
    };

    internal static WeaknessBonus? CopyOf(WeaknessBonus? w) =>
        w == null ? null : new WeaknessBonus { TargetInstanceId = w.TargetInstanceId, Amount = w.Amount, Consumed = w.Consumed };

    internal static AttackOutcome CopyOf(AttackOutcome o) => new()
    {
        PinnedDefenderId = o.PinnedDefenderId, PinnedDefenderOwnerId = o.PinnedDefenderOwnerId, DamageDealtYet = o.DamageDealtYet,
        DamageDealt = o.DamageDealt, DefenderInstanceId = o.DefenderInstanceId, DefenderKnockedOut = o.DefenderKnockedOut,
        CopiedFromKey = o.CopiedFromKey, CopiedAttackId = o.CopiedAttackId, CopiedCardKey = o.CopiedCardKey, ChosenOption = o.ChosenOption, TrainerToHand = o.TrainerToHand, RepeatDamage = o.RepeatDamage, PendingCoins = o.PendingCoins?.ToList(),
    };
}

/// <summary>Run an effect list from `StartIndex` (the effect that paused is re-run: every pausing primitive resolves its choice before changing anything).</summary>
public sealed record EffectsFrame(EffectListRef List, int StartIndex, FollowUp FollowUp, ResolutionSnapshot Context) : Continuation;

/// <summary>Waiting on the player who must choose a new Active Pokemon after a knockout; the answer is applied by this frame.</summary>
public sealed record PromotionFrame(string PlayerId, string ContextId, int CandidateCount) : Continuation;

/// <summary>A promotion that was needed while another choice was outstanding; it is raised when its turn comes.</summary>
public sealed record PromotionRequestFrame(string PlayerId) : Continuation;

/// <summary>The knockout of a Pokemon that has to wait for an earlier pending choice to be answered.</summary>
public sealed record KnockoutFrame(string PlayerId, string InstanceId, string? KilledByInstanceId = null, bool ReactionsAsked = false) : Continuation;

/// <summary>
/// `PlayerId`'s attack is over once everything above this frame has run: Knocked Out Active Pokemon are then replaced, and the turn ends. While it waits, the attack is under way
/// and nobody promotes, so all of its damage lands on the board as it was. `Then` is the second attack of one that is "used twice in a row" (Mega Kangaskhan ex): it follows the replacements,
/// and the turn ends after it.
/// </summary>
public sealed record AttackOverFrame(string PlayerId, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SecondAttackFrame? Then = null) : Continuation;

/// <summary>
/// The second use of an attack that is used twice in a row: `AttackerId` (still the Active Pokemon of `PlayerId`) hits whatever is the opponent's Active Pokemon now for `Damage`. `AttackId` and
/// `FromCardKey` name the attack as <see cref="Effects.ResolutionContext.CurrentAttackId"/> and <see cref="Effects.ResolutionContext.CurrentAttackCardKey"/> do. Its AttackOverFrame waits below it.
/// </summary>
public sealed record SecondAttackFrame(string PlayerId, string AttackerId, string AttackId, string? FromCardKey, int Damage) : Continuation;

/// <summary>Everything that happens at the end of `PlayerId`'s turn: the Pokemon Checkup, then end-of-turn reactions, then the next turn starts.</summary>
public sealed record TurnEndFrame(string PlayerId) : Continuation;

public sealed record StartTurnFrame(string PlayerId) : Continuation;

/// <summary>
/// A triggered ability's moment has come (a Pokemon was played from hand to evolve, or onto the Bench): offer it to its controller. Run without an answer, it checks that the ability can
/// still be used and, if so, raises the yes/no choice and waits as the receiver; run with the answer, it starts the ability's effects on "yes" and does nothing on "no".
/// </summary>
public sealed record TriggerOfferFrame(string PlayerId, string InstanceId, string AbilityId) : Continuation;
