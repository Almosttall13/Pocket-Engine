namespace PocketEngine.App;

/// <summary>A running match. Seat-scoped reads expose a token; submission validates its session, decision and viewer before admission.</summary>
public interface IMatchSession : IAsyncDisposable
{
    SessionId SessionId { get; }
    bool IsAiThinking => false;
    Task<SessionResult<SessionProgress>> AdvanceResultAsync();
    Task<SessionResult<SeatUpdate>> ReadResultAsync(string viewer, int cursor = 0);
    Task<SessionResult<SeatUpdate>> ReadResultAsync(string viewer, int cursor, CancellationToken cancellation) =>
        SessionQueries.ReadAsync(this, viewer, cursor, cancellation);
    Task<SessionResult<DecisionRefusal?>> SubmitOfferResultAsync(DecisionToken token, ActionId actionId) => SessionOffers.SubmitAsync(this, token, actionId);
    Task<SessionResult<ResponseValidation>> ValidateResponseResultAsync(DecisionToken token, MatchIntent? draft) =>
        Task.FromResult(new SessionResult<ResponseValidation>(SessionResults.Failure(OutcomeKind.Refused, "validation.unavailable", FailureDomain.Request,
            StateChange.Unchanged, TokenValidity.NotApplicable, false, "response.validation.unavailable")));
    Task<SessionResult<DecisionRefusal?>> SubmitResponseResultAsync(DecisionToken token, MatchIntent? response) => LegacyActionSubmission.SubmitResponseAsync(this, token, response);
    /// <summary>
    /// Gives up the match for a human seat: the engine ends the game at once and the other seat wins (win reason <c>concede</c>). Unlike a response it needs no
    /// decision token, because a player may concede on either turn and whatever is pending; it waits behind a move that is already being made (an AI's included)
    /// and is refused for an AI seat or a finished match. A host must bind <paramref name="viewer"/> to the caller, as for every seat-scoped call.
    /// </summary>
    Task<SessionResult<DecisionRefusal?>> ConcedeResultAsync(string viewer) =>
        Task.FromResult(new SessionResult<DecisionRefusal?>(SessionResults.Failure(OutcomeKind.Refused, "concede.unavailable", FailureDomain.Request,
            StateChange.Unchanged, TokenValidity.NotApplicable, false, "session.concede.unavailable")));
    Task<SessionResult<LocalMatchFile>> CaptureResultAsync();
}
