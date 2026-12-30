using System.Text.Json;

namespace BatteryTray.Core;

internal sealed record BatterySample(DateTime At, int Percent, bool? Charging, bool StartsSession = false);
internal sealed record HistoryObservation(string Key, DateTime? ConnectedAt, DateTime? ReadAt, BatterySample? Sample);

/// <summary>Measured percent per hour; null while there is not enough history.</summary>
/// <param name="Climbing">The device does not say whether it is charging, but its percentage is clearly going up.</param>
/// <param name="AtLevel">Hours connected since the newest level was first seen. Time switched off is not in it.</param>
public readonly record struct BatteryRates(double? Usage, double? Charging, bool Climbing = false, double AtLevel = 0);

internal sealed class DeviceHistory
{
    public DateTime? LastConnection { get; set; }
    public DateTime? LastReading { get; set; }
    public List<BatterySample> Samples { get; set; } = [];
    internal DateTime? SavedLastReading { get; set; }

    /// <summary>The device connected, but no sample was recorded since. The first one can come later than the connection.</summary>
    internal bool AwaitsFirstSample { get; set; }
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
                    history.AwaitsFirstSample = history.Samples.Count > 0;
                    _dirty = true;
                }
                if (observation.ReadAt > history.LastReading || (history.LastReading is null && observation.ReadAt.HasValue))
                {
                    _dirty |= history.SavedLastReading is null || observation.ReadAt - history.SavedLastReading >= TimeSpan.FromMinutes(15);
                    history.LastReading = observation.ReadAt;
                }
                if (observation.Sample is not { } sample || sample.At < cutoff) continue;
                if (history.AwaitsFirstSample) sample = sample with { StartsSession = true };
                var last = history.Samples.LastOrDefault();
                if (last is not null && (sample.At <= last.At ||
                    (!sample.StartsSession && sample.Percent == last.Percent && sample.Charging == last.Charging && sample.At - last.At < TimeSpan.FromMinutes(15)))) continue;
                history.Samples.Add(sample);
                history.AwaitsFirstSample = false;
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

    /// <summary>The rates measured in the last seven days.</summary>
    public Dictionary<string, BatteryRates> Rates(IEnumerable<string> keys, DateTime now)
    {
        lock (_gate)
        {
            var devices = Load();
            var rates = new Dictionary<string, BatteryRates>(StringComparer.OrdinalIgnoreCase);
            foreach (string key in keys)
            {
                if (devices.TryGetValue(key, out var history))
                    rates[key] = Rates(history.Samples.Where(sample => sample.At >= now.AddDays(-7)).ToArray(), now);
            }
            return rates;
        }
    }

    public static BatteryRates Rates(IReadOnlyList<BatterySample> samples, DateTime now) =>
        new(Rate(samples, false, MinimumUseForTimeLeft), Rate(samples, true), IsClimbing(samples, now), HoursAtLevel(samples));

    private static double HoursAtLevel(IReadOnlyList<BatterySample> samples)
    {
        double hours = 0;
        for (int i = samples.Count - 1; i > 0 && samples[i - 1].Percent == samples[i].Percent; i--)
            if (SameSession(samples[i - 1], samples[i])) hours += (samples[i].At - samples[i - 1].At).TotalHours;
        return hours;
    }

    /// <summary>
    /// What to record about a connected device after a reading, or null when there is nothing. A Bluetooth level that
    /// Windows has been holding for a while is recorded as "still connected, still that level": without it, hours of use
    /// would look the same as hours switched off. Not right after connecting, when it can be from before a charge.
    /// </summary>
    public static HistoryObservation? Observe(DeviceEntry device, bool justConnected, DateTime now)
    {
        var reading = device.Reading;
        bool valid = reading.Status == ReadingStatus.Ok && !reading.InvalidReportedPercent;
        bool fresh = valid && reading.EffectiveObservedUtc <= now && now - reading.EffectiveObservedUtc <= PanelView.StaleAfter;
        BatterySample? sample = (fresh || valid && device.IsBluetooth && !justConnected) && reading.Percent is int percent
            ? new BatterySample(fresh ? reading.EffectiveObservedUtc : now, percent, StateOf(device), justConnected) : null;
        return justConnected || fresh || sample is not null
            ? new HistoryObservation(device.Key, justConnected ? now : null, fresh ? reading.EffectiveObservedUtc : null, sample) : null;
    }

    /// <summary>
    /// What a reading is recorded as: true = charging, false = use, null = not known. Full and still on the cable is
    /// neither charging nor use: a night like that counted as hours of use without consumption. Most devices only say
    /// "not charging" then, so at 100 %, or read through the cable, that is not taken as use.
    /// </summary>
    public static bool? StateOf(DeviceEntry device)
    {
        var reading = device.Reading;
        if (reading.ConfirmedCharging) return true;
        bool unplugged = reading.ChargingStateKnown && !reading.OnCable && !device.OnUsbCable && (reading.Percent < 100 || reading.SaysUnplugged);
        return unplugged ? false : null;
    }

    public static bool SameSession(BatterySample first, BatterySample second) =>
        !second.StartsSession && first.Charging == second.Charging && second.At > first.At && second.At - first.At <= TimeSpan.FromHours(2);

    /// <summary>
    /// Use that must be measured before a time left is shown. Devices report whole percents: after 7 % one more
    /// percent moved a headset from 43 to 39 hours (2026-12-22).
    /// </summary>
    internal const int MinimumUseForTimeLeft = 10;

    /// <summary>A climb counts as going on for this long after its last step. Slow chargers need up to half an hour for 10 %.</summary>
    private static readonly TimeSpan ClimbHolds = TimeSpan.FromMinutes(30);

    /// <summary>The newest samples, of a device that does not say whether it is charging, are clearly going up.</summary>
    public static bool IsClimbing(IReadOnlyList<BatterySample> samples, DateTime now)
    {
        if (samples.Count == 0 || samples[^1].Charging is not null) return false;
        int first = samples.Count - 1;
        while (first > 0 && SameSession(samples[first - 1], samples[first])) first--;
        var trend = new ChargeTrend();
        bool? climbing = null;
        DateTime rose = default;
        foreach (var sample in samples.Skip(first))
        {
            if (sample.Percent > trend.High) rose = sample.At;
            climbing = trend.Add(sample.Percent);
        }
        return climbing == true && now - rose <= ClimbHolds;
    }

    public static double? Rate(IReadOnlyList<BatterySample> samples, bool charging, int minimumChange = 3)
    {
        // Samples without a charging state are measured from their percentage alone, all others from the state.
        var (change, hours, intervals) = charging ? Climbs(samples) : Falls(samples);
        for (int i = 1; i < samples.Count; i++)
        {
            var first = samples[i - 1];
            var second = samples[i];
            if (first.Charging != charging || !SameSession(first, second)) continue;
            if (charging && first.Percent >= 100) continue; // some devices keep saying "charging" when full; that time measures nothing
            int delta = charging ? second.Percent - first.Percent : first.Percent - second.Percent;
            // A reading that wavers (60, 59, 60) must cancel out, or it counts as consumption. A big step back is
            // a charge or use that was not seen.
            if (delta < -3) continue;
            change += delta;
            hours += (second.At - first.At).TotalHours;
            intervals++;
        }
        return intervals >= 2 && hours >= 0.5 && change >= minimumChange ? change / hours : null;
    }

    /// <summary>From here up, a full battery that stays on the cable also goes up and down a little: that is no use.</summary>
    private const int NearlyFull = 95;

    /// <summary>A device reports its level right after it connects. A drop then is use that happened somewhere else, with a phone for example.</summary>
    private static readonly TimeSpan FirstReport = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Use, for samples without a charging state. Only the time from one drop to a later one is measured: the time before
    /// the first drop may have passed on the cable, and many devices count in tens, so a single drop says nothing about
    /// how long it took. A clear rise is a charge and starts over. Time switched off is not counted, but when the device
    /// comes back with the same level the measurement goes on, so short sessions add up.
    /// </summary>
    private static (int Change, double Hours, int Intervals) Falls(IReadOnlyList<BatterySample> samples)
    {
        int change = 0, intervals = 0, drops = 0, level = 0, openIntervals = 0;
        double hours = 0, open = 0; // open = connected hours since the last drop
        bool measuring = false;
        var session = DateTime.MinValue;
        var unfinished = new List<double>();

        void StartOver(int percent)
        {
            if (measuring) unfinished.Add(open);
            (measuring, level, open, openIntervals) = (false, percent, 0, 0);
        }

        for (int i = 0; i < samples.Count; i++)
        {
            var sample = samples[i];
            if (sample.Charging is not null) { StartOver(sample.Percent); continue; }
            if (i == 0 || !SameSession(samples[i - 1], sample))
            {
                session = sample.At;
                if (sample.Percent != level) StartOver(sample.Percent);
                continue;
            }
            if (sample.Percent - level >= ChargeTrend.Clear) { StartOver(sample.Percent); continue; }
            open += (sample.At - samples[i - 1].At).TotalHours;
            openIntervals++;
            if (sample.Percent >= level) continue;
            if (sample.At - session < FirstReport) { StartOver(sample.Percent); continue; }
            if (measuring)
            {
                change += level - sample.Percent;
                hours += open;
                intervals += openIntervals;
                drops++;
            }
            (measuring, level, open, openIntervals) = (sample.Percent < NearlyFull, sample.Percent, 0, 0);
        }
        if (measuring) unfinished.Add(open);
        if (drops == 0) return (0, 0, 0);

        // Time without a drop that is longer than usual was slower use. Without it, a device that loses 2 % at once and
        // then stays there for hours would look empty soon.
        double usual = hours / drops;
        hours += unfinished.Sum(rest => Math.Max(0, rest - usual));
        return (change, hours, intervals);
    }

    /// <summary>
    /// Charging, for samples without a charging state: every clear climb, from its first step up to its last one. What came
    /// before the first step and the time at the top say nothing about the speed.
    /// </summary>
    private static (int Change, double Hours, int Intervals) Climbs(IReadOnlyList<BatterySample> samples)
    {
        int change = 0, intervals = 0, bottom = -1, top = -1;
        double hours = 0;
        bool clear = false;
        var trend = new ChargeTrend();

        void Finish()
        {
            if (clear)
            {
                change += samples[top].Percent - samples[bottom].Percent;
                hours += (samples[top].At - samples[bottom].At).TotalHours;
                intervals += top - bottom;
            }
            (bottom, top, clear) = (-1, -1, false);
        }

        for (int i = 0; i < samples.Count; i++)
        {
            var sample = samples[i];
            if (sample.Charging is not null || i == 0 || !SameSession(samples[i - 1], sample))
            {
                Finish();
                trend = new ChargeTrend();
                trend.Add(sample.Percent);
                continue;
            }
            if (sample.Percent > trend.High)
            {
                if (bottom < 0) bottom = i;
                top = i;
            }
            bool? climbing = trend.Add(sample.Percent);
            if (climbing == false) Finish();
            else clear |= climbing == true;
        }
        Finish();
        return (change, hours, intervals);
    }
}
