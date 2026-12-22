using Avalonia.Media;
using LoupixDeck.PluginSdk;
using LoupixDeck.Services.FolderNavigation;
using FolderEntry = LoupixDeck.Services.FolderNavigation.FolderEntry;
using IFolderProvider = LoupixDeck.Services.FolderNavigation.IFolderProvider;
using RotaryOverride = LoupixDeck.Services.FolderNavigation.RotaryOverride;

namespace LoupixDeck.Services.HomeDeckMixer;

/// <summary>
/// Native mixer folder. Apps fill the top rows, system outputs and inputs sit on the
/// bottom row, and the top-left dial pages while the mixer is open.
/// </summary>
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

    public bool UsesHomeExit => true;

    public event Action EntriesChanged;

    public IReadOnlyDictionary<int, RotaryOverride> RotaryOverrides => BuildOverrides();

    public ISideStripSession CreateSideStripSession(SideStripContext context) => null;

    public void OnEnter()
    {
        _page = 0;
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
        int[] appSlots = MixerLayout.AppSlots(grid);
        int[] systemSlots = MixerLayout.SystemSlots(grid);
        List<HomeDeckAudioTarget> apps = AppTargets();
        List<HomeDeckAudioTarget> system = SystemTargets();
        int pageCount = MixerLayout.PageCount(apps.Count, system.Count, appSlots.Length, systemSlots.Length);
        _page = Math.Clamp(_page, 0, pageCount - 1);

        var entries = new List<FolderEntry>();
        AddTargets(entries, appSlots, apps, _page);
        AddTargets(entries, systemSlots, system, _page);
        return entries;
    }

    private void AddTargets(List<FolderEntry> entries, int[] slots, List<HomeDeckAudioTarget> targets, int page)
    {
        int start = page * slots.Length;
        for (int i = 0; i < slots.Length && start + i < targets.Count; i++)
        {
            HomeDeckAudioTarget target = targets[start + i];
            byte[] icon = HomeDeckAppIcons.PngFor(target);
            entries.Add(new FolderEntry
            {
                SlotIndex = slots[i],
                BackColor = TileColor(target),
                TextColor = Colors.White,
                Render = canvas => DrawTile(canvas, target, icon),
                OnPress = () => OnTilePressed(target)
            });
        }
    }

    private static void DrawTile(IRenderCanvas canvas, HomeDeckAudioTarget target, byte[] icon)
    {
        int w = canvas.Width;
        int h = canvas.Height;
        int iconSize = Math.Max(18, (int)(Math.Min(w, h) * 0.42f));
        int iconX = (w - iconSize) / 2;
        if (icon is { Length: > 0 })
            canvas.DrawImage(icon, iconX, 4, iconSize, iconSize);

        string name = HomeDeckAudioNames.Clean(target.Name) ?? "Audio";
        string channel = string.IsNullOrWhiteSpace(target.Channel) ? "" : target.Channel;
        int percent = (int)Math.Round(target.Volume * 100);
        string level = target.Muted ? "MUTE" : $"{percent}%";
        PluginColor text = target.Running ? PluginColor.White : new PluginColor(160, 160, 160);

        canvas.DrawText(name, 2, iconSize + 2, w - 4, 16, text, 11, bold: true);
        if (!string.IsNullOrWhiteSpace(channel))
            canvas.DrawText(channel, 2, iconSize + 16, w - 4, 14, new PluginColor(210, 210, 220), 10);
        canvas.DrawText(level, 2, h - 18, w - 4, 16, target.Muted ? new PluginColor(255, 120, 120) : text, 12, bold: true);
    }

    private List<HomeDeckAudioTarget> AppTargets() =>
        _audio.ListTargets()
            .Where(t => t.Kind == HomeDeckAudioKind.Session && !t.SystemSounds && !t.SystemChannel)
            .ToList();

    private List<HomeDeckAudioTarget> SystemTargets() =>
        _audio.ListTargets().Where(t => t.SystemChannel).ToList();

    private static Color TileColor(HomeDeckAudioTarget target)
    {
        if (target.Muted) return Color.FromRgb(72, 24, 24);
        if (target.SystemChannel)
        {
            return target.Flow == HomeDeckAudioFlow.Input
                ? Color.FromRgb(120, 68, 18)
                : Color.FromRgb(18, 72, 44);
        }

        return target.Flow == HomeDeckAudioFlow.Input
            ? Color.FromRgb(120, 68, 18)
            : Color.FromRgb(14, 64, 104);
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
            map[dial] = captured == HomeDeckMixerService.PinnedDial
                ? new RotaryOverride
                {
                    Label = PageLabel(),
                    GetValue = () => new AdjustmentValue(double.NaN, PageLabel()),
                    OnLeft = () => StepPage(-1),
                    OnRight = () => StepPage(1)
                }
                : new RotaryOverride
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
        _mixer.BeginOrCancelLink(dial);
        EntriesChanged?.Invoke();
        return Task.CompletedTask;
    }

    private Task StepPage(int direction)
    {
        FolderGrid grid = _folderNav.Grid;
        int pageCount = MixerLayout.PageCount(
            AppTargets().Count,
            SystemTargets().Count,
            MixerLayout.AppSlots(grid).Length,
            MixerLayout.SystemSlots(grid).Length);
        int next = Math.Clamp(_page + direction, 0, Math.Max(0, pageCount - 1));
        if (next != _page)
        {
            _page = next;
            EntriesChanged?.Invoke();
        }

        return Task.CompletedTask;
    }

    private string PageLabel()
    {
        FolderGrid grid = _folderNav.Grid;
        int pageCount = MixerLayout.PageCount(
            AppTargets().Count,
            SystemTargets().Count,
            MixerLayout.AppSlots(grid).Length,
            MixerLayout.SystemSlots(grid).Length);
        int page = Math.Clamp(_page, 0, Math.Max(0, pageCount - 1));
        return $"Pg {page + 1}/{pageCount}";
    }

    private void OnAudioChanged() => EntriesChanged?.Invoke();
}
