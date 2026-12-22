using LoupixDeck.Controllers;
using LoupixDeck.Models;
using LoupixDeck.Services.FolderNavigation;

namespace LoupixDeck.Services.HomeDeckMixer;

/// <summary>
/// Owns mixer linking, the two volume banks, and applying those links onto the
/// five assignable dials. Dial 0 stays pinned to the default output.
/// </summary>
public sealed class HomeDeckMixerService
{
    public const int PinnedDial = 0;
    public const string DefaultVolumeCommand = "HomeDeck.Volume(@default)";

    private readonly LoupedeckConfig _config;
    private readonly IPageManager _pageManager;
    private readonly IHomeDeckAudioService _audio;
    private readonly IServiceProvider _services;

    private int? _linkingDial;

    public HomeDeckMixerService(LoupedeckConfig config, IPageManager pageManager,
        IHomeDeckAudioService audio, IServiceProvider services)
    {
        _config = config;
        _pageManager = pageManager;
        _audio = audio;
        _services = services;
    }

    private IDeviceController Controller => _services.GetService(typeof(IDeviceController)) as IDeviceController;

    public event Action Changed;

    public int? LinkingDial => _linkingDial;

    public HomeDeckMixerSettings Settings
    {
        get
        {
            Profile profile = _config.ActiveProfile;
            if (profile == null) return new HomeDeckMixerSettings();
            profile.HomeDeckMixer ??= new HomeDeckMixerSettings();
            profile.HomeDeckMixer.EnsureShape();
            return profile.HomeDeckMixer;
        }
    }

    public void ToggleBank()
    {
        Settings.ActiveBank = Settings.ActiveBank == 0 ? 1 : 0;
        ApplyActiveBank();
        Persist();
        Changed?.Invoke();
        Console.WriteLine($"[HomeDeck.Mixer] volume bank {Settings.ActiveBank + 1}");
    }

    public void BeginOrCancelLink(int globalDial)
    {
        if (globalDial == PinnedDial) return;

        if (_linkingDial == globalDial)
        {
            _linkingDial = null;
        }
        else
        {
            _linkingDial = globalDial;
        }

        Changed?.Invoke();
    }

    public void CancelLink()
    {
        if (_linkingDial == null) return;
        _linkingDial = null;
        Changed?.Invoke();
    }

    public bool IsLinked(int globalDial)
    {
        if (globalDial == PinnedDial) return false;
        return Settings.GetLink(Settings.ActiveBank, SlotForDial(globalDial)) != null;
    }

    public void Unbind(int globalDial)
    {
        if (globalDial == PinnedDial) return;
        int slot = SlotForDial(globalDial);
        if (slot < 0) return;
        Settings.Banks[Settings.ActiveBank][slot] = null;
        if (_linkingDial == globalDial) _linkingDial = null;
        ApplyActiveBank();
        Persist();
        Changed?.Invoke();
    }

    public bool TryLinkSetting(string id, string label)
    {
        if (_linkingDial is not { } dial || string.IsNullOrWhiteSpace(id)) return false;

        int slot = SlotForDial(dial);
        if (slot < 0) return false;

        Settings.Banks[Settings.ActiveBank][slot] = new MixerDialLink
        {
            Kind = "setting",
            Id = id,
            Label = label
        };

        _linkingDial = null;
        ApplyActiveBank();
        Persist();
        Changed?.Invoke();
        return true;
    }

    public bool TryLink(HomeDeckAudioTarget target)
    {
        if (_linkingDial is not { } dial || target == null) return false;

        int slot = SlotForDial(dial);
        if (slot < 0) return false;

        Settings.Banks[Settings.ActiveBank][slot] = new MixerDialLink
        {
            Kind = target.LinkKind,
            Id = target.Id,
            Label = target.ShortLabel,
            ProcessName = target.ProcessName
        };

        _linkingDial = null;
        ApplyActiveBank();
        Persist();
        Changed?.Invoke();
        return true;
    }

    public void ApplyActiveBank()
    {
        PinMainVolume();

        for (int dial = 1; dial <= 5; dial++)
        {
            RotaryButton button = FindDial(dial);
            if (button == null) continue;

            MixerDialLink link = Settings.GetLink(Settings.ActiveBank, SlotForDial(dial));
            if (link == null)
            {
                ClearDial(button, dial);
                continue;
            }

            string command;
            string label;
            if (link.IsSetting)
            {
                command = link.Command;
                label = link.Label ?? link.Id;
            }
            else
            {
                HomeDeckAudioTarget live = _audio.Find(link.Kind, link.Id, link.ProcessName);
                command = live != null
                    ? new MixerDialLink { Kind = live.LinkKind, Id = live.Id }.Command
                    : link.Command;
                label = live is { Running: true } ? (live.ShortLabel ?? link.Label) : (link.Label ?? "Idle");
            }

            button.RotaryLeftCommand = command;
            button.RotaryRightCommand = command;
            button.Command = command;
            button.DisplayText = label;
            button.StripIndicator = StripIndicatorStyle.Arc;
        }

        _ = Controller?.RefreshSideStrips();
    }

    public string DialLabel(int globalDial)
    {
        if (_linkingDial == globalDial) return "LINK?";
        if (globalDial == PinnedDial) return "Main";

        MixerDialLink link = Settings.GetLink(Settings.ActiveBank, SlotForDial(globalDial));
        if (link == null) return $"Bank {Settings.ActiveBank + 1}";
        if (link.IsSetting) return link.Label ?? link.Id;

        HomeDeckAudioTarget live = _audio.Find(link.Kind, link.Id, link.ProcessName);
        if (live == null || !live.Running) return link.Label ?? "Idle";
        return live.ShortLabel ?? link.Label;
    }

    public string DialTarget(int globalDial)
    {
        if (globalDial == PinnedDial) return "@default";
        MixerDialLink link = Settings.GetLink(Settings.ActiveBank, SlotForDial(globalDial));
        if (link == null) return null;
        if (link.IsSetting) return $"setting:{link.Id}";
        HomeDeckAudioTarget live = _audio.Find(link.Kind, link.Id, link.ProcessName);
        return live != null ? $"{live.LinkKind}:{live.Id}" : $"{link.Kind}:{link.Id}";
    }

    private static void ClearDial(RotaryButton button, int dial)
    {
        button.RotaryLeftCommand = CommandBinding.Empty;
        button.RotaryRightCommand = CommandBinding.Empty;
        button.Command = CommandBinding.Empty;
        button.DisplayText = $"D{dial}";
        button.StripIndicator = StripIndicatorStyle.Bar;
    }

    public static int SlotForDial(int globalDial) => globalDial - 1;

    private void PinMainVolume()
    {
        RotaryButton dial = FindDial(PinnedDial);
        if (dial == null) return;
        dial.RotaryLeftCommand = DefaultVolumeCommand;
        dial.RotaryRightCommand = DefaultVolumeCommand;
        dial.Command = DefaultVolumeCommand;
        dial.DisplayText = "Main";
        dial.StripIndicator = StripIndicatorStyle.Arc;
    }

    private RotaryButton FindDial(int globalDial)
    {
        if (_pageManager.HasIndependentRotarySides)
        {
            RotarySide side = globalDial < 3 ? RotarySide.Left : RotarySide.Right;
            int local = globalDial < 3 ? globalDial : globalDial - 3;
            RotaryButtonPage page = _pageManager.GetCurrentRotaryPage(side);
            return page?.RotaryButtons != null && local < page.RotaryButtons.Count
                ? page.RotaryButtons[local]
                : null;
        }

        RotaryButtonPage shared = _pageManager.CurrentRotaryButtonPage;
        return shared?.RotaryButtons != null && globalDial < shared.RotaryButtons.Count
            ? shared.RotaryButtons[globalDial]
            : null;
    }

    private void Persist()
    {
        try { Controller?.SaveConfig(); }
        catch (Exception ex) { Console.WriteLine($"[HomeDeck.Mixer] save failed: {ex.Message}"); }
    }
}
