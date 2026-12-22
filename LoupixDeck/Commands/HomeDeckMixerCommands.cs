using Avalonia.Threading;
using LoupixDeck.Commands.Base;
using LoupixDeck.Controllers;
using LoupixDeck.PluginSdk;
using LoupixDeck.Services.FolderNavigation;
using LoupixDeck.Models;
using LoupixDeck.Services.HomeDeckMixer;
using LoupixDeck.Services.HomeDeckSettings;

namespace LoupixDeck.Commands;

[Command(
    HomeDeckMixerCommand.CommandName,
    "Home Deck Mixer",
    "Home Deck",
    Icon = "\U000F057E",
    Description = "Open the native live mixer without stealing focus")]
public sealed class HomeDeckMixerCommand(
    IFolderNavigationService folderNav,
    IHomeDeckAudioService audio,
    HomeDeckMixerService mixer,
    LoupedeckConfig config,
    IDeviceController controller) : IExecutableCommand
{
    public const string CommandName = "HomeDeck.Mixer";

    public Task Execute(string[] parameters) =>
        Dispatcher.UIThread.InvokeAsync(() =>
            folderNav.OpenFolder(new MixerFolderProvider(audio, mixer, folderNav, config, controller)));
}

[Command(
    HomeDeckToggleVolumeBankCommand.CommandName,
    "Toggle Volume Bank",
    "Home Deck",
    Icon = "\U000F04E1",
    Description = "Switch the five assignable volume dials between Bank 1 and Bank 2")]
public sealed class HomeDeckToggleVolumeBankCommand(HomeDeckMixerService mixer) : IExecutableCommand
{
    public const string CommandName = "HomeDeck.ToggleVolumeBank";

    public Task Execute(string[] parameters)
    {
        mixer.ToggleBank();
        return Task.CompletedTask;
    }
}

[Command(
    HomeDeckVolumeCommand.CommandName,
    "Home Deck Volume",
    "Home Deck",
    "({Target})",
    ["Target"],
    [typeof(string)],
    ["@default"],
    Icon = "\U000F057E",
    Description = "Turn to change a linked output or app volume, press to mute")]
public sealed class HomeDeckVolumeCommand(IHomeDeckAudioService audio) : ICoreAdjustmentCommand
{
    public const string CommandName = "HomeDeck.Volume";

    public Task Execute(string[] parameters)
    {
        audio.ToggleMute(Target(parameters));
        return Task.CompletedTask;
    }

    public Task ApplyAdjustment(string[] parameters, int ticks)
    {
        audio.Adjust(Target(parameters), ticks);
        return Task.CompletedTask;
    }

    public Task ApplyReset(string[] parameters)
    {
        audio.ToggleMute(Target(parameters));
        return Task.CompletedTask;
    }

    public AdjustmentValue? GetValue(string[] parameters)
    {
        if (!audio.TryGetVolume(Target(parameters), out float volume, out bool muted, out string label, out bool running))
            return new AdjustmentValue(double.NaN, label ?? "Idle");

        if (!running) return new AdjustmentValue(double.NaN, label ?? "Idle");
        return new AdjustmentValue(volume, muted ? "MUTE" : $"{(int)Math.Round(volume * 100)}%");
    }

    private static string Target(string[] parameters) =>
        parameters is { Length: > 0 } && !string.IsNullOrWhiteSpace(parameters[0])
            ? parameters[0]
            : "@default";
}

[Command(
    HomeDeckSettingCommand.CommandName,
    "Home Deck Setting",
    "Home Deck",
    "({Setting})",
    ["Setting"],
    [typeof(string)],
    ["total-brightness"],
    Icon = "\U000F0493",
    Description = "Turn to change a linked Home Deck setting such as brightness")]
public sealed class HomeDeckSettingCommand(LoupedeckConfig config, IDeviceController controller) : ICoreAdjustmentCommand
{
    public const string CommandName = "HomeDeck.Setting";

    public Task Execute(string[] parameters) => Task.CompletedTask;

    public Task ApplyAdjustment(string[] parameters, int ticks)
    {
        HomeDeckSettingEntry entry = HomeDeckSettingsCatalog.Find(config, Target(parameters));
        if (entry == null) return Task.CompletedTask;

        entry.Write(HomeDeckSettingsCatalog.StepBy(entry.Read(), ticks));
        try { controller?.SaveConfig(); }
        catch (Exception ex) { Console.WriteLine($"[HomeDeck.Setting] save failed: {ex.Message}"); }
        return Task.CompletedTask;
    }

    public Task ApplyReset(string[] parameters) => Task.CompletedTask;

    public AdjustmentValue? GetValue(string[] parameters)
    {
        HomeDeckSettingEntry entry = HomeDeckSettingsCatalog.Find(config, Target(parameters));
        if (entry == null) return new AdjustmentValue(double.NaN, "Idle");
        int percent = entry.Read();
        return new AdjustmentValue(percent / 100.0, $"{percent}%");
    }

    private static string Target(string[] parameters) =>
        parameters is { Length: > 0 } ? parameters[0] : null;
}
