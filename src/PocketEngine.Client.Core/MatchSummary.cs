using PocketEngine.Presentation;

namespace PocketEngine.Client.Core;

public enum MatchOutcome { Win, Loss, Draw }

/// <summary>One player's side of a finished match.</summary>
/// <param name="Deck">The deck's name; null for a prepared match, which names none.</param>
public sealed record MatchSide(string? Deck, int Points, int KnockOuts, int DamageDealt);

/// <summary>A finished match as plain facts, from the viewer's seat (Milestone 6 G3): what the results view shows. It holds no cards and no wording.</summary>
/// <param name="Reason">Why it ended; null when the engine gave no reason.</param>
/// <param name="Turns">Turns played, both players' together; 0 when it ended before the first turn.</param>
public sealed record MatchSummary(MatchOutcome Outcome, WinReason? Reason, int Turns, MatchSide You, MatchSide Opponent)
{
    /// <summary>The id of the level the computer played at; null when it is not known (a prepared match, or one from before there were levels).</summary>
    public string? Level { get; init; }

    /// <summary>The summary of <paramref name="model"/>, or null while its match has no result.</summary>
    public static MatchSummary? Of(BattlefieldPresentation model, string? yourDeck = null, string? opponentDeck = null)
    {
        if (model.Result is not { } result) return null;
        MatchSide Side(PlayerBoardPresentation board, string? deck)
        {
            var tally = model.Events.Tallies.FirstOrDefault(t => t.PlayerId == board.PlayerId);
            return new(deck, board.Points, tally?.KnockOuts ?? 0, tally?.DamageDealt ?? 0);
        }
        return new(result.IsDraw ? MatchOutcome.Draw : result.WinnerId == model.ViewerId ? MatchOutcome.Win : MatchOutcome.Loss, result.Reason, model.Turn.Number,
            Side(model.Player, yourDeck), Side(model.Opponent, opponentDeck));
    }
}
