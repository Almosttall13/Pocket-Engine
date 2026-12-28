using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

/// <summary>The banner of an attack: its name on the color of the attacker's type, and below it, on a quarter of the height, the Pokémon's name on gray. Nothing shows through it.</summary>
internal static class AttackBanner
{
    /// <param name="attack">Null when only the Pokémon is known: the colored part then has its name, and there is no other.</param>
    /// <param name="across">The width in which the names have to stay, in the middle of a banner that is longer.</param>
    public static Control Create(string? attack, string pokemon, EnergyType type, Size size, double across)
    {
        var (surface, ink) = Colors(type); var parts = new Grid { Name = "motion_banner", RowDefinitions = new(attack == null ? "*" : "3*,*") };
        Control Part(string text, Color back, Color front, int row, double height)
        {
            var line = SceneText.Name(text, height * .5); line.Foreground = new SolidColorBrush(front); line.TextTrimming = TextTrimming.None;
            // Text that does not fit gets smaller, and is never cut.
            var part = new Border { Background = new SolidColorBrush(back), Child = new Viewbox { Width = Math.Max(0, across - 32), Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = line } };
            Grid.SetRow(part, row); return part;
        }
        parts.Children.Add(Part(attack ?? pokemon, surface, ink, 0, size.Height * (attack == null ? .6 : .75)));
        if (attack != null) parts.Children.Add(Part(pokemon, Opaque(ClientTheme.ColorOf("hud")), ClientTheme.ColorOf("hudInk"), 1, size.Height * .3));
        return parts;
    }

    /// <summary>The type a Pokémon's banner has the color of.</summary>
    public static EnergyType TypeOf(CardPresentation pokemon) => pokemon.Face is { Types.Length: > 0 } face ? face.Types[0] : EnergyType.Colorless;
    /// <summary>A type's color and the ink that is easiest to read on it.</summary>
    public static (Color Surface, Color Ink) Colors(EnergyType type)
    {
        var style = ClientContent.EnergyTypes[type]; var dark = CardTemplates.Default.Color("actionRowInk");
        // The disc of Colorless Energy is as light as the table; its frame's darker color stands out.
        var surface = Opaque(Color.Parse(type == EnergyType.Colorless ? style.FrameDark : style.Fill));
        return (surface, CardInspection.Contrast(surface, dark) >= CardInspection.Contrast(surface, global::Avalonia.Media.Colors.White) ? dark : global::Avalonia.Media.Colors.White);
    }
    private static Color Opaque(Color color) => Color.FromRgb(color.R, color.G, color.B);
}
