using LoupixDeck.Services.TileStopwatch;

namespace LoupixDeck.Macros.Tests;

public class StopwatchClockTests
{
    public StopwatchClockTests()
    {
        StopwatchClock.UtcNow = static () => DateTime.UtcNow;
        StopwatchClock.Reset();
    }

    [Fact]
    public void Formats_minutes_and_hours()
    {
        Assert.Equal("00:00", StopwatchClock.Format(TimeSpan.Zero));
        Assert.Equal("01:23", StopwatchClock.Format(TimeSpan.FromSeconds(83)));
        Assert.Equal("1:02:15", StopwatchClock.Format(new TimeSpan(1, 2, 15)));
    }

    [Fact]
    public void Tap_starts_and_pauses_and_reset_returns_to_zero()
    {
        DateTime now = new(2026, 12, 22, 6, 0, 0, DateTimeKind.Utc);
        StopwatchClock.UtcNow = () => now;

        Assert.Equal(StopwatchState.Zero, StopwatchClock.State);
        Assert.Equal("00:00", StopwatchClock.DisplayText());

        StopwatchClock.Toggle();
        now = now.AddSeconds(83);
        Assert.Equal(StopwatchState.Running, StopwatchClock.State);
        Assert.Equal("▶ 01:23", StopwatchClock.DisplayText());

        StopwatchClock.Toggle();
        now = now.AddSeconds(10);
        Assert.Equal(StopwatchState.Paused, StopwatchClock.State);
        Assert.Equal("❚❚ 01:23", StopwatchClock.DisplayText());

        StopwatchClock.Reset();
        Assert.Equal(StopwatchState.Zero, StopwatchClock.State);
        Assert.Equal("00:00", StopwatchClock.DisplayText());
    }
}
