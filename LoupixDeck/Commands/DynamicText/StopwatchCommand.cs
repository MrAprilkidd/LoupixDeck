using LoupixDeck.Commands.Base;
using LoupixDeck.Services;
using LoupixDeck.Services.Macros;
using LoupixDeck.Services.TileStopwatch;
using SkiaSharp;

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
public sealed class StopwatchCommand(IDynamicTextManager dynamicText) : IDynamicImageProvider
{
    public const string CommandName = "DynamicText.Stopwatch";
    public const int HoldResetMilliseconds = 700;

    public TimeSpan UpdateInterval => TimeSpan.FromMilliseconds(100);

    public bool Render(string[] parameters, SKCanvas canvas, int width, int height)
    {
        if (canvas == null || width <= 0 || height <= 0) return false;
        StopwatchTile.Draw(canvas, width, height, StopwatchClock.Elapsed, StopwatchClock.State);
        return true;
    }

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

/// <summary>Subtle stopwatch face: time text and a thin seconds sweep while it runs.</summary>
public static class StopwatchTile
{
    public static float SweepDegrees(TimeSpan elapsed) =>
        (float)(elapsed.TotalSeconds % 60.0 * 6.0);

    public static void Draw(SKCanvas canvas, int width, int height, TimeSpan elapsed, StopwatchState state)
    {
        canvas.Clear(SKColors.Transparent);

        string time = StopwatchClock.Format(elapsed);
        using var textPaint = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var font = new SKFont(SKTypeface.FromFamilyName(null, SKFontStyle.Bold), Math.Max(12f, height * 0.22f))
        {
            Edging = SKFontEdging.Antialias,
            Subpixel = true
        };
        canvas.DrawText(time, width / 2f, height * 0.58f, SKTextAlign.Center, font, textPaint);

        if (state == StopwatchState.Zero) return;

        float inset = Math.Max(5f, Math.Min(width, height) * 0.08f);
        var rect = new SKRect(inset, inset, width - inset, height - inset);
        using var track = new SKPaint
        {
            Color = new SKColor(255, 255, 255, 70),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.4f,
            IsAntialias = true
        };
        canvas.DrawRoundRect(rect, 8, 8, track);

        if (state != StopwatchState.Running && state != StopwatchState.Paused) return;

        using var sweep = new SKPaint
        {
            Color = new SKColor(255, 255, 255, state == StopwatchState.Running ? (byte)210 : (byte)140),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.6f,
            StrokeCap = SKStrokeCap.Round,
            IsAntialias = true
        };
        canvas.DrawArc(rect, -90, SweepDegrees(elapsed), false, sweep);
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
