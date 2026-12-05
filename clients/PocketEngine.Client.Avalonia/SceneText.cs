using Avalonia.Controls;
using Avalonia.Media;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

internal static class SceneText
{
    public static TextBlock Prose(string text, double size = 12) => new SceneTextBlock
    {
        Text = text, FontFamily = ClientFonts.Prose, FontSize = size, Foreground = Brush.Parse("#24332F"),
        TextWrapping = TextWrapping.Wrap,
    };
    public static TextBlock Name(string text, double size = 12) => new SceneTextBlock
    {
        Text = text, FontFamily = ClientFonts.Names, FontWeight = FontWeight.ExtraBold,
        FontSize = size, Foreground = Brush.Parse("#172A26"), TextTrimming = TextTrimming.CharacterEllipsis,
    };
    public static TextBlock Number(string text, double size = 14) => new SceneTextBlock
    {
        Text = text, FontFamily = ClientFonts.Numbers, FontWeight = FontWeight.Black,
        FontSize = size, Foreground = Brush.Parse("#172A26"),
    };
    public static string L(bool spanish, string en, string es) => spanish ? es : en;
    public static string Energy(EnergyType? type, bool spanish) => type == null ? "—" : !spanish ? type.ToString()! : type switch
    {
        EnergyType.Grass => "Planta", EnergyType.Water => "Agua", EnergyType.Fire => "Fuego", EnergyType.Lightning => "Rayo",
        EnergyType.Psychic => "Psíquica", EnergyType.Fighting => "Lucha", EnergyType.Darkness => "Oscura",
        EnergyType.Metal => "Metálica", EnergyType.Dragon => "Dragón", _ => "Incolora",
    };
}
