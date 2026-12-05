using Avalonia.Media;

namespace PocketEngine.Client.Avalonia;

public static class ClientFonts
{
    public static FontFamily Names { get; } = new("avares://PocketEngine.Client.Avalonia/Assets/Fonts/Heavy#Gill Sans Nova");
    public static FontFamily Prose { get; } = new("avares://PocketEngine.Client.Avalonia/Assets/Fonts/Book#Gill Sans Nova");
    public static FontFamily Numbers { get; } = new("avares://PocketEngine.Client.Avalonia/Assets/Fonts/Numbers#Futura");
}
