using LoupixDeck.Controllers;
using LoupixDeck.Models;
using LoupixDeck.PluginSdk;
using LoupixDeck.Services.FolderNavigation;
using FolderEntry = LoupixDeck.Services.FolderNavigation.FolderEntry;
using IFolderProvider = LoupixDeck.Services.FolderNavigation.IFolderProvider;
using RotaryOverride = LoupixDeck.Services.FolderNavigation.RotaryOverride;

namespace LoupixDeck.Services.HomeDeckSettings;

/// <summary>Settings folder whose physical dials adjust registered deck settings.</summary>
public sealed class SettingsFolderProvider : IFolderProvider
{
    private readonly LoupedeckConfig _config;
    private readonly IDeviceController _controller;
    private readonly IFolderNavigationService _folderNav;
    private readonly IReadOnlyList<HomeDeckSettingEntry> _entries;

    public SettingsFolderProvider(LoupedeckConfig config, IDeviceController controller,
        IFolderNavigationService folderNav)
    {
        _config = config;
        _controller = controller;
        _folderNav = folderNav;
        _entries = HomeDeckSettingsCatalog.Create(config);
    }

    public string Title => "Settings";

    public bool UsesHomeExit => true;

    public event Action EntriesChanged;

    public IReadOnlyDictionary<int, RotaryOverride> RotaryOverrides => BuildOverrides();

    public ISideStripSession CreateSideStripSession(SideStripContext context) => null;

    public void OnEnter()
    {
    }

    public void OnExit()
    {
        Persist();
    }

    public IReadOnlyList<FolderEntry> BuildEntries()
    {
        var tiles = new List<FolderEntry>();
        int slot = 0;
        int home = _folderNav.Grid.BackSlotIndex;
        foreach (HomeDeckSettingEntry entry in _entries)
        {
            if (slot == home) slot++;
            int percent = entry.Read();
            tiles.Add(new FolderEntry
            {
                SlotIndex = slot++,
                Text = $"{entry.Label}\n{percent}%",
                TextSize = 12,
                Bold = true,
                BackColor = Avalonia.Media.Colors.Transparent,
                Render = canvas =>
                {
                    int w = canvas.Width;
                    int h = canvas.Height;
                    canvas.FillRoundedRectangle(3, 3, w - 6, h - 6, 8, new PluginSdk.PluginColor(0, 0, 0, 70));
                    canvas.DrawRoundedRectangle(2, 2, w - 4, h - 4, 8, 2, PluginSdk.PluginColor.White);
                },
                TextColor = Avalonia.Media.Colors.White
            });
        }

        return tiles;
    }

    private Dictionary<int, RotaryOverride> BuildOverrides()
    {
        var map = new Dictionary<int, RotaryOverride>();
        foreach (HomeDeckSettingEntry entry in _entries)
        {
            HomeDeckSettingEntry captured = entry;
            map[captured.DialIndex] = new RotaryOverride
            {
                Label = captured.Label,
                GetValue = () => new AdjustmentValue(captured.Read() / 100.0, $"{captured.Read()}%"),
                OnLeft = () => Adjust(captured, -1),
                OnRight = () => Adjust(captured, 1)
            };
        }

        return map;
    }

    private Task Adjust(HomeDeckSettingEntry entry, int ticks)
    {
        entry.Write(HomeDeckSettingsCatalog.StepBy(entry.Read(), ticks));
        Persist();
        EntriesChanged?.Invoke();
        return Task.CompletedTask;
    }

    private void Persist()
    {
        try { _controller?.SaveConfig(); }
        catch (Exception ex) { Console.WriteLine($"[HomeDeck.Settings] save failed: {ex.Message}"); }
    }
}
