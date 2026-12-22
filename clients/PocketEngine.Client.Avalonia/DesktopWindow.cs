using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;

namespace PocketEngine.Client.Avalonia;

/// <summary>
/// Keeps a desktop window portrait (Milestone 5 L4; the owner's decision that landscape is not considered on any device). It opens at a size that
/// fits its screen and cannot be maximized. On Windows the outline is held while an edge is dragged; anywhere else, and for a size the system
/// sets by itself (a snap to half the screen), the width is put right after the window got it. The sizes are <see cref="PortraitWindow"/>'s.
/// </summary>
internal static class DesktopWindow
{
    private static readonly Lazy<PortraitWindow> Shape = new(() => new PortraitWindow(PackagedLayout.Default));

    public static void KeepPortrait(Window window)
    {
        window.MinWidth = PortraitWindow.MinWidth; window.MinHeight = PortraitWindow.MinHeight;
        window.CanMaximize = false;
        Open(window);
        window.Resized += (_, _) => Hold(window);
        if (OperatingSystem.IsWindows()) Win32Properties.AddWndProcHookCallback(window, Sizing);
    }

    private static void Open(Window window)
    {
        var screen = window.Screens.Primary ?? window.Screens.All.FirstOrDefault();
        double scale = screen is { Scaling: > 0 } ? screen.Scaling : 1;
        var room = screen?.WorkingArea.Size ?? default;
        (window.Width, window.Height) = Shape.Value.Opening(room.Width / scale, room.Height / scale);
        // On a screen with no room for the smallest window, the middle would put the title bar above the top edge.
        if (window.Height < room.Height / scale) window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
    }

    private static void Hold(Window window)
    {
        // Not from inside the resize that reports the size, which would still be setting it.
        if (Off(window) is not null) Dispatcher.UIThread.Post(() => { if (Off(window) is { } width) window.Width = width; });
    }

    /// <summary>The width the window should have, or null when the one it has is right to a pixel or the system owns its size.</summary>
    private static double? Off(Window window)
    {
        if (window.WindowState != WindowState.Normal) return null;
        var size = window.ClientSize;
        double width = Shape.Value.WidthFor(size.Width, size.Height);
        return Math.Abs(width - size.Width) > 1 ? Math.Round(width) : null;
    }

    // ----- Windows -----

    private const uint WmSizing = 0x0214;

    /// <summary>WM_SIZING: Windows asks what the outline may be while an edge is dragged, before the window gets it, so it never flickers.</summary>
    private static IntPtr Sizing(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != WmSizing || !GetWindowRect(hwnd, out var window) || !GetClientRect(hwnd, out var client)) return IntPtr.Zero;
        var asked = Marshal.PtrToStructure<NativeRect>(lParam);
        var held = Shape.Value.Sizing(new InputRect(asked.Left, asked.Top, asked.Right - asked.Left, asked.Bottom - asked.Top), (SizingEdge)(int)wParam,
            window.Right - window.Left - client.Right, window.Bottom - window.Top - client.Bottom);
        Marshal.StructureToPtr(new NativeRect { Left = (int)held.X, Top = asked.Top, Right = (int)held.Right, Bottom = asked.Bottom }, lParam, false);
        handled = true;
        return 1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetClientRect(IntPtr hwnd, out NativeRect rect);
}
