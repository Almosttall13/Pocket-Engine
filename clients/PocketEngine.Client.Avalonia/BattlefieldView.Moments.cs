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
/// What just happened to cards, shown on the cards themselves for <see cref="MomentTime"/>: a hit (the damage, the HP it went from and to, and Weakness or where
/// the damage came from), a heal, a Knockout (the card where it was, stamped KO, with where its cards went) and coin flips (each coin, on the card that flipped them).
/// Everything shown comes from the publication's <see cref="EventCuePresentation.Moments"/>: the table draws what the engine reports and works nothing out itself.
/// Each moment shows once, from when the table first draws it, and stays across redraws (the opponent's next move, a language change) until its time is up.
/// Moments on one slot share one overlay, a line per kind (the hits on it add up); none of them takes input.
/// </summary>
public sealed partial class BattlefieldView
{
    /// <summary>How long a moment stays on its card.</summary>
    public static TimeSpan MomentTime { get; set; } = TimeSpan.FromMilliseconds(1800);
    private const int FadeMilliseconds = 250;
    private readonly List<(CardMomentPresentation Moment, long Start)> _moments = [];
    private readonly List<Control> _momentOverlays = [];

    /// <summary>The moments on screen now, each with the slot it is drawn on ("p1:active", "p2:bench:0").</summary>
    public IReadOnlyList<(CardMomentPresentation Moment, string Slot)> MomentsShown { get; private set; } = [];

    private void ShowMoments(BattlefieldPresentation model)
    {
        _momentOverlays.Clear();
        MomentsShown = [];
        if (Stage == null) return;
        bool live = _session?.Started == true && !model.IsReadOnly;
        if (!live) { _moments.Clear(); return; }
        // Invariant 5: the scene's feedback ledger says when each moment was first shown, once per (match, event sequence).
        var ledger = Scene.Feedback;
        if (ledger.Enter(model.SessionId)) _moments.Clear();
        long now = ledger.Now;
        long time = (long)MomentTime.TotalMilliseconds;
        // A moment shows from when the table first draws it. Drawn again (a language change), it takes the new publication's copy (the Knocked Out card in that language).
        foreach (var moment in model.Events.Moments)
        {
            var (start, first) = ledger.Show(model.SessionId, moment.EventSequence);
            if (first) _moments.Add((moment, start));
            else if (_moments.FindIndex(m => m.Moment.EventSequence == moment.EventSequence) is int index and >= 0) _moments[index] = (moment, _moments[index].Start);
        }
        _moments.RemoveAll(m => now - m.Start >= time);
        if (_moments.Count == 0) return;

        // A hit on a Pokemon that was then Knocked Out shows where it was; a card that left the board otherwise (to the hand) shows nothing.
        var knockedOut = _moments.Where(m => m.Moment.Kind == CardMomentKind.Knockout && m.Moment.InstanceId != null)
            .GroupBy(m => m.Moment.InstanceId!).ToDictionary(g => g.Key, g => BattlefieldStage.SlotId(g.Last().Moment.PlayerId, g.Last().Moment.BenchNumber));
        string? SlotFor(CardMomentPresentation moment) => moment.Kind switch
        {
            CardMomentKind.Knockout => BattlefieldStage.SlotId(moment.PlayerId, moment.BenchNumber),
            // Coins with no card in play behind them (a Trainer's) show on that player's Active spot.
            CardMomentKind.Coins => (moment.InstanceId is { } source ? Stage.SlotOf(source) ?? knockedOut.GetValueOrDefault(source) : null)
                ?? BattlefieldStage.SlotId(moment.PlayerId, null),
            _ => moment.InstanceId is { } id ? knockedOut.GetValueOrDefault(id) ?? Stage.SlotOf(id) : null,
        };
        var shown = new List<(CardMomentPresentation, string)>();
        foreach (var group in _moments.Select(m => (m.Moment, m.Start, Slot: SlotFor(m.Moment))).Where(m => m.Slot != null).GroupBy(m => m.Slot!))
        {
            var entries = group.ToList();
            long start = entries.Max(m => m.Start), remaining = time - (now - entries.Min(m => m.Start));
            var overlay = MomentOverlay(entries.Select(m => m.Moment).ToList(), fresh: now - start < 100);
            if (!Stage.AddOverlay(group.Key, overlay)) continue;
            _momentOverlays.Add(overlay);
            shown.AddRange(entries.Select(m => (m.Moment, group.Key)));
            var stage = Stage;
            DispatcherTimer.RunOnce(() => overlay.Opacity = 0, TimeSpan.FromMilliseconds(Math.Max(0, remaining - FadeMilliseconds)));
            DispatcherTimer.RunOnce(() => { stage.RemoveOverlay(overlay); _momentOverlays.Remove(overlay); MomentsShown = MomentsShown.Where(m => m.Slot != group.Key || stage != Stage).ToList(); },
                TimeSpan.FromMilliseconds(Math.Max(1, remaining)));
        }
        MomentsShown = shown;
    }

    /// <summary>One slot's moments: a Knocked Out card under its KO stamp, then the hits, heals and coins as pills down the middle of the card.</summary>
    private Control MomentOverlay(List<CardMomentPresentation> moments, bool fresh)
    {
        var overlay = new Grid { Name = "card_moment", ClipToBounds = false };
        var speech = new List<string>();
        if (moments.LastOrDefault(m => m.Kind == CardMomentKind.Knockout) is { } knockout)
        {
            if (knockout.Card is { } card && _scenes != null)
            {
                // The card as it was, faded, where it was: it is already gone from the board.
                var ghost = CardTile.BoardCard(card, _textScale, Artwork, _scenes.Artwork.GetValueOrDefault(card.ArtworkKey), () => false, _ => { }, _spanish);
                ghost.Opacity = .6; ghost.Name = "knockout_card";
                overlay.Children.Add(ghost);
            }
            overlay.Children.Add(new Border { Background = ClientTheme.Brush("knockoutVeil"), CornerRadius = new CornerRadius(6) });
            speech.Add(string.Format(CultureInfo.InvariantCulture, SceneText.T(_spanish, "moment-knockout-said"), knockout.Card?.Name ?? ""));
        }
        var pills = new StackPanel { Spacing = 3, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        // One line per kind, so a slot stays readable however much happened to it: the KO stamp, then every hit as one (their total, from the HP before the first to
        // the HP after the last, labelled as the last), the heals as one, and the latest coins.
        if (moments.LastOrDefault(m => m.Kind == CardMomentKind.Knockout) is { } ko)
        {
            pills.Children.Add(Pill("moment_ko", "knockout", "knockoutInk", SceneText.T(_spanish, "moment-ko"), 22));
            string where = SceneText.T(_spanish, ko.Destination == KnockoutDestination.Hand ? "moment-to-hand" : "moment-to-discard");
            pills.Children.Add(Pill("moment_destination", "momentNote", "momentNoteInk", where, 10, number: false));
            speech.Add(where);
        }
        var hits = moments.Where(m => m.Kind == CardMomentKind.Hit).ToList();
        if (hits.Count > 0)
        {
            int amount = hits.Sum(m => m.Amount);
            var last = hits[^1];
            pills.Children.Add(Pill("moment_hit", "hit", "hitInk", "−" + amount.ToString(CultureInfo.InvariantCulture), 20));
            if (hits[0].HpBefore is int before && last.HpAfter is int after)
                pills.Children.Add(Pill("moment_hp", "momentNote", "momentNoteInk",
                    string.Format(CultureInfo.InvariantCulture, SceneText.T(_spanish, "moment-hp"), before, after), 11, number: false));
            if (HitLabel(last) is { } label) pills.Children.Add(Pill("moment_reason", "momentNote", "momentNoteInk", label, 10, number: false));
            speech.Add(string.Format(CultureInfo.InvariantCulture, SceneText.T(_spanish, "moment-hit-said"), amount, last.HpAfter?.ToString(CultureInfo.InvariantCulture) ?? "?"));
        }
        int healed = moments.Where(m => m.Kind == CardMomentKind.Heal).Sum(m => m.Amount);
        if (healed > 0)
        {
            pills.Children.Add(Pill("moment_heal", "heal", "healInk", "+" + healed.ToString(CultureInfo.InvariantCulture), 18));
            speech.Add(string.Format(CultureInfo.InvariantCulture, SceneText.T(_spanish, "moment-heal-said"), healed));
        }
        if (moments.LastOrDefault(m => m.Kind == CardMomentKind.Coins) is { } coins)
        {
            pills.Children.Add(Coins(coins.Coins));
            int heads = coins.Coins.Count(c => c);
            string count = string.Format(CultureInfo.InvariantCulture, SceneText.T(_spanish, "moment-coins"), heads, coins.Coins.Length - heads);
            pills.Children.Add(Pill("moment_coin_count", "momentNote", "momentNoteInk", count, 10, number: false));
            speech.Add(count);
        }
        // Pills never shrink below the text size the player picked: on a narrow Bench slot they reach past the card's sides rather than cut their words.
        pills.Margin = new Thickness(-56 * _textScale, 0);
        overlay.Children.Add(pills);
        AutomationProperties.SetName(overlay, string.Join(". ", speech));
        AutomationProperties.SetLiveSetting(overlay, AutomationLiveSetting.Polite);
        overlay.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(FadeMilliseconds) }];
        pills.Transitions = [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(220), Easing = new global::Avalonia.Animation.Easings.BackEaseOut() }];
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
            return string.Format(CultureInfo.InvariantCulture, SceneText.T(_spanish, "moment-weakness"), bonus);
        return moment.DamageReason switch
        {
            DamageReason.Poison => SceneText.T(_spanish, "moment-poison"),
            DamageReason.Burn => SceneText.T(_spanish, "moment-burn"),
            DamageReason.Recoil => SceneText.T(_spanish, "moment-recoil"),
            DamageReason.Ability => SceneText.T(_spanish, "moment-ability"),
            DamageReason.Trainer => SceneText.T(_spanish, "moment-trainer"),
            DamageReason.Reaction => SceneText.T(_spanish, "moment-reaction"),
            _ => null,
        };
    }

    private Border Pill(string name, string background, string ink, string text, double size, bool number = true)
    {
        var label = number ? SceneText.Number(text, size * _textScale) : SceneText.Name(text, size * _textScale);
        label.Foreground = ClientTheme.Brush(ink); label.TextAlignment = TextAlignment.Center; label.TextTrimming = TextTrimming.None;
        return new Border { Name = name, Child = label, Background = ClientTheme.Brush(background), CornerRadius = new CornerRadius(size), Padding = new Thickness(size * .45 * _textScale, 0),
            HorizontalAlignment = HorizontalAlignment.Center, BoxShadow = new BoxShadows(new BoxShadow { Blur = 6, OffsetY = 1, Color = Color.FromArgb(90, 0, 0, 0) }) };
    }

    /// <summary>Each coin in the order flipped: heads a gold disc, tails a grey one, each with its letter from the strings.</summary>
    private Control Coins(System.Collections.Immutable.ImmutableArray<bool> coins)
    {
        var row = new WrapPanel { Name = "moment_coins", HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 6 * 30 * _textScale };
        foreach (bool heads in coins)
        {
            double size = 26 * _textScale;
            var letter = SceneText.Number(SceneText.T(_spanish, heads ? "moment-heads-letter" : "moment-tails-letter"), 14 * _textScale);
            letter.Foreground = ClientTheme.Brush("coinInk"); letter.HorizontalAlignment = HorizontalAlignment.Center; letter.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(new Grid
            {
                Name = heads ? "coin_heads" : "coin_tails", Width = size, Height = size, Margin = new Thickness(1),
                Children = { new Ellipse { Fill = ClientTheme.Brush(heads ? "coinHeads" : "coinTails"), Stroke = ClientTheme.Brush("coinLine"), StrokeThickness = 1.5 }, letter },
            });
        }
        return row;
    }
}
