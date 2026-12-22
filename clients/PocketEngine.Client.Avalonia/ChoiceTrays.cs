using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The trays a choice is picked in (Milestone 4 B4; boards G2 and G3): the band of numbered slots over the board for cards in the hand, and
/// the full-height list for everything else. They edit the draft through <see cref="ChoicePresenter.EditChoice"/>.
/// </summary>
internal sealed class ChoiceTrays(TableContext table)
{
    private readonly TableContext _table = table;
    /// <summary>List-pick candidates, registered with the table's tiles while they are drawn.</summary>
    private readonly List<CardTile> _candidates = [];
    /// <summary>The list-pick candidates drawn last.</summary>
    public IReadOnlyList<CardTile> Candidates => _candidates;
    /// <summary>The list is no longer drawn.</summary>
    public void Forget() => _candidates.Clear();

    /// <summary>Board G2: a band over the board with one numbered slot per card the effect needs, then OK.</summary>
    public Control Hand(ChoiceDraft draft, DisplayStamp stamp)
    {
        var content = new StackPanel { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(8, 14) };
        content.Children.Add(Slots(draft, 92));
        AddValidation(content);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center };
        var ok = _table.Choice.OkButton(stamp);
        if (ClearButton(draft, stamp) is { } none) { buttons.Children.Add(none); ok.Width = 120; }
        buttons.Children.Add(ok);
        content.Children.Add(buttons);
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
            _table.Choice.Fit.Add(stage => ChoiceSurfaces.SizeSlot(slot, Math.Min(maxWidth * Math.Min(_table.TextScale, 1.2), (stage - 40) / shown - 4), _table.TextScale));
            _table.Interaction.RegisterPickSlot(slot, PickSlotKind.ChoiceSlot, i + 1);
            row.Children.Add(slot);
        }
        if (draft.Choice.MaxCount > shown)
            row.Children.Add(SceneText.Number(draft.Count.ToString(CultureInfo.InvariantCulture) + " / " + draft.Choice.MaxCount.ToString(CultureInfo.InvariantCulture), 16 * _table.TextScale));
        return row;
    }

    public void AddValidation(Panel panel)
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
    public Control List(ChoiceDraft draft, string prompt, DisplayStamp stamp)
    {
        _candidates.Clear();
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), RowSpacing = 14, Margin = new Thickness(12, 16, 12, 12) };
        var banner = ChoiceSurfaces.Question(prompt, draft.Choice.Source, null, _table.TextScale, _table.Spanish); banner.MaxWidth = 520;
        grid.Children.Add(banner);
        bool cards = draft.ListsCards;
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
                _table.Choice.Fit.Add(stage => { tile.Width = Math.Clamp((stage - 80) / 3, 72, 150); tile.Height = tile.Width * 1.38; });
                tile.Name = "choice_candidate_" + tile.Name;
                _candidates.Add(tile);
                if (entry.Place is not { Length: > 0 } place) { wrap.Children.Add(tile); continue; }
                // A Tool says which Pokémon it is on: two copies of one Tool are different answers.
                var caption = SceneText.Prose(place, 12 * _table.TextScale); caption.Name = "choice_place";
                caption.TextAlignment = TextAlignment.Center; caption.HorizontalAlignment = HorizontalAlignment.Center; caption.MaxLines = 2;
                _table.Choice.Fit.Add(_ => caption.MaxWidth = tile.Width);
                wrap.Children.Add(new StackPanel { Spacing = 3, Children = { tile, caption } });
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
                string words = (draft.Choice.Kind == ChoiceKindView.Order && count > 0 ? (draft.Picked.ToList().FindIndex(e => e.Id == entry.Id) + 1).ToString(CultureInfo.InvariantCulture) + "  " : "") + entry.Label;
                var label = ChoiceSurfaces.WithEnergy(SceneText.Name(words, 15 * _table.TextScale), words, _table.Spanish);
                var pick = new Button { Name = "choice_option_" + index++.ToString(CultureInfo.InvariantCulture), Content = label, MinHeight = 48,
                    HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(16, 4) };
                pick.Classes.Add("pill");
                if (count > 0) { pick.BorderBrush = ClientTheme.Brush("offer"); pick.BorderThickness = new Thickness(3); }
                _table.AddAdmission(_table.Choice, () => pick.IsEnabled = _table.Admits(stamp));
                pick.Click += (_, _) => { if (Authorized()) _table.Choice.EditChoice(d => { if (d.Quantity) d.Step(entry.Id, 1); else d.Toggle(entry.Id); }); };
                row.Children.Add(pick);
                if (draft.Quantity && count > 0)
                {
                    var stepper = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
                    stepper.Children.Add(SceneText.Number("×" + count.ToString(CultureInfo.InvariantCulture), 18 * _table.TextScale));
                    var less = new Button { Content = SceneText.Number("−", 18 * _table.TextScale), MinHeight = 48, MinWidth = 48 };
                    less.Classes.Add("pill");
                    _table.AddAdmission(_table.Choice, () => less.IsEnabled = _table.Admits(stamp));
                    less.Click += (_, _) => { if (Authorized()) _table.Choice.EditChoice(d => d.Step(entry.Id, -1)); };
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
        if (ClearButton(draft, stamp) is { } none) footer.Children.Add(none);
        footer.Children.Add(_table.Choice.OkButton(stamp));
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

    /// <summary>"Select none" where the effect allows it; on the board also "Start over" once something is picked. Null when neither applies.</summary>
    public Button? ClearButton(ChoiceDraft draft, DisplayStamp stamp)
    {
        bool none = draft.Choice.MinCount == 0;
        if (!none && !(draft.OnPokemon && draft.Count > 0)) return null;
        var clear = new Button { Name = "choice_clear", Content = SceneText.Prose(_table.T(none ? "select-none" : "start-over"), 14 * _table.TextScale), MinHeight = 48, HorizontalAlignment = HorizontalAlignment.Center };
        clear.Classes.Add("pill");
        var token = _table.Token;
        _table.AddAdmission(_table.Choice, () => clear.IsEnabled = _table.Admits(stamp));
        clear.Click += (_, _) => { if (token.IsLive) _table.Choice.EditChoice(d => d.Clear()); };
        return clear;
    }
}
