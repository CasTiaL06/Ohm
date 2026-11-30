using System.Text.Json;

namespace BatteryTray.Core;

internal sealed record BatterySample(DateTime At, int Percent, bool? Charging, bool StartsSession = false);
internal sealed record HistoryObservation(string Key, DateTime? ConnectedAt, DateTime? ReadAt, BatterySample? Sample);

internal sealed class DeviceHistory
{
    public DateTime? LastConnection { get; set; }
    public DateTime? LastReading { get; set; }
    public List<BatterySample> Samples { get; set; } = [];
    internal DateTime? SavedLastReading { get; set; }
}

internal sealed class BatteryHistory(string path)
{
    private readonly object _gate = new();
    private Dictionary<string, DeviceHistory>? _devices;
    private bool _dirty;

    public void Record(IReadOnlyList<HistoryObservation> observations, DateTime cutoff)
    {
        lock (_gate)
        {
            var devices = Load();
            foreach (var observation in observations)
            {
                if (!devices.TryGetValue(observation.Key, out var history))
                    devices[observation.Key] = history = new DeviceHistory();
                if (observation.ConnectedAt > history.LastConnection || (history.LastConnection is null && observation.ConnectedAt.HasValue))
                {
                    history.LastConnection = observation.ConnectedAt;
                    _dirty = true;
                }
                if (observation.ReadAt > history.LastReading || (history.LastReading is null && observation.ReadAt.HasValue))
                {
                    _dirty |= history.SavedLastReading is null || observation.ReadAt - history.SavedLastReading >= TimeSpan.FromMinutes(15);
                    history.LastReading = observation.ReadAt;
                }
                if (observation.Sample is not { } sample || sample.At < cutoff) continue;
                var last = history.Samples.LastOrDefault();
                if (last is not null && (sample.At <= last.At ||
                    (!sample.StartsSession && sample.Percent == last.Percent && sample.Charging == last.Charging && sample.At - last.At < TimeSpan.FromMinutes(15)))) continue;
                history.Samples.Add(sample);
                _dirty = true;
            }
            Trim(devices, cutoff);
            Persist(devices);
        }
    }

    public DeviceHistory Read(string key, DateTime cutoff)
    {
        lock (_gate)
        {
            var devices = Load();
            Trim(devices, cutoff);
            Persist(devices);
            return devices.TryGetValue(key, out var history) ? new DeviceHistory
            {
                LastConnection = history.LastConnection is { } connection && connection >= cutoff ? connection : null,
                LastReading = history.LastReading is { } reading && reading >= cutoff ? reading : null,
                Samples = history.Samples.Where(sample => sample.At >= cutoff).ToList(),
            } : new DeviceHistory();
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            File.Delete(path);
            File.Delete(path + ".tmp");
            _devices = new(StringComparer.OrdinalIgnoreCase);
            _dirty = false;
        }
    }

    public void ReleaseCache()
    {
        lock (_gate)
        {
            Flush();
            _devices = null;
        }
    }

    public void Flush()
    {
        lock (_gate)
        {
            if (_devices is not { } devices) return;
            _dirty |= devices.Values.Any(history => history.LastReading != history.SavedLastReading);
            Persist(devices);
        }
    }

    public string Export(DateTime cutoff)
    {
        lock (_gate)
        {
            var devices = Load();
            Trim(devices, cutoff);
            Persist(devices);
            return JsonSerializer.Serialize(devices, new JsonSerializerOptions { WriteIndented = true });
        }
    }

    private void Persist(Dictionary<string, DeviceHistory> devices)
    {
        if (!_dirty) return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + ".tmp";
        using (var stream = File.Create(temporary))
            JsonSerializer.Serialize(stream, devices);
        File.Move(temporary, path, overwrite: true);
        foreach (var history in devices.Values)
            history.SavedLastReading = history.LastReading;
        _dirty = false;
    }

    private void Trim(Dictionary<string, DeviceHistory> devices, DateTime cutoff)
    {
        foreach (var (key, history) in devices)
        {
            _dirty |= history.Samples.RemoveAll(sample => sample.At < cutoff) > 0;
            if (history.Samples.Count > 8192)
            {
                history.Samples.RemoveRange(0, history.Samples.Count - 8192);
                _dirty = true;
            }
            if (history.LastConnection < cutoff) { history.LastConnection = null; _dirty = true; }
            if (history.LastReading < cutoff) { history.LastReading = null; _dirty = true; }
            if (history.Samples.Count == 0 && history.LastConnection is null && history.LastReading is null)
                _dirty |= devices.Remove(key);
        }
    }

    private Dictionary<string, DeviceHistory> Load()
    {
        if (_devices is not null) return _devices;
        var devices = new Dictionary<string, DeviceHistory>(StringComparer.OrdinalIgnoreCase);
        if (File.Exists(path))
        {
            using var stream = File.OpenRead(path);
            foreach (var (key, history) in JsonSerializer.Deserialize<Dictionary<string, DeviceHistory>>(stream) ?? [])
            {
                if (history is null) continue;
                history.SavedLastReading = history.LastReading;
                history.Samples = (history.Samples ?? []).Where(sample => sample is { Percent: >= 0 and <= 100 })
                    .OrderBy(sample => sample.At).ToList();
                devices[key] = history;
            }
        }
        return _devices = devices;
    }

    public static bool SameSession(BatterySample first, BatterySample second) =>
        !second.StartsSession && first.Charging == second.Charging && second.At > first.At && second.At - first.At <= TimeSpan.FromHours(2);

    public static double? Rate(IReadOnlyList<BatterySample> samples, bool charging)
    {
        double hours = 0;
        int change = 0, intervals = 0;
        for (int i = 1; i < samples.Count; i++)
        {
            var first = samples[i - 1];
            var second = samples[i];
            if (first.Charging != charging || !SameSession(first, second)) continue;
            int delta = charging ? second.Percent - first.Percent : first.Percent - second.Percent;
            if (delta < 0) continue;
            change += delta;
            hours += (second.At - first.At).TotalHours;
            intervals++;
        }
        return intervals >= 2 && hours >= 0.5 && change >= 3 ? change / hours : null;
    }
}
