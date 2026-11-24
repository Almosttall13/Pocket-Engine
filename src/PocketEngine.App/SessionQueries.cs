namespace PocketEngine.App;

internal static class SessionQueries
{
    internal static OperationOutcome CancelledRead() => SessionResults.Failure(OutcomeKind.Cancelled, "read.cancelled", FailureDomain.Request,
        StateChange.Unchanged, TokenValidity.NotApplicable, true, "failure.cancelled") with { Cancellation = CancellationReason.ReadCancellation };

    internal static async Task<SessionResult<SeatUpdate>> ReadAsync(IMatchSession session, string viewer, int cursor, CancellationToken cancellation)
    {
        try
        {
            cancellation.ThrowIfCancellationRequested();
            return await session.ReadResultAsync(viewer, cursor).WaitAsync(cancellation).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return new(CancelledRead()); }
    }
}
