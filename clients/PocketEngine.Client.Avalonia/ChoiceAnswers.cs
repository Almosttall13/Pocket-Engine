using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// The answers a choice can be given as buttons (Milestone 4 B4): the No and Yes confirmation over the dimmed board (G1), and the right
/// panel's text list of the same answers for keyboards and screen readers. Both edit the draft through <see cref="ChoicePresenter.EditChoice"/>,
/// so they pick exactly as the table does, and each button's admission belongs to the owner that drew it.
/// </summary>
internal sealed class ChoiceAnswers(TableContext table)
{
    private readonly TableContext _table = table;

    /// <summary>
    /// Board G1: the board dimmed, the question in the banner, the card it is about when the choice names one, and No and Yes as
    /// pills, Yes in cyan. Either answers at once.
    /// </summary>
    public Control Confirm(ChoiceDraft draft, string prompt, object owner)
    {
        var column = new StackPanel { Spacing = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16) };
        var banner = ChoiceSurfaces.Question(prompt, draft.Choice.Source, null, _table.TextScale, _table.Spanish); banner.MaxWidth = 460; banner.HorizontalAlignment = HorizontalAlignment.Stretch;
        column.Children.Add(banner);
        var token = _table.Token;
        if (draft.Entries.Select(e => e.Card).FirstOrDefault(c => c != null) is { } card)
        {
            var face = new CardFace(card, "full", _table.Spanish, _table.TextScale, _table.Artwork, _table.Art(card),
                () => token.IsLive, ArtworkPriority.Full) { HorizontalAlignment = HorizontalAlignment.Center };
            _table.Choice.Fit.Add(stage => { face.Width = Math.Min(280, stage * .7); face.Height = face.Width * 1.4; });
            column.Children.Add(face);
        }
        var answers = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, HorizontalAlignment = HorizontalAlignment.Center };
        var stamp = DisplayStamp.Of(_table.Model!);
        int count = Math.Max(2, draft.Entries.Count);
        // No comes first and Yes second, as in the real game; other answers keep the engine's order.
        foreach (var entry in draft.Entries.OrderBy(e => e.Id == "yes" ? 1 : 0))
        {
            var button = ChoiceSurfaces.Pill("confirm_" + entry.Id, entry.Label, _table.TextScale, 200);
            _table.Choice.Fit.Add(stage => button.Width = Math.Min(200, (stage - 64) / count));
            if (entry.Id == "yes") { button.Classes.Remove("pill"); ClientTheme.Affirm(button); }
            _table.AddAdmission(owner, () => button.IsEnabled = _table.Admits(stamp));
            button.IsEnabled = _table.Admits(stamp);
            button.Click += (_, _) => { if (token.IsLive) _table.Choice.Resolve(entry.Id); };
            answers.Children.Add(button);
        }
        column.Children.Add(answers);
        return new Border { Name = "confirm_surface", Background = ClientTheme.Brush("scrimLight"), Child = column };
    }

    /// <summary>Under the question about an Ability on the table: the button that leaves the coins as they are. The Ability itself is used from its card.</summary>
    public Control Decline(ChoiceDraft draft, DisplayStamp stamp, object owner)
    {
        string label = _table.T(draft.Choice.AbilityOffer!.Coins.Length == 1 ? "keep-result" : "keep-results");
        var button = ChoiceSurfaces.Pill("confirm_" + ChoiceDraft.No, label, _table.TextScale, 220 * Math.Min(_table.TextScale, 1.3));
        var token = _table.Token;
        button.IsEnabled = _table.Admits(stamp);
        _table.AddAdmission(owner, () => button.IsEnabled = _table.Admits(stamp));
        button.Click += (_, _) => { if (token.IsLive) _table.Choice.Resolve(ChoiceDraft.No); };
        return button;
    }

    /// <summary>
    /// The right panel's text version of the pending choice: the prompt, the count, and one button per answer, picking the same way
    /// the table does. Remaining moves are locked while it waits.
    /// </summary>
    public Control TextList(BattlefieldPresentation model, ChoicePresentation choice, object owner)
    {
        if (!ChoiceDraft.IsSupported(choice))
        {
            var notice = SceneText.Prose(_table.T("choice-unsupported"), 13 * _table.TextScale);
            notice.TextWrapping = TextWrapping.Wrap; notice.TextTrimming = TextTrimming.None;
            return new Border { Name = "choice_text_unsupported", Child = notice, Padding = new Thickness(10), CornerRadius = new CornerRadius(10),
                Background = ClientTheme.Brush("slot"), BorderBrush = ClientTheme.Brush("danger"), BorderThickness = new Thickness(2) };
        }
        var draft = ChoiceDraft.Of(choice, _table.Session);
        var stamp = DisplayStamp.Of(model);
        var layout = ChoiceDraft.Classify(model, choice);
        bool yesOrNo = layout is ChoiceLayout.Confirm or ChoiceLayout.Ability;
        var token = _table.Token;
        var box = new StackPanel { Spacing = 8 };
        box.Children.Add(SceneText.Name(_table.T("choice-prompt").ToUpperInvariant(), 12 * _table.TextScale));
        if (choice.Source is { Length: > 0 } source)
        {
            var asking = SceneText.Prose(source, 13 * _table.TextScale); asking.TextWrapping = TextWrapping.Wrap; asking.TextTrimming = TextTrimming.None;
            box.Children.Add(asking);
        }
        string question = choice.Prompt ?? model.Decision!.Prompt;
        var prompt = ChoiceSurfaces.WithEnergy(SceneText.Name(question, 14 * _table.TextScale), question, _table.Spanish); prompt.TextWrapping = TextWrapping.Wrap; prompt.TextTrimming = TextTrimming.None;
        box.Children.Add(prompt);
        if (!yesOrNo) box.Children.Add(SceneText.Prose(draft.CountText(_table.Spanish), 13 * _table.TextScale));
        Panel answers = yesOrNo ? new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 } : new StackPanel { Spacing = 6 };
        int index = 0;
        foreach (var entry in yesOrNo ? draft.Entries.OrderBy(e => e.Id == "yes" ? 1 : 0) : draft.Entries.AsEnumerable())
        {
            int count = draft.CountOf(entry.Id);
            string label = entry.Label + (entry.Place is { Length: > 0 } place ? " (" + place + ")" : "") + (draft.Quantity && count > 0 ? " ×" + count.ToString(CultureInfo.InvariantCulture) : "");
            var text = ChoiceSurfaces.WithEnergy(SceneText.Name(label, 13 * _table.TextScale), label, _table.Spanish);
            var button = new Button { Name = "choice_text_" + index++.ToString(CultureInfo.InvariantCulture), Content = text, MinHeight = 48, CornerRadius = new CornerRadius(8),
                BorderBrush = ClientTheme.Brush(count > 0 ? "offer" : "ink"), BorderThickness = new Thickness(2),
                HorizontalAlignment = yesOrNo ? HorizontalAlignment.Left : HorizontalAlignment.Stretch,
                HorizontalContentAlignment = yesOrNo ? HorizontalAlignment.Center : HorizontalAlignment.Left, MinWidth = yesOrNo ? 88 : 0 };
            if (yesOrNo && entry.Id == "yes") ClientTheme.Affirm(button);
            button.IsEnabled = _table.Admits(stamp);
            _table.AddAdmission(owner, () => button.IsEnabled = _table.Admits(stamp));
            bool resolve = yesOrNo || layout == ChoiceLayout.Board && draft.ResolvesOnPick && count == 0;
            button.Click += (_, _) =>
            {
                if (!token.IsLive) return;
                if (yesOrNo) _table.Choice.Resolve(entry.Id);
                else _table.Choice.EditChoice(d => { if (d.Quantity && d.Choice.MaxCount > 1) d.Step(entry.Id, 1); else d.Toggle(entry.Id); }, resolve);
            };
            answers.Children.Add(button);
        }
        box.Children.Add(answers);
        if (!yesOrNo && !(layout == ChoiceLayout.Board && draft.ResolvesOnPick))
        {
            var ok = _table.Choice.OkButton(stamp, owner); ok.Name = "choice_text_ok"; ok.Width = double.NaN; ok.HorizontalAlignment = HorizontalAlignment.Stretch;
            box.Children.Add(ok);
        }
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new Border { Name = "choice_text_list", Child = box, Padding = new Thickness(10), CornerRadius = new CornerRadius(10),
            Background = ClientTheme.Brush("slot"), BorderBrush = ClientTheme.Brush("offer"), BorderThickness = new Thickness(2) });
        panel.Children.Add(SceneText.Name(_table.T("remaining-moves").ToUpperInvariant(), 12 * _table.TextScale));
        panel.Children.Add(SceneText.Prose(_table.T("moves-locked"), 13 * _table.TextScale));
        return panel;
    }
}
