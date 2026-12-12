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
/// The same sheet serves every host: anchored to the bottom, as wide as the board up to 440, scrolling when the list is taller than the window.
/// </summary>
public sealed partial class BattlefieldView
{
    private const int DrawerNewMatch = 6;
    private NewMatchPicks? _picks;
    /// <summary>The sheet's Start button, drawn under the scrolling list (see <see cref="OpenDrawer"/>).</summary>
    private Button? _newMatchStart;

    /// <summary>Opens the New match sheet (the menu's New match item does the same).</summary>
    public void OpenNewMatch() => OpenDrawer(DrawerNewMatch);
    /// <summary>Whether the New match sheet is open.</summary>
    public bool NewMatchShown => _drawerMode == DrawerNewMatch && _overlay?.IsVisible == true;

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

    private StackPanel NewMatchContent()
    {
        var panel = new StackPanel { Spacing = 8, Margin = new Thickness(14, 4, 14, 8), Name = "new_match" };
        _newMatchStart = null;
        if (_session is not { } session) return panel;
        string ruleset = NewMatchRuleset(session);
        var (player, opponent) = EffectivePicks(session, ruleset);
        panel.Children.Add(SceneText.Name(SceneText.T(_spanish, "new-match"), 18 * _textScale));

        void Heading(string key)
        {
            var heading = SceneText.Prose(SceneText.T(_spanish, key), 13 * _textScale); heading.Margin = new Thickness(0, 6, 0, 0);
            panel.Children.Add(heading);
        }
        Button Row(string name, string label, IEnumerable<EnergyType> energy, bool selected, DeckOption? deck, Action pick)
        {
            var content = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(SceneText.Name(label, 14 * _textScale));
            bool playable = deck == null || deck.IsPlayableUnder(ruleset);
            if (!playable) text.Children.Add(SceneText.Prose(SceneText.T(_spanish, "deck-unplayable"), 11 * _textScale));
            content.Children.Add(text);
            var icons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            foreach (var type in energy) icons.Children.Add(SemanticIcons.Energy(type, 20 * _textScale));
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
            long generation = _generation;
            button.Click += (_, _) => { if (generation == _generation && !selected) { pick(); ReopenNewMatch(); } };
            panel.Children.Add(button);
            return button;
        }
        static IEnumerable<EnergyType> Types(DeckOption deck) =>
            deck.EnergyTypes.Select(t => Enum.TryParse<EnergyType>(t, ignoreCase: true, out var type) ? (EnergyType?)type : null).OfType<EnergyType>();

        Heading("your-deck");
        foreach (var deck in session.Decks)
            Row("newmatch_player_" + deck.Id, deck.DisplayName, Types(deck), deck.Id == player, deck,
                () => _picks = Picks() with { PlayerDeck = deck.Id });
        Heading("opponent-deck");
        Row("newmatch_opponent_random", SceneText.T(_spanish, "random-deck"), [], opponent == null, null,
            () => _picks = Picks() with { OpponentRandom = true });
        foreach (var deck in session.Decks)
            Row("newmatch_opponent_" + deck.Id, deck.DisplayName, Types(deck), deck.Id == opponent, deck,
                () => _picks = Picks() with { OpponentDeck = deck.Id, OpponentRandom = false });

        var start = ClientTheme.Primary(new Button { Name = "newmatch_start", Content = SceneText.Name(SceneText.T(_spanish, "start"), 16 * _textScale),
            MinHeight = 52, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(14, 6, 14, 8) });
        bool anyOpponent = session.Decks.Any(d => d.IsPlayableUnder(ruleset));
        start.IsEnabled = player != null && anyOpponent && !session.Busy;
        long startGeneration = _generation;
        start.Click += (_, _) =>
        {
            if (startGeneration != _generation || _session is not { Busy: false } live) return;
            string rules = NewMatchRuleset(live);
            var (you, them) = EffectivePicks(live, rules);
            if (you == null) return;
            var choices = live.Decks.Where(d => d.IsPlayableUnder(rules)).ToArray();
            if (choices.Length == 0) return;
            string opponentDeck = them ?? choices[Random.Shared.Next(choices.Length)].Id;
            NewMatchPreferences.Save(Picks() with { PlayerDeck = you });
            CloseOverlay();
            RunFlow(() => live.StartNewMatchAsync(you, opponentDeck, rules));
        };
        _newMatchStart = start;
        return panel;
    }

    /// <summary>Redraws the sheet after a pick, keeping the list where it was scrolled to, and remembers the picks.</summary>
    private void ReopenNewMatch()
    {
        if (_picks is { } picks) NewMatchPreferences.Save(picks);
        ClientPerf.Walk("drawer-scroll");
        var offset = _overlay?.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(s => s.Name == "drawer_scroll")?.Offset;
        OpenDrawer(DrawerNewMatch);
        if (offset is not { } kept) return;
        Dispatcher.UIThread.Post(() =>
        {
            ClientPerf.Walk("drawer-scroll");
            if (_overlay?.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(s => s.Name == "drawer_scroll") is { } scroll) scroll.Offset = kept;
        }, DispatcherPriority.Loaded);
    }

    /// <summary>The Developer section's ruleset for new matches: one button per ruleset the content carries, the chosen one filled.</summary>
    private void AddNewMatchRulesets(StackPanel panel)
    {
        if (_session is not { } session) return;
        panel.Children.Add(SceneText.Prose(SceneText.T(_spanish, "ruleset-new-match"), 13 * _textScale));
        string current = NewMatchRuleset(session);
        foreach (string id in session.RulesetIds)
        {
            var button = new Button { Name = "newmatch_ruleset_" + id, Content = SceneText.Prose(id, 14 * _textScale), MinHeight = 44, HorizontalAlignment = HorizontalAlignment.Stretch };
            bool selected = id == current;
            if (selected) ClientTheme.Primary(button);
            long generation = _generation;
            button.Click += (_, _) =>
            {
                if (generation != _generation || selected) return;
                _picks = Picks() with { RulesetId = id };
                NewMatchPreferences.Save(_picks);
                OpenDrawer(DrawerSettings);
            };
            panel.Children.Add(button);
        }
    }
}
