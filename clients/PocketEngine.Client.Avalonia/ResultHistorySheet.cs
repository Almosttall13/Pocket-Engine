using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The match history (Milestone 6 G4), opened from the menu: the results kept on this device (<see cref="ResultHistory"/>), the newest first, and Clear history,
/// which asks first.
/// </summary>
internal sealed class ResultHistorySheet(TableContext table, OverlayHost overlay)
{
    /// <summary>The list; <paramref name="clear"/> is Clear history, drawn under it, or null when there is nothing to clear.</summary>
    public StackPanel Content(out Button? clear)
    {
        double scale = table.TextScale;
        var panel = new StackPanel { Spacing = 10, Margin = new Thickness(14), Name = "match_history" };
        panel.Children.Add(SceneText.Name(table.T("match-history"), 16 * scale));
        clear = null;
        var results = table.Session?.History.Load() ?? [];
        if (results.IsEmpty) { panel.Children.Add(Wrapped(SceneText.Prose(table.T("match-history-empty"), 14 * scale))); return panel; }
        foreach (var result in results) panel.Children.Add(Row(result, scale));
        clear = ClientTheme.Danger(new Button { Name = "match_history_clear", Content = SceneText.Name(table.T("match-history-clear"), 15 * scale), MinHeight = 48,
            HorizontalAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(24), Margin = new Thickness(14, 6, 14, 8) });
        clear.Click += (_, _) => overlay.Open(DrawerKind.ClearResults);
        return panel;
    }

    /// <summary>Clear history's confirmation, in the menu sheet like Concede's: the results are gone for good. Cancel returns to the list.</summary>
    public StackPanel Confirm()
    {
        double scale = table.TextScale;
        var panel = new StackPanel { Spacing = 12, Margin = new Thickness(14) };
        panel.Children.Add(Wrapped(SceneText.Prose(table.T("match-history-clear-confirm"), 15 * scale)));
        var confirm = ClientTheme.Danger(new Button { Name = "match_history_clear_confirm", Content = SceneText.Name(table.T("match-history-clear"), 15 * scale), MinHeight = 48,
            HorizontalAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(24) });
        confirm.Click += (_, _) => { table.Session?.History.Clear(); overlay.Open(DrawerKind.Results); };
        var cancel = new Button { Name = "match_history_clear_cancel", Content = SceneText.Prose(table.T("cancel"), 15 * scale), MinHeight = 48,
            HorizontalAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(24) };
        cancel.Click += (_, _) => overlay.Open(DrawerKind.Results);
        panel.Children.Add(confirm); panel.Children.Add(cancel);
        return panel;
    }

    /// <summary>One match: who won and why, the decks, the points and turns, and when it ended. Yours is always first.</summary>
    private Border Row(PastResult result, double scale)
    {
        var (outcome, reason, turns, you, opponent) = result.Summary;
        string title = table.T(ResultSheet.OutcomeKey(outcome));
        if (reason is { } why) title += " · " + table.T(ResultSheet.ReasonKey(why));
        string Said(string key, params object[] values) => string.Format(CultureInfo.InvariantCulture, table.T(key), values);
        var lines = new StackPanel { Spacing = 3, Children = { Wrapped(SceneText.Name(title, 14 * scale)) } };
        if (you.Deck != null && opponent.Deck != null) lines.Children.Add(Wrapped(SceneText.Prose(Said("match-history-decks", you.Deck, opponent.Deck), 13 * scale)));
        lines.Children.Add(Wrapped(SceneText.Prose(Said("match-history-points", you.Points, opponent.Points) + " · " + Said("result-turns", turns)
            + (result.Summary.Level is { } level && NewMatchSheet.LevelName(table, level) is { } played ? " · " + played : ""), 13 * scale)));
        lines.Children.Add(Wrapped(SceneText.Prose(result.Ended.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.GetCultureInfo(SceneText.Locale(table.Spanish))), 12 * scale)));
        return new Border { Name = "match_history_row", BorderBrush = ClientTheme.Brush("surfaceLine"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 8), Child = lines };
    }

    private static TextBlock Wrapped(TextBlock text) { text.TextWrapping = TextWrapping.Wrap; text.TextTrimming = TextTrimming.None; return text; }
}
