using System.Diagnostics;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace LoupixDeck.Services.HomeDeckMixer;

/// <summary>PNG bytes for a mixer tile icon, with a generated fallback.</summary>
internal static class HomeDeckAppIcons
{
    private static readonly Dictionary<string, byte[]> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object Gate = new();

    public static byte[] PngFor(HomeDeckAudioTarget target)
    {
        string key = target == null
            ? "fallback"
            : $"{target.ProcessId}:{target.ProcessName}:{target.IconPath}:{target.Name}";

        lock (Gate)
        {
            if (Cache.TryGetValue(key, out byte[] cached))
                return cached;
        }

        byte[] png = TryExtract(target) ?? FallbackPng(target);
        lock (Gate) Cache[key] = png;
        return png;
    }

    private static byte[] TryExtract(HomeDeckAudioTarget target)
    {
        if (target == null || !OperatingSystem.IsWindows()) return null;

        string path = ExecutablePath(target.ProcessId);
        if (string.IsNullOrWhiteSpace(path))
            path = IconFile(target.IconPath);

        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return null;

        try
        {
            string temp = Path.Combine(Path.GetTempPath(), "homedeck-mixer-icon.png");
#if WINDOWS
            if (!LoupixDeck.Services.AppLauncher.WindowsAppIcons.TryExtractPng(path, temp))
                return null;
            return File.ReadAllBytes(temp);
#else
            return null;
#endif
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[HomeDeck.Mixer] icon extract failed: {ex.Message}");
            return null;
        }
    }

    private static string IconFile(string iconPath)
    {
        if (string.IsNullOrWhiteSpace(iconPath)) return null;
        string path = iconPath.Trim().Trim('"');
        int comma = path.LastIndexOf(',');
        if (comma > 1) path = path[..comma];
        path = Environment.ExpandEnvironmentVariables(path);
        return File.Exists(path) ? path : null;
    }

    private static string ExecutablePath(int processId)
    {
        if (processId <= 0) return null;
        try
        {
            using var process = Process.GetProcessById(processId);
            try
            {
                string module = process.MainModule?.FileName;
                if (!string.IsNullOrWhiteSpace(module)) return module;
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // Elevated or exited processes deny MainModule.
            }

            return QueryImagePath(process.Handle);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private static string QueryImagePath(IntPtr handle)
    {
        if (!OperatingSystem.IsWindows() || handle == IntPtr.Zero) return null;
        var buffer = new char[1024];
        int size = buffer.Length;
        if (!QueryFullProcessImageName(handle, 0, buffer, ref size) || size <= 0)
            return null;
        return new string(buffer, 0, size);
    }

    private static byte[] FallbackPng(HomeDeckAudioTarget target)
    {
        using var bitmap = new SKBitmap(64, 64);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        using var fill = new SKPaint { Color = new SKColor(230, 230, 235), IsAntialias = true };
        canvas.DrawRoundRect(new SKRect(8, 8, 56, 56), 10, 10, fill);
        using var ink = new SKPaint { Color = new SKColor(30, 30, 36), IsAntialias = true };
        string letter = "?";
        string name = target?.ShortLabel;
        if (!string.IsNullOrWhiteSpace(name))
            letter = char.ToUpperInvariant(name.Trim()[0]).ToString();
        using var font = new SKFont(SKTypeface.Default, 28);
        canvas.DrawText(letter, 32, 42, SKTextAlign.Center, font, ink);
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, char[] exeName, ref int size);
}
