namespace PocketEngine.App;

/// <summary>Resolves only the current seat's issued offers. Final admission rechecks the token under the mutation gate.</summary>
internal static class SessionOffers
{
    internal static async Task<SessionResult<DecisionRefusal?>> SubmitAsync(IMatchSession session, DecisionToken token, ActionId id)
    {
        if (token.SessionId != session.SessionId)
            return Refused(DecisionRefusal.FromMessage("session.stale", stale: true));
        var read = await session.ReadResultAsync(token.ViewerId).ConfigureAwait(false);
        if (!read.Outcome.Succeeded) return new(read.Outcome) { Diagnostic = read.Diagnostic };
        if (read.Value?.Decision is not { } decision || decision.Token != token)
            return Refused(DecisionRefusal.FromMessage("session.stale", stale: true));
        var matches = decision.Request.Legal.Where(action => action.PlayerId == token.ViewerId && ActionIdentity.For(action) == id).ToArray();
        if (matches.Length != 1) return Refused(DecisionRefusal.FromMessage("session.offer.unknown"));
        return await session.SubmitResultAsync(token, matches[0]).ConfigureAwait(false);
    }
    private static SessionResult<DecisionRefusal?> Refused(DecisionRefusal refusal) => new(SessionResults.Refusal(refusal), refusal);
}
