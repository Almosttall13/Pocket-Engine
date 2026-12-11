using System.Collections.Immutable;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The opening placement at the start of a match: the player chooses their Active Pokémon and up to the ruleset's Bench size from
/// the cards the engine names as candidates (the Basics in the opening hand). It is drawn like a hand pick: the hand opens, the
/// candidates glow, and a tray over the board holds an Active slot and one slot per Bench place. Tapping a candidate fills the
/// Active slot first and then the Bench; dragging one onto a slot puts it there; tapping a filled slot takes the card back. Ready
/// sends the placement once the engine has validated it. Nothing here knows a card: the candidates and the Bench size are the
/// engine's.
/// </summary>
public sealed partial class BattlefieldView
{
    private OpeningPresentation? _opening;
    /// <summary>True while the opening placement is drawn.</summary>
    public bool OpeningShown => _opening != null;
    /// <summary>The player's opening placement waiting on this table, when it shows one.</summary>
    private OpeningPresentation? PendingOpening => _session?.Started == true ? Presentation?.Decision?.Opening : null;

    private (string Active, ImmutableArray<string> Bench) OpeningPlaced()
    {
        var draft = _session?.OpeningDraft;
        return (draft?.ActiveId ?? "", draft == null || draft.BenchIds.IsDefault ? [] : draft.BenchIds);
    }

    private bool OpeningPicked(string id)
    {
        var (active, bench) = OpeningPlaced();
        return active == id || bench.Contains(id);
    }

    private void ShowOpening(BattlefieldPresentation model, OpeningPresentation opening)
    {
        _opening = opening; _choiceLayout = ChoiceLayout.Hand;
        foreach (var card in opening.Candidates) _choiceTargets.Add(card.InstanceId);
        _handExpanded = true; ShowHandExpansion();
        // The prompt goes in the tray, not over the table, and the tray sits just above the hand: the opponent's half stays in view,
        // with its face-down board and Ready mark while you place.
        AddSpotlight();
        _choiceLayer!.Children.Add(_handTray = OpeningTray(opening, model.Decision!.Prompt, DisplayStamp.Of(model)));
    }

    /// <summary>The tray: the prompt, "Active" over one slot, "Bench" over the Bench slots, the engine's validation message, then the menu and Ready.</summary>
    private Control OpeningTray(OpeningPresentation opening, string prompt, DisplayStamp stamp)
    {
        var (active, bench) = OpeningPlaced();
        var cards = opening.Candidates.ToDictionary(c => c.InstanceId, StringComparer.Ordinal);
        int places = Math.Max(0, opening.BenchLimit);
        double width = Math.Min(80 * Math.Min(_textScale, 1.2), (StageWidth - 48) / (places + 1) - 6);
        double height = width * 1.38;
        Control Slot(string name, string label, string? id)
        {
            var slot = ChoiceSurfaces.Slot(label, id != null && cards.TryGetValue(id, out var card) ? PlacedFace(card) : null, width, height, _textScale);
            slot.Name = name;
            return slot;
        }
        Control Group(string caption, params Control[] slots)
        {
            var text = SceneText.Name(caption.ToUpperInvariant(), 11 * _textScale); text.HorizontalAlignment = HorizontalAlignment.Center;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center };
            foreach (var slot in slots) row.Children.Add(slot);
            return new StackPanel { Spacing = 4, Children = { text, row } };
        }
        var groups = new StackPanel { Name = "opening_slots", Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center };
        groups.Children.Add(Group(SceneText.T(_spanish, "active"), Slot("opening_slot_active", SceneText.T(_spanish, "active"), active.Length > 0 ? active : null)));
        if (places > 0)
            groups.Children.Add(Group(SceneText.T(_spanish, "bench"), [.. Enumerable.Range(0, places).Select(i =>
                Slot("opening_slot_bench_" + (i + 1).ToString(CultureInfo.InvariantCulture), (i + 1).ToString(CultureInfo.InvariantCulture), i < bench.Length ? bench[i] : null))]));
        var content = new StackPanel { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(8, 14) };
        var heading = SceneText.Prose(prompt, 15 * _textScale);
        heading.Name = "opening_prompt"; heading.TextAlignment = TextAlignment.Center; heading.HorizontalAlignment = HorizontalAlignment.Center; heading.MaxWidth = 520;
        content.Children.Add(heading);
        content.Children.Add(groups);
        AddValidation(content);
        var ready = ClientTheme.Primary(ChoiceSurfaces.Pill("submit_opening", SceneText.T(_spanish, "ready"), _textScale, 200));
        ready.Classes.Remove("pill");
        ready.IsEnabled = false;
        _admissions.Add(() => ready.IsEnabled = _session?.CanAdmit(stamp) == true && _session.OpeningDraft != null && _session.Controller.Interaction.CanSubmit);
        long generation = _generation;
        ready.Click += (_, _) => { if (_session != null && generation == _generation) RunFlow(() => _session.SubmitOpeningAsync(stamp)); };
        // The tray covers the board's menu button while you place, so the tray carries its own: Menu, New match and Concede stay in reach.
        var menu = ClientTheme.Menu(new Button { Name = "opening_menu", Content = SceneText.Name("≡", 20 * _textScale), MinWidth = 48, MinHeight = 48,
            Padding = new Thickness(6), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center });
        global::Avalonia.Automation.AutomationProperties.SetName(menu, SceneText.T(_spanish, "menu"));
        menu.Click += (_, _) => { if (generation == _generation) OpenDrawer(DrawerMenu); };
        content.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, Children = { menu, ready } });
        return new Border { Name = "opening_tray", Background = ClientTheme.Brush("tray"), Child = content, VerticalAlignment = VerticalAlignment.Top };

        Control PlacedFace(CardPresentation card)
        {
            long generation = _generation;
            var holder = new Border { Background = Brushes.Transparent, Name = "opening_slot_card" };
            holder.Child = new CardFace(card, CardFace.HandTier(card), _spanish, _textScale, Artwork, _scenes!.Artwork.GetValueOrDefault(card.ArtworkKey),
                () => _attached && generation == _generation, ArtworkPriority.Hand);
            // Tapping a placed card takes it back to the hand.
            holder.PointerReleased += (_, e) => { if (generation == _generation) { MoveOpening(card.InstanceId, null); e.Handled = true; } };
            return holder;
        }
    }

    /// <summary>A tap on a candidate: a placed card goes back to the hand; otherwise it fills the Active slot, then the next Bench place.</summary>
    private void TapOpening(string id)
    {
        if (_opening == null) return;
        if (OpeningPicked(id)) { MoveOpening(id, null); return; }
        MoveOpening(id, OpeningPlaced().Active.Length == 0 ? "active" : "bench");
    }

    /// <summary>A card dropped on the tray: on the Active slot it becomes the Active (any card there goes back to the hand), on a Bench slot it joins the Bench.</summary>
    private void DropOpening(string id, string? slot)
    {
        if (slot == "opening_slot_active") MoveOpening(id, "active");
        else if (slot?.StartsWith("opening_slot_bench_", StringComparison.Ordinal) == true) MoveOpening(id, "bench");
        else if (!OpeningPicked(id)) TapOpening(id);
    }

    /// <summary>Moves a candidate to "active", "bench", or (null) back to the hand, and has the engine validate the new placement.</summary>
    private void MoveOpening(string id, string? to)
    {
        if (_opening is not { } opening || _session == null || _model == null) return;
        var stamp = DisplayStamp.Of(_model);
        if (!_session.CanAdmit(stamp)) return;
        var (active, bench) = OpeningPlaced();
        if (to == "bench" && !bench.Contains(id) && bench.Length >= opening.BenchLimit) return; // the Bench is full: nothing moves
        if (active == id) active = "";
        bench = bench.Remove(id);
        if (to == "active") active = id;
        else if (to == "bench") bench = bench.Add(id);
        RunFlow(() => _session.EditOpeningAsync(stamp, new PlaceOpeningIntent(active, bench)));
    }
}
