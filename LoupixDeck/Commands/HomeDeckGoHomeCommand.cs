using LoupixDeck.Commands.Base;
using LoupixDeck.Controllers;
using LoupixDeck.Services;
using LoupixDeck.Services.FolderNavigation;
using LoupixDeck.Services.HomeDeckMixer;

namespace LoupixDeck.Commands;

[Command(
    HomeDeckGoHomeCommand.CommandName,
    "Home Deck Go Home",
    "Home Deck",
    Icon = "\U000F02DC",
    Description = "Close any open folder and return to the Home workspace and first page")]
public sealed class HomeDeckGoHomeCommand(
    IWorkspaceActivationService activation,
    IFolderNavigationService folderNav,
    IPageManager pageManager,
    IDeviceController controller,
    HomeDeckMixerService mixer) : IExecutableCommand
{
    public const string CommandName = "HomeDeck.GoHome";

    public async Task Execute(string[] parameters)
    {
        mixer.CancelLink();
        await activation.GoToHomeWorkspace();
        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(pageManager.CloseFolders);
        if (folderNav.IsActive)
            await folderNav.ExitAll();

        if (controller.PageManager.TouchButtonPages?.Count > 0)
            controller.AnimateGotoTouchPage(0);
    }
}
