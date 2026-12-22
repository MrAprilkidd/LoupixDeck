namespace LoupixDeck.Services.Animation;

/// <summary>
/// A source of panel-sized BGRA frames for <see cref="WallpaperAnimationSource"/>:
/// an ffmpeg clip, or a live desktop / Wallpaper Engine capture.
/// </summary>
public interface IWallpaperFrameStream : IDisposable
{
    /// <summary>Token cancelled when the stream stops, or null before <see cref="Start"/>.</summary>
    CancellationToken? Token { get; }

    /// <summary>Begins producing frames. False when nothing can be captured or decoded.</summary>
    bool Start();

    /// <summary>The freshest frame, or a frameless result when none is ready.</summary>
    Task<VideoFrame> ReadFreshestAsync(CancellationToken token);

    /// <summary>Returns a presented frame to the stream.</summary>
    void Release(in VideoFrame frame);
}
