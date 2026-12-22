using Avalonia.Media;
using LoupixDeck.PluginSdk;
using LoupixDeck.Services.FolderNavigation;
using FolderEntry = LoupixDeck.Services.FolderNavigation.FolderEntry;
using IFolderProvider = LoupixDeck.Services.FolderNavigation.IFolderProvider;
using RotaryOverride = LoupixDeck.Services.FolderNavigation.RotaryOverride;

namespace LoupixDeck.Services.HomeDeckMixer;

/// <summary>Native mixer folder: BEACN channels and running app sessions.</summary>
public sealed class MixerFolderProvider : IFolderProvider
{
    private readonly IHomeDeckAudioService _audio;
    private readonly HomeDeckMixerService _mixer;
    private readonly IFolderNavigationService _folderNav;
    private int _page;

    public MixerFolderProvider(IHomeDeckAudioService audio, HomeDeckMixerService mixer,
        IFolderNavigationService folderNav)
    {
        _audio = audio;
        _mixer = mixer;
        _folderNav = folderNav;
    }

    public string Title => "Mixer";

    public event Action EntriesChanged;

    public IReadOnlyDictionary<int, RotaryOverride> RotaryOverrides => BuildOverrides();

    public ISideStripSession CreateSideStripSession(SideStripContext context) => null;

    public void OnEnter()
    {
        _audio.StartWatching();
        _audio.Changed += OnAudioChanged;
        _mixer.Changed += OnAudioChanged;
        _mixer.ApplyActiveBank();
    }

    public void OnExit()
    {
        _audio.Changed -= OnAudioChanged;
        _mixer.Changed -= OnAudioChanged;
        _mixer.CancelLink();
        _audio.StopWatching();
        _mixer.ApplyActiveBank();
    }

    public IReadOnlyList<FolderEntry> BuildEntries()
    {
        FolderGrid grid = _folderNav.Grid;
        var targets = _audio.ListTargets();
        var slots = ContentSlots(grid);
        int pageSize = slots.Count;
        int pageCount = Math.Max(1, (int)Math.Ceiling(targets.Count / (double)Math.Max(1, pageSize)));
        _page = Math.Clamp(_page, 0, pageCount - 1);

        var entries = new List<FolderEntry>();
        int start = _page * pageSize;
        for (int i = 0; i < pageSize && start + i < targets.Count; i++)
        {
            HomeDeckAudioTarget target = targets[start + i];
            int percent = (int)Math.Round(target.Volume * 100);
            string mute = target.Muted ? " MUTE" : "";
            string idle = target.Running ? "" : " idle";
            entries.Add(new FolderEntry
            {
                SlotIndex = slots[i],
                Text = $"{target.Name}\n{target.Channel} {percent}%{mute}{idle}",
                TextSize = 12,
                Bold = true,
                BackColor = target.Muted ? Color.FromRgb(60, 20, 20) : Color.FromRgb(16, 16, 20),
                TextColor = target.Running ? Colors.White : Color.FromRgb(140, 140, 140),
                OnPress = () => OnTilePressed(target)
            });
        }

        if (pageCount > 1)
        {
            entries.Add(new FolderEntry
            {
                SlotIndex = grid.NextSlotIndex,
                Text = "Next",
                Bold = true,
                OnPress = () =>
                {
                    _page = (_page + 1) % pageCount;
                    EntriesChanged?.Invoke();
                    return Task.CompletedTask;
                }
            });
        }

        return entries;
    }

    private Task OnTilePressed(HomeDeckAudioTarget target)
    {
        if (_mixer.LinkingDial != null)
        {
            _mixer.TryLink(target);
            return Task.CompletedTask;
        }

        _audio.ToggleMute($"{target.LinkKind}:{target.Id}");
        EntriesChanged?.Invoke();
        return Task.CompletedTask;
    }

    private Dictionary<int, RotaryOverride> BuildOverrides()
    {
        var map = new Dictionary<int, RotaryOverride>();
        for (int dial = 0; dial < 6; dial++)
        {
            int captured = dial;
            map[dial] = new RotaryOverride
            {
                Label = _mixer.DialLabel(captured),
                GetValue = () => ReadValue(captured),
                OnLeft = () => Turn(captured, -1),
                OnRight = () => Turn(captured, 1),
                OnPress = () => Press(captured)
            };
        }

        return map;
    }

    private AdjustmentValue? ReadValue(int dial)
    {
        string target = _mixer.DialTarget(dial);
        if (target == null) return null;
        if (!_audio.TryGetVolume(target, out float volume, out bool muted, out string label, out bool running))
            return new AdjustmentValue(double.NaN, _mixer.DialLabel(dial));

        if (!running) return new AdjustmentValue(double.NaN, label ?? "Idle");
        return new AdjustmentValue(volume, muted ? "MUTE" : $"{(int)Math.Round(volume * 100)}%");
    }

    private Task Turn(int dial, int ticks)
    {
        string target = _mixer.DialTarget(dial);
        if (target != null) _audio.Adjust(target, ticks);
        EntriesChanged?.Invoke();
        return Task.CompletedTask;
    }

    private Task Press(int dial)
    {
        if (dial == HomeDeckMixerService.PinnedDial)
        {
            _audio.ToggleMute("@default");
            EntriesChanged?.Invoke();
            return Task.CompletedTask;
        }

        _mixer.BeginOrCancelLink(dial);
        EntriesChanged?.Invoke();
        return Task.CompletedTask;
    }

    private void OnAudioChanged() => EntriesChanged?.Invoke();

    private static List<int> ContentSlots(FolderGrid grid)
    {
        var slots = new List<int>();
        for (int i = 0; i < grid.GridSlots; i++)
        {
            if (i == grid.BackSlotIndex || i == grid.NextSlotIndex) continue;
            slots.Add(i);
        }

        return slots;
    }
}
