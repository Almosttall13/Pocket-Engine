using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PocketEngine.Model;

/// <summary>
/// Serializes an enum as its snake_case name ("InProgress" -> "in_progress"), so a save, an event payload and a ruleset file spell it the way they always have:
/// turning a string field into an enum changes the code's type checking, not the persisted format.
/// </summary>
public sealed class SnakeCaseEnumConverter<T> : JsonStringEnumConverter<T> where T : struct, Enum
{
    public SnakeCaseEnumConverter() : base(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false) { }
}

public static class EnumWire
{
    /// <summary>The persisted / on-the-wire spelling of an enum value: snake_case, e.g. <c>GameStatus.InProgress</c> is "in_progress".</summary>
    public static string Wire<T>(this T value) where T : struct, Enum => Names<T>.Known.TryGetValue(value, out var name) ? name : NameOf(value);

    private static class Names<T> where T : struct, Enum
    {
        public static readonly Dictionary<T, string> Known = Enum.GetValues<T>().Distinct().ToDictionary(v => v, v => NameOf(v));
    }

    /// <summary>The same spelling for an enum value whose type is only known at run time (the event payload builder).</summary>
    public static string NameOf(Enum value) =>
        Enum.IsDefined(value.GetType(), value) ? Regex.Replace(value.ToString(), "(?<=[a-z0-9])(?=[A-Z])", "_").ToLowerInvariant() : $"<unknown {Convert.ToInt64(value)}>";
}

/// <summary>Where a game is in its life. Saved as "setup" | "in_progress" | "finished".</summary>
[JsonConverter(typeof(SnakeCaseEnumConverter<GameStatus>))]
public enum GameStatus { Setup, InProgress, Finished }

/// <summary>The part of a turn being played. Saved as "draw" | "action" | "attack".</summary>
[JsonConverter(typeof(SnakeCaseEnumConverter<TurnPhase>))]
public enum TurnPhase { Draw, Action, Attack }

/// <summary>Why a finished game ended. Saved as "points" | "no_pokemon_to_promote" | "deck_empty" | "turn_limit" (a draw: the ruleset's <c>turn.maxTurns</c> were played) | "concede" (a player gave up; the other player won).</summary>
[JsonConverter(typeof(SnakeCaseEnumConverter<WinReason>))]
public enum WinReason { Points, NoPokemonToPromote, DeckEmpty, TurnLimit, Concede }

/// <summary>
/// Where a hit of damage came from (<c>DamageApplied.reason</c>). Saved as "attack" | "recoil" | "ability" | "trainer" | "reaction" | "poison" | "burn" | "other".
/// Weakness is not a reason: it is part of an attack's damage, reported beside the reason as <c>weaknessBonus</c>.
/// </summary>
[JsonConverter(typeof(SnakeCaseEnumConverter<DamageReason>))]
public enum DamageReason
{
    /// <summary>An attack's damage to the opponent: its printed damage and bonuses, or one of its `Damage` effects (a bench snipe).</summary>
    Attack,
    /// <summary>An attack's damage to the attacker's OWN Pokemon (a self-damage penalty).</summary>
    Recoil,
    /// <summary>An Ability's damage (Greninja's Water Shuriken).</summary>
    Ability,
    /// <summary>A Trainer card's damage (Bolt).</summary>
    Trainer,
    /// <summary>A Reaction's damage (Rocky Helmet hurting the attacker).</summary>
    Reaction,
    /// <summary>Poison, at the Pokemon Checkup.</summary>
    Poison,
    /// <summary>Burn, at the Pokemon Checkup.</summary>
    Burn,
    /// <summary>Anything else (a Stadium's end-of-turn effect, a primitive registered from outside the engine).</summary>
    Other,
}

/// <summary>What a card is. Written "pokemon" | "trainer" in card files.</summary>
[JsonConverter(typeof(SnakeCaseEnumConverter<CardType>))]
public enum CardType { Pokemon, Trainer }

/// <summary>A Pokemon's evolution stage. Written "basic" | "stage1" | "stage2" in card files.</summary>
[JsonConverter(typeof(SnakeCaseEnumConverter<PokemonStage>))]
public enum PokemonStage { Basic, Stage1, Stage2 }

/// <summary>A Trainer card's kind. Written "item" | "supporter" | "stadium" | "tool" in card files; <c>Wire()</c> is also the name a Denial or a card filter uses for it.</summary>
[JsonConverter(typeof(SnakeCaseEnumConverter<TrainerKind>))]
public enum TrainerKind { Item, Supporter, Stadium, Tool }
