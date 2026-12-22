using LoupixDeck.Models;
using LoupixDeck.Services.Import.Lp5;
using LoupixDeck.Services.LiveWallpaper;
using LoupixDeck.Services.StarterProfiles;
using LoupixDeck.Utils;
using SkiaSharp;

namespace LoupixDeck.Macros.Tests;

public class VolumeDialAndLiveDesktopTests
{
    [Fact]
    public void Starter_volume_dial_uses_the_live_audio_adjustment()
    {
        Assert.Equal("Audio.Volume(@default)", StarterCommands.DefaultVolume);
        Assert.Equal(StarterCommands.DefaultVolume, StarterCommands.VolumeDial.Left);
        Assert.Equal(StarterCommands.DefaultVolume, StarterCommands.VolumeDial.Right);
        Assert.Equal(StarterCommands.DefaultVolume, StarterCommands.VolumeDial.Press);
    }

    [Fact]
    public void Lp5_default_volume_and_output_adjustment_map_to_audio_volume()
    {
        Assert.Equal("Audio.Volume(@default)",
            Lp5PluginActions.Adjustment("$VolumeControl___Loupedeck.VolumeControlPlugin.Commands.OutputAdjustment___")
                ?.ToLegacyString());
        Assert.Equal("Audio.Volume({0.0.0.00000000}.{abc})",
            Lp5PluginActions.Adjustment(
                    "$VolumeControl___Loupedeck.VolumeControlPlugin.Commands.OutputAdjustment___{0.0.0.00000000}.{abc}")
                ?.ToLegacyString());
    }

    [Fact]
    public void Live_desktop_slot_round_trips_and_clears()
    {
        var slot = new WallpaperSlot
        {
            LiveDesktopMirror = true,
            LiveDesktopFps = 12,
            LiveDesktopMonitor = 1,
            Opacity = 0.3
        };

        Assert.True(slot.HasLiveDesktop);
        Assert.True(slot.HasAnimatedBackground);
        Assert.False(slot.IsEmpty);

        WallpaperSlot copy = slot.Clone();
        Assert.True(copy.LiveDesktopMirror);
        Assert.Equal(12, copy.LiveDesktopFps);
        Assert.Equal(1, copy.LiveDesktopMonitor);

        slot.Clear();
        Assert.False(slot.LiveDesktopMirror);
        Assert.Equal(15, slot.LiveDesktopFps);
        Assert.Equal(0, slot.LiveDesktopMonitor);
        Assert.Null(slot.LiveDesktopCropLeftPercent);
    }

    [Fact]
    public void Left_crop_stops_just_past_the_icon_column_and_caps_at_35_percent()
    {
        Assert.Equal(0, LiveDesktopCapture.CropPercentFromIconEdge(0, 0, 4096, marginPx: 0));
        Assert.Equal(1, LiveDesktopCapture.CropPercentFromIconEdge(0, 0, 4096));
        Assert.Equal(3, LiveDesktopCapture.CropPercentFromIconEdge(100, 0, 4096));
        Assert.Equal(35, LiveDesktopCapture.CropPercentFromIconEdge(3000, 0, 4096));

        int cropX = 0;
        int cropW = 1000;
        LiveDesktopCapture.TrimLeft(ref cropX, ref cropW, 10);
        Assert.Equal(100, cropX);
        Assert.Equal(900, cropW);
    }

    [Fact]
    public void Live_desktop_fps_is_clamped_and_capture_is_a_noop_off_windows()
    {
        Assert.Equal(15, LiveDesktopCapture.ClampFps(0));
        Assert.Equal(5, LiveDesktopCapture.ClampFps(1));
        Assert.Equal(30, LiveDesktopCapture.ClampFps(90));
        Assert.Equal(12, LiveDesktopCapture.ClampFps(12));

        if (OperatingSystem.IsWindows())
            return;

        Assert.False(LiveDesktopCapture.IsSupported);
        using var bitmap = new SKBitmap(480, 270);
        Assert.False(LiveDesktopCapture.TryCapture(0, 480, 270, BitmapHelper.ScalingOption.Fill, bitmap));
    }

    [Fact]
    public void Mixer_filters_beacn_noise_endpoints_and_round_trips_banks()
    {
        Assert.True(LoupixDeck.Services.HomeDeckMixer.HomeDeckAudioFilter.IsNoiseEndpoint("Mic Relay (Do Not Use)"));
        Assert.True(LoupixDeck.Services.HomeDeckMixer.HomeDeckAudioFilter.IsNoiseEndpoint("Link 2 Out"));
        Assert.False(LoupixDeck.Services.HomeDeckMixer.HomeDeckAudioFilter.IsNoiseEndpoint("Game"));
        Assert.False(LoupixDeck.Services.HomeDeckMixer.HomeDeckAudioFilter.IsNoiseEndpoint("Headphones"));
        Assert.Equal("Headphones", LoupixDeck.Services.HomeDeckMixer.HomeDeckAudioNames.Clean("Headphones (2- BEACN Studio)"));
        Assert.Equal("Headphones 2", LoupixDeck.Services.HomeDeckMixer.HomeDeckAudioNames.Clean("Headphones 2 (BEACN Studio)"));
        Assert.Equal("Chat", LoupixDeck.Services.HomeDeckMixer.HomeDeckAudioNames.Clean("Chat (BEACN Mix Create)"));
        Assert.Equal("Speakers", LoupixDeck.Services.HomeDeckMixer.HomeDeckAudioNames.Clean("Speakers (Realtek(R) Audio)"));
        Assert.Equal(LoupixDeck.Services.HomeDeckMixer.HomeDeckAudioFlow.System,
            new LoupixDeck.Services.HomeDeckMixer.HomeDeckAudioTarget { Flow = LoupixDeck.Services.HomeDeckMixer.HomeDeckAudioFlow.System }.Flow);

        var settings = new HomeDeckMixerSettings();
        settings.EnsureShape();
        settings.ActiveBank = 1;
        settings.Banks[1][0] = new MixerDialLink { Kind = "session", Id = "abc", Label = "Discord" };
        Assert.Equal("HomeDeck.Volume(session:abc)", settings.GetLink(1, 0).Command);
        Assert.Equal(0, HomeDeckMixerServiceSlot(1));
        Assert.Equal("HomeDeck.Mixer", LoupixDeck.Commands.HomeDeckMixerCommand.CommandName);
        Assert.Equal("HomeDeck.ToggleVolumeBank", LoupixDeck.Commands.HomeDeckToggleVolumeBankCommand.CommandName);
        Assert.Equal("HomeDeck.Volume", LoupixDeck.Commands.HomeDeckVolumeCommand.CommandName);
        Assert.Equal("HomeDeck.Settings", LoupixDeck.Commands.HomeDeckSettingsCommand.CommandName);
        Assert.Equal("HomeDeck.Setting(total-brightness)",
            new MixerDialLink { Kind = "setting", Id = "total-brightness" }.Command);
        Assert.Equal("HomeDeck.ClockDate", LoupixDeck.Commands.DynamicText.HomeDeckClockDateCommand.CommandName);
        var noon = new DateTime(2026, 12, 22, 15, 44, 0);
        Assert.Equal("3:44 PM", LoupixDeck.Commands.DynamicText.ClockDateTile.TimeLine(noon));
        Assert.Equal("Dec 22", LoupixDeck.Commands.DynamicText.ClockDateTile.MonthDayLine(noon));
        Assert.Equal("12/22/2026", LoupixDeck.Commands.DynamicText.ClockDateTile.NumericDateLine(noon));
        Assert.Equal(90f, LoupixDeck.Commands.DynamicText.StopwatchTile.SweepDegrees(TimeSpan.FromSeconds(15)));
    }

    [Fact]
    public void Mixer_live_layout_keeps_apps_above_the_system_row()
    {
        var grid = new LoupixDeck.Services.FolderNavigation.FolderGrid
        {
            Columns = 4,
            Rows = 3,
            HasSideStrips = true
        };

        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6, 7 }, LoupixDeck.Services.HomeDeckMixer.MixerLayout.ContentSlots(grid));
        Assert.Equal(8, LoupixDeck.Services.HomeDeckMixer.MixerLayout.AppsSlot(grid));
        Assert.Equal(9, LoupixDeck.Services.HomeDeckMixer.MixerLayout.InputsSlot(grid));
        Assert.Equal(10, LoupixDeck.Services.HomeDeckMixer.MixerLayout.OutputsSlot(grid));
        Assert.Equal(8, grid.BackSlotIndex);
        Assert.Equal(2, LoupixDeck.Services.HomeDeckMixer.MixerLayout.PageCount(9, 8));
        Assert.Equal(1, LoupixDeck.Services.HomeDeckMixer.MixerLayout.PageCount(0, 8));
    }

    [Fact]
    public void Settings_catalog_starts_with_the_two_brightness_dials()
    {
        var config = new LoupedeckConfig { Brightness = 80, ButtonsBrightness = 55 };
        var entries = LoupixDeck.Services.HomeDeckSettings.HomeDeckSettingsCatalog.Create(config);

        Assert.Equal(3, entries.Count);
        Assert.Equal("total-brightness", entries[0].Id);
        Assert.Equal(0, entries[0].DialIndex);
        Assert.Equal(80, entries[0].Read());
        Assert.Equal("bottom-buttons", entries[1].Id);
        Assert.Equal(1, entries[1].DialIndex);
        Assert.Equal(55, entries[1].Read());
        Assert.Equal("screen-buttons", entries[2].Id);
        Assert.Equal(2, entries[2].DialIndex);
        Assert.Equal(55, entries[2].Read());

        entries[1].Write(40);
        Assert.Equal(40, config.BottomButtonsBrightness);
        Assert.Equal(55, config.EffectiveScreenButtonsBrightness);
        entries[2].Write(15);
        Assert.Equal(15, config.ScreenButtonsBrightness);
        Assert.Equal(40, config.EffectiveBottomButtonsBrightness);
        Assert.Equal(60, LoupixDeck.Services.HomeDeckSettings.HomeDeckSettingsCatalog.StepBy(55, 1));
        Assert.Equal("HomeDeck.GoHome", LoupixDeck.Commands.HomeDeckGoHomeCommand.CommandName);
        Assert.True(LoupixDeck.Services.HomeDeckMixer.HomeDeckSessionMatch.SameApp("opera", "Opera", "opera", "Tab"));
        Assert.True(LoupixDeck.Services.HomeDeckMixer.HomeDeckSessionMatch.SameApp(null, "Opera", "helper", "Opera"));
        Assert.False(LoupixDeck.Services.HomeDeckMixer.HomeDeckSessionMatch.SameApp("opera", "Opera", "chrome", "Chrome"));
        var grouped = new LoupixDeck.Services.HomeDeckMixer.HomeDeckAudioTarget
        {
            Kind = LoupixDeck.Services.HomeDeckMixer.HomeDeckAudioKind.Session,
            Id = "session-a",
            SessionIds = ["session-a", "session-b"]
        };
        Assert.True(grouped.MatchesId("session-b"));
        Assert.False(grouped.MatchesId("session-c"));
        var banks = new HomeDeckMixerSettings();
        banks.EnsureShape();
        banks.Banks[0][0] = new MixerDialLink { Kind = "session", Id = "abc", Label = "Opera", ProcessName = "opera" };
        banks.Banks[0][0] = null;
        Assert.Null(banks.GetLink(0, 0));
        Assert.Equal(50, LoupixDeck.Services.HomeDeckSettings.ScreenButtonWake.Step(0, 100, 225));
    }

    private static int HomeDeckMixerServiceSlot(int dial) =>
        LoupixDeck.Services.HomeDeckMixer.HomeDeckMixerService.SlotForDial(dial);

    [Fact]
    public void Black_wallpaper_frames_are_rejected()
    {
        using var black = new SKBitmap(32, 32);
        black.Erase(SKColors.Black);
        Assert.False(LiveDesktopCapture.HasVisiblePixels(black));

        using var lit = new SKBitmap(32, 32);
        lit.Erase(SKColors.DarkSlateBlue);
        Assert.True(LiveDesktopCapture.HasVisiblePixels(lit));
    }

    [Fact]
    public void Tile_outline_flags_round_trip()
    {
        var state = new ButtonState { TileOutline = true };
        Assert.True(state.TileOutline);
        var workspace = new Workspace { TileOutlines = true };
        Assert.True(workspace.TileOutlines);
    }

    [Fact]
    public void Loupedeck_live_layout_binds_both_side_strips()
    {
        string layout = File.ReadAllText(Path.Combine(FindRepoRoot(),
            "LoupixDeck", "Views", "Devices", "RazerStreamControllerLayout.axaml"));
        Assert.Contains("TouchButtons[12].RenderedImage", layout);
        Assert.Contains("TouchButtons[13].RenderedImage", layout);
        Assert.Contains("Width=\"60\" Height=\"270\"", layout);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "LoupixDeck.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not find the repository root.");
    }
}
