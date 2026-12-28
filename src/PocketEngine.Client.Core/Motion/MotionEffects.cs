using System.Collections.Immutable;
using System.Text.Json;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Core;

/// <summary>How the marker of a Special Condition comes in, at the start of its step.</summary>
public enum MarkerEntrance
{
    /// <summary>Grows past its size and back.</summary>
    Swell,
    /// <summary>Stretches up and down like a flame.</summary>
    Flicker,
    /// <summary>Floats up to its place.</summary>
    Rise,
    /// <summary>Jumps from side to side.</summary>
    Jolt,
    /// <summary>Turns once.</summary>
    Spin,
}

/// <summary>What comes off a card that gets a Special Condition.</summary>
public enum ConditionParts
{
    /// <summary>Zs that float up and away.</summary>
    Zs,
    /// <summary>Small arcs of electricity that jump over the card.</summary>
    Arcs,
    /// <summary>Bubbles that rise through the card and pop above it.</summary>
    Bubbles,
    /// <summary>Spirals that spin a little as they drift off to all sides.</summary>
    Spirals,
    /// <summary>Flames that climb the card, and sparks.</summary>
    Flames,
}

/// <param name="Color">As #RRGGBB.</param>
/// <param name="Reach">How far it goes beyond the card, in dp.</param>
public sealed record GlowEffect(string Color, double Reach);
/// <param name="Color">The side a coin shows until it lands, which says nothing about its result, as #RRGGBB.</param>
/// <param name="Height">How high it flies, in dp at the normal text size.</param>
public sealed record CoinEffect(string Color, double Height, int Turns);
/// <param name="Color">As #RRGGBB.</param>
/// <param name="Tint">How much of the card's own colors its tint covers at its strongest, from 0 to 1.</param>
/// <param name="Count">How many of its parts come off the card.</param>
public sealed record ConditionEffect(string Color, double Tint, MarkerEntrance Enter, ConditionParts Parts, int Count);

/// <param name="Color">As #RRGGBB.</param>
/// <param name="Count">How many streaks.</param>
/// <param name="Time">How long they are seen at Normal speed, in milliseconds.</param>
public sealed record StreakEffect(string Color, int Count, int Time);
/// <summary>The energy effects (Milestone 9 E1).</summary>
/// <param name="Rush">Toward a card that evolves, which whites out meanwhile.</param>
/// <param name="Land">Out of a card that has evolved, once it lands.</param>
/// <param name="Burst">A Trainer explodes; a Stadium and a Tool do in colors of their own.</param>
/// <param name="Attack">From the sides of an attacker as it lands. Its color is that of the attack's Energy; the one here is for Colorless, whose own is as light as the table.</param>
/// <param name="Beam">From a Knocked Out card to where it goes.</param>
public sealed record EnergyEffects(StreakEffect Rush, StreakEffect Land, StreakEffect Burst, string Stadium, string Tool, StreakEffect Attack, StreakEffect Beam);

/// <summary>The colors and amounts of the match moments (Milestone 9 E2) and the energy effects (E1), from motion.json.</summary>
/// <param name="Told">For how much of a hit or a heal its number is on the card, from 0 to 1. The HP changes after that.</param>
/// <param name="Count">In how many steps a Pokémon's HP goes from one number to the other.</param>
public sealed record MotionEffects(GlowEffect Glow, CoinEffect Coin, double Told, int Count, ImmutableDictionary<StatusCondition, ConditionEffect> Conditions, EnergyEffects Energy)
{
    internal static MotionEffects Parse(JsonElement root)
    {
        if (!root.TryGetProperty("effects", out var effects)) throw new InvalidDataException("Motion data has no effects.");
        JsonElement glow = effects.GetProperty("glow"), coin = effects.GetProperty("coin");
        var conditions = ImmutableDictionary.CreateBuilder<StatusCondition, ConditionEffect>();
        foreach (var condition in effects.GetProperty("conditions").EnumerateObject())
            conditions[MotionStyles.Named<StatusCondition>(condition.Name)] = new(Color(condition.Value), condition.Value.GetProperty("tint").GetDouble(),
                MotionStyles.Named<MarkerEntrance>(condition.Value.GetProperty("enter").GetString()), MotionStyles.Named<ConditionParts>(condition.Value.GetProperty("parts").GetString()), condition.Value.GetProperty("count").GetInt32());
        foreach (var condition in Enum.GetValues<StatusCondition>())
            if (!conditions.ContainsKey(condition)) throw new InvalidDataException("Motion data has no effect for " + condition + ".");
        var read = new MotionEffects(new(Color(glow), glow.GetProperty("reach").GetDouble()), new(Color(coin), coin.GetProperty("height").GetDouble(), coin.GetProperty("turns").GetInt32()),
            effects.GetProperty("told").GetDouble(), effects.GetProperty("count").GetInt32(), conditions.ToImmutable(), Streaks(effects));
        if (!(read.Glow.Reach is > 0 and <= 60 && read.Coin.Height is >= 0 and <= 300) || !(read.Told is > 0 and < 1) || read.Coin.Turns is < 1 or > 10 || read.Count is < 1 or > 60
            || read.Conditions.Values.Any(c => !(c.Tint is >= 0 and <= 1) || c.Count is < 1 or > 30)) throw new InvalidDataException("An amount of a motion effect is out of range.");
        return read;
    }

    internal static StreakEffect Streaks(JsonElement of, string name, string color = "color")
    {
        var read = new StreakEffect(Color(of, color), of.GetProperty("count").GetInt32(), of.GetProperty("time").GetInt32());
        return read.Count is >= 1 and <= 60 && read.Time is >= 100 and <= 1000 ? read : throw new InvalidDataException("An amount of the effect '" + name + "' is out of range.");
    }

    private static EnergyEffects Streaks(JsonElement effects)
    {
        if (!effects.TryGetProperty("energy", out var energy)) throw new InvalidDataException("Motion data has no energy effects.");
        StreakEffect Read(string name, string color = "color")
        {
            return energy.TryGetProperty(name, out var of) ? Streaks(of, name, color) : throw new InvalidDataException("Motion data has no energy effect '" + name + "'.");
        }
        return new(Read("rush"), Read("land"), Read("burst"), Color(energy.GetProperty("burst"), "stadium"), Color(energy.GetProperty("burst"), "tool"), Read("attack", "colorless"), Read("beam"));
    }

    private static string Color(JsonElement of, string name = "color")
    {
        string color = (of.TryGetProperty(name, out var given) ? given.GetString() : null) ?? "";
        return color.Length == 7 && color[0] == '#' && color.AsSpan(1).IndexOfAnyExcept("0123456789ABCDEFabcdef") < 0 ? color : throw new InvalidDataException("'" + color + "' is not a color of the form #RRGGBB.");
    }
}
