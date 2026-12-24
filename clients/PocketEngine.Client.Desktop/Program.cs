using System.Runtime.InteropServices;
using Avalonia;
using ClientApplication = PocketEngine.Client.Avalonia.App;

namespace PocketEngine.Client.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        global::PocketEngine.Client.Avalonia.StartupTrace.Initialize();
        // Windows has one setting for it, "Animation effects". Linux desktops each keep their own, which the app does not read.
        if (OperatingSystem.IsWindows())
            global::PocketEngine.Client.Avalonia.ClientHost.DeviceReducesMotion = () => SystemParametersInfo(GetClientAreaAnimation, 0, out int animates, 0) && animates == 0;
        AppBuilder.Configure<ClientApplication>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
    }

    private const uint GetClientAreaAnimation = 0x1042;
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter, out int value, uint update);
}
