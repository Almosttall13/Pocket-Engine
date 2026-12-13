using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The choice treatments on the table (scene spec §12; boards C2, G1, G2, G3 and R). A pending choice is drawn on the board, not in
/// a modal panel: a white banner pill states it, the board is dimmed except for the eligible cards, which glow, and a round eye
/// button hides it all to look at the board. Hand picks add a tray of numbered slots over the board, list picks a full-height tray,
/// and a confirmation asks No or Yes under the banner. While the opponent decides, the same pill says so in red and nothing glows.
/// The right panel keeps a text list of the same answers for keyboards and screen readers.
/// </summary>
public sealed partial class BattlefieldView
{
    private Grid? _choiceLayer;
    private Path? _spotlight;
    private string _spotlightKey = "";
    private Control? _banner, _eye, _handTray;
    private ChoiceLayout? _choiceLayout;
    private readonly HashSet<string> _choiceTargets = new(StringComparer.Ordinal);
    private ChoiceDraft? _choiceDraft;
    /// <summary>A pick that answers the choice once the engine has validated it: the choice and the picks it waits for.</summary>
    private (string Context, string Picks)? _autoSubmit;
    private bool _waiting;
    private bool _unsupported;
    /// <summary>True while the pending choice is one the table cannot answer (INT-15, OFR-14): it is stated, never edited or submitted.</summary>
    public bool ChoiceUnsupported => _unsupported;
    /// <summary>The treatment the pending choice is drawn with, or null when there is none.</summary>
    public ChoiceLayout? ChoiceShown => _choiceLayout;
    /// <summary>True while the "Waiting for opponent…" pill shows (board R).</summary>
    public bool WaitingShown => _waiting;
    /// <summary>The engine choice waiting on this player, when the table shows one.</summary>
    private ChoicePresentation? PendingChoice => _session == null || _session.Started ? Presentation?.Decision?.Choice : null;

    private void ShowChoice()
    {
        if (_choiceLayer == null || Presentation is not { } model || _scenes == null) return;
        _choiceLayer.Children.Clear();
        _spotlight = null; _spotlightKey = ""; _banner = null; _eye = null; _handTray = null; _choiceLayout = null; _choiceDraft = null; _opening = null;
        _choiceTargets.Clear(); _unsupported = false; _pickSlots.Clear();
        var choice = PendingChoice;
        bool targeting = _session?.Started == true && _session.IsTargeting && choice == null;
        if (model.Result is { } result && (_session == null || _session.Started)) { _waiting = false; AddResult(model, result); return; }
        if (choice == null && !targeting && PendingOpening == null) { if (_waiting) AddWaiting(); return; }
        _waiting = false;
        if (_session?.Peeking == true) { AddEye(true); return; }
        if (PendingOpening is { } opening && !targeting) { ShowOpening(model, opening); return; } // nothing on the board to look at yet: no eye
        if (targeting)
        {
            // C2 with a parked card: the card waits at the left edge and the issued targets glow.
            _choiceLayout = ChoiceLayout.Board;
            AddSpotlight();
            // A held card that plays on the play zone has nothing to aim at (the zone is the whole prompt), and a play already on its
            // way to the engine needs no prompt either.
            if (_carry != CarryKind.None && !_playOffers.IsEmpty || _session?.Busy == true) return;
            AddBanner(SceneText.T(_spanish, "status-choose-target")); AddEye(false);
            return;
        }
        if (!ChoiceDraft.IsSupported(choice))
        {
            // Unknown or malformed: say so and leave the board undimmed, so every card can still be inspected. No answer is drafted.
            _unsupported = true;
            AddBanner(SceneText.T(_spanish, "choice-unsupported"));
            _banner!.IsHitTestVisible = false; // taps reach the cards under it
            return;
        }
        var draft = _choiceDraft = ChoiceDraft.Of(choice!, _session);
        var layout = _choiceLayout = ChoiceDraft.Classify(model, choice!);
        foreach (var entry in draft.Entries) if (entry.CardId is { } id) _choiceTargets.Add(id);
        string prompt = choice!.Prompt ?? model.Decision!.Prompt;
        var stamp = DisplayStamp.Of(model);
        switch (layout)
        {
            case ChoiceLayout.Board:
                AddSpotlight();
                if (draft.ResolvesOnPick) AddBanner(prompt);
                else AddBanner(prompt, OkButton(stamp));
                break;
            case ChoiceLayout.Hand:
                _handExpanded = true; ShowHandExpansion();
                AddSpotlight(); AddBanner(prompt);
                _choiceLayer.Children.Add(_handTray = HandTray(draft, stamp));
                break;
            case ChoiceLayout.List:
                _choiceLayer.Children.Add(ListTray(draft, prompt, stamp));
                break;
            case ChoiceLayout.Confirm:
                _choiceLayer.Children.Add(ConfirmSurface(draft, prompt));
                break;
        }
        AddEye(false);
    }

    /// <summary>
    /// Changes the pending choice's draft through the engine. With <paramref name="resolve"/> the choice is answered as soon as the
    /// engine has validated the new draft: a single target tapped on the board, or Yes or No.
    /// </summary>
    private void EditChoice(Action<ChoiceDraft> change, bool resolve = false)
    {
        if (_session == null || _model is not { Decision.Choice: { } choice } model || !ChoiceDraft.IsSupported(choice)) return;
        var stamp = DisplayStamp.Of(model);
        if (!_session.CanAdmit(stamp)) return;
        var draft = ChoiceDraft.Of(choice, _session);
        change(draft);
        _autoSubmit = resolve ? (choice.ContextId, Picks(draft)) : null;
        Run(IntentKind.EditChoice, () => _session.EditChoiceAsync(stamp, draft.Answer()));
    }
    private static string Picks(ChoiceDraft draft) => string.Join("\u001f", draft.Picked.Select(e => e.Id + "×" + draft.CountOf(e.Id)));
    /// <summary>Sends a waiting single pick once its draft is the session's validated draft.</summary>
    private void ResolvePendingPick(bool admitted)
    {
        if (_autoSubmit is not { } pending || _session == null || _model == null) return;
        if (_model.Decision?.Choice is not { } choice || choice.ContextId != pending.Context || !ChoiceDraft.IsSupported(choice)) { _autoSubmit = null; return; }
        if (!admitted || Picks(ChoiceDraft.Of(choice, _session)) != pending.Picks) return;
        _autoSubmit = null;
        if (_session.CanSubmit) { var stamp = DisplayStamp.Of(_model); Run(IntentKind.SubmitChoice, () => _session.SubmitChoiceAsync(stamp)); }
    }

    private Button OkButton(DisplayStamp stamp)
    {
        var ok = ClientTheme.Primary(ChoiceSurfaces.Pill("submit_choice", SceneText.T(_spanish, "ok"), _textScale, 200));
        ok.Classes.Remove("pill");
        ok.IsEnabled = false;
        _scene.AddAdmission(() => ok.IsEnabled = _session?.CanAdmit(stamp) == true && _session.CanSubmit);
        var token = _scene.Token;
        ok.Click += (_, _) => { if (_session != null && token.IsLive) Run(IntentKind.SubmitChoice, () => _session.SubmitChoiceAsync(stamp)); };
        return ok;
    }

    private void AddBanner(string text, Control? below = null)
    {
        var banner = ChoiceSurfaces.Banner(text, _textScale);
        if (below == null) { banner.MaxWidth = 560; _banner = banner; }
        else
        {
            var group = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, MaxWidth = 560,
                Children = { banner, below } };
            _banner = group;
        }
        _choiceLayer!.Children.Add(_banner);
    }

    private void AddSpotlight()
    {
        // The dim covers the whole table with a hole round each eligible card, so those cards stay bright and tappable.
        _spotlight = new Path { Fill = ClientTheme.Brush("scrimLight"), IsHitTestVisible = false, Name = "choice_dim" };
        _choiceLayer!.Children.Insert(0, _spotlight);
    }

    private void AddEye(bool hidden)
    {
        var eye = ChoiceSurfaces.Eye(hidden, _spanish, 44);
        var token = _scene.Token;
        eye.Click += (_, _) => { if (_session != null && token.IsLive) _session.Peek(!hidden); };
        _eye = eye; _choiceLayer!.Children.Add(eye);
    }

    /// <summary>Board G2: a band over the board with one numbered slot per card the effect needs, then OK.</summary>
    private Control HandTray(ChoiceDraft draft, DisplayStamp stamp)
    {
        var content = new StackPanel { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(8, 14) };
        content.Children.Add(Slots(draft, 92));
        AddValidation(content);
        content.Children.Add(OkButton(stamp));
        return new Border { Name = "hand_pick_tray", Background = ClientTheme.Brush("tray"), Child = content, VerticalAlignment = VerticalAlignment.Top };
    }

    /// <summary>
    /// The numbered slots: MaxCount of them (a range shows MaxCount slots with OK enabled from MinCount), each holding its pick in
    /// order. Tapping a filled slot takes the pick back. Very large counts keep six slots and a count.
    /// </summary>
    private Control Slots(ChoiceDraft draft, double maxWidth)
    {
        var row = new StackPanel { Name = "choice_slots", Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Spacing = 2 };
        RegisterPickSlot(row, PickSlotKind.ChoiceRow);
        int shown = Math.Clamp(draft.Choice.MaxCount, 1, 6);
        double width = Math.Min(maxWidth * Math.Min(_textScale, 1.2), (StageWidth - 40) / shown - 4);
        double height = width * 1.38;
        var picked = draft.Picked.ToArray();
        for (int i = 0; i < shown; i++)
        {
            Control? face = null;
            if (i < picked.Length)
            {
                var entry = picked[i];
                var token = _scene.Token;
                var holder = new Border { Background = Brushes.Transparent, Name = "choice_slot_card" };
                holder.Child = entry.Card != null
                    ? new CardFace(entry.Card, CardFace.HandTier(entry.Card), _spanish, _textScale, Artwork, _scenes!.Artwork.GetValueOrDefault(entry.Card.ArtworkKey),
                        () => token.IsLive, ArtworkPriority.Hand)
                    : new Border { Background = ClientTheme.Brush("banner"), CornerRadius = new CornerRadius(8), Padding = new Thickness(4), Child = SceneText.Prose(entry.Label, 12 * _textScale) };
                // Tapping the pick takes it back (the table's input reads the typed target).
                InputTargets.Set(holder, new InputTarget(TargetKind.ChoiceSlotCard, entry.CardId, Entry: entry.Id));
                face = holder;
            }
            var slot = ChoiceSurfaces.Slot(i + 1, face, width, height, _textScale);
            RegisterPickSlot(slot, PickSlotKind.ChoiceSlot, i + 1);
            row.Children.Add(slot);
        }
        if (draft.Choice.MaxCount > shown)
            row.Children.Add(SceneText.Number(draft.Count.ToString(CultureInfo.InvariantCulture) + " / " + draft.Choice.MaxCount.ToString(CultureInfo.InvariantCulture), 16 * _textScale));
        return row;
    }

    private void AddValidation(Panel panel)
    {
        if (_session?.ValidationTextIn(_spanish) is { Length: > 0 } text)
        {
            var line = SceneText.Prose(text, 13 * _textScale); line.TextAlignment = TextAlignment.Center; line.HorizontalAlignment = HorizontalAlignment.Center;
            panel.Children.Add(line);
        }
    }

    /// <summary>
    /// Board G3: a full-height tray over the board with the prompt pill at the top, the numbered slots, then the candidates in a grid
    /// that scrolls. Tapping a candidate picks it; holding one shows it whole without picking it. Choices whose answers are not cards
    /// (modes, Energy types, quantities) list them as pills, with a count for quantities.
    /// </summary>
    private Control ListTray(ChoiceDraft draft, string prompt, DisplayStamp stamp)
    {
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), RowSpacing = 14, Margin = new Thickness(12, 16, 12, 12) };
        var banner = ChoiceSurfaces.Banner(prompt, _textScale); banner.MaxWidth = 520;
        grid.Children.Add(banner);
        bool cards = !draft.Quantity && draft.Entries.Any(e => e.Card != null);
        var header = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        if (cards) header.Children.Add(Slots(draft, 96));
        else header.Children.Add(Centered(SceneText.Prose(draft.CountText(_spanish), 14 * _textScale)));
        if (draft.Choice.Kind == ChoiceKindView.Order) header.Children.Add(Centered(SceneText.Prose(SceneText.T(_spanish, "choice-order-help"), 13 * _textScale)));
        Grid.SetRow(header, 1); grid.Children.Add(header);
        var token = _scene.Token;
        bool Authorized() => token.IsLive;
        Panel body;
        if (cards)
        {
            // Three candidates across on a phone; each a Mini card the width of a slot or a little more.
            double width = Math.Clamp((StageWidth - 80) / 3, 72, 150);
            var wrap = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, ItemSpacing = 12, LineSpacing = 12 };
            foreach (var entry in draft.Entries)
            {
                if (entry.Card is not { } card) continue;
                // Tapping a candidate picks it; holding it shows it whole; dragging it to a slot picks it too (the table's input).
                var tile = new CardTile(card, true, _textScale, Artwork, _scenes!.Artwork.GetValueOrDefault(card.ArtworkKey), Authorized, _spanish)
                    { Kind = TargetKind.CandidateCard, Width = width, Height = width * 1.38 };
                tile.Name = "choice_candidate_" + tile.Name;
                wrap.Children.Add(tile);
            }
            body = wrap;
        }
        else
        {
            var list = new StackPanel { Spacing = 8, MaxWidth = 440, HorizontalAlignment = HorizontalAlignment.Stretch };
            int index = 0;
            foreach (var entry in draft.Entries)
            {
                int count = draft.CountOf(entry.Id);
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
                var label = SceneText.Name((draft.Choice.Kind == ChoiceKindView.Order && count > 0 ? (draft.Picked.ToList().FindIndex(e => e.Id == entry.Id) + 1).ToString(CultureInfo.InvariantCulture) + "  " : "")
                    + entry.Label, 15 * _textScale);
                var pick = new Button { Name = "choice_option_" + index++.ToString(CultureInfo.InvariantCulture), Content = label, MinHeight = 48,
                    HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(16, 4) };
                pick.Classes.Add("pill");
                if (count > 0) { pick.BorderBrush = ClientTheme.Brush("offer"); pick.BorderThickness = new Thickness(3); }
                _scene.AddAdmission(() => pick.IsEnabled = _session?.CanAdmit(stamp) == true);
                pick.Click += (_, _) => { if (Authorized()) EditChoice(d => { if (d.Quantity) d.Step(entry.Id, 1); else d.Toggle(entry.Id); }); };
                row.Children.Add(pick);
                if (draft.Quantity && count > 0)
                {
                    var stepper = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
                    stepper.Children.Add(SceneText.Number("×" + count.ToString(CultureInfo.InvariantCulture), 18 * _textScale));
                    var less = new Button { Content = SceneText.Number("−", 18 * _textScale), MinHeight = 48, MinWidth = 48 };
                    less.Classes.Add("pill");
                    _scene.AddAdmission(() => less.IsEnabled = _session?.CanAdmit(stamp) == true);
                    less.Click += (_, _) => { if (Authorized()) EditChoice(d => d.Step(entry.Id, -1)); };
                    stepper.Children.Add(less);
                    Grid.SetColumn(stepper, 1); row.Children.Add(stepper);
                }
                list.Children.Add(row);
            }
            body = list;
        }
        var scroll = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        Grid.SetRow(scroll, 2); grid.Children.Add(scroll);
        var footer = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
        AddValidation(footer);
        if (draft.Choice.MinCount == 0)
        {
            var none = new Button { Content = SceneText.Prose(SceneText.T(_spanish, "select-none"), 14 * _textScale), MinHeight = 44, HorizontalAlignment = HorizontalAlignment.Center };
            none.Classes.Add("pill");
            _scene.AddAdmission(() => none.IsEnabled = _session?.CanAdmit(stamp) == true);
            none.Click += (_, _) => { if (Authorized()) EditChoice(d => d.Clear()); };
            footer.Children.Add(none);
        }
        footer.Children.Add(OkButton(stamp));
        Grid.SetRow(footer, 3); grid.Children.Add(footer);
        // The tray covers the board and the hand; the eye button sits over its lower left.
        return new Border
        {
            Name = "list_pick_tray", Child = grid,
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.Parse("#E6E5F4"), 0), new GradientStop(Opaque(ClientTheme.ColorOf("tray")), 1) },
            },
        };
    }
    private static Color Opaque(Color color) => Color.FromRgb(color.R, color.G, color.B);
    private static Control Centered(TextBlock text) { text.TextAlignment = TextAlignment.Center; text.HorizontalAlignment = HorizontalAlignment.Center; return text; }

    /// <summary>
    /// Board G1: the board dimmed, the question in the banner, the card it is about when the choice names one, and No and Yes as
    /// pills, Yes in cyan. Either answers at once.
    /// </summary>
    private Control ConfirmSurface(ChoiceDraft draft, string prompt)
    {
        var column = new StackPanel { Spacing = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16) };
        var banner = ChoiceSurfaces.Banner(prompt, _textScale); banner.MaxWidth = 460; banner.HorizontalAlignment = HorizontalAlignment.Stretch;
        column.Children.Add(banner);
        var token = _scene.Token;
        if (draft.Entries.Select(e => e.Card).FirstOrDefault(c => c != null) is { } card)
        {
            double width = Math.Min(280, StageWidth * .7);
            column.Children.Add(new CardFace(card, "full", _spanish, _textScale, Artwork, _scenes!.Artwork.GetValueOrDefault(card.ArtworkKey),
                () => token.IsLive, ArtworkPriority.Full) { Width = width, Height = width * 1.4, HorizontalAlignment = HorizontalAlignment.Center });
        }
        var answers = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, HorizontalAlignment = HorizontalAlignment.Center };
        var stamp = DisplayStamp.Of(_model!);
        double pill = Math.Min(200, (StageWidth - 64) / Math.Max(2, draft.Entries.Count));
        // No comes first and Yes second, as in the real game; other answers keep the engine's order.
        foreach (var entry in draft.Entries.OrderBy(e => e.Id == "yes" ? 1 : 0))
        {
            var button = ChoiceSurfaces.Pill("confirm_" + entry.Id, entry.Label, _textScale, pill);
            if (entry.Id == "yes") { button.Classes.Remove("pill"); ClientTheme.Affirm(button); }
            _scene.AddAdmission(() => button.IsEnabled = _session?.CanAdmit(stamp) == true);
            button.IsEnabled = _session?.CanAdmit(stamp) == true;
            button.Click += (_, _) => { if (token.IsLive) EditChoice(d => { d.Clear(); d.Toggle(entry.Id); }, resolve: true); };
            answers.Children.Add(button);
        }
        column.Children.Add(answers);
        return new Border { Name = "confirm_surface", Background = ClientTheme.Brush("scrimLight"), Child = column };
    }

    /// <summary>
    /// Board R: while the engine works for the opponent the pill says "Waiting for opponent…" in red over a light wash and nothing
    /// glows. It shows only when the wait lasts long enough to see, so a quick AI answer does not flash it. Checked on the display
    /// watchdog's tick, since a long engine run publishes nothing until it ends.
    /// </summary>
    internal void CheckWaiting()
    {
        bool busy = Scene.Surface == SurfaceState.Ready && _choiceLayer != null && _session is { Started: true, Busy: true, Peeking: false } && PendingChoice == null && PendingOpening == null;
        if (!busy)
        {
            _busySince = 0;
            if (_waiting) { _waiting = false; ShowChoice(); }
            return;
        }
        if (_busySince == 0) _busySince = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_waiting || System.Diagnostics.Stopwatch.GetElapsedTime(_busySince) < WaitingDelay) return;
        _waiting = true; ShowChoice(); ApplyTileCues(false);
    }
    /// <summary>The finished match's result, as a banner over the board: who won, and why (a concede included).</summary>
    private void AddResult(BattlefieldPresentation model, ResultPresentation result)
    {
        if (_choiceLayer == null) return;
        string who = SceneText.T(_spanish, result.WinnerId == null ? "result-draw" : result.WinnerId == model.ViewerId ? "result-you-win" : "result-you-lose");
        string text = result.Reason is { } reason ? who + " · " + SceneText.T(_spanish, "result-reason." + ReasonKey(reason)) : who;
        var banner = ChoiceSurfaces.Banner(text, _textScale); banner.Name = "result_banner"; banner.MaxWidth = 560;
        if (_session is not { Started: true } session) { _banner = banner; _choiceLayer.Children.Add(banner); PositionChoice(); return; }
        // A live match ends with what comes next: Play again deals the same decks (a match started from decks), Change decks opens New match.
        var next = new StackPanel { Name = "result_actions", Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center };
        var token = _scene.Token;
        if (session.LastDecks is { } decks)
        {
            var again = ClientTheme.Primary(ChoiceSurfaces.Pill("result_play_again", SceneText.T(_spanish, "play-again"), _textScale, 160));
            again.Classes.Remove("pill"); // the pill style's own colours would hide the primary ones
            again.Click += (_, _) =>
            {
                if (token.IsLive && _session is { Busy: false } live && live.LastDecks is { } same)
                    Run(IntentKind.StartMatch, () => live.StartNewMatchAsync(same.PlayerDeck, same.OpponentDeck, same.RulesetId));
            };
            next.Children.Add(again);
        }
        var change = ChoiceSurfaces.Pill("result_change_decks", SceneText.T(_spanish, "change-decks"), _textScale, 160);
        if (session.LastDecks == null) { ClientTheme.Primary(change); change.Classes.Remove("pill"); }
        change.Click += (_, _) => { if (token.IsLive) OpenNewMatch(); };
        next.Children.Add(change);
        _banner = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, MaxWidth = 560,
            Children = { banner, next } };
        _choiceLayer.Children.Add(_banner);
        PositionChoice();
    }
    private static string ReasonKey(WinReason reason) => reason switch
    {
        WinReason.Points => "points", WinReason.NoPokemonToPromote => "no_pokemon_to_promote", WinReason.DeckEmpty => "deck_empty",
        WinReason.TurnLimit => "turn_limit", WinReason.Concede => "concede", _ => throw new ArgumentOutOfRangeException(nameof(reason)),
    };
    private static readonly TimeSpan WaitingDelay = TimeSpan.FromMilliseconds(400);
    private long _busySince;
    private void AddWaiting()
    {
        if (_choiceLayer == null) return;
        _choiceLayer.Children.Add(new Border { Name = "waiting_wash", Background = ClientTheme.Brush("scrimLight"), IsHitTestVisible = false });
        var pill = ChoiceSurfaces.Banner(SceneText.T(_spanish, "status-waiting"), _textScale, waiting: true); pill.MaxWidth = 560;
        _banner = pill; _choiceLayer.Children.Add(pill);
        PositionChoice();
    }

    /// <summary>
    /// Places what the choice draws over the stage once it is laid out: the dim's holes round the eligible cards, the banner in the
    /// first band of the board that holds no eligible card, the hand tray between the board's middle and the hand, and the eye
    /// button just above the menu button.
    /// </summary>
    private void PositionChoice()
    {
        if (_choiceLayer == null || Stage == null || _choiceLayer.Children.Count == 0) return;
        var origin = Stage.TranslatePoint(default, _choiceLayer);
        if (origin == null) return;
        var stage = new Rect(origin.Value, Stage.Bounds.Size);
        var holes = EligibleRects().ToArray();
        if (_spotlight != null)
        {
            var size = _choiceLayer.Bounds.Size;
            string key = size + "|" + string.Join(";", holes.Select(r => r.ToString()));
            if (key != _spotlightKey)
            {
                _spotlightKey = key;
                var group = new GeometryGroup { FillRule = FillRule.NonZero };
                foreach (var hole in holes) group.Children.Add(new RectangleGeometry(hole, 10, 10));
                _spotlight.Data = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(size)), group);
            }
        }
        if (_banner != null)
        {
            double height = _banner.Bounds.Height > 0 ? _banner.Bounds.Height : 48;
            double preferred = stage.Top + stage.Height * .17;
            bool Free(double y) => !holes.Any(r => r.Top < y + height + 6 && r.Bottom > y - 6);
            double top = preferred;
            if (!Free(preferred))
                for (double y = stage.Top + 8; y + height < stage.Bottom; y += 4)
                    if (Free(y)) { top = y; break; }
            SetMargin(_banner, new Thickness(12, Math.Round(top), 12, 0));
        }
        if (_handTray != null)
        {
            double height = _handTray.Bounds.Height;
            double handTop = _handArea?.TranslatePoint(default, _choiceLayer)?.Y ?? stage.Bottom;
            double lowest = Math.Max(stage.Top, Math.Min(stage.Bottom, handTop) - height);
            // The opening tray sits on the hand, leaving the opponent's half (its face-down board) in view.
            double top = _opening != null ? lowest : Math.Clamp(stage.Top + stage.Height * .58 - height / 2, stage.Top, lowest);
            SetMargin(_handTray, new Thickness(0, Math.Round(top), 0, 0));
        }
        if (_eye != null)
        {
            double size = _eye.Bounds.Width > 0 ? _eye.Bounds.Width : 44;
            Point corner;
            // In the list tray the board is covered: the eye sits at the lower left, level with OK (G3).
            if (_choiceLayout == ChoiceLayout.List && _choiceDraft != null && _session?.Peeking != true)
                corner = new Point(stage.Left + 12, _choiceLayer.Bounds.Height - 12 - 24 - size / 2);
            else if (Stage.MenuButton is { IsEffectivelyVisible: true } menu && menu.TranslatePoint(default, _choiceLayer) is { } at)
            {
                corner = new Point(at.X + (menu.Bounds.Width - size) / 2, at.Y - size - 8);
                if (corner.Y < stage.Top) corner = new Point(at.X + menu.Bounds.Width + 8, at.Y + (menu.Bounds.Height - size) / 2);
            }
            else corner = new Point(stage.Left + 8, stage.Bottom - size - 8);
            SetMargin(_eye, new Thickness(Math.Round(Math.Max(0, corner.X)), Math.Round(Math.Max(0, corner.Y)), 0, 0));
        }
    }
    /// <summary>The stage's width before it is laid out: the middle column, capped at the 3:4 portrait stage.</summary>
    private double StageWidth => Stage is { Bounds.Width: > 0 } stage ? stage.Bounds.Width
        : Math.Max(240, Math.Min(Bounds.Width - (Bounds.Width >= WideWidth ? 2 * DockWidth : 0), Bounds.Height * .75));
    private static void SetMargin(Control control, Thickness margin) { if (control.Margin != margin) control.Margin = margin; }

    /// <summary>The eligible cards and empty slots in the choice layer's coordinates, a little larger than the cards for their glow.</summary>
    private IEnumerable<Rect> EligibleRects()
    {
        if (_choiceLayer == null || Stage == null) yield break;
        bool targeting = _choiceDraft == null && _session?.IsTargeting == true;
        ClientPerf.Walk("eligible-rects");
        foreach (var tile in this.GetVisualDescendants().OfType<CardTile>())
        {
            if (tile.Kind == TargetKind.ParkedCard || !tile.IsEffectivelyVisible || _choiceLayer.IsVisualAncestorOf(tile)) continue;
            bool eligible = targeting ? !_session!.Targets(tile.Card.InstanceId, null).IsEmpty : _choiceTargets.Contains(tile.Card.InstanceId);
            if (eligible && tile.TranslatePoint(default, _choiceLayer) is { } at) yield return new Rect(at, tile.Bounds.Size).Inflate(7);
        }
        if (!targeting || Stage.TranslatePoint(default, _choiceLayer) is not { } origin) yield break;
        foreach (var target in Stage.TargetSnapshot.Where(t => t.EmptyBench && !_session!.Targets(t.CardId, t.EmptyBenchNumber).IsEmpty))
            yield return target.Bounds.Translate(origin).Inflate(7);
    }

    /// <summary>
    /// The glow on each card: during a choice the eligible cards glow with the corner dot and picked ones with the stronger ring only;
    /// otherwise offered cards and targets as before. Nothing glows while input is not admitted.
    /// </summary>
    private void ApplyTileCues(bool admitted)
    {
        bool choosing = (_choiceDraft != null || _opening != null) && _session?.Peeking != true;
        ClientPerf.Walk("tile-cues");
        var placed = choosing && _opening != null ? OpeningPlaced() : null;
        foreach (var tile in this.GetVisualDescendants().OfType<CardTile>())
        {
            string id = tile.Card.InstanceId;
            if (choosing)
            {
                bool eligible = (admitted || _session == null) && _choiceTargets.Contains(id) && tile.Kind != TargetKind.ParkedCard;
                bool picked = eligible && (placed != null ? placed.IsPlaced(id) : _choiceDraft!.Entries.Any(e => e.CardId == id && _choiceDraft.IsSelected(e.Id)));
                tile.SetAvailability(eligible && !picked, picked, eligible && !picked);
                continue;
            }
            if (_session == null) { tile.SetAvailability(false, false, false); continue; }
            bool offered = admitted && _model?.Decision?.Actions.Any(a => a.HandCardId == id || a.SourceCardId == id) == true;
            bool target = admitted && _session.IsTargeting && !_session.Targets(id, null).IsEmpty;
            tile.SetAvailability(offered, _session.TargetingCard == id, target);
        }
    }

    /// <summary>
    /// The right panel's text version of the pending choice: the prompt, the count, and one button per answer, picking the same way
    /// the table does. Remaining moves are locked while it waits.
    /// </summary>
    private Control ChoiceTextList(BattlefieldPresentation model, ChoicePresentation choice)
    {
        if (!ChoiceDraft.IsSupported(choice))
        {
            var notice = SceneText.Prose(SceneText.T(_spanish, "choice-unsupported"), 13 * _textScale);
            notice.TextWrapping = TextWrapping.Wrap; notice.TextTrimming = TextTrimming.None;
            return new Border { Name = "choice_text_unsupported", Child = notice, Padding = new Thickness(10), CornerRadius = new CornerRadius(10),
                Background = ClientTheme.Brush("slot"), BorderBrush = ClientTheme.Brush("danger"), BorderThickness = new Thickness(2) };
        }
        var draft = ChoiceDraft.Of(choice, _session);
        var stamp = DisplayStamp.Of(model);
        var layout = ChoiceDraft.Classify(model, choice);
        var token = _scene.Token;
        var box = new StackPanel { Spacing = 8 };
        box.Children.Add(SceneText.Name(SceneText.T(_spanish, "choice-prompt").ToUpperInvariant(), 12 * _textScale));
        var prompt = SceneText.Name(choice.Prompt ?? model.Decision!.Prompt, 14 * _textScale); prompt.TextWrapping = TextWrapping.Wrap; prompt.TextTrimming = TextTrimming.None;
        box.Children.Add(prompt);
        if (layout != ChoiceLayout.Confirm) box.Children.Add(SceneText.Prose(draft.CountText(_spanish), 13 * _textScale));
        Panel answers = layout == ChoiceLayout.Confirm ? new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 } : new StackPanel { Spacing = 6 };
        int index = 0;
        foreach (var entry in layout == ChoiceLayout.Confirm ? draft.Entries.OrderBy(e => e.Id == "yes" ? 1 : 0) : draft.Entries.AsEnumerable())
        {
            int count = draft.CountOf(entry.Id);
            string label = entry.Label + (draft.Quantity && count > 0 ? " ×" + count.ToString(CultureInfo.InvariantCulture) : "");
            var text = SceneText.Name(label, 13 * _textScale);
            var button = new Button { Name = "choice_text_" + index++.ToString(CultureInfo.InvariantCulture), Content = text, MinHeight = 44, CornerRadius = new CornerRadius(8),
                BorderBrush = ClientTheme.Brush(count > 0 ? "offer" : "ink"), BorderThickness = new Thickness(2),
                HorizontalAlignment = layout == ChoiceLayout.Confirm ? HorizontalAlignment.Left : HorizontalAlignment.Stretch,
                HorizontalContentAlignment = layout == ChoiceLayout.Confirm ? HorizontalAlignment.Center : HorizontalAlignment.Left, MinWidth = layout == ChoiceLayout.Confirm ? 88 : 0 };
            if (layout == ChoiceLayout.Confirm && entry.Id == "yes") ClientTheme.Affirm(button);
            button.IsEnabled = _session?.CanAdmit(stamp) == true;
            _scene.AddAdmission(() => button.IsEnabled = _session?.CanAdmit(stamp) == true);
            bool resolve = layout == ChoiceLayout.Confirm || layout == ChoiceLayout.Board && draft.ResolvesOnPick && count == 0;
            button.Click += (_, _) =>
            {
                if (!token.IsLive) return;
                if (layout == ChoiceLayout.Confirm) EditChoice(d => { d.Clear(); d.Toggle(entry.Id); }, true);
                else EditChoice(d => { if (d.Quantity) d.Step(entry.Id, 1); else d.Toggle(entry.Id); }, resolve);
            };
            answers.Children.Add(button);
        }
        box.Children.Add(answers);
        if (layout != ChoiceLayout.Confirm && !(layout == ChoiceLayout.Board && draft.ResolvesOnPick))
        {
            var ok = OkButton(stamp); ok.Name = "choice_text_ok"; ok.Width = double.NaN; ok.HorizontalAlignment = HorizontalAlignment.Stretch;
            box.Children.Add(ok);
        }
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new Border { Name = "choice_text_list", Child = box, Padding = new Thickness(10), CornerRadius = new CornerRadius(10),
            Background = ClientTheme.Brush("slot"), BorderBrush = ClientTheme.Brush("offer"), BorderThickness = new Thickness(2) });
        panel.Children.Add(SceneText.Name(SceneText.T(_spanish, "remaining-moves").ToUpperInvariant(), 12 * _textScale));
        panel.Children.Add(SceneText.Prose(SceneText.T(_spanish, "moves-locked"), 13 * _textScale));
        return panel;
    }
}
