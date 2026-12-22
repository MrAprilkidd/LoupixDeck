using System.Runtime.InteropServices;

namespace LoupixDeck.Utils;

/// <summary>
/// Detects a fullscreen or borderless-windowed foreground window so deck actions can
/// refuse to raise Home Deck UI over a game.
/// </summary>
public static class ForegroundAppGuard
{
    private const int SlackPixels = 2;

    /// <summary>
    /// True when <paramref name="window"/> covers <paramref name="monitor"/>, allowing a
    /// couple of pixels of slack for exclusive and borderless fullscreen.
    /// </summary>
    public static bool CoversMonitor(
        int windowLeft, int windowTop, int windowRight, int windowBottom,
        int monitorLeft, int monitorTop, int monitorRight, int monitorBottom,
        int slack = SlackPixels)
    {
        return windowLeft <= monitorLeft + slack
               && windowTop <= monitorTop + slack
               && windowRight >= monitorRight - slack
               && windowBottom >= monitorBottom - slack;
    }

    /// <summary>
    /// True when Windows reports a visible foreground window that covers its monitor.
    /// Always false on other platforms and when the query fails.
    /// </summary>
    public static bool IsFullscreenForeground()
    {
        if (!OperatingSystem.IsWindows())
            return false;

        try
        {
            return IsFullscreenForegroundWindows();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    private static bool IsFullscreenForegroundWindows()
    {
        IntPtr window = GetForegroundWindow();
        if (window == IntPtr.Zero || !IsWindowVisible(window) || IsIconic(window))
            return false;

        if (!GetWindowRect(window, out RECT windowRect))
            return false;

        IntPtr monitor = MonitorFromWindow(window, MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero)
            return false;

        MONITORINFO info = new() { Size = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info))
            return false;

        RECT screen = info.Monitor;
        return CoversMonitor(
            windowRect.Left, windowRect.Top, windowRect.Right, windowRect.Bottom,
            screen.Left, screen.Top, screen.Right, screen.Bottom);
    }

    private const uint MonitorDefaultToNearest = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int Size;
        public RECT Monitor;
        public RECT Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr window, out RECT rect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
}
