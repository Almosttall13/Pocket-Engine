using PocketEngine.Presentation;

namespace PocketEngine.Client.Core;

/// <summary>
/// Where a pending choice is answered on the table (scene spec §12, boards C2 and G1 to G3). The engine's choice decides it: a
/// Confirm asks yes or no over the board, candidates that are all on the board (or are Energy on Pokémon there) are picked there, candidates that are
/// all in the hand are picked into a tray over the board, and anything else (a deck search, modes, attacks) opens a full-height list tray.
/// </summary>
public enum ChoiceLayout
{
    Board, Hand, List, Confirm,
    /// <summary>A yes or no about using an Ability of a Pokémon in play: the Pokémon glows and its Ability is used from its card; a button declines it.</summary>
    Ability,
}

/// <summary>One answer the choice offers: an option, or a candidate that takes a quantity.</summary>
/// <param name="Host">The Pokémon in play the answer is given on: the one that has the Energy or gets it. Null when the answer is not Energy on a Pokémon.</param>
/// <param name="Energy">The type of Energy one unit of it is.</param>
/// <param name="Place">Where the card is, when another like it could be offered from somewhere else (a Tool on a Pokémon).</param>
public sealed record ChoiceEntry(string Id, string Label, CardPresentation? Card, int Limit, CardPresentation? Host = null, EnergyType? Energy = null, string? Place = null)
{
    /// <summary>The card instance this entry stands for, when it is a card.</summary>
    public string? CardId => Card?.InstanceId;
}

/// <summary>
/// The answer being built for a pending choice, read from the session's draft and turned back into a <see cref="ChoiceAnswer"/>.
/// Every surface that edits the choice (the table, the right panel's text list) goes through this, so they agree.
/// </summary>
public sealed class ChoiceDraft
{
    /// <summary>The two answers of a Confirm.</summary>
    public const string Yes = "yes", No = "no";
    private readonly List<string> _selected;
    private readonly Dictionary<string, int> _quantities;
    public ChoicePresentation Choice { get; }
    public IReadOnlyList<ChoiceEntry> Entries { get; }
    /// <summary>True when each entry takes a count (Energy, a division) rather than being picked once.</summary>
    public bool Quantity { get; }
    /// <summary>True when a list of these answers shows them as cards; otherwise each is a row of text (counts, modes, attacks, Energy).</summary>
    public bool ListsCards => !Quantity && Entries.Any(e => e.Card != null);
    /// <summary>True when the answers are Energy on Pokémon in play, given and taken back by tapping those Pokémon: a division, or Energy to move or discard.</summary>
    public bool OnPokemon => Quantity && Entries.Count > 0 && Entries.All(e => e.Host != null);
    public ChoiceDraft(ChoicePresentation choice, ChoiceAnswer? answer)
    {
        Choice = choice;
        Quantity = choice.Kind == ChoiceKindView.Distribute || choice.Kind == ChoiceKindView.Select && !SingleCards(choice);
        Entries = (choice.Kind is ChoiceKindView.Select or ChoiceKindView.Distribute)
            ? [.. choice.Candidates.Select(c => new ChoiceEntry(c.Id, c.Label, c.Card, c.Limit, Quantity ? HostOf(choice, c) : null, c.Energy, c.Place))]
            : [.. choice.Options.Select(o => new ChoiceEntry(o.Id, o.Label, o.Card, 1))];
        _selected = choice.Kind == ChoiceKindView.EnergyType
            ? (answer?.EnergyOptionId is { } energy ? [energy] : [])
            : (answer?.InstanceIds?.ToList() ?? answer?.Selected?.Where(q => q.Count > 0).Select(q => q.Id).ToList()) ?? [];
        _quantities = (answer?.Selected ?? answer?.Allocations ?? []).ToDictionary(q => q.Id, q => q.Count, StringComparer.Ordinal);
    }
    private static CardPresentation? HostOf(ChoicePresentation choice, ChoiceCandidatePresentation candidate) =>
        candidate.Card != null ? choice.Kind == ChoiceKindView.Distribute ? candidate.Card : null : candidate.Host;
    public static ChoiceDraft Of(ChoicePresentation choice, ClientSession? session)
    {
        var answer = session?.ChoiceDraftAnswer;
        return new ChoiceDraft(choice, answer?.ContextId == choice.ContextId ? answer : null);
    }
    /// <summary>How many answers are picked: entries, or the sum of their counts.</summary>
    public int Count => Quantity ? _quantities.Values.Sum() : _selected.Count;
    public int CountOf(string id) => Quantity ? _quantities.GetValueOrDefault(id) : _selected.Contains(id) ? 1 : 0;
    public bool IsSelected(string id) => CountOf(id) > 0;
    /// <summary>The picked entries in the order they were picked (the slot order).</summary>
    public IEnumerable<ChoiceEntry> Picked => Quantity
        ? Entries.Where(e => _quantities.GetValueOrDefault(e.Id) > 0)
        : _selected.Select(id => Entries.FirstOrDefault(e => e.Id == id)).OfType<ChoiceEntry>();
    /// <summary>Picks an entry, or takes it back when it is already picked. A single pick replaces the previous one.</summary>
    public void Toggle(string id)
    {
        if (Quantity)
        {
            bool picked = CountOf(id) > 0;
            if (!picked && Choice.MaxCount == 1) _quantities.Clear();
            _quantities[id] = picked ? 0 : 1;
            return;
        }
        if (Choice.Kind == ChoiceKindView.EnergyType) { _selected.Clear(); _selected.Add(id); return; }
        if (_selected.Remove(id)) return;
        if (Choice.MaxCount == 1) _selected.Clear();
        _selected.Add(id);
    }
    public void Step(string id, int delta)
    {
        var entry = Entries.FirstOrDefault(e => e.Id == id);
        if (entry != null) _quantities[id] = Math.Clamp(CountOf(id) + delta, 0, entry.Limit);
    }

    // ----- Energy on Pokémon in play -----

    /// <summary>The types of Energy on offer, in the engine's order.</summary>
    public IReadOnlyList<EnergyType> EnergyTypes => [.. Entries.Select(e => e.Energy).OfType<EnergyType>().Distinct()];
    /// <summary>True when a tap on a Pokémon does not say which Energy is meant: one of them has, or can get, more than one type.</summary>
    public bool AsksType => OnPokemon && Entries.GroupBy(e => e.Host!.InstanceId, StringComparer.Ordinal).Any(g => g.Count() > 1);
    /// <summary>The answer a tap on this Pokémon gives, with the type chosen when that has to be said.</summary>
    public ChoiceEntry? EntryOn(string? host, EnergyType? type) => Entries.FirstOrDefault(e => e.Host?.InstanceId == host && (!AsksType || e.Energy == type));
    private bool DistinctTypes => Choice.Allocation is { DistinctTypes: true };
    /// <summary>The type to go on with when none is chosen: the first that still has something to give.</summary>
    public EnergyType? NextType => !AsksType ? null
        : EnergyTypes.Cast<EnergyType?>().FirstOrDefault(type => Entries.Any(e => e.Energy == type && CountOf(e.Id) < e.Limit) && !(DistinctTypes && Entries.Any(e => e.Energy == type && IsSelected(e.Id))))
            ?? EnergyTypes[0];
    /// <summary>Whether a tap on the Pokémon changes the answer.</summary>
    public bool CanTap(string host, EnergyType? type) => EntryOn(host, type) is { } entry
        && (IsSelected(entry.Id) || entry.Limit > 0 && (Count < Choice.MaxCount || Choice.MaxCount == 1 || DistinctTypes && Entries.Any(e => e.Energy == type && IsSelected(e.Id))));
    /// <summary>
    /// A tap on a Pokémon: one more Energy for it (or from it). When it can take no more, or nothing is left to give, the tap takes back what it was given.
    /// A single Energy, or one of a type that may go to one Pokémon only, moves to the Pokémon tapped last.
    /// </summary>
    public void TapPokemon(string host, EnergyType? type)
    {
        if (EntryOn(host, type) is not { } entry || !CanTap(host, type)) return;
        int count = CountOf(entry.Id);
        if (count > 0 && (count >= entry.Limit || Count >= Choice.MaxCount)) { _quantities[entry.Id] = 0; return; }
        if (Choice.MaxCount == 1) _quantities.Clear();
        else if (DistinctTypes) foreach (var other in Entries.Where(e => e.Energy == entry.Energy)) _quantities[other.Id] = 0;
        _quantities[entry.Id] = count + 1;
    }
    public void Clear() { _selected.Clear(); _quantities.Clear(); }
    public ChoiceAnswer Answer() => Choice.Kind switch
    {
        ChoiceKindView.Distribute => ChoiceAnswer.ForAllocations(Choice.ContextId, _quantities.Where(p => p.Value > 0).Select(p => new ChoiceQuantity(p.Key, p.Value))),
        ChoiceKindView.Select => ChoiceAnswer.ForSelected(Choice.ContextId, Quantity ? _quantities.Where(p => p.Value > 0).Select(p => new ChoiceQuantity(p.Key, p.Value)) : _selected.Select(id => new ChoiceQuantity(id, 1))),
        ChoiceKindView.EnergyType => ChoiceAnswer.ForEnergyType(Choice.ContextId, _selected.FirstOrDefault() ?? ""),
        _ => ChoiceAnswer.ForInstances(Choice.ContextId, _selected),
    };
    /// <summary>A pick on the board that answers the choice at once: exactly one card, or one Energy where the Pokémon says which.</summary>
    public bool ResolvesOnPick => Choice.MinCount == 1 && Choice.MaxCount == 1 && (!Quantity || OnPokemon && !AsksType);
    /// <summary>A select whose candidates are all cards taken at most once: picked by tapping cards, like an instance choice.</summary>
    private static bool SingleCards(ChoicePresentation choice) =>
        choice.Candidates.Length > 0 && choice.Candidates.All(c => c.Limit == 1 && c.Card != null && c.Energy == null);

    /// <summary>
    /// Whether the table can draw and answer this choice (INT-15, OFR-14): a kind it knows, a context, counts that make sense and
    /// well-formed answers (no missing or repeated IDs, no negative limits or allocation). An unsupported choice is never edited or
    /// submitted: the table says it cannot answer it here and leaves the board open to look at.
    /// </summary>
    public static bool IsSupported(ChoicePresentation? choice)
    {
        if (choice == null || !Enum.IsDefined(choice.Kind) || string.IsNullOrWhiteSpace(choice.ContextId)) return false;
        if (choice.MinCount < 0 || choice.MaxCount < 0 || choice.MinCount > choice.MaxCount) return false;
        if (choice.Options.IsDefault || choice.Candidates.IsDefault) return false;
        if (choice.Allocation is { } allocation && (allocation.Total < 0 || allocation.PerTargetMax < 0)) return false;
        bool quantity = choice.Kind is ChoiceKindView.Select or ChoiceKindView.Distribute;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (quantity)
        {
            foreach (var candidate in choice.Candidates)
                if (candidate == null || string.IsNullOrWhiteSpace(candidate.Id) || candidate.Limit < 0 || !ids.Add(candidate.Id)) return false;
        }
        else
        {
            foreach (var option in choice.Options)
                if (option == null || string.IsNullOrWhiteSpace(option.Id) || !ids.Add(option.Id)) return false;
        }
        return true;
    }

    public static ChoiceLayout Classify(BattlefieldPresentation model, ChoicePresentation choice)
    {
        if (choice.Kind == ChoiceKindView.Confirm)
            return choice.AbilityOffer is { } offer && choice.Options.Any(o => o.Id == Yes) && choice.Options.Any(o => o.Id == No)
                && model.Player.Bench.Select(s => s.Pokemon).Prepend(model.Player.Active.Pokemon).Any(p => p?.InstanceId == offer.CardId
                    && p.Face?.Abilities.Any(row => row.Id == offer.RowId) == true) ? ChoiceLayout.Ability : ChoiceLayout.Confirm;
        if (choice.Kind == ChoiceKindView.EnergyType) return ChoiceLayout.List;
        var draft = new ChoiceDraft(choice, null);
        // Energy is picked and divided on the Pokémon it is on or goes to. Any other count (Energy in the discard pile) stays a list.
        if (draft.Quantity && !draft.OnPokemon) return ChoiceLayout.List;
        string?[] ids = draft.OnPokemon ? [.. draft.Entries.Select(e => e.Host!.InstanceId)]
            : choice.Kind == ChoiceKindView.Select ? [.. draft.Entries.Select(e => e.CardId)] : [.. choice.Options.Select(o => o.Card?.InstanceId ?? o.CardId)];
        if (ids.Length == 0 || ids.Any(id => id == null)) return ChoiceLayout.List;
        var hand = model.Hand.Cards.Select(c => c.InstanceId).ToHashSet(StringComparer.Ordinal);
        if (ids.All(id => hand.Contains(id!))) return ChoiceLayout.Hand;
        var board = new[] { model.Player, model.Opponent }
            .SelectMany(p => p.Bench.Select(s => s.Pokemon).Prepend(p.Active.Pokemon)).OfType<CardPresentation>().Select(c => c.InstanceId)
            .Concat(model.Stadium is { } stadium ? [stadium.Card.InstanceId] : []).ToHashSet(StringComparer.Ordinal);
        return ids.All(id => board.Contains(id!)) ? ChoiceLayout.Board : ChoiceLayout.List;
    }
}
