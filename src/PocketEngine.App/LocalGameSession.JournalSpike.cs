using PocketEngine.Actions;
using PocketEngine.Engine;

namespace PocketEngine.App;

public sealed partial class LocalGameSession
{
    private SubmissionJournal? _journalSpike;
    private Guid _journalSessionId;
    private Dictionary<string, SeatController>? _journalControllers;
    private long _journalSubmissionId;
    private long? _journalHumanRequestId;

    // Internal opt-in, between operations only. No diagnostic UI, persistence, or engine fault export API is introduced.
    // configure is a test-only injection point (observers/invariant mode); production never enables the spike.
    internal void EnableJournalSpike(Action<RulesEngine>? configure = null)
    {
        if (_step != null || _journalSpike != null) throw new InvalidOperationException("Enable the journal once, between driver steps.");
        ThrowIfDisposed();
        var origin = _engine.ExportRecording();
        _journalSpike = new SubmissionJournal(origin);
        _journalSessionId = Guid.NewGuid();
        _journalControllers = origin.Players!.Select((player, index) => (player.PlayerId, Controller: _controllers[index]))
            .ToDictionary(seat => seat.PlayerId, seat => seat.Controller, StringComparer.Ordinal);
        configure?.Invoke(_engine);
        _driver.Submission = JournalSubmission;
    }

    private void JournalSubmission(PlayerAction action)
    {
        var controller = _journalControllers![action.PlayerId];
        var token = new JournalToken(_journalSessionId, ++_journalSubmissionId, action.PlayerId, controller.ToString(),
            controller == SeatController.Human ? _journalHumanRequestId : null);
        _journalSpike!.Apply(_engine, action, token);
    }

    internal async Task<JournalSnapshot> CaptureJournalSpikeAsync()
    {
        await EnterCommandAsync().ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            return (_journalSpike ?? throw new InvalidOperationException("The D18 spike is not enabled.")).Snapshot();
        }
        finally { _commands.Release(); }
    }

    // Test/spike inspection only: caller is already at the serialized submission boundary.
    internal JournalSnapshot ReadJournalSpikeAtSubmissionBoundary() => _journalSpike!.Snapshot();
}
