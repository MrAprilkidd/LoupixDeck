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

    /// <summary>Capture method that last produced a non-black frame, or null.</summary>
    public static string LastMethod { get; private set; }

    public static int ClampFps(int fps) => Math.Clamp(fps <= 0 ? DefaultFps : fps, MinFps, MaxFps);

    public const int MaxAutoCropLeftPercent = 35;

    public static int ClampCropLeftPercent(int percent) => Math.Clamp(percent, 0, 40);

    /// <summary>
    /// Percent of monitor width to trim so the crop ends just past <paramref name="iconRight"/>,
    /// plus a small margin, capped so a far icon cannot wipe the wallpaper.
    /// </summary>
    public static int CropPercentFromIconEdge(int iconRight, int monitorLeft, int monitorWidth,
        int marginPx = 16, int maxPercent = MaxAutoCropLeftPercent)
    {
        if (monitorWidth <= 0) return 0;
        int past = iconRight - monitorLeft + Math.Max(0, marginPx);
        if (past <= 0) return 0;
        int percent = (int)Math.Ceiling(past * 100.0 / monitorWidth);
        return Math.Clamp(percent, 0, maxPercent);
    }

    /// <summary>Moves a source crop to the right by <paramref name="percent"/> of its width.</summary>
    public static void TrimLeft(ref int cropX, ref int cropW, int percent)
    {
        percent = ClampCropLeftPercent(percent);
        if (percent <= 0 || cropW <= 1) return;
        int cut = Math.Max(1, cropW * percent / 100);
        if (cut >= cropW) cut = cropW - 1;
        cropX += cut;
        cropW -= cut;
    }

    private static int _cropLeftPercent;
    private static int? _manualCropLeftPercent;

    internal static int CurrentCropLeftPercent => _cropLeftPercent;

    /// <summary>True when the bitmap has enough non-black pixels to be a real wallpaper frame.</summary>
    public static bool HasVisiblePixels(SKBitmap bitmap)
    {
        if (bitmap == null || bitmap.Width <= 0 || bitmap.Height <= 0) return false;

        int stepX = Math.Max(1, bitmap.Width / 24);
        int stepY = Math.Max(1, bitmap.Height / 16);
        int seen = 0;
        int lit = 0;
        for (int y = 0; y < bitmap.Height; y += stepY)
        {
            for (int x = 0; x < bitmap.Width; x += stepX)
            {
                SKColor c = bitmap.GetPixel(x, y);
                seen++;
                if (c.Red > 8 || c.Green > 8 || c.Blue > 8)
                    lit++;
            }
        }

        return seen > 0 && lit * 50 >= seen; // at least ~2% non-black samples
    }

    /// <summary>
    /// Captures the wallpaper of monitor <paramref name="monitorIndex"/> (0 = primary) into
    /// <paramref name="destination"/>, scaled with <paramref name="scaling"/>. Returns false
    /// when capture is unavailable or the wallpaper host cannot be read. Never activates a window.
    /// </summary>
    public static bool TryCapture(int monitorIndex, int width, int height,
        BitmapHelper.ScalingOption scaling, SKBitmap destination, int? cropLeftPercent = null)
    {
        if (destination == null || width <= 0 || height <= 0) return false;
        if (destination.Width != width || destination.Height != height) return false;
        if (!OperatingSystem.IsWindows()) return false;

        _manualCropLeftPercent = cropLeftPercent.HasValue ? ClampCropLeftPercent(cropLeftPercent.Value) : null;
        _cropLeftPercent = _manualCropLeftPercent ?? 0;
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
        if (!TryGetMonitorRect(monitorIndex, out RECT monitor))
            monitor = default;

        // Prefer the Wallpaper Engine window for this monitor. Main-monitor video
        // wallpapers use WPEVideoWallpaper; DX11 wallpapers use WPEDesktopDX11Window.
        if (TryFindWpeWindow(monitor, out IntPtr wpe) && wpe != IntPtr.Zero)
        {
            if (TryCaptureIconFree(wpe, monitor, width, height, scaling, destination))
                return true;

            LogCaptureFailure("Wallpaper Engine window found, icon-free capture failed " + DescribeWindow(wpe));
            return false;
        }

        LogCaptureFailure("Wallpaper Engine window not found for this monitor");

        // No WPE window: capture an icon-free WorkerW only when DefView is not its child.
        if (TryFindWallpaperWorker(out IntPtr worker) && worker != IntPtr.Zero && !HasDesktopIcons(worker))
            return TryCaptureHwnd(worker, monitor, width, height, scaling, destination, preferDwm: !IsChildWindow(worker));

        return false;
    }

    private static bool TryCaptureIconFree(IntPtr hwnd, RECT monitor, int width, int height,
        BitmapHelper.ScalingOption scaling, SKBitmap destination)
    {
        if (!GetWindowRect(hwnd, out RECT windowRect))
        {
            LogCaptureFailure("GetWindowRect failed for " + DescribeWindow(hwnd));
            return false;
        }

        int srcW = Math.Max(1, windowRect.Right - windowRect.Left);
        int srcH = Math.Max(1, windowRect.Bottom - windowRect.Top);
        int cropX = 0, cropY = 0, cropW = srcW, cropH = srcH;
        if (monitor.Right > monitor.Left)
        {
            cropX = Math.Clamp(monitor.Left - windowRect.Left, 0, Math.Max(0, srcW - 1));
            cropY = Math.Clamp(monitor.Top - windowRect.Top, 0, Math.Max(0, srcH - 1));
            cropW = Math.Clamp(monitor.Right - monitor.Left, 1, srcW - cropX);
            cropH = Math.Clamp(monitor.Bottom - monitor.Top, 1, srcH - cropY);
        }

        // Icon-free Wallpaper Engine capture needs no crop unless a manual override is set.
        _cropLeftPercent = _manualCropLeftPercent ?? 0;
        TrimLeft(ref cropX, ref cropW, _cropLeftPercent);

        // Video and swapchain wallpaper windows often paint with PrintWindow and have no icons.
        if (TryCaptureGdi(hwnd, srcW, srcH, cropX, cropY, cropW, cropH, width, height, scaling, destination)
            && HasVisiblePixels(destination))
        {
            LastMethod = "PrintWindow " + DescribeWindow(hwnd);
            _lastFailure = null;
            LogCaptureMethod(LastMethod);
            return true;
        }

        LogCaptureFailure("PrintWindow black or failed on " + DescribeWindow(hwnd));

        IntPtr parent = GetParent(hwnd);
        IntPtr topLevel = IsChildWindow(hwnd) ? FindTopLevelAncestor(hwnd) : hwnd;
        if (topLevel != IntPtr.Zero && !IsChildWindow(topLevel) && !HasDesktopIcons(topLevel))
        {
            if (LiveDesktopGraphicsCapture.TryCapture(topLevel, destination, out string graphicsFailure)
                && HasVisiblePixels(destination))
            {
                LastMethod = "GraphicsCapture " + DescribeWindow(topLevel);
                _lastFailure = null;
                LogCaptureMethod(LastMethod);
                return true;
            }

            LogCaptureFailure("GraphicsCapture on " + DescribeWindow(topLevel) + ": " + (graphicsFailure ?? "black frame"));

            if (GetWindowRect(topLevel, out RECT topRect))
            {
                int topW = Math.Max(1, topRect.Right - topRect.Left);
                int topH = Math.Max(1, topRect.Bottom - topRect.Top);
                if (TryCaptureDwmThumbnail(topLevel, topW, topH, 0, 0, topW, topH, width, height, scaling, destination)
                    && HasVisiblePixels(destination))
                {
                    LastMethod = "DwmThumbnail " + DescribeWindow(topLevel);
                    _lastFailure = null;
                    LogCaptureMethod(LastMethod);
                    return true;
                }
            }
        }
        else if (IsChildWindow(hwnd))
        {
            LogCaptureFailure("Skipping GraphicsCapture and DwmRegisterThumbnail for child " + DescribeWindow(hwnd)
                + " parent=" + parent.ToString("X"));
        }

        // Icon-free WorkerW: PrintWindow only when DefView is not inside it.
        if (parent != IntPtr.Zero && !HasDesktopIcons(parent)
            && TryCaptureGdi(parent, srcW, srcH, cropX, cropY, cropW, cropH, width, height, scaling, destination)
            && HasVisiblePixels(destination))
        {
            LastMethod = "PrintWindow " + DescribeWindow(parent);
            _lastFailure = null;
            LogCaptureMethod(LastMethod);
            return true;
        }

        return false;
    }

    private static int _lastAutoCropPercent = -1;

    private static int DetectDesktopIconCropPercent(RECT monitor)
    {
        if (monitor.Right <= monitor.Left) return 0;

        IntPtr defView = FindDesktopDefView();
        if (defView == IntPtr.Zero) return 0;
        IntPtr list = FindWindowEx(defView, IntPtr.Zero, "SysListView32", "FolderView");
        if (list == IntPtr.Zero)
            list = FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
        if (list == IntPtr.Zero) return 0;

        int count = SendMessage(list, LvmGetItemCount, IntPtr.Zero, IntPtr.Zero).ToInt32();
        if (count <= 0) return 0;

        int spacing = SendMessage(list, LvmGetItemSpacing, IntPtr.Zero, IntPtr.Zero).ToInt32();
        int iconWidth = spacing & 0xFFFF;
        if (iconWidth < 32) iconWidth = 76;

        GetWindowThreadProcessId(list, out uint pid);
        if (pid == 0) return 0;

        IntPtr process = OpenProcess(ProcessVmOperation | ProcessVmRead | ProcessVmWrite | ProcessQueryInformation, false, pid);
        if (process == IntPtr.Zero)
        {
            LogCaptureFailure("OpenProcess failed for desktop icon positions");
            return 0;
        }

        IntPtr remote = IntPtr.Zero;
        try
        {
            remote = VirtualAllocEx(process, IntPtr.Zero, (UIntPtr)8, MemCommit | MemReserve, PageReadWrite);
            if (remote == IntPtr.Zero) return 0;

            int monitorWidth = monitor.Right - monitor.Left;
            int leftLimit = monitor.Left + monitorWidth * MaxAutoCropLeftPercent / 100;
            int furthest = monitor.Left;
            bool found = false;
            var point = new byte[8];

            for (int i = 0; i < count; i++)
            {
                SendMessage(list, LvmGetItemPosition, (IntPtr)i, remote);
                if (!ReadProcessMemory(process, remote, point, (UIntPtr)point.Length, out _))
                    continue;

                int x = BitConverter.ToInt32(point, 0);
                int y = BitConverter.ToInt32(point, 4);
                var screen = new POINT { X = x, Y = y };
                ClientToScreen(list, ref screen);
                if (screen.X < monitor.Left - iconWidth || screen.X > leftLimit) continue;
                if (screen.Y < monitor.Top - iconWidth || screen.Y > monitor.Bottom) continue;

                furthest = Math.Max(furthest, screen.X + iconWidth);
                found = true;
            }

            if (!found) return 0;
            int percent = CropPercentFromIconEdge(furthest, monitor.Left, monitorWidth);
            if (percent != _lastAutoCropPercent)
            {
                _lastAutoCropPercent = percent;
                Console.WriteLine($"[Wallpaper] auto left crop {percent}% past desktop icons at x={furthest}");
            }
            return percent;
        }
        finally
        {
            if (remote != IntPtr.Zero) VirtualFreeEx(process, remote, UIntPtr.Zero, MemRelease);
            CloseHandle(process);
        }
    }

    private static IntPtr FindDesktopDefView()
    {
        IntPtr progman = FindWindow("Progman", null);
        if (progman != IntPtr.Zero)
        {
            IntPtr defView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView != IntPtr.Zero) return defView;
        }

        IntPtr found = IntPtr.Zero;
        EnumWindows((hwnd, _) =>
        {
            found = FindWindowEx(hwnd, IntPtr.Zero, "SHELLDLL_DefView", null);
            return found == IntPtr.Zero;
        }, IntPtr.Zero);
        return found;
    }

    private static bool IsChildWindow(IntPtr hwnd) =>
        hwnd != IntPtr.Zero && (GetWindowLong(hwnd, GwlStyle) & WsChild) != 0;

    private static bool HasDesktopIcons(IntPtr hwnd) =>
        hwnd != IntPtr.Zero && FindWindowEx(hwnd, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero;

    private static IntPtr FindTopLevelAncestor(IntPtr hwnd)
    {
        IntPtr current = hwnd;
        for (int i = 0; i < 8 && current != IntPtr.Zero; i++)
        {
            if (!IsChildWindow(current)) return current;
            IntPtr parent = GetParent(current);
            if (parent == IntPtr.Zero) return current;
            current = parent;
        }

        return current;
    }

    private static string DescribeWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return "hwnd=0";
        var cls = new System.Text.StringBuilder(128);
        GetClassName(hwnd, cls, cls.Capacity);
        IntPtr parent = GetParent(hwnd);
        return $"class={cls} hwnd=0x{hwnd.ToInt64():X} parent=0x{parent.ToInt64():X}";
    }

    private static string _lastFailure;
    private static string _lastLoggedMethod;

    private static void LogCaptureMethod(string method)
    {
        if (string.Equals(_lastLoggedMethod, method, StringComparison.Ordinal))
            return;
        _lastLoggedMethod = method;
        Console.WriteLine("[Wallpaper] icon-free capture " + method);
    }

    private static void LogCaptureFailure(string reason)
    {
        if (string.Equals(_lastFailure, reason, StringComparison.Ordinal))
            return;
        _lastFailure = reason;
        Console.WriteLine("[Wallpaper] icon-free capture failed: " + reason);
    }

    private static bool TryCaptureHwnd(IntPtr hwnd, RECT monitor, int width, int height,
        BitmapHelper.ScalingOption scaling, SKBitmap destination, bool preferDwm)
    {
        if (!GetWindowRect(hwnd, out RECT windowRect))
            return false;

        int srcW = windowRect.Right - windowRect.Left;
        int srcH = windowRect.Bottom - windowRect.Top;
        if (srcW <= 0 || srcH <= 0) return false;

        if (monitor.Right <= monitor.Left)
            monitor = windowRect;

        int cropX = Math.Clamp(monitor.Left - windowRect.Left, 0, Math.Max(0, srcW - 1));
        int cropY = Math.Clamp(monitor.Top - windowRect.Top, 0, Math.Max(0, srcH - 1));
        int cropW = Math.Clamp(monitor.Right - monitor.Left, 1, srcW - cropX);
        int cropH = Math.Clamp(monitor.Bottom - monitor.Top, 1, srcH - cropY);
        // Fallback capture may include desktop icons. Auto-trim just past the left icon column
        // unless the slot set an explicit LiveDesktopCropLeftPercent.
        _cropLeftPercent = _manualCropLeftPercent ?? DetectDesktopIconCropPercent(monitor);
        TrimLeft(ref cropX, ref cropW, _cropLeftPercent);

        string graphicsFailure = null;
        if (preferDwm && LiveDesktopGraphicsCapture.TryCapture(hwnd, destination, out graphicsFailure)
            && HasVisiblePixels(destination))
        {
            LastMethod = "GraphicsCapture";
            return true;
        }

        if (preferDwm && !string.IsNullOrWhiteSpace(graphicsFailure))
            LogCaptureFailure("GraphicsCapture: " + graphicsFailure);

        if (preferDwm && TryCaptureDwmThumbnail(hwnd, srcW, srcH, cropX, cropY, cropW, cropH, width, height, scaling, destination)
            && HasVisiblePixels(destination))
        {
            LastMethod = "DwmThumbnail";
            return true;
        }

        if (TryCaptureGdi(hwnd, srcW, srcH, cropX, cropY, cropW, cropH, width, height, scaling, destination)
            && HasVisiblePixels(destination))
        {
            LastMethod = "PrintWindow";
            return true;
        }

        return false;
    }

    private static bool TryCaptureGdi(IntPtr hwnd, int srcW, int srcH,
        int cropX, int cropY, int cropW, int cropH,
        int width, int height, BitmapHelper.ScalingOption scaling, SKBitmap destination)
    {
        IntPtr windowDc = GetWindowDC(hwnd);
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

            bool painted = PrintWindow(hwnd, memoryDc, PwRenderFullContent);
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
            ReleaseDC(hwnd, windowDc);
        }
    }

    /// <summary>
    /// Captures a DX11 wallpaper child through a DWM thumbnail on a tiny offscreen,
    /// non-activating host window. Never shows, focuses, or hides desktop icons.
    /// </summary>
    private static bool TryCaptureDwmThumbnail(IntPtr source, int srcW, int srcH,
        int cropX, int cropY, int cropW, int cropH,
        int width, int height, BitmapHelper.ScalingOption scaling, SKBitmap destination)
    {
        EnsureHostWindow();
        if (_hostWindow == IntPtr.Zero)
        {
            LogCaptureFailure("DWM host window was not created");
            return false;
        }

        // DWM composites thumbnails only onto a visible window. Keep it off-screen,
        // non-activating, and click-through so the desktop and foreground app stay untouched.
        SetWindowPos(_hostWindow, IntPtr.Zero, -32000, -32000, srcW, srcH,
            SwpNoActivate | SwpNoZOrder | SwpNoOwnerZOrder);
        ShowWindow(_hostWindow, SwShowNoActivate);

        int registered = DwmRegisterThumbnail(_hostWindow, source, out IntPtr thumb);
        if (registered != 0 || thumb == IntPtr.Zero)
        {
            LogCaptureFailure("DwmRegisterThumbnail hr=0x" + registered.ToString("X8"));
            return false;
        }

        try
        {
            var props = new DWM_THUMBNAIL_PROPERTIES
            {
                Flags = DwmTnpRectDestination | DwmTnpRectSource | DwmTnpVisible | DwmTnpOpacity | DwmTnpSourceClientAreaOnly,
                Destination = new RECT { Left = 0, Top = 0, Right = srcW, Bottom = srcH },
                Source = new RECT { Left = 0, Top = 0, Right = srcW, Bottom = srcH },
                Opacity = 255,
                Visible = true,
                SourceClientAreaOnly = false
            };
            int updated = DwmUpdateThumbnailProperties(thumb, ref props);
            if (updated != 0)
            {
                LogCaptureFailure("DwmUpdateThumbnailProperties hr=0x" + updated.ToString("X8"));
                return false;
            }

            // Give DWM a moment to compose the thumbnail into the host.
            int flushed = DwmFlush();
            if (flushed != 0)
                LogCaptureFailure("DwmFlush hr=0x" + flushed.ToString("X8"));

            // PrintWindow does not include DWM thumbnails. Capture the composed host instead.
            if (LiveDesktopGraphicsCapture.TryCapture(_hostWindow, destination, out string hostFailure)
                && HasVisiblePixels(destination))
                return true;

            LogCaptureFailure("GraphicsCapture on DWM host: " + (hostFailure ?? "black frame"));
            return false;
        }
        finally
        {
            DwmUnregisterThumbnail(thumb);
        }
    }

    private static IntPtr _hostWindow;
    private static bool _hostClassRegistered;

    private static void EnsureHostWindow()
    {
        if (_hostWindow != IntPtr.Zero) return;

        if (!_hostClassRegistered)
        {
            var wndClass = new WNDCLASS
            {
                Style = 0,
                WndProc = Marshal.GetFunctionPointerForDelegate(_hostProc),
                Instance = GetModuleHandle(null),
                ClassName = "HomeDeckLiveWallpaperHost"
            };
            RegisterClass(ref wndClass);
            _hostClassRegistered = true;
        }

        _hostWindow = CreateWindowEx(
            WsExToolWindow | WsExNoActivate | WsExTransparent,
            "HomeDeckLiveWallpaperHost",
            "",
            WsPopup | WsVisible,
            -32000, -32000, 16, 16,
            IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);

        // Show without activating so DWM will compose the thumbnail. Off-screen and
        // WS_EX_NOACTIVATE keep the foreground window untouched.
        if (_hostWindow == IntPtr.Zero)
            LogCaptureFailure("CreateWindowEx failed for the DWM thumbnail host");
        else
            ShowWindow(_hostWindow, SwShowNoActivate);
    }

    private static readonly WndProc _hostProc = DefWindowProc;

    private static bool TryFindWpeWindow(RECT monitor, out IntPtr found)
    {
        found = IntPtr.Zero;
        IntPtr best = IntPtr.Zero;
        int bestArea = 0;

        void Consider(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            if (!GetWindowRect(hwnd, out RECT rect)) return;
            int w = rect.Right - rect.Left;
            int h = rect.Bottom - rect.Top;
            if (w < 320 || h < 240) return;

            if (monitor.Right > monitor.Left)
            {
                int overlapW = Math.Min(rect.Right, monitor.Right) - Math.Max(rect.Left, monitor.Left);
                int overlapH = Math.Min(rect.Bottom, monitor.Bottom) - Math.Max(rect.Top, monitor.Top);
                if (overlapW <= 0 || overlapH <= 0) return;
                int area = overlapW * overlapH;
                if (area > bestArea)
                {
                    bestArea = area;
                    best = hwnd;
                }
            }
            else if (best == IntPtr.Zero)
            {
                best = hwnd;
            }
        }

        void Walk(IntPtr parent)
        {
            IntPtr child = IntPtr.Zero;
            while ((child = FindWindowEx(parent, child, null, null)) != IntPtr.Zero)
            {
                var cls = new System.Text.StringBuilder(256);
                var title = new System.Text.StringBuilder(256);
                GetClassName(child, cls, cls.Capacity);
                GetWindowText(child, title, title.Capacity);
                if (IsWallpaperEngineWindow(child, cls.ToString(), title.ToString()))
                {
                    Consider(child);
                }

                Walk(child);
            }
        }

        IntPtr progman = FindWindow("Progman", null);
        if (progman != IntPtr.Zero)
        {
            SendMessageTimeout(progman, 0x052C, IntPtr.Zero, IntPtr.Zero, SmtoAbortIfHung, 1000, out _);
            Walk(progman);
        }

        EnumWindows((hwnd, _) =>
        {
            Walk(hwnd);
            return true;
        }, IntPtr.Zero);

        found = best;
        return found != IntPtr.Zero;
    }

    private static bool IsWallpaperEngineWindow(IntPtr hwnd, string className, string title)
    {
        if (className.Equals("WPEVideoWallpaper", StringComparison.OrdinalIgnoreCase) ||
            className.Equals("WPEDesktopDX11Window", StringComparison.OrdinalIgnoreCase) ||
            title.Equals("WPELiveWallpaper", StringComparison.OrdinalIgnoreCase) ||
            className.StartsWith("WPE", StringComparison.OrdinalIgnoreCase))
            return true;

        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0) return false;
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById((int)pid);
            string name = process.ProcessName;
            return name.Equals("wallpaper32", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("wallpaper64", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("wallpaper", StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static bool TryFindWallpaperWorker(out IntPtr worker)
    {
        worker = IntPtr.Zero;
        IntPtr progman = FindWindow("Progman", null);
        if (progman != IntPtr.Zero)
        {
            SendMessageTimeout(progman, 0x052C, IntPtr.Zero, IntPtr.Zero, SmtoAbortIfHung, 1000, out _);
            IntPtr child = FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
            if (child != IntPtr.Zero)
            {
                worker = child;
                return true;
            }
        }

        IntPtr found = IntPtr.Zero;
        EnumWindows((hwnd, _) =>
        {
            IntPtr defView = FindWindowEx(hwnd, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView == IntPtr.Zero) return true;
            found = FindWindowEx(IntPtr.Zero, hwnd, "WorkerW", null);
            return found == IntPtr.Zero;
        }, IntPtr.Zero);

        worker = found;
        return worker != IntPtr.Zero;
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
    private static extern IntPtr GetParent(IntPtr window);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr window, int index);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr window, ref POINT point);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr VirtualAllocEx(IntPtr process, IntPtr address, UIntPtr size, uint allocation, uint protect);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualFreeEx(IntPtr process, IntPtr address, UIntPtr size, uint freeType);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, UIntPtr size, out UIntPtr read);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    private const int LvmGetItemCount = 0x1004;
    private const int LvmGetItemPosition = 0x1010;
    private const int LvmGetItemSpacing = 0x1033;
    private const uint ProcessVmOperation = 0x0008;
    private const uint ProcessVmRead = 0x0010;
    private const uint ProcessVmWrite = 0x0020;
    private const uint ProcessQueryInformation = 0x0400;
    private const uint MemCommit = 0x1000;
    private const uint MemReserve = 0x2000;
    private const uint MemRelease = 0x8000;
    private const uint PageReadWrite = 0x04;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    private const int GwlStyle = -16;
    private const int WsChild = 0x40000000;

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

    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExTransparent = 0x00000020;
    private const int WsExLayered = 0x00080000;
    private const uint WsPopup = 0x80000000;
    private const uint WsVisible = 0x10000000;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoOwnerZOrder = 0x0200;
    private const uint DwmTnpRectDestination = 0x00000001;
    private const uint DwmTnpRectSource = 0x00000002;
    private const uint DwmTnpOpacity = 0x00000004;
    private const uint DwmTnpVisible = 0x00000008;
    private const uint DwmTnpSourceClientAreaOnly = 0x00000010;
    private const int SwShowNoActivate = 4;

    private delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASS
    {
        public uint Style;
        public IntPtr WndProc;
        public int ClsExtra;
        public int WndExtra;
        public IntPtr Instance;
        public IntPtr Icon;
        public IntPtr Cursor;
        public IntPtr Background;
        public string MenuName;
        public string ClassName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DWM_THUMBNAIL_PROPERTIES
    {
        public uint Flags;
        public RECT Destination;
        public RECT Source;
        public byte Opacity;
        public bool Visible;
        public bool SourceClientAreaOnly;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int max);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hwnd, System.Text.StringBuilder name, int max);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClass(ref WNDCLASS wndClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(int exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int cmd);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string moduleName);

    [DllImport("dwmapi.dll")]
    private static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);

    [DllImport("dwmapi.dll")]
    private static extern int DwmUnregisterThumbnail(IntPtr thumb);

    [DllImport("dwmapi.dll")]
    private static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref DWM_THUMBNAIL_PROPERTIES props);

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();
#else
    private static bool TryCaptureWindows(int monitorIndex, int width, int height,
        BitmapHelper.ScalingOption scaling, SKBitmap destination) => false;
#endif
}
