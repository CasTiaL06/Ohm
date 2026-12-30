using BatteryTray.Interop;

namespace BatteryTray.Core;

/// <summary>The charging state a device announced by itself (a report it sent on its own), and when it was heard.</summary>
public readonly record struct ChargeEvent(bool Charging, DateTime SinceUtc);

/// <summary>A battery percentage the device sent by itself, and when it was heard.</summary>
public readonly record struct LevelEvent(int Percent, DateTime SinceUtc);

/// <summary>The device said it was switched on or off (its USB receiver stays plugged in, so Windows reports nothing).</summary>
public readonly record struct PowerEvent(bool On, DateTime SinceUtc);

/// <summary>One understood report: only the part it talks about is set.</summary>
internal readonly record struct Announcement(bool? Charging = null, int? Percent = null, bool? On = null);

/// <summary>The newest announcement of each kind, taken together.</summary>
public readonly record struct DeviceAnnouncements(ChargeEvent? Charge, LevelEvent? Level, PowerEvent? Power);

/// <summary>
/// A provider whose device announces cable plug/unplug, percentage changes and power on/off on its own. Passive like
/// <see cref="IPassiveListenerProvider"/>: one open handle, nothing is ever sent to the device, no loop, no polling.
/// Between normal reads the announcements keep the row right; a newer real read always wins.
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

    /// <summary>Last announcements for this device row, or null when none was heard (or the device went away).</summary>
    DeviceAnnouncements? Latest(string deviceKey);

    /// <summary>Raised off the UI thread when there is something new to apply.</summary>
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
        // "Fully charged" is kept as not charging, so an unplug must still clear its text.
        if (reading.ChargingStateKnown && reading.ConfirmedCharging == heard.Charging && (heard.Charging || reading.ChargeText is null)) return null;
        return BatteryReading.Percentage(percent, reading.Detail, reading.EffectiveObservedUtc,
            heard.Charging ? L.T("carregando", "charging") : null, reading.Origin, heard.Charging, chargeAnnouncedUtc: heard.SinceUtc,
            saysUnplugged: reading.SaysUnplugged);
    }
}

/// <summary>Applies everything a device announced (power, percentage, charging) to its row.</summary>
internal static class AnnouncementOverlay
{
    /// <summary>
    /// A power change counts only once it held this long: a radio dropout or a quick restart must not blink the row or
    /// send notices, and the percentage follows about 0.2 s after "on" (captured).
    /// </summary>
    public static readonly TimeSpan PowerSettle = TimeSpan.FromMilliseconds(1500);

    /// <summary>Below this a device that was full counts as charging again; above it, 100/99/100 does not repeat notices.</summary>
    private const int StillFull = 95;

    /// <summary>The changed row (a new entry), or null when nothing should change. <paramref name="powerChanged"/>: it was switched on or off.</summary>
    public static DeviceEntry? Apply(DeviceEntry entry, DeviceAnnouncements heard, DateTime nowUtc, out bool powerChanged)
    {
        powerChanged = false;
        var observed = entry.Reading.EffectiveObservedUtc;

        if (heard.Power is { On: false } off && off.SinceUtc > observed)
        {
            if (!entry.IsConnected || nowUtc - off.SinceUtc < PowerSettle) return null;
            powerChanged = true;
            return entry.WithReading(new BatteryReading
            {
                Status = ReadingStatus.Disconnected, Detail = L.T("desconectou agora", "just disconnected"), ObservedUtc = off.SinceUtc,
            }, connected: false);
        }

        if (!entry.IsConnected)
        {
            if (heard.Power is not { On: true } on || on.SinceUtc <= observed) return null;
            bool hasLevel = heard.Level is { } first && first.SinceUtc >= on.SinceUtc;
            if (!hasLevel && nowUtc - on.SinceUtc < PowerSettle) return null;
            powerChanged = true;
            return hasLevel
                ? entry.WithReading(FromLevel(entry.Reading, heard.Level!.Value, heard.Charge), connected: true, live: true)
                : entry.WithReading(BatteryReading.NoData(), connected: true);
        }

        if (heard.Level is { } level && level.SinceUtc > observed)
            return entry.WithReading(FromLevel(entry.Reading, level, heard.Charge), live: true);
        return ChargeOverlay.Apply(entry.Reading, heard.Charge, nowUtc) is { } charged ? entry.WithReading(charged) : null;
    }

    private static BatteryReading FromLevel(BatteryReading old, LevelEvent level, ChargeEvent? charge)
    {
        string fullText = L.T("carga completa", "fully charged");
        bool wasFull = old.ChargeText == fullText;
        var known = old.ChargeAnnouncedUtc is { } at && at > old.EffectiveObservedUtc ? at : old.EffectiveObservedUtc;
        bool? plugged = old.ChargingStateKnown ? old.ConfirmedCharging || wasFull : null;
        var announced = old.ChargeAnnouncedUtc;
        if (charge is { } heard && heard.SinceUtc > known)
        {
            wasFull &= heard.Charging;
            plugged = heard.Charging;
            announced = heard.SinceUtc;
        }
        bool full = plugged == true && (level.Percent == 100 || wasFull && level.Percent >= StillFull);
        return BatteryReading.Percentage(level.Percent, observedUtc: level.SinceUtc,
            chargeText: full ? fullText : plugged == true ? L.T("carregando", "charging") : null, origin: old.Origin,
            confirmedCharging: full ? false : plugged, chargeAnnouncedUtc: announced, saysUnplugged: old.SaysUnplugged);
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
