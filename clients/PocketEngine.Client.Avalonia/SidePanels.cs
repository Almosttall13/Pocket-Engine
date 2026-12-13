using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The side panels: the Battle Log on the left and match status on the right. They dock beside the stage on wide windows and open as drawers
/// from the edge tabs (› and ‹) on narrower ones. Docked, they are filled when the window first becomes wide and again for each publication.
/// </summary>
internal sealed class SidePanels(TableContext table)
{
    public const double WideWidth = 900, DockWidth = 220;
    /// <summary>The most lines the Battle Log draws; earlier lines are summarised by one note.</summary>
    public const int MaxLogLines = 400;
    private StackPanel? _leftDock, _rightDock;
    private Control? _leftSurface, _rightSurface;
    private Button? _leftTab, _rightTab;
    private Grid? _columns;
    private bool _populated;

    /// <summary>Whether the panels are docked at the width the table has now.</summary>
    public bool Wide { get; private set; }

    /// <summary>Puts the docks into the table's outer columns (a full build), under the stage.</summary>
    public void BuildDocks(Grid columns)
    {
        _columns = columns; _populated = false;
        _leftDock = new StackPanel(); columns.Children.Add(_leftSurface = DockSurface(_leftDock, 0));
        _rightDock = new StackPanel(); columns.Children.Add(_rightSurface = DockSurface(_rightDock, 2));
    }

    /// <summary>Puts the edge tabs over the stage's edges (a full build).</summary>
    public void BuildTabs(Grid columns)
    {
        _leftTab = EdgeTab(true); _rightTab = EdgeTab(false);
        columns.Children.Add(_leftTab); columns.Children.Add(_rightTab);
    }

    /// <summary>A new publication: docked panels show it.</summary>
    public void Refresh()
    {
        if (!_populated || _leftDock == null || _rightDock == null) return;
        table.ClearAdmissions(this);
        _leftDock.Children.Clear(); _rightDock.Children.Clear();
        _leftDock.Children.Add(Content(true)); _rightDock.Children.Add(Content(false));
    }

    /// <summary>Docks the panels on a wide table, or shows the edge tabs on a narrow one. Returns the width the docks take on each side.</summary>
    public double Dock(double width)
    {
        bool wide = Wide = width >= WideWidth;
        if (_columns == null || _leftDock == null || _rightDock == null) return 0;
        if (wide && !_populated)
        {
            _populated = true;
            _leftDock.Children.Add(Content(true));
            _rightDock.Children.Add(Content(false));
        }
        _columns.ColumnDefinitions[0].Width = new GridLength(wide ? DockWidth : 0);
        _columns.ColumnDefinitions[2].Width = new GridLength(wide ? DockWidth : 0);
        _leftDock.IsVisible = _rightDock.IsVisible = wide;
        if (_leftSurface != null && _rightSurface != null) _leftSurface.IsVisible = _rightSurface.IsVisible = wide;
        if (_leftTab != null && _rightTab != null) _leftTab.IsVisible = _rightTab.IsVisible = !wide;
        return wide ? DockWidth : 0;
    }

    /// <summary>A side panel's surface: a rounded card that scrolls when its content is taller than the window.</summary>
    private static Control DockSurface(StackPanel content, int column)
    {
        var scroll = new ScrollViewer { Content = content, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        // The left panel is the Battle Log: it shows its newest line.
        if (column == 0) ScrollToEndOnce(scroll);
        var surface = new Border { Background = ClientTheme.Brush("surface"), BorderBrush = ClientTheme.Brush("surfaceLine"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12), Margin = new Thickness(8, 4, 8, 8), IsVisible = false, Child = scroll };
        Grid.SetColumn(surface, column);
        return surface;
    }

    /// <summary>Scrolls to the end the first time the viewer has content laid out.</summary>
    public static void ScrollToEndOnce(ScrollViewer scroll)
    {
        scroll.LayoutUpdated += Once;
        void Once(object? sender, EventArgs e)
        {
            if (scroll.Extent.Height <= scroll.Viewport.Height || scroll.Viewport.Height <= 0) return;
            scroll.LayoutUpdated -= Once;
            scroll.ScrollToEnd();
        }
    }

    /// <summary>A tab at mid-height on the window's edge that opens a side panel while it is not docked.</summary>
    private Button EdgeTab(bool left)
    {
        var tab = new Button { Content = SceneText.Name(left ? "›" : "‹", 18), Width = 28, MinHeight = 56, Padding = new Thickness(0),
            Background = ClientTheme.Brush("edgeTab"), BorderBrush = ClientTheme.Brush("surfaceLine"),
            CornerRadius = left ? new CornerRadius(0, 10, 10, 0) : new CornerRadius(10, 0, 0, 10),
            HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        global::Avalonia.Automation.AutomationProperties.SetName(tab, table.T(left ? "battle-log" : "match-status"));
        tab.Click += (_, _) => table.Overlay.Open(left ? DrawerKind.History : DrawerKind.Status);
        Grid.SetColumn(tab, 1);
        return tab;
    }

    /// <summary>The Battle Log (<paramref name="history"/>) or match status, for a dock or a drawer.</summary>
    /// <param name="owner">Who draws it (the overlay or the docks), whose next drawing ends its controls' admissions.</param>
    public StackPanel Content(bool history, object? owner = null)
    {
        double scale = table.TextScale;
        var panel = new StackPanel { Spacing = 10, Margin = new Thickness(14), Name = history ? "battle_log" : "match_status" };
        panel.Children.Add(SceneText.Name(history ? table.T("battle-log") : table.T("match-status"), 16 * scale));
        if (table.Presentation is not { } model) return panel;
        var session = table.Session;
        if (history)
        {
            // The whole match, oldest first; the log opens scrolled to the newest line. Very long matches keep their last lines.
            var lines = model.Events.History;
            if (lines.Length > MaxLogLines) panel.Children.Add(SceneText.Prose(table.T("battle-log-earlier"), 12 * scale));
            foreach (var line in lines.Skip(Math.Max(0, lines.Length - MaxLogLines)))
            {
                var row = SceneText.Prose(line, 13 * scale); row.TextWrapping = TextWrapping.Wrap; row.Name = "battle_log_line";
                panel.Children.Add(row);
            }
            if (model.Events.History.IsEmpty) panel.Children.Add(SceneText.Prose(table.T("prepared-position-loaded"), 14 * scale));
        }
        else
        {
            panel.Children.Add(SceneText.Prose(session is { Started: true } ? session.FeedbackIn(table.Spanish)
                : table.T(model.Decision == null ? "start-help" : "prepared-preview-help"), 14 * scale));
            // The turn number and what the table is waiting for, which the footer status line used to carry.
            panel.Children.Add(SceneText.Prose(table.T("turn") + " " + model.Turn.Number.ToString(CultureInfo.InvariantCulture), 14 * scale));
            if (session?.Busy == true) panel.Children.Add(SceneText.Prose(table.T("status-waiting"), 14 * scale));
            else if (session?.IsTargeting == true) panel.Children.Add(SceneText.Prose(table.T("status-choose-target"), 14 * scale));
            foreach (var board in new[] { model.Player, model.Opponent })
            {
                panel.Children.Add(SceneText.Name(board.PlayerId, 14 * scale));
                panel.Children.Add(SceneText.Prose(table.T("energy-now") + SceneText.Energy(board.EnergyZone.Next, table.Spanish), 14 * scale));
                panel.Children.Add(SceneText.Prose(table.T("energy-next-turn") + SceneText.Energy(board.EnergyZone.Preview, table.Spanish), 14 * scale));
                if (!board.EnergyZone.Queue.IsEmpty)
                    panel.Children.Add(SceneText.Prose(table.T("energy-extra-this-turn") + string.Join(", ", board.EnergyZone.Queue.Select(e => SceneText.Energy(e, table.Spanish))), 14 * scale));
                foreach (string effect in board.StandingEffects) panel.Children.Add(SceneText.Prose(effect, 14 * scale));
            }
            // The pending choice as a text list of the same answers, for keyboards and screen readers; the table draws it on the board.
            if (table.Choice.PendingChoice is { } choice) panel.Children.Add(table.Choice.Answers.TextList(model, choice, owner ?? this));
            else if (!string.IsNullOrEmpty(model.Decision?.Prompt)) panel.Children.Add(SceneText.Prose(model.Decision.Prompt, 14 * scale));
        }
        return panel;
    }
}
