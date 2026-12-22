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
    private readonly LoupixDeck.Models.LoupedeckConfig _config;
    private readonly LoupixDeck.Controllers.IDeviceController _controller;
    private int _page;
    private MixerTab _tab = MixerTab.Apps;
    private readonly object _holdGate = new();
    private int? _heldDial;
    private long _holdStarted;
    private Timer _holdTimer;
    private string _unbindFlash;
    private int? _unbindFlashDial;

    public MixerFolderProvider(IHomeDeckAudioService audio, HomeDeckMixerService mixer,
        IFolderNavigationService folderNav, LoupixDeck.Models.LoupedeckConfig config = null,
        LoupixDeck.Controllers.IDeviceController controller = null)
    {
        _audio = audio;
        _mixer = mixer;
        _folderNav = folderNav;
        _config = config;
        _controller = controller;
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
        lock (_holdGate) CancelHold();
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
                    Label = DialStatus(captured),
                    GetValue = () => ReadValue(captured),
                    OnLeft = () => Turn(captured, -1),
                    OnRight = () => Turn(captured, 1),
                    OnPress = () => Press(captured),
                    OnRelease = () => Release(captured)
                };
        }

        return map;
    }

    private AdjustmentValue? ReadValue(int dial)
    {
        string target = _mixer.DialTarget(dial);
        if (target == null) return null;
        if (_heldDial == dial || _unbindFlashDial == dial)
            return new AdjustmentValue(double.NaN, DialStatus(dial));

        if (target.StartsWith("setting:", StringComparison.OrdinalIgnoreCase))
        {
            var entry = LoupixDeck.Services.HomeDeckSettings.HomeDeckSettingsCatalog.Find(_config, target["setting:".Length..]);
            if (entry == null) return new AdjustmentValue(double.NaN, "Idle");
            int percent = entry.Read();
            return new AdjustmentValue(percent / 100.0, $"{percent}%");
        }

        if (!_audio.TryGetVolume(target, out float volume, out bool muted, out string label, out bool running))
            return new AdjustmentValue(double.NaN, _mixer.DialLabel(dial));

        if (!running) return new AdjustmentValue(double.NaN, label ?? "Idle");
        return new AdjustmentValue(volume, muted ? "MUTE" : $"{(int)Math.Round(volume * 100)}%");
    }

    private Task Turn(int dial, int ticks)
    {
        string target = _mixer.DialTarget(dial);
        if (target != null && target.StartsWith("setting:", StringComparison.OrdinalIgnoreCase))
        {
            var entry = LoupixDeck.Services.HomeDeckSettings.HomeDeckSettingsCatalog.Find(_config, target["setting:".Length..]);
            if (entry != null)
            {
                entry.Write(LoupixDeck.Services.HomeDeckSettings.HomeDeckSettingsCatalog.StepBy(entry.Read(), ticks));
                try { _controller?.SaveConfig(); }
                catch (Exception ex) { Console.WriteLine($"[HomeDeck.Mixer] save failed: {ex.Message}"); }
            }
        }
        else if (target != null)
        {
            _audio.Adjust(target, ticks);
        }

        EntriesChanged?.Invoke();
        return Task.CompletedTask;
    }

    private Task Press(int dial)
    {
        if (_mixer.IsLinked(dial) && _mixer.LinkingDial != dial)
        {
            StartHold(dial);
            return Task.CompletedTask;
        }

        _mixer.BeginOrCancelLink(dial);
        EntriesChanged?.Invoke();
        return Task.CompletedTask;
    }

    private Task Release(int dial)
    {
        bool completed;
        lock (_holdGate)
        {
            if (_heldDial != dial) return Task.CompletedTask;
            completed = HoldSecondsLeft() <= 0;
            CancelHold();
        }

        if (completed)
        {
            FinishUnbind(dial);
            return Task.CompletedTask;
        }

        _mixer.BeginOrCancelLink(dial);
        EntriesChanged?.Invoke();
        return Task.CompletedTask;
    }

    private void StartHold(int dial)
    {
        lock (_holdGate)
        {
            CancelHold();
            _heldDial = dial;
            _holdStarted = Environment.TickCount64;
            _holdTimer = new Timer(_ => OnHoldTick(), null, 200, 200);
        }

        EntriesChanged?.Invoke();
    }

    private void OnHoldTick()
    {
        int? dial;
        lock (_holdGate)
        {
            dial = _heldDial;
            if (dial == null) return;
            if (HoldSecondsLeft() > 0)
            {
                EntriesChanged?.Invoke();
                return;
            }

            CancelHold();
        }

        FinishUnbind(dial.Value);
    }

    private void FinishUnbind(int dial)
    {
        _mixer.Unbind(dial);
        _unbindFlashDial = dial;
        _unbindFlash = "Unbound";
        EntriesChanged?.Invoke();
        _ = ClearUnbindFlashAsync(dial);
    }

    private async Task ClearUnbindFlashAsync(int dial)
    {
        await Task.Delay(900);
        if (_unbindFlashDial != dial) return;
        _unbindFlashDial = null;
        _unbindFlash = null;
        EntriesChanged?.Invoke();
    }

    private int HoldSecondsLeft()
    {
        if (_heldDial == null) return 0;
        int elapsed = (int)((Environment.TickCount64 - _holdStarted) / 1000);
        return Math.Max(0, 3 - elapsed);
    }

    private void CancelHold()
    {
        _heldDial = null;
        _holdTimer?.Dispose();
        _holdTimer = null;
    }

    private string DialStatus(int dial)
    {
        if (_unbindFlashDial == dial && !string.IsNullOrEmpty(_unbindFlash))
            return _unbindFlash;
        if (_heldDial == dial)
        {
            int left = HoldSecondsLeft();
            return left > 0 ? $"Unbinding {left}" : "Unbinding 1";
        }

        return _mixer.DialLabel(dial);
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
