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

    /// <summary>USB vendor id of the devices this source announces for. A cable event only explains HID changes of the same vendor.</summary>
    ushort VendorId { get; }

    /// <summary>When the device last announced a charging change (kept after the device goes away), or null.</summary>
    DateTime? LastAnnouncementUtc { get; }

    /// <summary>Last announcement for this device row, or null when none was heard (or the device went away).</summary>
    ChargeEvent? Latest(string deviceKey);

    /// <summary>Raised on the reader thread only when the announced state actually changed.</summary>
    event Action? ChargeChanged;
}

internal static class ChargeFreshness
{
    /// <summary>How long an announced charging state is trusted without another announcement or read. The device sends one on every change.</summary>
    public static readonly TimeSpan AnnouncementValidity = TimeSpan.FromHours(12);

    /// <summary>The charging state came from the device's own announcement, which is still valid even when the percentage is old.</summary>
    public static bool Announced(BatteryReading reading, DateTime nowUtc) =>
        reading.ChargeAnnouncedUtc is { } at && nowUtc - at >= TimeSpan.Zero && nowUtc - at <= AnnouncementValidity;

    /// <summary>The charging state can be shown: the reading is fresh, or the device announced the state itself.</summary>
    public static bool IsCurrent(BatteryReading reading, DateTime nowUtc) =>
        nowUtc - reading.EffectiveObservedUtc <= PanelView.StaleAfter || Announced(reading, nowUtc);
}

internal static class ChargeOverlay
{
    /// <summary>
    /// The reading with the charging state the device announced, or null when nothing should change: no announcement, no
    /// usable percentage, a newer real read exists (a manual Refresh is always the truth), or the state is already that
    /// one. The percentage and its age are never touched: an old percentage stays old (and is shown as old), only the
    /// charging state is corrected, however old the percentage is.
    /// </summary>
    public static BatteryReading? Apply(BatteryReading reading, ChargeEvent? announced, DateTime nowUtc)
    {
        if (announced is not { } heard) return null;
        if (reading.Status != ReadingStatus.Ok || reading.Percent is not { } percent || reading.InvalidReportedPercent) return null;
        var known = reading.ChargeAnnouncedUtc is { } at && at > reading.EffectiveObservedUtc ? at : reading.EffectiveObservedUtc;
        if (heard.SinceUtc <= known) return null;
        if (reading.ChargingStateKnown && reading.ConfirmedCharging == heard.Charging) return null;
        return BatteryReading.Percentage(percent, reading.Detail, reading.EffectiveObservedUtc,
            heard.Charging ? L.T("carregando", "charging") : null, reading.Origin, heard.Charging, chargeAnnouncedUtc: heard.SinceUtc);
    }
}

/// <summary>
/// Plugging or unplugging the charging cable makes Windows report HID arrivals and removals (seen in a capture:
/// 0.5-1.2 s after the device's own announcement). They are side effects of the cable, not a device connecting or
/// disconnecting, so "connected / disconnected" notices must not follow them. The rule is about timing and vendor
/// only, so it holds whatever the extra device is called, and a real connection long after the cable event is kept.
/// </summary>
internal static class CableWindow
{
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(8);

    public static bool IsSideEffect(IEnumerable<(ushort Vendor, DateTime? LastUtc)> sources, string? hardwareIds, DateTime nowUtc)
    {
        if (string.IsNullOrWhiteSpace(hardwareIds)) return false;
        var vendors = new HashSet<ushort>();
        foreach (string id in hardwareIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int colon = id.IndexOf(':');
            if (colon > 0 && ushort.TryParse(id[..colon], System.Globalization.NumberStyles.HexNumber, null, out ushort vendor)) vendors.Add(vendor);
        }
        foreach (var (vendor, lastUtc) in sources)
        {
            if (lastUtc is not { } last || !vendors.Contains(vendor)) continue;
            var age = nowUtc - last;
            if (age >= TimeSpan.Zero && age <= Window) return true;
        }
        return false;
    }
}
