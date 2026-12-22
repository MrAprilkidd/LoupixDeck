using System.Runtime.InteropServices;
using LoupixDeck.Utils;
using SkiaSharp;

namespace LoupixDeck.Services.LiveWallpaper;

/// <summary>
/// Captures the Windows desktop wallpaper host (WorkerW / Wallpaper Engine) without
/// activating, focusing, or touching the foreground window. Off Windows every call is a no-op.
/// </summary>
public static class LiveDesktopCapture
{
    public const int DefaultFps = 15;
    public const int MinFps = 5;
    public const int MaxFps = 30;

    /// <summary>True when this process can capture a live desktop wallpaper.</summary>
    public static bool IsSupported => OperatingSystem.IsWindows();

    public static int ClampFps(int fps) => Math.Clamp(fps <= 0 ? DefaultFps : fps, MinFps, MaxFps);

    /// <summary>
    /// Captures the wallpaper of monitor <paramref name="monitorIndex"/> (0 = primary) into
    /// <paramref name="destination"/>, scaled with <paramref name="scaling"/>. Returns false
    /// when capture is unavailable or the wallpaper host cannot be read. Never activates a window.
    /// </summary>
    public static bool TryCapture(int monitorIndex, int width, int height,
        BitmapHelper.ScalingOption scaling, SKBitmap destination)
    {
        if (destination == null || width <= 0 || height <= 0) return false;
        if (destination.Width != width || destination.Height != height) return false;
        if (!OperatingSystem.IsWindows()) return false;

        try
        {
            return TryCaptureWindows(monitorIndex, width, height, scaling, destination);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException)
        {
            Console.WriteLine($"[LiveDesktop] capture unavailable: {ex.Message}");
            return false;
        }
    }

#if WINDOWS
    private const uint PwRenderFullContent = 2;
    private const uint SmtoAbortIfHung = 0x0002;
    private const int SrcCopy = 0x00CC0020;
    private const uint MonitorInfoPrimary = 1;

    private static bool TryCaptureWindows(int monitorIndex, int width, int height,
        BitmapHelper.ScalingOption scaling, SKBitmap destination)
    {
        if (!TryFindWallpaperWindow(out IntPtr wallpaper) || wallpaper == IntPtr.Zero)
            return false;

        if (!GetWindowRect(wallpaper, out RECT windowRect))
            return false;

        int srcW = windowRect.Right - windowRect.Left;
        int srcH = windowRect.Bottom - windowRect.Top;
        if (srcW <= 0 || srcH <= 0) return false;

        if (!TryGetMonitorRect(monitorIndex, out RECT monitor))
            monitor = windowRect;

        // Crop the chosen monitor out of a virtual-desktop wallpaper window.
        int cropX = Math.Clamp(monitor.Left - windowRect.Left, 0, Math.Max(0, srcW - 1));
        int cropY = Math.Clamp(monitor.Top - windowRect.Top, 0, Math.Max(0, srcH - 1));
        int cropW = Math.Clamp(monitor.Right - monitor.Left, 1, srcW - cropX);
        int cropH = Math.Clamp(monitor.Bottom - monitor.Top, 1, srcH - cropY);

        IntPtr windowDc = GetWindowDC(wallpaper);
        if (windowDc == IntPtr.Zero) return false;

        IntPtr memoryDc = IntPtr.Zero;
        IntPtr bitmap = IntPtr.Zero;
        IntPtr previous = IntPtr.Zero;
        try
        {
            memoryDc = CreateCompatibleDC(windowDc);
            if (memoryDc == IntPtr.Zero) return false;

            bitmap = CreateCompatibleBitmap(windowDc, srcW, srcH);
            if (bitmap == IntPtr.Zero) return false;

            previous = SelectObject(memoryDc, bitmap);

            bool painted = PrintWindow(wallpaper, memoryDc, PwRenderFullContent);
            if (!painted)
                painted = BitBlt(memoryDc, 0, 0, srcW, srcH, windowDc, 0, 0, SrcCopy);
            if (!painted) return false;

            var info = new BITMAPINFO
            {
                Header = new BITMAPINFOHEADER
                {
                    Size = Marshal.SizeOf<BITMAPINFOHEADER>(),
                    Width = srcW,
                    Height = -srcH, // top-down BGRA
                    Planes = 1,
                    BitCount = 32,
                    Compression = 0
                }
            };

            int bytes = srcW * srcH * 4;
            byte[] pixels = new byte[bytes];
            int copied = GetDIBits(memoryDc, bitmap, 0, (uint)srcH, pixels, ref info, 0);
            if (copied == 0) return false;

            using var source = new SKBitmap(new SKImageInfo(srcW, srcH, SKColorType.Bgra8888, SKAlphaType.Opaque));
            Marshal.Copy(pixels, 0, source.GetPixels(), bytes);

            var crop = new SKRectI(cropX, cropY, cropX + cropW, cropY + cropH);
            DrawScaled(source, crop, destination, scaling);
            return true;
        }
        finally
        {
            if (previous != IntPtr.Zero && memoryDc != IntPtr.Zero)
                SelectObject(memoryDc, previous);
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (memoryDc != IntPtr.Zero) DeleteDC(memoryDc);
            ReleaseDC(wallpaper, windowDc);
        }
    }

    private static void DrawScaled(SKBitmap source, SKRectI crop, SKBitmap destination,
        BitmapHelper.ScalingOption scaling)
    {
        using var canvas = new SKCanvas(destination);
        canvas.Clear(SKColors.Black);

        float srcW = crop.Width;
        float srcH = crop.Height;
        float dstW = destination.Width;
        float dstH = destination.Height;
        SKRect dest;

        switch (scaling)
        {
            case BitmapHelper.ScalingOption.Stretch:
                dest = new SKRect(0, 0, dstW, dstH);
                break;
            case BitmapHelper.ScalingOption.Fit:
            {
                float scale = Math.Min(dstW / srcW, dstH / srcH);
                float w = srcW * scale;
                float h = srcH * scale;
                dest = new SKRect((dstW - w) / 2f, (dstH - h) / 2f, (dstW + w) / 2f, (dstH + h) / 2f);
                break;
            }
            default: // Fill and anything else crop to cover
            {
                float scale = Math.Max(dstW / srcW, dstH / srcH);
                float w = srcW * scale;
                float h = srcH * scale;
                dest = new SKRect((dstW - w) / 2f, (dstH - h) / 2f, (dstW + w) / 2f, (dstH + h) / 2f);
                break;
            }
        }

        canvas.DrawBitmap(source,
            new SKRect(crop.Left, crop.Top, crop.Right, crop.Bottom),
            dest,
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
    }

    private static bool TryFindWallpaperWindow(out IntPtr wallpaper)
    {
        wallpaper = IntPtr.Zero;

        IntPtr engine = FindWallpaperEngineWindow();
        if (engine != IntPtr.Zero)
        {
            wallpaper = engine;
            return true;
        }

        IntPtr progman = FindWindow("Progman", null);
        if (progman != IntPtr.Zero)
        {
            // Asks Explorer to spawn the WorkerW that hosts the wallpaper. Does not
            // activate, focus, or show any window.
            SendMessageTimeout(progman, 0x052C, IntPtr.Zero, IntPtr.Zero, SmtoAbortIfHung, 1000, out _);
        }

        IntPtr worker = IntPtr.Zero;
        EnumWindows((hwnd, _) =>
        {
            IntPtr defView = FindWindowEx(hwnd, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView == IntPtr.Zero) return true;

            worker = FindWindowEx(IntPtr.Zero, hwnd, "WorkerW", null);
            return worker == IntPtr.Zero;
        }, IntPtr.Zero);

        if (worker != IntPtr.Zero)
        {
            wallpaper = worker;
            return true;
        }

        if (progman != IntPtr.Zero)
        {
            wallpaper = progman;
            return true;
        }

        return false;
    }

    private static IntPtr FindWallpaperEngineWindow()
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd)) return true;
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0) return true;

            try
            {
                using var process = System.Diagnostics.Process.GetProcessById((int)pid);
                string name = process.ProcessName;
                if (name.Equals("wallpaper64", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("wallpaper32", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("wallpaper", StringComparison.OrdinalIgnoreCase))
                {
                    if (!GetWindowRect(hwnd, out RECT rect)) return true;
                    int w = rect.Right - rect.Left;
                    int h = rect.Bottom - rect.Top;
                    // Skip the tray / settings windows; keep the desktop-sized renderer.
                    if (w >= 320 && h >= 240)
                    {
                        found = hwnd;
                        return false;
                    }
                }
            }
            catch (ArgumentException)
            {
                // Process exited between the snapshot and the lookup.
            }

            return true;
        }, IntPtr.Zero);

        return found;
    }

    private static bool TryGetMonitorRect(int monitorIndex, out RECT rect)
    {
        rect = default;
        var monitors = new List<(RECT Rect, bool Primary)>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr hdc, ref RECT unused, IntPtr data) =>
        {
            var info = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(monitor, ref info))
                monitors.Add((info.Monitor, (info.Flags & MonitorInfoPrimary) != 0));
            return true;
        }, IntPtr.Zero);

        if (monitors.Count == 0) return false;

        monitors.Sort((a, b) =>
        {
            int primary = b.Primary.CompareTo(a.Primary);
            if (primary != 0) return primary;
            int x = a.Rect.Left.CompareTo(b.Rect.Left);
            return x != 0 ? x : a.Rect.Top.CompareTo(b.Rect.Top);
        });

        int index = Math.Clamp(monitorIndex, 0, monitors.Count - 1);
        rect = monitors[index].Rect;
        return true;
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, ref RECT rect, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int Size;
        public RECT Monitor;
        public RECT Work;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short BitCount;
        public int Compression;
        public int SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public int ClrUsed;
        public int ClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER Header;
        public int Colors;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string windowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string className, string windowName);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindowDC(IntPtr window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr window, IntPtr dc);

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, IntPtr lParam,
        uint flags, uint timeout, out IntPtr result);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);

    [DllImport("gdi32.dll")]
    private static extern bool BitBlt(IntPtr dest, int x, int y, int width, int height, IntPtr src, int srcX, int srcY, int rop);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr obj);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, byte[] bits, ref BITMAPINFO info, uint usage);
#else
    private static bool TryCaptureWindows(int monitorIndex, int width, int height,
        BitmapHelper.ScalingOption scaling, SKBitmap destination) => false;
#endif
}
