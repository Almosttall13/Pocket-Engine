using System.Text.Json;
using PocketEngine.Actions;
using PocketEngine.Engine;

namespace PocketEngine.App;

internal enum JournalOutcome { InFlight, Refused, Faulted, Uncertain }
internal enum JournalAdmission { NotAdmitted, Unknown }
internal enum JournalStateChange { Unchanged, MayHaveChanged }

internal sealed record JournalToken(SessionId SessionId, long SubmissionId, string PlayerId, string Controller, long? HumanRequestId)
{
    public DecisionToken? DecisionToken => HumanRequestId is { } id ? new(SessionId, id, PlayerId) : null;
}
internal sealed record JournalEntry(JournalToken Token, string ActionJson);
internal sealed record JournalAttempt(JournalEntry Submission, JournalOutcome Outcome, JournalAdmission Admission,
    JournalStateChange StateChange, string? ExceptionType, string? Detail, bool DetailTruncated);

/// <summary>D18 diagnostic data, deliberately not a RecordedGame or resumable LocalMatchFile.</summary>
internal sealed record JournalSnapshot(string Format, int SchemaVersion, bool ContainsPrivateInformation, string Redaction,
    string EngineBuild, string OriginRecordingJson, JournalEntry[] Successful, JournalAttempt? Attempt)
{
    public long Revision { get; init; }
    public OperationOutcome? LastOutcome { get; init; }
    internal string ToJson() => JsonSerializer.Serialize(this, ActionJson.Options);
}

/// <summary>
/// Production D18 journal. The host serializes every call at the engine submission boundary.
/// Owns wire copies, not caller actions or live state. Export reads these copies only, even after an engine fault.
/// </summary>
internal sealed class SubmissionJournal
{
    private readonly string _origin;
    private readonly List<JournalEntry> _successful = [];
    private JournalAttempt? _attempt;
    private bool _stopped;

    internal SubmissionJournal(RecordedGame origin) => _origin = origin.ToJson();

    internal void Apply(RulesEngine engine, PlayerAction action, JournalToken token, Action? beforeApply = null)
    {
        if (_stopped || _attempt?.Outcome == JournalOutcome.InFlight)
            throw new InvalidOperationException("This diagnostic journal cannot accept another submission.");
        // Serialize BEFORE calling the engine. Failure here cannot turn an applied action into a missing entry.
        var entry = new JournalEntry(token, ActionJson.Serialize(action));
        _successful.EnsureCapacity(checked(_successful.Count + 1));
        _attempt = new(entry, JournalOutcome.InFlight, JournalAdmission.Unknown, JournalStateChange.MayHaveChanged, null, null, false);
        try { beforeApply?.Invoke(); engine.PerformAction(action); }
        catch (Exception error)
        {
            bool refused = error is RuleViolation && !engine.IsFaulted;
            string detail;
            try { detail = error.ToString(); }
            catch (Exception) { detail = "Exception detail unavailable."; }
            _attempt = new(entry, refused ? JournalOutcome.Refused : engine.IsFaulted ? JournalOutcome.Faulted : JournalOutcome.Uncertain,
                refused ? JournalAdmission.NotAdmitted : JournalAdmission.Unknown,
                refused ? JournalStateChange.Unchanged : JournalStateChange.MayHaveChanged,
                error.GetType().FullName, detail[..Math.Min(detail.Length, 8192)], detail.Length > 8192);
            _stopped = !refused; // an ambiguous outcome is never retried through the journal
            throw; // preserve the original exception and stack
        }
        _successful.Add(entry);
        _attempt = null;
    }

    internal JournalSnapshot Snapshot() => new("pocketengine.session-journal", 1, true, "none",
        typeof(RulesEngine).Assembly.GetName().Version?.ToString() ?? "unknown", _origin, _successful.ToArray(), _attempt);
}
