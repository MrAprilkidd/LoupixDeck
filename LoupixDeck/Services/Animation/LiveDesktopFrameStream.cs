using System.Diagnostics;
using System.Runtime.InteropServices;
using LoupixDeck.Services.LiveWallpaper;
using LoupixDeck.Utils;
using SkiaSharp;

namespace LoupixDeck.Services.Animation;

/// <summary>
/// Produces panel-sized BGRA frames from the live Windows desktop wallpaper.
/// Reuses one capture bitmap and one output buffer so CPU stays low while gaming.
/// </summary>
public sealed class LiveDesktopFrameStream : IWallpaperFrameStream
{
    private readonly int _width;
    private readonly int _height;
    private readonly int _fps;
    private readonly int _monitorIndex;
    private readonly int? _cropLeftPercent;
    private readonly BitmapHelper.ScalingOption _scaling;
    private readonly int _frameBytes;

    private readonly byte[] _buffer;
    private SKBitmap _bitmap;
    private CancellationTokenSource _cts;
    private long _nextFrameAt;
    private bool _started;
    private bool _disposed;
    private bool _hasFrame;

    public LiveDesktopFrameStream(int width, int height, int fps, int monitorIndex,
        BitmapHelper.ScalingOption scaling, int? cropLeftPercent = null)
    {
        _width = width;
        _height = height;
        _fps = LiveDesktopCapture.ClampFps(fps);
        _monitorIndex = Math.Max(0, monitorIndex);
        _cropLeftPercent = cropLeftPercent;
        _scaling = scaling;
        _frameBytes = width * height * 4;
        _buffer = new byte[_frameBytes];
    }

    public CancellationToken? Token => _cts?.Token;

    public bool Start()
    {
        if (_disposed || _started) return _started;
        if (!LiveDesktopCapture.IsSupported) return false;

        _bitmap = new SKBitmap(new SKImageInfo(_width, _height, SKColorType.Bgra8888, SKAlphaType.Opaque));
        if (!LiveDesktopCapture.TryCapture(_monitorIndex, _width, _height, _scaling, _bitmap, _cropLeftPercent))
        {
            Console.WriteLine("[LiveDesktop] wallpaper host not found — falling back to the still wallpaper.");
            _bitmap.Dispose();
            _bitmap = null;
            return false;
        }

        CopyBitmap();
        _cts = new CancellationTokenSource();
        _started = true;
        _hasFrame = true;
        _nextFrameAt = Stopwatch.GetTimestamp();
        return true;
    }

    public async Task<VideoFrame> ReadFreshestAsync(CancellationToken token)
    {
        if (!_started || _disposed) return default;

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _cts.Token);
        long now = Stopwatch.GetTimestamp();
        double waitMs = (_nextFrameAt - now) * 1000.0 / Stopwatch.Frequency;
        if (waitMs > 1)
        {
            try { await Task.Delay(TimeSpan.FromMilliseconds(waitMs), linked.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return default; }
        }

        _nextFrameAt = Stopwatch.GetTimestamp() + (long)(Stopwatch.Frequency / (double)_fps);

        if (_bitmap != null && LiveDesktopCapture.TryCapture(_monitorIndex, _width, _height, _scaling, _bitmap, _cropLeftPercent))
        {
            CopyBitmap();
            _hasFrame = true;
            return new VideoFrame(_buffer, 0, ended: false);
        }

        // Keep the last good frame rather than tearing down playback on a transient miss.
        return _hasFrame
            ? new VideoFrame(_buffer, 0, ended: false, repeat: true)
            : default;
    }

    public void Release(in VideoFrame frame)
    {
        // The buffer is owned by this stream and reused every frame.
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _started = false;
        try { _cts?.Cancel(); } catch { /* ignore */ }
        _cts?.Dispose();
        _bitmap?.Dispose();
        _bitmap = null;
    }

    private void CopyBitmap()
    {
        Marshal.Copy(_bitmap.GetPixels(), _buffer, 0, _frameBytes);
    }
}
