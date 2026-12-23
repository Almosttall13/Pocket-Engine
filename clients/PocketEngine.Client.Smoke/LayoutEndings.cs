using PocketEngine.Presentation;

namespace PocketEngine.Client.Smoke;

/// <summary>Every way a match can end (Milestone 6 G3), to draw on one finished match: ResultTests has the engine end one in each of these ways.</summary>
internal static class LayoutEndings
{
    /// <summary>A draw on an empty deck cannot happen: the player who has to draw loses. The turn limit is always a draw, and a concede never is.</summary>
    public static IEnumerable<(WinReason Reason, MatchOutcome Who)> All =>
        from reason in Enum.GetValues<WinReason>()
        from who in Enum.GetValues<MatchOutcome>()
        where reason switch { WinReason.TurnLimit => who == MatchOutcome.Draw, WinReason.Concede or WinReason.DeckEmpty => who != MatchOutcome.Draw, _ => true }
        select (reason, who);

    public static BattlefieldPresentation Of(BattlefieldPresentation finished, WinReason reason, MatchOutcome who)
    {
        string you = finished.Player.PlayerId, them = finished.Opponent.PlayerId;
        return finished with
        {
            Result = new(who switch { MatchOutcome.Win => you, MatchOutcome.Loss => them, _ => null }, reason),
            Player = finished.Player with { Points = 3 }, Opponent = finished.Opponent with { Points = 2 }, Turn = finished.Turn with { Number = 28 },
            Events = finished.Events with { Tallies = [new(you, 2, 1240), new(them, 1, 980)] },
        };
    }
}
