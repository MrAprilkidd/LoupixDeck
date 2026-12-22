namespace LoupixDeck.Services.HomeDeckMixer;

/// <summary>
/// Native playback mixer. Windows uses Core Audio; other platforms return an empty list
/// and ignore volume writes.
/// </summary>
public interface IHomeDeckAudioService
{
    bool IsSupported { get; }

    event Action Changed;

    IReadOnlyList<HomeDeckAudioTarget> ListTargets();

    HomeDeckAudioTarget Find(string kind, string id, string processName = null);

    bool TryGetVolume(string target, out float volume, out bool muted, out string label, out bool running);

    bool Adjust(string target, int ticks, float step = 0.02f);

    bool ToggleMute(string target);

    void StartWatching();

    void StopWatching();
}
