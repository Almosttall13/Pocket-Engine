using System.Globalization;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// What the table tells the player without asking anything (Milestone 4 B4, TD-12): card moments on the cards themselves, the match-start banners
/// (who goes first, the boards revealed, your first turn's limits), "Waiting for opponent…" and the safe error notice.
/// What shows and for how long is the Core <see cref="FeedbackQueue"/>'s, keyed by session and event sequence and timed by the host's clock with
/// the host's <see cref="FeedbackTimings"/>; this presenter only draws it, in three layers: the status layer (waiting, a lost connection, or a match that cannot go on) where a choice
/// would be, the banner layer under the overlay and the notice layer over everything. None of it takes input except a
/// tap on the notice, which hides it. The finished match's result is the <see cref="ResultSheet"/>'s.
/// </summary>
internal sealed class FeedbackPresenter
{
    private const int FadeMilliseconds = 250;
    private readonly TableContext _table;
    private readonly FeedbackQueue _queue;
    /// <summary>The moment overlay drawn on each stage slot, with what it shows.</summary>
    private readonly Dictionary<string, (Control Overlay, string Key, BattlefieldStage Stage)> _overlays = new(StringComparer.Ordinal);
    private Border? _banner, _notice;
    private FeedbackBanner? _bannerKind;
    private string? _bannerText;
    private (string Title, string Detail)? _firstTurnText;
    private Control? _status;
    private bool _statusWaiting;
    private DispatcherTimer? _bannerTimer;
    private long _noticeNumber;

    public FeedbackPresenter(TableContext table, FeedbackTimings timings)
    {
        _table = table;
        _queue = new FeedbackQueue(table.Machine.Feedback, timings);
        StatusLayer = new Grid { Name = "status_layer" }; Grid.SetRowSpan(StatusLayer, 2);
        BannerLayer = new Grid { Name = "banner_layer" }; Grid.SetRowSpan(BannerLayer, 2);
        NoticeLayer = new Grid { Name = "notice_layer" }; Grid.SetRowSpan(NoticeLayer, 2);
    }

    /// <summary>The waiting pill or the stopped notice, drawn where a choice would be (under previews, the carry and the overlay).</summary>
    public Grid StatusLayer { get; }
    /// <summary>The match-start banners, under the overlay.</summary>
    public Grid BannerLayer { get; }
    /// <summary>The error notice, over everything.</summary>
    public Grid NoticeLayer { get; }
    public FeedbackQueue Queue => _queue;

    /// <summary>The moments on screen now, each with the slot it is drawn on ("p1:active", "p2:bench:0").</summary>
    public IReadOnlyList<(CardMomentPresentation Moment, string Slot)> MomentsShown { get; private set; } = [];
    public bool WaitingShown => _queue.WaitingShown && _statusWaiting;
    public string? BannerText(FeedbackBanner kind) => _banner is { Parent: not null, IsVisible: true } && _bannerKind == kind ? _bannerText : null;
    public string? NoticeText => _notice is { Parent: not null, IsVisible: true } ? (_notice.Child as TextBlock)?.Text : null;

    /// <summary>The table was drawn from scratch: every moment overlay goes with the old stage and is drawn again on the new one.</summary>
    public void Rebuilt() { _overlays.Clear(); MomentsShown = []; }

    /// <summary>A render: the waiting pill, the match-start banner and the card moments follow the publication on screen.</summary>
    public void Show(BattlefieldPresentation model)
    {
        ShowStatus(model);
        ShowBanner(model);
        ShowMoments(model);
    }

    private bool Live(BattlefieldPresentation model) => _table.Started && !model.IsReadOnly;

    // ----- Waiting -----

    private void ShowStatus(BattlefieldPresentation model)
    {
        var session = _table.Session;
        if (session is { Trouble: not MatchTrouble.None }) { _queue.WaitingInterrupted(); SetStatus(StoppedNotice.Create(_table, session)); return; }
        if (model.Result != null && (session == null || session.Started)) { _queue.WaitingInterrupted(); SetStatus(null); return; } // the results view shows it
        if (Lost is var lost && lost != AwayKind.None) { _queue.WaitingInterrupted(); SetStatus(StoppedNotice.Away(_table, PreviewAway?.Other ?? model.Opponent.PlayerId, lost == AwayKind.MayEnd)); _away = lost; return; }
        if (_table.Choice.PendingChoice != null || _table.Choice.PendingOpening != null || session?.IsTargeting == true) _queue.WaitingInterrupted();
        // The wait is over with the board that ends it, not with the next look at the clock.
        if (session is { Busy: false, AwaitingOpponent: false }) _queue.Waiting(false);
        SetStatus(_queue.WaitingShown ? Waiting() : null, waiting: true);
    }

    /// <summary>What the status layer says about a lost connection to a player nearby (Milestone 11 N4).</summary>
    private enum AwayKind { None, Waiting, MayEnd }
    private AwayKind _away;
    /// <summary>The checks draw the notice of a lost connection without one.</summary>
    internal (string Other, bool MayEnd)? PreviewAway { get; set; }
    private AwayKind Lost => PreviewAway is { } preview ? preview.MayEnd ? AwayKind.MayEnd : AwayKind.Waiting : _table.Session is { Started: true, Starting: false, Trouble: MatchTrouble.None } && _table.Presentation is { Result: null } && _table.Lan is { Away: true } play
        ? play.MayEnd ? AwayKind.MayEnd : AwayKind.Waiting : AwayKind.None;

    private void SetStatus(Control? status, bool waiting = false)
    {
        _away = AwayKind.None;
        StatusLayer.Children.Clear();
        _status = status; _statusWaiting = waiting && status != null;
        if (status != null) { StatusLayer.Children.Add(status); Position(); }
    }

    /// <summary>
    /// Board R: while the engine works for the opponent the pill says "Waiting for opponent…" in red over a light wash and nothing glows. It shows
    /// only when the wait lasts long enough to see, so a quick AI answer does not flash it. Checked on the display watchdog's tick, since a long
    /// engine run publishes nothing until it ends.
    /// </summary>
    public void CheckWaiting()
    {
        var session = _table.Session;
        // Nothing is published when a connection is lost or found again.
        if (Lost != _away && _table.Machine.Surface == SurfaceState.Ready && _table.Presentation is { } model) ShowStatus(model);
        if (_away != AwayKind.None) return;
        // While cards move there is something to look at, and the engine waits for them.
        bool busy = !_table.Motion.Playing && _table.Machine.Surface == SurfaceState.Ready && _table.Model != null && session is { Started: true, Peeking: false, IsTargeting: false } && (session.Busy || session.AwaitingOpponent)
            && _table.Choice.PendingChoice == null && _table.Choice.PendingOpening == null && _table.Presentation?.Result == null;
        bool was = WaitingShown;
        bool now = _queue.Waiting(busy);
        if (now == was) return;
        SetStatus(now ? Waiting() : null, waiting: true);
        if (now) _table.Choice.ApplyTileCues(false);
    }

    private Grid Waiting()
    {
        // A person can think for minutes, in which the board is there to be read: only a wait for the computer, which is short, greys it out.
        bool person = _table.Session is { AwaitingOpponent: true };
        string text = person && _table.Presentation is { } model ? _table.T("status-waiting-for").Replace("{0}", model.Opponent.PlayerId, StringComparison.Ordinal) : _table.T("status-waiting");
        var pill = ChoiceSurfaces.Banner(text, _table.TextScale, waiting: true); pill.MaxWidth = 560;
        pill.VerticalAlignment = VerticalAlignment.Top;
        return new Grid { Name = "waiting_wash", Children = { new Border { Background = person ? null : ClientTheme.Brush("scrimLight"), IsHitTestVisible = false }, pill } };
    }

    /// <summary>Places the waiting pill or the stopped notice in the upper part of the board once the stage is laid out.</summary>
    public void Position()
    {
        if (_status == null || _table.Table.Stage is not { } stage || stage.TranslatePoint(default, StatusLayer) is not { } origin) return;
        // The waiting wash covers the table; its pill and the stopped notice sit a sixth of the way down the board.
        var target = _statusWaiting && _status is Grid wash ? wash.Children[1] : _status;
        var margin = new Thickness(12, Math.Round(origin.Y + stage.Bounds.Height * .17), 12, 0);
        if (target.Margin != margin) target.Margin = margin;
    }

    // ----- Match-start banners -----

    /// <summary>
    /// What the engine says you cannot do on this turn because it is your first (<see cref="TurnPresentation.FirstTurnLimits"/>), each in the client's words
    /// for the engine's code when it has them and the App's otherwise; empty when it is not your turn or the engine reports none.
    /// </summary>
    private List<string> FirstTurnLimits(BattlefieldPresentation model)
    {
        if (model.Turn.Status != MatchStatusView.InProgress || model.Turn.ActivePlayerId != model.ViewerId) return [];
        string locale = SceneText.Locale(_table.Spanish);
        return model.Turn.FirstTurnLimits.Select(limit => ClientContent.HasText(locale, "turn-limit." + limit.Code)
            ? _table.T("turn-limit." + limit.Code) : limit.Text).Where(text => text.Length > 0).ToList();
    }

    /// <summary>
    /// The boards turn face up on their way to <paramref name="next"/>: its banner shows now, with the cards, and not once all of them are at rest.
    /// </summary>
    public void Announce(BattlefieldPresentation next) => ShowBanner(next);

    private void ShowBanner(BattlefieldPresentation model)
    {
        var limits = FirstTurnLimits(model);
        if (_queue.Observe(model.SessionId, Live(model), model.Turn.Status == MatchStatusView.Setup, limits.Count > 0))
            _firstTurnText = (_table.T("first-turn"), string.Join(" · ", limits));
        _bannerTimer?.Stop();
        BannerLayer.Children.Clear(); _banner = null; _bannerKind = null; _bannerText = null;
        if (model.Result != null) return; // a match conceded at its start: nothing covers the result
        if (_queue.Banner(model.SessionId) is { } shown)
        {
            switch (shown.Banner)
            {
                case FeedbackBanner.Coin:
                    bool you = model.Turn.FirstPlayerId == model.ViewerId;
                    Banner(shown.Banner, "coin_banner", _table.T(you ? "coin-you-first" : "coin-opponent-first"));
                    break;
                case FeedbackBanner.Reveal:
                    Banner(shown.Banner, "reveal_banner", _table.T("boards-revealed"));
                    break;
                case FeedbackBanner.FirstTurn when _firstTurnText is { } first:
                    Banner(shown.Banner, "first_turn_banner", first.Title, first.Detail);
                    break;
            }
            Wake(shown.Remaining);
        }
        else if (_queue.FirstTurnPending) Wake(1);
    }

    /// <summary>Looks again when the banner on screen ends (the reveal's end may start the first-turn banner).</summary>
    private void Wake(long milliseconds)
    {
        var surface = _table.Machine.SurfaceToken;
        _bannerTimer ??= new DispatcherTimer(DispatcherPriority.Normal);
        _bannerTimer.Stop();
        _bannerTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, milliseconds));
        _bannerTimer.Tick -= Tick; _bannerTimer.Tick += Tick;
        _bannerTimer.Start();
        void Tick(object? sender, EventArgs e)
        {
            _bannerTimer!.Stop(); _bannerTimer.Tick -= Tick;
            if (!surface.IsLive || _table.Presentation is not { } current) return;
            // While cards move the table still shows the board before, which has nothing to say about the next banner: that one follows once they rest.
            if (_table.Motion.Playing) { BannerLayer.Children.Clear(); _banner = null; _bannerKind = null; _bannerText = null; }
            else ShowBanner(current);
        }
    }

    private void Banner(FeedbackBanner kind, string name, string caption, string? detail = null)
    {
        double scale = _table.TextScale;
        var text = SceneText.Name(caption, 20 * scale);
        text.Foreground = ClientTheme.Brush("primaryInk");
        // Large text wraps rather than cutting the words off.
        text.TextWrapping = TextWrapping.Wrap; text.TextTrimming = TextTrimming.None; text.TextAlignment = TextAlignment.Center;
        Control child = text;
        if (detail != null)
        {
            var line = SceneText.Prose(detail, 14 * scale);
            line.Foreground = ClientTheme.Brush("primaryInk"); line.TextAlignment = TextAlignment.Center;
            line.HorizontalAlignment = HorizontalAlignment.Center;
            text.HorizontalAlignment = HorizontalAlignment.Center;
            child = new StackPanel { Spacing = 4, Children = { text, line } };
        }
        var banner = new Border { Name = name, Child = child, Background = ClientTheme.Brush("primary"), BorderBrush = ClientTheme.Brush("primaryPressed"),
            BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(24), Padding = new Thickness(24, 12), IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 16, 120) };
        AutomationProperties.SetLiveSetting(banner, AutomationLiveSetting.Assertive);
        BannerLayer.Children.Add(banner);
        _banner = banner; _bannerKind = kind; _bannerText = detail == null ? caption : caption + "\n" + detail;
    }

    // ----- Error notice -----

    /// <summary>
    /// The safe notice for an unexpected failure (LIF-4): a red pill at the top of the table that says something went wrong and gives the reference
    /// <see cref="ClientErrors"/> recorded, never a stack trace or the exception's message. It stays across redraws until it is tapped or its time is
    /// up; a newer failure replaces it. It never blocks the table underneath.
    /// </summary>
    public void ShowNotice(string reference)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (!_table.Machine.SurfaceToken.IsLive) return;
        HideNotice();
        var text = SceneText.Name(string.Format(CultureInfo.InvariantCulture, _table.T("error-notice"), reference), 14 * _table.TextScale);
        text.Foreground = ClientTheme.Brush("primaryInk");
        text.TextWrapping = TextWrapping.Wrap; text.TextTrimming = TextTrimming.None; text.TextAlignment = TextAlignment.Center;
        var notice = _notice = new Border
        {
            Name = "error_notice", Child = text, Background = ClientTheme.Brush("danger"), CornerRadius = new CornerRadius(18),
            Padding = new Thickness(16, 8), Margin = new Thickness(12, 12, 12, 0), MaxWidth = 520,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
        };
        InputTargets.Set(notice, new InputTarget(TargetKind.Notice)); // a tap hides it
        long number = _noticeNumber = _queue.Notice();
        NoticeLayer.Children.Add(notice);
        DispatcherTimer.RunOnce(() => { if (number == _noticeNumber && !_queue.NoticeLive(number)) HideNotice(); }, TimeSpan.FromMilliseconds(Math.Max(1, _queue.NoticeRemaining)));
    }

    public void HideNotice()
    {
        if (_notice == null) return;
        NoticeLayer.Children.Remove(_notice);
        _notice = null;
    }

    // ----- Card moments -----

    /// <summary>
    /// What just happened to cards, shown on the cards themselves: a hit (the damage, the HP it went from and to, and Weakness or where the damage came
    /// from), a heal, a Knockout (the card where it was, stamped KO, with where its cards went) and coin flips (each coin, on the card that flipped them).
    /// Everything shown comes from the publication's <see cref="EventCuePresentation.Moments"/>. Moments on one slot share one overlay, a line per kind
    /// (the hits on it add up). An overlay that shows the same moments stays as it is across renders; a slot whose moments changed gets a new one.
    /// </summary>
    private void ShowMoments(BattlefieldPresentation model)
    {
        var stage = _table.Table.Stage;
        var moments = _queue.Moments(model.SessionId, model.Events.Moments, Live(model));
        if (stage == null) return;
        long now = _queue.Now, time = (long)_queue.Timings.Moment.TotalMilliseconds;
        // A hit on a Pokemon that was then Knocked Out shows where it was; a card that left the board otherwise (to the hand) shows nothing.
        var knockedOut = moments.Where(m => m.Moment.Kind == CardMomentKind.Knockout && m.Moment.InstanceId != null)
            .GroupBy(m => m.Moment.InstanceId!).ToDictionary(g => g.Key, g => BattlefieldStage.SlotId(g.Last().Moment.PlayerId, g.Last().Moment.BenchNumber));
        string? SlotFor(CardMomentPresentation moment) => moment.Kind switch
        {
            CardMomentKind.Knockout => BattlefieldStage.SlotId(moment.PlayerId, moment.BenchNumber),
            // Coins with no card in play behind them (a Trainer's) show on that player's Active spot.
            CardMomentKind.Coins => (moment.InstanceId is { } source ? stage.SlotOf(source) ?? knockedOut.GetValueOrDefault(source) : null)
                ?? BattlefieldStage.SlotId(moment.PlayerId, null),
            _ => moment.InstanceId is { } id ? knockedOut.GetValueOrDefault(id) ?? stage.SlotOf(id) : null,
        };
        var groups = moments.Select(m => (m.Moment, m.Start, Slot: SlotFor(m.Moment))).Where(m => m.Slot != null).GroupBy(m => m.Slot!)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        // Overlays whose slot shows something else now (or nothing) go.
        foreach (var (slot, drawn) in _overlays.ToArray())
            if (drawn.Stage != stage || !groups.TryGetValue(slot, out var entries) || drawn.Key != Key(entries.Select(e => e.Moment)))
            {
                drawn.Stage.RemoveOverlay(drawn.Overlay); _overlays.Remove(slot);
            }
        var shown = new List<(CardMomentPresentation, string)>();
        foreach (var (slot, entries) in groups)
        {
            shown.AddRange(entries.Select(m => (m.Moment, slot)));
            if (_overlays.ContainsKey(slot)) continue;
            long start = entries.Max(m => m.Start), remaining = time - (now - entries.Min(m => m.Start));
            var overlay = MomentOverlay(entries.Select(m => m.Moment).ToList(), fresh: !_table.Motion.Landing && now - start < 100);
            if (!stage.AddOverlay(slot, overlay)) { shown.RemoveAll(m => m.Item2 == slot); continue; }
            string key = Key(entries.Select(e => e.Moment));
            _overlays[slot] = (overlay, key, stage);
            DispatcherTimer.RunOnce(() => overlay.Opacity = 0, TimeSpan.FromMilliseconds(Math.Max(0, remaining - FadeMilliseconds)));
            DispatcherTimer.RunOnce(() =>
            {
                stage.RemoveOverlay(overlay);
                if (!_overlays.TryGetValue(slot, out var current) || current.Overlay != overlay) return; // newer moments took the slot
                _overlays.Remove(slot);
                MomentsShown = MomentsShown.Where(m => m.Slot != slot || stage != _table.Table.Stage).ToList();
                // The overlay goes with the oldest moment on it; those that came later still have time left and are drawn again.
                if (_table.Model is { } onScreen && _table.Machine.SurfaceToken.IsLive) ShowMoments(onScreen);
            }, TimeSpan.FromMilliseconds(Math.Max(1, remaining)));
        }
        MomentsShown = shown;
    }

    /// <summary>What a slot's overlay shows, as text: the moments' event sequences and their cards (a language change draws the Knocked Out card again).</summary>
    private string Key(IEnumerable<CardMomentPresentation> moments) =>
        _table.Spanish + ":" + string.Join(",", moments.Select(m => m.EventSequence.ToString(CultureInfo.InvariantCulture)));

    /// <summary>
    /// The moments of one card as card motion shows them in their place in a chain: the same as on a board at rest, in the middle of the control. The caller gives it
    /// the room they may need beside the card.
    /// </summary>
    public Control Mark(IReadOnlyList<CardMomentPresentation> moments)
    {
        var overlay = MomentOverlay([.. moments], fresh: false);
        ((Grid)overlay).Children[^1].Margin = default;
        overlay.Transitions = null; overlay.IsHitTestVisible = false;
        return overlay;
    }

    /// <summary>One slot's moments: a Knocked Out card under its KO stamp, then the hits, heals and coins as pills down the middle of the card.</summary>
    private Control MomentOverlay(List<CardMomentPresentation> moments, bool fresh)
    {
        var overlay = new Grid { Name = "card_moment", ClipToBounds = false };
        var speech = new List<string>();
        if (moments.LastOrDefault(m => m.Kind == CardMomentKind.Knockout) is { } knockout)
        {
            if (knockout.Card is { } card && _table.Scenes != null)
            {
                // The card as it was, faded, where it was: it is already gone from the board.
                var ghost = CardTile.BoardCard(card, _table.TextScale, _table.Artwork, _table.Art(card), _table.Art, () => false, _table.Spanish);
                ghost.Opacity = .6; ghost.Name = "knockout_card";
                overlay.Children.Add(ghost);
            }
            overlay.Children.Add(new Border { Background = ClientTheme.Brush("knockoutVeil"), CornerRadius = new CornerRadius(6) });
            speech.Add(string.Format(CultureInfo.InvariantCulture, _table.T("moment-knockout-said"), knockout.Card?.Face?.Name ?? knockout.Card?.Name ?? ""));
        }
        var pills = new StackPanel { Spacing = 3, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        // One line per kind, so a slot stays readable however much happened to it: the KO stamp, then every hit as one (their total, labelled as the
        // last), the heals as one, and the latest coins.
        if (moments.LastOrDefault(m => m.Kind == CardMomentKind.Knockout) is { } ko)
        {
            pills.Children.Add(Pill("moment_ko", "knockout", "knockoutInk", _table.T("moment-ko"), 22));
            string where = _table.T(ko.Destination == KnockoutDestination.Hand ? "moment-to-hand" : "moment-to-discard");
            pills.Children.Add(Pill("moment_destination", "momentNote", "momentNoteInk", where, 10, number: false));
            speech.Add(where);
        }
        var hits = moments.Where(m => m.Kind == CardMomentKind.Hit).ToList();
        if (hits.Count > 0)
        {
            int amount = hits.Sum(m => m.Amount);
            var last = hits[^1];
            double size = 25 * _table.TextScale;
            // The HP it leaves is counted on the card itself.
            pills.Children.Add(new HitBurst(new MomentNumber("−" + amount.ToString(CultureInfo.InvariantCulture), size, "hitInk"), size) { Name = "moment_hit", HorizontalAlignment = HorizontalAlignment.Center });
            if (HitLabel(last) is { } label) pills.Children.Add(Pill("moment_reason", "momentNote", "momentNoteInk", label, 10, number: false));
            speech.Add(string.Format(CultureInfo.InvariantCulture, _table.T("moment-hit-said"), amount, last.HpAfter?.ToString(CultureInfo.InvariantCulture) ?? "?"));
        }
        int healed = moments.Where(m => m.Kind == CardMomentKind.Heal).Sum(m => m.Amount);
        if (healed > 0)
        {
            double size = 25 * _table.TextScale;
            pills.Children.Add(new HealBurst(new MomentNumber("+" + healed.ToString(CultureInfo.InvariantCulture), size, "healInk"), size) { Name = "moment_heal", HorizontalAlignment = HorizontalAlignment.Center });
            speech.Add(string.Format(CultureInfo.InvariantCulture, _table.T("moment-heal-said"), healed));
        }
        if (moments.LastOrDefault(m => m.Kind == CardMomentKind.Coins) is { } coins)
        {
            pills.Children.Add(Coins(coins.Coins));
            int heads = coins.Coins.Count(c => c);
            string count = string.Format(CultureInfo.InvariantCulture, _table.T("moment-coins"), heads, coins.Coins.Length - heads);
            pills.Children.Add(Pill("moment_coin_count", "momentNote", "momentNoteInk", count, 10, number: false));
            speech.Add(count);
            // What a Sleep or Burn recovery flip led to: the condition's marker on the card may already be gone, or stays as it was.
            if (coins.RecoveryFrom is { } from)
            {
                string outcome = _table.T((from == StatusCondition.Asleep ? "moment-asleep-" : "moment-burned-") + (coins.Recovered ? "over" : "still"));
                pills.Children.Add(Pill("moment_recovery", "momentNote", "momentNoteInk", outcome, 10, number: false));
                speech.Add(outcome);
            }
        }
        // Pills never shrink below the text size the player picked: on a narrow Bench slot they reach past the card's sides rather than cut their words.
        pills.Margin = new Thickness(-56 * _table.TextScale, 0);
        overlay.Children.Add(pills);
        AutomationProperties.SetName(overlay, string.Join(". ", speech));
        AutomationProperties.SetLiveSetting(overlay, AutomationLiveSetting.Polite);
        overlay.Transitions = [new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(FadeMilliseconds) }];
        pills.Transitions = [new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(220), Easing = new global::Avalonia.Animation.Easings.BackEaseOut() }];
        if (fresh)
        {
            // A new moment pops in; drawn again later, it is simply there.
            overlay.Opacity = 0; pills.RenderTransform = TransformOperations.Parse("scale(0.6)");
            Dispatcher.UIThread.Post(() => { overlay.Opacity = 1; pills.RenderTransform = TransformOperations.Parse("scale(1)"); }, DispatcherPriority.Background);
        }
        return overlay;
    }

    /// <summary>Why a hit did what it did, when it was more than a plain attack hit: Weakness, or where the damage came from (Poison, Burn, recoil, an Ability...).</summary>
    private string? HitLabel(CardMomentPresentation moment)
    {
        if (moment.WeaknessBonus is int bonus)
            return string.Format(CultureInfo.InvariantCulture, _table.T("moment-weakness"), bonus);
        return moment.DamageReason switch
        {
            DamageReason.Poison => _table.T("moment-poison"),
            DamageReason.Burn => _table.T("moment-burn"),
            DamageReason.Recoil => _table.T("moment-recoil"),
            DamageReason.Ability => _table.T("moment-ability"),
            DamageReason.Trainer => _table.T("moment-trainer"),
            DamageReason.Reaction => _table.T("moment-reaction"),
            _ => null,
        };
    }

    private Border Pill(string name, string background, string ink, string text, double size, bool number = true)
    {
        var label = number ? SceneText.Number(text, size * _table.TextScale) : SceneText.Name(text, size * _table.TextScale);
        label.Foreground = ClientTheme.Brush(ink); label.TextAlignment = TextAlignment.Center; label.TextTrimming = TextTrimming.None;
        return new Border { Name = name, Child = label, Background = ClientTheme.Brush(background), CornerRadius = new CornerRadius(size), Padding = new Thickness(size * .45 * _table.TextScale, 0),
            HorizontalAlignment = HorizontalAlignment.Center, BoxShadow = new BoxShadows(new BoxShadow { Blur = 6, OffsetY = 1, Color = Color.FromArgb(90, 0, 0, 0) }) };
    }

    /// <summary>Each coin in the order flipped: heads a gold disc, tails a grey one, each with its letter from the strings.</summary>
    private Control Coins(System.Collections.Immutable.ImmutableArray<bool> coins)
    {
        var row = new WrapPanel { Name = "moment_coins", HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 6 * 30 * _table.TextScale };
        foreach (bool heads in coins) { var coin = Coin(heads); coin.Margin = new Thickness(1); row.Children.Add(coin); }
        return row;
    }
    /// <summary>One coin that shows its result.</summary>
    public Control Coin(bool heads)
    {
        double size = 26 * _table.TextScale;
        var letter = SceneText.Number(_table.T(heads ? "moment-heads-letter" : "moment-tails-letter"), 14 * _table.TextScale);
        letter.Foreground = ClientTheme.Brush("coinInk"); letter.HorizontalAlignment = HorizontalAlignment.Center; letter.VerticalAlignment = VerticalAlignment.Center;
        return new Grid
        {
            Name = heads ? "coin_heads" : "coin_tails", Width = size, Height = size,
            Children = { new Ellipse { Fill = ClientTheme.Brush(heads ? "coinHeads" : "coinTails"), Stroke = ClientTheme.Brush("coinLine"), StrokeThickness = 1.5 }, letter },
        };
    }
}
