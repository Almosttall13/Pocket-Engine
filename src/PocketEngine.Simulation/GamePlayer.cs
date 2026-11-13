using PocketEngine.Ai.Mcts;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.Simulation;

/// <summary>How a planned game ended, in terms of the agents rather than the seats.</summary>
/// <param name="WinnerAgent">The id of the agent that won; null for a draw or a game that hit the step limit.</param>
public sealed record GameResult(PlannedGame Game, GameOutcome Outcome, string? WinnerAgent)
{
    public bool Finished => Outcome.Status == GameStatus.Finished;
}

/// <summary>Plays planned games with agents built from specs. Holds read-only data only, so one player can be used from many threads (each game builds its own engine).</summary>
public sealed class GamePlayer
{
    private readonly Dictionary<string, AgentFactory> _factories;
    private readonly Dictionary<string, DeckList> _decks;
    private readonly Ruleset _ruleset;
    private readonly CardDatabase _db;
    private readonly int _maxSteps;
    private readonly bool _verify;

    public GamePlayer(IEnumerable<AgentSpec> agents, IEnumerable<DeckList> decks, Ruleset ruleset, CardDatabase db, int maxSteps = 1500, bool verifyInvariants = false)
        : this(agents.ToDictionary(a => a.Id, a => a.ToFactory(db)), decks, ruleset, db, maxSteps, verifyInvariants) { }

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

    public GameResult Play(PlannedGame game)
    {
        if (!_factories.TryGetValue(game.SeatAAgent, out var a)) throw new ArgumentException($"Unknown agent '{game.SeatAAgent}'");
        if (!_factories.TryGetValue(game.SeatBAgent, out var b)) throw new ArgumentException($"Unknown agent '{game.SeatBAgent}'");
        if (!_decks.TryGetValue(game.DeckA, out var deckA)) throw new ArgumentException($"Unknown deck '{game.DeckA}'");
        if (!_decks.TryGetValue(game.DeckB, out var deckB)) throw new ArgumentException($"Unknown deck '{game.DeckB}'");
        var outcome = MctsArena.PlayGame(a, b, game.Seed, deckA, deckB, _ruleset, _db, _maxSteps, _verify);
        string? winner = outcome.WinnerSeat switch { "A" => game.SeatAAgent, "B" => game.SeatBAgent, _ => null };
        return new GameResult(game, outcome, winner);
    }
}
