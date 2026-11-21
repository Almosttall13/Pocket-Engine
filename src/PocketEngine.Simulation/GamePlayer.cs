using PocketEngine.Ai.Mcts;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Simulation;

/// <summary>How a planned game ended, in terms of the agents rather than the seats.</summary>
/// <param name="WinnerAgent">The id of the agent that won; null for a draw or a game that hit the step limit.</param>
/// <param name="SearchA">What the search agent in seat A did over the game (null when that seat is not a search agent), and the same for seat B.</param>
/// <param name="Log">The decisions of the search agents, when they were asked for (see <see cref="GamePlayer.Play"/>).</param>
public sealed record GameResult(PlannedGame Game, GameOutcome Outcome, string? WinnerAgent, SearchSummary? SearchA = null, SearchSummary? SearchB = null, IReadOnlyList<SearchLogLine>? Log = null)
{
    public bool Finished => Outcome.Status == GameStatus.Finished;

    /// <summary>The same result with every measured time zeroed (in the summaries and the log): what two plays of one game must agree on.</summary>
    public GameResult WithoutTiming() => this with { SearchA = SearchA?.WithoutTiming(), SearchB = SearchB?.WithoutTiming(), Log = Log?.Select(l => l.WithoutTiming()).ToList() };
}

/// <summary>Plays planned games with agents built from specs. Holds read-only data only, so one player can be used from many threads (each game builds its own engine).</summary>
public sealed class GamePlayer
{
    private readonly Dictionary<string, AgentFactory> _factories;
    private readonly Dictionary<string, AgentSpec> _specs = new();
    private readonly Dictionary<string, DeckList> _decks;
    private readonly Ruleset _ruleset;
    private readonly CardDatabase _db;
    private readonly int _maxSteps;
    private readonly bool _verify;

    public GamePlayer(IEnumerable<AgentSpec> agents, IEnumerable<DeckList> decks, Ruleset ruleset, CardDatabase db, int maxSteps = 1500, bool verifyInvariants = false)
        : this(agents.ToList(), decks, ruleset, db, maxSteps, verifyInvariants) { }

    private GamePlayer(List<AgentSpec> specs, IEnumerable<DeckList> decks, Ruleset ruleset, CardDatabase db, int maxSteps, bool verifyInvariants)
        : this(specs.ToDictionary(a => a.Id, a => a.ToFactory(db)), decks, ruleset, db, maxSteps, verifyInvariants)
    {
        foreach (var s in specs) _specs[s.Id] = s;
    }

    /// <summary>For a host that brings agents of its own: the factories by agent id.</summary>
    public GamePlayer(IReadOnlyDictionary<string, AgentFactory> factories, IEnumerable<DeckList> decks, Ruleset ruleset, CardDatabase db, int maxSteps = 1500, bool verifyInvariants = false)
    {
        _factories = new Dictionary<string, AgentFactory>(factories);
        _decks = decks.ToDictionary(d => d.DeckId);
        _ruleset = ruleset;
        _db = db;
        _maxSteps = maxSteps;
        _verify = verifyInvariants;
    }

    /// <summary>The agent specs and decks a schedule names that this player does not have; empty when it can play the whole schedule.</summary>
    public IReadOnlyList<string> Missing(Schedule schedule) =>
        schedule.Matchups.SelectMany(m => new[] { (m.AgentA, true), (m.AgentB, true), (m.DeckA, false), (m.DeckB, false) })
            .Where(x => x.Item2 ? !_factories.ContainsKey(x.Item1) : !_decks.ContainsKey(x.Item1))
            .Select(x => (x.Item2 ? "agent " : "deck ") + x.Item1).Distinct().ToList();

    /// <summary>Plays the game. A search agent's decisions are always summarised in the result; with `searchLog` every decision is kept in <see cref="GameResult.Log"/> as well.</summary>
    public GameResult Play(PlannedGame game, bool searchLog = false)
    {
        if (!_factories.ContainsKey(game.SeatAAgent)) throw new ArgumentException($"Unknown agent '{game.SeatAAgent}'");
        if (!_factories.ContainsKey(game.SeatBAgent)) throw new ArgumentException($"Unknown agent '{game.SeatBAgent}'");
        if (!_decks.TryGetValue(game.DeckA, out var deckA)) throw new ArgumentException($"Unknown deck '{game.DeckA}'");
        if (!_decks.TryGetValue(game.DeckB, out var deckB)) throw new ArgumentException($"Unknown deck '{game.DeckB}'");
        // A search agent is built for this game with an observer of its own, so what it reports belongs to this game and seat alone (a shared factory could not tell games apart).
        var seen = new Dictionary<string, List<MctsDecisionRecord>>();
        AgentFactory For(string seat, string agentId)
        {
            if (!_specs.TryGetValue(agentId, out var spec) || spec.Kind != AgentKind.Mcts) return _factories[agentId];
            var mine = seen[seat] = new List<MctsDecisionRecord>();
            return spec.ToFactory(_db, mine.Add);
        }
        var a = For("A", game.SeatAAgent); var b = For("B", game.SeatBAgent);
        var outcome = MctsArena.PlayGame(a, b, game.Seed, deckA, deckB, _ruleset, _db, _maxSteps, _verify);
        string? winner = outcome.WinnerSeat switch { "A" => game.SeatAAgent, "B" => game.SeatBAgent, _ => null };
        SearchSummary? Summary(string seat) => seen.TryGetValue(seat, out var d) ? SearchSummary.From(d) : null;
        List<SearchLogLine>? log = null;
        if (searchLog)
        {
            log = new();
            foreach (var (seat, agent) in new[] { ("A", game.SeatAAgent), ("B", game.SeatBAgent) })
                if (seen.TryGetValue(seat, out var d)) log.AddRange(d.Select(x => SearchLogLine.From(game.Id, seat, agent, x)));
        }
        return new GameResult(game, outcome, winner, Summary("A"), Summary("B"), log);
    }
}
