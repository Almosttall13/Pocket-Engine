using Avalonia.Media;

namespace PocketEngine.Client.Avalonia;

/// <summary>The three bundled text roles. All faces are SIL Open Font License; see Assets/Fonts/NOTICE.md.</summary>
public static class ClientFonts
{
    public static FontFamily Names { get; } = new("avares://PocketEngine.Client.Avalonia/Assets/Fonts/Names#Inter");
    public static FontFamily Prose { get; } = new("avares://PocketEngine.Client.Avalonia/Assets/Fonts/Prose#Inter");
    public static FontFamily Numbers { get; } = new("avares://PocketEngine.Client.Avalonia/Assets/Fonts/Numbers#Jost");
}
