using Avalonia;
using ClientApplication = PocketEngine.Client.Avalonia.App;

namespace PocketEngine.Client.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        global::PocketEngine.Client.Avalonia.StartupTrace.Initialize();
        AppBuilder.Configure<ClientApplication>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
    }
}
