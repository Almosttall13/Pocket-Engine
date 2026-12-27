using System.Collections.Immutable;

namespace PocketEngine.Client.Core;

/// <summary>
/// What a Pokémon TCG Pocket deck code carries (tools/deck-codes/README.md): a number for every copy of a card, Trainers first, and up to three Energy types. No name, and
/// no artwork: every printing of a card has the same number.
/// </summary>
/// <param name="Energy">The game's numbers for the Energy types (<see cref="EnergyNames"/>).</param>
public sealed record DeckCode(IReadOnlyList<int> Trainers, IReadOnlyList<int> Pokemon, IReadOnlyList<int> Energy)
{
    public const int DeckSize = 20, MaxEnergy = 3;
    /// <summary>Trainers are numbered from here, Pokémon below.</summary>
    public const int TrainerOffset = 10_000_000;

    /// <summary>The Energy type of each number the game uses.</summary>
    public static readonly ImmutableDictionary<int, string> EnergyNames = new Dictionary<int, string>
    {
        [1] = "grass", [2] = "fire", [3] = "water", [4] = "lightning", [5] = "psychic", [6] = "fighting", [7] = "darkness", [8] = "metal", [10] = "dragon", [11] = "colorless",
    }.ToImmutableDictionary();

    /// <summary>The text the QR code holds: Base64 of a count and three bytes a card for each group, then a count and a byte a type.</summary>
    public string ToText()
    {
        var bytes = new List<byte>(66);
        foreach (var group in new[] { Trainers, Pokemon })
        {
            bytes.Add((byte)group.Count);
            foreach (int id in group) bytes.AddRange([(byte)(id >> 16), (byte)(id >> 8), (byte)id]);
        }
        bytes.Add((byte)Energy.Count);
        bytes.AddRange(Energy.Select(e => (byte)e));
        return Convert.ToBase64String([.. bytes]);
    }

    /// <summary>
    /// Null for any text that is not exactly one whole deck, such as another app's QR code. That includes a deck with an Energy number that is not known, as in the
    /// import tool: without that Energy it would be another deck.
    /// </summary>
    public static DeckCode? Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var bytes = new byte[text.Length];
        if (!Convert.TryFromBase64String(text.Trim(), bytes, out int length)) return null;
        int offset = 0;
        if (Group(trainers: true) is not { } trainers || Group(trainers: false) is not { } pokemon) return null;
        if (trainers.Count + pokemon.Count != DeckSize || offset >= length) return null;
        int types = bytes[offset++];
        if (types > MaxEnergy || offset + types != length) return null;
        int[] energy = [.. bytes[offset..length].Select(b => (int)b)];
        return energy.Distinct().Count() == types && energy.All(EnergyNames.ContainsKey) ? new DeckCode(trainers, pokemon, energy) : null;

        List<int>? Group(bool trainers)
        {
            if (offset >= length) return null;
            int count = bytes[offset++];
            if (count > DeckSize || offset + 3 * count > length) return null;
            var ids = new List<int>(count);
            for (int k = 0; k < count; k++, offset += 3)
            {
                int id = bytes[offset] << 16 | bytes[offset + 1] << 8 | bytes[offset + 2];
                if (trainers ? id <= TrainerOffset : id is 0 or >= TrainerOffset) return null;
                ids.Add(id);
            }
            return ids;
        }
    }
}
