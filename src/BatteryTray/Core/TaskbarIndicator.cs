namespace BatteryTray.Core;

public sealed class TaskbarIndicatorSettings
{
    [System.Text.Json.Serialization.JsonPropertyName("TaskbarStripEnabled")]
    public bool Enabled { get; set; }
    public int IconSize { get; set; } = 16;
    public int TextSize { get; set; } = 13;
    public int Spacing { get; set; } = 12;
    public int MaximumDevices { get; set; } = 12;
    public bool PinnedOnly { get; set; }
    public bool UseLowColor { get; set; } = true;
    [System.Text.Json.Serialization.JsonPropertyName("HideStripInFullscreen")]
    /// <summary>On by default: a fullscreen video or game must not have a strip floating over it. A saved choice is kept.</summary>
    public bool HideInFullscreen { get; set; } = true;
    public string Placement { get; set; } = "auto";
    public bool PlacementDiagnostics { get; set; }
    public bool ShowInactive { get; set; }
    public bool ShowUnknown { get; set; }
    public bool ShowDeviceIcons { get; set; } = true;
    public bool ShowChargingIcon { get; set; } = true;
    public bool NumberMatchingDevices { get; set; } = true;
    public List<string> Order { get; set; } = new();
    public HashSet<string> Hidden { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Pinned { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public void Normalize()
    {
        IconSize = Math.Clamp(IconSize, 10, 24);
        TextSize = Math.Clamp(TextSize, 10, 22);
        Spacing = Math.Clamp(Spacing, 4, 28);
        if (Placement is not ("auto" or "left" or "right")) Placement = "auto";
        MaximumDevices = Math.Clamp(MaximumDevices, 1, 12);
        Order = (Order ?? []).Where(key => !string.IsNullOrWhiteSpace(key)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Hidden = new HashSet<string>(Hidden ?? [], StringComparer.OrdinalIgnoreCase);
        Pinned = new HashSet<string>(Pinned ?? [], StringComparer.OrdinalIgnoreCase);
    }
}

internal sealed record TaskbarDevice(string Key, string Name, DeviceKind Kind, int? Percent, bool Charging, bool Inactive, bool Low, int Number);

internal static class TaskbarIndicator
{
    public static List<TaskbarDevice> Select(IEnumerable<DeviceEntry> devices, TaskbarIndicatorSettings options, int lowThreshold, DateTime now,
        Settings? settings = null, bool desktop = false)
    {
        var order = options.Order.Select((key, index) => (key, index)).ToDictionary(x => x.key, x => x.index, StringComparer.OrdinalIgnoreCase);
        var rows = new List<TaskbarDevice>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var device in devices.OrderBy(d => order.GetValueOrDefault(d.Key, int.MaxValue)))
        {
            var preference = settings?.PreferencesFor(device.Key);
            if (!device.IsSupported || options.Hidden.Contains(device.Key) || preference?.Hidden == true ||
                (desktop ? preference?.ExcludeFromDesktop == true : preference?.ExcludeFromTaskbar == true) ||
                (options.PinnedOnly && !options.Pinned.Contains(device.Key) && preference?.Pinned != true)) continue;

            var reading = device.Reading;
            int? percent = !reading.InvalidReportedPercent && device.EffectivePercent is >= 0 and <= 100
                ? device.EffectivePercent : null;
            if (!desktop && !percent.HasValue && device.Cache?.Percent is >= 0 and <= 100)
                percent = device.Cache.Percent;
            bool inactive = !device.IsConnected || (device.Cache?.Percent is not null &&
                (reading.Status is ReadingStatus.NoData or ReadingStatus.Disconnected or ReadingStatus.Error || reading.InvalidReportedPercent)) ||
                (reading.Status == ReadingStatus.Ok && now - reading.EffectiveObservedUtc > PanelView.StaleAfter);
            bool charging = !inactive && reading.ConfirmedCharging;
            if (((!device.IsConnected || desktop && inactive) && (!options.ShowInactive || !percent.HasValue)) ||
                (!percent.HasValue && !options.ShowUnknown && !charging) ||
                !seen.Add(device.Key)) continue;

            rows.Add(new TaskbarDevice(device.Key, preference?.Name ?? device.DisplayName, preference?.Category ?? device.Kind,
                percent, charging, inactive, options.UseLowColor && !charging && !inactive && percent < (preference?.AlertThreshold ?? lowThreshold), 0));
            if (rows.Count == options.MaximumDevices) break;
        }

        var counts = rows.GroupBy(row => row.Kind).ToDictionary(g => g.Key, g => g.Count());
        var numbers = new Dictionary<DeviceKind, int>();
        return rows.Select(row =>
        {
            if (counts[row.Kind] <= 1) return row;
            int number = numbers.GetValueOrDefault(row.Kind) + 1;
            numbers[row.Kind] = number;
            return row with { Number = number };
        }).ToList();
    }
}
