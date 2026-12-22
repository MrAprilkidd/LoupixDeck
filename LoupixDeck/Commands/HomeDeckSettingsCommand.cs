using Avalonia.Threading;
using LoupixDeck.Commands.Base;
using LoupixDeck.Controllers;
using LoupixDeck.Models;
using LoupixDeck.Services.FolderNavigation;
using LoupixDeck.Services.HomeDeckMixer;
using LoupixDeck.Services.HomeDeckSettings;

namespace LoupixDeck.Commands;

[Command(
    HomeDeckSettingsCommand.CommandName,
    "Home Deck Settings",
    "Home Deck",
    Icon = "\U000F0493",
    Description = "Open deck settings controlled by the dials, starting with brightness")]
public sealed class HomeDeckSettingsCommand(
    IFolderNavigationService folderNav,
    LoupedeckConfig config,
    IDeviceController controller,
    HomeDeckMixerService mixer,
    IHomeDeckAudioService audio) : IExecutableCommand
{
    public const string CommandName = "HomeDeck.Settings";

    public Task Execute(string[] parameters) =>
        Dispatcher.UIThread.InvokeAsync(() =>
            folderNav.OpenFolder(new SettingsFolderProvider(config, controller, folderNav, mixer, audio)));
}
