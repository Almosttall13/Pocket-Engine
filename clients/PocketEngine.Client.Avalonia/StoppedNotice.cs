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
        var banner = ChoiceSurfaces.Banner(text, table.TextScale);
        banner.CornerRadius = new(26); banner.MaxWidth = 560;
        AutomationProperties.SetLiveSetting(banner, AutomationLiveSetting.Assertive);
        var next = new WrapPanel { Name = "stopped_actions", HorizontalAlignment = HorizontalAlignment.Center, ItemSpacing = 10, LineSpacing = 10 };
        var token = table.Token;
        void Add(string name, string text, bool primary, Action press)
        {
            var button = ChoiceSurfaces.Pill(name, table.T(text), table.TextScale, double.NaN); // as wide as its text, which Large text needs
            button.MinWidth = 160;
            if (primary) { ClientTheme.Primary(button); button.Classes.Remove("pill"); } // the pill style's own colours would hide the primary ones
            button.Click += (_, _) => { if (token.IsLive) press(); };
            next.Children.Add(button);
        }
        if (paused) Add("stopped_try_again", "try-again", true, () => table.Run(IntentKind.Lifecycle, session.TryAgainAsync));
        Add("stopped_new_match", "new-match", !paused, () => table.Overlay.Open(DrawerKind.NewMatch));
        return new StackPanel { Name = "stopped_notice", Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, MaxWidth = 560,
            Children = { banner, next } };
    }
}
