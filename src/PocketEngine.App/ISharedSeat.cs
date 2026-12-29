namespace PocketEngine.App;

/// <summary>
/// One player's side of a match whose other player sits at another table (Milestone 11, LAN play). It speaks for <see cref="PlayerId"/> only.
/// <para>Unlike a session that holds the whole match, <see cref="IMatchSession.AdvanceResultAsync"/> never moves the game: it steps to the next update this
/// table has not seen, one for each move of either player, and <see cref="IMatchSession.ReadResultAsync(string, int)"/> reads that update. The progress names
/// this player when the update asks them for a decision, nobody when it only shows a move, and the other player when there is nothing left to show
/// and the match waits for them.</para>
/// </summary>
public interface ISharedSeat : IMatchSession
{
    string PlayerId { get; }
    string RulesetId { get; }
    /// <summary>Whether there is an update, or the end of the match's life, that no advance has returned yet.</summary>
    bool HasNews { get; }
    /// <summary>Raised on any thread after the other player's move, or a failure, reached this seat. Not raised for this seat's own moves.</summary>
    event Action? Arrived;
}
