using PocketEngine.Actions;

namespace PocketEngine.App;

/// <summary>Internal compatibility seam for engine tests/spikes, absent from the player-facing session API.</summary>
internal interface ILegacyActionSubmission
{
    Task<SessionResult<DecisionRefusal?>> SubmitResultAsync(DecisionToken token, PlayerAction action);
}

internal static class LegacyActionSubmission
{
    internal static Task<SessionResult<DecisionRefusal?>> SubmitResultAsync(this IMatchSession session, DecisionToken token, PlayerAction action) =>
        session is ILegacyActionSubmission legacy ? legacy.SubmitResultAsync(token, action)
            : session.SubmitResponseResultAsync(token, action switch
            {
                SetupPlacementAction setup => new PlaceOpeningIntent(setup.ActiveInstanceId, setup.BenchInstanceIds == null ? default : [.. setup.BenchInstanceIds]),
                SubmitChoiceAction choice => new AnswerChoiceIntent(App.Presentation.PresentationAdapter.ToView(choice.Response)),
                null => null,
                _ => new SelectActionIntent(ActionIdentity.For(action)),
            });

    internal static Task<SessionResult<DecisionRefusal?>> SubmitResponseAsync(IMatchSession session, DecisionToken token, MatchIntent? response)
    {
        if (session is not ILegacyActionSubmission legacy)
            return Task.FromResult(new SessionResult<DecisionRefusal?>(SessionResults.Failure(OutcomeKind.Refused, "submission.unavailable", FailureDomain.Request,
                StateChange.Unchanged, TokenValidity.NotApplicable, false, "response.validation.unavailable")));
        return response is SelectActionIntent selected ? SessionOffers.SubmitAsync(session, token, selected.Id)
            : legacy.SubmitResultAsync(token, ResponseValidationAdapter.Action(token.ViewerId, response)!);
    }
}
