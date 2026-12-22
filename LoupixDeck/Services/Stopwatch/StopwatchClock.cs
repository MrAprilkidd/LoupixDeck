namespace LoupixDeck.Services.TileStopwatch;

public enum StopwatchState
{
    Zero,
    Running,
    Paused
}

/// <summary>
/// Process-wide stopwatch. Display and execute paths use different command
/// instances, so the state lives here rather than on the command object.
/// </summary>
public static class StopwatchClock
{
    private static readonly Lock Gate = new();
    private static TimeSpan _accumulated;
    private static DateTime? _startedUtc;

    /// <summary>Test hook. Production uses <see cref="DateTime.UtcNow"/>.</summary>
    public static Func<DateTime> UtcNow { get; set; } = static () => DateTime.UtcNow;

    public static StopwatchState State
    {
        get
        {
            lock (Gate)
            {
                if (_startedUtc != null)
                    return StopwatchState.Running;
                return _accumulated > TimeSpan.Zero ? StopwatchState.Paused : StopwatchState.Zero;
            }
        }
    }

    public static TimeSpan Elapsed
    {
        get
        {
            lock (Gate)
                return ElapsedUnlocked();
        }
    }

    public static void Toggle()
    {
        lock (Gate)
        {
            if (_startedUtc != null)
            {
                _accumulated = ElapsedUnlocked();
                _startedUtc = null;
            }
            else
            {
                _startedUtc = UtcNow();
            }
        }
    }

    public static void Reset()
    {
        lock (Gate)
        {
            _accumulated = TimeSpan.Zero;
            _startedUtc = null;
        }
    }

    public static string Format(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero)
            elapsed = TimeSpan.Zero;

        int hours = (int)elapsed.TotalHours;
        if (hours > 0)
            return $"{hours}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";

        return $"{(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}";
    }

    public static string DisplayText()
    {
        string time = Format(Elapsed);
        return State switch
        {
            StopwatchState.Running => "▶ " + time,
            StopwatchState.Paused => "❚❚ " + time,
            _ => time
        };
    }

    private static TimeSpan ElapsedUnlocked()
    {
        if (_startedUtc is { } started)
            return _accumulated + (UtcNow() - started);
        return _accumulated;
    }
}
