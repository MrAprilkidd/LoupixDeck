using Avalonia.Media;
using LoupixDeck.PluginSdk;
using LoupixDeck.Services.FolderNavigation;
using FolderEntry = LoupixDeck.Services.FolderNavigation.FolderEntry;
using IFolderProvider = LoupixDeck.Services.FolderNavigation.IFolderProvider;
using RotaryOverride = LoupixDeck.Services.FolderNavigation.RotaryOverride;

namespace LoupixDeck.Services.HomeDeckMixer;

/// <summary>
/// Native mixer folder. Slots 0–7 show the active Apps, Inputs, or Outputs page.
/// The bottom row is Home plus those three tabs. The top-left dial pages the active tab.
/// </summary>
public sealed class MixerFolderProvider : IFolderProvider
{
    private readonly IHomeDeckAudioService _audio;
    private readonly HomeDeckMixerService _mixer;
    private readonly IFolderNavigationService _folderNav;
    private int _page;
    private MixerTab _tab = MixerTab.Apps;

    public MixerFolderProvider(IHomeDeckAudioService audio, HomeDeckMixerService mixer,
        IFolderNavigationService folderNav)
    {
        _audio = audio;
        _mixer = mixer;
        _folderNav = folderNav;
    }

    public string Title => "Mixer";

    public bool UsesHomeExit => false;

    public bool UsesHostBackSlot => false;

    public event Action EntriesChanged;

    public IReadOnlyDictionary<int, RotaryOverride> RotaryOverrides => BuildOverrides();

    public ISideStripSession CreateSideStripSession(SideStripContext context) => null;

    public void OnEnter()
    {
        _page = 0;
        _tab = MixerTab.Apps;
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
        int[] slots = MixerLayout.ContentSlots(grid);
        List<HomeDeckAudioTarget> targets = TargetsFor(_tab);
        int pageCount = MixerLayout.PageCount(targets.Count, slots.Length);
        _page = Math.Clamp(_page, 0, pageCount - 1);

        var entries = new List<FolderEntry>();
        AddTargets(entries, slots, targets, _page);
        AddTab(entries, MixerLayout.AppsSlot(grid), MixerTab.Apps, "Apps");
        AddTab(entries, MixerLayout.InputsSlot(grid), MixerTab.Inputs, "Inputs");
        AddTab(entries, MixerLayout.OutputsSlot(grid), MixerTab.Outputs, "Outputs");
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
                BackColor = Colors.Transparent,
                TextColor = Colors.White,
                Render = canvas => DrawTile(canvas, target, icon),
                OnPress = () => OnTilePressed(target)
            });
        }
    }

    private void AddTab(List<FolderEntry> entries, int slot, MixerTab tab, string label)
    {
        if (slot < 0) return;
        bool active = _tab == tab;
        entries.Add(new FolderEntry
        {
            SlotIndex = slot,
            BackColor = Colors.Transparent,
            TextColor = Colors.White,
            Render = canvas => DrawTab(canvas, label, active),
            OnPress = () =>
            {
                _tab = tab;
                _page = 0;
                EntriesChanged?.Invoke();
                return Task.CompletedTask;
            }
        });
    }

    private static void DrawTile(IRenderCanvas canvas, HomeDeckAudioTarget target, byte[] icon)
    {
        int w = canvas.Width;
        int h = canvas.Height;
        canvas.FillRoundedRectangle(3, 3, w - 6, h - 6, 8, new PluginColor(0, 0, 0, 70));
        canvas.DrawRoundedRectangle(2, 2, w - 4, h - 4, 8, 2, PluginColor.White);
        int iconSize = Math.Max(18, (int)(Math.Min(w, h) * 0.42f));
        int iconX = (w - iconSize) / 2;
        if (icon is { Length: > 0 })
            canvas.DrawImage(icon, iconX, 4, iconSize, iconSize);

        string name = HomeDeckAudioNames.Clean(target.Name) ?? "Audio";
        string channel = string.IsNullOrWhiteSpace(target.Channel) ? "" : target.Channel;
        int percent = (int)Math.Round(target.Volume * 100);
        PluginColor text = target.Running ? PluginColor.White : new PluginColor(160, 160, 160);

        canvas.DrawText(name, 2, iconSize + 2, w - 4, 16, text, 11, bold: true);
        if (!string.IsNullOrWhiteSpace(channel))
            canvas.DrawText(channel, 2, iconSize + 16, w - 4, 14, new PluginColor(210, 210, 220), 10);
        canvas.DrawText($"{percent}%", 2, h - 18, w - 4, 16, text, 12, bold: true);

        // One mute control per source: tapping the tile. The mark is status only.
        if (target.Muted)
            canvas.DrawText("MUTE", 2, h - 32, w - 4, 14, new PluginColor(255, 120, 120), 10, bold: true);
    }

    private static void DrawTab(IRenderCanvas canvas, string label, bool active)
    {
        int w = canvas.Width;
        int h = canvas.Height;
        canvas.FillRoundedRectangle(3, 3, w - 6, h - 6, 8, new PluginColor(0, 0, 0, 70));
        PluginColor outline = active ? new PluginColor(120, 210, 255) : PluginColor.White;
        canvas.DrawRoundedRectangle(2, 2, w - 4, h - 4, 8, active ? 4 : 2, outline);
        canvas.DrawText(label, 4, 0, w - 8, h, PluginColor.White, 14, bold: true);
    }

    private List<HomeDeckAudioTarget> TargetsFor(MixerTab tab) => tab switch
    {
        MixerTab.Inputs => _audio.ListTargets()
            .Where(t => t.SystemChannel && t.Flow == HomeDeckAudioFlow.Input)
            .ToList(),
        MixerTab.Outputs => _audio.ListTargets()
            .Where(t => t.SystemChannel && t.Flow == HomeDeckAudioFlow.Output)
            .ToList(),
        _ => _audio.ListTargets()
            .Where(t => t.Kind == HomeDeckAudioKind.Session && !t.SystemSounds && !t.SystemChannel)
            .ToList()
    };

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
        int pageCount = CurrentPageCount();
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
        int pageCount = CurrentPageCount();
        int page = Math.Clamp(_page, 0, Math.Max(0, pageCount - 1));
        return $"Pg {page + 1}/{pageCount}";
    }

    private int CurrentPageCount()
    {
        int[] slots = MixerLayout.ContentSlots(_folderNav.Grid);
        return MixerLayout.PageCount(TargetsFor(_tab).Count, slots.Length);
    }

    private void OnAudioChanged() => EntriesChanged?.Invoke();
}
