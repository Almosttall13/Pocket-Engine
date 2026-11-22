using PocketEngine.Actions;

namespace PocketEngine.App;

/// <summary>A running match. Seat-scoped reads expose a token; submission validates its session, decision and viewer before admission.</summary>
public interface IMatchSession : IAsyncDisposable
{
    SessionId SessionId { get; }
    bool IsAiThinking => false;
    Task<SessionProgress> AdvanceAsync();
    Task<SeatUpdate> ReadSeatAsync(string playerId, int eventSequence = 0);
    Task<DecisionRefusal?> SubmitDecisionAsync(DecisionToken token, PlayerAction action);
    Task<LocalMatchFile> CaptureAsync();
}
