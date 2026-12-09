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
    public static string Wire<T>(this T value) where T : struct, Enum => NameOf(value);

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

/// <summary>What a card is. Written "pokemon" | "trainer" in card files.</summary>
[JsonConverter(typeof(SnakeCaseEnumConverter<CardType>))]
public enum CardType { Pokemon, Trainer }

/// <summary>A Pokemon's evolution stage. Written "basic" | "stage1" | "stage2" in card files.</summary>
[JsonConverter(typeof(SnakeCaseEnumConverter<PokemonStage>))]
public enum PokemonStage { Basic, Stage1, Stage2 }

/// <summary>A Trainer card's kind. Written "item" | "supporter" | "stadium" | "tool" in card files; <c>Wire()</c> is also the name a Denial or a card filter uses for it.</summary>
[JsonConverter(typeof(SnakeCaseEnumConverter<TrainerKind>))]
public enum TrainerKind { Item, Supporter, Stadium, Tool }
