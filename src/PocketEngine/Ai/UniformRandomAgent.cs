using PocketEngine.Actions;
using PocketEngine.Model;
using PocketEngine.Util;

namespace PocketEngine.Ai;

/// <summary>
/// Plays by picking UNIFORMLY from what the engine says is legal - every action in the list has the same chance, ending the turn included - and nothing else. Where
/// <see cref="HeuristicAgent"/> follows a priority list and so keeps arriving at the same kinds of action, this one reaches all of them: retreats, abilities, Trainer cards played at odd
/// moments, evolutions in odd orders. That makes it the agent for fuzzing and coverage (and a floor any real AI should beat). It makes no attempt to win.
/// Its opening placement is a random Basic as the Active and a random number (0 to the bench size, at most three) of the other Basics on the Bench.
/// </summary>
public sealed class UniformRandomAgent : IAgent
{
    private readonly CardDatabase _cardDB;
    private readonly IRandomProvider _rng;

    public string PlayerId { get; }

    public UniformRandomAgent(string playerId, CardDatabase cardDB, IRandomProvider rng)
    {
        PlayerId = playerId;
        _cardDB = cardDB;
        _rng = rng;
    }

    public SetupPlacementAction DecideSetup(GameView view)
    {
        var basics = view.Player(PlayerId).Hand.Where(c => _cardDB.Get(c.DefinitionKey).Pokemon?.Stage == PokemonStage.Basic).ToList();
        var active = _rng.Pick(basics);
        var others = _rng.Shuffle(basics.Where(c => c.InstanceId != active.InstanceId).ToList());
        int benchCount = _rng.IntRange(Math.Min(3, others.Count) + 1);
        return new SetupPlacementAction(PlayerId, active.InstanceId, others.Take(benchCount).Select(c => c.InstanceId).ToList());
    }

    public SubmitChoiceAction DecidePendingChoice(GameView view, IReadOnlyList<SubmitChoiceAction> legal) => _rng.Pick(legal);

    public PlayerAction? DecideAction(GameView view, IReadOnlyList<PlayerAction> legal) => legal.Count == 0 ? null : _rng.Pick(legal);
}
