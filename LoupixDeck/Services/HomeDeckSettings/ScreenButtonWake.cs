namespace LoupixDeck.Services.HomeDeckSettings;

/// <summary>
/// Screen-button opacity: dimmed tiles wake to full opacity on input, then fade back
/// after a minute of inactivity. A Screen Buttons dial turn previews the dim level.
/// </summary>
public sealed class ScreenButtonWake
{
    public const int IdleMilliseconds = 60_000;
    public const int FadeMilliseconds = 450;

    private int _displayed = 100;
    private int _target = 100;
    private long _fadeStarted;
    private int _fadeFrom = 100;
    private long _lastInteraction;
    private bool _awake;
    private bool _preview;

    public int Displayed => _displayed;

    public void PreviewDimLevel(int dimLevel, long now)
    {
        _preview = true;
        _awake = false;
        SetTarget(dimLevel, now, immediate: true);
    }

    public void NoteInteraction(int dimLevel, long now)
    {
        _preview = false;
        _lastInteraction = now;
        if (dimLevel >= 100)
        {
            _awake = false;
            SetTarget(100, now, immediate: true);
            return;
        }

        _awake = true;
        SetTarget(100, now, immediate: false);
    }

    /// <summary>Advances the fade. Returns true when the displayed opacity changed.</summary>
    public bool Tick(int dimLevel, long now)
    {
        dimLevel = Math.Clamp(dimLevel, 0, 100);
        if (!_preview && _awake && now - _lastInteraction >= IdleMilliseconds)
        {
            _awake = false;
            SetTarget(dimLevel, now, immediate: false);
        }
        else if (!_preview && !_awake && _target != dimLevel && _target != 100)
        {
            SetTarget(dimLevel, now, immediate: false);
        }

        if (_displayed == _target) return false;

        int elapsed = (int)Math.Max(0, now - _fadeStarted);
        int next = elapsed >= FadeMilliseconds
            ? _target
            : _fadeFrom + (_target - _fadeFrom) * elapsed / FadeMilliseconds;
        if (next == _displayed) return false;
        _displayed = next;
        return true;
    }

    public static int Step(int from, int target, int elapsedMs, int fadeMs = FadeMilliseconds)
    {
        if (elapsedMs >= fadeMs) return target;
        if (elapsedMs <= 0) return from;
        return from + (target - from) * elapsedMs / fadeMs;
    }

    private void SetTarget(int target, long now, bool immediate)
    {
        target = Math.Clamp(target, 0, 100);
        _target = target;
        _fadeFrom = _displayed;
        _fadeStarted = now;
        if (immediate)
            _displayed = target;
    }
}
