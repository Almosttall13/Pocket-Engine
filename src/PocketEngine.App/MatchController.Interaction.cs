namespace PocketEngine.App;

public sealed partial class MatchController
{
    public InteractionModel Interaction { get; } = new();

    public Task UpdateDraftAsync(DecisionToken token, MatchIntent? draft) => ExecutionContext.InvokeAsync(async () =>
    {
        await ValidateDraftCoreAsync(token, draft);
    });

    /// <summary>Bootstrap a new editor or revalidate the authoritative draft after display recovery. Rendering cannot undo cancellation.</summary>
    public Task RefreshDraftAsync(DecisionToken token, MatchIntent? initialDraft) => ExecutionContext.InvokeAsync(async () =>
    {
        if (Interaction.IsDraftCancelled) return;
        await ValidateDraftCoreAsync(token, Interaction.HasInitializedDraft ? Interaction.Draft : initialDraft);
    });

    private async Task<long?> ValidateDraftCoreAsync(DecisionToken token, MatchIntent? draft)
    {
        if (Closing || InputBlocked || _session is not { } session || Interaction.Token != token) return null;
        var request = Interaction.Edit(token, draft);
        long generation = Interaction.Generation;
        if (request == null) return generation;
        ClearDecisionRefusalCore();
        var scope = ViewScope;
        var result = await session.ValidateResponseResultAsync(token, draft);
        if (!IsCurrent(session, scope)) return null;
        if (result.Outcome.Kind == OutcomeKind.StaleToken)
        {
            Interaction.Publish(null);
            LastOutcome = result.Outcome;
            if (_viewer is { } viewer) await RefreshDecisionAsync(viewer);
            return null;
        }
        var validation = result.Outcome.Succeeded && result.Value != null ? result.Value
            : new ResponseValidation(ResponseStatus.Illegal, result.Outcome.Code, [], result.Outcome.Message ?? R("response.validation.unavailable"));
        Interaction.Apply(request.Value, validation);
        return generation;
    }
}
