using PocketEngine.Presentation;

namespace PocketEngine.Client.Core;

/// <summary>
/// Which of a match's reveals the player has closed (Milestone 6 G2). A reveal stays with the match, so the table shows each until it is closed, one at a time
/// and oldest first, however many publications come in between. What a match already had when it was first seen (a prepared or resumed one) is not shown again.
/// The session keeps it, so a table that is made again (Android) goes on where it was.
/// </summary>
public sealed class RevealLedger
{
    private SessionId? _match;
    private int _closed = -1;

    /// <summary>Another match starts with nothing left to show.</summary>
    public void Follow(BattlefieldPresentation model)
    {
        if (_match == model.SessionId) return;
        _match = model.SessionId;
        _closed = model.Events.Reveals.LastOrDefault()?.EventSequence ?? -1;
    }

    /// <summary>The oldest reveal that is still to be closed, or null.</summary>
    public RevealPresentation? Next(BattlefieldPresentation model)
    {
        Follow(model);
        return model.Events.Reveals.FirstOrDefault(reveal => reveal.EventSequence > _closed);
    }

    /// <summary>The player closed this reveal.</summary>
    public void Close(RevealPresentation reveal) => _closed = Math.Max(_closed, reveal.EventSequence);
}
