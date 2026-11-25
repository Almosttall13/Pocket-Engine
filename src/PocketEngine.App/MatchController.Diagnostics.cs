namespace PocketEngine.App;

public sealed partial class MatchController : ISessionDiagnostics
{
    // Opt-in local tooling capability; no player view, disk write or automatic export is introduced.
    Task<SessionResult<DiagnosticJournal>> ISessionDiagnostics.CaptureDiagnosticResultAsync() =>
        ExecutionContext.InvokeAsync(async () =>
        {
            var session = _session;
            var scope = ViewScope;
            if (Closing || session is not ISessionDiagnostics diagnostics) return ClosedDiagnostic();
            var result = await diagnostics.CaptureDiagnosticResultAsync();
            return IsCurrent(session, scope) ? result : ClosedDiagnostic();
        });

    private static SessionResult<DiagnosticJournal> ClosedDiagnostic() => new(SessionResults.Failure(
        OutcomeKind.Closed, "session.closed", FailureDomain.None, StateChange.Unchanged, TokenValidity.Invalid, false, "failure.closed"));
}
