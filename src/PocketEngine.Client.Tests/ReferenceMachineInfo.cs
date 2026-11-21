using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace PocketEngine.Client.Tests;

internal static class ReferenceMachineInfo
{
    internal static int Write(string path)
    {
        using var process = Process.GetCurrentProcess();
        using var probe = new Form { StartPosition = FormStartPosition.Manual, ShowInTaskbar = false,
            Location = (Screen.PrimaryScreen?.Bounds.Location ?? Point.Empty) + new Size(20, 20) };
        _ = probe.Handle; // create a per-monitor-aware HWND without showing a window
        var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        bool available = GlobalMemoryStatusEx(ref memory);
        const string windows = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion";
        string runtimeRoot = Path.GetDirectoryName(Environment.ProcessPath!)!;
        var result = new
        {
            SchemaVersion = 1, CapturedUtc = DateTimeOffset.UtcNow,
            OS = RuntimeInformation.OSDescription,
            Edition = Registry.GetValue(windows, "ProductName", null), DisplayVersion = Registry.GetValue(windows, "DisplayVersion", null),
            Build = Registry.GetValue(windows, "CurrentBuildNumber", null), BuildRevision = Registry.GetValue(windows, "UBR", null),
            Runtime = RuntimeInformation.FrameworkDescription, OSArchitecture = RuntimeInformation.OSArchitecture.ToString(),
            ProcessArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
            CPU = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", "unknown"),
            LogicalProcessors = Environment.ProcessorCount, Affinity = process.ProcessorAffinity.ToInt64().ToString("X"),
            TotalPhysicalBytes = available ? memory.TotalPhysical : (ulong?)null,
            AvailablePhysicalBytes = available ? memory.AvailablePhysical : (ulong?)null,
            ControlDpi = probe.DeviceDpi, ObservedScalePercent = probe.DeviceDpi * 100.0 / 96,
            HighDpiMode = Application.HighDpiMode.ToString(), SystemReduceMotion = WindowsMotionPreference.ReadReduceMotion(),
            Screens = Screen.AllScreens.Select(screen => new { screen.DeviceName, screen.Primary, screen.Bounds, screen.WorkingArea }).ToArray(),
            AppLocalRuntime = typeof(object).Assembly.Location.StartsWith(runtimeRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
        };
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile, TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
    }
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus memory);
}
