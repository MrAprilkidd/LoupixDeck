using LoupixDeck.Services.FolderNavigation;

namespace LoupixDeck.Services.HomeDeckMixer;

/// <summary>
/// Loupedeck Live mixer geometry: apps fill every key above the bottom row,
/// the bottom-left key is Home, and the rest of the bottom row holds system channels.
/// </summary>
public static class MixerLayout
{
    public const int HomeSlotFallback = 8;

    public static int[] AppSlots(FolderGrid grid)
    {
        int bottom = grid.Columns * Math.Max(0, grid.Rows - 1);
        var slots = new List<int>();
        for (int i = 0; i < bottom && i < grid.GridSlots; i++)
            slots.Add(i);
        return slots.ToArray();
    }

    public static int[] SystemSlots(FolderGrid grid)
    {
        var slots = new List<int>();
        int start = grid.Columns * Math.Max(0, grid.Rows - 1);
        for (int i = start; i < grid.GridSlots; i++)
        {
            if (i == grid.BackSlotIndex) continue;
            slots.Add(i);
        }

        return slots.ToArray();
    }

    public static int PageCount(int appCount, int systemCount, int appPageSize, int systemPageSize)
    {
        int apps = Math.Max(1, (int)Math.Ceiling(Math.Max(appCount, 1) / (double)Math.Max(1, appPageSize)));
        int system = Math.Max(1, (int)Math.Ceiling(Math.Max(systemCount, 1) / (double)Math.Max(1, systemPageSize)));
        if (appCount == 0) apps = 1;
        if (systemCount == 0) system = 1;
        return Math.Max(apps, system);
    }
}
