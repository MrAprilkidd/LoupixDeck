namespace LoupixDeck.Services.HomeDeckMixer;

public enum HomeDeckAudioKind
{
    Endpoint,
    Session
}

/// <summary>One mixer tile: a BEACN/playback channel or a running app session.</summary>
public sealed class HomeDeckAudioTarget
{
    public HomeDeckAudioKind Kind { get; init; }
    public string Id { get; init; }
    public string Name { get; init; }
    public string Channel { get; init; }
    public string ProcessName { get; init; }
    public float Volume { get; init; }
    public bool Muted { get; init; }
    public bool Running { get; init; } = true;

    public string LinkKind => Kind == HomeDeckAudioKind.Session ? "session" : "endpoint";

    public string ShortLabel
    {
        get
        {
            string text = string.IsNullOrWhiteSpace(Channel) ? Name : Channel;
            if (string.IsNullOrWhiteSpace(text)) text = Name ?? "Audio";
            return text.Length <= 10 ? text : text[..9] + "…";
        }
    }
}

public static class HomeDeckAudioFilter
{
    /// <summary>
    /// Drops BEACN noise endpoints such as <c>Mic Relay (Do Not Use)</c> and
    /// <c>Link Out</c> / <c>Link 2 Out</c>.
    /// </summary>
    public static bool IsNoiseEndpoint(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        if (name.Contains("Do Not Use", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.Contains("Link ", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
