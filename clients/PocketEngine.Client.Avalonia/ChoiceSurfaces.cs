using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Layout;
using Avalonia.Media;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>The scene's wording of a <see cref="ChoiceDraft"/>; the draft itself is in the client core and words nothing.</summary>
public static class ChoiceDraftText
{
    /// <summary>"Choose 2. Selected: 0 of 2." from the choice's MinCount and MaxCount.</summary>
    public static string CountText(this ChoiceDraft draft, bool spanish)
    {
        string N(int n) => n.ToString(CultureInfo.InvariantCulture);
        return draft.Choice.MinCount == draft.Choice.MaxCount
            ? string.Format(CultureInfo.InvariantCulture, SceneText.T(spanish, "choice-count"), N(draft.Choice.MaxCount), N(draft.Count))
            : string.Format(CultureInfo.InvariantCulture, SceneText.T(spanish, "choice-count-range"), N(draft.Choice.MinCount), N(draft.Choice.MaxCount), N(draft.Count));
    }
}

/// <summary>The pieces the choice treatments are drawn from: banner pill, eye button, numbered slots and answer pills.</summary>
internal static class ChoiceSurfaces
{
    public static Color Opaque(Color color) => Color.FromRgb(color.R, color.G, color.B);
    public static Control Centered(TextBlock text) { text.TextAlignment = TextAlignment.Center; text.HorizontalAlignment = HorizontalAlignment.Center; return text; }
    /// <summary>Sets a margin only when it changed, so placing again after each layout does not invalidate the layout.</summary>
    public static void SetMargin(Control control, Thickness margin) { if (control.Margin != margin) control.Margin = margin; }

    /// <summary>
    /// The white pill that states the choice on the board. The waiting state (board R) uses the same pill with the text in red.
    /// </summary>
    public static Border Banner(string text, double scale, bool waiting = false)
    {
        var label = SceneText.Prose(text, 16 * scale);
        label.TextAlignment = TextAlignment.Center; label.HorizontalAlignment = HorizontalAlignment.Center;
        label.Foreground = ClientTheme.Brush(waiting ? "danger" : "bannerInk");
        return Pill(waiting ? "waiting_pill" : "choice_banner", label, scale, 999);
    }

    /// <summary>
    /// The pill that states a pending choice: the card and move that ask in small bold text, the question under them with its Energy types
    /// drawn as symbols, and under that how much is picked when the board has no slots to show it.
    /// </summary>
    public static Border Question(string prompt, string? source, string? count, double scale, bool spanish)
    {
        var lines = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center };
        void Line(TextBlock line, string name)
        {
            line.Name = name; line.TextAlignment = TextAlignment.Center; line.HorizontalAlignment = HorizontalAlignment.Center;
            line.TextWrapping = TextWrapping.Wrap; line.TextTrimming = TextTrimming.None; line.Foreground = ClientTheme.Brush("bannerInk");
            lines.Children.Add(line);
        }
        if (source is { Length: > 0 }) Line(SceneText.Name(source, 12 * scale), "choice_source");
        Line(WithEnergy(SceneText.Prose(prompt, 16 * scale), prompt, spanish), "choice_question");
        if (count != null) Line(SceneText.Prose(count, 13 * scale), "choice_count");
        return Pill("choice_banner", lines, scale, lines.Children.Count > 1 ? 26 : 999);
    }

    /// <summary>Draws the Energy types a line names as symbols, keeping its words for screen readers.</summary>
    public static TextBlock WithEnergy(TextBlock block, string text, bool spanish)
    {
        if (!EnergyText.Parts(text, spanish).Any(part => part.Type != null)) return block;
        block.Text = null;
        EnergyText.Fill(block, text, spanish);
        AutomationProperties.SetName(block, text);
        return block;
    }

    private static Border Pill(string name, Control content, double scale, double radius)
    {
        return new Border
        {
            Name = name, Background = ClientTheme.Brush("banner"), CornerRadius = new CornerRadius(radius),
            Padding = new Thickness(22 * Math.Min(scale, 1.2), 10), MinHeight = 44, Child = content, IsHitTestVisible = false,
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
    public static Border Slot(int number, Control? content)
    {
        var slot = Slot(number.ToString(CultureInfo.InvariantCulture), content);
        slot.Name = "choice_slot_" + number.ToString(CultureInfo.InvariantCulture);
        return slot;
    }

    /// <summary>An empty slot shows <paramref name="label"/> (a number, or a word such as "Active"), scaled down to fit. Its size comes from <see cref="SizeSlot"/>.</summary>
    public static Border Slot(string label, Control? content)
    {
        Control child = content ?? new Viewbox
        {
            Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(4),
            Child = new TextBlock { Text = label, FontFamily = ClientFonts.Numbers, FontWeight = ClientFonts.NumbersWeight, Foreground = ClientTheme.Brush("slotInk") },
        };
        return new Border
        {
            CornerRadius = new CornerRadius(8),
            Background = content == null ? ClientTheme.Brush("slot") : null, BorderBrush = ClientTheme.Brush("trayLine"),
            BorderThickness = new Thickness(content == null ? 1.5 : 0), Child = child, Margin = new Thickness(2),
        };
    }

    /// <summary>Makes a slot <paramref name="width"/> wide with a card's shape, and an empty one's label the size that goes with it.</summary>
    public static void SizeSlot(Border slot, double width, double scale)
    {
        slot.Width = width; slot.Height = width * 1.38;
        if (slot.Child is Viewbox { Child: TextBlock label }) label.FontSize = Math.Min(slot.Height * .45, 64 * scale);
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
