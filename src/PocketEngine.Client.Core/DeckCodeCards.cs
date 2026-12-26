using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using PocketEngine.App;

namespace PocketEngine.Client.Core;

/// <summary>Which card each number of a deck code is, from tools/deck-codes/card-map.json: turns a code into a deck and back.</summary>
public sealed class DeckCodeCards
{
    private static readonly ImmutableDictionary<int, string> EnergyNames = new Dictionary<int, string>
    {
        [1] = "grass", [2] = "fire", [3] = "water", [4] = "lightning", [5] = "psychic", [6] = "fighting", [7] = "darkness", [8] = "metal", [10] = "dragon", [11] = "colorless",
    }.ToImmutableDictionary();
    private readonly Dictionary<int, string[]> _prints = [];
    private readonly Dictionary<string, int> _numbers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _keys = new(StringComparer.OrdinalIgnoreCase);
    private readonly PreparedMatchCatalog _catalog;

    /// <param name="map">The text of card-map.json: the printings of every number, the ordinary one first.</param>
    public DeckCodeCards(string map, PreparedMatchCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _catalog = catalog;
        // The map and the card data spell some sets differently ("B4a-058", "B4A-058").
        foreach (string key in catalog.CardKeys) _keys[Print(key)] = key;
        using var document = JsonDocument.Parse(map);
        foreach (var entry in document.RootElement.GetProperty("entities").EnumerateObject())
        {
            int number = int.Parse(entry.Name, CultureInfo.InvariantCulture);
            string[] prints = [.. entry.Value.EnumerateArray().Select(p => p.GetString()!)];
            _prints[number] = prints;
            foreach (string print in prints) _numbers[print] = number;
        }
    }

    /// <summary>
    /// The deck a code describes, with the ordinary printing of each card. A card this version does not have stays in it by its printed number, as not
    /// <see cref="DeckCard.Known"/>, so the deck is kept unfinished and says what is missing.
    /// </summary>
    public DeckContents Read(DeckCode code, string name)
    {
        ArgumentNullException.ThrowIfNull(code);
        var cards = code.Trainers.Concat(code.Pokemon).GroupBy(number => number).Select(copies =>
        {
            var prints = _prints.GetValueOrDefault(copies.Key, []);
            if (prints.FirstOrDefault(_keys.ContainsKey) is { } print) return _catalog.DeckCard(_keys[print]) with { Count = copies.Count() };
            string missing = prints.Length > 0 ? prints[0] : "#" + copies.Key.ToString(CultureInfo.InvariantCulture);
            return new DeckCard((prints.Length > 0 ? missing[..missing.LastIndexOf('-')] : "?") + ":" + missing, missing, copies.Count(), Known: false);
        });
        return new(name, [.. code.Energy.Where(EnergyNames.ContainsKey).Select(e => EnergyNames[e])], [.. cards]);
    }

    /// <summary>The code of a finished deck. Null for one that no code can hold: too few or too many cards or Energy types, or a card without a number.</summary>
    public DeckCode? Write(DeckContents deck)
    {
        ArgumentNullException.ThrowIfNull(deck);
        var numbers = new List<int>(DeckCode.DeckSize);
        foreach (var card in deck.Cards)
        {
            if (!_numbers.TryGetValue(Print(card.Key), out int number) || card.Count is < 0 or > DeckCode.DeckSize) return null;
            numbers.AddRange(Enumerable.Repeat(number, card.Count));
        }
        int[] energy = [.. deck.EnergyTypes.Select(type => EnergyNames.FirstOrDefault(e => e.Value == type).Key)];
        if (numbers.Count != DeckCode.DeckSize || energy.Length > DeckCode.MaxEnergy || energy.Contains(0) || energy.Distinct().Count() != energy.Length) return null;
        return new([.. numbers.Where(n => n > DeckCode.TrainerOffset)], [.. numbers.Where(n => n < DeckCode.TrainerOffset)], energy);
    }

    /// <summary>The printing in a card's key: "A1-206" of "A1:A1-206".</summary>
    private static string Print(string key) => key[(key.IndexOf(':', StringComparison.Ordinal) + 1)..];
}
