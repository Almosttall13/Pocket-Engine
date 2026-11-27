using PocketEngine.Actions;
using PocketEngine.Engine;

namespace PocketEngine.App;

public sealed partial class LocalGameSession
{
    public Task<SessionResult<ResponseValidation>> ValidateResponseResultAsync(DecisionToken token, MatchIntent? draft) =>
        Result(() => ValidateResponseCoreAsync(token, draft), value => value.Code == "decision.stale"
            ? SessionResults.Refusal(DecisionRefusal.FromMessage("session.stale", stale: true)) : SessionResults.Success());

    private async Task<ResponseValidation> ValidateResponseCoreAsync(DecisionToken token, MatchIntent? draft)
    {
        await EnterCommandAsync(allowClosed: true).ConfigureAwait(false);
        try
        {
            RequireOperation(mutation: false);
            if (_waiting is not { } waiting || waiting.Decision.Token != token)
                return new(ResponseStatus.Illegal, "decision.stale", [], MessageRef.Create("session.stale"));
            var action = ResolveResponse(waiting.Decision, draft);
            return ResponseValidationAdapter.ToView(action == null && draft != null
                ? ActionValidation.Illegal("response.selection") : _engine.DryRun(token.ViewerId, action));
        }
        catch (Exception error) { throw Classify(error, mutation: false, FailureDomain.Request); }
        finally { _commands.Release(); }
    }

    private static PlayerAction? ResolveResponse(LocalDecision decision, MatchIntent? draft) => draft switch
    {
        SelectActionIntent selection => decision.Request.Legal.SingleOrDefault(action => ActionIdentity.For(action) == selection.Id),
        PlaceOpeningIntent when decision.Opening != null => ResponseValidationAdapter.Action(decision.Token.ViewerId, draft),
        AnswerChoiceIntent when decision.Request.Kind == Ai.DecisionKind.PendingChoice => ResponseValidationAdapter.Action(decision.Token.ViewerId, draft),
        _ => null,
    };

    public Task<SessionResult<DecisionRefusal?>> SubmitResponseResultAsync(DecisionToken token, MatchIntent? response) => response is SelectActionIntent selected
        ? SubmitOfferResultAsync(token, selected.Id)
        : Result(() => RunMutationAsync(() => SubmitResponseCoreAsync(token, response)), SessionResults.Refusal);

    private Task<DecisionRefusal?> SubmitResponseCoreAsync(DecisionToken token, MatchIntent? response) =>
        SubmitCoreAsync(token, null, response: response, typedResponse: true);
}
