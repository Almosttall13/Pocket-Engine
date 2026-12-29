using PocketEngine.Actions;
using PocketEngine.App.Presentation;
using PocketEngine.Engine;
using PocketEngine.Model;

namespace PocketEngine.App;

// Relocation lives in MatchController.cs; this partial is the separate P1a
// threading change. Commands enter and resume on the captured host context.
// Async waits release that context, so busy rejection and close can still run.
// Observe state on ExecutionContext; notifications require no view-side marshal.
public sealed partial class MatchController
{
    public ControllerExecutionContext ExecutionContext { get; } = ControllerExecutionContext.CaptureCurrent();

    public Task RunAsync(Func<Task> command) => ExecutionContext.InvokeAsync(() => RunCoreAsync(command));
    public Task StartAsync(DeckList first, DeckList second, SeatController opponent) =>
        ExecutionContext.InvokeAsync(() => StartCoreAsync(first, second, opponent, null, ruleset));
    /// <summary>Starts a new match against the computer at a level, under <paramref name="rules"/>, which need not be the controller's default (the catalog checks the decks against it first).</summary>
    internal Task StartAsync(DeckList first, DeckList second, OpponentLevel opponent, Ruleset rules) =>
        ExecutionContext.InvokeAsync(() => StartCoreAsync(first, second, opponent.Controller, opponent, rules));
    /// <summary>
    /// Sits this table down at one seat of a match whose other player has a table of their own (<see cref="SharedMatch"/>). There is no hand-off screen: while
    /// the other player decides the board stays (<see cref="AwaitingOpponent"/>), and each of their moves is shown when it arrives. The controller owns the seat from here on.
    /// </summary>
    public Task JoinAsync(ISharedSeat seat) => ExecutionContext.InvokeAsync(() => JoinCoreAsync(seat));
    public Task SaveAsync(string path) => ExecutionContext.InvokeAsync(() => SaveCoreAsync(path));
    public Task RestoreAsync(string path) => ExecutionContext.InvokeAsync(() => RestoreCoreAsync(path));
    public Task<(RecordedGame Recording, string Viewer)> ReadReplayAsync(string path) =>
        ExecutionContext.InvokeAsync(() => ReadReplayCoreAsync(path));
    public Task<(RecordedGame Recording, string Viewer)?> ReadFinishedMatchAsync() =>
        ExecutionContext.InvokeAsync(ReadFinishedMatchCoreAsync);
    public Task RevealAsync() => ExecutionContext.InvokeAsync(RevealCoreAsync);
    public Task SubmitIntentAsync(DecisionPresentation decision, MatchIntent intent) =>
        ExecutionContext.InvokeAsync(() => SubmitIntentCoreAsync(decision, intent));
    internal Task SubmitAsync(LocalDecision decision, PlayerAction action) =>
        ExecutionContext.InvokeAsync(() => SubmitCoreAsync(decision, action));
    public Task ClearDecisionRefusalAsync() => ExecutionContext.InvokeAsync(() =>
    {
        ClearDecisionRefusalCore();
        return Task.CompletedTask;
    });
    /// <summary>
    /// The seat on screen gives up the match (see <see cref="CanConcede"/>). Not a busy-gated command: it may be pressed while the opponent's turn is being
    /// played, and the session applies it after the move in progress; the running advance then reaches the finished match and shows it.
    /// </summary>
    public Task ConcedeAsync() => ExecutionContext.InvokeAsync(ConcedeCoreAsync);
    public Task CloseAsync() => ExecutionContext.InvokeAsync(CloseOnceAsync);

    private Task CloseOnceAsync()
    {
        if (_closeCompletion != null) return _closeCompletion.Task;
        var completion = _closeCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = CompleteAsync();
        return completion.Task;

        async Task CompleteAsync()
        {
            try { await CloseCoreAsync(); completion.TrySetResult(); }
            catch (Exception error) { completion.TrySetException(error); }
        }
    }
}
