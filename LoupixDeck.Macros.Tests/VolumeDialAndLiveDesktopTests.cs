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
