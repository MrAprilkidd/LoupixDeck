using LoupixDeck.PluginSdk;

namespace LoupixDeck.Services;

/// <summary>
/// Ambient button that started the current command, so a core command can flash
/// that tile without opening a window.
/// </summary>
public static class ButtonDispatchScope
{
    private static readonly AsyncLocal<State> Ambient = new();

    public static ButtonTargets Target => Ambient.Value?.Target ?? ButtonTargets.None;
    public static int? SourceIndex => Ambient.Value?.SourceIndex;

    public static IDisposable Enter(ButtonTargets target, int? sourceIndex)
    {
        State previous = Ambient.Value;
        Ambient.Value = new State(target, sourceIndex);
        return new Pop(previous);
    }

    private sealed record State(ButtonTargets Target, int? SourceIndex);

    private sealed class Pop(State previous) : IDisposable
    {
        public void Dispose() => Ambient.Value = previous;
    }
}
