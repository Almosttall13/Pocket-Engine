using PocketEngine.Model;

namespace PocketEngine.Engine;

/// <summary>
/// Which deck rules <see cref="RulesEngine.StartGame"/> enforces. Everything that would corrupt a game (a card the database does not know, a missing player,
/// a duplicate id) is ALWAYS refused; the two modes differ only in the composition rules of the ruleset - and in what the game IS afterwards: a
/// <see cref="Scenario"/> game is marked as one (<see cref="Model.GameState.Scenario"/>, its saves, its GameStarted event), is only possible on an engine that has
/// opted in (<see cref="RulesEngine.AllowScenarios"/>, off by default; the CLI never turns it on), and is the only kind of game whose card register may be re-read
/// from the table. A real game cannot be a scenario by accident, and a scenario cannot pass for a real game.
/// </summary>
public enum DeckRules
{
    /// <summary>The ruleset's rules as written: exactly <c>deck.size</c> cards, at most <c>deck.maxCopiesPerCard</c> of one NAME, at least one Basic Pokemon.</summary>
    Standard,

    /// <summary>
    /// A hand-built scenario, for tests and tools: skips the size / copies / Basic-Pokemon checks, so a deck can be twenty copies of one card or five cards in all, and the
    /// cards on the table can be arranged by hand (<see cref="RulesEngine.RebaselineInvariants"/>). Refused unless the engine's <see cref="RulesEngine.AllowScenarios"/> is set.
    /// </summary>
    Scenario,
}

/// <summary>One thing wrong with a game setup, with the stable code a client can switch on.</summary>
public sealed record SetupProblem(string Code, string Message)
{
    /// <summary>The key of the card the problem is about, so that a client can name it in its own language; null when it is about no one card.</summary>
    public string? CardKey { get; init; }
}

/// <summary>
/// Checks everything StartGame is given BEFORE any state is built, and reports every problem at once (not just the first), so a deck builder
/// can show them all. Pure: no state, no events, no randomness.
/// </summary>
public static class SetupValidator
{
    public const int PlayersPerGame = 2;

    public static List<SetupProblem> Validate(Ruleset ruleset, CardDatabase cards, IReadOnlyList<PlayerSetup>? players, DeckRules rules)
    {
        var problems = new List<SetupProblem>();
        void Add(string code, string message, string? card = null) => problems.Add(new SetupProblem(code, message) { CardKey = card });

        if (players == null) { Add("INVALID_PLAYER_COUNT", "No players were given"); return problems; }
        if (players.Count != PlayersPerGame) Add("INVALID_PLAYER_COUNT", $"A game has exactly {PlayersPerGame} players, got {players.Count}");

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in players)
        {
            if (p == null) { Add("INVALID_PLAYER", "A player setup is missing (null)"); continue; }
            if (string.IsNullOrWhiteSpace(p.PlayerId)) { Add("INVALID_PLAYER_ID", "A player has an empty id"); continue; }
            if (!seen.Add(p.PlayerId)) { Add("DUPLICATE_PLAYER_ID", $"Two players share the id '{p.PlayerId}'"); continue; }
            ValidatePlayer(p, ruleset, cards, rules, Add);
        }
        return problems;
    }

    /// <summary>
    /// The problems of ONE player's deck under <paramref name="ruleset"/>: the same checks <see cref="Validate"/> makes for each player, without needing an
    /// opponent. A deck picker lists a deck's problems before any game is started; the messages name the player id given here.
    /// </summary>
    public static List<SetupProblem> ValidateDeck(Ruleset ruleset, CardDatabase cards, PlayerSetup player, DeckRules rules = DeckRules.Standard)
    {
        var problems = new List<SetupProblem>();
        ValidatePlayer(player, ruleset, cards, rules, (code, message, card) => problems.Add(new SetupProblem(code, message) { CardKey = card }));
        return problems;
    }

    /// <summary>
    /// What a deck builder points out about a deck that may be played all the same: an evolution with nothing in the deck to evolve from (`NOTHING_TO_EVOLVE_FROM`), once
    /// for each name. A Stage 2 can also come from its Basic when the deck has a card that skips the Stage 1 (Rare Candy). Entries the database does not know are left out.
    /// </summary>
    public static List<SetupProblem> DeckWarnings(CardDatabase cards, IEnumerable<DeckListEntry> deck)
    {
        var defs = deck.Where(e => e.Count > 0 && cards.Has(e.Key)).Select(e => cards.Get(e.Key)).ToList();
        var names = defs.SelectMany(d => cards.NamesEvolvedFrom(d.Key)).ToHashSet(StringComparer.Ordinal);
        bool skips = defs.Any(d => d.Trainer?.Effects.Any(e => e.SkipStage == true) == true);
        bool CanEvolve(PokemonDefinition mon) => mon.EvolvesFrom is not { } from || names.Contains(from)
            || skips && mon.Stage == PokemonStage.Stage2 && cards.FindByName(from).Any(middle => middle.Pokemon?.EvolvesFrom is { } basic && names.Contains(basic));
        return [.. defs.Where(d => d.Pokemon is { } mon && !CanEvolve(mon)).DistinctBy(d => d.Name)
            .Select(d => new SetupProblem("NOTHING_TO_EVOLVE_FROM", $"The deck has no {d.Pokemon!.EvolvesFrom} for {d.Name} to evolve from") { CardKey = d.Key })];
    }

    private delegate void AddProblem(string code, string message, string? card = null);

    private static void ValidatePlayer(PlayerSetup p, Ruleset ruleset, CardDatabase cards, DeckRules rules, AddProblem add)
    {
        string who = p.PlayerId;

        // ---- Energy types
        if (p.EnergyTypes == null) add("INVALID_DECK_ENERGY_TYPES", $"{who} has no Energy type list");
        else
        {
            var types = p.EnergyTypes;
            if (types.Count < ruleset.Deck.DeckEnergyTypesMin || types.Count > ruleset.Deck.DeckEnergyTypesMax)
                add("INVALID_DECK_ENERGY_TYPES",
                    $"{who}'s deck has {types.Count} Energy type(s); ruleset allows {ruleset.Deck.DeckEnergyTypesMin}-{ruleset.Deck.DeckEnergyTypesMax}");
            foreach (var dup in types.GroupBy(t => t, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key))
                add("DUPLICATE_ENERGY_TYPE", $"{who} lists the Energy type '{dup}' more than once");
            foreach (var unknown in types.Where(t => !EnergyTypes.IsKnown(t)).Distinct())
                add("UNKNOWN_ENERGY_TYPE", $"{who} lists '{unknown}', which is not an Energy type (expected one of: {string.Join(", ", EnergyTypes.All)})");
        }

        // ---- Cards
        if (p.DeckList == null) { add("INVALID_DECK", $"{who} has no deck list"); return; }

        var defs = new List<(CardDefinition Def, int Count)>();
        foreach (var entry in p.DeckList)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.Key)) { add("INVALID_DECK", $"{who}'s deck has an entry with no card key"); continue; }
            if (entry.Count < 1) { add("INVALID_DECK", $"{who}'s deck lists {entry.Count} copies of '{entry.Key}' (at least 1 is required)"); continue; }
            if (!cards.Has(entry.Key)) { add("UNKNOWN_CARD", $"{who}'s deck contains '{entry.Key}', which is not a known card"); continue; }
            var def = cards.Get(entry.Key);
            bool valid = def.CardType switch { CardType.Pokemon => def.Pokemon != null, CardType.Trainer => def.Trainer != null, _ => false };
            if (!valid)
            {
                add("INVALID_CARD_TYPE", $"{who}'s deck contains '{def.Name}' ({entry.Key}) with card type '{def.CardType?.Wire() ?? ""}', which cannot be in a deck" +
                                         (def.CardType is { } known ? $" (a {known.Wire()} card with no {known.Wire()} data)" : " (a deck holds Pokemon and Trainer cards)"));
                continue;
            }
            defs.Add((def, entry.Count));
        }

        if (rules == DeckRules.Scenario) return;

        int total = p.DeckList.Where(e => e != null && e.Count > 0).Sum(e => e.Count);
        if (total != ruleset.Deck.Size) add("INVALID_DECK_SIZE", $"{who}'s deck has {total} cards; a deck has exactly {ruleset.Deck.Size}");

        // The limit is per NAME, across sets and printings ("a maximum of 2 copies of a card with the same name").
        foreach (var g in defs.GroupBy(d => d.Def.Name, StringComparer.Ordinal))
        {
            int copies = g.Sum(d => d.Count);
            if (copies > ruleset.Deck.MaxCopiesPerCard)
                add("TOO_MANY_COPIES", $"{who}'s deck has {copies} cards named '{g.Key}'; the limit is {ruleset.Deck.MaxCopiesPerCard}", g.First().Def.Key);
        }

        if (!defs.Any(d => d.Def.Pokemon?.Stage == PokemonStage.Basic))
            add("NO_BASIC_IN_DECK", $"{who}'s deck has no Basic Pokemon, so no opening hand can be played");
    }
}
