using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// What the table says when the match on screen cannot go on (Milestone 6 G5), where the result would be: a stopped match offers a new one, and a
/// paused one, where nothing was lost, offers to try again first. The board under it stays as it was before the step that failed, and takes no input.
/// </summary>
internal static class StoppedNotice
{
    public static Control Create(TableContext table, ClientSession session)
    {
        bool paused = session.Trouble == MatchTrouble.Paused;
        // The other player's device cannot be reached any more: nothing went wrong with the match.
        bool lost = !paused && session.Controller.LastOutcome?.Code == LanPlay.LostCode;
        string text = lost ? table.T("nearby-lost").Replace("{0}", session.Controller.Presentation?.Opponent.PlayerId ?? table.T("opponent"), StringComparison.Ordinal)
            : table.T(paused ? "match-paused" : "match-stopped");
        var next = new List<(string, string, bool, Action)>();
        if (paused) next.Add(("stopped_try_again", "try-again", true, () => table.Run(IntentKind.Lifecycle, session.TryAgainAsync)));
        next.Add(("stopped_new_match", "new-match", !paused, () => table.Overlay.Open(DrawerKind.NewMatch)));
        return Notice(table, "stopped_notice", text, next);
    }

    /// <summary>
    /// What the table says while the connection to a player nearby is lost (Milestone 11 N4). The match waits, and nothing has to be done: once the wait is long, it offers to
    /// end the match.
    /// </summary>
    public static Control Away(TableContext table, string other, bool mayEnd)
    {
        string text = table.T(mayEnd ? "nearby-away-long" : "nearby-away").Replace("{0}", other, StringComparison.Ordinal);
        return Notice(table, "away_notice", text, mayEnd ? [("away_end", "nearby-end", false, () => { if (table.Lan is { } play) table.Run(IntentKind.Lifecycle, play.EndAsync); })] : []);
    }

    private static StackPanel Notice(TableContext table, string name, string text, List<(string Name, string Text, bool Primary, Action Press)> ways)
    {
        var banner = ChoiceSurfaces.Banner(text, table.TextScale);
        banner.CornerRadius = new(26); banner.MaxWidth = 560;
        AutomationProperties.SetLiveSetting(banner, AutomationLiveSetting.Assertive);
        var next = new WrapPanel { Name = name.Replace("notice", "actions", StringComparison.Ordinal), HorizontalAlignment = HorizontalAlignment.Center, ItemSpacing = 10, LineSpacing = 10 };
        var token = table.Token;
        foreach (var way in ways)
        {
            var button = ChoiceSurfaces.Pill(way.Name, table.T(way.Text), table.TextScale, double.NaN); // as wide as its text, which Large text needs
            button.MinWidth = 160;
            if (way.Primary) { ClientTheme.Primary(button); button.Classes.Remove("pill"); } // the pill style's own colours would hide the primary ones
            button.Click += (_, _) => { if (token.IsLive) way.Press(); };
            next.Children.Add(button);
        }
        return new StackPanel { Name = name, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, MaxWidth = 560,
            Children = { banner, next } };
    }
}
