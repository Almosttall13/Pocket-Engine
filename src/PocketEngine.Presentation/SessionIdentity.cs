namespace PocketEngine.Presentation;

/// <summary>Opaque process-local match identity. Zero is unassigned; never persisted as gameplay identity.</summary>
public readonly record struct SessionId(long Value);

/// <summary>Identifies one actionable decision for one viewer in one session. Compare by value.</summary>
public readonly record struct DecisionToken(SessionId SessionId, long DecisionId, string ViewerId);
