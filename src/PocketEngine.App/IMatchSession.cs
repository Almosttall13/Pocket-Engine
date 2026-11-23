using PocketEngine.Actions;

namespace PocketEngine.App;

/// <summary>A running match. Seat-scoped reads expose a token; submission validates its session, decision and viewer before admission.</summary>
public interface IMatchSession : IAsyncDisposable
{
    SessionId SessionId { get; }
    bool IsAiThinking => false;
    Task<SessionResult<SessionProgress>> AdvanceResultAsync();
    Task<SessionResult<SeatUpdate>> ReadResultAsync(string viewer, int cursor = 0);
    Task<SessionResult<DecisionRefusal?>> SubmitResultAsync(DecisionToken token, PlayerAction action);
    Task<SessionResult<LocalMatchFile>> CaptureResultAsync();
}
