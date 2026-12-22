using Avalonia.Media;
using LoupixDeck.PluginSdk;
using LoupixDeck.Services.FolderNavigation;
using FolderEntry = LoupixDeck.Services.FolderNavigation.FolderEntry;
using IFolderProvider = LoupixDeck.Services.FolderNavigation.IFolderProvider;
using RotaryOverride = LoupixDeck.Services.FolderNavigation.RotaryOverride;

namespace LoupixDeck.Services.HomeDeckMixer;

/// <summary>Native mixer folder: system volume, output programs, and input programs.</summary>
public sealed class MixerFolderProvider : IFolderProvider
{
    private readonly IHomeDeckAudioService _audio;
    private readonly HomeDeckMixerService _mixer;
    private readonly IFolderNavigationService _folderNav;
    private int _page;
    private HomeDeckAudioFlow _view = HomeDeckAudioFlow.System;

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
        var targets = _audio.ListTargets().Where(t => t.Flow == _view).ToList();
        var slots = ContentSlots(grid);
        // Three page switches, plus Prev when the list needs more than one page.
        int reserved = 3;
        int provisionalSize = Math.Max(1, slots.Count - reserved);
        int pageCount = Math.Max(1, (int)Math.Ceiling(Math.Max(targets.Count, 1) / (double)provisionalSize));
        bool multiPage = targets.Count > provisionalSize;
        if (multiPage)
        {
            reserved = 4;
            provisionalSize = Math.Max(1, slots.Count - reserved);
            pageCount = Math.Max(1, (int)Math.Ceiling(targets.Count / (double)provisionalSize));
        }

        int pageSize = provisionalSize;
        _page = Math.Clamp(_page, 0, pageCount - 1);

        var entries = new List<FolderEntry>();
        AddPageSwitch(entries, slots, 0, HomeDeckAudioFlow.System, "System");
        AddPageSwitch(entries, slots, 1, HomeDeckAudioFlow.Output, "Outputs");
        AddPageSwitch(entries, slots, 2, HomeDeckAudioFlow.Input, "Inputs");

        if (targets.Count == 0 && slots.Count > 3)
        {
            entries.Add(new FolderEntry
            {
                SlotIndex = slots[3],
                Text = EmptyPageText(),
                TextSize = 12,
                Bold = true,
                BackColor = TileColor(new HomeDeckAudioTarget { Flow = _view }),
                TextColor = Colors.White
            });
        }

        int start = _page * pageSize;
        int tileLimit = multiPage ? Math.Max(0, slots.Count - 4) : pageSize;
        for (int i = 0; i < tileLimit && start + i < targets.Count; i++)
        {
            HomeDeckAudioTarget target = targets[start + i];
            int percent = (int)Math.Round(target.Volume * 100);
            string mute = target.Muted ? " MUTE" : "";
            string idle = target.Running ? "" : " idle";
            string action = target.Muted ? "tap unmute" : "tap mute";
            string line = $"{HomeDeckAudioNames.Clean(target.Name)}\n{percent}%{mute}\n{action}{idle}";
            entries.Add(new FolderEntry
            {
                SlotIndex = slots[i + 3],
                Text = line,
                TextSize = 11,
                Bold = true,
                BackColor = TileColor(target),
                TextColor = target.Running ? Colors.White : Color.FromRgb(140, 140, 140),
                OnPress = () => OnTilePressed(target)
            });
        }

        if (pageCount > 1)
        {
            if (slots.Count > 3)
            {
                entries.Add(new FolderEntry
                {
                    SlotIndex = slots[^1],
                    Text = _page > 0 ? "Prev" : "Prev",
                    Bold = true,
                    BackColor = Color.FromRgb(40, 40, 48),
                    TextColor = _page > 0 ? Colors.White : Color.FromRgb(120, 120, 120),
                    OnPress = () =>
                    {
                        if (_page > 0) _page--;
                        EntriesChanged?.Invoke();
                        return Task.CompletedTask;
                    }
                });
            }

            entries.Add(new FolderEntry
            {
                SlotIndex = grid.NextSlotIndex,
                Text = "Next",
                Bold = true,
                BackColor = Color.FromRgb(40, 40, 48),
                TextColor = _page < pageCount - 1 ? Colors.White : Color.FromRgb(120, 120, 120),
                OnPress = () =>
                {
                    if (_page < pageCount - 1) _page++;
                    EntriesChanged?.Invoke();
                    return Task.CompletedTask;
                }
            });
        }

        return entries;
    }

    private string EmptyPageText() => _view switch
    {
        HomeDeckAudioFlow.Output => "No output\nprograms",
        HomeDeckAudioFlow.Input => "No input\nprograms",
        _ => "No system\ncontrols"
    };

    private void AddPageSwitch(List<FolderEntry> entries, List<int> slots, int index,
        HomeDeckAudioFlow view, string label)
    {
        if (index >= slots.Count) return;
        bool selected = _view == view;
        entries.Add(new FolderEntry
        {
            SlotIndex = slots[index],
            Text = label,
            Bold = true,
            BackColor = selected ? PageColor(view) : Color.FromRgb(28, 28, 32),
            TextColor = Colors.White,
            OnPress = () =>
            {
                _view = view;
                _page = 0;
                EntriesChanged?.Invoke();
                return Task.CompletedTask;
            }
        });
    }

    private static Color PageColor(HomeDeckAudioFlow flow) => flow switch
    {
        HomeDeckAudioFlow.Input => Color.FromRgb(196, 112, 32),
        HomeDeckAudioFlow.Output => Color.FromRgb(24, 112, 168),
        _ => Color.FromRgb(36, 120, 72)
    };

    private static Color TileColor(HomeDeckAudioTarget target)
    {
        if (target.Muted) return Color.FromRgb(72, 24, 24);
        return target.Flow switch
        {
            HomeDeckAudioFlow.Input => Color.FromRgb(120, 68, 18),
            HomeDeckAudioFlow.Output => Color.FromRgb(14, 64, 104),
            _ => Color.FromRgb(18, 72, 44)
        };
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
                    Label = PageSelectorLabel(),
                    GetValue = () => new AdjustmentValue(double.NaN, PageSelectorLabel()),
                    OnLeft = () => StepPage(-1),
                    OnRight = () => StepPage(1),
                    OnPress = () =>
                    {
                        _view = HomeDeckAudioFlow.System;
                        _page = 0;
                        EntriesChanged?.Invoke();
                        return Task.CompletedTask;
                    }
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

    private Task StepPage(int direction)
    {
        var pages = MixerPages();
        if (pages.Count == 0) return Task.CompletedTask;

        int index = pages.FindIndex(p => p.View == _view && p.Page == _page);
        if (index < 0) index = 0;
        index = (index + direction) % pages.Count;
        if (index < 0) index += pages.Count;

        _view = pages[index].View;
        _page = pages[index].Page;
        EntriesChanged?.Invoke();
        return Task.CompletedTask;
    }

    private string PageSelectorLabel()
    {
        string name = _view switch
        {
            HomeDeckAudioFlow.Output => "Outputs",
            HomeDeckAudioFlow.Input => "Inputs",
            _ => "System"
        };
        return _page > 0 ? $"{name} {_page + 1}" : name;
    }

    private List<(HomeDeckAudioFlow View, int Page)> MixerPages()
    {
        FolderGrid grid = _folderNav.Grid;
        var slots = ContentSlots(grid);
        var pages = new List<(HomeDeckAudioFlow View, int Page)>();
        foreach (HomeDeckAudioFlow view in new[] { HomeDeckAudioFlow.System, HomeDeckAudioFlow.Output, HomeDeckAudioFlow.Input })
        {
            int count = _audio.ListTargets().Count(t => t.Flow == view);
            int reserved = count > Math.Max(1, slots.Count - 3) ? 4 : 3;
            int pageSize = Math.Max(1, slots.Count - reserved);
            int pageCount = Math.Max(1, (int)Math.Ceiling(Math.Max(count, 1) / (double)pageSize));
            for (int page = 0; page < pageCount; page++)
                pages.Add((view, page));
        }

        return pages;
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
