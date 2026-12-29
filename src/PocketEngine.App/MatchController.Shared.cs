using System.Diagnostics;
using PocketEngine.Model;

namespace PocketEngine.App;

/// <summary>A table at one seat of a <see cref="SharedMatch"/>: it waits for the other table instead of asking for the device to be handed over.</summary>
public sealed partial class MatchController
{
    private ISharedSeat? _shared;
    private Action? _arrived;
    /// <summary>When the last step of a shared match came on screen; 0 when the next one need not wait for it.</summary>
    private long _shownAt;
    /// <summary>This player gave up: a decision that is gone was not answered, so the update that asked for it is still shown.</summary>
    private bool _conceding;
    /// <summary>The call that is showing a shared match's steps, so that a second one waits for it instead of taking every other step.</summary>
    private TaskCompletionSource? _showing;

    /// <summary>Whether the board is on screen with nothing for this player to do until the player at the other table has moved. Always false in other matches.</summary>
    public bool AwaitingOpponent => _shared != null && !Closing && !InputBlocked && Presentation is { Decision: null, Result: null };

    private async Task JoinCoreAsync(ISharedSeat seat)
    {
        long attempt = checked(++_replacementAttempt);
        SetMessage(R("controller.preparing"));
        try
        {
            var rules = seat.RulesetId == ruleset.RulesetId ? ruleset : Rulesets.TryGetValue(seat.RulesetId, out var named) ? named
                : throw new ArgumentException("Unknown ruleset '" + seat.RulesetId + "'.", nameof(seat));
            var candidate = await _lifetime.PrepareAsync(() => ConfigureSession(seat));
            // The seed is not told to a seat, which could work out both decks from it.
            await ReplaceAsync(candidate, rules, seed: 0, seat.PlayerId, seat.PlayerId, attempt, seat);
        }
        catch (Exception error) { PreparationFailed(error, attempt); }
    }

    private void Follow(ISharedSeat? seat)
    {
        ExecutionContext.VerifyAccess();
        if (_shared != null) _shared.Arrived -= _arrived;
        _shared = seat; _arrived = null; _shownAt = 0; _showing = null; _conceding = false;
        if (seat == null) return;
        _arrived = () => _ = ObserveAsync(ExecutionContext.InvokeAsync(() => { if (_shared == seat) ShowNews(); return Task.CompletedTask; }));
        seat.Arrived += _arrived;
    }

    /// <summary>
    /// Shows what the other table did, whatever this one is doing: their opening placement and a concede arrive while this player is deciding too. When steps are being shown
    /// already, that call looks again before it ends.
    /// </summary>
    private void ShowNews()
    {
        if (_shared is { HasNews: true } && _showing == null && !Closing && !InputBlocked) _ = ObserveAsync(ReachDecisionAsync());
    }

    private async Task ShowSharedStepsAsync()
    {
        while (_showing is { } running) await running.Task;
        if (Closing || _shared == null) return;
        var showing = _showing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try { await ShowStepsAsync(); }
        finally
        {
            if (_showing == showing) _showing = null;
            showing.SetResult();
        }
        ShowNews();
    }

    private static async Task ObserveAsync(Task work)
    {
        try { await work; }
        catch (Exception error) { Trace.TraceError("Showing the other table's move failed: {0}", error); }
    }
}
