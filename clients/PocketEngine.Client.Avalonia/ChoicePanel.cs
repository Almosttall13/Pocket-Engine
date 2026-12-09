using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

public sealed class ChoicePanel : Border
{
    public ChoicePanel(DecisionPresentation decision, DisplayStamp stamp, ClientSession session, bool spanish, double scale,
        Action<CardPresentation> inspect, Action<Func<Task>> run, List<Action> admission, Func<bool> authorized)
    {
        var choice = decision.Choice!;
        Name = "required_choice";
        Background = ClientTheme.Brush("surface"); CornerRadius = new CornerRadius(14); Padding = new Thickness(14); Margin = new Thickness(8); MaxWidth = 440;
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 8 };
        var header = new StackPanel { Spacing = 6 };
        header.Children.Add(new ScrollViewer { MaxHeight = 120, Content = SceneText.Prose(choice.Prompt ?? decision.Prompt, 18 * scale) });
        root.Children.Add(header);
        var body = new StackPanel { Spacing = 8 };
        var answer = (session.Controller.Interaction.Draft as AnswerChoiceIntent)?.Response;
        var selected = answer?.InstanceIds?.ToList() ?? [];
        var quantities = (answer?.Selected ?? answer?.Allocations ?? []).ToDictionary(q => q.Id, q => q.Count, StringComparer.Ordinal);
        bool quantity = choice.Kind is ChoiceKindView.Select or ChoiceKindView.Distribute;
        ChoiceAnswer Draft() => quantity ? choice.Kind == ChoiceKindView.Distribute
            ? ChoiceAnswer.ForAllocations(choice.ContextId, quantities.Where(p => p.Value > 0).Select(p => new ChoiceQuantity(p.Key, p.Value)))
            : ChoiceAnswer.ForSelected(choice.ContextId, quantities.Where(p => p.Value > 0).Select(p => new ChoiceQuantity(p.Key, p.Value)))
            : choice.Kind == ChoiceKindView.EnergyType ? ChoiceAnswer.ForEnergyType(choice.ContextId, selected.FirstOrDefault() ?? "")
            : ChoiceAnswer.ForInstances(choice.ContextId, selected);
        var entries = quantity
            ? choice.Candidates.Select(c => (c.Id, c.Label, c.Card, c.Limit)).ToArray()
            : choice.Options.Select(o => (o.Id, o.Label, o.Card, Limit: 1)).ToArray();
        if (!quantity && choice.MaxCount > 0 && entries.Any(e => e.Card != null))
        {
            var slots = new WrapPanel { Name = "choice_slots", Orientation = Orientation.Horizontal };
            int count = choice.Kind == ChoiceKindView.EnergyType ? (answer?.EnergyOptionId != null ? 1 : 0) : selected.Count;
            for (int i = 0; i < Math.Min(choice.MaxCount, 16); i++)
                slots.Children.Add(new Border { MinWidth = 32 * scale, MinHeight = 32 * scale, Margin = new Thickness(2), Padding = new Thickness(4),
                    BorderThickness = new Thickness(1), BorderBrush = ClientTheme.Brush("cardLine"),
                    Child = i < count ? choice.Kind == ChoiceKindView.Order ? SceneText.Number((i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), 16 * scale)
                        : SceneText.Prose("✓", 16 * scale) : SceneText.Prose("○", 16 * scale) });
            // Very large cardinalities retain a bounded visual summary; the issued list remains scrollable.
            if (choice.MaxCount > 16) slots.Children.Add(SceneText.Number(count + " / " + choice.MaxCount, 16 * scale));
            header.Children.Add(slots);
        }
        if (choice.Kind == ChoiceKindView.Order)
            header.Children.Add(SceneText.Prose(SceneText.T(spanish, "choice-order-help"), 13 * scale));
        int optionIndex = 0;
        foreach (var entry in entries)
        {
            // The option fills the row; a compact Inspect sits beside it, and quantity controls go underneath.
            var row = new StackPanel { Spacing = 4 };
            var line = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
            row.Children.Add(line);
            int count = quantity ? quantities.GetValueOrDefault(entry.Id) : choice.Kind == ChoiceKindView.EnergyType
                ? (answer?.EnergyOptionId == entry.Id ? 1 : 0) : selected.Contains(entry.Id) ? 1 : 0;
            var label = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 6 };
            if (choice.Kind == ChoiceKindView.Order && count > 0) label.Children.Add(SceneText.Number((selected.IndexOf(entry.Id) + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), 16 * scale));
            var optionText = SceneText.Prose((count > 0 ? "✓ " : "○ ") + entry.Label, 15 * scale);
            Grid.SetColumn(optionText, 1); label.Children.Add(optionText);
            var pick = new Button { Name = "choice_option_" + optionIndex++, Content = label, MinHeight = 48, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left };
            if (count > 0) { pick.BorderBrush = ClientTheme.Brush("offer"); pick.BorderThickness = new Thickness(2); }
            admission.Add(() => pick.IsEnabled = session.CanAdmit(stamp));
            pick.Click += (_, _) =>
            {
                if (!authorized() || !session.CanAdmit(stamp)) return;
                if (quantity) quantities[entry.Id] = Math.Min(entry.Limit, count + 1);
                else if (choice.Kind == ChoiceKindView.EnergyType) { selected.Clear(); selected.Add(entry.Id); }
                else if (!selected.Remove(entry.Id)) { if (choice.MaxCount == 1) selected.Clear(); selected.Add(entry.Id); }
                run(() => session.EditChoiceAsync(stamp, Draft()));
            };
            line.Children.Add(pick);
            if (quantity && count > 0)
            {
                var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                controls.Children.Add(SceneText.Number(count.ToString(System.Globalization.CultureInfo.InvariantCulture), 18 * scale));
                var less = new Button { Content = SceneText.Number("−", 18 * scale), MinHeight = 48, MinWidth = 48 };
                less.Click += (_, _) => { if (authorized() && session.CanAdmit(stamp)) { quantities[entry.Id] = Math.Max(0, count - 1); run(() => session.EditChoiceAsync(stamp, Draft())); } };
                admission.Add(() => less.IsEnabled = session.CanAdmit(stamp)); controls.Children.Add(less); row.Children.Add(controls);
            }
            if (entry.Card is { } card)
            {
                var view = new Button { Content = SceneText.Prose(SceneText.T(spanish, "inspect"), 13 * scale), MinHeight = 48, VerticalAlignment = VerticalAlignment.Stretch };
                view.Click += (_, _) => { if (authorized()) inspect(card); }; Grid.SetColumn(view, 1); line.Children.Add(view);
            }
            body.Children.Add(row);
        }
        if (choice.MinCount == 0)
        {
            var none = new Button { Content = SceneText.Prose(SceneText.T(spanish, "select-none"), 14 * scale), MinHeight = 48 };
            none.Click += (_, _) => { if (authorized() && session.CanAdmit(stamp)) { selected.Clear(); quantities.Clear(); run(() => session.EditChoiceAsync(stamp, Draft())); } };
            admission.Add(() => none.IsEnabled = session.CanAdmit(stamp)); body.Children.Add(none);
        }
        var scroll = new ScrollViewer { Content = body }; Grid.SetRow(scroll, 1); root.Children.Add(scroll);
        var footer = new StackPanel { Spacing = 6 };
        if (session.ValidationText.Length > 0) footer.Children.Add(SceneText.Prose(session.ValidationText, 13 * scale));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        var ok = ClientTheme.Primary(new Button { Name = "submit_choice", Content = SceneText.Name("OK", 14 * scale), MinWidth = 96, MinHeight = 48 });
        admission.Add(() => ok.IsEnabled = session.CanAdmit(stamp) && session.Controller.Interaction.CanSubmit);
        ok.Click += (_, _) => { if (authorized()) run(() => session.SubmitChoiceAsync(stamp)); }; buttons.Children.Add(ok);
        var peek = new Button { Content = SceneText.Prose(SceneText.T(spanish, "view-board"), 14 * scale), MinHeight = 48 };
        peek.Click += (_, _) => { if (authorized()) session.Peek(true); }; buttons.Children.Add(peek);
        footer.Children.Add(buttons); Grid.SetRow(footer, 2); root.Children.Add(footer); Child = root;
    }
}
