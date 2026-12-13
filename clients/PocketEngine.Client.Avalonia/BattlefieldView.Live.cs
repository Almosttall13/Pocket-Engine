using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

public sealed partial class BattlefieldView
{
    private ImmutableArray<ActionPresentation> _choosingOffers = [];
    private DisplayStamp? _offerStamp;
    private Task EndTurnAsync(DisplayStamp stamp)
    {
        if (_session is not { } session) return Task.CompletedTask;
        // Before any match, Start opens New match: you pick the decks and its Start deals. Prepared matches are under Settings > Developer.
        if (!session.Started) { OpenNewMatch(); return Task.CompletedTask; }
        var offered = _model?.Decision?.Actions.Where(a => a.Role == ActionRole.EndTurn).ToArray() ?? [];
        return offered.Length == 1 ? session.SubmitAsync(stamp, offered[0].Id) : Task.CompletedTask;
    }
    private void AddScenarios(StackPanel panel)
    {
        if (_session == null) return;
        // Every prepared match the content carries, under the ruleset its recording names. A match without a label string shows its name.
        foreach (string id in _session.Scenarios)
        {
            string key = "scenario." + id, label = ClientContent.HasText(SceneText.Locale(_spanish), key) ? SceneText.T(_spanish, key) : id;
            var button = new Button { Content = SceneText.Prose(label, 14 * _textScale), MinHeight = 48, IsEnabled = !_session.Busy, HorizontalAlignment = HorizontalAlignment.Stretch };
            var token = _scene.Token;
            button.Click += (_, _) => { if (token.IsLive) { _drawerMode = 0; RunFlow(() => _session.StartAsync(id)); } };
            panel.Children.Add(button);
        }
    }
    private void CardTap(CardPresentation card)
    {
        if (_session?.Started != true || _model == null) { Inspect(card); return; }
        var stamp = DisplayStamp.Of(_model);
        if (!_scene.Admits(stamp)) { Inspect(card); return; }
        if (_session.IsTargeting)
        {
            if (_session.Targets(card.InstanceId, null).IsEmpty) RunFlow(_session.CancelTargetAsync);
            else RunFlow(() => TargetAsync(stamp, card.InstanceId, null));
            return;
        }
        // The opening placement: tapping a candidate places it (Active first, then the Bench), or takes it back.
        if (_opening != null && _choiceTargets.Contains(card.InstanceId)) { TapOpening(card.InstanceId); return; }
        // A choice answered on the board or from the hand: tapping a glowing card picks it, or takes it back. A single target on the
        // board answers the choice as soon as the engine has validated it (C2).
        if (_choiceLayout is ChoiceLayout.Board or ChoiceLayout.Hand && _choiceDraft is { } draft && _choiceTargets.Contains(card.InstanceId))
        {
            var entry = draft.Entries.First(e => e.CardId == card.InstanceId);
            bool resolve = _choiceLayout == ChoiceLayout.Board && draft.ResolvesOnPick && !draft.IsSelected(entry.Id);
            EditChoice(d => d.Toggle(entry.Id), resolve);
            return;
        }
        if (_model.Hand.Cards.Any(c => c.InstanceId == card.InstanceId) && _model.Decision?.Actions.Any(a => a.HandCardId == card.InstanceId) == true)
        {
            bool targeted = _model.Decision.Actions.Any(a => a.HandCardId == card.InstanceId && (a.TargetCardId != null || a.TargetsEmptyBench));
            RunFlow(() => _session.SelectSourceAsync(stamp, card.InstanceId));
            if (!targeted) Inspect(card);
        }
        else Inspect(card);
    }
    private async Task TargetAsync(DisplayStamp stamp, string? card, int? empty)
    {
        if (_session is not { } session || !_scene.Admits(stamp) || !session.IsTargeting) return;
        var offers = session.Targets(card, empty);
        if (offers.Length == 0) await session.CancelTargetAsync();
        else if (offers.Length == 1) await session.SubmitAsync(stamp, offers[0].Id);
        else if (offers.Length > 1) ShowOfferChooser(offers, stamp);
    }
    internal void ShowOfferChooser(ImmutableArray<ActionPresentation> actions, DisplayStamp stamp)
    {
        if (_overlay == null) return;
        _choosingOffers = actions; _offerStamp = stamp;
        _previewLayer?.Children.Clear(); _previewCard = null;
        if (_parked != null) _parked.IsVisible = false;
        var panel = new StackPanel { Spacing = 8, Margin = new Thickness(16) };
        // A retreat asks where to, then (when the engine offers more than one way to pay) which Energy to discard. Each step is this chooser over fewer offers,
        // so a redraw shows the step the player is on.
        bool retreat = actions.All(a => a.Role == ActionRole.Retreat);
        var destinations = retreat ? actions.GroupBy(a => a.TargetCardId).ToArray() : [];
        if (destinations.Length > 1)
        {
            panel.Children.Add(SceneText.Name(SceneText.T(_spanish, "retreat-choose-bench"), 18 * _textScale));
            foreach (var destination in destinations) panel.Children.Add(DestinationButton([.. destination], stamp, _scene.Token));
        }
        else if (retreat)
        {
            panel.Children.Add(SceneText.Name(SceneText.T(_spanish, "retreat-choose-energy"), 18 * _textScale));
            foreach (var action in actions) panel.Children.Add(PaymentButton(action, stamp, _scene.Token));
        }
        else
        {
            panel.Children.Add(SceneText.Name(SceneText.T(_spanish, "choose-an-action"), 18 * _textScale));
            foreach (var action in actions) panel.Children.Add(ActionButton(action, stamp, _scene.Token));
        }
        var cancel = new Button { Name = "cancel_offer", Content = SceneText.Prose(SceneText.T(_spanish, "cancel"), 14 * _textScale), MinHeight = 48 };
        cancel.Click += (_, _) => { if (_session != null) RunFlow(_session.CancelTargetAsync); CloseOverlay(); }; panel.Children.Add(cancel);
        _overlay.Children.Clear(); _overlay.Background = ClientTheme.Brush("scrim");
        _overlay.Children.Add(new Border { Background = ClientTheme.Brush("surface"), CornerRadius = new CornerRadius(14), Margin = new Thickness(8), MaxWidth = 440, VerticalAlignment = VerticalAlignment.Center, Child = new ScrollViewer { Content = panel } }); _overlay.IsVisible = true;
    }
    /// <summary>
    /// Offers for this card that are not one of its printed rows: playing it from the hand, attaching it. Attacks, abilities and
    /// retreat are the Active card's rows (C1), so they never appear here.
    /// </summary>
    private IEnumerable<Control> CardActions(CardPresentation card, SceneToken token)
    {
        if (_session?.Started != true || _model?.Decision is not { } decision || _model.IsReadOnly) yield break;
        var stamp = DisplayStamp.Of(_model);
        foreach (var action in decision.Actions.Where(a => (a.HandCardId == card.InstanceId || a.SourceCardId == card.InstanceId)
            && a.Role is not (ActionRole.Retreat or ActionRole.Evolve or ActionRole.Unknown or ActionRole.Attack or ActionRole.UseAbility)))
            yield return ActionButton(action, stamp, token);
    }
    /// <summary>
    /// The C1 rows for a tapped card, or null when it opens read-only. Your Active shows every ability, every attack and retreat
    /// whenever the table admits input outside a pending choice, each row usable only by a current offer bound to it; a Benched
    /// Pokémon, or the Stadium in play (whoever played it), shows its abilities, and only when one of them is offered.
    /// </summary>
    private IReadOnlyList<CardActionRow>? ActionRowsFor(CardPresentation card)
    {
        if (_session?.Started != true || _model is not { IsReadOnly: false, Decision: { Choice: null, Opening: null } decision } model || card.Face is not { } face
            || !_scene.Admits(DisplayStamp.Of(model))) return null;
        bool active = model.Player.Active.Pokemon?.InstanceId == card.InstanceId;
        bool bench = !active && (model.Player.Bench.Any(s => s.Pokemon?.InstanceId == card.InstanceId) || model.Stadium?.Card.InstanceId == card.InstanceId);
        if (!active && !bench) return null;
        var offers = decision.Actions.Where(a => a.SourceCardId == card.InstanceId).ToArray();
        ImmutableArray<ActionPresentation> Bound(CardRowPresentation row) => [.. offers.Where(a => a.DisplayRowId == row.Id)];
        var rows = new List<CardActionRow>();
        CardActionRow Row(string kind, CardRowPresentation? printed, ImmutableArray<ActionPresentation> bound) =>
            new(kind, printed, bound, bound.IsEmpty ? UnavailableReason(decision, card, printed?.Id ?? "retreat") : null);
        foreach (var ability in face.Abilities) rows.Add(Row("ability", ability, Bound(ability)));
        if (bench) return rows.Any(r => r.Usable) ? rows : null;
        foreach (var attack in face.Attacks) rows.Add(Row("attack", attack, Bound(attack)));
        rows.Add(Row("retreat", null, [.. offers.Where(a => a.Role == ActionRole.Retreat)]));
        return rows;
    }
    /// <summary>A usable row submits its one offer, or asks which when several offers perform it (a retreat's destination).</summary>
    private void BindActionRows(CardInspection inspection, SceneToken token)
    {
        if (_session == null || _model == null) return;
        var stamp = DisplayStamp.Of(_model);
        foreach (var button in inspection.ActionRows)
        {
            var row = (CardActionRow)button.Tag!;
            _scene.AddAdmission(() => button.IsEnabled = row.Usable && _scene.Admits(stamp));
            button.Click += (_, _) =>
            {
                if (!token.IsLive || _session == null || !row.Usable || !_scene.Admits(stamp)) return;
                if (row.Offers.Length > 1) { ShowOfferChooser(row.Offers, stamp); return; }
                _drawerMode = 0; Inspection = null;
                RunFlow(() => _session.SubmitAsync(stamp, row.Offers[0].Id));
            };
        }
    }
    private Button ActionButton(ActionPresentation action, DisplayStamp stamp, SceneToken token)
    {
        var button = ClientTheme.Primary(new Button { Name = "offered_action", Content = SceneText.Prose(action.Label, 14 * _textScale), MinHeight = 48, HorizontalAlignment = HorizontalAlignment.Stretch });
        _scene.AddAdmission(() => button.IsEnabled = _scene.Admits(stamp));
        button.Click += (_, _) =>
        {
            if (!token.IsLive || _session == null) return;
            _drawerMode = 0; Inspection = null;
            RunFlow(() => _session.SubmitAsync(stamp, action.Id));
        };
        return button;
    }
    /// <summary>One Benched Pokémon a retreat can switch in: it submits its one offer, or goes on to ask which Energy pays for it.</summary>
    private Button DestinationButton(ImmutableArray<ActionPresentation> offers, DisplayStamp stamp, SceneToken token)
    {
        string? id = offers[0].TargetCardId;
        string name = _model?.Player.Bench.Select(slot => slot.Pokemon).FirstOrDefault(p => p?.InstanceId == id)?.Name ?? id ?? "";
        var button = ClientTheme.Primary(new Button { Name = "retreat_destination", Content = SceneText.Prose(name, 14 * _textScale), MinHeight = 48, HorizontalAlignment = HorizontalAlignment.Stretch });
        _scene.AddAdmission(() => button.IsEnabled = _scene.Admits(stamp));
        button.Click += (_, _) =>
        {
            if (!token.IsLive || _session == null) return;
            if (offers.Length > 1) { ShowOfferChooser(offers, stamp); return; }
            _drawerMode = 0; Inspection = null;
            RunFlow(() => _session.SubmitAsync(stamp, offers[0].Id));
        };
        return button;
    }
    /// <summary>One way to pay a retreat: the Energy it discards, drawn as icons (or "Free" when it costs nothing).</summary>
    private Button PaymentButton(ActionPresentation action, DisplayStamp stamp, SceneToken token)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
        string label;
        if (action.EnergyToDiscard.IsEmpty) { label = SceneText.T(_spanish, "retreat-free"); content.Children.Add(SceneText.Prose(label, 14 * _textScale)); }
        else
        {
            label = SceneText.T(_spanish, "retreat-discard") + " " + string.Join(", ", action.EnergyToDiscard.Select(type => SceneText.Energy(type, _spanish)));
            content.Children.Add(SceneText.Prose(SceneText.T(_spanish, "retreat-discard"), 14 * _textScale));
            foreach (var type in action.EnergyToDiscard) content.Children.Add(SemanticIcons.Energy(type, 22 * _textScale));
        }
        var button = ClientTheme.Primary(new Button { Name = "retreat_payment", Content = content, MinHeight = 48, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center });
        global::Avalonia.Automation.AutomationProperties.SetName(button, label);
        _scene.AddAdmission(() => button.IsEnabled = _scene.Admits(stamp));
        button.Click += (_, _) =>
        {
            if (!token.IsLive || _session == null) return;
            _drawerMode = 0; Inspection = null;
            RunFlow(() => _session.SubmitAsync(stamp, action.Id));
        };
        return button;
    }
    /// <summary>
    /// Why the engine refuses a printed row right now, in the client's words when it has them for the engine's code and the App's otherwise; null when the
    /// engine gave no reason. Asleep and Paralyzed share one code; the card's own conditions say which it is.
    /// </summary>
    private string? UnavailableReason(DecisionPresentation decision, CardPresentation card, string rowId)
    {
        if (decision.Unavailable.FirstOrDefault(u => u.CardId == card.InstanceId && u.RowId == rowId) is not { } why) return null;
        string code = why.Code == "ASLEEP_OR_PARALYZED"
            ? card.StatusConditions.Contains(StatusCondition.Paralyzed) ? "PARALYZED" : card.StatusConditions.Contains(StatusCondition.Asleep) ? "ASLEEP" : why.Code
            : why.Code;
        string key = "unavailable." + code;
        return ClientContent.HasText(SceneText.Locale(_spanish), key) ? SceneText.T(_spanish, key) : why.Text;
    }
    /// <summary>Back or Escape: one step, in the state machine's order (invariant 3). A required engine choice is never abandoned.</summary>
    private void CancelLocal()
    {
        _previewLayer?.Children.Clear(); _previewCard = null;
        switch (Scene.Back(gesture: _dragPointer != null, overlay: Inspection != null || _drawerMode > 0, choicePending: _model?.Decision?.Choice != null))
        {
            case BackStep.CancelGesture: CancelDrag(); return;
            case BackStep.CloseOverlay: CloseOverlay(); return;
            case BackStep.CancelTargeting: if (_session != null) RunFlow(_session.CancelTargetAsync); CloseOverlay(); return;
            case BackStep.LeavePeek: _session?.Peek(false); return;
            case BackStep.KeepChoice: return; // Back can only close the choice's passive inspection or local picker, handled above.
            default: CloseOverlay(); return;
        }
    }
}
