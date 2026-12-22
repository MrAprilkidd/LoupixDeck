namespace LoupixDeck.Services.HomeDeckMixer;

public enum HomeDeckAudioKind
{
    Endpoint,
    Session
}

/// <summary>Which mixer page a target belongs on.</summary>
public enum HomeDeckAudioFlow
{
    System,
    Output,
    Input
}

/// <summary>One mixer tile: a running program, or a system volume control.</summary>
public sealed class HomeDeckAudioTarget
{
    public HomeDeckAudioKind Kind { get; init; }
    public HomeDeckAudioFlow Flow { get; init; }
    public string Id { get; init; }
    public string Name { get; init; }
    public string Channel { get; init; }
    public string ProcessName { get; init; }
    public int ProcessId { get; init; }
    public string IconPath { get; init; }
    public float Volume { get; init; }
    public bool Muted { get; init; }
    public bool Running { get; init; } = true;
    public bool SystemSounds { get; init; }

    /// <summary>True for a playback or capture endpoint shown on the mixer system row.</summary>
    public bool SystemChannel { get; init; }

    public string LinkKind => Kind == HomeDeckAudioKind.Session ? "session" : "endpoint";

    public string ShortLabel
    {
        get
        {
            string text = HomeDeckAudioNames.Clean(string.IsNullOrWhiteSpace(Name) ? Channel : Name);
            if (string.IsNullOrWhiteSpace(text)) text = "Audio";
            return text.Length <= 10 ? text : text[..9] + "…";
        }
    }
}

/// <summary>Shortens Windows and BEACN device names for the mixer tiles.</summary>
public static class HomeDeckAudioNames
{
    public static string Clean(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return name;

        string text = name.Trim();
        // Drop parenthetical suffixes, including nested text such as Realtek(R).
        int open = text.IndexOf('(');
        int close = text.LastIndexOf(')');
        if (open >= 0)
            text = (close > open ? text[..open] + text[(close + 1)..] : text[..open]).Trim();

        text = StripBeaconFluff(text);
        text = string.Join(' ', text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
        return string.IsNullOrWhiteSpace(text) ? name.Trim() : text;
    }

    private static string StripBeaconFluff(string text)
    {
        string[] fluff =
        [
            "BEACN Studio",
            "BEACN Mix Create",
            "BEACN Mix",
            "Beacon Studio",
            "Beacon Mix Create",
            "Beacon Mix"
        ];

        foreach (string bit in fluff)
        {
            int at = text.IndexOf(bit, StringComparison.OrdinalIgnoreCase);
            if (at < 0) continue;
            text = (text[..at] + text[(at + bit.Length)..]).Trim(' ', '-', '–');
        }

        // "2- Headphones" leftovers after a BEACN prefix was removed.
        if (text.Length > 2 && char.IsDigit(text[0]) && text[1] == '-')
            text = text[2..].Trim();

        return text;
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
