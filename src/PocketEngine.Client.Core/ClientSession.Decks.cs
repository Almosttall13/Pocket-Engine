using System.Collections.Immutable;
using System.Globalization;
using PocketEngine.App;

namespace PocketEngine.Client.Core;

/// <summary>The decks of a session: the player's own, read from the device on first use and changed here, and the ones the content carries.</summary>
public sealed partial class ClientSession
{
    /// <summary>Where the player's decks are kept. The app keeps them on the device; by default they are not written.</summary>
    public SavedDeckFiles DeckFiles { get; init; } = SavedDeckFiles.InMemory();
    private readonly object _deckGate = new();
    private ImmutableDictionary<string, SavedDeck>? _saved;
    private ImmutableArray<DeckOption> _decks;

    private ImmutableDictionary<string, SavedDeck> Saved
    {
        get
        {
            lock (_deckGate)
                return _saved ??= DeckFiles.Load().ToImmutableDictionary(d => d.Key, d => _catalog.ReadSavedDeck(d.Key, d.Value), StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>Reads the player's decks ahead of time, off the calling thread. Optional: <see cref="Decks"/> reads them when they are not there yet.</summary>
    public Task PrepareDecksAsync() => Task.Run(() => Saved);

    /// <summary>
    /// The decks a new match can be started with, each with its problems per ruleset (see <see cref="PreparedMatchCatalog.Decks"/>): the player's own by name, then
    /// the packaged ones. A deck that is saved, changed or deleted shows here at once.
    /// </summary>
    public ImmutableArray<DeckOption> Decks
    {
        get
        {
            lock (_deckGate)
            {
                if (!_decks.IsDefault) return _decks;
                var saved = Saved;
                return _decks = [.. saved.Values.Select(d => d.Option).OrderBy(d => d.DisplayName, StringComparer.OrdinalIgnoreCase).ThenBy(d => d.Id, StringComparer.Ordinal),
                    .. _catalog.Decks.Where(d => !saved.ContainsKey(d.Id))];
            }
        }
    }

    /// <summary>What a deck holds, the player's own or a packaged one, to show, change or copy; null when it is unknown or cannot be read.</summary>
    public DeckContents? DeckContents(string id) => Saved.TryGetValue(id, out var own) ? own.Contents : _catalog.ContentsOf(id);

    /// <summary>
    /// Saves a deck, finished or not: a new one without <paramref name="id"/>, else the player's deck of that id. Returns it as the pickers show it, with what is still
    /// wrong with it; null when it could not be written, and then nothing has changed. A packaged deck cannot be changed, nor one whose file cannot be read
    /// (ArgumentException): save its <see cref="DeckContents"/> as a new one.
    /// </summary>
    public DeckOption? SaveDeck(DeckContents contents, string? id = null)
    {
        ArgumentNullException.ThrowIfNull(contents);
        lock (_deckGate)
        {
            if (id != null && Saved.GetValueOrDefault(id)?.Contents == null) throw new ArgumentException("'" + id + "' is not a saved deck that can be changed.", nameof(id));
            id ??= NewDeckId(contents.Name);
            string text = _catalog.WriteSavedDeck(id, contents);
            if (!DeckFiles.Write(id, text)) return null;
            // Read back from the text, so what is shown now is what the next launch shows.
            var deck = _catalog.ReadSavedDeck(id, text);
            _saved = Saved.SetItem(id, deck); _decks = default;
            return deck.Option;
        }
    }

    /// <summary>A deck as it would be listed if it were saved, with its problems and warnings. Nothing is written.</summary>
    public DeckOption CheckDeck(DeckContents contents) => _catalog.CheckDeck(contents);

    /// <summary>What a ruleset asks of a deck.</summary>
    public DeckLimits DeckLimits(string rulesetId) => _catalog.LimitsOf(rulesetId);

    /// <summary>A line of a deck with one copy of this card.</summary>
    public DeckCard DeckCard(string key) => _catalog.DeckCard(key);

    /// <summary>A card's name in one of the app's languages.</summary>
    public string CardName(string key, bool spanish) => _catalog.CardName(key, CultureInfo.GetCultureInfo(spanish ? "es" : "en"));

    /// <summary>Deletes one of the player's decks, also one whose file is damaged. False when there is none of that id, or its file could not be deleted.</summary>
    public bool DeleteDeck(string id)
    {
        lock (_deckGate)
        {
            if (!Saved.ContainsKey(id) || !DeckFiles.Delete(id)) return false;
            _saved = Saved.Remove(id); _decks = default;
            return true;
        }
    }

    /// <summary>Whether the last match's decks can be dealt again: a saved deck can be deleted or left unfinished since.</summary>
    public bool CanPlayAgain => LastDecks is { } last && new[] { last.PlayerDeck, last.OpponentDeck }.All(id => Decks.Any(d => d.Id == id && d.IsPlayableUnder(last.RulesetId)));

    /// <summary>A free id made from the deck's name, which is also its file's name: "Fire &amp; Fury" is "my-fire-fury". It stays when the deck is renamed.</summary>
    private string NewDeckId(string name)
    {
        string plain = string.Join('-', new string([.. name.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : ' ')]).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        string stem = "my-" + (plain.Length == 0 ? "deck" : plain[..Math.Min(plain.Length, 40)].TrimEnd('-')), id = stem;
        for (int n = 2; Saved.ContainsKey(id) || DeckFiles.Exists(id) || _catalog.Decks.Any(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase)); n++) id = stem + "-" + n;
        return id;
    }
}
