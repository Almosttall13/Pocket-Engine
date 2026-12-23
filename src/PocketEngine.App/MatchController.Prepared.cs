using System.Globalization;
using PocketEngine.App.Presentation;

namespace PocketEngine.App;

public sealed partial class MatchController
{
    internal Task RestorePreparedAsync(LocalMatchFile file) => ExecutionContext.InvokeAsync(async () =>
    {
        long attempt = checked(++_replacementAttempt);
        var recording = file.ReadRecording();
        var restored = await _lifetime.PrepareAsync(() => ConfigureSession(LocalGameSession.Restore(RulesFor(recording), cards, file)));
        string? viewer = file.Controllers.All(c => c == SeatController.Human) ? null : ReplayViewer(file, recording);
        await ReplaceAsync(restored, RulesFor(recording), recording.Seed, recording.Players![0].PlayerId, viewer, attempt);
    });

    /// <summary>Translate display content without changing engine state, decision identity or history scope.</summary>
    public BattlefieldPresentation? ProjectLocale(CultureInfo culture)
    {
        ExecutionContext.VerifyAccess();
        if (Presentation is not { } current || Update is not { } update || current.Revision != update.Revision) return Presentation;
        var projector = new BattlefieldProjector(cards, ActiveRuleset, culture);
        var localized = projector.Project(update, MatchHistory.Localize(current.Events, new EnglishTextResolver(culture)), current.Revision, current.ViewGeneration);
        // The decision on screen, worded in this language: the same token and offers, so what the player picks is what the controller holds.
        // A stopped or stale board is worded in this language too, and stays as closed to input as it was.
        return localized with
        {
            Decision = Localize(current.Decision, localized.Decision), Result = current.Result == null ? null : localized.Result,
            IsReadOnly = current.IsReadOnly, IsStale = current.IsStale, DisplayFailure = current.DisplayFailure,
        };
    }

    private static DecisionPresentation? Localize(DecisionPresentation? current, DecisionPresentation? localized)
    {
        if (current == null || localized == null || localized.Token != current.Token
            || !localized.Actions.Select(a => a.Id).SequenceEqual(current.Actions.Select(a => a.Id))
            || localized.Choice?.ContextId != current.Choice?.ContextId) return current;
        return localized;
    }

    public Task SynchronizeAsync() => RunAsync(async () =>
    {
        // A stopped match keeps the board it stopped on: reading it again could show half of the step that failed.
        if (_session is not { } session || _viewer is not { } viewer || Closing || Faulted) return;
        var scope = ViewScope;
        var read = await session.ReadResultAsync(viewer, _eventCursors.GetValueOrDefault(viewer));
        if (!IsCurrent(session, scope)) return;
        if (!read.Outcome.Succeeded) { await HandleOutcomeAsync(read.Outcome, scope); return; }
        if (read.Value is { } update && ValidUpdate(update, session.SessionId, viewer)) PublishView(update);
    });
}
