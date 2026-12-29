using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The results view (Milestone 6 G3): who won and why, both players' decks, points, Knock Outs and damage, and the turns played, over the final board. It opens
/// once the hit that ended the match has been seen on its card. Play again and Change decks go on from here; Look at the board, Back, Escape and a tap beside
/// the sheet put it away, and End Turn, which has nothing left to end, brings it back as Result.
/// </summary>
internal sealed class ResultSheet
{
    private const double Inset = 14;
    private readonly TableContext _table;
    private Border? _sheet;
    private DisplayStamp? _drawn;
    /// <summary>The finished match whose final board the player is looking at.</summary>
    private SessionId? _looking;
    private DispatcherTimer? _timer;
    private double _width = TableGeometry.PhoneWidth;

    public ResultSheet(TableContext table)
    {
        _table = table;
        Layer = new SheetLayer(table) { Name = "result_layer" };
        // Whatever is pressed does what it does at any time; the numbers are only there at once. TableInput tells of a tap.
        Layer.AddHandler(InputElement.KeyDownEvent, (_, _) => Counted(), RoutingStrategies.Tunnel);
    }

    /// <summary>The sheet's layer: over the board, under revealed cards and the overlay, so the Battle Log and New match open over it.</summary>
    public SheetLayer Layer { get; }
    public bool Visible => Layer.IsOpen;

    /// <summary>Whether <paramref name="model"/> is a finished match the table can show the result of. One that cannot go on shows <see cref="StoppedNotice"/> instead.</summary>
    public static bool Finished(TableContext table, BattlefieldPresentation model) => model.Result != null && table.Session is null or { Started: true, Trouble: MatchTrouble.None };

    /// <summary>A render: a match that has just ended opens its result, the same one stays as the player left it, and any other match closes it.</summary>
    public void Rendered(BattlefieldPresentation model, bool rebuilt)
    {
        _timer?.Stop();
        if (!Finished(_table, model)) { _looking = null; Hide(); return; }
        if (_looking == model.SessionId) return;
        if (!Visible && _table.Feedback.Queue.ResultRemaining(model.Result!) is var wait and > 0) { After(wait); return; }
        if (!Visible || rebuilt || _drawn != DisplayStamp.Of(model)) Draw(model);
    }

    /// <summary>Opens the result again from the final board, or before its wait is over.</summary>
    /// <param name="asNew">As if it had not been seen yet; for checks.</param>
    public void Open(bool asNew = false)
    {
        if (asNew) _told = null;
        _timer?.Stop(); _looking = null;
        if (_table.Presentation is { } model && Finished(_table, model)) Draw(model);
    }

    /// <summary>Something the open result says has changed.</summary>
    public void Refresh() { if (Visible && _table.Presentation is { } model && Finished(_table, model)) Draw(model); }

    /// <summary>Puts the result away to look at the final board.</summary>
    public void LookAtBoard()
    {
        _looking = _table.Presentation?.SessionId;
        Hide();
        _table.Table.Stage?.EndTurnButton.Focus();
    }

    private void Hide()
    {
        _sheet = null; _drawn = null;
        Counted(); Layer.Close();
    }

    private void After(long milliseconds)
    {
        var surface = _table.Machine.SurfaceToken;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(milliseconds), DispatcherPriority.Normal, (sender, _) =>
        {
            ((DispatcherTimer)sender!).Stop();
            if (surface.IsLive && _table.Presentation is { } current) Rendered(current, rebuilt: false);
        });
        _timer.Start();
    }

    private void Draw(BattlefieldPresentation model)
    {
        double scale = _table.TextScale;
        var session = _table.Session;
        var summary = (session == null ? MatchSummary.Of(model) : session.Summarize(model))!;
        _table.Interaction.HidePreviewAndParked();

        var title = Centred(SceneText.Name(_table.T(OutcomeKey(summary.Outcome)), 26 * scale));
        title.Name = "result_title";
        AutomationProperties.SetLiveSetting(title, AutomationLiveSetting.Assertive);
        var heading = new StackPanel { Spacing = 2, Children = { title } };
        if (summary.Reason is { } reason) heading.Children.Add(Centred(SceneText.Prose(_table.T(ReasonKey(reason)), 15 * scale)));

        var facts = new Grid { Name = "result_facts", ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 6, RowSpacing = 8 };
        void Row(Control yours, Control? label, Control theirs)
        {
            int row = facts.RowDefinitions.Count;
            facts.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            foreach (var (cell, column) in new[] { (yours, 0), (label, 1), (theirs, 2) })
                if (cell != null) { Grid.SetRow(cell, row); Grid.SetColumn(cell, column); facts.Children.Add(cell); }
        }
        Control Player(string key, string? deck)
        {
            var name = Centred(SceneText.Name(_table.T(key), 15 * scale));
            return deck == null ? name : new StackPanel { Children = { name, Centred(SceneText.Prose(deck, 12 * scale)) } };
        }
        Row(Player("you", summary.You.Deck), null, Player("opponent", summary.Opponent.Deck));
        var numbers = new List<(TextBlock Text, int Value, int Line)>();
        void Fact(string key, Func<MatchSide, int> value)
        {
            TextBlock Value(MatchSide side)
            {
                var number = Centred(SceneText.Number(value(side).ToString(CultureInfo.InvariantCulture), 22 * scale));
                numbers.Add((number, value(side), facts.RowDefinitions.Count));
                return number;
            }
            Row(Value(summary.You), Centred(SceneText.Prose(_table.T(key), 13 * scale)), Value(summary.Opponent));
        }
        Fact("points", side => side.Points);
        Fact("result-knockouts", side => side.KnockOuts);
        Fact("result-damage", side => side.DamageDealt);
        var turns = Centred(SceneText.Prose(string.Format(CultureInfo.InvariantCulture, _table.T("result-turns"), summary.Turns), 13 * scale));
        turns.Name = "result_turns";
        var scroll = new ScrollViewer { Name = "result_scroll", HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = new StackPanel { Spacing = 12, Children = { facts, turns } } };

        var token = _table.Token;
        var actions = new StackPanel { Name = "result_actions", Spacing = 8 };
        Button Action(string name, string key, Action press)
        {
            var button = new Button { Name = name, Content = SceneText.Name(_table.T(key), 15 * scale), MinHeight = 48,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
            button.Click += (_, _) => { if (token.IsLive) press(); };
            actions.Children.Add(button);
            return button;
        }
        // Play again deals the same decks, so only a match started from decks has it, and only while both can still be played.
        bool again = session is { CanPlayAgain: true };
        if (again)
            ClientTheme.Primary(Action("result_play_again", "play-again", () =>
            {
                if (_table.Session is { Busy: false, CanPlayAgain: true, LastDecks: { } same } live) _table.Run(IntentKind.StartMatch, () => live.StartNewMatchAsync(same.PlayerDeck, same.OpponentDeck, same.RulesetId, same.Level));
            }));
        // Against someone nearby, both have to want another match, which the sheet for it waits for.
        var lan = _table.Lan is { Playing: true } playing ? playing : null;
        if (lan != null)
        {
            if (lan.Wanted) { var wanted = Centred(SceneText.Prose(_table.T("nearby-again-wanted").Replace("{0}", lan.Other, StringComparison.Ordinal), 14 * scale)); wanted.Name = "result_wanted"; actions.Children.Add(wanted); }
            again = true;
            ClientTheme.Primary(Action("result_play_again", "play-again", () => { _table.Overlay.Nearby.PlayAgain(); _table.Overlay.Open(DrawerKind.Nearby); }));
        }
        else if (_table.Lan is { Left: { } left } && left == model.SessionId) { var gone = Centred(SceneText.Prose(_table.T("nearby-problem-left"), 14 * scale)); gone.Name = "result_left"; actions.Children.Add(gone); }
        var change = Action("result_change_decks", "change-decks", () => _table.Overlay.Open(lan != null ? DrawerKind.Nearby : DrawerKind.NewMatch));
        if (!again) ClientTheme.Primary(change);
        var look = Action("result_look", "result-look", LookAtBoard);
        Action("result_battle_log", "battle-log", () => _table.Overlay.Open(DrawerKind.History));

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 14, Margin = new Thickness(Inset) };
        Grid.SetRow(scroll, 1); Grid.SetRow(actions, 2);
        root.Children.Add(heading); root.Children.Add(scroll); root.Children.Add(actions);
        _sheet = new Border { Name = "result_sheet", Background = ClientTheme.Brush("surface"), CornerRadius = new CornerRadius(14), Child = root };
        OverlayHost.Place(OverlaySurface.Result, _sheet, _width);
        _drawn = DisplayStamp.Of(model);
        Counted();
        // On the sheet and behind all it says, so that the title can be read. It goes on beyond the sheet's edges.
        var burst = new Canvas { IsHitTestVisible = false, Name = "result_burst" }; Grid.SetRowSpan(burst, 3); root.Children.Insert(0, burst);
        bool open = Visible, first = _told != model.SessionId; _told = model.SessionId;
        var style = open ? null : _table.Glides.Styles?.Result; bool win = summary.Outcome == MatchOutcome.Win;
        Layer.Show(_sheet, _sheet, win ? SheetWay.Rise : SheetWay.Fade, again: open, time: win ? null : style?.Fade);
        if (style != null && first && !_table.ReducedMotion)
        {
            Count(numbers, style, after: win ? _table.Glides.Styles!.Menus.Screen : style.Fade * .6);
            if (win) Burst(title, burst, style.Burst);
        }
        // Not Play again: a key pressed as the match ends must not deal over the final board.
        if (!_table.Overlay.Visible && !_table.Cards.Visible) look.Focus();
    }

    // ----- A result that is seen for the first time -----

    /// <summary>The match whose result has come in with its numbers counted.</summary>
    private SessionId? _told;
    /// <summary>Puts the numbers that still count at their values.</summary>
    private Action? _counting;
    /// <summary>Whether the numbers still count, for checks.</summary>
    internal bool Counting => _counting != null;
    /// <summary>Ends the count: its numbers are there.</summary>
    internal void Counted() { var end = _counting; _counting = null; end?.Invoke(); }
    /// <summary>The numbers are there and the sheet is in its place.</summary>
    public void Settle() { Counted(); Layer.Settle(); }

    /// <summary>The points, the Knock Outs and the damage count up, a line after the other. What a screen reader says are their values from the start.</summary>
    private void Count(List<(TextBlock Text, int Value, int Line)> numbers, ResultStyle style, double after)
    {
        var lines = numbers.GroupBy(n => n.Line).Where(l => l.Any(n => n.Value > 0)).Select((l, i) => (Numbers: l.ToArray(), From: after + i * style.Count)).ToArray();
        if (lines.Length == 0) return;
        var clock = Stopwatch.StartNew(); double total = lines[^1].From + style.Count;
        void At(double time)
        {
            foreach (var (line, from) in lines)
                foreach (var (text, value, _) in line)
                {
                    string now = ((int)Math.Round(value * new CubicEaseOut().Ease(Math.Clamp((time - from) / style.Count, 0, 1)))).ToString(CultureInfo.InvariantCulture);
                    if (text.Text != now) text.Text = now;
                }
        }
        foreach (var (text, value, _) in numbers) AutomationProperties.SetName(text, value.ToString(CultureInfo.InvariantCulture));
        void End() => At(double.MaxValue);
        At(0); _counting = End;
        void Frame(TimeSpan _)
        {
            if (_counting != End) return;
            At(clock.Elapsed.TotalMilliseconds);
            if (clock.Elapsed.TotalMilliseconds < total) _table.TopLevel?.RequestAnimationFrame(Frame); else Counted();
        }
        _table.TopLevel?.RequestAnimationFrame(Frame);
        // Frames stop coming when nothing is shown; the numbers have to be right all the same.
        DispatcherTimer.RunOnce(() => { if (_counting == End) Counted(); }, TimeSpan.FromMilliseconds(total + 34));
    }

    /// <summary>Gold shoots out from behind the title of a win to all sides. It is seen for its time and then taken away.</summary>
    private static void Burst(Control title, Canvas over, StreakEffect effect)
    {
        double after = effect.Time * .1, total = after + effect.Time;
        title.LayoutUpdated += LaidOut;
        void LaidOut(object? sender, EventArgs e)
        {
            var streaks = over.Children.OfType<EnergyStreak>().ToArray();
            if (streaks.Length == 0)
            {
                if (title.Bounds.Width <= 0 || title.TranslatePoint(new Point(title.Bounds.Width / 2, title.Bounds.Height / 2), over) is not { } centre) return;
                foreach (var path in Rays(centre, title.Bounds.Width / 300, effect, after)) over.Children.Add(new EnergyStreak(path));
                return;
            }
            if (!streaks.All(s => s.Ready)) return;
            title.LayoutUpdated -= LaidOut;
            _ = StartAsync(streaks);
        }
        // Each is drawn once first, too faint to be seen. The frame that does that also sets how faint, which would undo a fade that had begun.
        async Task StartAsync(EnergyStreak[] streaks)
        {
            foreach (var streak in streaks) streak.Rehearse();
            if (ElementComposition.GetElementVisual(over)?.Compositor is { } compositor) await Task.WhenAny(compositor.RequestCompositionBatchCommitAsync().Rendered, Task.Delay(400));
            foreach (var streak in streaks) streak.Start(total);
            DispatcherTimer.RunOnce(over.Children.Clear, TimeSpan.FromMilliseconds(total + 34));
        }
    }
    private static IEnumerable<StreakPath> Rays(Point centre, double size, StreakEffect effect, double after)
    {
        var color = Color.Parse(effect.Color); var random = new Random(8); double time = effect.Time;
        yield return new(StreakShape.Glow, color, after, after + time * .8, centre, centre, new(80 * size, 80 * size), new(400 * size, 400 * size), 0, new CubicEaseOut(), .8);
        for (int i = 0; i < effect.Count; i++)
        {
            double angle = 360.0 * i / effect.Count + random.NextDouble() * 9, far = (120 + random.NextDouble() * 110) * size, start = after + random.NextDouble() * time * .2, length = (30 + random.NextDouble() * 34) * size;
            var way = new Point(Math.Cos(angle * Math.PI / 180), Math.Sin(angle * Math.PI / 180));
            yield return new(StreakShape.Streak, color, start, start + time * (.6 + random.NextDouble() * .2), centre + way * 34 * size, centre + way * far, new(length, 9 * size), new(length * 1.5, 12 * size), angle, new CubicEaseOut());
        }
    }

    /// <summary>The table is laid out at this size: the sheet takes the width it has in a window like that.</summary>
    public void Follow(Size size)
    {
        _width = size.Width;
        if (_sheet != null) OverlayHost.Place(OverlaySurface.Result, _sheet, _width);
    }

    private static TextBlock Centred(TextBlock text)
    {
        text.TextAlignment = TextAlignment.Center; text.VerticalAlignment = VerticalAlignment.Center;
        text.TextWrapping = TextWrapping.Wrap; text.TextTrimming = TextTrimming.None;
        return text;
    }

    /// <summary>The string that says who won.</summary>
    internal static string OutcomeKey(MatchOutcome outcome) => outcome switch { MatchOutcome.Win => "result-you-win", MatchOutcome.Loss => "result-you-lose", _ => "result-draw" };

    /// <summary>The string that says why the match ended.</summary>
    internal static string ReasonKey(WinReason reason) => "result-reason." + reason switch
    {
        WinReason.Points => "points", WinReason.NoPokemonToPromote => "no_pokemon_to_promote", WinReason.DeckEmpty => "deck_empty",
        WinReason.TurnLimit => "turn_limit", WinReason.Concede => "concede", _ => throw new ArgumentOutOfRangeException(nameof(reason)),
    };
}
