using PocketEngine.Actions;
using System.Runtime.ExceptionServices;

namespace PocketEngine.App;

public sealed record SessionResult<T>(OperationOutcome Outcome, T? Value = default)
{
    internal Exception? Diagnostic { get; init; }
}

/// <summary>Compatibility for existing tool/spike hosts. Production session outcomes are classified under its command lock.</summary>
public static class SessionResults
{
    private const string Metadata = "PocketEngine.App.OperationOutcome";
    public static async Task<SessionResult<T>> CaptureLegacyAsync<T>(Func<Task<T>> operation, Func<T, OperationOutcome> success)
    {
        try { var value = await operation().ConfigureAwait(false); return new(success(value), value); }
        catch (Exception error)
        {
            var outcome = error.Data[Metadata] as OperationOutcome ?? Failure(OutcomeKind.InfrastructureFailure,
                "operation.unknown", FailureDomain.Infrastructure, StateChange.MayHaveChanged, TokenValidity.Unknown, false, "failure.infrastructure");
            System.Diagnostics.Trace.TraceError("Operation {0}: {1}", outcome.CorrelationId, error);
            return new(outcome) { Diagnostic = error };
        }
    }
    internal static T Legacy<T>(SessionResult<T> result)
    {
        if (result.Outcome.Succeeded || result.Diagnostic == null && (result.Outcome.Kind is OutcomeKind.Refused or OutcomeKind.StaleToken)) return result.Value!;
        var error = result.Diagnostic ?? (result.Outcome.Kind == OutcomeKind.Closed
            ? new ObjectDisposedException("session") : new InvalidOperationException(result.Outcome.Code));
        error.Data[Metadata] = result.Outcome;
        ExceptionDispatchInfo.Capture(error).Throw();
        throw new InvalidOperationException();
    }
    public static OperationOutcome Progress(SessionProgress progress) => Success(progress.Status == Model.GameStatus.Finished
        ? OutcomeKind.Completed : progress.WaitingPlayerId != null ? OutcomeKind.WaitingForDecision : OutcomeKind.Progressed,
        progress.WaitingPlayerId != null ? StateChange.Unchanged : progress.Status == Model.GameStatus.Finished ? StateChange.MayHaveChanged : StateChange.Changed,
        progress.WaitingPlayerId != null ? TokenValidity.Valid : TokenValidity.NotApplicable);
    public static OperationOutcome Success(OutcomeKind kind = OutcomeKind.Progressed, StateChange change = StateChange.Unchanged,
        TokenValidity token = TokenValidity.NotApplicable) => new(kind, "operation.ok", FailureDomain.None, change, token, false);
    public static OperationOutcome Refusal(DecisionRefusal? refusal) => refusal == null ? Success(change: StateChange.Changed, token: TokenValidity.Consumed)
        : new(refusal.IsStale ? OutcomeKind.StaleToken : OutcomeKind.Refused, refusal.IsStale ? "decision.stale"
            : refusal.Validation?.Status == ResponseStatus.Incomplete || refusal.MessageReference?.Key == "session.incomplete" ? "response.incomplete" : "response.illegal",
            FailureDomain.Request, StateChange.Unchanged, refusal.IsStale ? TokenValidity.Invalid : TokenValidity.Valid, false,
            refusal.MessageReference ?? MessageRef.Create("content.text", new TextArgument("text", refusal.Message))) { Validation = refusal.Validation };
    internal static OperationOutcome Failure(OutcomeKind kind, string code, FailureDomain domain, StateChange change,
        TokenValidity token, bool retry, string message) => new(kind, code, domain, change, token, retry,
            MessageRef.Create(message), Guid.NewGuid().ToString("N"));
}

/// <summary>Throwing compatibility helpers for existing tools/spikes. The production host consumes the typed interface.</summary>
public static class SessionCompatibility
{
    public static async Task<SessionProgress> AdvanceAsync(this IMatchSession session) =>
        SessionResults.Legacy(await session.AdvanceResultAsync().ConfigureAwait(false));
    public static async Task<SeatUpdate> ReadSeatAsync(this IMatchSession session, string viewer, int cursor = 0) =>
        SessionResults.Legacy(await session.ReadResultAsync(viewer, cursor).ConfigureAwait(false));
    internal static async Task<DecisionRefusal?> SubmitDecisionAsync(this IMatchSession session, DecisionToken token, PlayerAction action) =>
        SessionResults.Legacy(await session.SubmitResultAsync(token, action).ConfigureAwait(false));
    public static async Task<LocalMatchFile> CaptureAsync(this IMatchSession session) =>
        SessionResults.Legacy(await session.CaptureResultAsync().ConfigureAwait(false));
}
