using LoupixDeck.Commands.Base;
using SkiaSharp;

namespace LoupixDeck.Commands.DynamicText;

[Command("DynamicText.Clock", "Clock", "Dynamic Text",
    parameterTemplate: "({Format})",
    parameterNames: ["Format"],
    parameterTypes: [typeof(string)])]
public class ClockCommand : IDynamicImageProvider
{
    public TimeSpan UpdateInterval => TimeSpan.FromSeconds(1);

    public bool Render(string[] parameters, SKCanvas canvas, int width, int height)
    {
        if (canvas == null || width <= 0 || height <= 0) return false;
        ClockDateTile.Draw(canvas, width, height, DateTime.Now);
        return true;
    }

    public Task Execute(string[] parameters) => Task.CompletedTask;
}

[Command(
    HomeDeckClockDateCommand.CommandName,
    "Clock and Date",
    "Home Deck",
    Icon = "\U000F0954",
    Description = "Shows the time, month and day, and numeric date on one tile")]
public sealed class HomeDeckClockDateCommand : IDynamicImageProvider
{
    public const string CommandName = "HomeDeck.ClockDate";

    public TimeSpan UpdateInterval => TimeSpan.FromSeconds(1);

    public bool Render(string[] parameters, SKCanvas canvas, int width, int height)
    {
        if (canvas == null || width <= 0 || height <= 0) return false;
        ClockDateTile.Draw(canvas, width, height, DateTime.Now);
        return true;
    }

    public Task Execute(string[] parameters) => Task.CompletedTask;
}
