using Newtonsoft.Json;

namespace LoupixDeck.Models;

/// <summary>
/// Persisted Home Deck mixer dial links. Bank 0 and bank 1 each hold five assignable
/// slots (global dials 1–5). Dial 0 stays pinned to the default output.
/// </summary>
public sealed class HomeDeckMixerSettings
{
    public const int BankCount = 2;
    public const int SlotsPerBank = 5;

    /// <summary>0 = Bank 1, 1 = Bank 2.</summary>
    public int ActiveBank { get; set; }

    /// <summary>Two banks of five links. A null slot is unassigned.</summary>
    public MixerDialLink[][] Banks { get; set; } = CreateEmptyBanks();

    public static MixerDialLink[][] CreateEmptyBanks() =>
    [
        new MixerDialLink[SlotsPerBank],
        new MixerDialLink[SlotsPerBank]
    ];

    public void EnsureShape()
    {
        Banks ??= CreateEmptyBanks();
        if (Banks.Length != BankCount)
        {
            var next = CreateEmptyBanks();
            for (int b = 0; b < Math.Min(BankCount, Banks.Length); b++)
                next[b] = Banks[b] ?? new MixerDialLink[SlotsPerBank];
            Banks = next;
        }

        for (int b = 0; b < BankCount; b++)
        {
            Banks[b] ??= new MixerDialLink[SlotsPerBank];
            if (Banks[b].Length != SlotsPerBank)
            {
                var slots = new MixerDialLink[SlotsPerBank];
                Array.Copy(Banks[b], slots, Math.Min(SlotsPerBank, Banks[b].Length));
                Banks[b] = slots;
            }
        }

        ActiveBank = Math.Clamp(ActiveBank, 0, BankCount - 1);
    }

    public MixerDialLink GetLink(int bank, int slot) =>
        Banks != null && bank >= 0 && bank < Banks.Length && slot >= 0 && slot < Banks[bank].Length
            ? Banks[bank][slot]
            : null;

    public bool ShouldSerialize() =>
        ActiveBank != 0 || Banks?.SelectMany(b => b ?? []).Any(l => l != null) == true;
}

/// <summary>One linked mixer target: a playback endpoint or an app session.</summary>
public sealed class MixerDialLink
{
    /// <summary><c>endpoint</c>, <c>session</c>, or <c>setting</c>.</summary>
    public string Kind { get; set; }

    /// <summary>Endpoint id, session instance id, or setting id.</summary>
    public string Id { get; set; }

    /// <summary>Short label shown on the side strip.</summary>
    public string Label { get; set; }

    /// <summary>Process name used to re-attach a session after the app restarts.</summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public string ProcessName { get; set; }

    public bool IsSetting => string.Equals(Kind, "setting", StringComparison.OrdinalIgnoreCase);

    public string Command =>
        IsSetting
            ? $"HomeDeck.Setting({Id})"
            : string.Equals(Kind, "session", StringComparison.OrdinalIgnoreCase)
                ? $"HomeDeck.Volume(session:{Id})"
                : $"HomeDeck.Volume(endpoint:{Id})";
}
