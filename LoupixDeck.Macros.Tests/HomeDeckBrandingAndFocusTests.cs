using LoupixDeck.Utils;

namespace LoupixDeck.Macros.Tests;

public class HomeDeckBrandingAndFocusTests
{
    [Fact]
    public void Display_name_is_Home_Deck_and_legacy_config_identity_stays()
    {
        Assert.Equal("Home Deck", AppBranding.DisplayName);
        Assert.Equal("LoupixDeck", AppBranding.LegacyName);
        Assert.Contains("LoupixDeck", FileDialogHelper.GetConfigDir());
    }

    [Fact]
    public void CoversMonitor_treats_exclusive_and_borderless_fullscreen_as_covering()
    {
        Assert.True(ForegroundAppGuard.CoversMonitor(0, 0, 1920, 1080, 0, 0, 1920, 1080));
        Assert.True(ForegroundAppGuard.CoversMonitor(-1, -1, 1921, 1081, 0, 0, 1920, 1080));
        Assert.False(ForegroundAppGuard.CoversMonitor(100, 100, 800, 600, 0, 0, 1920, 1080));
        Assert.False(ForegroundAppGuard.CoversMonitor(0, 0, 1920, 1040, 0, 0, 1920, 1080));
    }

    [Fact]
    public void CanStartWithoutShell_only_for_rooted_existing_exe()
    {
        Assert.False(ProcessLaunch.CanStartWithoutShell(null));
        Assert.False(ProcessLaunch.CanStartWithoutShell("steam://run/570"));
        Assert.False(ProcessLaunch.CanStartWithoutShell("notepad.exe"));
        Assert.False(ProcessLaunch.CanStartWithoutShell(Path.Combine(Path.GetTempPath(), "missing-homedeck.exe")));

        string exe = Path.Combine(Path.GetTempPath(), $"homedeck-launch-{Guid.NewGuid():N}.exe");
        File.WriteAllBytes(exe, [0]);
        try
        {
            Assert.True(ProcessLaunch.CanStartWithoutShell(exe));
            Assert.True(ProcessLaunch.CanStartWithoutShell($"\"{exe}\""));
        }
        finally
        {
            File.Delete(exe);
        }
    }
}
