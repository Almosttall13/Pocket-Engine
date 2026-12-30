using System.Text.Json;
using System.Text.Json.Serialization;

namespace PocketEngine.Model;

/// <summary>
/// Reads and writes an enum as its camelCase name ("OpponentNextTurn" -> "opponentNextTurn"): the spelling card files have always used. A word that is not one of
/// the values is refused at load, and the refusal lists the values that are allowed (the JSON path is added by the loader).
/// </summary>
public sealed class CamelCaseEnumConverter<T> : JsonConverter<T> where T : struct, Enum
{
    private static readonly Dictionary<string, T> ByName = Enum.GetValues<T>().ToDictionary(v => v.Camel(), StringComparer.Ordinal);

    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var word = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
        if (word != null && ByName.TryGetValue(word, out var v)) return v;
        throw new JsonException($"'{word ?? reader.TokenType.ToString()}' is not a valid {typeof(T).Name} (allowed: {string.Join(", ", ByName.Keys)})");
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WriteStringValue(Enum.IsDefined(value) ? value.Camel() : throw new JsonException($"{typeof(T).Name} value {Convert.ToInt64(value)} is not defined"));
}

/// <summary>The five Special Conditions. Written "asleep" | "burned" | "confused" | "paralyzed" | "poisoned". Declaration order is the order they are listed in, saved and shown.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<StatusCondition>))]
public enum StatusCondition { Asleep, Burned, Confused, Paralyzed, Poisoned }

/// <summary>The ten Energy types, in their fixed display order. Written "grass" | "fire" | ... | "colorless".</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<EnergyType>))]
public enum EnergyType { Grass, Fire, Water, Lightning, Psychic, Fighting, Darkness, Metal, Dragon, Colorless }

/// <summary>Whose damage a modifier changes. Written "outgoing" | "incoming".</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<Direction>))]
public enum Direction { Outgoing, Incoming }

/// <summary>What a modifier is attached to. Written "instance" | "team" | "global" | "opponent" (a passive only: it reaches the Pokemon of the holder's opponent - Goomy's "attacks used by your opponent's Active Pokemon cost 1 more") (docs/damage-modifier-schema.md).</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<Binding>))]
public enum Binding { Instance, Team, Global, Opponent }

/// <summary>
/// Where a timed Reaction lives. Written "pokemon" (the default: on the Pokemon its `target` names, which it follows wherever it goes and loses with it) | "spot" (on the SPOT that Pokemon is in -
/// the Active Spot or one Bench position - when the Reaction is left: at its event it acts on whatever Pokemon is in that spot then, and it outlives the Pokemon that left it). "Choose a spot ...
/// At the end of your opponent's next turn, do 70 damage to the Pokemon in the spot you chose" (Meowscarada ex, Armaldo). See docs/cards/schemas/reaction-schema.md, "Spot Reactions".
/// </summary>
[JsonConverter(typeof(CamelCaseEnumConverter<ReactionAnchor>))]
public enum ReactionAnchor { Pokemon, Spot }

/// <summary>How long an effect lasts. Written "instant" | "thisTurn" | "opponentNextTurn" | "yourNextTurn" | "permanent" | "untilLeavesActive".</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<Duration>))]
public enum Duration { Instant, ThisTurn, OpponentNextTurn, YourNextTurn, Permanent, UntilLeavesActive }

/// <summary>The event a Reaction answers. Written "damaged" | "energyAttachedFromZone" | "toolAttached" | "endOfTurn" ...</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<ReactionTrigger>))]
public enum ReactionTrigger { Damaged, EnergyAttachedFromZone, ToolAttached, EndOfTurn, PokemonCheckup, StartOfTurn, DamageIncoming, WouldBeKnockedOut, KnockedOut, KnockedOutOpponent, OpponentRetreated }

/// <summary>Who picks the replacement for a Switch. Written "controller" | "opponent".</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<Chooser>))]
public enum Chooser { Controller, Opponent }

/// <summary>Which cost a CostModifier adjusts. Written "retreat" | "attack".</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<CostKind>))]
public enum CostKind { Retreat, Attack }

/// <summary>How an AttachEnergy spreads over several Pokemon. Written "each" | "playerChoice".</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<Distribution>))]
public enum Distribution { Each, PlayerChoice }

/// <summary>A condition on attempting a denied action. Written "coinFlip".</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<DenialGate>))]
public enum DenialGate { CoinFlip }

/// <summary>What a card made from outside the game is marked as (CreateCard `tag`). Written "rental".</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<CardTag>))]
public enum CardTag { Rental }

/// <summary>Where the cards a LookAtDeck looked at but did not take go. Written "bottom" | "shuffle"; omitted, they stay on top.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<DeckRemainder>))]
public enum DeckRemainder { Bottom, Shuffle }

/// <summary>Whose attacks a CopyAttack may copy. Written "defending" | "opponentPokemon" | "opponentHandAndDeck" | "ownBench".</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<CopySource>))]
public enum CopySource { Defending, OpponentPokemon, OpponentHandAndDeck, OwnBench }

/// <summary>What a CopyAttack does when the user cannot pay for the attack it chose. Written "nothing".</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<UnpayableAction>))]
public enum UnpayableAction { Nothing }

/// <summary>How several coins combine. Written "all" | "any" | "each".</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<FlipMode>))]
public enum FlipMode { All, Any, Each }

/// <summary>`status` on a cure: one condition, or - when omitted or written "all" - every condition on the Pokemon.</summary>
public sealed class StatusOrAllConverter : JsonConverter<StatusCondition?>
{
    public override bool HandleNull => true;
    public override StatusCondition? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        var word = reader.GetString();
        if (word == "all") return null;
        if (word != null && Enum.TryParse<StatusCondition>(word, ignoreCase: true, out var s) && Enum.IsDefined(s)) return s;
        throw new JsonException($"'{word}' is not a Special Condition (asleep, burned, confused, paralyzed, poisoned, or all)");
    }
    public override void Write(Utf8JsonWriter writer, StatusCondition? value, JsonSerializerOptions options)
    {
        if (value is null) writer.WriteNullValue(); else writer.WriteStringValue(value.Value.ToString().ToLowerInvariant());
    }
}

public static class EffectEnumNames
{
    /// <summary>camelCase wire spelling of an enum value.</summary>
    public static string Camel<T>(this T value) where T : struct, Enum { var s = value.ToString(); return char.ToLowerInvariant(s[0]) + s[1..]; }
}

/// <summary>The keyword forms of an effect's `energyType`, besides a type: every Energy ("all"), any type ("any"), or a seeded random pick ("random").</summary>
public enum EnergyKeyword { All, Any, Random }

/// <summary>
/// What an effect's `energyType` says: one <see cref="EnergyType"/>, or one of the keywords <see cref="EnergyKeyword"/> ("all" | "any" | "random"). Exactly one of
/// the two is set. Written as the bare word; an unknown word is refused at load.
/// </summary>
[JsonConverter(typeof(EnergyChoiceConverter))]
public readonly record struct EnergyChoice
{
    public EnergyType? Type { get; }
    public EnergyKeyword? Keyword { get; }
    private EnergyChoice(EnergyType? type, EnergyKeyword? keyword) { Type = type; Keyword = keyword; }

    public static EnergyChoice Of(EnergyType type) => new(type, null);
    public static EnergyChoice Of(EnergyKeyword keyword) => new(null, keyword);
    public static implicit operator EnergyChoice(EnergyType type) => Of(type);
    public static implicit operator EnergyChoice(EnergyKeyword keyword) => Of(keyword);

    /// <summary>The wire name of the type, or null when this is a keyword.</summary>
    public string? TypeName => Type?.Camel();
    public bool IsAll => Keyword == EnergyKeyword.All;
    public bool IsAny => Keyword == EnergyKeyword.Any;
    public bool IsRandom => Keyword == EnergyKeyword.Random;
    /// <summary>True when it names a type, rather than a keyword.</summary>
    public bool IsType => Type != null;

    public override string ToString() => Type != null ? Type.Value.Camel() : Keyword != null ? Keyword.Value.Camel() : "";

    public static bool TryParse(string? word, out EnergyChoice choice)
    {
        choice = default;
        if (word == null) return false;
        if (Enum.TryParse<EnergyType>(word, true, out var t) && Enum.IsDefined(t)) { choice = Of(t); return true; }
        if (Enum.TryParse<EnergyKeyword>(word, true, out var k) && Enum.IsDefined(k)) { choice = Of(k); return true; }
        return false;
    }
}

public sealed class EnergyChoiceConverter : JsonConverter<EnergyChoice>
{
    public override EnergyChoice Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var word = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
        if (EnergyChoice.TryParse(word, out var c)) return c;
        throw new JsonException($"'{word}' is not an Energy type (grass, fire, water, lightning, psychic, fighting, darkness, metal, dragon, colorless) or all / any / random");
    }
    public override void Write(Utf8JsonWriter writer, EnergyChoice value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
}
