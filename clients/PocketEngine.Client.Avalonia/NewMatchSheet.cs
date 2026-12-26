using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.App;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The New match sheet: your deck and the AI's deck, each picked from the decks the content carries, then Start. Every deck is listed with its
/// name and Energy types; one that cannot be played under the chosen ruleset is shown greyed with the engine's reason. The AI's list starts
/// with Random, the default. The picks and the Developer section's ruleset are remembered between launches (<see cref="NewMatchPreferences"/>).
/// The same sheet serves every host: anchored to the bottom, as wide as the board up to 440 (more on a large table), scrolling when the list is taller than the window.
/// </summary>
internal sealed class NewMatchSheet(TableContext table, OverlayHost overlay)
{
    private NewMatchPicks? _picks;
    /// <summary>The ruleset new matches use: the Developer section's pick when the content still carries it, else the default.</summary>
    private string NewMatchRuleset(ClientSession session) =>
        Picks().RulesetId is { } id && session.RulesetIds.Contains(id) ? id : session.DefaultRulesetId;

    private NewMatchPicks Picks() => _picks ??= NewMatchPreferences.Load();

    /// <summary>The picks as the sheet shows them: a remembered deck only while it can still be played, else the first playable one.</summary>
    private (string? Player, string? Opponent) EffectivePicks(ClientSession session, string ruleset)
    {
        var picks = Picks();
        var playable = session.Decks.Where(d => d.IsPlayableUnder(ruleset)).ToArray();
        string? player = playable.Any(d => d.Id == picks.PlayerDeck) ? picks.PlayerDeck : playable.FirstOrDefault()?.Id;
        string? opponent = picks.OpponentRandom ? null : playable.Any(d => d.Id == picks.OpponentDeck) ? picks.OpponentDeck : null;
        return (player, opponent);
    }

    /// <summary>The sheet's list; <paramref name="start"/> is its Start button, drawn under the scrolling list (see <see cref="OverlayHost.Open"/>).</summary>
    public StackPanel Content(out Button? start)
    {
        var panel = new StackPanel { Spacing = 8, Margin = new Thickness(14, 4, 14, 8), Name = "new_match" };
        start = null;
        if (table.Session is not { } session) return panel;
        double textScale = table.TextScale;
        string ruleset = NewMatchRuleset(session);
        var (player, opponent) = EffectivePicks(session, ruleset);
        panel.Children.Add(SceneText.Name(table.T("new-match"), 18 * textScale));

        void Heading(string key)
        {
            var heading = SceneText.Prose(table.T(key), 13 * textScale); heading.Margin = new Thickness(0, 6, 0, 0);
            panel.Children.Add(heading);
        }
        Button Row(string name, string label, IEnumerable<EnergyType> energy, bool selected, DeckOption? deck, Action pick)
        {
            var content = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(SceneText.Name(label, 14 * textScale));
            bool playable = deck == null || deck.IsPlayableUnder(ruleset);
            if (!playable) text.Children.Add(Reason(deck!, 11 * textScale));
            content.Children.Add(text);
            var icons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            foreach (var type in energy) icons.Children.Add(SemanticIcons.Energy(type, 20 * textScale));
            Grid.SetColumn(icons, 1); content.Children.Add(icons);
            var button = new Button { Name = name, Content = content, MinHeight = 48, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(14, 6), CornerRadius = new CornerRadius(14), IsEnabled = playable };
            global::Avalonia.Automation.AutomationProperties.SetName(button, label);
            if (!playable && deck != null)
            {
                ToolTip.SetTip(button, string.Join("\n", deck.Problems.GetValueOrDefault(ruleset, []).Select(p => p.Message)));
                ToolTip.SetShowOnDisabled(button, true);
            }
            if (selected) ClientTheme.Primary(button);
            var token = table.Token;
            button.Click += (_, _) => { if (token.IsLive && !selected) { pick(); ReopenNewMatch(); } };
            panel.Children.Add(button);
            return button;
        }
        // A saved deck can break without the player touching it, so it says what happened.
        TextBlock Reason(DeckOption deck, double size)
        {
            var problem = deck.Problems.GetValueOrDefault(ruleset, []).FirstOrDefault();
            string why = !deck.IsSaved ? table.T("deck-unplayable") : problem?.Code switch
            {
                "DECK_UNREADABLE" => table.T("deck-damaged"),
                "DECK_UNRESOLVED" when problem.Cards.Length > 0 => string.Format(System.Globalization.CultureInfo.InvariantCulture, table.T("deck-missing-cards"), problem.Cards),
                _ => table.T("deck-unplayable"),
            };
            var reason = SceneText.Prose(why, size);
            reason.Name = "deck_reason";
            return reason;
        }
        static IEnumerable<EnergyType> Types(DeckOption deck) =>
            deck.EnergyTypes.Select(t => Enum.TryParse<EnergyType>(t, ignoreCase: true, out var type) ? (EnergyType?)type : null).OfType<EnergyType>();

        Heading("your-deck");
        foreach (var deck in session.Decks)
            Row("newmatch_player_" + deck.Id, deck.DisplayName, Types(deck), deck.Id == player, deck,
                () => _picks = Picks() with { PlayerDeck = deck.Id });
        Heading("opponent-deck");
        Row("newmatch_opponent_random", table.T("random-deck"), [], opponent == null, null,
            () => _picks = Picks() with { OpponentRandom = true });
        foreach (var deck in session.Decks)
            Row("newmatch_opponent_" + deck.Id, deck.DisplayName, Types(deck), deck.Id == opponent, deck,
                () => _picks = Picks() with { OpponentDeck = deck.Id, OpponentRandom = false });

        var startButton = ClientTheme.Primary(new Button { Name = "newmatch_start", Content = SceneText.Name(table.T("start"), 16 * textScale),
            MinHeight = 52, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(14, 6, 14, 8) });
        bool anyOpponent = session.Decks.Any(d => d.IsPlayableUnder(ruleset));
        startButton.IsEnabled = player != null && anyOpponent && !session.Busy;
        var startToken = table.Token;
        startButton.Click += (_, _) =>
        {
            if (!startToken.IsLive || table.Session is not { Busy: false } live) return;
            string rules = NewMatchRuleset(live);
            var (you, them) = EffectivePicks(live, rules);
            if (you == null) return;
            var choices = live.Decks.Where(d => d.IsPlayableUnder(rules)).ToArray();
            if (choices.Length == 0) return;
            string opponentDeck = them ?? choices[Random.Shared.Next(choices.Length)].Id;
            NewMatchPreferences.Save(Picks() with { PlayerDeck = you });
            overlay.Close();
            table.Run(IntentKind.StartMatch, () => live.StartNewMatchAsync(you, opponentDeck, rules));
        };
        start = startButton;
        return panel;
    }

    /// <summary>Redraws the sheet after a pick, keeping the list where it was scrolled to, and remembers the picks.</summary>
    private void ReopenNewMatch()
    {
        if (_picks is { } picks) NewMatchPreferences.Save(picks);
        var offset = overlay.DrawerScroll?.Offset;
        overlay.Open(DrawerKind.NewMatch);
        if (offset is not { } kept) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (overlay.DrawerScroll is { } scroll) scroll.Offset = kept;
        }, DispatcherPriority.Loaded);
    }

    /// <summary>The Developer section's ruleset for new matches: one button per ruleset the content carries, the chosen one filled.</summary>
    public void AddRulesets(StackPanel panel)
    {
        if (table.Session is not { } session) return;
        double textScale = table.TextScale;
        panel.Children.Add(SceneText.Prose(table.T("ruleset-new-match"), 13 * textScale));
        string current = NewMatchRuleset(session);
        foreach (string id in session.RulesetIds)
        {
            var button = new Button { Name = "newmatch_ruleset_" + id, Content = SceneText.Prose(id, 14 * textScale), MinHeight = 48, HorizontalAlignment = HorizontalAlignment.Stretch };
            bool selected = id == current;
            if (selected) ClientTheme.Primary(button);
            var token = table.Token;
            button.Click += (_, _) =>
            {
                if (!token.IsLive || selected) return;
                _picks = Picks() with { RulesetId = id };
                NewMatchPreferences.Save(_picks);
                overlay.Open(DrawerKind.Settings);
            };
            panel.Children.Add(button);
        }
    }
}
