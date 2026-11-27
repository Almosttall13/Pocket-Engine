namespace PocketEngine.Presentation;

public enum CancellationReason { None, ApplicationShutdown, MatchReplacement, AgentTimeBudget, ReadCancellation, AgentCancelled }
public enum OutcomeKind { Progressed, WaitingForDecision, Completed, StaleToken, Refused, Cancelled, TimedOut, Faulted, Closed, InfrastructureFailure }
public enum FailureDomain { None, Agent, Engine, Projection, Persistence, Infrastructure, Request }
public enum StateChange { Unchanged, Changed, MayHaveChanged }
public enum TokenValidity { Valid, Consumed, Invalid, NotApplicable, Unknown }
public enum SessionState { Running, WaitingForDecision, Completed, Faulted, Closing, Disposed }

/// <summary>Safe semantic result metadata. Exception details belong only in diagnostic logging.</summary>
public sealed record OperationOutcome(OutcomeKind Kind, string Code, FailureDomain Domain, StateChange StateChange,
    TokenValidity TokenValidity, bool RetrySafe, MessageRef? Message = null, string? CorrelationId = null, CancellationReason Cancellation = CancellationReason.None)
{
    public ResponseValidation? Validation { get; init; }
    public bool Succeeded => Kind is OutcomeKind.Progressed or OutcomeKind.WaitingForDecision or OutcomeKind.Completed;
}
