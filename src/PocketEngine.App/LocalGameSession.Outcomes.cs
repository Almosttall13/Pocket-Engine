using PocketEngine.Actions;
using PocketEngine.Engine;

namespace PocketEngine.App;

public sealed partial class LocalGameSession
{
    private volatile bool _closeRequested;
    private volatile SessionState _state;
    private OperationOutcome? _readOnly;
    private Exception? _readOnlyDiagnostic;
    private bool _submissionAttempted;
    internal void RequestRetirement(CancellationReason reason = CancellationReason.MatchReplacement) => RequestClose(reason);
    public SessionState State => _disposed ? SessionState.Disposed : _closeRequested ? SessionState.Closing : _state;
    internal Func<Task>? BeforeAgentDecisionForTest { get; set; }
    internal Action? BeforeSubmissionForTest { get; set; }

    private sealed class BoundaryFailure(OperationOutcome outcome, Exception original) : Exception
    {
        internal OperationOutcome Outcome => outcome;
        internal Exception Original => original;
    }
    private sealed class AgentFailure(Exception original) : Exception("Agent decision failed", original);
    private BoundaryFailure Classify(Exception error, bool mutation, FailureDomain operation)
    {
        if (error is BoundaryFailure classified) return classified;
        var original = error is AgentFailure { InnerException: { } cause } ? cause : error;
        OperationOutcome outcome;
        if (_closeRequested || _disposed)
            outcome = SessionResults.Failure(OutcomeKind.Closed, "session.closed", FailureDomain.None,
                mutation && _submissionAttempted ? StateChange.MayHaveChanged : StateChange.Unchanged, TokenValidity.Invalid, false, "failure.closed");
        else if (_engine.IsFaulted || error is InvariantViolation)
            outcome = SessionResults.Failure(OutcomeKind.Faulted, "engine.faulted", FailureDomain.Engine,
                mutation ? StateChange.MayHaveChanged : StateChange.Unchanged, TokenValidity.Invalid, false, "failure.engine");
        else if (error is AgentFailure && !_submissionAttempted && original is not OutOfMemoryException)
            outcome = SessionResults.Failure(original is OperationCanceledException ? OutcomeKind.Cancelled : original is TimeoutException
                ? OutcomeKind.TimedOut : OutcomeKind.InfrastructureFailure, original is OperationCanceledException ? "agent.cancelled"
                : original is TimeoutException ? "agent.timeout" : "agent.failed", FailureDomain.Agent, StateChange.Unchanged,
                TokenValidity.NotApplicable, true, original is OperationCanceledException ? "failure.cancelled" : original is TimeoutException ? "failure.timeout" : "failure.agent");
        else if (!mutation && error is ArgumentException)
            outcome = SessionResults.Failure(OutcomeKind.Refused, "request.invalid", FailureDomain.Request, StateChange.Unchanged,
                _waiting != null ? TokenValidity.Valid : TokenValidity.NotApplicable, false, "failure.request");
        else
            outcome = SessionResults.Failure(OutcomeKind.InfrastructureFailure, operation == FailureDomain.Persistence ? "capture.failed" : "operation.failed",
                operation, mutation ? StateChange.MayHaveChanged : StateChange.Unchanged,
                mutation ? TokenValidity.Unknown : _waiting != null ? TokenValidity.Valid : TokenValidity.NotApplicable,
                !mutation && original is not OutOfMemoryException, operation == FailureDomain.Persistence ? "failure.persistence"
                    : !mutation ? "failure.read" : "failure.infrastructure");
        outcome = outcome with { Cancellation = _closeRequested ? _closeReason : outcome.Kind == OutcomeKind.TimedOut ? CancellationReason.AgentTimeBudget
            : outcome.Kind == OutcomeKind.Cancelled ? CancellationReason.AgentCancelled : CancellationReason.None };
        if (outcome.Domain == FailureDomain.Engine || mutation && outcome.StateChange == StateChange.MayHaveChanged)
        {
            _readOnly = outcome;
            _readOnlyDiagnostic = original;
            _waiting = null;
            _state = SessionState.Faulted;
        }
        _journalOutcome = outcome;
        try { System.Diagnostics.Trace.TraceError("Session operation {0}: {1}", outcome.CorrelationId, original); }
        catch (Exception) { /* Diagnostic formatting/sinks cannot change the classified result. */ }
        return new(outcome, original);
    }
    private void RequireOperation(bool mutation, bool capture = false)
    {
        if (_disposed || _closeRequested) throw new BoundaryFailure(SessionResults.Failure(OutcomeKind.Closed, "session.closed", FailureDomain.None,
            StateChange.Unchanged, TokenValidity.Invalid, false, "failure.closed"), new ObjectDisposedException(nameof(LocalGameSession)));
        if ((mutation || capture) && _readOnly is { } failure) throw new BoundaryFailure(failure with
        {
            Kind = OutcomeKind.Faulted, Code = "session.readonly", StateChange = StateChange.Unchanged, TokenValidity = TokenValidity.Invalid, RetrySafe = false,
        }, _readOnlyDiagnostic ?? new InvalidOperationException("The session is read-only after a failed operation."));
    }
    private void ApplySubmission(PlayerAction action)
    {
        lock (_closeGate)
        {
            if (_closeRequested) throw ClosedFailure();
            _submissionAttempted = true;
        }
        JournalSubmission(action);
    }
    private static async Task<SessionResult<T>> Result<T>(Func<Task<T>> operation, Func<T, OperationOutcome> success)
    {
        try { var value = await operation().ConfigureAwait(false); return new(success(value), value); }
        catch (BoundaryFailure error) { return new(error.Outcome) { Diagnostic = error.Outcome.Kind == OutcomeKind.Closed && error.Original is OperationCanceledException ? null : error.Original }; }
    }
    public Task<SessionResult<SessionProgress>> AdvanceResultAsync() => Result(() => RunMutationAsync(AdvanceCoreAsync), SessionResults.Progress);
    public Task<SessionResult<SeatUpdate>> ReadResultAsync(string viewer, int cursor = 0) => Result(() => ReadCoreAsync(viewer, cursor), _ => SessionResults.Success());
    public async Task<SessionResult<SeatUpdate>> ReadResultAsync(string viewer, int cursor, CancellationToken cancellation)
    {
        try { return await Result(() => ReadCoreAsync(viewer, cursor, cancellation), _ => SessionResults.Success()).ConfigureAwait(false); }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return new(SessionQueries.CancelledRead()); }
    }
    internal Task<SessionResult<DecisionRefusal?>> SubmitResultAsync(DecisionToken token, PlayerAction action) => Result(() => RunMutationAsync(() => SubmitCoreAsync(token, action)), SessionResults.Refusal);
    Task<SessionResult<DecisionRefusal?>> ILegacyActionSubmission.SubmitResultAsync(DecisionToken token, PlayerAction action) => SubmitResultAsync(token, action);
    public Task<SessionResult<DecisionRefusal?>> SubmitOfferResultAsync(DecisionToken token, ActionId actionId) =>
        Result(() => RunMutationAsync(() => SubmitCoreAsync(token, null, actionId)), SessionResults.Refusal);
    public Task<SessionResult<DecisionRefusal?>> ConcedeResultAsync(string viewer) =>
        Result(() => RunMutationAsync(() => ConcedeCoreAsync(viewer)), refusal => refusal == null
            ? SessionResults.Success(OutcomeKind.Completed, StateChange.Changed, TokenValidity.NotApplicable) : SessionResults.Refusal(refusal));
    public Task<SessionResult<LocalMatchFile>> CaptureResultAsync() => Result(CaptureCoreAsync, _ => SessionResults.Success());
    public async Task<SessionProgress> AdvanceAsync() => SessionResults.Legacy(await AdvanceResultAsync().ConfigureAwait(false));
    public async Task<SeatUpdate> ReadSeatAsync(string viewer, int cursor = 0) => SessionResults.Legacy(await ReadResultAsync(viewer, cursor).ConfigureAwait(false));
    internal async Task<DecisionRefusal?> SubmitDecisionAsync(DecisionToken token, PlayerAction action) => SessionResults.Legacy(await SubmitResultAsync(token, action).ConfigureAwait(false));
    public async Task<LocalMatchFile> CaptureAsync() => SessionResults.Legacy(await CaptureResultAsync().ConfigureAwait(false));
}
