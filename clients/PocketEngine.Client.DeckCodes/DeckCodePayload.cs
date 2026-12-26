namespace PocketEngine.Client.DeckCodes;

/// <summary>What a deck code carries (tools/deck-codes/README.md, "Decoding and identity resolution"): card identities, Trainers first, and Energy values.</summary>
public sealed record DeckCodePayload(IReadOnlyList<int> Trainers, IReadOnlyList<int> Pokemon, IReadOnlyList<int> Energy)
{
    public const int DeckSize = 20;
    private const int TrainerOffset = 10_000_000;

    /// <summary>False for any text that is not exactly one whole deck, such as another app's QR code.</summary>
    public static bool TryParse(string text, out DeckCodePayload? payload)
    {
        payload = null;
        var bytes = new byte[text.Length];
        if (!Convert.TryFromBase64String(text.Trim(), bytes, out int length)) return false;
        int offset = 0;
        if (Group(trainer: true) is not { } trainers || Group(trainer: false) is not { } pokemon) return false;
        if (trainers.Count + pokemon.Count != DeckSize || offset >= length) return false;
        int energyCount = bytes[offset++];
        if (energyCount > 3 || offset + energyCount != length) return false;
        var energy = bytes[offset..length].Select(b => (int)b).ToArray();
        if (energy.Any(e => e is not ((>= 1 and <= 8) or 10 or 11)) || energy.Distinct().Count() != energyCount) return false;
        payload = new DeckCodePayload(trainers, pokemon, energy);
        return true;

        List<int>? Group(bool trainer)
        {
            if (offset >= length) return null;
            int count = bytes[offset++];
            if (count > DeckSize || offset + 3 * count > length) return null;
            var ids = new List<int>(count);
            for (int k = 0; k < count; k++, offset += 3)
            {
                int id = bytes[offset] << 16 | bytes[offset + 1] << 8 | bytes[offset + 2];
                if (trainer ? id <= TrainerOffset : id is 0 or >= TrainerOffset) return null;
                ids.Add(id);
            }
            return ids;
        }
    }
}
