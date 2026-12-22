using Avalonia.Media;
using LoupixDeck.Controllers;
using LoupixDeck.Models;
using LoupixDeck.PluginSdk;
using LoupixDeck.Services.FolderNavigation;
using LoupixDeck.Services.HomeDeckMixer;
using FolderEntry = LoupixDeck.Services.FolderNavigation.FolderEntry;
using IFolderProvider = LoupixDeck.Services.FolderNavigation.IFolderProvider;
using RotaryOverride = LoupixDeck.Services.FolderNavigation.RotaryOverride;

namespace LoupixDeck.Services.HomeDeckSettings;

/// <summary>
/// Settings folder. Tiles show each setting; dials use the same bank linking as the mixer.
/// Dial 0 pages the tiles. Home is the physical far-left circle button.
/// </summary>
public sealed class SettingsFolderProvider : IFolderProvider
{
    private readonly LoupedeckConfig _config;
    private readonly IDeviceController _controller;
    private readonly IFolderNavigationService _folderNav;
    private readonly HomeDeckMixerService _mixer;
    private readonly IHomeDeckAudioService _audio;
    private readonly IReadOnlyList<HomeDeckSettingEntry> _entries;
    private int _page;
    private readonly object _holdGate = new();
    private int? _heldDial;
    private long _holdStarted;
    private Timer _holdTimer;
    private string _unbindFlash;
    private int? _unbindFlashDial;

    public SettingsFolderProvider(LoupedeckConfig config, IDeviceController controller,
        IFolderNavigationService folderNav, HomeDeckMixerService mixer, IHomeDeckAudioService audio)
    {
        _config = config;
        _controller = controller;
        _folderNav = folderNav;
        _mixer = mixer;
        _audio = audio;
        _entries = HomeDeckSettingsCatalog.Create(config);
    }

    public string Title => "Settings";

    public bool UsesHomeExit => false;

    public bool UsesHostBackSlot => false;

    public event Action EntriesChanged;

    public IReadOnlyDictionary<int, RotaryOverride> RotaryOverrides => BuildOverrides();

    public ISideStripSession CreateSideStripSession(SideStripContext context) => null;

    public void OnEnter()
    {
        _page = 0;
        _mixer.Changed += OnMixerChanged;
        _mixer.ApplyActiveBank();
    }

    public void OnExit()
    {
        _mixer.Changed -= OnMixerChanged;
        _mixer.CancelLink();
        lock (_holdGate) CancelHold();
        _mixer.ApplyActiveBank();
    }

    public IReadOnlyList<FolderEntry> BuildEntries()
    {
        int[] slots = MixerLayout.ContentSlots(_folderNav.Grid);
        int pageCount = MixerLayout.PageCount(_entries.Count, slots.Length);
        _page = Math.Clamp(_page, 0, pageCount - 1);
        int start = _page * slots.Length;

        var tiles = new List<FolderEntry>();
        for (int i = 0; i < slots.Length && start + i < _entries.Count; i++)
        {
            HomeDeckSettingEntry entry = _entries[start + i];
            tiles.Add(new FolderEntry
            {
                SlotIndex = slots[i],
                BackColor = Colors.Transparent,
                TextColor = Colors.White,
                Render = canvas => DrawTile(canvas, entry),
                OnPress = () => OnTilePressed(entry)
            });
        }

        return tiles;
    }

    private static void DrawTile(IRenderCanvas canvas, HomeDeckSettingEntry entry)
    {
        int w = canvas.Width;
        int h = canvas.Height;
        canvas.FillRoundedRectangle(3, 3, w - 6, h - 6, 8, new PluginColor(0, 0, 0, 70));
        canvas.DrawRoundedRectangle(2, 2, w - 4, h - 4, 8, 2, PluginColor.White);
        canvas.DrawText(entry.Label, 4, h / 2 - 22, w - 8, 20, PluginColor.White, 12, bold: true);
        canvas.DrawText($"{entry.Read()}%", 4, h / 2 + 2, w - 8, 22, PluginColor.White, 16, bold: true);
    }

    private Task OnTilePressed(HomeDeckSettingEntry entry)
    {
        if (_mixer.LinkingDial != null)
            _mixer.TryLinkSetting(entry.Id, entry.Label);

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
            HomeDeckSettingEntry entry = HomeDeckSettingsCatalog.Find(_config, target["setting:".Length..]);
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
            HomeDeckSettingEntry entry = HomeDeckSettingsCatalog.Find(_config, target["setting:".Length..]);
            if (entry != null)
            {
                entry.Write(HomeDeckSettingsCatalog.StepBy(entry.Read(), ticks));
                Persist();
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
        int pageCount = MixerLayout.PageCount(_entries.Count, MixerLayout.ContentSlots(_folderNav.Grid).Length);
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
        int pageCount = MixerLayout.PageCount(_entries.Count, MixerLayout.ContentSlots(_folderNav.Grid).Length);
        int page = Math.Clamp(_page, 0, Math.Max(0, pageCount - 1));
        return $"Pg {page + 1}/{pageCount}";
    }

    private void OnMixerChanged() => EntriesChanged?.Invoke();

    private void Persist()
    {
        try { _controller?.SaveConfig(); }
        catch (Exception ex) { Console.WriteLine($"[HomeDeck.Settings] save failed: {ex.Message}"); }
    }
}
