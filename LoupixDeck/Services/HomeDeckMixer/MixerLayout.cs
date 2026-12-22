using LoupixDeck.Services.FolderNavigation;

namespace LoupixDeck.Services.HomeDeckMixer;

/// <summary>Which mixer page the bottom-row tabs are showing.</summary>
public enum MixerTab
{
    Apps,
    Inputs,
    Outputs
}

/// <summary>
/// Loupedeck Live mixer geometry: slots 0–7 show the active tab, and the bottom row
/// is Apps, Inputs, Outputs, with the last slot left empty. Home is the physical
/// far-left circle button.
/// </summary>
public static class MixerLayout
{
    public static int[] ContentSlots(FolderGrid grid)
    {
        int bottom = grid.Columns * Math.Max(0, grid.Rows - 1);
        var slots = new List<int>();
        for (int i = 0; i < bottom && i < grid.GridSlots; i++)
            slots.Add(i);
        return slots.ToArray();
    }

    public static int AppsSlot(FolderGrid grid) => TabSlot(grid, 0);

    public static int InputsSlot(FolderGrid grid) => TabSlot(grid, 1);

    public static int OutputsSlot(FolderGrid grid) => TabSlot(grid, 2);

    public static int PageCount(int count, int pageSize)
    {
        pageSize = Math.Max(1, pageSize);
        if (count <= 0) return 1;
        return Math.Max(1, (int)Math.Ceiling(count / (double)pageSize));
    }

    private static int TabSlot(FolderGrid grid, int offsetFromApps)
    {
        int slot = grid.BackSlotIndex + offsetFromApps;
        return slot < grid.GridSlots ? slot : -1;
    }
}
