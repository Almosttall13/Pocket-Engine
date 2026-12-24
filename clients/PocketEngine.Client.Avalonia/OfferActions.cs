using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The engine's offers as controls in the overlay: an inspected card's action rows (C1) and its other offers, and the chooser that asks which of
/// several offers to carry out (a retreat's destination, then its payment). Every control submits only an offer of the publication it was
/// drawn for, and only while that publication is admitted.
/// </summary>
internal sealed class OfferActions(TableContext table, OverlayHost overlay)
{
    /// <summary>The chooser's content: a retreat asks where to, then (when the engine offers more than one way to pay) which Energy to discard.</summary>
    public StackPanel Chooser(ImmutableArray<ActionPresentation> actions, DisplayStamp stamp)
    {
        var panel = new StackPanel { Spacing = 8, Margin = new Thickness(16) };
        double scale = table.TextScale;
        var token = table.Token;
        // Each step is this chooser over fewer offers, so a redraw shows the step the player is on.
        bool retreat = actions.All(a => a.Role == ActionRole.Retreat);
        var destinations = retreat ? actions.GroupBy(a => a.TargetCardId).ToArray() : [];
        if (destinations.Length > 1)
        {
            panel.Children.Add(SceneText.Name(table.T("retreat-choose-bench"), 18 * scale));
            foreach (var destination in destinations) panel.Children.Add(DestinationButton([.. destination], stamp, token));
        }
        else if (retreat)
        {
            panel.Children.Add(SceneText.Name(table.T("retreat-choose-energy"), 18 * scale));
            foreach (var action in actions) panel.Children.Add(PaymentButton(action, stamp, token));
        }
        else
        {
            panel.Children.Add(SceneText.Name(table.T("choose-an-action"), 18 * scale));
            foreach (var action in actions) panel.Children.Add(ActionButton(action, stamp, token));
        }
        var cancel = new Button { Name = "cancel_offer", Content = SceneText.Prose(table.T("cancel"), 14 * scale), MinHeight = 48 };
        cancel.Click += (_, _) => { if (table.Session is { } session) table.Run(IntentKind.CancelTargeting, session.CancelTargetAsync); overlay.Close(); };
        panel.Children.Add(cancel);
        return panel;
    }

    /// <summary>
    /// Offers for this card that are not one of its printed rows: playing it from the hand, attaching it. Attacks, abilities and
    /// retreat are the Active card's rows (C1), so they never appear here.
    /// </summary>
    public IEnumerable<Control> CardActions(CardPresentation card, SceneToken token)
    {
        if (!table.Started || table.Model is not { Decision: { } decision, IsReadOnly: false } model) yield break;
        var stamp = DisplayStamp.Of(model);
        foreach (var action in decision.Actions.Where(a => (a.HandCardId == card.InstanceId || a.SourceCardId == card.InstanceId)
            && a.Role is not (ActionRole.Retreat or ActionRole.Evolve or ActionRole.Unknown or ActionRole.Attack or ActionRole.UseAbility)))
            yield return ActionButton(action, stamp, token);
    }

    /// <summary>
    /// The C1 rows for a tapped card, or null when it opens read-only. Your Active shows every ability, every attack (its own, then any it may use from the cards
    /// it evolved from) and retreat
    /// whenever the table admits input outside a pending choice, each row usable only by a current offer bound to it; a Benched
    /// Pokémon, or the Stadium in play (whoever played it), shows its abilities, and only when one of them is offered. While a choice asks
    /// about using an Ability (Gholdengo's Luxury Coin), its Pokémon shows that Ability, which answers yes.
    /// </summary>
    public IReadOnlyList<CardActionRow>? RowsFor(CardPresentation card)
    {
        if (table.Started && table.Model is { IsReadOnly: false, Decision.Choice: { AbilityOffer: { } asked } choice } waiting && asked.CardId == card.InstanceId
            && ChoiceDraft.Classify(waiting, choice) == ChoiceLayout.Ability && table.Admits(DisplayStamp.Of(waiting)))
            return [.. card.Face!.Abilities.Where(a => a.Id == asked.RowId).Select(a => new CardActionRow("ability", a, [], Answer: ChoiceDraft.Yes))];
        if (!table.Started || table.Model is not { IsReadOnly: false, Decision: { Choice: null, Opening: null } decision } model || card.Face is not { } face
            || !table.Admits(DisplayStamp.Of(model))) return null;
        bool active = model.Player.Active.Pokemon?.InstanceId == card.InstanceId;
        bool bench = !active && (model.Player.Bench.Any(s => s.Pokemon?.InstanceId == card.InstanceId) || model.Stadium?.Card.InstanceId == card.InstanceId);
        if (!active && !bench) return null;
        var offers = decision.Actions.Where(a => a.SourceCardId == card.InstanceId).ToArray();
        ImmutableArray<ActionPresentation> Bound(CardRowPresentation row) => [.. offers.Where(a => a.DisplayRowId == row.Id)];
        var rows = new List<CardActionRow>();
        CardActionRow Row(string kind, CardRowPresentation? printed, ImmutableArray<ActionPresentation> bound) =>
            new(kind, printed, bound, bound.IsEmpty ? UnavailableReason(decision, card, printed?.Id ?? "retreat") : null,
                bound.IsEmpty && decision.Unavailable.Any(u => u.CardId == card.InstanceId && u.RowId == (printed?.Id ?? "retreat") && u.Code is "NOT_ENOUGH_ENERGY" or "RETREAT_COST"));
        foreach (var ability in face.Abilities) rows.Add(Row("ability", ability, Bound(ability)));
        if (bench) return rows.Any(r => r.Usable) ? rows : null;
        foreach (var attack in face.Attacks) rows.Add(Row("attack", attack, Bound(attack)));
        // Then the attacks it may use from the cards it evolved from (Celebi's Time Recall, Memory Light): not printed on it, but rows of the Active like its own.
        foreach (var attack in face.GrantedAttacks) rows.Add(Row("attack", attack, Bound(attack)));
        rows.Add(Row("retreat", null, [.. offers.Where(a => a.Role == ActionRole.Retreat)]));
        return rows;
    }

    /// <summary>A usable row submits its one offer, or asks which when several offers perform it (a retreat's destination).</summary>
    public void BindRows(CardInspection inspection, SceneToken token)
    {
        if (table.Session == null || table.Stamp is not { } stamp) return;
        foreach (var button in inspection.ActionRows)
        {
            var row = (CardActionRow)button.Tag!;
            table.AddAdmission(overlay, () => button.IsEnabled = row.Usable && table.Admits(stamp));
            button.Click += (_, _) =>
            {
                if (!token.IsLive || table.Session is not { } session || !row.Usable || !table.Admits(stamp)) return;
                if (row.Answer is { } answer) { overlay.Submitted(); table.Choice.Resolve(answer); return; }
                if (row.Offers.Length > 1) { overlay.ShowOffers(row.Offers, stamp); return; }
                overlay.Submitted();
                table.Run(IntentKind.SubmitOffer, () => session.SubmitAsync(stamp, row.Offers[0].Id));
            };
        }
    }

    private Button Submitting(Button button, DisplayStamp stamp, SceneToken token, ActionId offer)
    {
        table.AddAdmission(overlay, () => button.IsEnabled = table.Admits(stamp));
        button.Click += (_, _) =>
        {
            if (!token.IsLive || table.Session is not { } session) return;
            overlay.Submitted();
            table.Run(IntentKind.SubmitOffer, () => session.SubmitAsync(stamp, offer));
        };
        return button;
    }

    private Button ActionButton(ActionPresentation action, DisplayStamp stamp, SceneToken token) =>
        Submitting(ClientTheme.Primary(new Button { Name = "offered_action", Content = SceneText.Prose(action.Label, 14 * table.TextScale), MinHeight = 48,
            HorizontalAlignment = HorizontalAlignment.Stretch }), stamp, token, action.Id);

    /// <summary>One Benched Pokémon a retreat can switch in: it submits its one offer, or goes on to ask which Energy pays for it.</summary>
    private Button DestinationButton(ImmutableArray<ActionPresentation> offers, DisplayStamp stamp, SceneToken token)
    {
        string? id = offers[0].TargetCardId;
        string name = table.Model?.Player.Bench.Select(slot => slot.Pokemon).FirstOrDefault(p => p?.InstanceId == id)?.Name ?? id ?? "";
        var button = ClientTheme.Primary(new Button { Name = "retreat_destination", Content = SceneText.Prose(name, 14 * table.TextScale), MinHeight = 48,
            HorizontalAlignment = HorizontalAlignment.Stretch });
        table.AddAdmission(overlay, () => button.IsEnabled = table.Admits(stamp));
        button.Click += (_, _) =>
        {
            if (!token.IsLive || table.Session is not { } session) return;
            if (offers.Length > 1) { overlay.ShowOffers(offers, stamp); return; }
            overlay.Submitted();
            table.Run(IntentKind.SubmitOffer, () => session.SubmitAsync(stamp, offers[0].Id));
        };
        return button;
    }

    /// <summary>One way to pay a retreat: the Energy it discards, drawn as icons (or "Free" when it costs nothing).</summary>
    private Button PaymentButton(ActionPresentation action, DisplayStamp stamp, SceneToken token)
    {
        double scale = table.TextScale;
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
        string label;
        if (action.EnergyToDiscard.IsEmpty) { label = table.T("retreat-free"); content.Children.Add(SceneText.Prose(label, 14 * scale)); }
        else
        {
            label = table.T("retreat-discard") + " " + string.Join(", ", action.EnergyToDiscard.Select(type => SceneText.Energy(type, table.Spanish)));
            content.Children.Add(SceneText.Prose(table.T("retreat-discard"), 14 * scale));
            foreach (var type in action.EnergyToDiscard) content.Children.Add(SemanticIcons.Energy(type, 22 * scale));
        }
        var button = ClientTheme.Primary(new Button { Name = "retreat_payment", Content = content, MinHeight = 48, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center });
        global::Avalonia.Automation.AutomationProperties.SetName(button, label);
        return Submitting(button, stamp, token, action.Id);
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
        return ClientContent.HasText(SceneText.Locale(table.Spanish), key) ? table.T(key) : why.Text;
    }
}
