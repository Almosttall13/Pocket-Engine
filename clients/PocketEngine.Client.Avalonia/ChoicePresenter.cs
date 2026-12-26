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
/// full-height tray, a confirmation asks No or Yes under the banner, and an Ability that may be used on some coins is used from its glowing card. The right panel keeps a text list of the same answers for keyboards
/// and screen readers (<see cref="ChoiceAnswers"/>). The opening placement is drawn like a hand pick: the hand opens, the candidates glow, and a tray holds an Active slot
/// and one slot per Bench place. The presenter draws into its own layer and redraws it only when what it shows has changed.
/// </summary>
internal sealed class ChoicePresenter
{
    private readonly TableContext _table;
    private Path? _spotlight;
    private string _spotlightKey = "";
    private Control? _banner, _controls, _eye, _handTray;
    private ChoiceLayout? _choiceLayout;
    private readonly HashSet<string> _choiceTargets = new(StringComparer.Ordinal);
    private ChoiceDraft? _choiceDraft;
    /// <summary>A pick that answers the choice once the engine has validated it: the choice and the picks it waits for.</summary>
    private (string Context, string Picks)? _autoSubmit;
    private OpeningPresentation? _opening;
    private Button? _readyButton;
    /// <summary>What the layer was last drawn from; the same key draws nothing again.</summary>
    private string? _drawn;

    public ChoicePresenter(TableContext table)
    {
        _table = table; Fit = new StageFit(table); Answers = new ChoiceAnswers(table); Trays = new ChoiceTrays(table); Board = new BoardPick(table);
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
    /// <summary>
    /// What is shown stays where it is, though the hand under it folds: its cards are about to leave it (<see cref="CardMotion"/>). The table around it is no longer
    /// dimmed, because the dim leaves out the cards of the hand where they were.
    /// </summary>
    public bool Held { get; set { field = value; if (_spotlight != null) _spotlight.IsVisible = !value; } }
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
    /// <summary>The hand pick's band of slots and the full-height list.</summary>
    public ChoiceTrays Trays { get; }
    /// <summary>The buttons and counts of a pick of several, or of Energy, on the board.</summary>
    private BoardPick Board { get; }
    /// <summary>The list-pick candidates drawn now.</summary>
    public IReadOnlyList<CardTile> Candidates => Trays.Candidates;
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
            session?.TargetingCard, session?.Retreating, session?.RetreatDestination, session?.Peeking, session?.CanSubmit, session?.ValidationTextIn(_table.Spanish), _table.Interaction.CarryingPlay,
            DraftKey(session));
        if (key == _drawn) return;
        _drawn = key;
        _table.ClearAdmissions(this);
        Layer.Children.Clear(); Fit.Clear();
        _spotlight = null; _spotlightKey = ""; _banner = null; _controls = null; _eye = null; _handTray = null; _choiceLayout = null; _choiceDraft = null; _opening = null; _readyButton = null;
        _choiceTargets.Clear(); Board.Clear(); Trays.Forget(); Unsupported = false; _table.Interaction.ClearPickSlots();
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
            if (session!.Retreating) AddRetreat(session, DisplayStamp.Of(model));
            else AddBanner(_table.T("status-choose-target"));
            AddEye(false);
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
        foreach (var entry in draft.Entries) if ((draft.OnPokemon ? entry.Host?.InstanceId : entry.CardId) is { } id) _choiceTargets.Add(id);
        if (layout == ChoiceLayout.Ability) _choiceTargets.Add(choice!.AbilityOffer!.CardId);
        string prompt = choice!.Prompt ?? model.Decision!.Prompt;
        var stamp = DisplayStamp.Of(model);
        switch (layout)
        {
            case ChoiceLayout.Board:
                AddSpotlight();
                if (draft.ResolvesOnPick) AddQuestion(draft, prompt);
                else AddQuestion(draft, prompt, Board.Controls(draft, stamp));
                if (draft.OnPokemon) Board.AddCounts(draft, Layer);
                break;
            case ChoiceLayout.Hand:
                _table.Table.ExpandHand(true);
                AddSpotlight(); AddQuestion(draft, prompt);
                Layer.Children.Add(_handTray = Trays.Hand(draft, stamp));
                break;
            case ChoiceLayout.List:
                Layer.Children.Add(Trays.List(draft, prompt, stamp));
                break;
            case ChoiceLayout.Ability:
                AddSpotlight(); AddQuestion(draft, prompt, Answers.Decline(draft, stamp, this));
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
        return PendingChoice is { } choice && ChoiceDraft.IsSupported(choice) && ChoiceDraft.Of(choice, session) is var draft ? Picks(draft) + "|" + Board.TypeFor(draft) : "";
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
    /// <summary>Answers a yes or no at once.</summary>
    public void Resolve(string answer) => EditChoice(d => { d.Clear(); d.Toggle(answer); }, resolve: true);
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

    private void AddBanner(string text) => AddBanner(ChoiceSurfaces.Banner(text, _table.TextScale), null);

    /// <summary>The question on the board or over the hand, with the card that asks it. A pick of several on the board has no slots, so the question counts them.</summary>
    private void AddQuestion(ChoiceDraft draft, string prompt, Control? below = null) =>
        AddBanner(ChoiceSurfaces.Question(prompt, draft.Choice.Source, draft.Choice.AbilityOffer is { } offer ? CoinText(offer) : below == null ? null : draft.CountText(_table.Spanish), _table.TextScale, _table.Spanish), below);

    /// <summary>What the coins an Ability can ignore came up as, in the words the flip itself was shown with.</summary>
    private string CoinText(AbilityOfferPresentation offer) =>
        string.Format(CultureInfo.InvariantCulture, _table.T("moment-coins"), offer.Coins.Count(heads => heads), offer.Coins.Count(heads => !heads));

    /// <summary>The banner, and what goes under it. They are placed apart (<see cref="Position"/>): where they do not fit together, the buttons go over the hand.</summary>
    private void AddBanner(Border banner, Control? below)
    {
        banner.MaxWidth = 560; _banner = banner;
        if (below != null) { below.HorizontalAlignment = HorizontalAlignment.Center; below.VerticalAlignment = VerticalAlignment.Top; Layer.Children.Add(_controls = below); }
        Layer.Children.Add(_banner);
    }

    /// <summary>A retreat asks where to; once that is chosen and more than one Energy could pay for it, a button for each way to pay, with the board still in view.</summary>
    private void AddRetreat(ClientSession session, DisplayStamp stamp)
    {
        var payments = session.RetreatPayments;
        if (payments.IsEmpty) { AddBanner(_table.T("retreat-choose-bench")); return; }
        var ways = new WrapPanel { Name = "retreat_payments", Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, ItemSpacing = 8, LineSpacing = 8 };
        var token = _table.Token;
        foreach (var payment in payments)
        {
            var icons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            foreach (var type in payment.EnergyToDiscard) icons.Children.Add(SemanticIcons.Energy(type, 28));
            var button = new Button { Name = "retreat_payment", Content = icons, MinWidth = 48, MinHeight = 48, Padding = new Thickness(10, 7), CornerRadius = new CornerRadius(24),
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
            button.Classes.Add("pill");
            global::Avalonia.Automation.AutomationProperties.SetName(button, _table.T("retreat-discard") + " " + string.Join(", ", payment.EnergyToDiscard.Select(type => SceneText.Energy(type, _table.Spanish))));
            _table.AddAdmission(this, () => button.IsEnabled = _table.Admits(stamp));
            button.Click += (_, _) => { if (token.IsLive) _table.Run(IntentKind.SubmitOffer, () => session.SubmitAsync(stamp, payment.Id)); };
            ways.Children.Add(button);
        }
        AddBanner(ChoiceSurfaces.Banner(_table.T("retreat-choose-energy"), _table.TextScale), ways);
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

    /// <summary>
    /// Places what the choice draws over the stage once it is laid out: the dim's holes round the eligible cards, the banner in the
    /// first band of the board that holds no eligible card, the hand tray between the board's middle and the hand, and the eye
    /// button just above the menu button.
    /// </summary>
    public void Position()
    {
        if (Held || _table.Table.Stage is not { } stageControl || Layer.Children.Count == 0) return;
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
            double height = _banner.Bounds.Height > 0 ? _banner.Bounds.Height : 48, buttons = _controls == null ? 0 : (_controls.Bounds.Height > 0 ? _controls.Bounds.Height : 48) + 10;
            double preferred = stage.Top + stage.Height * .17;
            bool Free(double y, double tall) => !holes.Any(r => r.Top < y + tall + 6 && r.Bottom > y - 6);
            double? Band(double tall)
            {
                if (Free(preferred, tall)) return preferred;
                for (double y = stage.Top + 8; y + tall < stage.Bottom; y += 4) if (Free(y, tall)) return y;
                return null;
            }
            // Where no band holds both, the question takes one alone and its buttons go over the hand, which has nothing to pick. With no band at all
            // (Pokémon everywhere are eligible) the question lies over some of them; it lets taps through.
            double? together = Band(height + buttons);
            double top = together ?? Band(height) ?? preferred;
            ChoiceSurfaces.SetMargin(_banner, new Thickness(12, Math.Round(top), 12, 0));
            if (_controls != null)
                ChoiceSurfaces.SetMargin(_controls, new Thickness(12, Math.Round(together != null ? top + height + 10 : Math.Max(stage.Top, Layer.Bounds.Height - buttons + 2)), 12, 0));
        }
        Board.PlaceCounts(Layer);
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
        foreach (var tile in _table.Table.Tiles.Concat(Trays.Candidates).Concat(_table.Interaction.CueTiles))
        {
            string id = tile.Card.InstanceId;
            if (choosing)
            {
                bool eligible = (admitted || _table.Session == null) && _choiceTargets.Contains(id) && tile.Kind != TargetKind.ParkedCard;
                if (eligible && _choiceDraft is { OnPokemon: true } energy)
                {
                    // A Pokémon glows while a tap on it still does something, and keeps its ring while it has a count.
                    bool counted = energy.Entries.Any(e => e.Host?.InstanceId == id && energy.IsSelected(e.Id)), open = !counted && energy.CanTap(id, Board.TypeFor(energy));
                    tile.SetAvailability(open, counted, open);
                    continue;
                }
                bool picked = eligible && (placed != null ? placed.IsPlaced(id) : _choiceDraft!.Entries.Any(e => e.CardId == id && _choiceDraft.IsSelected(e.Id)));
                tile.SetAvailability(eligible && !picked, picked, eligible && !picked);
                continue;
            }
            if (_table.Session == null) { tile.SetAvailability(false, false, false); continue; }
            bool offered = admitted && _table.Model?.Decision?.Actions.Any(a => a.HandCardId == id || a.SourceCardId == id) == true;
            bool target = admitted && _table.Session.IsTargeting && !_table.Session.Targets(id, null).IsEmpty;
            tile.SetAvailability(offered, _table.Session.TargetingCard == id || _table.Session.RetreatDestination == id, target);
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
        Trays.AddValidation(content);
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
        if (_choiceDraft is not { } draft) return;
        if (draft.OnPokemon)
        {
            var type = Board.TypeFor(draft);
            if (id == null || !draft.CanTap(id, type)) return;
            EditChoice(d => d.TapPokemon(id, type), draft.ResolvesOnPick);
            // One of each type: the next tap gives the next type.
            if (draft.Choice.Allocation is { DistinctTypes: true }) Board.NextInTurn();
            return;
        }
        if (draft.Entries.FirstOrDefault(e => e.CardId == id) is not { } entry) return;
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
