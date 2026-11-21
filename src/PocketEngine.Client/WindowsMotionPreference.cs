using System.Runtime.InteropServices;

namespace PocketEngine.Client;

internal static class WindowsMotionPreference
{
    private const uint SpiGetClientAreaAnimation = 0x1042;

    // If the setting cannot be read, prefer reduced motion. No WPF dependency or system setting writes.
    internal static bool ReadReduceMotion() =>
        !SystemParametersInfo(SpiGetClientAreaAnimation, 0, out int enabled, 0) || enabled == 0;

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter, out int value, uint flags);
}
