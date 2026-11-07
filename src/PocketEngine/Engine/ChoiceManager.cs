using PocketEngine.Actions;
using PocketEngine.Continuations;
using PocketEngine.Effects;
using PocketEngine.Events;
using PocketEngine.Model;
using PocketEngine.Targeting;
using PocketEngine.Util;

namespace PocketEngine.Engine;

/// <summary>Pending choices: raising one, and admitting and applying a player's answer.</summary>
internal sealed class ChoiceManager : IChoiceIds
{
    private readonly IGameStateSource _game;
    private readonly IWorkScheduler _work;
    private readonly IFrameRunner _runner;

    public ChoiceManager(IGameStateSource game, IWorkScheduler work, IFrameRunner runner) { _game = game; _work = work; _runner = runner; }

    private GameState State => _game.State;

    /// <summary>Answers whatever GameState.PendingChoice is currently outstanding: the frame that was waiting for it receives the answer.</summary>
    internal Refusal? AdmitSubmitChoice(SubmitChoiceAction action)
    {
        if (State.PendingChoice == null)
            return new Refusal("No choice is pending");

        if (State.PendingChoice.PlayerId != action.PlayerId)
            return new Refusal("This choice belongs to a different player");

        if (ChoiceResolver.Check(State.PendingChoice, action.Response) is { } wrongAnswer) return wrongAnswer; // an answer that is not among the offered options
        if (State.Continuations.Awaiting == null)
            throw new EngineFault("A choice is pending with no frame waiting for its answer: the game's state is inconsistent (this is not a refusal of the action).");
        return null;
    }

    internal void ApplySubmitChoice(SubmitChoiceAction action)
    {
        var response = ChoiceResolver.Validate(State.PendingChoice!, action.Response); // validation again is a pure function of unchanged state: it passes
        _work.CommitDeferred(); // anything queued by whoever raised this pause waits beneath what the answer sets in motion
        var awaiting = State.Continuations.Awaiting!;
        State.PendingChoice = null;
        State.Continuations.Awaiting = null;
        _runner.Execute(awaiting, response);
    }

    /// <summary>Next deterministic PendingChoice.ContextId ("choice-1", "choice-2", ...). Called by effect primitives and by promotion. The counter lives on the GameState.</summary>
    public string NextChoiceContextId() => $"choice-{++State.ChoiceSequence}";
}
