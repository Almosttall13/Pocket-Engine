using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace PocketEngine.Client.Avalonia;

/// <summary>The overlay's small sheets: the menu, Concede's confirmation and Settings. Each builds its content for <see cref="OverlayHost"/>.</summary>
internal sealed class TableSheets(TableContext table, OverlayHost overlay)
{
    /// <summary>
    /// The menu sheet (board U4): New match, Concede, Decks, Cards, Settings, the Battle Log and the match history. Concede, outlined in red, is live while a match runs (on either
    /// turn) and asks for confirmation first; without a match it is disabled and its tooltip says why.
    /// </summary>
    public StackPanel Menu()
    {
        var panel = new StackPanel { Spacing = 12, Margin = new Thickness(14) };
        var session = table.Session;
        Button Item(string key)
        {
            var button = new Button { Name = "menu_" + key, Content = SceneText.Name(table.T(key), 15 * table.TextScale), MinHeight = 48,
                HorizontalAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(24) };
            panel.Children.Add(button); return button;
        }
        // New match opens the deck picker; it replaces a match in progress only once Start is pressed there.
        var newMatch = Item("new-match"); newMatch.IsEnabled = session is { Busy: false };
        newMatch.Click += (_, _) => { if (table.Session is { Busy: false }) overlay.Open(DrawerKind.NewMatch); };
        var concede = ClientTheme.Danger(Item("concede")); concede.IsEnabled = session?.CanConcede == true;
        if (!concede.IsEnabled) { ToolTip.SetTip(concede, table.T("concede-unavailable")); ToolTip.SetShowOnDisabled(concede, true); }
        concede.Click += (_, _) => { if (table.Session?.CanConcede == true) overlay.Open(DrawerKind.Concede); };
        Item("decks").Click += (_, _) => { if (table.Session != null) overlay.OpenDecks(); };
        Item("cards").Click += (_, _) => overlay.Open(DrawerKind.Library);
        Item("settings").Click += (_, _) => overlay.Open(DrawerKind.Settings);
        Item("battle-log").Click += (_, _) => overlay.Open(DrawerKind.History);
        Item("match-history").Click += (_, _) => overlay.Open(DrawerKind.Results);
        return panel;
    }

    /// <summary>Concede's confirmation, in the menu sheet: it ends the match for good, so it takes a second, explicit press. Cancel returns to the menu.</summary>
    public StackPanel Concede()
    {
        var panel = new StackPanel { Spacing = 12, Margin = new Thickness(14) };
        panel.Children.Add(SceneText.Prose(table.T("concede-confirm"), 15 * table.TextScale));
        var confirm = ClientTheme.Danger(new Button { Name = "concede_confirm", Content = SceneText.Name(table.T("concede-yes"), 15 * table.TextScale),
            MinHeight = 48, HorizontalAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(24), IsEnabled = table.Session?.CanConcede == true });
        var token = table.Token;
        confirm.Click += (_, _) =>
        {
            if (table.Session is not { } session || !token.IsLive || !session.CanConcede) { overlay.Close(); return; }
            overlay.Close(); table.Run(IntentKind.Concede, session.ConcedeAsync);
        };
        var cancel = new Button { Name = "concede_cancel", Content = SceneText.Prose(table.T("cancel"), 15 * table.TextScale), MinHeight = 48,
            HorizontalAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(24) };
        cancel.Click += (_, _) => overlay.Open(DrawerKind.Menu);
        panel.Children.Add(confirm); panel.Children.Add(cancel);
        return panel;
    }

    /// <summary>Settings: language, text size, motion and animation speed, then a Developer section with the ruleset for new matches and the prepared matches.</summary>
    public StackPanel Settings()
    {
        var panel = new StackPanel { Spacing = 10, Margin = new Thickness(14) };
        double scale = table.TextScale;
        panel.Children.Add(SceneText.Name(table.T("settings"), 16 * scale));
        void Choice(string heading, (string Label, bool Selected, Action Apply)[] options)
        {
            panel.Children.Add(SceneText.Prose(table.T(heading), 13 * scale));
            var row = new global::Avalonia.Controls.Primitives.UniformGrid { Rows = 1 };
            foreach (var (label, selected, apply) in options)
            {
                var button = new Button { Content = SceneText.Prose(label, 14 * scale), MinHeight = 48, Margin = new Thickness(2),
                    HorizontalAlignment = HorizontalAlignment.Stretch };
                if (selected) ClientTheme.Primary(button);
                button.Click += (_, _) => { if (!selected) apply(); };
                row.Children.Add(button);
            }
            panel.Children.Add(row);
        }
        // Each language names itself, so it can be found from either one.
        bool spanish = table.Spanish;
        Choice("language", [("English", !spanish, () => table.View.SetLanguage(false)), ("Español", spanish, () => table.View.SetLanguage(true))]);
        Choice("text-size", [(table.T("text-standard"), scale <= 1, () => table.View.SetTextScale(ClientSettings.StandardText)),
            (table.T("text-large"), scale > 1, () => table.View.SetTextScale(ClientSettings.LargeText))]);
        bool reduced = table.ReducedMotion; double pace = table.AnimationPace;
        Choice("motion", [(table.T("motion-full"), !reduced, () => table.View.SetMotion(ClientSettings.FullMotion)),
            (table.T("motion-reduced"), reduced, () => table.View.SetMotion(ClientSettings.ReducedMotion))]);
        Choice("animation-speed", [(table.T("speed-fast"), pace < 1, () => table.View.SetAnimationPace(ClientSettings.FastPace)),
            (table.T("speed-normal"), pace == 1, () => table.View.SetAnimationPace(ClientSettings.NormalPace)),
            (table.T("speed-slow"), pace > 1, () => table.View.SetAnimationPace(ClientSettings.SlowPace))]);
        if (table.Session != null)
        {
            var developer = SceneText.Name(table.T("developer"), 14 * scale); developer.Margin = new Thickness(0, 8, 0, 0);
            panel.Children.Add(developer);
            overlay.NewMatch.AddRulesets(panel);
            AddScenarios(panel);
        }
        return panel;
    }

    /// <summary>Every prepared match the content carries, under the ruleset its recording names. A match without a label string shows its name.</summary>
    private void AddScenarios(StackPanel panel)
    {
        if (table.Session is not { } session) return;
        foreach (string id in session.Scenarios)
        {
            string key = "scenario." + id, label = ClientContent.HasText(SceneText.Locale(table.Spanish), key) ? table.T(key) : id;
            var button = new Button { Content = SceneText.Prose(label, 14 * table.TextScale), MinHeight = 48, IsEnabled = !session.Busy, HorizontalAlignment = HorizontalAlignment.Stretch };
            var token = table.Token;
            button.Click += (_, _) => { if (token.IsLive) { overlay.Submitted(); table.Run(IntentKind.StartMatch, () => session.StartAsync(id)); } };
            panel.Children.Add(button);
        }
    }
}
