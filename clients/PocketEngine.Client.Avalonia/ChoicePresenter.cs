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
/// The choice treatments on the table (Milestone 4 B4; scene spec §12; boards C2, G1, G2, G3) and the opening placement. A pending choice is
/// drawn on the board, not in a modal panel: a white banner pill states it, the board is dimmed except for the eligible cards, which glow,
/// and a round eye button hides it all to look at the board. Hand picks add a tray of numbered slots over the board, list picks a
/// full-height tray, and a confirmation asks No or Yes under the banner. The right panel keeps a text list of the same answers for keyboards
/// and screen readers (<see cref="ChoiceAnswers"/>). The opening placement is drawn like a hand pick: the hand opens, the candidates glow, and a tray holds an Active slot
/// and one slot per Bench place. The presenter draws into its own layer and redraws it only when what it shows has changed.
/// </summary>
internal sealed class ChoicePresenter
{
    private readonly TableContext _table;
    private Path? _spotlight;
    private string _spotlightKey = "";
    private Control? _banner, _eye, _handTray;
    private ChoiceLayout? _choiceLayout;
    private readonly HashSet<string> _choiceTargets = new(StringComparer.Ordinal);
    private ChoiceDraft? _choiceDraft;
    /// <summary>A pick that answers the choice once the engine has validated it: the choice and the picks it waits for.</summary>
    private (string Context, string Picks)? _autoSubmit;
    private OpeningPresentation? _opening;
    private Button? _readyButton;
    /// <summary>What the layer was last drawn from; the same key draws nothing again.</summary>
    private string? _drawn;
    /// <summary>List-pick candidates, registered with the table's tiles while they are drawn.</summary>
    private readonly List<CardTile> _candidates = [];

    public ChoicePresenter(TableContext table)
    {
        _table = table; Fit = new StageFit(table); Answers = new ChoiceAnswers(table);
        // The choice treatments draw over the board and the hand, under previews, the drag ghost, the parked card and the overlay.
        Layer = new Grid { Name = "choice_layer" };
        Grid.SetRowSpan(Layer, 2);
    }

    public Grid Layer { get; }
    /// <summary>True while the pending choice is one the table cannot answer (INT-15, OFR-14): it is stated, never edited or submitted.</summary>
    public bool Unsupported { get; private set; }
    /// <summary>The treatment the pending choice is drawn with, or null when there is none.</summary>
    public ChoiceLayout? Shown => _choiceLayout;
    /// <summary>True while the opening placement is drawn.</summary>
    public bool OpeningShown => _opening != null;
    /// <summary>The opening tray's Ready while it is drawn.</summary>
    public Button? ReadyButton => _opening != null ? _readyButton : null;
    /// <summary>The sizes in the layer that follow the stage's width, also while the window is resized.</summary>
    public StageFit Fit { get; }
    /// <summary>The choice's draft while one is drawn.</summary>
    public ChoiceDraft? Draft => _choiceDraft;
    /// <summary>Whether the card is one the pending choice or the opening can pick.</summary>
    public bool IsCandidate(string card) => _choiceTargets.Contains(card);
    /// <summary>The confirmation and the right panel's text list of answers.</summary>
    public ChoiceAnswers Answers { get; }
    /// <summary>The list-pick candidates drawn now.</summary>
    public IReadOnlyList<CardTile> Candidates => _candidates;
    /// <summary>The engine choice waiting on this player, when the table shows one.</summary>
    public ChoicePresentation? PendingChoice => _table.Session == null || _table.Session.Started ? _table.Presentation?.Decision?.Choice : null;
    /// <summary>The player's opening placement waiting on this table, when it shows one.</summary>
    public OpeningPresentation? PendingOpening => _table.Started ? _table.Presentation?.Decision?.Opening : null;

    /// <summary>Forgets what was drawn, so the next <see cref="Show"/> draws (a full build, or the layer was cleared).</summary>
    public void Invalidate() => _drawn = null;

    /// <summary>
    /// Draws the pending choice, targeting or opening placement, when what it depends on has changed since it was last drawn: the publication,
    /// the session's draft and validation, targeting, peeking, busy and the carry. A finished match draws nothing here (the result is feedback).
    /// </summary>
    public void Show()
    {
        if (_table.Presentation is not { } model || _table.Scenes == null) return;
        var session = _table.Session;
        string key = string.Join("|", _table.Stamp?.ToString() ?? "preview", _table.Spanish, _table.TextScale, session?.Started, session?.Busy, session?.IsTargeting,
            session?.TargetingCard, session?.Peeking, session?.CanSubmit, session?.ValidationTextIn(_table.Spanish), _table.Interaction.CarryingPlay,
            DraftKey(session));
        if (key == _drawn) return;
        _drawn = key;
        _table.ClearAdmissions(this);
        Layer.Children.Clear(); Fit.Clear();
        _spotlight = null; _spotlightKey = ""; _banner = null; _eye = null; _handTray = null; _choiceLayout = null; _choiceDraft = null; _opening = null; _readyButton = null;
        _choiceTargets.Clear(); Unsupported = false; _table.Interaction.ClearPickSlots();
        _candidates.Clear();
        var choice = PendingChoice;
        bool targeting = session?.Started == true && session.IsTargeting && choice == null;
        if (model.Result != null && (session == null || session.Started)) return;
        if (choice == null && !targeting && PendingOpening == null) return;
        if (session?.Peeking == true) { AddEye(true); return; }
        if (PendingOpening is { } opening && !targeting) { ShowOpening(model, opening); return; } // nothing on the board to look at yet: no eye
        if (targeting)
        {
            // C2 with a parked card: the card waits at the left edge and the issued targets glow.
            _choiceLayout = ChoiceLayout.Board;
            AddSpotlight();
            // A held card that plays on the play zone has nothing to aim at (the zone is the whole prompt), and a play already on its
            // way to the engine needs no prompt either.
            if (_table.Interaction.CarryingPlay || session?.Busy == true) return;
            AddBanner(_table.T("status-choose-target")); AddEye(false);
            return;
        }
        if (!ChoiceDraft.IsSupported(choice))
        {
            // Unknown or malformed: say so and leave the board undimmed, so every card can still be inspected. No answer is drafted.
            Unsupported = true;
            AddBanner(_table.T("choice-unsupported"));
            _banner!.IsHitTestVisible = false; // taps reach the cards under it
            return;
        }
        var draft = _choiceDraft = ChoiceDraft.Of(choice!, session);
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
                _table.Table.ExpandHand(true);
                AddSpotlight(); AddBanner(prompt);
                Layer.Children.Add(_handTray = HandTray(draft, stamp));
                break;
            case ChoiceLayout.List:
                Layer.Children.Add(ListTray(draft, prompt, stamp));
                break;
            case ChoiceLayout.Confirm:
                Layer.Children.Add(Answers.Confirm(draft, prompt, this));
                break;
        }
        AddEye(false);
    }

    /// <summary>The session's draft of the pending choice or opening placement, as text, so an edit draws the layer again.</summary>
    private string DraftKey(ClientSession? session)
    {
        if (PendingOpening is { } opening)
        {
            var placed = OpeningDraft.Of(opening, session);
            return placed.Active + ">" + string.Join(",", placed.Bench);
        }
        return PendingChoice is { } choice && ChoiceDraft.IsSupported(choice) ? Picks(ChoiceDraft.Of(choice, session)) : "";
    }

    /// <summary>
    /// The table was laid out and admission for the publication on screen is known: the dim, banner, tray and eye are placed, the glows put on
    /// the admitted state, and a waiting single pick is sent once the engine has validated it.
    /// </summary>
    public void Admitted(bool admitted)
    {
        ApplyTileCues(admitted);
        Position();
        ResolvePendingPick(admitted);
    }

    /// <summary>
    /// Changes the pending choice's draft through the engine. With <paramref name="resolve"/> the choice is answered as soon as the
    /// engine has validated the new draft: a single target tapped on the board, or Yes or No.
    /// </summary>
    public void EditChoice(Action<ChoiceDraft> change, bool resolve = false)
    {
        if (_table.Session == null || _table.Model is not { Decision.Choice: { } choice } model || !ChoiceDraft.IsSupported(choice)) return;
        var stamp = DisplayStamp.Of(model);
        if (!_table.Session.CanAdmit(stamp)) return;
        var draft = ChoiceDraft.Of(choice, _table.Session);
        change(draft);
        _autoSubmit = resolve ? (choice.ContextId, Picks(draft)) : null;
        _table.Run(IntentKind.EditChoice, () => _table.Session.EditChoiceAsync(stamp, draft.Answer()));
    }
    private static string Picks(ChoiceDraft draft) => string.Join("\u001f", draft.Picked.Select(e => e.Id + "×" + draft.CountOf(e.Id)));
    /// <summary>Sends a waiting single pick once its draft is the session's validated draft.</summary>
    private void ResolvePendingPick(bool admitted)
    {
        if (_autoSubmit is not { } pending || _table.Session == null || _table.Model == null) return;
        if (_table.Model.Decision?.Choice is not { } choice || choice.ContextId != pending.Context || !ChoiceDraft.IsSupported(choice)) { _autoSubmit = null; return; }
        if (!admitted || Picks(ChoiceDraft.Of(choice, _table.Session)) != pending.Picks) return;
        _autoSubmit = null;
        if (_table.Session.CanSubmit) { var stamp = DisplayStamp.Of(_table.Model); _table.Run(IntentKind.SubmitChoice, () => _table.Session.SubmitChoiceAsync(stamp)); }
    }

    /// <summary>OK for the pending choice: enabled while the stamp is admitted and the session's draft can be submitted.</summary>
    public Button OkButton(DisplayStamp stamp, object? owner = null)
    {
        var ok = ClientTheme.Primary(ChoiceSurfaces.Pill("submit_choice", _table.T("ok"), _table.TextScale, 200));
        ok.Classes.Remove("pill");
        ok.IsEnabled = false;
        _table.AddAdmission(owner ?? this, () => ok.IsEnabled = _table.Admits(stamp) && _table.Session?.CanSubmit == true);
        var token = _table.Token;
        ok.Click += (_, _) => { if (_table.Session != null && token.IsLive) _table.Run(IntentKind.SubmitChoice, () => _table.Session.SubmitChoiceAsync(stamp)); };
        return ok;
    }

    private void AddBanner(string text, Control? below = null)
    {
        var banner = ChoiceSurfaces.Banner(text, _table.TextScale);
        if (below == null) { banner.MaxWidth = 560; _banner = banner; }
        else
        {
            var group = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, MaxWidth = 560,
                Children = { banner, below } };
            _banner = group;
        }
        Layer.Children.Add(_banner);
    }

    private void AddSpotlight()
    {
        // The dim covers the whole table with a hole round each eligible card, so those cards stay bright and tappable.
        _spotlight = new Path { Fill = ClientTheme.Brush("scrimLight"), IsHitTestVisible = false, Name = "choice_dim" };
        Layer.Children.Insert(0, _spotlight);
    }

    private void AddEye(bool hidden)
    {
        var eye = ChoiceSurfaces.Eye(hidden, _table.Spanish, 48);
        var token = _table.Token;
        eye.Click += (_, _) => { if (_table.Session != null && token.IsLive) _table.Session.Peek(!hidden); };
        _eye = eye; Layer.Children.Add(eye);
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
        _table.Interaction.RegisterPickSlot(row, PickSlotKind.ChoiceRow);
        int shown = Math.Clamp(draft.Choice.MaxCount, 1, 6);
        var picked = draft.Picked.ToArray();
        for (int i = 0; i < shown; i++)
        {
            Control? face = null;
            if (i < picked.Length)
            {
                var entry = picked[i];
                var token = _table.Token;
                var holder = new Border { Background = Brushes.Transparent, Name = "choice_slot_card" };
                holder.Child = entry.Card != null
                    ? new CardFace(entry.Card, CardFace.HandTier(entry.Card), _table.Spanish, _table.TextScale, _table.Artwork, _table.Art(entry.Card),
                        () => token.IsLive, ArtworkPriority.Hand)
                    : new Border { Background = ClientTheme.Brush("banner"), CornerRadius = new CornerRadius(8), Padding = new Thickness(4), Child = SceneText.Prose(entry.Label, 12 * _table.TextScale) };
                // Tapping the pick takes it back (the table's input reads the typed target).
                InputTargets.Set(holder, new InputTarget(TargetKind.ChoiceSlotCard, entry.CardId, Entry: entry.Id));
                face = holder;
            }
            var slot = ChoiceSurfaces.Slot(i + 1, face);
            Fit.Add(stage => ChoiceSurfaces.SizeSlot(slot, Math.Min(maxWidth * Math.Min(_table.TextScale, 1.2), (stage - 40) / shown - 4), _table.TextScale));
            _table.Interaction.RegisterPickSlot(slot, PickSlotKind.ChoiceSlot, i + 1);
            row.Children.Add(slot);
        }
        if (draft.Choice.MaxCount > shown)
            row.Children.Add(SceneText.Number(draft.Count.ToString(CultureInfo.InvariantCulture) + " / " + draft.Choice.MaxCount.ToString(CultureInfo.InvariantCulture), 16 * _table.TextScale));
        return row;
    }

    private void AddValidation(Panel panel)
    {
        if (_table.Session?.ValidationTextIn(_table.Spanish) is { Length: > 0 } text)
        {
            var line = SceneText.Prose(text, 13 * _table.TextScale); line.TextAlignment = TextAlignment.Center; line.HorizontalAlignment = HorizontalAlignment.Center;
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
        var banner = ChoiceSurfaces.Banner(prompt, _table.TextScale); banner.MaxWidth = 520;
        grid.Children.Add(banner);
        bool cards = !draft.Quantity && draft.Entries.Any(e => e.Card != null);
        var header = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
        if (cards) header.Children.Add(Slots(draft, 96));
        else header.Children.Add(ChoiceSurfaces.Centered(SceneText.Prose(draft.CountText(_table.Spanish), 14 * _table.TextScale)));
        if (draft.Choice.Kind == ChoiceKindView.Order) header.Children.Add(ChoiceSurfaces.Centered(SceneText.Prose(_table.T("choice-order-help"), 13 * _table.TextScale)));
        Grid.SetRow(header, 1); grid.Children.Add(header);
        var token = _table.Token;
        bool Authorized() => token.IsLive;
        Panel body;
        if (cards)
        {
            // Three candidates across on a phone; each a Mini card the width of a slot or a little more.
            var wrap = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, ItemSpacing = 12, LineSpacing = 12 };
            foreach (var entry in draft.Entries)
            {
                if (entry.Card is not { } card) continue;
                // Tapping a candidate picks it; holding it shows it whole; dragging it to a slot picks it too (the table's input).
                var tile = new CardTile(card, true, _table.TextScale, _table.Artwork, _table.Art(card), Authorized, _table.Spanish)
                    { Kind = TargetKind.CandidateCard };
                Fit.Add(stage => { tile.Width = Math.Clamp((stage - 80) / 3, 72, 150); tile.Height = tile.Width * 1.38; });
                tile.Name = "choice_candidate_" + tile.Name;
                _candidates.Add(tile);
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
                    + entry.Label, 15 * _table.TextScale);
                var pick = new Button { Name = "choice_option_" + index++.ToString(CultureInfo.InvariantCulture), Content = label, MinHeight = 48,
                    HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(16, 4) };
                pick.Classes.Add("pill");
                if (count > 0) { pick.BorderBrush = ClientTheme.Brush("offer"); pick.BorderThickness = new Thickness(3); }
                _table.AddAdmission(this, () => pick.IsEnabled = _table.Admits(stamp));
                pick.Click += (_, _) => { if (Authorized()) EditChoice(d => { if (d.Quantity) d.Step(entry.Id, 1); else d.Toggle(entry.Id); }); };
                row.Children.Add(pick);
                if (draft.Quantity && count > 0)
                {
                    var stepper = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
                    stepper.Children.Add(SceneText.Number("×" + count.ToString(CultureInfo.InvariantCulture), 18 * _table.TextScale));
                    var less = new Button { Content = SceneText.Number("−", 18 * _table.TextScale), MinHeight = 48, MinWidth = 48 };
                    less.Classes.Add("pill");
                    _table.AddAdmission(this, () => less.IsEnabled = _table.Admits(stamp));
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
            var none = new Button { Content = SceneText.Prose(_table.T("select-none"), 14 * _table.TextScale), MinHeight = 48, HorizontalAlignment = HorizontalAlignment.Center };
            none.Classes.Add("pill");
            _table.AddAdmission(this, () => none.IsEnabled = _table.Admits(stamp));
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
                GradientStops = { new GradientStop(Color.Parse("#E6E5F4"), 0), new GradientStop(ChoiceSurfaces.Opaque(ClientTheme.ColorOf("tray")), 1) },
            },
        };
    }

    /// <summary>
    /// Places what the choice draws over the stage once it is laid out: the dim's holes round the eligible cards, the banner in the
    /// first band of the board that holds no eligible card, the hand tray between the board's middle and the hand, and the eye
    /// button just above the menu button.
    /// </summary>
    public void Position()
    {
        if (_table.Table.Stage is not { } stageControl || Layer.Children.Count == 0) return;
        var origin = stageControl.TranslatePoint(default, Layer);
        if (origin == null) return;
        var stage = new Rect(origin.Value, stageControl.Bounds.Size);
        var holes = EligibleRects().ToArray();
        if (_spotlight != null)
        {
            var size = Layer.Bounds.Size;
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
            ChoiceSurfaces.SetMargin(_banner, new Thickness(12, Math.Round(top), 12, 0));
        }
        if (_handTray != null)
        {
            double height = _handTray.Bounds.Height;
            double handTop = _table.Table.HandArea?.TranslatePoint(default, Layer)?.Y ?? stage.Bottom;
            double lowest = Math.Max(stage.Top, Math.Min(stage.Bottom, handTop) - height);
            // The opening tray sits on the hand, leaving the opponent's half (its face-down board) in view.
            double top = _opening != null ? lowest : Math.Clamp(stage.Top + stage.Height * .58 - height / 2, stage.Top, lowest);
            ChoiceSurfaces.SetMargin(_handTray, new Thickness(0, Math.Round(top), 0, 0));
        }
        if (_eye != null)
        {
            double size = _eye.Bounds.Width > 0 ? _eye.Bounds.Width : 48;
            Point corner;
            // In the list tray the board is covered: the eye sits at the lower left, level with OK (G3).
            if (_choiceLayout == ChoiceLayout.List && _choiceDraft != null && _table.Session?.Peeking != true)
                corner = new Point(stage.Left + 12, Layer.Bounds.Height - 12 - 24 - size / 2);
            else if (stageControl.MenuButton is { IsEffectivelyVisible: true } menu && menu.TranslatePoint(default, Layer) is { } at)
            {
                corner = new Point(at.X + (menu.Bounds.Width - size) / 2, at.Y - size - 8);
                if (corner.Y < stage.Top) corner = new Point(at.X + menu.Bounds.Width + 8, at.Y + (menu.Bounds.Height - size) / 2);
            }
            else corner = new Point(stage.Left + 8, stage.Bottom - size - 8);
            ChoiceSurfaces.SetMargin(_eye, new Thickness(Math.Round(Math.Max(0, corner.X)), Math.Round(Math.Max(0, corner.Y)), 0, 0));
        }
    }

    /// <summary>The eligible cards and empty slots in the choice layer's coordinates, a little larger than the cards for their glow.</summary>
    private IEnumerable<Rect> EligibleRects()
    {
        if (_table.Table.Stage is not { } stage) yield break;
        var session = _table.Session;
        bool targeting = _choiceDraft == null && session?.IsTargeting == true;
        // The table's registered tiles (the stage's and the hand's), never a walk of the visual tree (Milestone 4 B4).
        foreach (var tile in _table.Table.Tiles)
        {
            if (!tile.IsEffectivelyVisible) continue;
            bool eligible = targeting ? !session!.Targets(tile.Card.InstanceId, null).IsEmpty : _choiceTargets.Contains(tile.Card.InstanceId);
            if (eligible && tile.TranslatePoint(default, Layer) is { } at) yield return new Rect(at, tile.Bounds.Size).Inflate(7);
        }
        if (!targeting || stage.TranslatePoint(default, Layer) is not { } origin) yield break;
        foreach (var target in stage.TargetSnapshot.Where(t => t.EmptyBench && !session!.Targets(t.CardId, t.EmptyBenchNumber).IsEmpty))
            yield return target.Bounds.Translate(origin).Inflate(7);
    }

    /// <summary>
    /// The glow on each card: during a choice the eligible cards glow with the corner dot and picked ones with the stronger ring only;
    /// otherwise offered cards and targets as before. Nothing glows while input is not admitted.
    /// </summary>
    public void ApplyTileCues(bool admitted)
    {
        bool choosing = (_choiceDraft != null || _opening != null) && _table.Session?.Peeking != true;
        var placed = choosing && _opening != null ? OpeningPlaced() : null;
        foreach (var tile in _table.Table.Tiles.Concat(_candidates).Concat(_table.Interaction.CueTiles))
        {
            string id = tile.Card.InstanceId;
            if (choosing)
            {
                bool eligible = (admitted || _table.Session == null) && _choiceTargets.Contains(id) && tile.Kind != TargetKind.ParkedCard;
                bool picked = eligible && (placed != null ? placed.IsPlaced(id) : _choiceDraft!.Entries.Any(e => e.CardId == id && _choiceDraft.IsSelected(e.Id)));
                tile.SetAvailability(eligible && !picked, picked, eligible && !picked);
                continue;
            }
            if (_table.Session == null) { tile.SetAvailability(false, false, false); continue; }
            bool offered = admitted && _table.Model?.Decision?.Actions.Any(a => a.HandCardId == id || a.SourceCardId == id) == true;
            bool target = admitted && _table.Session.IsTargeting && !_table.Session.Targets(id, null).IsEmpty;
            tile.SetAvailability(offered, _table.Session.TargetingCard == id, target);
        }
    }

    // ----- The opening placement -----

    private OpeningDraft OpeningPlaced() => OpeningDraft.Of(_opening!, _table.Session);

    private void ShowOpening(BattlefieldPresentation model, OpeningPresentation opening)
    {
        _opening = opening; _choiceLayout = ChoiceLayout.Hand;
        foreach (var card in opening.Candidates) _choiceTargets.Add(card.InstanceId);
        _table.Table.ExpandHand(true);
        // The prompt goes in the tray, not over the table, and the tray sits just above the hand: the opponent's half stays in view,
        // with its face-down board and Ready mark while you place.
        AddSpotlight();
        Layer.Children.Add(_handTray = OpeningTray(opening, model.Decision!.Prompt, DisplayStamp.Of(model)));
    }

    /// <summary>The tray: the prompt, "Active" over one slot, "Bench" over the Bench slots, the engine's validation message, then the menu and Ready.</summary>
    private Control OpeningTray(OpeningPresentation opening, string prompt, DisplayStamp stamp)
    {
        var placed = OpeningDraft.Of(opening, _table.Session);
        string active = placed.Active;
        var bench = placed.Bench;
        var cards = opening.Candidates.ToDictionary(c => c.InstanceId, StringComparer.Ordinal);
        int places = Math.Max(0, opening.BenchLimit);
        Control Slot(string name, PickSlotKind kind, int number, string label, string? id)
        {
            var slot = ChoiceSurfaces.Slot(label, id != null && cards.TryGetValue(id, out var card) ? PlacedFace(card) : null);
            slot.Name = name;
            Fit.Add(stage => ChoiceSurfaces.SizeSlot(slot, Math.Min(80 * Math.Min(_table.TextScale, 1.2), (stage - 48) / (places + 1) - 6), _table.TextScale));
            _table.Interaction.RegisterPickSlot(slot, kind, number);
            return slot;
        }
        Control Group(string caption, params Control[] slots)
        {
            var text = SceneText.Name(caption.ToUpperInvariant(), 11 * _table.TextScale); text.HorizontalAlignment = HorizontalAlignment.Center;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center };
            foreach (var slot in slots) row.Children.Add(slot);
            return new StackPanel { Spacing = 4, Children = { text, row } };
        }
        var groups = new StackPanel { Name = "opening_slots", Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center };
        _table.Interaction.RegisterPickSlot(groups, PickSlotKind.OpeningRow);
        groups.Children.Add(Group(_table.T("active"), Slot("opening_slot_active", PickSlotKind.OpeningActive, 0, _table.T("active"), active.Length > 0 ? active : null)));
        if (places > 0)
            groups.Children.Add(Group(_table.T("bench"), [.. Enumerable.Range(0, places).Select(i =>
                Slot("opening_slot_bench_" + (i + 1).ToString(CultureInfo.InvariantCulture), PickSlotKind.OpeningBench, i + 1, (i + 1).ToString(CultureInfo.InvariantCulture), i < bench.Length ? bench[i] : null))]));
        var content = new StackPanel { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(8, 14) };
        var heading = SceneText.Prose(prompt, 15 * _table.TextScale);
        heading.Name = "opening_prompt"; heading.TextAlignment = TextAlignment.Center; heading.HorizontalAlignment = HorizontalAlignment.Center; heading.MaxWidth = 520;
        content.Children.Add(heading);
        content.Children.Add(groups);
        AddValidation(content);
        var ready = ClientTheme.Primary(ChoiceSurfaces.Pill("submit_opening", _table.T("ready"), _table.TextScale, 200));
        ready.Classes.Remove("pill");
        ready.IsEnabled = false;
        _table.AddAdmission(this, () => ready.IsEnabled = _table.Admits(stamp) && _table.Session?.OpeningDraft != null && _table.Session.CanSubmit);
        var token = _table.Token;
        ready.Click += (_, _) => { if (_table.Session != null && token.IsLive) _table.Run(IntentKind.SubmitOpening, () => _table.Session.SubmitOpeningAsync(stamp)); };
        _readyButton = ready;
        // The tray covers the board's menu button while you place, so the tray carries its own: Menu, New match and Concede stay in reach.
        var menu = ClientTheme.Menu(new Button { Name = "opening_menu", Content = SceneText.Name("≡", 20 * _table.TextScale), MinWidth = 48, MinHeight = 48,
            Padding = new Thickness(6), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center });
        global::Avalonia.Automation.AutomationProperties.SetName(menu, _table.T("menu"));
        menu.Click += (_, _) => { if (token.IsLive) _table.Overlay.Open(DrawerKind.Menu); };
        content.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, Children = { menu, ready } });
        return new Border { Name = "opening_tray", Background = ClientTheme.Brush("tray"), Child = content, VerticalAlignment = VerticalAlignment.Top };

        Control PlacedFace(CardPresentation card)
        {
            var token = _table.Token;
            var holder = new Border { Background = Brushes.Transparent, Name = "opening_slot_card" };
            holder.Child = new CardFace(card, CardFace.HandTier(card), _table.Spanish, _table.TextScale, _table.Artwork, _table.Art(card),
                () => token.IsLive, ArtworkPriority.Hand);
            // Tapping a placed card takes it back to the hand.
            InputTargets.Set(holder, new InputTarget(TargetKind.OpeningSlotCard, card.InstanceId));
            return holder;
        }
    }

    /// <summary>A tap on a candidate: a placed card goes back to the hand; otherwise it fills the Active slot, then the next Bench place.</summary>
    public void TapOpening(string id)
    {
        if (_opening == null) return;
        MoveOpening(id, OpeningPlaced().TapTarget(id));
    }

    /// <summary>A card dropped on the tray: on the Active slot it becomes the Active (any card there goes back to the hand), on a Bench slot it joins the Bench.</summary>
    private void DropOpening(string id, PickSlotKind slot)
    {
        if (slot == PickSlotKind.OpeningActive) MoveOpening(id, OpeningPlace.Active);
        else if (slot == PickSlotKind.OpeningBench) MoveOpening(id, OpeningPlace.Bench);
        else if (_opening != null && !OpeningPlaced().IsPlaced(id)) TapOpening(id);
    }

    /// <summary>Moves a candidate to the Active, the Bench, or back to the hand, and has the engine validate the new placement.</summary>
    public void MoveOpening(string id, OpeningPlace to)
    {
        if (_opening is not { } opening || _table.Session == null || _table.Model == null) return;
        var stamp = DisplayStamp.Of(_table.Model);
        if (!_table.Session.CanAdmit(stamp)) return;
        if (OpeningDraft.Of(opening, _table.Session).Move(id, to) is { } next) _table.Run(IntentKind.EditOpening, () => _table.Session.EditOpeningAsync(stamp, next));
    }

    /// <summary>A tapped candidate: it is picked or unpicked. A single target on the board answers the choice once the engine has validated it (C2).</summary>
    public void Pick(string? id)
    {
        if (_choiceDraft is not { } draft || draft.Entries.FirstOrDefault(e => e.CardId == id) is not { } entry) return;
        bool resolve = _choiceLayout == ChoiceLayout.Board && draft.ResolvesOnPick && !draft.IsSelected(entry.Id);
        EditChoice(d => d.Toggle(entry.Id), resolve);
    }

    /// <summary>A candidate let go over the slots: a choice picks it (a single pick replaces the one before), the opening places it.</summary>
    public void Drop(CardPresentation card, PickSlot slot)
    {
        if (_opening != null) { DropOpening(card.InstanceId, slot.Kind); return; }
        if (_choiceDraft?.Entries.FirstOrDefault(e => e.CardId == card.InstanceId) is not { } entry) return;
        EditChoice(d => { if (!d.IsSelected(entry.Id) && (d.Choice.MaxCount == 1 || d.Count < d.Choice.MaxCount)) d.Toggle(entry.Id); });
    }
}
