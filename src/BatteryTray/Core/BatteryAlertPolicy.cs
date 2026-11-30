namespace BatteryTray.Core;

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
