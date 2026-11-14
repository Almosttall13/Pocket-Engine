namespace PocketEngine.Model;

/// <summary>The ten Energy types of the game (Game-Rules.md, "Deck configuration"), in their fixed display order. The one list the deck check and the Energy ordering both use.</summary>
public static class EnergyTypes
{
    public static readonly IReadOnlyList<string> All = new[]
        { "grass", "fire", "water", "lightning", "psychic", "fighting", "darkness", "metal", "dragon", "colorless" };

    /// <summary>The eight types a card can make out of the Energy Zone at random ("a random Energy from among [G] [R] [W] [L] [P] [F] [D] [M]"): the ten Energy types less Dragon and Colorless, which no Energy Zone produces.</summary>
    public static readonly IReadOnlyList<string> Producible = new[] { "grass", "fire", "water", "lightning", "psychic", "fighting", "darkness", "metal" };

    public static bool IsKnown(string? type) => type != null && All.Contains(type);

    /// <summary>The <see cref="EnergyType"/> a wire name ("fire") stands for. The engine keeps Energy as these names; a client that is offered one (the options of an "energyType" choice) reads it with this.</summary>
    public static EnergyType Parse(string type) =>
        TryParse(type, out var parsed) ? parsed : throw new ArgumentException($"'{type}' is not an Energy type (known: {string.Join(", ", All)})", nameof(type));

    public static bool TryParse(string? type, out EnergyType parsed)
    {
        parsed = default;
        return IsKnown(type) && Enum.TryParse(type, ignoreCase: true, out parsed);
    }
}
