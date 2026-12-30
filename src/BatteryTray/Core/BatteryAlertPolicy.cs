namespace BatteryTray.Core;

/// <summary>
/// "You can unplug it": once per charge, when a device that was below the chosen level reaches it while charging.
/// Plugged in when already above the level, nothing is said.
/// </summary>
internal sealed class ChargeReminder
{
    /// <summary>Null = below the level, waiting; a number = already reminded at that level during this charge.</summary>
    private readonly Dictionary<string, int?> _state = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>How the percentage moved since the device connected, for readings that do not say whether it is charging.</summary>
    private readonly Dictionary<string, ChargeTrend> _trends = new(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc cref="Due(string, int, bool?, int, bool, bool)"/>
    public bool Due(DeviceEntry device, DateTime nowUtc, int level, bool canShow, bool saidFull)
    {
        var reading = device.Reading;
        if (reading.Percent is not int percent || reading.InvalidReportedPercent) return false;
        // Windows keeps a Bluetooth level until the device reports another one. It can be from before a charge elsewhere;
        // then the next level is a single jump, which ChargeTrend does not take for charging.
        bool stands = BatteryAlertPolicy.HasFreshReading(device, nowUtc) || device.IsBluetooth && device.IsConnected;
        // On the cable, not "charging": a headset that became full during a game is still to be unplugged afterwards.
        bool? plugged = reading.OnCable || device.OnUsbCable ? true : BatteryHistory.StateOf(device);
        return stands && Due(device.Key, percent, plugged, level, canShow, saidFull);
    }

    /// <param name="charging">Null: the device does not say. Then its percentage decides, and only a clear climb counts as charging.</param>
    /// <param name="canShow">False during a game or quiet hours: the reminder waits for a later reading of the same charge.</param>
    /// <param name="saidFull">"Fully charged" was shown for this same reading: that says enough, so it counts as reminded.</param>
    public bool Due(string key, int percent, bool? charging, int level, bool canShow, bool saidFull = false)
    {
        if (!_trends.TryGetValue(key, out var trend)) _trends[key] = trend = new ChargeTrend();
        bool? moving = trend.Add(percent);
        charging ??= moving;
        if (charging == false)
        {
            if (percent < level) _state[key] = null;
            else _state.Remove(key);
            return false;
        }
        bool known = _state.TryGetValue(key, out int? reminded);
        if (percent < level)
        {
            // 80, 79, 80 does not repeat it; a level raised meanwhile does.
            if (!known || reminded < level) _state[key] = null;
            return false;
        }
        if (charging is null || !known || reminded is not null || !canShow) return false;
        _state[key] = level;
        return !saidFull;
    }

    public void KeepOnly(IEnumerable<string> connected)
    {
        if (_trends.Count == 0) return; // every device in _state is in here too
        var keep = connected.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string key in _trends.Keys.Where(key => !keep.Contains(key)).ToList())
        {
            _trends.Remove(key);
            _state.Remove(key);
        }
    }

    public void Clear()
    {
        _trends.Clear();
        _state.Clear();
    }
}

internal static class BatteryAlertPolicy
{
    private static readonly TimeSpan FreshFor = TimeSpan.FromMinutes(5);

    public static bool HasFreshReading(DeviceEntry device, DateTime nowUtc) =>
        device.IsConnected && device.Reading.Status == ReadingStatus.Ok &&
        nowUtc - device.Reading.EffectiveObservedUtc <= FreshFor;

    public static bool CanWarnLow(DeviceEntry device, DateTime nowUtc) =>
        HasFreshReading(device, nowUtc) && !device.Reading.IsCharging && !device.Reading.InvalidReportedPercent;

    public static bool InQuietHours(int? start, int? end, int minute)
    {
        if (start is not (>= 0 and < 1440) || end is not (>= 0 and < 1440) || start == end) return false;
        return start < end ? minute >= start && minute < end : minute >= start || minute < end;
    }

    public static int? CrossedThreshold(int percent, int threshold, ref int announced)
    {
        int? crossed = null;
        for (int stage = 0; stage < 3; stage++)
        {
            int level = stage == 0 ? threshold : stage == 1 ? Math.Min(10, threshold) : Math.Min(5, threshold);
            int bit = 1 << stage;
            if (percent >= Math.Min(100, level + 3)) announced &= ~bit;
            if (percent > level || (announced & bit) != 0) continue;
            announced |= bit;
            crossed = level;
        }
        return crossed;
    }

    public static void ForgetDisconnected(HashSet<string> alerted, RefreshResult result)
    {
        if (alerted.Count == 0 || result.FatalError is not null)
            return;
        alerted.IntersectWith(result.Devices.Where(device => device.IsConnected).Select(device => device.Key));
    }
}
