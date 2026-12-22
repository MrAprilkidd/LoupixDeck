using LoupixDeck.Commands.Base;
using LoupixDeck.Controllers;
using LoupixDeck.PluginSdk;
using LoupixDeck.Services;
using LoupixDeck.Services.GrokBot;

namespace LoupixDeck.Commands;

/// <summary>
/// Triggers a Grok Bot webhook in the background. Open-in-app is opt-in; the
/// default never launches a browser or takes the foreground.
/// </summary>
[Command(
    GrokBotCommand.CommandName,
    "Grok Bot Shortcut",
    "Grok Bot",
    "({Bot}, {Mode}, {Target}, {Method}, {Token Env}, {Headers}, {Payload})",
    ["Bot", "Mode", "Target", "Method", "Token Env", "Headers", "Payload"],
    [typeof(string), typeof(GrokBotTriggerMode), typeof(string), typeof(GrokBotHttpMethod), typeof(string), typeof(string), typeof(string)],
    ["", "Background", "", "Post", "", "", ""],
    LastParameterTakesRest = true,
    Icon = "\U000F08B6",
    Description = "Trigger a Grok Bot in the background without stealing game focus")]
public sealed class GrokBotCommand(IDeviceController controller) : IExecutableCommand
{
    public const string CommandName = "GrokBot.Trigger";

    public async Task Execute(string[] parameters)
    {
        GrokBotRequest request = GrokBotTrigger.Parse(parameters);
        bool ok = await GrokBotTrigger.ExecuteAsync(request).ConfigureAwait(false);

        if (ButtonDispatchScope.Target == ButtonTargets.TouchButton && ButtonDispatchScope.SourceIndex is { } index)
            controller.FlashTouchStatus(index, ok);
    }
}
