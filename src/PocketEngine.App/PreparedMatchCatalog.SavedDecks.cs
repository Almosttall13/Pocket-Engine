using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using PocketEngine.App.Presentation;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.App;

/// <summary>The player's own decks. The catalog reads, checks and writes them as JSON text; it keeps none, so it stays the same for every session.</summary>
public sealed partial class PreparedMatchCatalog
{
    private static readonly JsonSerializerOptions DeckWriting = new(ContentJson.Lenient) { WriteIndented = true };

    /// <summary>A saved deck from its file's text. One that cannot be read or played says why in its <see cref="DeckOption.Problems"/>; nothing is thrown.</summary>
    public SavedDeck ReadSavedDeck(string id, string json)
    {
        DeckList? deck = null;
        try { deck = DeckList.FromJson(json, id); }
        catch (InvalidDataException) { /* ReadDeck lists it with the reason. */ }
        if (deck?.Cards == null || deck.EnergyTypes == null || deck.Cards.Any(c => c == null) || deck.EnergyTypes.Any(t => t == null))
        {
            var (unreadable, _) = ReadDeck(id, deck == null ? json : "null", _cards, _rulesets);
            return new(unreadable with { IsSaved = true }, null, null);
        }
        // The id says which card it is. A name that has been corrected since the deck was saved must not lose the card.
        foreach (var entry in deck.Cards)
            if (entry.Id is { Length: > 0 } card && _cards.Has(entry.Set + ":" + card)) entry.Name = _cards.Get(entry.Set + ":" + card).Name;
        var (option, definition) = CheckDeck(id, deck, _cards, _rulesets);
        return new(option with { IsSaved = true }, ContentsOf(deck), definition);
    }

    /// <summary>What a packaged or local deck holds, to look at or copy; null for one that is unknown or cannot be read.</summary>
    public DeckContents? ContentsOf(string deckId) => _decks.TryGetValue(deckId, out var deck) ? ContentsOf(deck) : null;

    /// <summary>What a deck would be if it were saved as it is: its problems under every ruleset and its warnings. Nothing is written.</summary>
    public DeckOption CheckDeck(DeckContents contents) => ReadSavedDeck("deck", WriteSavedDeck("deck", contents)).Option;

    /// <summary>What <paramref name="rulesetId"/> asks of a deck.</summary>
    public DeckLimits LimitsOf(string rulesetId) => _rulesets.TryGetValue(rulesetId, out var rules)
        ? new(rules.Deck.Size, rules.Deck.MaxCopiesPerCard, rules.Deck.DeckEnergyTypesMax, [.. EnergyTypes.Producible])
        : throw new ArgumentException("Unknown ruleset '" + rulesetId + "'.", nameof(rulesetId));

    /// <summary>The key of every card this version has.</summary>
    public IEnumerable<string> CardKeys => _cards.All().Select(c => c.Key);

    /// <summary>A line of a deck with one copy of this card.</summary>
    public DeckCard DeckCard(string key) => new(key, _cards.Get(key).Name, 1);

    /// <summary>A card's name in <paramref name="culture"/>'s language.</summary>
    public string CardName(string key, CultureInfo culture)
    {
        var card = _cards.Get(key);
        return new EnglishTextResolver(culture).LocalizedName(card.LocalizedName.Values, card.Name);
    }

    private DeckContents ContentsOf(DeckList deck) => new(deck.DisplayName ?? "", [.. deck.EnergyTypes], [.. deck.Cards.Select(entry =>
    {
        var prints = _cards.All().Where(c => c.SetId == entry.Set && c.Name == entry.Name && (entry.Id == null || c.Id == entry.Id)).Take(2).ToArray();
        return prints.Length == 1 ? new DeckCard(prints[0].Key, prints[0].Name, entry.Count) : new DeckCard(entry.Set + ":" + entry.Id, entry.Name ?? "", entry.Count, Known: false);
    })]);

    /// <summary>The text of a saved deck's file: the same format as data/decks, each card with its id. Lines without a copy are left out.</summary>
    public string WriteSavedDeck(string id, DeckContents contents)
    {
        ArgumentNullException.ThrowIfNull(contents);
        return JsonSerializer.Serialize(new DeckList
        {
            DeckId = id, DisplayName = contents.Name.Trim(), EnergyTypes = [.. contents.EnergyTypes],
            Cards = [.. contents.Cards.Where(c => c.Count > 0).Select(card =>
            {
                int colon = card.Key.IndexOf(':', StringComparison.Ordinal);
                if (colon < 0) throw new ArgumentException("'" + card.Key + "' is not a card key.", nameof(contents));
                string print = card.Key[(colon + 1)..];
                return new DeckCardEntry { Set = card.Key[..colon], Id = print.Length == 0 ? null : print, Name = _cards.Has(card.Key) ? _cards.Get(card.Key).Name : card.Name, Count = card.Count };
            })],
        }, DeckWriting);
    }
}
