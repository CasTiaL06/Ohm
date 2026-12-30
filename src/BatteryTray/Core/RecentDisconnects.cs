namespace BatteryTray.Core;

internal sealed class RecentDisconnects
{
    private readonly Dictionary<string, (DeviceEntry Device, DateTime At)> _entries = new(StringComparer.OrdinalIgnoreCase);

    public void Update(RefreshResult? before, RefreshResult after, DateTime now, int minutes)
    {
        if (minutes <= 0) { _entries.Clear(); return; }
        Cull(now, minutes);
        if (before is null || after.FatalError is not null) return;
        var connected = after.Devices.Where(d => d.IsConnected).Select(d => d.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var key in connected) _entries.Remove(key);
        foreach (var device in before.Devices)
        {
            if (!device.IsConnected || connected.Contains(device.Key) || device.Reading.InvalidReportedPercent ||
                (device.EffectivePercent is not (>= 0 and <= 100) && device.EffectiveLevel is not { Length: > 0 })) continue;
            _entries[device.Key] = (device, now);
        }
    }

    public bool Cull(DateTime now, int minutes)
    {
        if (_entries.Count == 0) return false;
        int count = _entries.Count;
        var cutoff = now.AddMinutes(-minutes);
        foreach (var (key, entry) in _entries)
            if (minutes <= 0 || entry.At <= cutoff) _entries.Remove(key);
        return _entries.Count != count;
    }

    public IEnumerable<DeviceRowView> Rows(Settings settings, DateTime now)
    {
        Cull(now, settings.DisconnectedVisibleMinutes);
        foreach (var (device, _) in _entries.Values.OrderByDescending(entry => entry.At))
        {
            var preference = settings.PreferencesFor(device.Key);
            if (preference?.Hidden == true) continue;
            var row = PanelView.Row(device, settings.LowBatteryThreshold, now);
            yield return row with
            {
                Name = preference?.Name ?? row.Name, Kind = preference?.Category ?? row.Kind, CustomIcon = preference?.Icon,
                IsGone = true, IsLive = false, IsStale = true, IsLow = false, IsBelowThreshold = false, IsCharging = false, ChargeText = null,
                Age = PanelView.Age(now - (device.Reading.Status == ReadingStatus.Ok
                    ? device.Reading.EffectiveObservedUtc : device.Cache?.TimestampUtc ?? device.Reading.EffectiveObservedUtc)),
                Note = L.T("The device is disconnected.", "The device is disconnected."),
            };
        }
    }
}
