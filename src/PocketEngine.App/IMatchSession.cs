using PocketEngine.Actions;

namespace PocketEngine.App;

/// <summary>A running match. The host scopes updates to the supplied seat and checks the request before admitting an action.</summary>
public interface IMatchSession : IAsyncDisposable
{
    bool IsAiThinking => false;
    Task<SessionProgress> AdvanceAsync();
    Task<SeatUpdate> ReadSeatAsync(string playerId, int eventSequence = 0);
    Task<DecisionRefusal?> SubmitDecisionAsync(string playerId, long requestId, PlayerAction action);
    Task<LocalMatchFile> CaptureAsync();
}
