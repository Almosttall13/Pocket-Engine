using PocketEngine.Actions;
using PocketEngine.Model;

namespace PocketEngine.Ai;

/// <summary>What an <see cref="ExternalAgent"/> is waiting to be told.</summary>
public enum DecisionKind { Setup, PendingChoice, Action }

/// <summary>The question a waiting <see cref="ExternalAgent"/> shows: what the player sees and, for a choice or an action, what is legal (empty for the opening placement).</summary>
public sealed record DecisionRequest(DecisionKind Kind, GameView View, IReadOnlyList<PlayerAction> Legal);

/// <summary>
/// An <see cref="IAsyncAgent"/> whose answers come from outside: a person at a UI, a message from the network, a test script. The driver asks and WAITS; the owner sees what is asked
/// (<see cref="Pending"/>, <see cref="Requested"/>) and answers with <see cref="Respond"/>, from any thread. Nothing here knows how the answer was made. An answer is held to the same rule as
/// any other: it goes through the engine's admission, so an illegal one is refused (and the driver's step throws the <c>RuleViolation</c>), never played.
/// </summary>
public sealed class ExternalAgent : IAsyncAgent
{
    private readonly object _gate = new();
    private TaskCompletionSource<PlayerAction?>? _waiting;
    private DecisionRequest? _pending;

    public string PlayerId { get; }
    public ExternalAgent(string playerId) => PlayerId = playerId;

    /// <summary>What the agent is waiting to be told right now, or null when it is not waiting.</summary>
    public DecisionRequest? Pending { get { lock (_gate) return _pending; } }

    /// <summary>Raised (on the driver's thread) each time the agent starts waiting: the UI shows the question, the network sends it.</summary>
    public event Action<DecisionRequest>? Requested;

    /// <summary>Answers the question being asked: an action, or null to end the turn (an action question only). False when nothing is being asked.</summary>
    public bool Respond(PlayerAction? answer)
    {
        TaskCompletionSource<PlayerAction?>? waiting;
        lock (_gate) { waiting = _waiting; _waiting = null; _pending = null; }
        return waiting != null && waiting.TrySetResult(answer);
    }

    private async ValueTask<PlayerAction?> Ask(DecisionRequest request, CancellationToken cancellation)
    {
        var waiting = new TaskCompletionSource<PlayerAction?>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_waiting != null) throw new InvalidOperationException($"{PlayerId} is already being asked something");
            _waiting = waiting; _pending = request;
        }
        using var registration = cancellation.Register(() =>
        {
            lock (_gate) { if (ReferenceEquals(_waiting, waiting)) { _waiting = null; _pending = null; } }
            waiting.TrySetCanceled(cancellation);
        });
        Requested?.Invoke(request);
        return await waiting.Task.ConfigureAwait(false);
    }

    public async ValueTask<SetupPlacementAction> DecideSetupAsync(GameView view, CancellationToken cancellation = default) =>
        await Ask(new DecisionRequest(DecisionKind.Setup, view, Array.Empty<PlayerAction>()), cancellation).ConfigureAwait(false) as SetupPlacementAction
        ?? throw new InvalidOperationException("The answer to the opening placement must be a SetupPlacementAction");

    public async ValueTask<SubmitChoiceAction> DecidePendingChoiceAsync(GameView view, IReadOnlyList<SubmitChoiceAction> legal, CancellationToken cancellation = default) =>
        await Ask(new DecisionRequest(DecisionKind.PendingChoice, view, legal), cancellation).ConfigureAwait(false) as SubmitChoiceAction
        ?? throw new InvalidOperationException("The answer to a pending choice must be a SubmitChoiceAction");

    public ValueTask<PlayerAction?> DecideActionAsync(GameView view, IReadOnlyList<PlayerAction> legal, CancellationToken cancellation = default) =>
        Ask(new DecisionRequest(DecisionKind.Action, view, legal), cancellation);
}
