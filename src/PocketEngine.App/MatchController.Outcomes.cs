using System.Diagnostics;
using PocketEngine.App.Presentation;

namespace PocketEngine.App;

public sealed partial class MatchController
{
    private OperationOutcome? _lastOutcome;
    private OperationOutcome? _readOnlyOutcome;
    private bool _projectionStale, _operationBlocked, _resumePending;
    private bool _displayRetrySafe, _operationRetrySafe;
    public OperationOutcome? LastOutcome { get => _lastOutcome; private set => SetOwned(ref _lastOutcome, value); }
    public bool ProjectionStale { get => _projectionStale; private set => SetOwned(ref _projectionStale, value); }
    public bool InputBlocked => Faulted || ProjectionStale || _operationBlocked || _resumePending;
    public bool CanRetry => !Closing && (ProjectionStale ? _displayRetrySafe : _resumePending || _operationBlocked && _operationRetrySafe);
    internal Func<SeatUpdate, EventCuePresentation, long, BattlefieldPresentation>? ProjectForTest { get; set; }

    private void DisplayFailure(OperationOutcome outcome)
    {
        LastOutcome = outcome;
        if (outcome.Message is { } message) SetMessage(message);
        else NotifyCommandStateChanged();
    }
    private void StaleDisplay(OperationOutcome failure)
    {
        var old = Presentation;
        var scope = ViewScope;
        _views.Advance(scope.SessionId, scope.ViewerId);
        _publishedRevision = -1; // A fresh read may legitimately have the same session revision.
        ProjectionStale = true;
        Interaction.SuspendValidation();
        _displayRetrySafe = failure.RetrySafe;
        Presentation = old != null && old.SessionId == scope.SessionId && old.ViewerId == scope.ViewerId
            ? old with { IsStale = true, DisplayFailure = failure, ViewGeneration = ViewScope.Generation } : null;
        LastOutcome = failure;
        ViewChanged?.Invoke();
        DisplayFailure(failure);
    }
    private async Task HandleOutcomeAsync(OperationOutcome outcome, ViewScope scope)
    {
        if (Closing || !_views.IsCurrent(scope)) return;
        LastOutcome = outcome;
        if (outcome.Succeeded) return;
        if (outcome.Kind is OutcomeKind.StaleToken or OutcomeKind.Refused) { DisplayFailure(outcome); return; }
        if (outcome.Domain == FailureDomain.Projection || outcome.StateChange == StateChange.Unchanged
            && outcome.Domain == FailureDomain.Infrastructure && outcome.RetrySafe)
        {
            StaleDisplay(outcome);
            return;
        }
        if (outcome.Domain == FailureDomain.Agent && outcome.StateChange == StateChange.Unchanged && outcome.RetrySafe)
        {
            _operationBlocked = true;
            _operationRetrySafe = true;
            // Show the authoritative state after the preceding successful command, without asking the agent again.
            if (_session is { } session && _viewer is { } viewer)
            {
                var read = await session.ReadResultAsync(viewer, _eventCursors.GetValueOrDefault(viewer));
                if (!IsCurrent(session, scope)) return;
                if (!read.Outcome.Succeeded) { await HandleOutcomeAsync(read.Outcome, scope); return; }
                if (read.Value is { } update) PublishView(update);
            }
            if (!_views.IsCurrent(scope)) return;
            DisplayFailure(outcome);
            return;
        }
        if (outcome.Domain != FailureDomain.Persistence && outcome.Kind != OutcomeKind.Closed)
        {
            Faulted = true;
            _operationRetrySafe = false;
            _readOnlyOutcome = outcome;
            _operationBlocked = true;
            ClearDecisionRefusalCore();
            NextViewer = null;
            var old = Presentation;
            _views.Advance(scope.SessionId, scope.ViewerId);
            _publishedRevision = -1;
            Interaction.Publish(null);
            Presentation = old == null ? null : old with { Decision = null, Result = null, IsReadOnly = true, IsStale = true, DisplayFailure = outcome, ViewGeneration = ViewScope.Generation };
            ViewChanged?.Invoke();
            var faultScope = ViewScope;
            // An engine failure can leave the game half-changed, so the board and Battle Log stay as last published, before the failed step (Milestone 6 G5).
            // Any other failure happened around the engine, whose game is whole: show where it stands.
            if (outcome.Domain != FailureDomain.Engine && _session is { } session && _viewer is { } viewer)
            {
                var read = await session.ReadResultAsync(viewer, _eventCursors.GetValueOrDefault(viewer));
                if (!IsCurrent(session, faultScope)) return;
                if (read.Outcome.Succeeded && read.Value is { } update) PublishView(update);
                if (ProjectionStale) return;
            }
        }
        DisplayFailure(outcome);
    }
    private void ResetOutcome()
    {
        ProjectionStale = false; _operationBlocked = false; _resumePending = false; LastOutcome = null; _readOnlyOutcome = null;
        _displayRetrySafe = false; _operationRetrySafe = false;
    }
    private async Task RecoverCoreAsync()
    {
        if (Closing || !CanRetry || _session is not { } session) return;
        if (ProjectionStale && _viewer is { } viewer)
        {
            var scope = ViewScope;
            var update = await ReadSeatAsync(session, viewer, scope);
            if (update == null) return;
            PublishView(update);
            // At a shared table nothing is asked of a computer again: go straight on with the moves that arrived meanwhile.
            if (_shared != null) { if (!ProjectionStale && !Faulted) await ReachDecisionAsync(); return; }
            if (!ProjectionStale && !Faulted && Presentation?.Decision == null && Presentation?.Result == null)
            {
                _resumePending = true;
                SetMessage(R("recovery.continue"));
            }
            return;
        }
        _operationBlocked = false; _resumePending = false; _operationRetrySafe = false; LastOutcome = null;
        await ReachDecisionAsync(); // One explicit user recovery; no automatic retry loop on failure.
    }
    public Task RecoverAsync() => ExecutionContext.InvokeAsync(RecoverCoreAsync);
    private static OperationOutcome WithOperation(OperationOutcome outcome, MessageRef operation) => outcome.Message == null ? outcome
        : outcome with { Message = R("failure.operation", new NestedMessageArgument("operation", operation), new NestedMessageArgument("reason", outcome.Message)) };
}
