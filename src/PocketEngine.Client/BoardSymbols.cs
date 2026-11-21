using PocketEngine.App.Presentation;

namespace PocketEngine.Client;

internal static class BoardSymbols
{
    public static void Draw(Graphics graphics, Font font, Color foreground, Rectangle bounds, CardPresentation card)
    {
        var energy = card.AttachedEnergy.Length > 5
            ? card.AttachedEnergy.GroupBy(type => type).Select(group => (group.Key, group.Count()))
            : card.AttachedEnergy.Select(type => (type, 1));
        var tokens = energy.Select(entry => (Label: EnergyLetter(entry.Item1) + (entry.Item2 > 1 ? $"×{entry.Item2}" : ""),
            Fill: EnergyColor(entry.Item1)))
            .Concat(card.StatusConditions.Select(status => (ConditionLetter(status), Color.FromArgb(104, 61, 111))))
            .ToArray();
        if (tokens.Length == 0) return;
        int x = bounds.Left + 2;
        foreach (var (label, color) in tokens)
        {
            int width = Math.Max(bounds.Height, TextRenderer.MeasureText(label, font, Size.Empty, TextFormatFlags.NoPadding).Width + 4);
            if (x + width > bounds.Right)
            {
                if (x < bounds.Right)
                    TextRenderer.DrawText(graphics, "…", font, new Rectangle(x, bounds.Y, bounds.Right - x, bounds.Height), foreground);
                break;
            }
            var icon = new Rectangle(x, bounds.Y, width, Math.Max(1, bounds.Height - 1));
            using var fill = new SolidBrush(SystemInformation.HighContrast ? SystemColors.Control : color);
            graphics.FillEllipse(fill, icon);
            TextRenderer.DrawText(graphics, label, font, icon, SystemInformation.HighContrast ? SystemColors.ControlText : Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            x += width + 2;
        }
    }

    private static string EnergyLetter(EnergyType type) => type switch
    {
        EnergyType.Grass => "G", EnergyType.Fire => "Fi", EnergyType.Water => "W", EnergyType.Lightning => "L",
        EnergyType.Psychic => "P", EnergyType.Fighting => "Fg", EnergyType.Darkness => "D", EnergyType.Metal => "M",
        EnergyType.Dragon => "Dr", EnergyType.Colorless => "C", _ => "?",
    };
    private static string ConditionLetter(StatusCondition status) => status switch
    {
        StatusCondition.Asleep => "Sl", StatusCondition.Burned => "Bu", StatusCondition.Confused => "Co",
        StatusCondition.Paralyzed => "Pa", StatusCondition.Poisoned => "Po", _ => "?",
    };
    internal static Color EnergyColor(EnergyType type) => type switch
    {
        EnergyType.Grass => Color.FromArgb(44, 103, 58), EnergyType.Fire => Color.FromArgb(167, 53, 32),
        EnergyType.Water => Color.FromArgb(29, 88, 151), EnergyType.Lightning => Color.FromArgb(122, 90, 16),
        EnergyType.Psychic => Color.FromArgb(104, 61, 111), EnergyType.Fighting => Color.FromArgb(132, 75, 34),
        EnergyType.Darkness => Color.FromArgb(41, 49, 65), _ => Color.FromArgb(77, 84, 91),
    };
}