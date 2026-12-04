using BatteryTray.Interop;

namespace BatteryTray.Core;

/// <summary>The charging state a device announced by itself (a report it sent on its own), and when it was heard.</summary>
public readonly record struct ChargeEvent(bool Charging, DateTime SinceUtc);

/// <summary>
/// A provider whose device announces cable plug/unplug on its own, even though its battery percentage can only be
/// asked for. Passive like <see cref="IPassiveListenerProvider"/>: one open handle, nothing is ever sent to the device,
/// no loop, no timer. The percentage still comes from the normal read; this only corrects the charging state of a
/// fresh reading between reads.
/// </summary>
public interface IChargeEventSource
{
    /// <summary>Opens the listener if none is alive. Called only where passive listeners are ensured (start, login, Refresh).</summary>
    void EnsureListening(IReadOnlyList<HidCollection> collections);

    void StopListening();

    bool IsListening { get; }

    /// <summary>Last announcement for this device row, or null when none was heard (or the device went away).</summary>
    ChargeEvent? Latest(string deviceKey);

    /// <summary>Raised on the reader thread only when the announced state actually changed.</summary>
    event Action? ChargeChanged;
}

internal static class ChargeOverlay
{
    /// <summary>
    /// The reading with the charging state the device announced, or null when nothing should change:
    /// no announcement, no usable percentage, a newer real read exists (a manual Refresh is always the truth),
    /// the percentage is too old to carry a new state, or the state is already that one.
    /// </summary>
    public static BatteryReading? Apply(BatteryReading reading, ChargeEvent? announced, DateTime nowUtc)
    {
        if (announced is not { } heard) return null;
        if (reading.Status != ReadingStatus.Ok || reading.Percent is not { } percent || reading.InvalidReportedPercent) return null;
        if (heard.SinceUtc <= reading.EffectiveObservedUtc) return null;
        if (nowUtc - reading.EffectiveObservedUtc > PanelView.StaleAfter) return null;
        if (reading.ChargingStateKnown && reading.ConfirmedCharging == heard.Charging) return null;
        return BatteryReading.Percentage(percent, reading.Detail, heard.SinceUtc,
            heard.Charging ? L.T("carregando", "charging") : null, reading.Origin, heard.Charging);
    }
}
