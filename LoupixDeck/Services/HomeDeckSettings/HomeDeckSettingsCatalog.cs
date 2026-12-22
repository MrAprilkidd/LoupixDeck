using LoupixDeck.Models;

namespace LoupixDeck.Services.HomeDeckSettings;

/// <summary>One dial-controlled deck setting. Add entries here to extend the Settings folder.</summary>
public sealed class HomeDeckSettingEntry
{
    public string Id { get; init; }
    public string Label { get; init; }
    public int DialIndex { get; init; }
    public Func<int> Read { get; init; }
    public Action<int> Write { get; init; }
}

/// <summary>Built-in dial settings shown by <c>HomeDeck.Settings</c>.</summary>
public static class HomeDeckSettingsCatalog
{
    public const int Step = 5;
    public const string ScreenButtonsId = "screen-buttons";

    public static IReadOnlyList<HomeDeckSettingEntry> Create(LoupedeckConfig config) =>
    [
        new HomeDeckSettingEntry
        {
            Id = "total-brightness",
            Label = "Total Brightness",
            DialIndex = 0,
            Read = () => Clamp(config?.Brightness ?? 100),
            Write = value =>
            {
                if (config != null) config.Brightness = Clamp(value);
            }
        },
        new HomeDeckSettingEntry
        {
            Id = "bottom-buttons",
            Label = "Bottom Buttons",
            DialIndex = 1,
            Read = () => config?.EffectiveBottomButtonsBrightness ?? 100,
            Write = value =>
            {
                if (config != null) config.BottomButtonsBrightness = Clamp(value);
            }
        },
        new HomeDeckSettingEntry
        {
            Id = ScreenButtonsId,
            Label = "Screen Buttons",
            DialIndex = 2,
            Read = () => config?.EffectiveScreenButtonsBrightness ?? 100,
            Write = value =>
            {
                if (config != null) config.ScreenButtonsBrightness = Clamp(value);
            }
        }
    ];

    public static int Clamp(int value) => Math.Clamp(value, 0, 100);

    public static int StepBy(int current, int ticks) => Clamp(current + ticks * Step);

    public static HomeDeckSettingEntry Find(LoupedeckConfig config, string id) =>
        Create(config).FirstOrDefault(entry =>
            string.Equals(entry.Id, id, StringComparison.OrdinalIgnoreCase));
}
