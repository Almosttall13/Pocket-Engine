using System.Collections.Immutable;
using PocketEngine.App;

namespace PocketEngine.Client.Core;

/// <summary>What became of a card that was to be added.</summary>
public enum CardAdded { Yes, DeckFull, NoMoreCopies }

/// <summary>
/// One of the player's decks being changed (Milestone 8 B4). Every change is saved, finished or not; a new deck gets its file with its first change. What is wrong with the
/// deck, the engine says (<see cref="Option"/>).
/// </summary>
public sealed class DeckEditor
{
    /// <summary>The most Energy types a deck can be given here: a deck code holds no more, whatever the ruleset allows.</summary>
    public const int MaxEnergyTypes = 3;
    private readonly ClientSession _session;
    private readonly Func<string, string> _listed;

    /// <param name="id">The player's deck to change, or null for a new one that starts as <paramref name="contents"/>.</param>
    /// <param name="listed">The printing that stands for a card, by the key of any of its printings (<see cref="DeckCodeCards.Listed"/>). Without it each printing is a card of its own.</param>
    public DeckEditor(ClientSession session, string rulesetId, DeckContents contents, string? id = null, Func<string, string>? listed = null)
    {
        _session = session; _listed = listed ?? (key => key); RulesetId = rulesetId; Limits = session.DeckLimits(rulesetId);
        Id = id; Contents = contents; Option = session.CheckDeck(contents);
    }

    public string RulesetId { get; }
    public DeckLimits Limits { get; }
    /// <summary>The deck's id once it has a file.</summary>
    public string? Id { get; private set; }
    public DeckContents Contents { get; private set; }
    /// <summary>The deck as the pickers show it, with what the engine finds wrong with it.</summary>
    public DeckOption Option { get; private set; }
    public ImmutableArray<DeckProblem> Problems => Option.Problems[RulesetId];
    public int Count => Option.CardCount;
    /// <summary>The last change could not be written. It is still here, and the next one writes both.</summary>
    public bool SaveFailed { get; private set; }

    /// <summary>The copies of one card, by its key, in whichever printings the deck holds.</summary>
    public int Copies(string key) => Contents.Cards.Where(c => Same(c.Key, key)).Sum(c => Math.Max(0, c.Count));

    /// <summary>The printing of a card that a change to it goes to: this one if the deck holds it, else another one that it holds. Null when it holds none.</summary>
    public string? Held(string key) => Line(key) is >= 0 and var line ? Contents.Cards[line].Key : null;

    /// <summary>Puts in one copy more, unless the deck is full or the engine finds one copy too many of that name.</summary>
    public CardAdded Add(string key)
    {
        if (Count >= Limits.Size) return CardAdded.DeckFull;
        int line = Line(key);
        var card = line < 0 ? _session.DeckCard(key) : Contents.Cards[line] with { Count = Math.Max(0, Contents.Cards[line].Count) + 1 };
        var with = Contents with { Cards = line < 0 ? Contents.Cards.Add(card) : Contents.Cards.SetItem(line, card) };
        // A card this version does not have would hide the engine's other findings.
        var known = _session.CheckDeck(with with { Cards = with.Cards.RemoveAll(c => !c.Known) });
        if (known.Problems[RulesetId].Any(p => p.Code == "TOO_MANY_COPIES" && p.Cards == card.Name)) return CardAdded.NoMoreCopies;
        Save(with);
        return CardAdded.Yes;
    }

    /// <summary>Takes one copy out; false when there is none.</summary>
    public bool Remove(string key)
    {
        int line = Line(key);
        if (line < 0) return false;
        var card = Contents.Cards[line];
        Save(Contents with { Cards = card.Count > 1 ? Contents.Cards.SetItem(line, card with { Count = card.Count - 1 }) : Contents.Cards.RemoveAt(line) });
        return true;
    }

    /// <summary>Renames the deck. An empty name changes nothing.</summary>
    public void Rename(string name)
    {
        if (name.Trim() is { Length: > 0 } trimmed && trimmed != Contents.Name) Save(Contents with { Name = trimmed });
    }

    /// <summary>Whether another Energy type can be chosen.</summary>
    public bool TakesEnergy => KnownEnergy.Length < Math.Min(MaxEnergyTypes, Limits.MaxEnergyTypes);

    /// <summary>Chooses an Energy type, by the engine's name, or takes it back. False when the deck has as many as it may have.</summary>
    public bool ToggleEnergy(string type)
    {
        bool chosen = Contents.EnergyTypes.Contains(type);
        if (!chosen && !TakesEnergy) return false;
        // What is no Energy type cannot be shown or taken back, so it goes with the first change.
        Save(Contents with { EnergyTypes = chosen ? KnownEnergy.Remove(type) : KnownEnergy.Add(type) });
        return true;
    }

    /// <summary>Gives a deck that came from somewhere else, such as a code, its file without a change. A deck that has one stays as it is.</summary>
    public void Keep() { if (Id == null) Save(Contents); }

    private ImmutableArray<string> KnownEnergy => [.. Contents.EnergyTypes.Where(Limits.EnergyTypes.Contains).Distinct()];
    private bool Same(string a, string b) => a == b || _listed(a) == _listed(b);
    private int Line(string key)
    {
        int other = -1;
        for (int i = 0; i < Contents.Cards.Length; i++)
        {
            if (Contents.Cards[i].Key == key) return i;
            if (other < 0 && Same(Contents.Cards[i].Key, key)) other = i;
        }
        return other;
    }

    private void Save(DeckContents contents)
    {
        Contents = contents;
        var saved = _session.SaveDeck(contents, Id);
        SaveFailed = saved == null;
        Option = saved ?? _session.CheckDeck(contents);
        Id = saved?.Id ?? Id;
    }
}
