using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The New match sheet: your deck and the AI's deck, each shown as it is chosen now, how well the AI plays, then Start. A tap on one opens the decks (<see cref="DeckScreen"/>), where another is
/// chosen; the AI's starts as Random. The picks and the Developer section's ruleset are remembered between launches (<see cref="NewMatchPreferences"/>).
/// The same sheet serves every host: anchored to the bottom, as wide as the board up to 440 (more on a large table), scrolling when it is taller than the window.
/// </summary>
internal sealed class NewMatchSheet(TableContext table, OverlayHost overlay)
{
    private NewMatchPicks? _picks;
    /// <summary>The ruleset new matches use: the Developer section's pick when the content still carries it, else the default.</summary>
    public string Ruleset(ClientSession session) =>
        Picks().RulesetId is { } id && session.RulesetIds.Contains(id) ? id : session.DefaultRulesetId;

    internal NewMatchPicks Picks() => _picks ??= NewMatchPreferences.Load();
    internal void Pick(NewMatchPicks picks) { _picks = picks; NewMatchPreferences.Save(picks); }

    /// <summary>The picks as the sheet shows them: a remembered deck only while it can still be played, else the first playable one.</summary>
    internal (string? Player, string? Opponent) EffectivePicks(ClientSession session, string ruleset)
    {
        var picks = Picks();
        var playable = session.Decks.Where(d => d.IsPlayableUnder(ruleset)).ToArray();
        string? player = playable.Any(d => d.Id == picks.PlayerDeck) ? picks.PlayerDeck : playable.FirstOrDefault()?.Id;
        string? opponent = picks.OpponentRandom ? null : playable.Any(d => d.Id == picks.OpponentDeck) ? picks.OpponentDeck : null;
        return (player, opponent);
    }

    /// <summary>The sheet's two decks; <paramref name="start"/> is its Start button, drawn under them (see <see cref="OverlayHost.Open"/>).</summary>
    public StackPanel Content(out Button? start)
    {
        var panel = new StackPanel { Spacing = 8, Margin = new Thickness(14, 4, 14, 8), Name = "new_match" };
        start = null;
        if (table.Session is not { } session) return panel;
        double textScale = table.TextScale;
        string ruleset = Ruleset(session);
        var (player, opponent) = EffectivePicks(session, ruleset);
        panel.Children.Add(SceneText.Name(table.T("new-match"), 18 * textScale));

        void Choice(string name, string heading, string? deckId, string none, DeckSide side, Func<NewMatchPicks, string?, NewMatchPicks> pick) =>
            AddDeck(panel, session, name, heading, deckId, none, side, pick, DrawerKind.NewMatch);
        var nearby = Row("newmatch_nearby", table.T("nearby"), null);
        // One opponent at a time.
        nearby.IsEnabled = !session.Busy && !(table.Lan is { Playing: true } && session.Controller.HasActiveMatch);
        nearby.Click += (_, _) => overlay.Nearby.Enter();
        panel.Children.Add(nearby);
        Choice("newmatch_player", "your-deck", player, "deck-choose", DeckSide.Player, (picks, id) => picks with { PlayerDeck = id });
        Choice("newmatch_opponent", "opponent-deck", opponent, "random-deck", DeckSide.Opponent,
            (picks, id) => id == null ? picks with { OpponentRandom = true } : picks with { OpponentDeck = id, OpponentRandom = false });
        if (session.Levels.Length > 1) AddLevels(panel, session);

        var startButton = ClientTheme.Primary(new Button { Name = "newmatch_start", Content = SceneText.Name(table.T("start"), 16 * textScale),
            MinHeight = 52, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(14, 6, 14, 8) });
        bool anyOpponent = session.Decks.Any(d => d.IsPlayableUnder(ruleset));
        startButton.IsEnabled = player != null && anyOpponent && !session.Busy;
        var startToken = table.Token;
        startButton.Click += (_, _) =>
        {
            if (!startToken.IsLive || table.Session is not { Busy: false } live) return;
            string rules = Ruleset(live);
            var (you, them) = EffectivePicks(live, rules);
            if (you == null) return;
            var choices = live.Decks.Where(d => d.IsPlayableUnder(rules)).ToArray();
            if (choices.Length == 0) return;
            string opponentDeck = them ?? choices[Random.Shared.Next(choices.Length)].Id;
            string level = Level(live);
            NewMatchPreferences.Save(Picks() with { PlayerDeck = you });
            overlay.Close();
            table.Run(IntentKind.StartMatch, () => live.StartNewMatchAsync(you, opponentDeck, rules, level));
        };
        start = startButton;
        return panel;
    }

    /// <summary>A deck as it is chosen now, under its heading. A tap opens the decks, and what is chosen there comes back to <paramref name="from"/>.</summary>
    internal void AddDeck(StackPanel panel, ClientSession session, string name, string heading, string? deckId, string none, DeckSide side, Func<NewMatchPicks, string?, NewMatchPicks> pick, DrawerKind from)
    {
        var label = SceneText.Prose(table.T(heading), 13 * table.TextScale); label.Margin = new Thickness(0, 6, 0, 0);
        panel.Children.Add(label);
        var deck = session.Decks.FirstOrDefault(d => d.Id == deckId);
        string shown = deck?.DisplayName ?? table.T(none);
        var button = Row(name, shown, deck == null ? null : DeckWords.Icons(deck.EnergyTypes, 20 * table.TextScale));
        global::Avalonia.Automation.AutomationProperties.SetName(button, table.T(heading) + ": " + shown);
        button.Click += (_, _) => overlay.OpenDecks(new(side, deckId, chosen => { Pick(pick(Picks(), chosen)); overlay.Open(from); }, from));
        panel.Children.Add(button);
    }

    /// <summary>A button as wide as the sheet with an arrow, which says that it leads on.</summary>
    /// <param name="wraps">What is shown takes another line instead of ending in dots.</param>
    internal Button Row(string name, string shown, Control? icons, bool wraps = false)
    {
        double textScale = table.TextScale;
        var text = SceneText.Name(shown, 15 * textScale); text.VerticalAlignment = VerticalAlignment.Center;
        if (wraps) { text.TextWrapping = global::Avalonia.Media.TextWrapping.Wrap; text.TextTrimming = global::Avalonia.Media.TextTrimming.None; }
        var content = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8, Children = { text } };
        if (icons != null) { Grid.SetColumn(icons, 1); content.Children.Add(icons); }
        var arrow = SceneText.Prose("›", 20 * textScale); arrow.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(arrow, 2); content.Children.Add(arrow);
        return new Button { Name = name, Content = content, MinHeight = 52, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(14, 6), CornerRadius = new CornerRadius(14) };
    }

    /// <summary>The level the sheet shows: the remembered one while the content still has it, else the default.</summary>
    private string Level(ClientSession session) => Picks().Level is { } id && session.Levels.Contains(id) ? id : session.DefaultLevel;

    /// <summary>A level's name in the language on screen; null for one that has none (from a history kept by another version).</summary>
    public static string? LevelName(TableContext table, string id) => id is "easy" or "normal" or "hard" or "expert" ? table.T("level-" + id) : null;

    /// <summary>The levels side by side (in two rows in large text), the chosen one filled.</summary>
    private void AddLevels(StackPanel panel, ClientSession session)
    {
        double textScale = table.TextScale;
        var label = SceneText.Prose(table.T("opponent-level"), 13 * textScale); label.Margin = new Thickness(0, 6, 0, 0);
        panel.Children.Add(label);
        // Four names in large text do not fit side by side on a narrow phone: two rows of two.
        bool twoRows = session.Levels.Length > 3 && textScale > 1.2;
        var row = new UniformGrid { Name = "newmatch_levels", Rows = twoRows ? 2 : 1, ColumnSpacing = 8, RowSpacing = 8 };
        string current = Level(session);
        foreach (string id in session.Levels)
        {
            string name = LevelName(table, id) ?? id;
            var button = new Button { Name = "newmatch_level_" + id, Content = SceneText.Name(name, 14 * textScale), MinHeight = 48, Padding = new Thickness(2, 6),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, CornerRadius = new CornerRadius(14) };
            bool selected = id == current;
            if (selected) ClientTheme.Primary(button);
            global::Avalonia.Automation.AutomationProperties.SetName(button, table.T("opponent-level") + ": " + name + (selected ? ", " + table.T("level-chosen") : ""));
            var token = table.Token;
            button.Click += (_, _) =>
            {
                if (!token.IsLive || selected) return;
                _picks = Picks() with { Level = id };
                NewMatchPreferences.Save(_picks);
                overlay.Open(DrawerKind.NewMatch);
            };
            row.Children.Add(button);
        }
        panel.Children.Add(row);
    }

    /// <summary>The Developer section's ruleset for new matches: one button per ruleset the content carries, the chosen one filled.</summary>
    public void AddRulesets(StackPanel panel)
    {
        if (table.Session is not { } session) return;
        double textScale = table.TextScale;
        panel.Children.Add(SceneText.Prose(table.T("ruleset-new-match"), 13 * textScale));
        string current = Ruleset(session);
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
