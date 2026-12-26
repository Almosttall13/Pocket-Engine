using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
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
        Layer = new Grid { Background = ClientTheme.Brush("scrim"), IsVisible = false, Name = "result_layer" };
        InputTargets.Set(Layer, new InputTarget(TargetKind.Backdrop));
    }

    /// <summary>The sheet's layer: over the board, under revealed cards and the overlay, so the Battle Log and New match open over it.</summary>
    public Grid Layer { get; }
    public bool Visible => Layer.IsVisible;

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
    public void Open()
    {
        _timer?.Stop(); _looking = null;
        if (_table.Presentation is { } model && Finished(_table, model)) Draw(model);
    }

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
        Layer.Children.Clear(); Layer.IsVisible = false;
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
        void Fact(string key, Func<MatchSide, int> value)
        {
            Control Value(MatchSide side) => Centred(SceneText.Number(value(side).ToString(CultureInfo.InvariantCulture), 22 * scale));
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
                if (_table.Session is { Busy: false, CanPlayAgain: true, LastDecks: { } same } live) _table.Run(IntentKind.StartMatch, () => live.StartNewMatchAsync(same.PlayerDeck, same.OpponentDeck, same.RulesetId));
            }));
        var change = Action("result_change_decks", "change-decks", () => _table.Overlay.Open(DrawerKind.NewMatch));
        if (!again) ClientTheme.Primary(change);
        var look = Action("result_look", "result-look", LookAtBoard);
        Action("result_battle_log", "battle-log", () => _table.Overlay.Open(DrawerKind.History));

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 14, Margin = new Thickness(Inset) };
        Grid.SetRow(scroll, 1); Grid.SetRow(actions, 2);
        root.Children.Add(heading); root.Children.Add(scroll); root.Children.Add(actions);
        _sheet = new Border { Name = "result_sheet", Background = ClientTheme.Brush("surface"), CornerRadius = new CornerRadius(14), Child = root };
        OverlayHost.Place(OverlaySurface.Result, _sheet, _width);
        _drawn = DisplayStamp.Of(model);
        Layer.Children.Clear(); Layer.Children.Add(_sheet); Layer.IsVisible = true;
        // Not Play again: a key pressed as the match ends must not deal over the final board.
        if (!_table.Overlay.Visible && !_table.Cards.Visible) look.Focus();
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
