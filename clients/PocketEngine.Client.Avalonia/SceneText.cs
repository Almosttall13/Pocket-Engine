using Avalonia.Controls;
using Avalonia.Media;
using PocketEngine.Presentation;

namespace PocketEngine.Client.Avalonia;

internal static class SceneText
{
    public static TextBlock Prose(string text, double size = 12) => new SceneTextBlock
    {
        Text = text, FontFamily = ClientFonts.Prose, FontWeight = ClientFonts.ProseWeight, FontSize = size, Foreground = ClientTheme.Brush("prose"),
        TextWrapping = TextWrapping.Wrap,
    };
    public static TextBlock Name(string text, double size = 12) => new SceneTextBlock
    {
        Text = text, FontFamily = ClientFonts.Names, FontWeight = ClientFonts.NamesWeight,
        FontSize = size, Foreground = ClientTheme.Brush("ink"), TextTrimming = TextTrimming.CharacterEllipsis,
    };
    public static TextBlock Number(string text, double size = 14) => new SceneTextBlock
    {
        Text = text, FontFamily = ClientFonts.Numbers, FontWeight = ClientFonts.NumbersWeight,
        FontSize = size, Foreground = ClientTheme.Brush("ink"),
    };
    public static string Locale(bool spanish) => spanish ? "es" : ClientContent.DefaultLocale;
    /// <summary>UI text from Assets/Strings, by key.</summary>
    public static string T(bool spanish, string key) => ClientContent.Text(Locale(spanish), key);
    public static string Energy(EnergyType? type, bool spanish)
    {
        if (type is not { } value) return "—";
        var names = ClientContent.EnergyTypes[value].Names;
        return names.GetValueOrDefault(Locale(spanish)) ?? names.GetValueOrDefault(ClientContent.DefaultLocale) ?? value.ToString();
    }
}
