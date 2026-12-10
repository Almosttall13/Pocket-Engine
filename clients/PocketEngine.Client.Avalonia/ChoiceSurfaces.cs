using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Layout;
using Avalonia.Media;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// Where a pending choice is answered on the table (scene spec §12, boards C2 and G1 to G3). The engine's choice decides it: a
/// Confirm asks yes or no over the board, candidates that are all on the board are picked there, candidates that are all in the
/// hand are picked into a tray over the board, and anything else (a deck search, quantities, modes) opens a full-height list tray.
/// </summary>
public enum ChoiceLayout { Board, Hand, List, Confirm }

/// <summary>One answer the choice offers: an option, or a candidate that takes a quantity.</summary>
public sealed record ChoiceEntry(string Id, string Label, CardPresentation? Card, int Limit)
{
    /// <summary>The card instance this entry stands for, when it is a card.</summary>
    public string? CardId => Card?.InstanceId;
}

/// <summary>
/// The answer being built for a pending choice, read from the session's draft and turned back into a <see cref="ChoiceAnswer"/>.
/// Every surface that edits the choice (the table, the right panel's text list) goes through this, so they agree.
/// </summary>
public sealed class ChoiceDraft
{
    private readonly List<string> _selected;
    private readonly Dictionary<string, int> _quantities;
    public ChoicePresentation Choice { get; }
    public IReadOnlyList<ChoiceEntry> Entries { get; }
    /// <summary>True when each entry takes a count (Select, Distribute) rather than being picked once.</summary>
    public bool Quantity { get; }
    public ChoiceDraft(ChoicePresentation choice, ChoiceAnswer? answer)
    {
        Choice = choice;
        Quantity = choice.Kind is ChoiceKindView.Select or ChoiceKindView.Distribute;
        Entries = Quantity
            ? [.. choice.Candidates.Select(c => new ChoiceEntry(c.Id, c.Label, c.Card, c.Limit))]
            : [.. choice.Options.Select(o => new ChoiceEntry(o.Id, o.Label, o.Card, 1))];
        _selected = choice.Kind == ChoiceKindView.EnergyType
            ? answer?.EnergyOptionId is { } energy ? [energy] : []
            : answer?.InstanceIds?.ToList() ?? [];
        _quantities = (answer?.Selected ?? answer?.Allocations ?? []).ToDictionary(q => q.Id, q => q.Count, StringComparer.Ordinal);
    }
    public static ChoiceDraft Of(ChoicePresentation choice, ClientSession? session)
    {
        var answer = (session?.Controller.Interaction.Draft as AnswerChoiceIntent)?.Response;
        return new ChoiceDraft(choice, answer?.ContextId == choice.ContextId ? answer : null);
    }
    /// <summary>How many answers are picked: entries, or the sum of their counts.</summary>
    public int Count => Quantity ? _quantities.Values.Sum() : _selected.Count;
    public int CountOf(string id) => Quantity ? _quantities.GetValueOrDefault(id) : _selected.Contains(id) ? 1 : 0;
    public bool IsSelected(string id) => CountOf(id) > 0;
    /// <summary>The picked entries in the order they were picked (the slot order).</summary>
    public IEnumerable<ChoiceEntry> Picked => Quantity
        ? Entries.Where(e => _quantities.GetValueOrDefault(e.Id) > 0)
        : _selected.Select(id => Entries.FirstOrDefault(e => e.Id == id)).OfType<ChoiceEntry>();
    /// <summary>Picks an entry, or takes it back when it is already picked. A single pick replaces the previous one.</summary>
    public void Toggle(string id)
    {
        if (Quantity)
        {
            bool picked = CountOf(id) > 0;
            if (!picked && Choice.MaxCount == 1) _quantities.Clear();
            _quantities[id] = picked ? 0 : 1;
            return;
        }
        if (Choice.Kind == ChoiceKindView.EnergyType) { _selected.Clear(); _selected.Add(id); return; }
        if (_selected.Remove(id)) return;
        if (Choice.MaxCount == 1) _selected.Clear();
        _selected.Add(id);
    }
    public void Step(string id, int delta)
    {
        var entry = Entries.FirstOrDefault(e => e.Id == id);
        if (entry != null) _quantities[id] = Math.Clamp(CountOf(id) + delta, 0, entry.Limit);
    }
    public void Clear() { _selected.Clear(); _quantities.Clear(); }
    public ChoiceAnswer Answer() => Quantity
        ? Choice.Kind == ChoiceKindView.Distribute
            ? ChoiceAnswer.ForAllocations(Choice.ContextId, _quantities.Where(p => p.Value > 0).Select(p => new ChoiceQuantity(p.Key, p.Value)))
            : ChoiceAnswer.ForSelected(Choice.ContextId, _quantities.Where(p => p.Value > 0).Select(p => new ChoiceQuantity(p.Key, p.Value)))
        : Choice.Kind == ChoiceKindView.EnergyType ? ChoiceAnswer.ForEnergyType(Choice.ContextId, _selected.FirstOrDefault() ?? "")
        : ChoiceAnswer.ForInstances(Choice.ContextId, _selected);
    /// <summary>"Choose 2. Selected: 0 of 2." from the choice's MinCount and MaxCount.</summary>
    public string CountText(bool spanish)
    {
        string N(int n) => n.ToString(CultureInfo.InvariantCulture);
        return Choice.MinCount == Choice.MaxCount
            ? string.Format(CultureInfo.InvariantCulture, SceneText.T(spanish, "choice-count"), N(Choice.MaxCount), N(Count))
            : string.Format(CultureInfo.InvariantCulture, SceneText.T(spanish, "choice-count-range"), N(Choice.MinCount), N(Choice.MaxCount), N(Count));
    }
    /// <summary>A pick on the board that answers the choice at once: exactly one card, nothing to count (a select whose candidates are
    /// one unit each is picked like an instance choice).</summary>
    public bool ResolvesOnPick => Choice.MinCount == 1 && Choice.MaxCount == 1 && (!Quantity || Choice.Kind == ChoiceKindView.Select && SingleCards(Choice));
    /// <summary>A select whose candidates are all cards taken at most once: picked by tapping cards, like an instance choice.</summary>
    private static bool SingleCards(ChoicePresentation choice) =>
        choice.Candidates.Length > 0 && choice.Candidates.All(c => c.Limit == 1 && c.Card != null && c.AllocationEnergy == null);

    /// <summary>
    /// Whether the table can draw and answer this choice (INT-15, OFR-14): a kind it knows, a context, counts that make sense and
    /// well-formed answers (no missing or repeated IDs, no negative limits or allocation). An unsupported choice is never edited or
    /// submitted: the table says it cannot answer it here and leaves the board open to look at.
    /// </summary>
    public static bool IsSupported(ChoicePresentation? choice)
    {
        if (choice == null || !Enum.IsDefined(choice.Kind) || string.IsNullOrWhiteSpace(choice.ContextId)) return false;
        if (choice.MinCount < 0 || choice.MaxCount < 0 || choice.MinCount > choice.MaxCount) return false;
        if (choice.Options.IsDefault || choice.Candidates.IsDefault) return false;
        if (choice.Allocation is { } allocation && (allocation.Total < 0 || allocation.PerTargetMax < 0)) return false;
        bool quantity = choice.Kind is ChoiceKindView.Select or ChoiceKindView.Distribute;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (quantity)
        {
            foreach (var candidate in choice.Candidates)
                if (candidate == null || string.IsNullOrWhiteSpace(candidate.Id) || candidate.Limit < 0 || !ids.Add(candidate.Id)) return false;
        }
        else
        {
            foreach (var option in choice.Options)
                if (option == null || string.IsNullOrWhiteSpace(option.Id) || !ids.Add(option.Id)) return false;
        }
        return true;
    }

    public static ChoiceLayout Classify(BattlefieldPresentation model, ChoicePresentation choice)
    {
        if (choice.Kind == ChoiceKindView.Confirm) return ChoiceLayout.Confirm;
        // The engine asks for a Pokémon in play as a select of one-unit card candidates ("Choose a new Active Pokémon"): those are
        // picked on the board. Any other select (Energy, quantities, cards in the hand or deck) stays a list.
        bool boardSelect = choice.Kind == ChoiceKindView.Select && SingleCards(choice);
        if (choice.Kind is ChoiceKindView.Distribute or ChoiceKindView.EnergyType || choice.Kind == ChoiceKindView.Select && !boardSelect) return ChoiceLayout.List;
        var ids = boardSelect ? choice.Candidates.Select(c => c.Card!.InstanceId).ToArray() : choice.Options.Select(o => o.Card?.InstanceId ?? o.CardId).ToArray();
        if (ids.Length == 0 || ids.Any(id => id == null)) return ChoiceLayout.List;
        var hand = model.Hand.Cards.Select(c => c.InstanceId).ToHashSet(StringComparer.Ordinal);
        if (!boardSelect && ids.All(id => hand.Contains(id!))) return ChoiceLayout.Hand;
        var board = new[] { model.Player, model.Opponent }
            .SelectMany(p => p.Bench.Select(s => s.Pokemon).Prepend(p.Active.Pokemon)).OfType<CardPresentation>().Select(c => c.InstanceId)
            .Concat(model.Stadium is { } stadium ? [stadium.Card.InstanceId] : []).ToHashSet(StringComparer.Ordinal);
        return ids.All(id => board.Contains(id!)) ? ChoiceLayout.Board : ChoiceLayout.List;
    }
}

/// <summary>The pieces the choice treatments are drawn from: banner pill, eye button, numbered slots and answer pills.</summary>
internal static class ChoiceSurfaces
{
    /// <summary>
    /// The white pill that states the choice on the board. The waiting state (board R) uses the same pill with the text in red.
    /// </summary>
    public static Border Banner(string text, double scale, bool waiting = false)
    {
        var label = SceneText.Prose(text, 16 * scale);
        label.TextAlignment = TextAlignment.Center; label.HorizontalAlignment = HorizontalAlignment.Center;
        label.Foreground = ClientTheme.Brush(waiting ? "danger" : "bannerInk");
        return new Border
        {
            Name = waiting ? "waiting_pill" : "choice_banner", Background = ClientTheme.Brush("banner"), CornerRadius = new CornerRadius(999),
            Padding = new Thickness(22 * Math.Min(scale, 1.2), 10), MinHeight = 44, Child = label, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 2, Blur = 10, Color = Color.FromArgb(0x40, 0x10, 0x18, 0x16) }),
        };
    }

    /// <summary>An eye drawn from path data, the same way as the type symbols, so no icon file is needed.</summary>
    private const string EyePath = "M12 5C6.5 5 2.7 9.2 1 12c1.7 2.8 5.5 7 11 7s9.3-4.2 11-7c-1.7-2.8-5.5-7-11-7zm0 2.8a4.2 4.2 0 1 1 0 8.4 4.2 4.2 0 0 1 0-8.4zm0 2.2a2 2 0 1 0 0 4 2 2 0 0 0 0-4z";
    private const string SlashPath = "M3 3l18 18";

    /// <summary>
    /// The round eye button (board C2): hides the dim, banner, trays and parked card so the board can be seen, and brings them back.
    /// Struck through while the choice is hidden.
    /// </summary>
    public static Button Eye(bool hidden, bool spanish, double size)
    {
        var icon = new Grid { Width = 24, Height = 24 };
        icon.Children.Add(new Path { Data = Geometry.Parse(EyePath), Fill = ClientTheme.Brush("ink") });
        if (hidden) icon.Children.Add(new Path { Data = Geometry.Parse(SlashPath), Stroke = ClientTheme.Brush("ink"), StrokeThickness = 2.4, StrokeLineCap = PenLineCap.Round });
        var button = new Button
        {
            Name = "choice_eye", Width = size, Height = size, MinHeight = 0, Padding = new Thickness(size * .18), CornerRadius = new CornerRadius(size / 2),
            Background = ClientTheme.Brush("banner"), BorderBrush = ClientTheme.Brush("ink"), BorderThickness = new Thickness(2),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Content = new Viewbox { Stretch = Stretch.Uniform, Child = icon },
        };
        button.Classes.Add("pill");
        AutomationProperties.SetName(button, SceneText.T(spanish, hidden ? "show-overlays" : "hide-overlays"));
        return button;
    }

    /// <summary>
    /// One numbered slot per card the choice needs (boards G2, G3): a pale card outline with its number, or the picked card in it.
    /// </summary>
    public static Border Slot(int number, Control? content, double width, double height, double scale)
    {
        var slot = Slot(number.ToString(CultureInfo.InvariantCulture), content, width, height, scale);
        slot.Name = "choice_slot_" + number.ToString(CultureInfo.InvariantCulture);
        return slot;
    }

    /// <summary>An empty slot shows <paramref name="label"/> (a number, or a word such as "Active"), scaled down to fit.</summary>
    public static Border Slot(string label, Control? content, double width, double height, double scale)
    {
        Control child = content ?? new Viewbox
        {
            Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(4),
            Child = new TextBlock { Text = label, FontFamily = ClientFonts.Numbers, FontWeight = ClientFonts.NumbersWeight,
                FontSize = Math.Min(height * .45, 64 * scale), Foreground = ClientTheme.Brush("slotInk") },
        };
        return new Border
        {
            Width = width, Height = height, CornerRadius = new CornerRadius(8),
            Background = content == null ? ClientTheme.Brush("slot") : null, BorderBrush = ClientTheme.Brush("trayLine"),
            BorderThickness = new Thickness(content == null ? 1.5 : 0), Child = child, Margin = new Thickness(2),
        };
    }

    /// <summary>A wide answer pill: OK in the trays, No and Yes on a confirmation.</summary>
    public static Button Pill(string name, string text, double scale, double width)
    {
        var label = SceneText.Name(text, 18 * scale);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        var button = new Button
        {
            Name = name, Content = label, MinHeight = 48, Width = width, HorizontalAlignment = HorizontalAlignment.Center,
        };
        button.Classes.Add("pill");
        return button;
    }
}
