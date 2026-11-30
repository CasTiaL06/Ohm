namespace BatteryTray.Core;

internal readonly record struct TrayBatteryState(int? Minimum, bool Charging)
{
    public int ColorRgb => ColorFor(20, 50);

    internal int StaticColor(int low, int medium) =>
        Minimum is null && Charging ? 0x22C55E : ColorFor(low, medium);

    internal int ColorFor(int low, int medium) => Minimum switch
    {
        null => 0xEEEEEE,
        int value when value <= low => 0xEF4444,
        int value when value <= medium => 0xEAB308,
        _ => 0x22C55E,
    };

    public static TrayBatteryState From(IEnumerable<DeviceEntry> devices, DateTime now)
    {
        int? minimum = null;
        bool charging = false;
        foreach (var device in devices)
        {
            if (!device.IsConnected) continue;
            var reading = device.Reading;
            if (reading.Status == ReadingStatus.Ok && !reading.InvalidReportedPercent && reading.EffectiveObservedUtc <= now)
            {
                charging |= reading.ConfirmedCharging && now - reading.EffectiveObservedUtc <= PanelView.StaleAfter;
                if (reading.Percent is >= 0 and <= 100)
                {
                    Include(reading.Percent);
                    continue;
                }
            }
            if (device.Cache is { } cached && cached.TimestampUtc <= now)
                Include(cached.Percent);
        }
        return new TrayBatteryState(minimum, charging);

        void Include(int? percent)
        {
            if (percent is >= 0 and <= 100 && (minimum is null || percent < minimum))
                minimum = percent;
        }
    }
}
