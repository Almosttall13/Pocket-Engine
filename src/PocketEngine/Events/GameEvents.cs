using System.Reflection;
using PocketEngine.Model;

namespace PocketEngine.Events;

/// <summary>Marks a payload field that is left OUT of the event when it is null (a field only some emitters of an event have). Every other field is always present, null or not.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class OmitWhenNullAttribute : Attribute { }

/// <summary>
/// One event the engine emits, as a typed record: its class name IS the event name ("TurnStarted"), its properties ARE the payload, in the order they are declared.
/// <see cref="ToPayload"/> turns a record into the loose payload dictionary that clients, logs and replays read: key = the property name in camelCase, value as is
/// (enums as their snake_case name), a null left out only when the property is <see cref="OmitWhenNullAttribute"/>. So an emitter cannot misspell a key or
/// forget a field, and a consumer can match on the type (<c>evt.Data is DamageApplied d</c>) - while the wire format stays what it always was.
/// </summary>
public abstract record GameEventData
{
    /// <summary>The event's name: the record's class name.</summary>
    public string EventType() => GetType().Name;

    private static readonly Dictionary<Type, (string Key, PropertyInfo Property, bool OmitWhenNull)[]> Shapes = new();

    public Dictionary<string, object?> ToPayload()
    {
        var type = GetType();
        (string Key, PropertyInfo Property, bool OmitWhenNull)[] shape;
        lock (Shapes)
        {
            if (!Shapes.TryGetValue(type, out shape!))
                Shapes[type] = shape = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                    .Where(p => p.DeclaringType != typeof(GameEventData))
                    .OrderBy(p => p.MetadataToken) // declaration order
                    .Select(p => (char.ToLowerInvariant(p.Name[0]) + p.Name[1..], p, p.GetCustomAttribute<OmitWhenNullAttribute>() != null))
                    .ToArray();
        }
        var payload = new Dictionary<string, object?>(shape.Length);
        foreach (var (key, property, omit) in shape)
        {
            var value = property.GetValue(this);
            if (value == null && omit) continue;
            payload[key] = value is Enum e ? EnumWire.NameOf(e) : value;
        }
        return payload;
    }
}

// ---- setup and turn flow
public sealed record GameStarted(string GameId, List<string> Players, string FirstPlayer, [property: OmitWhenNull] bool? Scenario = null) : GameEventData;
public sealed record Mulligan(string PlayerId, int Attempt) : GameEventData;
/// <summary>A player has placed their opening board. The placement is SECRET until both are in: the opponent sees only that it happened and how many are on the bench; BoardRevealed shows it.</summary>
public sealed record SetupPlacement(string PlayerId, string ActiveInstanceId, IReadOnlyList<string> BenchInstanceIds, int BenchCount = 0,
    [property: OmitWhenNull] string? Audience = null, [property: OmitWhenNull] List<string>? Redact = null) : GameEventData
{
    public static SetupPlacement Of(string playerId, string active, IReadOnlyList<string> bench) =>
        new(playerId, active, bench, bench.Count, playerId, new List<string> { "activeInstanceId", "benchInstanceIds" });
}
/// <summary>Both boards are placed and now face up: each player's Active and Bench, as {playerId, activeInstanceId, benchInstanceIds}.</summary>
public sealed record BoardRevealed([property: OmitWhenNull] List<Dictionary<string, object?>>? Placements = null) : GameEventData;
public sealed record TurnStarted(string PlayerId, int TurnNumber, string? EnergyGenerated, [property: OmitWhenNull] List<string>? ExtraEnergyGenerated = null) : GameEventData;
public sealed record PhaseChanged(string PlayerId, TurnPhase Phase) : GameEventData;
public sealed record TurnEnded(string PlayerId) : GameEventData;
public sealed record GameEnded(string? WinnerId, WinReason Reason) : GameEventData;
public sealed record PointAwarded(string PlayerId, int Points) : GameEventData;

// ---- cards moving
/// <summary>A card was drawn. Which card is known to the drawer only: everyone else sees THAT a card was drawn (see EventRedaction).</summary>
public sealed record CardDrawn(string PlayerId, string InstanceId,
    [property: OmitWhenNull] string? Audience = null, [property: OmitWhenNull] List<string>? Redact = null) : GameEventData
{
    public static CardDrawn Of(string playerId, string instanceId) => new(playerId, instanceId, playerId, new List<string> { "instanceId" });
}
public sealed record DrawFailedEmptyDeck(string PlayerId) : GameEventData;
/// <summary>A card was made from outside the game and put in a hand (Honey Gather's Sweet Honey), marked with `Tag` ("rental"). Which card is known to its owner only; everyone sees THAT one was made.</summary>
public sealed record CardCreated(string PlayerId, string InstanceId, string DefinitionKey, string Tag,
    [property: OmitWhenNull] string? Audience = null, [property: OmitWhenNull] List<string>? Redact = null) : GameEventData
{
    public static CardCreated Of(string playerId, string instanceId, string definitionKey, string tag) => new(playerId, instanceId, definitionKey, tag, playerId, new List<string> { "instanceId", "definitionKey" });
}
/// <summary>A draw found the hand full (`hand.maxSize`) and, under `drawAtLimit: "stop"`, drew nothing.</summary>
public sealed record DrawBlockedHandFull(string PlayerId, int Limit) : GameEventData;
/// <summary>A draw found the hand full and, under `drawAtLimit: "discard"`, the drawn card went to the discard pile instead.</summary>
public sealed record DrawDiscardedHandFull(string PlayerId, string InstanceId, string DefinitionKey, int Limit) : GameEventData;
public sealed record DeckShuffled(string PlayerId) : GameEventData;
/// <summary>`PlayerId` took a card of `FromPlayerId`'s out of their discard pile into their hand (Team Rocket's Thieving Machine). Public: a discard pile is public information, so both players see which card.</summary>
public sealed record CardTaken(string PlayerId, string FromPlayerId, string InstanceId, string DefinitionKey) : GameEventData;
/// <summary>A deck search finished. What was found is the searcher's to know; everyone sees how many (see EventRedaction).</summary>
public sealed record SearchResolved(string PlayerId, object? Found, int Count = 0,
    [property: OmitWhenNull] string? Audience = null, [property: OmitWhenNull] List<string>? Redact = null) : GameEventData
{
    public static SearchResolved Of(string playerId, IReadOnlyList<string> found) =>
        new(playerId, found, found.Count, playerId, new List<string> { "found" });
}
/// <summary>A player's hand was shown (Hand Scope, Psy Report). Which cards were in it is for the viewer it was shown to (`audience`); everyone else sees only how many (see EventRedaction). The owner already knows their own hand from their view of the game.</summary>
public sealed record HandRevealed(string PlayerId, string ViewerId, object? Cards, int Count,
    [property: OmitWhenNull] string? Audience = null, [property: OmitWhenNull] List<string>? Redact = null, [property: OmitWhenNull] bool? Partial = null) : GameEventData
{
    /// <summary>Only some of the hand was looked at ("a random card from your opponent's hand"): `partial` is true, and everyone knows that it was not the whole hand.</summary>
    public static HandRevealed Some(string ownerId, string viewerId, IReadOnlyList<Dictionary<string, string>> cards) => Of(ownerId, viewerId, cards) with { Partial = true };
    public static HandRevealed Of(string ownerId, string viewerId, IReadOnlyList<Dictionary<string, string>> cards) =>
        new(ownerId, viewerId, cards, cards.Count, viewerId, new List<string> { "cards" });
}
/// <summary>Cards in a player's hand were shown to EVERYONE (Honey Rush reveals every Sweet Honey in hand). Public: not redacted.</summary>
public sealed record CardsRevealed(string PlayerId, object? Cards, int Count) : GameEventData
{
    public static CardsRevealed Of(string ownerId, IReadOnlyList<Dictionary<string, string>> cards) => new(ownerId, cards, cards.Count);
}
/// <summary>Cards in a player's DECK were shown to EVERYONE (Looker: the opponent reveals the Supporters in their deck). Public: not redacted. The order of the deck is not shown, only which cards are in it.</summary>
public sealed record DeckRevealed(string PlayerId, object? Cards, int Count) : GameEventData
{
    public static DeckRevealed Of(string ownerId, IReadOnlyList<Dictionary<string, string>> cards) => new(ownerId, cards, cards.Count);
}
/// <summary>The top cards of a deck were looked at (Pokedex, Data Scan, Mythical Slab). `toHand` / `toBottom` count what was then moved. Which cards is for the player who looked.</summary>
public sealed record DeckLooked(string PlayerId, string ViewerId, object? Cards, int Count, int ToHand = 0, int ToBottom = 0,
    [property: OmitWhenNull] string? Audience = null, [property: OmitWhenNull] List<string>? Redact = null) : GameEventData
{
    public static DeckLooked Of(string ownerId, string viewerId, IReadOnlyList<Dictionary<string, string>> cards, int toHand, int toBottom) =>
        new(ownerId, viewerId, cards, cards.Count, toHand, toBottom, viewerId, new List<string> { "cards" });
}
/// <summary>A player's whole hand was shuffled into their deck (Red Card, Mars, Mimic).</summary>
public sealed record HandShuffledIntoDeck(string PlayerId, int Count) : GameEventData;
/// <summary>A Pokemon left the board without being Knocked Out: its cards went to the hand or were shuffled into the deck.</summary>
public sealed record PokemonReturned(string PlayerId, string InstanceId, string Destination, IReadOnlyList<string> CardIds) : GameEventData;
/// <summary>A Pokemon's top evolution card was put into its owner's hand and it went back one stage (Celebi's Temporal Leaves).</summary>
public sealed record PokemonDevolved(string PlayerId, string InstanceId, string RemovedInstanceId, string RemovedDefinitionKey, string NewDefinitionKey) : GameEventData;
/// <summary>An effect set what HP a Pokemon has left (Xatu's Life Drain, Bidoof's Super Fang). Not damage.</summary>
public sealed record RemainingHpChanged(string PlayerId, string InstanceId, int HpBefore, int HpAfter) : GameEventData;
/// <summary>All the damage on one Pokemon was moved to another (Dusknoir's Shadow Void).</summary>
public sealed record DamageMoved(string PlayerId, string FromInstanceId, string ToInstanceId, int Amount) : GameEventData;
/// <summary>Cards went from a hand or discard pile into their owner's deck. When the effect shows them (`public: true`: Prank Spinner, Krookodile, Amoonguss) `cards` lists them for everyone. When a card left a hand
/// face down (May, Area Zero) only its owner is told which (see EventRedaction): everyone else sees how many.</summary>
public sealed record CardsShuffledIntoDeck(string PlayerId, int Count, object? Cards,
    [property: OmitWhenNull] string? Audience = null, [property: OmitWhenNull] List<string>? Redact = null) : GameEventData;
public sealed record CardsDiscarded(string? PlayerId, int Count) : GameEventData;
/// <summary>A Trainer card was played from the hand. `InstanceId` is the copy that was played: public, because the card is face up from here on.</summary>
public sealed record TrainerPlayed(string PlayerId, string DefinitionKey, TrainerKind Kind, [property: OmitWhenNull] string? InstanceId = null) : GameEventData;
/// <summary>A player used the Stadium in play's ability (Arcade, Area Zero, ...).</summary>
public sealed record StadiumAbilityUsed(string PlayerId, string InstanceId, string AbilityId) : GameEventData;
/// <summary>The Stadium in play's own trigger ran (Hiking Trail, Soothing Shore at the end of a turn).</summary>
public sealed record StadiumTriggered(string PlayerId, string InstanceId, string Event) : GameEventData;
public sealed record StadiumDiscarded(string PlayerId, string InstanceId, string DefinitionKey, string ReplacedBy) : GameEventData;
public sealed record ToolAttached(string PlayerId, string InstanceId, string DefinitionKey) : GameEventData;

// ---- the board
public sealed record PokemonPlayed(string PlayerId, string InstanceId, string DefinitionKey, [property: OmitWhenNull] bool? FromEffect = null, [property: OmitWhenNull] bool? FromTrainer = null) : GameEventData;
public sealed record PokemonEvolved(string PlayerId, string InstanceId, string PreviousDefinitionKey, string NewDefinitionKey, [property: OmitWhenNull] bool? FromEffect = null) : GameEventData;
/// <summary>A Pokemon evolved, or moved from the Active Spot to the Bench, so every effect that was on it ended (CardInstance.EndEffects): `count` of them. Effects on other Pokemon are untouched. Only emitted when there was at least one.</summary>
public sealed record EffectsEnded(string PlayerId, string InstanceId, int Count) : GameEventData;
public sealed record RetreatDeclared(string PlayerId, string NewActiveInstanceId) : GameEventData;
/// <summary>An effect switched `PlayerId`'s Active Pokemon (Sabrina, U-turn): `InstanceId` came in from the Bench, and `BenchedInstanceId` took its Bench slot. A retreat is a <see cref="RetreatDeclared"/>.</summary>
public sealed record ActiveSwitched(string PlayerId, string InstanceId, string BenchedInstanceId) : GameEventData;
public sealed record ActivePromoted(string PlayerId, string InstanceId) : GameEventData;
/// <summary>
/// `definitionKey` is what the Pokemon WAS (its top card): once it is in the discard pile an evolved Pokemon is separate cards again, and its id names the Basic at the bottom.
/// `Spot` is where it was when it was Knocked Out: "active" or "bench N" (from 1, as <see cref="SpotMarked"/> names it). `Destination` is where the cards it was made of
/// (`CardIds`, bottom to top) went: "discard" or "hand" (Rescue Scarf). Its Energy goes to the Energy Discard Pile and its Tools to the discard pile either way.
/// </summary>
public sealed record PokemonKnockedOut(string PlayerId, string InstanceId, string DefinitionKey, [property: OmitWhenNull] string? Spot = null,
    [property: OmitWhenNull] string? Destination = null, [property: OmitWhenNull] IReadOnlyList<string>? CardIds = null) : GameEventData;
/// <summary>As <see cref="PokemonKnockedOut"/>: `definitionKey` is the Pokemon's top card.</summary>
public sealed record PokemonDiscarded(string PlayerId, string InstanceId, string DefinitionKey) : GameEventData;

// ---- energy
public sealed record EnergyAttached(string PlayerId, string InstanceId, string? EnergyType, string? Source) : GameEventData;
public sealed record EnergyDiscarded(string PlayerId, string InstanceId, string? EnergyType, int Count) : GameEventData;
public sealed record EnergyMoved(string PlayerId, string DestinationInstanceId, string? EnergyType, int Count) : GameEventData;

// ---- attacks, damage, conditions
public sealed record AbilityUsed(string PlayerId, string InstanceId, string AbilityId) : GameEventData;
public sealed record AttackDeclared(string PlayerId, string AttackId, string AttackerInstanceId, [property: OmitWhenNull] string? FromCardKey = null) : GameEventData;
/// <summary>An attack was chosen to be used as the attack being resolved (Mew ex's Genome Hacking): the card it is printed on and its id.</summary>
public sealed record AttackCopied(string PlayerId, string AttackerInstanceId, string FromCardKey, string AttackId) : GameEventData;
public sealed record AttackFailedConfusion(string PlayerId) : GameEventData;
public sealed record AttackFailedDenial(string PlayerId) : GameEventData;
public sealed record AttackGateCheck(string PlayerId, object? Gate, bool Succeeded) : GameEventData;
public sealed record ConfusionCheck(string PlayerId, bool Succeeded) : GameEventData;
/// <summary>
/// The coins an Asleep or Burned Pokemon's owner flipped for it at the Checkup, in order (true for heads). `Recovered`: every one was heads, so the Special Condition ends, and a
/// <see cref="StatusCleared"/> follows. Not an effect's coins: nothing that changes or answers a <see cref="CoinsFlipped"/> has a say in these.
/// </summary>
public sealed record RecoveryCoinsFlipped(string PlayerId, string InstanceId, string Status, IReadOnlyList<bool> Results, bool Recovered) : GameEventData;
/// <summary>Coins were flipped for an effect. `SourceInstanceId` is the card whose effect flipped them (the attacking Pokemon, a Pokemon using an Ability, a Trainer card), when there is one.</summary>
public sealed record CoinsFlipped(string PlayerId, int Coins, int Heads, object? Results, [property: OmitWhenNull] bool? UntilTails = null,
    [property: OmitWhenNull] string? SourceInstanceId = null) : GameEventData;
/// <summary>
/// A Pokemon took `Amount` damage (after every modifier and any Reaction's edit). `Reason` says where it came from. `WeaknessBonus` is what Weakness added to this hit
/// BEFORE the defender's reductions (so `Amount` can be less than the damage without it); it is left out when Weakness did not apply. Weakness applies once per attack, to the
/// hit on the Pokemon that was the Defending Pokemon when the attack was declared, so only that hit carries it. A hit cut to nothing emits no DamageApplied.
/// `HpBefore` and `HpAfter` are the Pokemon's remaining HP just before and just after this hit (never below 0), so a client can show the hit on the card even when
/// the Pokemon is Knocked Out and gone from the board by the time it draws. A Pokemon that then avoids the Knockout says so in a following <see cref="KnockoutAvoided"/>.
/// </summary>
public sealed record DamageApplied(string PlayerId, string InstanceId, int Amount, string? SourceInstanceId, DamageReason Reason, [property: OmitWhenNull] int? WeaknessBonus = null,
    [property: OmitWhenNull] int? HpBefore = null, [property: OmitWhenNull] int? HpAfter = null) : GameEventData;
/// <summary>A Reaction changed the damage an attack was about to do (Bastiodon's -100, Togekiss's coin flip, Mimikyu ex's Disguise). DamageApplied follows with `After`, unless that is 0.</summary>
public sealed record DamageIntercepted(string PlayerId, string InstanceId, int Before, int After) : GameEventData;
/// <summary>A Pokemon that would have been Knocked Out stays in play (Conkeldurr's Guts, Hala): it is left with `RemainingHp`.</summary>
public sealed record KnockoutAvoided(string PlayerId, string InstanceId, int RemainingHp) : GameEventData;
/// <summary>A Reaction changed what a Knockout is worth (Dusknoir: nothing; Iris: one more). `PlayerId` owns the Knocked Out Pokemon.</summary>
/// <summary>A Knocked Out Pokemon went to its owner's hand instead of the discard pile (`KnockoutDestination`: Rescue Scarf); CardIds are the cards it is made of. Follows PokemonKnockedOut.</summary>
/// <summary>Pokemon Tools went from the Pokemon they were attached to into their owner's hand (`Discard` with `destination: "hand"`: Elesa). Public: the Tools were face up.</summary>
public sealed record ToolsReturnedToHand(string PlayerId, IReadOnlyList<string> CardIds) : GameEventData;
public sealed record KnockedOutToHand(string PlayerId, string InstanceId, IReadOnlyList<string> CardIds) : GameEventData;
public sealed record KnockoutPointsChanged(string PlayerId, string InstanceId, int Before, int After) : GameEventData;
/// <summary>An Energy attached to a Pokemon became another type (Smeargle).</summary>
public sealed record EnergyTypeChanged(string PlayerId, string InstanceId, string From, string To) : GameEventData;
/// <summary>The Energy Zone threw away the Energy it had generated and made another (Rainbow Cave).</summary>
public sealed record EnergyZoneRerolled(string PlayerId, string Discarded, string? EnergyType) : GameEventData;
/// <summary>The type of the next Energy a player's Zone will generate was set (Porygon-Z). `PlayerId` is the player whose Zone it is.</summary>
public sealed record NextEnergyChanged(string PlayerId, string EnergyType) : GameEventData;
/// <summary>The Energy Preview was rolled (ruleset `turn.energyPreview`): `PlayerId`'s Zone will generate `EnergyType` next. `Cause`: "setup" (the first one, before turn 1), "generated" (the Zone just generated, so the next one is shown) or "rainbowCave". Public. Porygon-Z's change is a `NextEnergyChanged`.</summary>
public sealed record EnergyPreviewUpdated(string PlayerId, string EnergyType, string Cause) : GameEventData;
/// <summary>A card's effect is being used as the effect of another card or Ability (Penny, Smeargle). `FromPlayerId` owns the Supporter; `Zone` is where it was ("deck" | "hand").</summary>
public sealed record NextCoinForced(string PlayerId) : GameEventData;
public sealed record CoinsRerolled(string PlayerId, string HolderInstanceId) : GameEventData;
/// <summary>A Choose resolved: `OptionId` is the option that will run. `Asked` is false when only one option was on offer, so nobody was asked. Public: the card text is public.</summary>
/// <summary>A played Item went back to its owner's hand instead of the discard pile (ReturnTrainerToHand: Lucky Ice Pop). Public: the card was played face up.</summary>
public sealed record TrainerReturnedToHand(string PlayerId, string InstanceId, string DefinitionKey) : GameEventData;
public sealed record ModeChosen(string PlayerId, string? SourceInstanceId, string OptionId, bool Asked) : GameEventData;
public sealed record SupporterCopied(string PlayerId, string FromPlayerId, string DefinitionKey, string Zone) : GameEventData;
public sealed record DamageHealed(string PlayerId, string InstanceId, int Amount) : GameEventData;
public sealed record StatusApplied(string PlayerId, string InstanceId, string? Status) : GameEventData;
public sealed record StatusCleared(string PlayerId, string InstanceId, string Status) : GameEventData;
public sealed record StatusRemoved(string PlayerId, string InstanceId, object? Status) : GameEventData;

// ---- denials, reactions, prevention
public sealed record ActionDenied(string Kind, string PlayerId, string InstanceId) : GameEventData;
public sealed record DenialApplied(string Kind, string PlayerId, [property: OmitWhenNull] string? InstanceId = null) : GameEventData;
public sealed record EffectPrevented(string PlayerId, string InstanceId, string? SourceInstanceId) : GameEventData;
public sealed record ReactionTriggered(string PlayerId, string InstanceId, string Event, string? SourceInstanceId) : GameEventData;
/// <summary>A Reaction was left on a spot of `PlayerId`'s (`anchor: "spot"`): `Spot` is "active" or "bench N" (from 1), `InstanceId` the Pokemon in it now, `Turn` the turn it answers on (null: every turn). Public: both players see the spot chosen.</summary>
public sealed record SpotMarked(string PlayerId, string Spot, string InstanceId, string? Event, int? Turn, string SourcePlayerId) : GameEventData;
/// <summary>A Reaction left on a spot of `PlayerId`'s answered its event: `InstanceId` is the Pokemon in the spot now, or null when the spot was empty and nothing happened.</summary>
public sealed record SpotReactionTriggered(string PlayerId, string Spot, string? InstanceId, string Event, string SourcePlayerId) : GameEventData;

// ---- choices. `Audience`/`Redact` mark hidden information: see EventRedaction.
public sealed record ChoicePending(string PlayerId, string ContextId, string Kind, object? Options, object? Candidates, string? Prompt, string? Visibility,
    [property: OmitWhenNull] string? Audience = null, [property: OmitWhenNull] List<string>? Redact = null) : GameEventData;
/// <summary>
/// A selection was made. When it was made from hidden cards, `Audience` lists EVERY player entitled to see what was on offer and what was taken (the chooser, and the owner of
/// a hand being chosen from), and `Redact` hides `selected` and `candidateCount` from everyone else: how many candidates there were says how many matching cards a hand or deck holds.
/// </summary>
public sealed record TargetsSelected(string? ContextId, string? EffectId, string Mode, string Resolution, string? Chooser, int CandidateCount, object? Selected,
    [property: OmitWhenNull] IReadOnlyList<string>? Audience = null, [property: OmitWhenNull] List<string>? Redact = null) : GameEventData;
