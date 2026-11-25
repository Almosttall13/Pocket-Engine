using PocketEngine.Actions;
using PocketEngine.Engine;

namespace PocketEngine.App;

/// <summary>Sensitive, unredacted diagnostic data. Never a resumable save; never exported automatically.</summary>
public sealed record DiagnosticJournal(string Format, int SchemaVersion, bool ContainsPrivateInformation, string Redaction, string Json);

/// <summary>Explicit local diagnostic capability, separate from the player-facing IMatchSession API.</summary>
public interface ISessionDiagnostics
{
    Task<SessionResult<DiagnosticJournal>> CaptureDiagnosticResultAsync();
}

public sealed partial class LocalGameSession : ISessionDiagnostics
{
    private readonly SubmissionJournal _journal;
    private readonly Dictionary<string, SeatController> _journalControllers;
    private long _journalSubmissionId;
    private long? _journalHumanRequestId;
    private OperationOutcome? _journalOutcome;

    // Test-only configuration. Capture itself is always enabled in production.
    internal void ConfigureEngineForTest(Action<RulesEngine>? configure = null)
    {
        if (_activeAiToken != null) throw new InvalidOperationException("Configure only between driver steps.");
        ThrowIfDisposed();
        configure?.Invoke(_engine);
    }

    private void JournalSubmission(PlayerAction action)
    {
        var controller = _journalControllers[action.PlayerId];
        var token = new JournalToken(SessionId, checked(++_journalSubmissionId), action.PlayerId, controller.ToString(),
            controller == SeatController.Human ? _journalHumanRequestId : null);
        _journal.Apply(_engine, action, token, BeforeSubmissionForTest);
    }

    public async Task<SessionResult<DiagnosticJournal>> CaptureDiagnosticResultAsync()
    {
        await EnterCommandAsync(allowClosed: true).ConfigureAwait(false);
        try
        {
            RequireOperation(mutation: false); // read-only faulted sessions deliberately remain capturable here
            var snapshot = SnapshotJournal();
            return new(SessionResults.Success(), new(snapshot.Format, snapshot.SchemaVersion,
                snapshot.ContainsPrivateInformation, snapshot.Redaction, snapshot.ToJson()));
        }
        catch (Exception error)
        {
            var classified = Classify(error, mutation: false, FailureDomain.Persistence);
            return new(classified.Outcome) { Diagnostic = classified.Original };
        }
        finally { _commands.Release(); }
    }

    private JournalSnapshot SnapshotJournal() => _journal.Snapshot() with { Revision = _revision, LastOutcome = _journalOutcome };

    internal async Task<JournalSnapshot> CaptureJournalSpikeAsync()
    {
        await EnterCommandAsync(allowClosed: true).ConfigureAwait(false);
        try { ThrowIfDisposed(); return SnapshotJournal(); }
        finally { _commands.Release(); }
    }

    internal JournalSnapshot ReadJournalSpikeAtSubmissionBoundary() => SnapshotJournal();
}
