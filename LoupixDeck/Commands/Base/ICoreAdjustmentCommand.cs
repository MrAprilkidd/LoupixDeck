using LoupixDeck.PluginSdk;

namespace LoupixDeck.Commands.Base;

/// <summary>
/// A built-in rotary adjustment: turn applies a delta, press resets or mutes, and
/// <see cref="GetValue"/> feeds the side-strip indicator.
/// </summary>
public interface ICoreAdjustmentCommand : IExecutableCommand
{
    Task ApplyAdjustment(string[] parameters, int ticks);

    Task ApplyReset(string[] parameters);

    AdjustmentValue? GetValue(string[] parameters);
}
