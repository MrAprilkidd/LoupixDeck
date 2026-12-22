using LoupixDeck.Commands.Base;
using LoupixDeck.Services;
using LoupixDeck.Services.Macros;
using LoupixDeck.Services.TileStopwatch;

namespace LoupixDeck.Commands.DynamicText;

/// <summary>
/// Touch-tile stopwatch. Tap starts or pauses; hold resets. The elapsed time is
/// drawn on the same key. No window is opened.
/// </summary>
[Command(
    StopwatchCommand.CommandName,
    "Stopwatch",
    "Dynamic Text",
    Icon = "\U000F04F0",
    Description = "Tap to start or pause; hold to reset. Shows elapsed time on the tile")]
public sealed class StopwatchCommand(IDynamicTextManager dynamicText) : IDynamicTextProvider
{
    public const string CommandName = "DynamicText.Stopwatch";
    public const int HoldResetMilliseconds = 700;

    public TimeSpan UpdateInterval => TimeSpan.FromSeconds(1);

    public string GetText(string[] parameters) => StopwatchClock.DisplayText();

    public async Task Execute(string[] parameters)
    {
        TriggerPress press = TriggerPressScope.Current;
        if (press != null)
        {
            Task hold = Task.Delay(HoldResetMilliseconds);
            Task finished = await Task.WhenAny(press.Released, hold).ConfigureAwait(false);
            if (finished == hold && press.IsHeld)
            {
                StopwatchClock.Reset();
                dynamicText.RefreshCommand(CommandName);
                return;
            }
        }

        StopwatchClock.Toggle();
        dynamicText.RefreshCommand(CommandName);
    }
}

[Command(
    StopwatchResetCommand.CommandName,
    "Reset Stopwatch",
    "Dynamic Text",
    Icon = "\U000F0450",
    Description = "Reset the stopwatch to 00:00")]
public sealed class StopwatchResetCommand(IDynamicTextManager dynamicText) : IExecutableCommand
{
    public const string CommandName = "System.StopwatchReset";

    public Task Execute(string[] parameters)
    {
        StopwatchClock.Reset();
        dynamicText.RefreshCommand(StopwatchCommand.CommandName);
        return Task.CompletedTask;
    }
}
