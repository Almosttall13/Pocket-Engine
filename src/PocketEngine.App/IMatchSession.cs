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
    Task<SessionResult<LocalMatchFile>> CaptureResultAsync();
}
